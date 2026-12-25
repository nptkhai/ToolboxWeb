// What the Task management screen (/tasks.html) shows of the last sync. Pure functions: no DOM, no
// requests, so the same file runs in the browser (window.ToolboxJiraTodayRules) and in the tests
// (node --test tests/js/jira-today-rules.test.js). Agreed with the owner on 2026-12-25.
//
// It counts nothing of its own: rows come from jira-request-rules.js (build), days from
// jira-schedule-rules.js, both given to create(). A number here is the number of the screen its
// link opens (Requests, Schedule).
//
// The sync may be of an earlier day: everything that depends on "today" is worked out again.
(function (root, factory) {
    'use strict';
    const api = factory();
    if (typeof module === 'object' && module.exports) module.exports = api;
    else root.ToolboxJiraTodayRules = api;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    function create(requests, schedule) {
        const { round } = schedule;
        const isOpen = (issue) => issue.statusCategory !== 'done';

        /** The synced data as it reads today: days late are counted from the due date, never for a waiting status. */
        function onDay(data, today) {
            const late = (issue) => {
                const days = isOpen(issue) && !issue.isWaiting && issue.dueDate && issue.dueDate < today ? schedule.daysBetween(issue.dueDate, today) : 0;
                return issue.daysLate === days ? issue : Object.assign({}, issue, { daysLate: days });
            };
            return Object.assign({}, data, { today, subtasks: (data.subtasks || []).map(late), parents: (data.parents || []).map(late) });
        }

        /** A row of jira-request-rules.js as a task of jira-schedule-rules.js. */
        function taskOf(item, context) {
            const { issue, parent, virtual } = item;
            const open = virtual || isOpen(issue);
            const estimate = virtual ? 0 : issue.estimateHours || 0;
            const logged = virtual ? 0 : issue.loggedHours || 0;
            const need = open ? Math.max(0, round(estimate - logged)) : 0;
            const task = {
                id: item.id, key: issue.key, item, issue, parent, virtual, open,
                project: issue.project, date: virtual ? null : issue.dueDate || null,
                need, load: open ? need : logged, estimate, logged, estimated: estimate > 0,
                doing: !virtual && issue.statusCategory === 'indeterminate', todo: virtual || issue.statusCategory === 'new',
                waiting: Boolean(issue.isWaiting), locked: false, placed: false, priority: issue.priority,
                daysLate: issue.daysLate || 0
            };
            task.held = schedule.heldFor(task, context);
            return task;
        }

        const rank = (priority) => {
            const at = ['blocker', 'highest', 'high', 'medium', 'low', 'minor', 'lowest'].indexOf(String(priority || '').trim().toLowerCase());
            return at < 0 ? 7 : at;
        };
        const dueOf = (task) => task.issue.dueDate || '9999';
        const byDue = (a, b) => dueOf(a).localeCompare(dueOf(b)) || rank(a.priority) - rank(b.priority) || a.id.localeCompare(b.id, 'en', { numeric: true });

        /**
         * What to do today, each task in the first group it fits:
         * doing (started, not waiting on somebody) → late → today (due today, not started) → waiting
         * (due today or earlier, but it waits on somebody else).
         */
        function focus(tasks, today) {
            const groups = { doing: [], late: [], today: [], waiting: [] };
            tasks.filter((task) => task.open && task.item.tab !== 'missing').forEach((task) => {
                const due = task.issue.dueDate;
                if (task.waiting) {
                    if (due && due <= today) groups.waiting.push(task);
                } else if (task.doing) groups.doing.push(task);
                else if (due && due < today) groups.late.push(task);
                else if (due === today) groups.today.push(task);
            });
            Object.values(groups).forEach((list) => list.sort(byDue));
            return groups;
        }

        /** The four numbers on top. late and waiting are the rows Requests shows for the same words. */
        function numbers(tasks, context) {
            const { today, past, settings } = context;
            const listed = tasks.filter((task) => task.open && task.item.tab !== 'missing');
            const late = listed.filter((task) => task.daysLate > 0);
            const target = schedule.isWorkday(today, settings) ? schedule.hoursPerDay(settings) : 0;
            const due = listed.filter((task) => !task.waiting && task.issue.dueDate === today);
            return {
                logged: past ? schedule.loggedOn(today, past) : null, target,
                late: late.length, lateDoing: late.filter((task) => task.doing).length, lateMost: late.reduce((most, task) => Math.max(most, task.daysLate), 0),
                today: due.length, todayHours: round(due.reduce((sum, task) => sum + task.need, 0)),
                waiting: listed.filter((task) => task.item.tab === 'waiting').length,
                open: listed.filter((task) => !task.virtual).length
            };
        }

        /**
         * What asks for something, the most pressing first; an entry that counts nothing is left out:
         * [{ id, count, tone, items?, reminders? }]. Every id but hours and comments is a tab or a chip of Requests.
         */
        function attention(tasks, context, fresh) {
            const of = (test) => tasks.filter(test);
            const mine = (task) => task.open && !task.virtual;
            const reminders = schedule.logReminders(context);
            const isFresh = fresh || (() => false);
            const seen = new Set();
            const comments = of((task) => task.item.tab !== 'missing' && !requests.isSettled(task.item) && isFresh(task.item))
                .filter((task) => !seen.has(task.key) && seen.add(task.key));
            return [
                { id: 'hours', count: reminders.length, tone: 'danger', reminders },
                { id: 'reopened', count: of((task) => task.item.tab === 'reopened').length, tone: 'danger' },
                { id: 'comments', count: comments.length, tone: 'accent', items: comments.sort(byDue) },
                { id: 'nolog', count: of((task) => task.item.missing === 'log').length, tone: 'warning' },
                { id: 'pending', count: of((task) => task.item.tab === 'pending').length, tone: 'warning' },
                { id: 'noestimate', count: of((task) => mine(task) && !task.estimated).length, tone: 'warning' },
                { id: 'nodue', count: of((task) => mine(task) && !task.date).length, tone: 'neutral' },
                { id: 'nosubtask', count: of((task) => task.item.missing === 'subtask').length, tone: 'neutral' }
            ].filter((entry) => entry.count > 0);
        }

        /**
         * The days of the week of today: [{ date, workday, isToday, logged, planned, limit, state }].
         * A past day counts what was logged; today what was logged and what is still due; a day to
         * come what is due. Without the logs, past days count by due date, as Schedule does.
         */
        function week(tasks, context) {
            const { today, past, settings } = context;
            const monday = schedule.monday(today);
            const onDay = (date) => tasks.filter((task) => task.date === date);
            const sum = (list, name) => round(list.reduce((total, task) => total + task[name], 0));
            const held = new Set(tasks.filter((task) => task.date && schedule.monday(task.date) === monday).map((task) => task.date)
                .concat(Object.keys(past?.hours || {}).filter((date) => schedule.monday(date) === monday)));
            return schedule.columns(monday, settings, held).map((date) => {
                const list = onDay(date);
                const read = schedule.isRead(date, context) || (date === today && Boolean(past));
                const logged = read ? schedule.loggedOn(date, past) : sum(list.filter((task) => !task.open), 'load');
                const planned = date < today ? 0 : sum(list.filter((task) => task.open), 'need');
                const limit = schedule.isWorkday(date, settings) ? schedule.hoursPerDay(settings) : 0;
                return { date, workday: limit > 0, isToday: date === today, isPast: date < today, logged, planned, limit, state: schedule.dayState(round(logged + planned), limit).state };
            });
        }

        /** Open parents I still have work under: [{ parent, open, need, unestimated }], the first due on top. */
        function parents(tasks) {
            const found = new Map();
            tasks.filter((task) => task.open && !task.virtual && task.parent && isOpen(task.parent)).forEach((task) => {
                const own = found.get(task.parent.key) || { parent: task.parent, open: 0, need: 0, unestimated: 0 };
                own.open += 1;
                own.need = round(own.need + task.need);
                if (!task.estimated) own.unestimated += 1;
                found.set(task.parent.key, own);
            });
            return Array.from(found.values()).sort((a, b) => (a.parent.dueDate || '9999').localeCompare(b.parent.dueDate || '9999')
                || a.parent.key.localeCompare(b.parent.key, 'en', { numeric: true }));
        }

        return { onDay, taskOf, focus, numbers, attention, week, parents };
    }

    // ------------------------------------------------------------------ the kept sync

    const VERSION = 1;

    /** What storage held, or null when it is of another Jira address, of an older form, or broken. */
    function readKept(value, base) {
        const ok = value && value.v === VERSION && value.base === base && Array.isArray(value.data?.subtasks) && Array.isArray(value.data?.parents) && Number(value.syncedAt) > 0;
        return ok ? value : null;
    }

    const kept = (base, syncedAt, parts) => Object.assign({ v: VERSION, base, syncedAt }, parts);

    /** Rows as Jira has them now, in the place of the old ones. created and subtaskCount are only in the first read. */
    function merge(data, issues) {
        const fresh = new Map(issues.map((issue) => [issue.key, issue]));
        const each = (list) => list.map((old) => (fresh.has(old.key) ? Object.assign({}, fresh.get(old.key), { created: old.created, subtaskCount: old.subtaskCount }) : old));
        return Object.assign({}, data, { subtasks: each(data.subtasks), parents: each(data.parents) });
    }

    /** times: Map issue key → { spentSeconds }, after a log was written or taken back. */
    const withTimes = (data, times) => Object.assign({}, data, {
        subtasks: data.subtasks.map((issue) => (times.has(issue.key) ? Object.assign({}, issue, { spentSeconds: times.get(issue.key).spentSeconds, loggedHours: times.get(issue.key).spentSeconds / 3600 }) : issue))
    });

    return { create, readKept, kept, merge, withTimes };
});
