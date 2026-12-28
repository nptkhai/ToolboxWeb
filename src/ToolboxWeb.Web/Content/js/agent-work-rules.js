// How the AI work screen (/ai-work.html, docs/AI_WORK_PLAN.md) sorts the issues an AI agent works on:
// what comes next for each, and which of the seven stages it is in. Pure functions: no DOM, no
// requests, so the same file runs in the browser (window.ToolboxAgentWorkRules) and in the tests
// (node --test tests/js/agent-work-rules.test.js).
//
// row:  what the server read from the issue's files (ViewModels/Agents/AgentWorkModels.cs, AgentWorkRow)
// jira: { status, statusCategory } of the last sync, or null when Jira was not read or does not know it
// live: the session that works on the issue now (liveOf, AgentWorkSession), or null
(function (root, factory) {
    'use strict';
    const rules = factory();
    if (typeof module === 'object' && module.exports) module.exports = rules;
    else root.ToolboxAgentWorkRules = rules;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    // Who acts in each stage; the names are in the localization files (AgentWork.Stage.*).
    const STAGES = [
        { id: 'intake', by: 'ai' }, { id: 'analysis', by: 'ai' }, { id: 'direction', by: 'you' }, { id: 'code', by: 'ai' },
        { id: 'verify', by: 'ai' }, { id: 'test', by: 'you' }, { id: 'handover', by: 'you' }
    ];

    const GROUPS = ['you', 'ai', 'check', 'ready', 'drift', 'closed'];

    // What comes next, the most urgent first, and the group it stands in.
    const REASONS = [
        ['ask', 'you'], ['permission', 'you'], ['outside', 'you'], ['stopped', 'you'], ['error', 'you'], ['testfail', 'you'], ['decide', 'you'], ['blocked', 'you'], ['approve', 'you'], ['unread', 'you'],
        ['run', 'ai'], ['queued', 'ai'], ['verify', 'check'], ['test', 'check'], ['handover', 'ready'], ['confirm', 'ready'], ['next', 'ready'], ['drift', 'drift'], ['closed', 'closed']
    ];
    const RANK = new Map(REASONS.map(([reason], index) => [reason, index]));
    const GROUP_OF = new Map(REASONS);

    // Statuses of Jira from "Ready To Test" on, as in jira-request-rules.js for a workflow the catalog does not know.
    const LATER = new Set(['ready to test', 'in testing', 'ready to release', 'ready to verify', 'in verifying']);

    const PRIORITIES = ['blocker', 'highest', 'high', 'medium', 'low', 'minor', 'lowest'];

    const over = (state) => state === 'done' || state === 'skipped';
    const lower = (value) => String(value || '').trim().toLowerCase();
    const openTests = (row) => row.mine - row.minePassed - row.mineFailed;

    /** Jira says the work is finished, or is past the point where code is written. */
    const isClosed = (jira) => jira?.statusCategory === 'done';
    const isLater = (jira) => LATER.has(lower(jira?.status));

    // ------------------------------------------------------------------ sessions of the AI

    const MINUTE = 60000;
    const LIVE = { asking: 'ask', permission: 'permission', running: 'run', background: 'run', failed: 'stopped' };
    const LIVE_ORDER = ['ask', 'permission', 'run', 'stopped'];

    /** A run that was started here (AgentWorkRun) and is not over. */
    const isOpenRun = (run) => !['done', 'failed', 'stopped'].includes(run.state);
    /** What a run changed where it had nothing to change: repositories outside the scope, and the rules all issues share. */
    const strayChanges = (run) => (run.report?.changes || []).filter((x) => x.place === 'outside' || x.place === 'rules');

    function runReason(run) {
        if (isOpenRun(run)) return run.request ? (run.request.questions.length ? 'ask' : 'permission') : run.state === 'queued' ? 'queued' : 'run';
        return strayChanges(run).length ? 'outside' : run.state === 'failed' ? 'stopped' : null;
    }

    /** What a session is worth now: 'ask', 'permission', 'run', 'stopped', or null when it is over or nothing was heard for too long. */
    function liveReason(session, now) {
        if (session.run) return runReason(session.run);
        const quiet = now - new Date(session.lastAt);
        // A build or another agent may take long without a word; everything else reports often.
        const long = session.state === 'background' || (session.last && session.last.ok === null && (session.last.kind === 'run' || session.last.kind === 'agent'));
        const patience = session.state === 'running' && !long ? 15 : session.state === 'running' || session.state === 'background' ? 120 : 12 * 60;
        return quiet <= patience * MINUTE ? LIVE[session.state] || null : null;
    }

    /**
     * The session of an issue that matters most now, or null. A run that was started here goes
     * first (run is set then): while it is not over, and after it until the person saw how it ended.
     */
    function liveOf(sessions, key, now, runs = [], isSeen = () => false) {
        // Newest first: only the last run says how things stand.
        const run = runs.find((x) => x.key === key);
        if (run && runReason(run) && (isOpenRun(run) || !isSeen(run.id))) {
            const own = sessions.filter((x) => x.key === key).sort((a, b) => (a.lastAt < b.lastAt ? 1 : -1))[0];
            return { id: null, last: null, state: 'running', said: null, reason: run.reason, key, lastAt: run.startedAt || run.queuedAt, ...own, steps: run.steps, run };
        }
        return sessions.filter((x) => x.key === key && liveReason(x, now))
            .sort((a, b) => LIVE_ORDER.indexOf(liveReason(a, now)) - LIVE_ORDER.indexOf(liveReason(b, now)) || (a.lastAt < b.lastAt ? 1 : -1))[0] || null;
    }

    /** Other issues the AI writes code for right now in one of the row's repositories: one working copy cannot take two. */
    function busyWith(row, rows, sessions, now, runs = []) {
        return rows.filter((x) => x.key !== row.key && x.sources.some((s) => row.sources.includes(s))
            && (sessions.some((s) => s.key === x.key && liveReason(s, now) && /^4/.test(s.steps || '')) || runs.some((r) => r.key === x.key && isOpenRun(r) && /^4/.test(r.steps)))).map((x) => x.key);
    }

    /**
     * The events of an issue as turns, the newest first: each starts with what the person asked and
     * holds what the AI did for it. Files that were only looked at stand together from the third on.
     */
    function turnsOf(events) {
        const turns = [];
        const open = new Map();
        events.forEach((event) => {
            if (event.kind === 'prompt' || !open.has(event.session)) {
                const turn = { session: event.session, at: event.at, steps: event.kind === 'prompt' ? event.text : '', asked: event.kind === 'prompt', end: null, items: [] };
                open.set(event.session, turn);
                turns.push(turn);
                if (event.kind === 'prompt') return;
            }
            const turn = open.get(event.session);
            if (['stop', 'failed', 'interrupt', 'end'].includes(event.kind)) {
                // The end of a session after its last answer says nothing new.
                if (event.kind !== 'end' || !turn.end) turn.end = event;
                return;
            }
            const looked = event.kind === 'read' || event.kind === 'search';
            const last = turn.items[turn.items.length - 1];
            if (looked && last?.looked) last.events.push(event);
            else turn.items.push({ looked, events: [event] });
        });
        turns.forEach((turn) => { turn.items = turn.items.flatMap((x) => (x.looked && x.events.length < 3 ? x.events.map((e) => ({ looked: false, events: [e] })) : [x])); });
        return turns.reverse();
    }

    /** Why an issue is where it is: the first rule that holds. */
    function reasonOf(row, jira, live, now) {
        const step = row.steps;
        const active = live ? liveReason(live, now || new Date()) : null;
        if (active) return active;
        if (isClosed(jira)) return 'closed';
        if (row.problems.includes('noLog') || row.problems.includes('noSteps')) return 'unread';
        const coded = over(step[4]);
        if (!coded && isLater(jira)) return 'drift';
        if (coded) {
            if (row.mineFailed) return 'testfail';
            if (!over(step[5])) return row.lastFailed ? 'error' : 'verify';
            return openTests(row) ? 'test' : 'handover';
        }
        // Words nobody knows at a step the work has reached: say so instead of guessing the next one.
        if (step[4] === 'unknown' || (over(step[2]) && step[3] === 'unknown') || (over(step[1]) && step[2] === 'unknown')) return 'unread';
        if (row.lastFailed && step[4] !== 'pending') return 'error';
        if (row.waiting) return 'decide';
        if (row.unsettled) return 'confirm';
        if (step[3] === 'ready' || step[3] === 'done') return 'approve';
        // Nothing left to answer and still stopped: the reason is in the log.
        if (step.slice(1, 4).includes('blocked')) return 'blocked';
        return 'next';
    }

    const groupOf = (row, jira, live, now) => GROUP_OF.get(reasonOf(row, jira, live, now));

    /** The stage an issue is in: 0 to 6, 7 when all are behind it. */
    function stageAt(row, jira) {
        const step = row.steps;
        if (over(step[4])) {
            if (!over(step[5])) return isClosed(jira) ? 7 : 4;
            if (openTests(row) || row.mineFailed) return isClosed(jira) ? 7 : 5;
            return isClosed(jira) ? 7 : 6;
        }
        if ((step[3] === 'ready' || step[3] === 'done') && !row.unsettled) return 3;
        if (over(step[2])) return 2;
        return over(step[1]) ? 1 : 0;
    }

    const TONES = { ask: 'you', permission: 'you', outside: 'err', stopped: 'err', error: 'err', testfail: 'err', unread: 'err', decide: 'you', blocked: 'you', approve: 'you', test: 'you', handover: 'you' };

    /** All seven stages: done, you (the person acts), err, next (the AI can go on) or todo. */
    function stagesOf(row, jira, live) {
        const at = stageAt(row, jira);
        const tone = TONES[reasonOf(row, jira, live)] || 'next';
        return STAGES.map((stage, index) => ({ ...stage, now: index === at, state: index < at ? 'done' : index === at ? tone : 'todo' }));
    }

    /** The steps 1 to 3 that are left. */
    const nextSteps = (row) => [1, 2, 3].filter((n) => !over(row.steps[n]));

    /** The short command of the workflow (AGENTS.md of the workspace) for what comes next; empty when the AI has nothing to do. */
    function commandOf(row, jira, live) {
        const head = (row.sources.length ? row.sources.join(',') + ' ' : '') + row.key + ' Bước ';
        switch (reasonOf(row, jira, live)) {
            case 'next': return head + nextSteps(row).join(',');
            case 'decide':
            case 'confirm': return head + '3 confirm';
            case 'approve': return head + '4 approve';
            case 'verify': return head + '5';
            default: return '';
        }
    }

    // ------------------------------------------------------------------ answers to decisions

    // "yes": the proposal; "add": the proposal and the note; "other": the note instead of it;
    // "na": it does not apply, the note says why; "": no answer. The server writes them as the
    // workflow reads them ([x], [ ] and the note; AgentWorkService.AnswerOf).
    const CHOICES = ['yes', 'add', 'other', 'na'];
    const NOT_APPLICABLE = /^(?:not applicable|không áp dụng)\s*[:.–—-]?\s*/i;

    const needsNote = (choice) => choice === 'add' || choice === 'other' || choice === 'na';
    const isSettled = (decision) => decision.status === 'Confirmed' || decision.status === 'Not applicable';

    /** The answer that stands in the file. */
    function answerOf(decision) {
        const note = decision.note || '';
        if (decision.ticked) return { choice: note ? 'add' : 'yes', note };
        // What the AI writes itself when a rejected proposal has no other answer.
        if (!note || (decision.status === 'Rejected' && /^missing replacement answer/i.test(note))) return { choice: '', note: '' };
        return NOT_APPLICABLE.test(note) ? { choice: 'na', note: note.replace(NOT_APPLICABLE, '') } : { choice: 'other', note };
    }

    const isComplete = (answer) => !needsNote(answer.choice) || answer.note.trim() !== '';
    const isSameAnswer = (a, b) => a.choice === b.choice && (!needsNote(a.choice) || a.note.trim() === b.note.trim());

    /** What the person saw when they answered: when it changes, the answer was to another question. */
    const questionMark = (decision) => JSON.stringify([decision.topic, decision.question, decision.proposal, decision.more.map((x) => [x.name, x.value])]);

    /** The same as steps for Toolkit to run ("2,3", "3 confirm", "4 approve", "5"); empty when there is nothing to run. */
    const runSteps = (row, jira, live) => commandOf(row, jira, live).split(' Bước ')[1] || '';

    /** Whole days since the issue's files last changed, by the calendar. */
    function daysSince(changedAt, now) {
        const day = (value) => { const d = new Date(value); return Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()); };
        return Math.max(0, Math.round((day(now) - day(changedAt)) / 86400000));
    }

    const priorityRank = (jira) => { const at = PRIORITIES.indexOf(lower(jira?.priority)); return at < 0 ? PRIORITIES.length : at; };

    /** Most urgent first; within one reason what waits longest, then the higher priority. a, b: { row, jira, live } */
    function compare(a, b) {
        return RANK.get(reasonOf(a.row, a.jira, a.live)) - RANK.get(reasonOf(b.row, b.jira, b.live))
            || (a.row.changedAt < b.row.changedAt ? -1 : a.row.changedAt > b.row.changedAt ? 1 : 0)
            || priorityRank(a.jira) - priorityRank(b.jira)
            || a.row.key.localeCompare(b.row.key, 'en', { numeric: true });
    }

    /**
     * What stands in the way of "Bước 4 approve": [{ id, ok, count, keys }]. shared: other issues
     * whose scope has one of the files; open: files of the scope with changes that are not
     * committed, null while git was not read. busy: issues the AI writes code for in the same
     * repository, null while Claude Code does not report.
     */
    function approvalChecks(row, { shared = [], open = null, scripts = [], busy = null } = {}) {
        const checks = [
            { id: 'decisions', ok: row.unsettled === 0, level: 'danger', count: row.unsettled },
            { id: 'locked', ok: row.locked, level: 'danger', count: row.scope }
        ];
        if (busy !== null) checks.push({ id: 'busy', ok: busy.length === 0, level: 'danger', count: busy.length, keys: busy });
        if (open !== null) checks.push({ id: 'open', ok: open.length === 0, level: 'warning', count: open.length });
        checks.push({ id: 'shared', ok: shared.length === 0, level: 'warning', count: shared.length, keys: shared });
        if (scripts.length) checks.push({ id: 'script', ok: false, level: 'warning', count: scripts.length, keys: scripts });
        return checks;
    }

    return { CHOICES, needsNote, isSettled, answerOf, isComplete, isSameAnswer, questionMark, liveReason, liveOf, isOpenRun, strayChanges, runSteps, busyWith, turnsOf, STAGES, GROUPS, reasonOf, groupOf, stageAt, stagesOf, nextSteps, commandOf, daysSince, compare, approvalChecks, isClosed };
});
