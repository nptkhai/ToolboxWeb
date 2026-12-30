// How the Schedule screen (/schedule.html) counts days and places subtasks. Pure functions: no DOM,
// no requests, so the same file runs in the browser (window.ToolboxJiraScheduleRules) and in the
// tests (node --test tests/js/jira-schedule-rules.test.js). Agreed with the owner on 2026-12-23,
// docs/SCHEDULE_SCREEN_PLAN.md.
//
// A task here is what the page builds from an issue:
//   { id, key, project, date, need, load, estimated, open, doing, waiting, locked, virtual,
//     priority, parentKey, parentDue, parentCreated, parentStage, todo }
//   date: yyyy-MM-dd or null; need: hours still to do; load: hours it puts on its day;
//   todo: still at "to do"; parentStage: "before" Ready To Test, "after", "closed" or "none";
//   placed: the draft put it on a past day; held: why it stays on a past day ('log', 'status' or '', heldFor).
// Dates are plain yyyy-MM-dd texts, so no time zone can move them.
(function (root, factory) {
    'use strict';
    const rules = factory();
    if (typeof module === 'object' && module.exports) module.exports = rules;
    else root.ToolboxJiraScheduleRules = rules;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    const NEVER = '9999-12-31';
    const PRIORITIES = ['blocker', 'highest', 'high', 'medium', 'low', 'minor', 'lowest'];
    const GROUPS = ['codes', 'projects', 'late', 'rest'];
    const LATE_KINDS = ['subtask', 'issue'];
    // Moving overflow on never gives up for want of weeks before this.
    const COMPACT_WEEKS = 8;
    // Open work stays on its past day this long at most, also where logs have no limit: what is
    // older was not done rather than not logged.
    const HOLD_DAYS = 7;

    const DEFAULTS = {
        morning: [480, 720], afternoon: [810, 1050], days: [1, 2, 3, 4, 5], off: [],
        weekHours: 40, weeks: 1, lateDays: 14, estimate: 2
    };

    const round = (hours) => Math.round(hours * 100) / 100;
    const fits = (hours, room) => hours <= room + 0.005;

    // ---------------------------------------------------------------- days

    const utc = (iso) => Date.UTC(Number(iso.slice(0, 4)), Number(iso.slice(5, 7)) - 1, Number(iso.slice(8, 10)));
    const addDays = (iso, days) => new Date(utc(iso) + days * 86400000).toISOString().slice(0, 10);
    /** 1 = Monday … 7 = Sunday. */
    const weekday = (iso) => new Date(utc(iso)).getUTCDay() || 7;
    const monday = (iso) => addDays(iso, 1 - weekday(iso));
    const daysBetween = (from, to) => Math.round((utc(to) - utc(from)) / 86400000);

    /** ISO week number. */
    function weekNumber(iso) {
        const thursday = addDays(monday(iso), 3);
        return 1 + Math.floor(daysBetween(thursday.slice(0, 4) + '-01-01', thursday) / 7);
    }

    const isDate = (value) => /^\d{4}-\d{2}-\d{2}$/.test(value || '') && !Number.isNaN(utc(value)) && addDays(value, 0) === value;

    /** Public holidays that fall on the same date every year; Tết and Hùng Kings' day follow the moon and are typed. */
    const fixedHolidays = (year) => ['01-01', '04-30', '05-01', '09-02'].map((day) => `${year}-${day}`);

    // ---------------------------------------------------------------- settings

    const span = (value, fallback) => (Array.isArray(value) && value.length === 2 && value.every((x) => Number.isInteger(x) && x >= 0 && x <= 1440) && value[0] <= value[1] ? value.slice() : fallback.slice());
    const between = (value, min, max, fallback) => (Number(value) >= min && Number(value) <= max ? Number(value) : fallback);

    /** Settings from an older visit may miss fields or hold values that make no sense. */
    function normalise(saved, today) {
        const from = saved || {};
        const morning = span(from.morning, DEFAULTS.morning);
        let afternoon = span(from.afternoon, DEFAULTS.afternoon);
        if (afternoon[0] < morning[1]) afternoon = [morning[1], Math.max(morning[1], afternoon[1])];
        const days = Array.isArray(from.days) ? DEFAULTS.days.concat(6, 7).filter((day) => from.days.includes(day)) : [];
        const settings = {
            morning, afternoon,
            days: days.length ? days : DEFAULTS.days.slice(),
            off: Array.isArray(from.off) ? Array.from(new Set(from.off.filter(isDate))).sort()
                : fixedHolidays(Number(today.slice(0, 4))).concat(fixedHolidays(Number(today.slice(0, 4)) + 1)),
            weekHours: between(from.weekHours, 1, 100, DEFAULTS.weekHours),
            weeks: Math.round(between(from.weeks, 1, 4, DEFAULTS.weeks)),
            lateDays: Math.round(between(from.lateDays, 1, 365, DEFAULTS.lateDays)),
            estimate: between(from.estimate, 0.25, 24, DEFAULTS.estimate)
        };
        // A day without hours could never hold anything.
        return hoursPerDay(settings) > 0 ? settings : Object.assign(settings, { morning: DEFAULTS.morning.slice(), afternoon: DEFAULTS.afternoon.slice() });
    }

    const hoursPerDay = (settings) => round((settings.morning[1] - settings.morning[0] + settings.afternoon[1] - settings.afternoon[0]) / 60);
    const isWorkday = (iso, settings) => settings.days.includes(weekday(iso)) && !settings.off.includes(iso);

    /** Working hours left in a day after this minute. */
    function hoursAfter(minute, settings) {
        return round([settings.morning, settings.afternoon].reduce((sum, [from, to]) => sum + Math.max(0, to - Math.max(from, minute)), 0) / 60);
    }

    /** The days to show for a week: its working days, and any other day that holds something. */
    function columns(weekStart, settings, held) {
        return Array.from({ length: 7 }, (_, i) => addDays(weekStart, i)).filter((day) => settings.days.includes(weekday(day)) || held.has(day));
    }

    /** How full a day is: "over", "full", "free", or "off" for a day without work; diff: hours over (+) or left (−). */
    function dayState(load, limit) {
        const diff = round(load - limit);
        if (limit <= 0) return { state: load > 0 ? 'over' : 'off', diff };
        return { state: diff > 0 ? 'over' : diff === 0 ? 'full' : 'free', diff };
    }

    // ---------------------------------------------------------------- past days
    // How full a past day was is what Jira's logs say, not the due dates. It takes work again only
    // while a log still goes there and hours are missing (owner decision 2026-12-25).
    // past: { from, hours: { date: logged }, items: { date: [{ key, hours }] }, daysBack: { project: days } | null, limit },
    // or null while it is being read. A project missing in daysBack has no limit; daysBack is null
    // when the limits could not be read. limit: the account's usual one, null without any.

    /** The answer of GET /JiraSchedule/Past as the rules take it. */
    function pastOf(data) {
        const items = {};
        const hours = {};
        (data.logs || []).forEach((log) => {
            (items[log.date] = items[log.date] || []).push({ key: log.key, hours: round(log.seconds / 3600) });
            hours[log.date] = (hours[log.date] || 0) + log.seconds;
        });
        Object.keys(hours).forEach((date) => { hours[date] = round(hours[date] / 3600); });
        const limits = Object.values(data.daysBack || {});
        return { from: data.from, hours, items, daysBack: data.daysBack || null, limit: limits.length ? Math.min(...limits) : null };
    }

    /** The logs of this day are known. */
    const isRead = (date, { today, past }) => Boolean(past) && date < today && date >= past.from;
    const loggedOn = (date, past) => past?.hours[date] || 0;
    /** Jira takes a log of this project on this day. */
    const canLog = (project, date, { today, past }) => Boolean(past?.daysBack) && date >= past.from && daysBetween(date, today) <= (past.daysBack[project] ?? Infinity);
    /** Hours of a full day nobody logged; 0 on a day without work. */
    const unlogged = (date, { settings, past }) => (isWorkday(date, settings) ? Math.max(0, round(hoursPerDay(settings) - loggedOn(date, past))) : 0);

    /**
     * Why open work of a past day stays there, so that no plan moves it; '' when it is late work.
     * 'log': it only waits for its log: one still goes there and the day lacks hours.
     * 'status': all of its hours are logged, only its status was not changed. Nothing is left to plan.
     */
    function heldFor(task, context) {
        const { date, placed } = task;
        if (!task.open || task.virtual || !date || date >= context.today) return '';
        if (!placed && daysBetween(date, context.today) > HOLD_DAYS) return '';
        if (!placed && task.estimated && !(task.need > 0)) return 'status';
        return isRead(date, context) && canLog(task.project, date, context) && unlogged(date, context) > 0 ? 'log' : '';
    }

    /** Hours a past day still takes: a full day less what is logged and what waits for its log (−: more than a day). */
    const pastRoom = (tasks, date, context) => round((isWorkday(date, context.settings) ? hoursPerDay(context.settings) : 0) - loggedOn(date, context.past)
        - tasks.filter((task) => task.held && task.date === date).reduce((sum, task) => sum + task.need, 0));

    /** Why a past day does not take a task; '' when it does. unread | subtask | old | off | full */
    function pastRefusal(task, date, tasks, context) {
        if (!context.past?.daysBack) return 'unread';
        if (task.virtual) return 'subtask';
        if (!canLog(task.project, date, context)) return 'old';
        if (!isWorkday(date, context.settings)) return 'off';
        return pastRoom(tasks.filter((x) => x.id !== task.id), date, context) > 0 ? '' : 'full';
    }

    /** A past day to ask about: work was expected, hours are missing, and they can still be logged. */
    const isOpenDay = (date, context) => isRead(date, context) && Boolean(context.past.daysBack) && unlogged(date, context) > 0
        && daysBetween(date, context.today) <= Math.min(HOLD_DAYS, context.past.limit ?? HOLD_DAYS);

    /**
     * What may have been done on a past day, the likeliest first: [{ task, group }].
     * group: late (its own day takes no log any more) | doing | today | later | nodate. Work that
     * waits on somebody else is not "doing".
     */
    function fillCandidates(tasks, date, context) {
        const { today } = context;
        const groups = ['late', 'doing', 'today', 'later', 'nodate'];
        const groupOf = (task) => (task.date && task.date < today ? 'late' : task.doing && !task.waiting ? 'doing' : !task.date ? 'nodate' : task.date === today ? 'today' : 'later');
        return tasks.filter((task) => task.open && !task.virtual && !task.locked && !task.held && task.date !== date && canLog(task.project, date, context))
            .map((task) => ({ task, group: groupOf(task) }))
            .sort((a, b) => groups.indexOf(a.group) - groups.indexOf(b.group) || byUrgency(a.task, b.task));
    }

    /** Which of them fit into the missing hours, taken in their order: ids. Only a hint, nothing is picked with it. */
    function suggestFill(candidates, hours) {
        let left = hours;
        return candidates.filter(({ task }) => {
            if (!task.estimated || !(task.need > 0) || !fits(task.need, left)) return false;
            left = round(left - task.need);
            return true;
        }).map(({ task }) => task.id);
    }

    /**
     * Days whose missing hours can soon not be logged any more:
     * { kind: 'past', date, logged, until } for a past day, until being the last day that takes its log;
     * { kind: 'today', date, logged, until, next } when today is closed for logs by the next working day.
     */
    function logReminders(context) {
        const { settings, today, past } = context;
        if (!past?.daysBack || past.limit === null) return [];
        const reminders = [];
        for (let back = Math.min(past.limit, HOLD_DAYS); back > 0; back--) {
            const date = addDays(today, -back);
            if (isOpenDay(date, context)) reminders.push({ kind: 'past', date, logged: loggedOn(date, past), until: addDays(date, past.limit) });
        }
        if (unlogged(today, context) > 0) {
            let next = addDays(today, 1);
            while (!isWorkday(next, settings) && daysBetween(today, next) < 60) next = addDays(next, 1);
            if (daysBetween(today, next) > past.limit) reminders.push({ kind: 'today', date: today, logged: loggedOn(today, past), until: addDays(today, past.limit), next });
        }
        return reminders;
    }

    /** Hours of a week: what was logged on its past days, and what is planned on the others. */
    function weekLoad(tasks, week, context) {
        const isDay = (date) => monday(date) === week;
        const planned = tasks.filter((task) => task.date && isDay(task.date) && (task.open || !isRead(task.date, context))).reduce((sum, task) => sum + task.load, 0);
        const logged = Object.keys(context.past?.hours || {}).filter((date) => isDay(date) && isRead(date, context)).reduce((sum, date) => sum + loggedOn(date, context.past), 0);
        return round(planned + logged);
    }

    // ---------------------------------------------------------------- order

    const rankOf = (priority) => {
        const at = PRIORITIES.indexOf(String(priority || '').trim().toLowerCase());
        return at < 0 ? PRIORITIES.length : at;
    };
    const byKey = (a, b) => a.id.localeCompare(b.id, 'en', { numeric: true });
    /** Started work first: putting it off for something new leaves both half done. */
    const byUrgency = (a, b) => (b.doing - a.doing) || (a.parentDue || NEVER).localeCompare(b.parentDue || NEVER)
        || rankOf(a.priority) - rankOf(b.priority)
        || (a.date || NEVER).localeCompare(b.date || NEVER)
        || byKey(a, b);

    /** The order of the cards inside a day: started work first, then the most urgent. */
    const inDay = (a, b) => (a.open === b.open ? 0 : a.open ? -1 : 1) || byUrgency(a, b);

    /** Why a task counts as late: "subtask" (past its date, not started), "issue" (its parent is, or is old, before testing). */
    function lateKinds(task, today, lateDays) {
        const kinds = [];
        if (task.open && !task.virtual && task.todo && task.date && task.date < today) kinds.push('subtask');
        const old = task.parentCreated && task.parentCreated.slice(0, 10) < addDays(today, -lateDays);
        if (task.open && task.parentStage === 'before' && ((task.parentDue && task.parentDue < today) || old)) kinds.push('issue');
        return kinds;
    }

    /** Priority groups from an older visit, completed; "rest" is always there, on, and last. */
    function normaliseOrder(saved) {
        const list = (Array.isArray(saved) ? saved : []).filter((x) => GROUPS.includes(x?.id) && x.id !== 'rest');
        const found = GROUPS.slice(0, -1).map((id) => list.find((x) => x.id === id)).filter(Boolean);
        const kept = list.filter((x, i) => list.findIndex((y) => y.id === x.id) === i);
        const missing = GROUPS.slice(0, -1).filter((id) => !found.some((x) => x.id === id)).map((id) => ({ id, on: true }));
        return kept.concat(missing).map((x) => ({
            id: x.id, on: x.on !== false,
            keys: Array.isArray(x.keys) ? x.keys.filter((k) => typeof k === 'string' && (x.id !== 'late' || LATE_KINDS.includes(k))) : x.id === 'late' ? LATE_KINDS.slice() : []
        })).concat({ id: 'rest', on: true, keys: [] });
    }

    /** Tasks in the order they are placed. Each carries the group it was placed for: [{ task, group }]. */
    function prioritise(tasks, order, today, lateDays) {
        const groups = order.filter((group) => group.on && group.id !== 'rest');
        const placeOf = (task) => {
            for (let i = 0; i < groups.length; i++) {
                const { id, keys } = groups[i];
                const at = id === 'codes' ? keys.indexOf(task.id)
                    : id === 'projects' ? keys.indexOf(task.project)
                        : Math.min(...lateKinds(task, today, lateDays).map((kind) => keys.indexOf(kind)).filter((x) => x >= 0), Infinity);
                if (at >= 0 && at !== Infinity) return { group: id, rank: [i, at] };
            }
            return { group: 'rest', rank: [groups.length, 0] };
        };
        return tasks.map((task) => Object.assign({ task }, placeOf(task)))
            .sort((a, b) => a.rank[0] - b.rank[0] || a.rank[1] - b.rank[1] || byUrgency(a.task, b.task));
    }

    // ---------------------------------------------------------------- room

    /**
     * What each day can still take. fixed: tasks that stay where they are.
     * context: { settings, today, minute, limit?, weekHours?, past? }. Today only has the working
     * hours that are left, whatever was finished earlier in the day. With past, the week's budget
     * counts what was logged on its past days instead of the finished work due there.
     */
    function roomFor(fixed, context) {
        const { settings, today, minute } = context;
        const limit = context.limit || hoursPerDay(settings);
        const weekHours = context.weekHours || settings.weekHours;
        const loads = new Map();
        const open = new Map();
        const weeks = new Map();
        const add = (map, id, hours) => map.set(id, round((map.get(id) || 0) + hours));
        const put = (task, date, hours) => {
            add(loads, date, hours);
            add(weeks, monday(date), hours);
            if (task.open) add(open, date, hours);
        };
        fixed.filter((task) => task.date && (task.open || !isRead(task.date, context))).forEach((task) => put(task, task.date, task.load));
        Object.keys(context.past?.hours || {}).filter((date) => isRead(date, context)).forEach((date) => put({ open: false }, date, loggedOn(date, context.past)));

        const usable = (date) => date >= today && isWorkday(date, settings);
        const day = (date) => {
            if (!usable(date)) return 0;
            const left = limit - (loads.get(date) || 0);
            return round(date === today ? Math.min(left, hoursAfter(minute, settings) - (open.get(date) || 0)) : left);
        };
        const week = (date) => round(weekHours - (weeks.get(monday(date)) || 0));
        /** Work longer than a day goes on a day of its own: it cannot be split. */
        const big = (task) => !fits(task.need, limit);
        const takes = (task, date) => {
            if (!usable(date) || !fits(task.need, week(date))) return false;
            if (big(task)) return !(loads.get(date) > 0) && (date !== today || hoursAfter(minute, settings) >= hoursPerDay(settings));
            return fits(task.need, day(date));
        };
        return { put, day, week, big, takes, take: (task, date) => put(task, date, -task.load), limit, loads };
    }

    /** The last day of a plan of some weeks, counted from the week of its first day. */
    const horizon = (start, weeks) => addDays(monday(start), weeks * 7 - 1);

    function firstDay(task, room, from, to) {
        for (let date = from; date <= to; date = addDays(date, 1)) if (room.takes(task, date)) return date;
        return null;
    }

    /**
     * Days for new work: the first with room for each, in the order given, never before the one ahead of
     * it. hours: of each; null where no day of the next weeks takes it.
     */
    function placeNew(hours, tasks, context) {
        const room = roomFor(tasks, context);
        const to = horizon(context.today, COMPACT_WEEKS);
        let from = context.today;
        return hours.map((need) => {
            const task = { open: true, need, load: need };
            const date = need > 0 ? firstDay(task, room, from, to) : null;
            if (date) {
                room.put(task, date, need);
                from = date;
            }
            return date;
        });
    }

    /** The days that new work ([{ date, hours }]) fills beyond their hours: [{ date, hours, limit }]; limit 0 is a day off. */
    function fullDays(added, tasks, context) {
        const room = roomFor(tasks, context);
        added.forEach((x) => room.put({ open: true }, x.date, x.hours));
        return Array.from(new Set(added.map((x) => x.date))).sort()
            .map((date) => ({ date, hours: room.loads.get(date), limit: isWorkday(date, context.settings) ? room.limit : 0 }))
            .filter((x) => !fits(x.hours, x.limit));
    }

    const movable = (task) => task.open && !task.locked && !task.waiting && !task.held && task.estimated;

    // ---------------------------------------------------------------- the two ways of planning

    /** Open work planned for a week before the one the plan starts in. */
    const ofEarlierWeek = (task, start) => Boolean(task.open && task.date) && task.date < monday(start);

    /**
     * Places every open task that may move on the first day with room, by priority.
     * options: { settings, today, minute, order, start, weeks, limit, weekHours, keepDated, skipEarlier }.
     * skipEarlier: work of earlier weeks (ofEarlierWeek) keeps its date and is not asked about.
     * Work held on its past day (heldFor) stays too: it was done there.
     * Returns { moves: Map id → date, left: [{ id, reason }], big: [id], skipped: [id] }: a task that finds
     * no room is told ("full"), and keeps the date it has. reason: full | noestimate | nosubtask | waiting.
     */
    function autoPlan(tasks, options) {
        const { today, order } = options;
        const start = options.start > today ? options.start : today;
        const end = horizon(start, options.weeks);
        const stays = (task) => task.date && ((options.keepDated && task.date >= today) || (task.date >= today && task.date < start) || task.date > end);
        const skips = (task) => Boolean(options.skipEarlier) && ofEarlierWeek(task, start);
        const skipped = tasks.filter((task) => skips(task) && !task.locked && !task.held).map((task) => task.id);
        const going = tasks.filter((task) => movable(task) && !stays(task) && !skips(task));
        const goingIds = new Set(going.map((task) => task.id));
        const room = roomFor(tasks.filter((task) => !goingIds.has(task.id)), options);
        const moves = new Map();
        const left = tasks.filter((task) => task.open && !task.locked && !task.held && !movable(task) && !skips(task) && !(task.date && task.date >= today))
            .map((task) => ({ id: task.id, reason: task.waiting ? 'waiting' : task.virtual ? 'nosubtask' : 'noestimate' }));
        const big = [];
        prioritise(going, order, today, options.settings.lateDays).forEach(({ task }) => {
            const date = firstDay(task, room, start, end);
            if (!date) {
                left.push({ id: task.id, reason: 'full' });
                return;
            }
            room.put(task, date, task.need);
            if (room.big(task)) big.push(task.id);
            if (date !== task.date) moves.set(task.id, date);
        });
        return { moves, left, big, skipped };
    }

    /**
     * Makes room again after work was squeezed in. options as for autoPlan, plus
     * mode: "all" (from today on, in the order of the calendar, each task moves later as far as the
     * ones before it push it) or "over" (only what a day holds too much of goes to the next free day);
     * withLate: open tasks of past days come first (else they stay in the "late" list).
     */
    function compactPlan(tasks, options) {
        const { today, mode, withLate } = options;
        const end = horizon(today, COMPACT_WEEKS);
        const late = withLate ? tasks.filter((task) => movable(task) && task.date && task.date < today)
            .sort((a, b) => a.date.localeCompare(b.date) || byUrgency(a, b)) : [];
        const dated = tasks.filter((task) => movable(task) && task.date && task.date >= today);
        const moves = new Map();
        const left = [];
        const big = [];
        const settle = (task, room, from) => {
            const date = firstDay(task, room, from, end);
            if (!date) {
                left.push({ id: task.id, reason: 'full' });
                if (task.date >= today) room.put(task, task.date, task.need);
                return null;
            }
            room.put(task, date, task.need);
            if (room.big(task)) big.push(task.id);
            if (date !== task.date) moves.set(task.id, date);
            return date;
        };

        if (mode === 'all') {
            const going = new Set(late.concat(dated).map((task) => task.id));
            const room = roomFor(tasks.filter((task) => !going.has(task.id)), options);
            let cursor = today;
            late.concat(dated.sort((a, b) => a.date.localeCompare(b.date) || inDay(a, b))).forEach((task) => {
                const from = task.date > cursor ? task.date : cursor;
                cursor = settle(task, room, from) || cursor;
            });
            return { moves, left, big };
        }

        const lateIds = new Set(late.map((task) => task.id));
        const room = roomFor(tasks.filter((task) => !lateIds.has(task.id)), options);
        const days = Array.from(new Set(dated.map((task) => task.date))).sort();
        const out = [];
        days.forEach((date) => {
            if (room.day(date) >= 0 && isWorkday(date, options.settings)) return;
            // A task too long for a day overloads it by itself: moving it would not help.
            const here = dated.filter((task) => task.date === date);
            if (here.length === 1 && room.big(here[0]) && isWorkday(date, options.settings)) return;
            // Not started and least urgent first; what turns out not to be needed goes back.
            const taken = [];
            here.sort((a, b) => inDay(b, a)).forEach((task) => {
                if (room.day(date) >= 0 && isWorkday(date, options.settings)) return;
                room.take(task, date);
                taken.push(task);
            });
            taken.slice().sort((a, b) => b.need - a.need || byUrgency(a, b)).forEach((task) => {
                if (room.takes(task, date)) room.put(task, date, task.need);
                else out.push(task);
            });
        });
        late.forEach((task) => settle(task, room, today));
        out.sort((a, b) => a.date.localeCompare(b.date) || byUrgency(a, b)).forEach((task) => settle(task, room, addDays(task.date, 1)));
        return { moves, left, big };
    }

    // ---------------------------------------------------------------- parents

    /**
     * New due dates of the parents whose subtasks were moved: the latest date of their open
     * subtasks, other people's too, only when the parent has none or an earlier one (owner decision
     * 2026-12-23: never pulled back). tasks: with their new dates; changed: ids of those that moved;
     * parents: Map key → issue; othersDue: { parentKey: date }.
     */
    function parentDues(tasks, changed, parents, othersDue) {
        const keys = new Set(tasks.filter((task) => changed.has(task.id) && task.date).map((task) => task.parentKey));
        return Array.from(keys).map((key) => parents.get(key)).filter((parent) => parent && parent.statusCategory !== 'done').map((parent) => {
            const dates = tasks.filter((task) => task.parentKey === parent.key && task.open && task.date).map((task) => task.date);
            if (othersDue?.[parent.key]) dates.push(othersDue[parent.key]);
            return { parent, from: parent.dueDate || null, to: dates.sort().pop() || null };
        }).filter(({ from, to }) => to && (!from || from < to))
            .sort((a, b) => a.parent.key.localeCompare(b.parent.key, 'en', { numeric: true }));
    }

    const pastParent = (task) => Boolean(task.open && task.date && task.parentDue && task.date > task.parentDue);

    /** An estimate in hours as Jira writes it: 2.5 → "2h 30m". */
    function writtenHours(hours) {
        const minutes = Math.round(hours * 60);
        return [[Math.floor(minutes / 60), 'h'], [minutes % 60, 'm']].filter(([n]) => n > 0).map(([n, unit]) => n + unit).join(' ');
    }

    return {
        DEFAULTS, GROUPS, LATE_KINDS, addDays, weekday, monday, daysBetween, weekNumber, isDate, fixedHolidays,
        normalise, hoursPerDay, hoursAfter, isWorkday, columns, dayState, round, inDay, lateKinds, normaliseOrder, prioritise,
        HOLD_DAYS, pastOf, isRead, loggedOn, canLog, heldFor, pastRoom, pastRefusal, isOpenDay, fillCandidates, suggestFill, logReminders, weekLoad,
        roomFor, placeNew, fullDays, horizon, movable, ofEarlierWeek, autoPlan, compactPlan, parentDues, pastParent, writtenHours
    };
});
