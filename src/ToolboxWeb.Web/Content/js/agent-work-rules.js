// How the AI work screen (/ai-work.html, docs/AI_WORK_PLAN.md) sorts the issues an AI agent works on:
// what comes next for each, and which of the seven stages it is in. Pure functions: no DOM, no
// requests, so the same file runs in the browser (window.ToolboxAgentWorkRules) and in the tests
// (node --test tests/js/agent-work-rules.test.js).
//
// row:  what the server read from the issue's files (ViewModels/Agents/AgentWorkModels.cs, AgentWorkRow)
//       isNew: Jira has it, but there are no files yet (newRow); closedAt: the person is done with it
// jira: { status, statusCategory } of the last sync, { gone: true } when Jira was asked and has no such
//       issue (or does not show it), or null when Jira was not read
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

    // The workflows (Infrastructure/Agents/AgentWorkflow.cs): which of their steps stands for what. Steps
    // are counted from 1; labels are what the person and the prompts call them. 0: the workflow has none.
    // before: the steps up to the approval; confirm: takes the answers over; ask: asks back about a
    // question; handover: writes the texts for the commit. shown: which of the seven stages each step
    // the person sees stands for; without it the stages themselves are shown.
    const WORKFLOWS = {
        docs: { labels: ['1', '2', '3', '4', '5'], before: [1, 2, 3], intake: 1, analysis: 2, questions: 3, plan: 3, code: 4, verify: 5, handover: 0, confirm: '3 confirm', approve: '4 approve', ask: '' },
        six: {
            folder: 'prompts-6-buoc', labels: ['1', '2', '3', '4', '5', '6'], before: [1, 2, 3], intake: 1, analysis: 2, questions: 2, plan: 3, code: 4, verify: 5, handover: 6, confirm: '3', approve: '4 approve', ask: '2 ask',
            shown: [['1', [0]], ['2', [1]], ['3', [2]], ['4', [3]], ['5', [4, 5]], ['6', [6]]]
        },
        three: {
            folder: 'prompts-3-buoc', labels: ['1', '2a', '2b', '3'], before: [1, 2], intake: 1, analysis: 2, questions: 2, plan: 2, code: 3, verify: 0, handover: 4, confirm: '2a', approve: '2b approve', ask: '2a ask',
            shown: [['1', [0]], ['2a', [1, 2]], ['2b', [3]], ['2c', [4, 5]], ['3', [6]]]
        }
    };
    const flowOf = (row) => WORKFLOWS[row.workflow] || WORKFLOWS.docs;
    /** The state of the step that stands for 'intake', 'analysis', 'questions', 'plan', 'code', 'verify' or 'handover'. */
    const stateAt = (row, name) => row.steps[flowOf(row)[name]];
    const stepOf = (flow, order) => flow.labels.indexOf(order.split(' ')[0].split(',').pop()) + 1;

    const GROUPS = ['you', 'ai', 'check', 'ready', 'new', 'drift', 'closed'];

    // What comes next, the most urgent first, and the group it stands in.
    const REASONS = [
        ['ask', 'you'], ['permission', 'you'], ['outside', 'you'], ['stopped', 'you'], ['error', 'you'], ['mismatch', 'you'], ['testfail', 'you'], ['decide', 'you'], ['result', 'you'], ['blocked', 'you'], ['approve', 'you'], ['unread', 'you'],
        ['run', 'ai'], ['queued', 'ai'], ['verify', 'check'], ['test', 'check'], ['prepare', 'ready'], ['handover', 'ready'], ['confirm', 'ready'], ['next', 'ready'], ['start', 'new'], ['drift', 'drift'], ['passed', 'drift'], ['settled', 'closed'], ['gone', 'closed'], ['closed', 'closed']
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
            // What an older session did last says nothing of a run that has only begun.
            const isOwn = (x) => x.key === key && !(run.startedAt && x.startedAt && new Date(x.startedAt) < new Date(run.startedAt));
            const own = sessions.filter(isOwn).sort((a, b) => (a.lastAt < b.lastAt ? 1 : -1))[0];
            return { id: null, last: null, state: 'running', said: null, reason: run.reason, key, lastAt: run.startedAt || run.queuedAt, ...own, steps: run.steps, run };
        }
        return sessions.filter((x) => x.key === key && liveReason(x, now))
            .sort((a, b) => LIVE_ORDER.indexOf(liveReason(a, now)) - LIVE_ORDER.indexOf(liveReason(b, now)) || (a.lastAt < b.lastAt ? 1 : -1))[0] || null;
    }

    /** Other issues the AI writes code for right now in one of the row's repositories: one working copy cannot take two. */
    function busyWith(row, rows, sessions, now, runs = []) {
        return rows.filter((x) => x.key !== row.key && x.sources.some((s) => row.sources.includes(s))
            && (sessions.some((s) => s.key === x.key && liveReason(s, now) && /approve/.test(s.steps || '')) || runs.some((r) => r.key === x.key && isOpenRun(r) && /approve/.test(r.steps)))).map((x) => x.key);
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

    /** The row of an issue the AI has not begun with: nothing but what Jira says and the person chose. */
    function newRow(key, title, choice, workflow) {
        const flow = [choice?.workflow, workflow].find((x) => WORKFLOWS[x]) || 'six';
        return {
            key, title, workflow: flow, sources: choice?.sources || [], changedAt: null, steps: Array(WORKFLOWS[flow].labels.length + 1).fill('pending'), isNew: true, closedAt: choice?.closedAt || null,
            decisions: 0, waiting: 0, unsettled: 0, mine: 0, minePassed: 0, mineFailed: 0, criteria: 0, scope: 0, locked: false, lastFailed: false, problems: []
        };
    }

    /**
     * What the screen lists: the issues that have files, and those Jira listed (listed) without any.
     * With a query (only) just what it found.
     */
    function mergeRows(files, listed, titles, choices, workflow, only) {
        const own = files.filter((x) => !only || listed.includes(x.key)).map((x) => ({ ...x, sources: x.sources.length ? x.sources : choices[x.key]?.sources || [], isNew: false, closedAt: choices[x.key]?.closedAt || null }));
        const have = new Set(files.map((x) => x.key));
        return own.concat(listed.filter((key) => !have.has(key)).map((key) => newRow(key, titles[key] || '', choices[key], workflow)));
    }

    const isPlanned = (row) => ['ready', 'done'].includes(stateAt(row, 'plan'));

    /** The AI has checked it; a workflow without a check of its own leaves that to the person. */
    const isVerified = (row) => !flowOf(row).verify || over(stateAt(row, 'verify'));

    /** Why an issue is where it is: the first rule that holds. */
    function reasonOf(row, jira, live, now) {
        const flow = flowOf(row);
        const code = stateAt(row, 'code');
        const active = live ? liveReason(live, now || new Date()) : null;
        if (active) return active;
        if (row.closedAt) return 'settled';
        if (jira?.gone) return 'gone';
        if (isClosed(jira)) return 'closed';
        if (row.isNew) return isLater(jira) ? 'passed' : 'start';
        if (row.problems.includes('noLog') || row.problems.includes('noSteps')) return 'unread';
        const coded = over(code);
        if (!coded && isLater(jira)) return 'drift';
        // In Jira it is with the testers: what the log still says of a check is history (owner, 2026-12-30).
        if (coded && isLater(jira)) return openTests(row) || row.mineFailed ? 'test' : 'handover';
        if (coded) {
            if (row.mineFailed) return 'testfail';
            // It stops there when a criterion is not met; running the same check again would say the same.
            if (!isVerified(row)) return row.lastFailed ? 'error' : flow.handover && stateAt(row, 'verify') === 'blocked' ? 'mismatch' : 'verify';
            if (!flow.verify && row.lastFailed) return 'error';
            if (openTests(row)) return 'test';
            return flow.handover && !over(stateAt(row, 'handover')) ? 'prepare' : 'handover';
        }
        // Words nobody knows at a step the work has reached: say so instead of guessing the next one.
        if (code === 'unknown' || flow.before.some((n) => n > 1 && over(row.steps[n - 1]) && row.steps[n] === 'unknown')) return 'unread';
        if (row.lastFailed && code !== 'pending') return 'error';
        if (row.waiting) return 'decide';
        if (row.unsettled) return 'confirm';
        if (isPlanned(row)) return 'approve';
        // No question is open: it waits for what a script finds.
        if (flow === WORKFLOWS.three && row.steps[flow.plan] === 'blocked') return 'result';
        // Nothing left to answer and still stopped: the reason is in the log.
        if (flow.before.some((n) => row.steps[n] === 'blocked')) return 'blocked';
        return 'next';
    }

    const groupOf = (row, jira, live, now) => GROUP_OF.get(reasonOf(row, jira, live, now));

    /** The stage an issue is in: 0 to 6, 7 when all are behind it. */
    function stageAt(row, jira) {
        if (over(stateAt(row, 'code'))) {
            if (!isVerified(row) && !isLater(jira)) return isClosed(jira) ? 7 : 4;
            if (openTests(row) || row.mineFailed) return isClosed(jira) ? 7 : 5;
            return isClosed(jira) ? 7 : 6;
        }
        if (isPlanned(row) && !row.unsettled) return 3;
        if (over(stateAt(row, 'analysis'))) return 2;
        return over(stateAt(row, 'intake')) ? 1 : 0;
    }

    const TONES = { ask: 'you', permission: 'you', outside: 'err', stopped: 'err', error: 'err', mismatch: 'err', testfail: 'err', unread: 'err', decide: 'you', result: 'you', blocked: 'you', approve: 'you', test: 'you', handover: 'you' };

    /** All seven stages: done, you (the person acts), err, next (the AI can go on) or todo. */
    function stagesOf(row, jira, live) {
        const at = stageAt(row, jira);
        const tone = TONES[reasonOf(row, jira, live)] || 'next';
        return STAGES.map((stage, index) => ({ ...stage, now: index === at, state: index < at ? 'done' : index === at ? tone : 'todo' }));
    }

    /** The steps as the person counts them, [{ label, state, now, by }]; null when the stages say it. */
    function shownOf(row, jira, live) {
        const flow = flowOf(row);
        if (!flow.shown) return null;
        const stages = stagesOf(row, jira, live);
        return flow.shown.map(([label, own]) => {
            const mine = own.map((n) => stages[n]);
            const now = mine.find((x) => x.now);
            return { label, now: Boolean(now), state: now ? now.state : mine.every((x) => x.state === 'done') ? 'done' : 'todo', by: (now || mine[mine.length - 1]).by };
        });
    }

    /** The steps before the approval that are left. One whose status is not clear is behind when a later one is done. */
    const nextSteps = (row) => {
        const before = flowOf(row).before;
        return before.filter((n) => !over(row.steps[n]) && !(row.steps[n] === 'unknown' && before.some((later) => later > n && over(row.steps[later]))));
    };

    /** What Toolkit runs for what comes next ("2", "3 confirm", "4 approve"): one step; empty when the AI has nothing to do. */
    function runSteps(row, jira, live) {
        const flow = flowOf(row);
        const label = (n) => (n ? flow.labels[n - 1] : '');
        switch (reasonOf(row, jira, live)) {
            case 'start':
            case 'passed':
            case 'next': return label(nextSteps(row)[0]);
            case 'decide':
            case 'confirm': return flow.confirm;
            case 'result': return label(flow.plan);
            // In Docs-as-State the log says what to do.
            case 'blocked': return flow === WORKFLOWS.docs ? '' : label(flow.before.find((n) => row.steps[n] === 'blocked'));
            case 'approve': return flow.approve;
            case 'verify': return label(flow.verify);
            case 'prepare': return label(flow.handover);
            default: return '';
        }
    }

    // What the bar of an issue starts; the approval has a dialog of its own, and answers come before "decide" goes on.
    const FROM_BAR = ['start', 'passed', 'next', 'confirm', 'result', 'blocked', 'verify', 'prepare'];

    /**
     * What the bar offers: { order, step, max, left }, or null. max: how many steps there are from this
     * one to the end; left: how many a batch still has to go (target: its last step), 0 without one.
     */
    function barOf(row, jira, live, target) {
        const order = FROM_BAR.includes(reasonOf(row, jira, live)) ? runSteps(row, jira, live) : '';
        if (!order) return null;
        const flow = flowOf(row);
        const step = stepOf(flow, order);
        return { order, step, max: flow.labels.length - step + 1, left: target >= step ? target - step + 1 : 0 };
    }

    /** The same as the workflow's command, to paste into Claude Code (AGENTS.md of the workspace; README.md of the prompts). */
    function commandOf(row, jira, live) {
        const flow = flowOf(row);
        // Docs-as-State takes the steps before the approval in one go.
        const steps = flow === WORKFLOWS.docs && ['start', 'next'].includes(reasonOf(row, jira, live)) ? nextSteps(row).join(',') : runSteps(row, jira, live);
        const repos = row.sources.join(',');
        if (!steps) return '';
        return flow.folder ? `Làm theo TASK\\${flow.folder}: ${row.key}${repos ? `, repo ${repos}` : ''}, bước ${steps}` : `${repos ? repos + ' ' : ''}${row.key} Bước ${steps}`;
    }

    /**
     * Whether the AI can be sent to repair what a check, a test or the person found, within the
     * approved scope. In Docs-as-State it is said in Claude Code.
     */
    const canRepair = (row, reason) => flowOf(row) !== WORKFLOWS.docs && row.locked && ['error', 'mismatch', 'testfail', 'test', 'prepare', 'handover'].includes(reason);

    /** A proposed subtask that is too long for a day, or says no hours. */
    const MAX_HOURS = 8;
    const isTooLong = (x) => !(x.hours > 0) || x.hours > MAX_HOURS;

    /**
     * The proposed subtasks against those Jira has. A title that begins with the key of a subtask asks
     * for that one's hours (kind "estimate"); any other is a new one, unless its title is there already.
     * made: proposed title → the key made from it, for one that got another title or was split.
     * done: the key it has in Jira, when nothing is left to do for it.
     */
    function proposedRows(proposed, subtasks, made) {
        const same = (a, b) => a.trim().toLowerCase() === b.trim().toLowerCase();
        return (proposed || []).map((x) => {
            const [, key, rest] = /^[`[]?([A-Z][A-Z0-9_]*-\d+)[`\]]?[\s:–-]*(.*)$/s.exec(x.title.trim()) || [];
            const named = key && subtasks.find((s) => s.key === key);
            const twin = named || subtasks.find((s) => same(s.summary, x.title) || s.key === made?.[x.title]);
            const isDone = named ? named.estimateHours > 0 : Boolean(twin);
            return {
                source: x.title, kind: named ? 'estimate' : 'new', key: named ? key : '', title: named ? rest || named.summary : x.title.trim(), work: x.work || '', hours: x.hours ?? '',
                done: isDone ? twin.key : '', on: !isDone && (!named || Boolean(named.mine)), due: named?.dueDate || '', isDated: Boolean(named?.dueDate)
            };
        });
    }

    /** A row that is too long in as few parts as fit a day each, in quarters of an hour. */
    function splitRow(row, hours, name) {
        const count = Math.ceil(hours / MAX_HOURS);
        const part = Math.ceil((hours / count) * 4) / 4;
        return Array.from({ length: count }, (_, n) => ({ ...row, title: `${row.title.trim()} ${name.replace('{0}', n + 1)}`, hours: Math.round(Math.min(part, hours - part * n) * 100) / 100, due: '' }));
    }

    /**
     * Which issues are done after their subtasks were logged or moved. rows: { key, written, left };
     * own: the person's subtasks with their parents. One row left behind keeps its issue open.
     */
    function settledIssues(rows, own) {
        const parentOf = (key) => own.find((x) => x.key === key)?.parent;
        const of = (list) => [...new Set(list.map((x) => parentOf(x.key)).filter(Boolean))];
        const left = of(rows.filter((x) => x.left));
        return { done: of(rows.filter((x) => x.written)).filter((x) => !left.includes(x)), left };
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

    /** Whole days since the issue's files last changed, by the calendar. */
    function daysSince(changedAt, now) {
        const day = (value) => { const d = new Date(value); return Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()); };
        return changedAt ? Math.max(0, Math.round((day(now) - day(changedAt)) / 86400000)) : 0;
    }

    // What the person or the AI touched lately is what is being worked on.
    const FRESH_DAYS = 3;
    const isFresh = (row, now) => Boolean(row.changedAt) && daysSince(row.changedAt, now) <= FRESH_DAYS;
    const URGENT = ['ask', 'permission', 'outside', 'stopped'];

    const priorityRank = (jira) => { const at = PRIORITIES.indexOf(lower(jira?.priority)); return at < 0 ? PRIORITIES.length : at; };

    /**
     * What the AI waits for now goes first, then what was worked on in the last days (the newest on top),
     * then the most urgent: within one reason what waits longest, then the higher priority. Issues nobody
     * began with stand by their due date. a, b: { row, jira, live }
     */
    function compare(a, b, now = new Date()) {
        const [ra, rb] = [reasonOf(a.row, a.jira, a.live, now), reasonOf(b.row, b.jira, b.live, now)];
        const [fa, fb] = [isFresh(a.row, now), isFresh(b.row, now)];
        const at = (x) => x.row.changedAt || '';
        const due = (x) => x.jira?.dueDate || '9999';
        return URGENT.includes(rb) - URGENT.includes(ra)
            || (fa || fb ? fb - fa || at(b).localeCompare(at(a)) : 0)
            || RANK.get(ra) - RANK.get(rb)
            || (a.row.isNew && b.row.isNew ? due(a).localeCompare(due(b)) : at(a).localeCompare(at(b)))
            || priorityRank(a.jira) - priorityRank(b.jira)
            || a.row.key.localeCompare(b.row.key, 'en', { numeric: true });
    }

    /**
     * What stands in the way of the approval: [{ id, ok, count, keys }]. shared: other issues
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

    // ------------------------------------------------------------------ the two workflows side by side

    // Which side is better when a figure is smaller (-1) or larger (1); 0 says nothing by itself.
    const FIGURES = [
        ['coded', 0, (x) => [x.coded, x.issues]], ['wait', -1, (x) => x.waitHours], ['work', -1, (x) => x.workMinutes], ['repeats', -1, (x) => x.repeats],
        ['stray', -1, (x) => (x.timed ? x.stray / x.timed : null)], ['questions', -1, (x) => x.questions], ['agreed', 0, (x) => [x.agreed, x.settled]],
        ['verified', 1, (x) => [x.verified, x.coded]], ['tests', 1, (x) => [x.testsDone, x.tests]], ['cost', -1, (x) => x.cost]
    ];
    const shareOf = (value) => (Array.isArray(value) ? (value[1] ? value[0] / value[1] : null) : value);

    /**
     * The rows of the comparison: [{ id, values, better }]. better is the index of the best side among
     * those with enough verified issues; null while there are not two of them, or nobody leads.
     */
    function figuresOf(sides, enough) {
        return FIGURES.map(([id, direction, read]) => {
            const values = sides.map(read);
            const known = values.map((x, n) => ({ n, value: shareOf(x) })).filter((x) => sides[x.n].verified >= enough && x.value != null);
            const best = known.sort((a, b) => (b.value - a.value) * direction);
            return { id, values, better: !direction || best.length < 2 || best[0].value === best[1].value ? null : best[0].n };
        });
    }

    return { WORKFLOWS, flowOf, stateAt, stepOf, canRepair, figuresOf, CHOICES, needsNote, isSettled, answerOf, isComplete, isSameAnswer, questionMark, liveReason, liveOf, isOpenRun, strayChanges, runSteps, busyWith, turnsOf, STAGES, GROUPS, reasonOf, groupOf, stageAt, stagesOf, shownOf, nextSteps, barOf, MAX_HOURS, isTooLong, proposedRows, splitRow, settledIssues, newRow, mergeRows, commandOf, daysSince, compare, approvalChecks, isClosed, isLater };
});
