// How the Requests screen (/requests.html) sorts subtasks into its tabs. Pure functions: no DOM,
// no requests, so the same file runs in the browser (window.ToolboxJiraRequestRules) and in the
// tests (node --test tests/js/jira-request-rules.test.js). The rules run in the browser because the web copy keeps the
// Workflow catalog there only. Agreed with the owner on 2026-12-22, docs/REQUESTS_SCREEN_PLAN.md.
(function (root, factory) {
    'use strict';
    const rules = factory();
    if (typeof module === 'object' && module.exports) module.exports = rules;
    else root.ToolboxJiraRequestRules = rules;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    const MILESTONE = 'ready to test';

    // Only for a parent whose workflow the catalog does not know (not synced yet, or no match).
    const LATER_NAMES = new Set(['ready to test', 'in testing', 'ready to release', 'ready to verify', 'in verifying', 'done', 'closed']);
    const TYPES_WITHOUT_MILESTONE = new Set(['epic', 'wbs', 'task', 'build release', 'support']);

    // The life-cycle tabs (each row is in exactly one of them, or rejected), then those that overlap them.
    const LIFECYCLE = ['waiting', 'accepted', 'doing', 'done', 'pending', 'reopened'];
    const TABS = ['all'].concat(LIFECYCLE, ['missing', 'today']);

    const PRIORITIES = ['blocker', 'highest', 'high', 'medium', 'low', 'minor', 'lowest'];

    const lower = (value) => String(value || '').trim().toLowerCase();

    /**
     * Which statuses of a workflow come before "Ready To Test" and which from it on.
     * Before = what can be reached from the "to do" statuses without passing the milestone or a
     * finished status. The order of the list says nothing: Jira does not list the start first,
     * and the workflows have loops (In Testing → Review Code).
     * workflow: { statuses: [{ id, name, category }], transitions: [{ from, to }] }
     * Returns null when the workflow has no such status (Epic, Task, Build Release).
     */
    function milestoneOf(workflow) {
        const statuses = workflow?.statuses || [];
        const milestones = new Set(statuses.filter((s) => lower(s.name) === MILESTONE).map((s) => s.id));
        if (!milestones.size) return null;

        const done = new Set(statuses.filter((s) => s.category === 'done').map((s) => s.id));
        const next = new Map(statuses.map((s) => [s.id, []]));
        (workflow.transitions || []).forEach((t) => next.get(t.from)?.push(t.to));

        const before = new Set();
        const open = statuses.filter((s) => s.category === 'new' && !milestones.has(s.id)).map((s) => s.id);
        while (open.length) {
            const id = open.pop();
            if (before.has(id) || milestones.has(id) || done.has(id) || !next.has(id)) continue;
            before.add(id);
            open.push(...next.get(id));
        }
        const after = new Set(statuses.map((s) => s.id).filter((id) => !before.has(id) && !done.has(id)));
        return { before, after, done };
    }

    /**
     * Where a parent issue stands: "closed" (finished), "after" (Ready To Test or later),
     * "before", or "none" (its workflow has no such status). guessed: told by names, because the
     * catalog has no workflow for it. workflow: as for milestoneOf, or null.
     */
    function stageOf(parent, workflow) {
        if (parent.statusCategory === 'done') return { stage: 'closed', guessed: false, milestone: workflow ? milestoneOf(workflow) : null };
        const own = (workflow?.statuses || []).find((s) => s.id === parent.statusId)
            || (workflow?.statuses || []).find((s) => lower(s.name) === lower(parent.status));
        if (own) {
            const milestone = milestoneOf(workflow);
            if (!milestone) return { stage: 'none', guessed: false, milestone: null };
            return { stage: milestone.before.has(own.id) ? 'before' : 'after', guessed: false, milestone };
        }
        const stage = LATER_NAMES.has(lower(parent.status)) ? 'after'
            : TYPES_WITHOUT_MILESTONE.has(lower(parent.issueType)) ? 'none' : 'before';
        return { stage, guessed: true, milestone: null };
    }

    /**
     * The last time a parent was moved back from Ready To Test or later to a status before it, or
     * null. moves: [{ at, fromId, from, toId, to, by }], oldest first.
     */
    function reopenOf(moves, milestone) {
        const place = (id, name) => {
            if (milestone) return milestone.after.has(id) ? 'after' : milestone.before.has(id) ? 'before' : 'other';
            const n = lower(name);
            // Without a workflow "Done" alone does not prove that the issue was ever tested.
            if (n === 'done' || n === 'closed') return 'other';
            return LATER_NAMES.has(n) ? 'after' : /reject|cancel/.test(n) ? 'other' : 'before';
        };
        let passed = false;
        let back = null;
        (moves || []).forEach((move) => {
            if (place(move.fromId, move.from) === 'after') passed = true;
            const to = place(move.toId, move.to);
            if (to === 'after') {
                passed = true;
                back = null;
            } else if (to === 'before' && passed) {
                back = move;
                passed = false;
            }
        });
        return back;
    }

    const isRejected = (issue) => issue.statusCategory === 'done' && /reject|cancel/i.test(issue.status || '');

    /** When a finished subtask was finished: its last move into the status it is in, else its creation. */
    function finishedAt(subtask, moves) {
        const into = (moves || []).filter((m) => (m.toId && subtask.statusId ? m.toId === subtask.statusId : lower(m.to) === lower(subtask.status)));
        return into.length ? into[into.length - 1].at : (subtask.created || '');
    }

    /**
     * The rows of the screen.
     * data: { subtasks: [issue], parents: [issue], unclaimed: [key], today: "yyyy-MM-dd" };
     *   unclaimed: my open parents without a subtask of mine, however old;
     *   finished (optional): my finished parents without one.
     * workflowOf(parent) → workflow with its statuses, or null.
     * histories: Map issue key → moves; a key that is missing was not read (yet).
     */
    function build(data, workflowOf, histories) {
        const history = histories || new Map();
        const parents = new Map((data.parents || []).map((p) => [p.key, p]));
        const stages = new Map();
        const stage = (parent) => {
            if (!stages.has(parent.key)) stages.set(parent.key, stageOf(parent, workflowOf(parent)));
            return stages.get(parent.key);
        };

        const byParent = new Map();
        (data.subtasks || []).forEach((s) => {
            if (!byParent.has(s.parent)) byParent.set(s.parent, []);
            byParent.get(s.parent).push(s);
        });

        const items = (data.subtasks || []).map((issue) => {
            const parent = parents.get(issue.parent) || null;
            const place = parent ? stage(parent) : null;
            const item = { id: issue.key, virtual: false, issue, parent, stage: place?.stage || null, guessed: Boolean(place?.guessed), milestone: place?.milestone || null, reopen: null, tab: null, rejected: false };
            if (issue.statusCategory !== 'done') {
                item.tab = issue.statusCategory === 'new' ? 'accepted' : 'doing';
            } else if (isRejected(issue)) {
                item.rejected = true;
            } else if (place?.stage !== 'before') {
                item.tab = 'done';
            } else {
                item.tab = 'pending';
                const back = history.has(parent.key) ? reopenOf(history.get(parent.key), place.milestone) : null;
                // Red only when this subtask was finished before the parent came back and nothing was made for it since.
                if (back && history.has(issue.key)
                    && finishedAt(issue, history.get(issue.key)) <= back.at
                    && !byParent.get(issue.parent).some((s) => (s.created || '') >= back.at)) {
                    item.tab = 'reopened';
                    item.reopen = back;
                }
            }
            // Finished, itself or its parent, and nobody logged an hour on it.
            const over = issue.statusCategory === 'done' || (place?.stage === 'closed' && !isRejected(parent));
            item.missing = over && !item.rejected && !(issue.loggedHours > 0) ? 'log' : '';
            return item;
        });

        const virtual = (parent, place, tab, missing) => items.push({ id: 'parent:' + parent.key, virtual: true, issue: parent, parent, stage: place.stage, guessed: place.guessed, milestone: place.milestone, reopen: null, tab, missing, rejected: false });
        (data.unclaimed || []).map((key) => parents.get(key)).forEach((parent) => {
            if (!parent || parent.statusCategory === 'done') return;
            const place = stage(parent);
            // Past Ready To Test there is nothing to pick up any more, but no subtask of mine tells of the work.
            if (place.stage === 'after') virtual(parent, place, 'missing', 'subtask');
            else virtual(parent, place, 'waiting', '');
        });
        (data.finished || []).map((key) => parents.get(key)).forEach((parent) => {
            if (parent && !isRejected(parent)) virtual(parent, stage(parent), 'missing', 'subtask');
        });

        items.forEach((item) => {
            item.today = item.issue.statusCategory !== 'done' && !item.issue.isWaiting
                && Boolean(item.issue.dueDate) && item.issue.dueDate <= data.today;
        });
        return items;
    }

    /** Parents whose history can change a tab: a finished subtask under a parent before Ready To Test. */
    function parentsToCheck(items) {
        return Array.from(new Set(items.filter((i) => i.tab === 'pending' || i.tab === 'reopened').map((i) => i.parent.key)));
    }

    /** Finished subtasks whose own history is needed: their parent did come back. */
    function subtasksToCheck(items, histories) {
        return items
            .filter((i) => (i.tab === 'pending' || i.tab === 'reopened') && histories.has(i.parent.key) && !histories.has(i.issue.key))
            .filter((i) => reopenOf(histories.get(i.parent.key), i.milestone))
            .map((i) => i.issue.key);
    }

    /** Nothing is left to do for it: finished with its parent far enough, or rejected. */
    const isSettled = (item) => item.rejected || item.tab === 'done';

    /** "missing" holds what is finished without a subtask or an hour; its rows of parents are in no other tab. */
    const inTab = (item, tab) => (tab === 'all' ? item.tab !== 'missing' : tab === 'today' ? item.today : tab === 'missing' ? Boolean(item.missing) : item.tab === tab);

    function counts(items) {
        const result = {};
        TABS.forEach((tab) => { result[tab] = items.filter((item) => inTab(item, tab)).length; });
        result.rejected = items.filter((item) => item.rejected).length;
        return result;
    }

    const CHIPS = {
        overdue: (item) => item.issue.daysLate > 0,
        nodue: (item) => item.issue.statusCategory !== 'done' && !item.issue.dueDate,
        noestimate: (item) => !item.virtual && !(item.issue.estimateSeconds > 0),
        rejected: (item) => item.rejected,
        nosubtask: (item) => item.missing === 'subtask',
        nolog: (item) => item.missing === 'log'
    };

    function matches(item, query, chips) {
        if (chips && Array.from(chips).some((chip) => CHIPS[chip] && !CHIPS[chip](item))) return false;
        const words = lower(query).split(/\s+/).filter(Boolean);
        if (!words.length) return true;
        const text = lower([item.issue.key, item.issue.summary, item.parent?.key || item.issue.parent, item.parent?.summary || item.issue.parentSummary].join(' '));
        return words.every((word) => text.includes(word));
    }

    const rank = (priority) => {
        const at = PRIORITIES.indexOf(lower(priority));
        return at < 0 ? PRIORITIES.length : at;
    };

    /** A sorted copy. mode: "due" (no due date last), "priority" (then due) or "updated" (newest first). */
    function sort(items, mode) {
        const due = (a, b) => (a.issue.dueDate || '9999').localeCompare(b.issue.dueDate || '9999');
        const updated = (a, b) => String(b.issue.updated || '').localeCompare(String(a.issue.updated || ''));
        const key = (a, b) => a.id.localeCompare(b.id, 'en', { numeric: true });
        const by = mode === 'priority' ? [(a, b) => rank(a.issue.priority) - rank(b.issue.priority), due, key]
            : mode === 'updated' ? [updated, key] : [due, key];
        return items.slice().sort((a, b) => by.reduce((result, compare) => result || compare(a, b), 0));
    }

    // ---------------------------------------------------------------- status changes

    /** The rows between two rows of a shown list, both included; only the second when the first is not shown. */
    function range(ids, from, to) {
        const a = ids.indexOf(from);
        const b = ids.indexOf(to);
        return a < 0 || b < 0 ? [to] : ids.slice(Math.min(a, b), Math.max(a, b) + 1);
    }

    /**
     * Where several issues can go together, each by its own steps. routesOf(issue) → its routes
     * (jira-move.js), shortest first, or null while they are being read.
     * Returns null while one is being read, else one choice per status name some of them can reach:
     * { name, category, rows: [{ issue, route }], skipped: [{ issue, reason: "there" | "noroute" }] }.
     */
    function moveChoices(issues, routesOf) {
        const all = issues.map((issue) => ({ issue, routes: routesOf(issue) }));
        if (all.some((x) => x.routes === null)) return null;
        const choices = new Map();
        all.forEach(({ routes }) => routes.forEach(({ to }) => {
            if (!choices.has(lower(to.name))) choices.set(lower(to.name), { name: to.name, category: to.category, rows: [], skipped: [] });
        }));
        choices.forEach((choice, name) => all.forEach(({ issue, routes }) => {
            const route = routes.find((x) => lower(x.to.name) === name);
            if (lower(issue.status) === name) choice.skipped.push({ issue, reason: 'there' });
            else if (route) choice.rows.push({ issue, route });
            else choice.skipped.push({ issue, reason: 'noroute' });
        }));
        const stage = { new: 0, indeterminate: 1, done: 2 };
        return Array.from(choices.values()).filter((c) => c.rows.length)
            .sort((a, b) => (stage[a.category] ?? 1) - (stage[b.category] ?? 1));
    }

    /**
     * Moving the parent of a finished subtask on to Ready To Test.
     * siblings: { mine: [issue], others, othersDone } under the parent, or null when not known.
     * Returns null when no route leads there; review: the steps pass Review Code; foreign: the parent
     * is another person's; done / total: its subtasks; ready: every one of them is done.
     */
    function parentPush(item, routes, siblings) {
        const route = (routes || []).find((x) => lower(x.to.name) === MILESTONE);
        if (!route) return null;
        const total = siblings ? siblings.mine.length + siblings.others : null;
        const done = siblings ? siblings.mine.filter((x) => x.statusCategory === 'done').length + siblings.othersDone : null;
        return {
            route,
            review: route.steps.slice(0, -1).some((s) => /\breview code\b|\bcode review\b/i.test(s.status || '')),
            foreign: lower(item.parent.assigneeName) !== lower(item.issue.assigneeName),
            done, total, ready: total !== null && done === total
        };
    }

    // ---------------------------------------------------------------- new subtasks

    /** Why a subtask is made from a row: "accept" (none of mine yet), "redo" (the parent came back) or "add". */
    const subtaskKind = (item) => (item.virtual ? 'accept' : item.tab === 'reopened' ? 'redo' : 'add');

    const plain = (title) => lower(title).replace(/\s+/g, ' ');
    const titleTaken = (title, subtasks) => (subtasks || []).find((s) => plain(s.summary) === plain(title)) || null;

    /**
     * The title a new subtask starts with. redo: the parent's title behind redoPrefix ("[Xử lý lại]"),
     * numbered from the second time on. add: empty when a subtask already has the parent's title.
     */
    function titleFor(kind, parentSummary, subtasks, redoPrefix, maxLength) {
        const summary = String(parentSummary || '').trim();
        if (kind === 'redo') {
            for (let n = 1; ; n++) {
                const prefix = n === 1 ? redoPrefix : redoPrefix.replace(/(\]?)$/, ` ${n}$1`);
                const title = `${prefix} ${summary}`.slice(0, maxLength).trim();
                if (!titleTaken(title, subtasks) || n > 50) return title;
            }
        }
        return kind === 'add' && titleTaken(summary, subtasks) ? '' : summary;
    }

    /** One title per line; twice: titles written more than once; long: titles over maxLength. */
    function titlesOf(text, maxLength) {
        const titles = String(text || '').split(/\r?\n/).map((line) => line.replace(/\s+/g, ' ').trim()).filter(Boolean);
        const seen = new Set();
        const twice = titles.filter((title) => seen.size === seen.add(plain(title)).size);
        return { titles, twice, long: titles.filter((title) => title.length > maxLength) };
    }

    /**
     * An estimate as Jira writes it: "4h", "2h30m" → "2h 30m", "1,5h" → "1h 30m". "" when empty,
     * null when it is not one: a number without a unit is not guessed.
     */
    function estimateOf(value) {
        const text = lower(value).replace(/\s+/g, '').replace(/,/g, '.');
        if (!text) return '';
        const parts = {};
        let rest = text;
        while (rest) {
            const [all, amount, unit] = /^(\d{1,4}(?:\.\d{1,2})?)([wdhm])/.exec(rest) || [];
            // Part of a week or day depends on Jira's hours per day: only hours can have a fraction.
            if (!all || unit in parts || (amount.includes('.') && unit !== 'h')) return null;
            parts[unit] = Number(amount);
            rest = rest.slice(all.length);
        }
        const minutes = Math.round(((parts.h || 0) % 1) * 60) + (parts.m || 0);
        const hours = Math.floor(parts.h || 0);
        const written = [[parts.w, 'w'], [parts.d, 'd'], [hours, 'h'], [minutes, 'm']].filter(([n]) => n > 0).map(([n, unit]) => n + unit).join(' ');
        return written || null;
    }

    /**
     * The route that marks a parent as being worked on (In Developing, or In Progress), or null:
     * only for a parent still at "to do" or in analysis, never one further on (that would move it back).
     */
    function parentStart(parent, routes) {
        if (parent.statusCategory !== 'new' && !/analysis/i.test(parent.status || '')) return null;
        for (const name of ['in developing', 'in progress']) {
            const route = (routes || []).find((x) => lower(x.to.name) === name);
            if (route) return route;
        }
        return null;
    }

    // ---------------------------------------------------------------- logging time

    // The working day, in minutes after midnight: 08:00–12:00 and 13:30–17:30.
    const DAY = { start: 480, breakStart: 720, breakEnd: 810, end: 1050 };

    /**
     * Time spent in seconds: "1h 30m", "1,5h", "90m", "1d" (hoursPerDay hours). 0 when empty, null
     * when it is not a time: a number without a unit is not guessed.
     */
    function secondsOf(value, hoursPerDay) {
        const written = estimateOf(value);
        if (!written) return written === '' ? 0 : null;
        const units = { d: hoursPerDay * 3600, h: 3600, m: 60 };
        const seconds = written.split(' ').reduce((sum, part) => sum + parseInt(part, 10) * units[part.slice(-1)], 0);
        return Number.isFinite(seconds) && seconds <= 86400 ? Math.round(seconds) : null;
    }

    /** "2h 30m" of a number of seconds, as secondsOf reads it. */
    function writtenTime(seconds) {
        const minutes = Math.round(seconds / 60);
        return [[Math.floor(minutes / 60), 'h'], [minutes % 60, 'm']].filter(([n]) => n > 0).map(([n, unit]) => n + unit).join(' ');
    }

    /**
     * The time a new log starts with, as written: the estimate, or what is left of it once something
     * is logged. '' without an estimate, when it is used up, and when it is more than a day.
     */
    function suggestedTime(time) {
        const seconds = time.spentSeconds ? time.remainingSeconds : time.estimateSeconds;
        return seconds >= 60 && seconds <= 86400 ? writtenTime(seconds) : '';
    }

    /** The times always offered for a log, in seconds. */
    const QUICK_TIMES = [1800, 3600, 7200, 14400, 28800];

    /** Minutes after midnight of "8:30", "08h30", "8h", "0830" or "8"; null when it is not a time of day. */
    function minuteOf(value) {
        const [all, hour, minute] = /^(\d{1,2})(?:[:h.]?(\d{2})|h)?$/.exec(lower(value).replace(/\s+/g, '')) || [];
        return all && hour < 24 && (minute || 0) < 60 ? Number(hour) * 60 + Number(minute || 0) : null;
    }

    const clockOf = (minute) => String(Math.floor(minute / 60)).padStart(2, '0') + ':' + String(minute % 60).padStart(2, '0');

    /** When work that starts at a minute ends: the lunch break does not count, except for overtime. */
    function endOf(start, minutes, overtime) {
        if (overtime || start >= DAY.breakStart || start + minutes <= DAY.breakStart) return start + minutes;
        return DAY.breakEnd + minutes - (DAY.breakStart - start);
    }

    const crosses = (a, b) => a.start < b.end && b.start < a.end;

    /** The starts offered in the list of a log, every half hour: the working day, or nearly all day for overtime. */
    function startTimes(overtime) {
        const from = overtime ? 360 : DAY.start;
        const to = overtime ? 1440 : DAY.end;
        return Array.from({ length: (to - from) / 30 }, (_, i) => from + i * 30).filter((at) => overtime || at < DAY.breakStart || at >= DAY.breakEnd);
    }

    /** The first start from a minute on where work of this length meets none of the spans; null when the day has no room. */
    function nextFree(from, minutes, taken, overtime) {
        for (let at = from; at < 1440;) {
            if (!overtime && at >= DAY.breakStart && at < DAY.breakEnd) at = DAY.breakEnd;
            const own = { start: at, end: endOf(at, minutes, overtime) };
            const hit = taken.find((x) => crosses(own, x));
            if (!hit) return at;
            at = Math.ceil(hit.end);
        }
        return null;
    }

    /**
     * Start of each new log, in minutes after midnight: one after the other in the free time of the
     * day, from 08:00 on (overtime: from 17:30 on). A row with its own start keeps it; null when
     * nothing is typed yet or the day is full.
     * rows: [{ seconds, start: minute | null }]; existing: [{ start, seconds }] logs of that day.
     */
    function placeLogs(rows, existing, overtime) {
        const taken = (existing || []).map((x) => ({ start: x.start, end: endOf(x.start, x.seconds / 60, false) }));
        rows.forEach((row) => {
            if (row.start !== null && row.seconds) taken.push({ start: row.start, end: endOf(row.start, row.seconds / 60, overtime) });
        });
        return rows.map((row) => {
            if (row.start !== null) return row.start;
            if (!row.seconds) return null;
            const at = nextFree(overtime ? DAY.end : DAY.start, row.seconds / 60, taken, overtime);
            if (at !== null) taken.push({ start: at, end: endOf(at, row.seconds / 60, overtime) });
            return at;
        });
    }

    /** What takes time on a day: its logs ({ log, start, end }) and the new rows with a time ({ index, start, end }). */
    function spansOf(rows, existing, overtime) {
        return (existing || []).map((x) => ({ log: x, start: x.start, end: endOf(x.start, x.seconds / 60, false) }))
            .concat(rows.map((x, index) => (x.seconds && x.start !== null ? { index, start: x.start, end: endOf(x.start, x.seconds / 60, overtime) } : null)).filter(Boolean));
    }

    /**
     * The rows that share time with something, each with what it meets: [{ index, start, end, hits, free }].
     * hits: of spansOf, the logs of the day and the rows before it (two rows are told once, by the later
     * one); free: the next start where it meets nothing, or null. A row whose start was only placed
     * (placed: true) moves out of the way by itself: free does not count it.
     */
    function clashes(rows, existing, overtime) {
        const spans = spansOf(rows, existing, overtime);
        return spans.filter((x) => !x.log).map((own) => {
            const others = spans.filter((x) => x !== own);
            const hits = others.filter((x) => (x.log || x.index < own.index) && crosses(own, x));
            return { index: own.index, start: own.start, end: own.end, hits, free: hits.length ? nextFree(own.start, rows[own.index].seconds / 60, others.filter((x) => x.log || !rows[x.index].placed), overtime) : null };
        }).filter((x) => x.hits.length);
    }

    /**
     * The due date a parent gets when time is logged on its subtasks, or null to leave it as it is.
     * current: its own; logged: the days of the logs; open: the due dates (or null) of its subtasks
     * that stay open after this; moved: a due date of those subtasks changes with the log.
     * It is the last day of the logs, or of what is still open. It goes back to an earlier day only
     * when a subtask's date changed and nothing is left to do.
     */
    function parentDueAfter({ current, logged, open, moved }) {
        if (!logged.length) return null;
        const to = logged.concat(open.filter(Boolean)).sort().pop();
        if (!current || current < to) return to;
        return current > to && moved && !open.length ? to : null;
    }

    /**
     * Shares a time among rows by their weights (an estimate; 0 when there is none: it counts as an
     * average one), in quarters of an hour. The parts add up to the total; when there are fewer
     * quarters than rows, the rows with the smallest weight get nothing.
     */
    function shareTime(total, weights) {
        const step = 900;
        const known = weights.filter((x) => x > 0);
        const average = known.length ? known.reduce((sum, x) => sum + x, 0) / known.length : 1;
        const all = weights.map((x) => (x > 0 ? x : average));
        const sum = all.reduce((a, b) => a + b, 0);
        const units = Math.floor(total / step);
        const byWeight = all.map((_, i) => i).sort((a, b) => all[b] - all[a] || a - b);
        // One quarter each first, the rest by weight, what rounding left over to the largest remainders.
        const base = Math.min(units, all.length);
        const parts = all.map((_, i) => (byWeight.indexOf(i) < base ? 1 : 0));
        const ideal = all.map((x) => (units * x) / sum);
        for (let left = units - base; left > 0; left--) {
            const next = byWeight.reduce((best, i) => (ideal[i] - parts[i] > ideal[best] - parts[best] + 1e-9 ? i : best));
            parts[next]++;
        }
        const seconds = parts.map((x) => x * step);
        seconds[byWeight[0]] += total - units * step;
        return seconds;
    }

    /**
     * Working time a subtask spent in progress, in seconds: { total, onDay }. Only 08:00–12:00 and
     * 13:30–17:30 of Monday to Friday count; onDay is the part on until.date that no log covers yet.
     * moves: its status changes, [{ at, … }]; isActive(move): whether the status it went to is work.
     * until: { date: "yyyy-MM-dd", minute }.
     */
    function workedTime(moves, isActive, until, existing) {
        const minuteAt = (at) => Date.parse(String(at).slice(0, 16) + 'Z') / 60000;
        const end = minuteAt(until.date + 'T00:00') + until.minute;
        const sorted = (moves || []).map((move) => ({ at: minuteAt(move.at), active: isActive(move) })).sort((a, b) => a.at - b.at);
        const spans = sorted.map((x, i) => ({ start: x.at, end: Math.min(end, i + 1 < sorted.length ? sorted[i + 1].at : end), active: x.active })).filter((x) => x.active && x.end > x.start);
        const day = minuteAt(until.date + 'T00:00');
        const taken = (existing || []).map((x) => ({ start: day + x.start, end: day + endOf(x.start, x.seconds / 60, false) }));
        let total = 0;
        let onDay = 0;
        spans.forEach((span) => {
            for (let from = Math.max(Math.floor(span.start / 1440), end / 1440 - 60 | 0) * 1440; from < span.end; from += 1440) {
                // 1 January 1970 was a Thursday.
                const weekday = (from / 1440 + 4) % 7;
                if (weekday === 0 || weekday === 6) continue;
                [[DAY.start, DAY.breakStart], [DAY.breakEnd, DAY.end]].forEach(([a, b]) => {
                    const start = Math.max(span.start, from + a);
                    const stop = Math.min(span.end, from + b);
                    if (stop <= start) return;
                    total += stop - start;
                    if (from !== day) return;
                    for (let minute = start; minute < stop; minute++) if (!taken.some((x) => minute >= x.start && minute < x.end)) onDay++;
                });
            }
        });
        return { total: total * 60, onDay: onDay * 60 };
    }

    /** Finishing a subtask asks for its hours first; rejecting or cancelling one does not. */
    const asksForLog = (choice) => choice.category === 'done' && !isRejected({ statusCategory: 'done', status: choice.name });

    return {
        secondsOf, writtenTime, suggestedTime, QUICK_TIMES, minuteOf, clockOf, endOf, startTimes, placeLogs, spansOf, clashes, parentDueAfter, shareTime, workedTime, asksForLog,
        subtaskKind, titleTaken, titleFor, titlesOf, estimateOf, parentStart,
        TABS, LIFECYCLE, milestoneOf, stageOf, reopenOf, finishedAt, build, parentsToCheck, subtasksToCheck, isSettled, inTab, counts, CHIPS, matches, sort, range, moveChoices, parentPush
    };
});
