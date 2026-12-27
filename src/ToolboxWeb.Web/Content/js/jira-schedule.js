// Schedule screen (/schedule.html, Views/JiraSchedule/Index.cshtml): my open subtasks on the days of
// a week. The due date of a subtask is its day, so the plan is what Jira holds plus a draft.
// - GET /JiraSchedule/Data gives my subtasks, their parents and my parents without a subtask of mine.
// - Dragging, the menu, the keys and the two ways of planning (jira-schedule-plan.js) only change the
//   draft (state.draft), which can be undone; jira-schedule-save.js shows every change and writes it.
// - What a day holds, what may move and where is in jira-schedule-rules.js.
// - Status changes and work logs are the Requests screen's (jira-move.js, jira-worklog.js): each is
//   confirmed in its own dialog and written at once.
// - The tabs in the side panel (the subtask, its parent, workflow) with files and comments are
//   Content/js/jira-issue-view.js.
// - Cards ticked on any day are logged and moved together: each log goes to the day of its card.
// - A past day shows what was really logged (GET /JiraSchedule/Past, read after the board). While
//   hours are missing and a log still goes there it takes work again: a task put there ("placed")
//   waits for its log, is written by the log dialog only, and never by jira-schedule-save.js.
//   jira-schedule-fill.js offers what may have been done that day.
// Locks and settings stay in this browser. Nothing reloads on a timer.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-sch-page]');
    const J = window.ToolboxJira;
    const catalog = window.ToolboxJiraCatalog;
    const rules = window.ToolboxJiraScheduleRules;
    const requestRules = window.ToolboxJiraRequestRules;
    if (!root || !J || !catalog || !rules || !requestRules || !window.ToolboxJiraIssueView) {
        return;
    }

    const config = J.parseJsonScript('jira-schedule-config') || {};
    const text = config.text || {};
    const find = (name) => document.querySelector(`[data-sch-${name}]`);
    const els = {
        week: find('week'), load: find('week-load'), prev: find('prev'), next: find('next'), today: find('today'), weeks: find('weeks'), refresh: find('refresh'), settings: find('settings'), unlockAll: find('unlock-all'),
        compact: find('compact'), auto: find('auto'), notes: find('notes'), summary: find('summary'), body: find('body'), search: find('search'), pool: find('pool'), poolCount: find('pool-count'),
        poolToggle: find('pool-toggle'), days: find('days'), board: find('board'), bar: find('bar'), barText: find('bar-text'), undo: find('undo'), discard: find('discard'), save: find('save'), logPlaced: find('log-placed'),
        drawer: document.getElementById('sch-drawer'), drawerTitle: find('drawer-title'), drawerBody: find('drawer-body'), live: find('live'), bulk: find('bulk')
    };

    // Dialogs and side panels paint under the backdrop inside .app-shell: they live in <body>.
    const host = document.createElement('div');
    host.className = 'content-area tbx-modal-host';
    document.querySelectorAll('[data-sch-layer]').forEach((layer) => host.appendChild(layer));
    document.body.appendChild(host);

    const POOL = ['late', 'nodate', 'waiting'];
    const WEEKS_BACK = 4;
    const WEEKS_AHEAD = 12;
    const UNDO_STEPS = 50;

    const state = {
        prefs: loadPrefs(),
        status: 'loading',      // loading | ready | error
        error: '',
        data: null,
        rows: [],               // the rows of jira-request-rules.js: an issue with its parent
        today: '',
        week: null,             // Monday of the week on show
        day: null,              // the day on show on a phone
        draft: new Map(),       // task id → { date?: iso | null, estimate?: hours }
        history: [],            // earlier drafts, for undo
        summary: null,          // what the last plan did: { message, left, notes }
        query: '',
        selected: null,
        checked: new Set(),     // ids of the cards ticked to log or move together, on any week
        dragging: null,
        token: 0,
        loadedAt: null,
        past: null,             // rules.pastOf: what was logged, and how far back a log goes; null until it is read
        pastStatus: 'loading',  // loading | ready | error
        settled: new Set()      // ids just logged: what the draft said of their past day is done
    };

    /** What the rules need to judge a day. */
    const dayContext = () => ({ settings: state.prefs.settings, today: state.today, past: state.past });

    // ------------------------------------------------------------------ helpers

    const esc = J.escapeHtml;
    const fmt = J.template;
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
    const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
    const hours = (value) => J.displayHours(rules.round(value));
    const notify = (message, tone) => window.Toolbox?.notify?.(message, tone || 'info');
    const request = (url, body) => J.request(url, body, config);
    const keyLink = (key, inRow) => J.keyLink(key, config.browseBase, text.OpenInJira, inRow);
    const dayDate = (iso) => J.dates.parseIsoDate(iso);
    const locale = window.Toolbox?.format?.locale || 'vi-VN';
    const vietnamese = locale.toLowerCase().startsWith('vi');
    const longDay = new Intl.DateTimeFormat(locale, { weekday: 'long' });
    // Vietnamese keeps the usual short names T2…CN.
    const shortDay = (iso) => (vietnamese ? ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN'][rules.weekday(iso) - 1] : new Intl.DateTimeFormat(locale, { weekday: 'short' }).format(dayDate(iso)));
    const dayName = (iso) => `${shortDay(iso)} ${J.shortDate(dayDate(iso))}`;
    const fullDay = (iso) => `${longDay.format(dayDate(iso))}, ${J.displayDate(iso)}`;
    const narrow = window.matchMedia('(max-width: 899.98px)');

    /** The minute of the day it is now, in the app time zone. */
    function minuteNow() {
        const parts = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: document.documentElement.dataset.timeZone || undefined }).format(new Date());
        return requestRules.minuteOf(parts) || 0;
    }

    function loadPrefs() {
        let saved = {};
        try {
            saved = JSON.parse(window.localStorage.getItem(config.storageKey) || 'null') || {};
        } catch (error) {
            // A browser without storage starts from the defaults.
        }
        const today = J.dates.formatIsoDate(J.dates.today());
        return {
            settings: rules.normalise(saved.settings, today),
            order: rules.normaliseOrder(saved.order),
            locks: Array.isArray(saved.locks) ? saved.locks.filter((x) => typeof x === 'string') : [],
            closed: Array.isArray(saved.closed) ? saved.closed.filter((x) => POOL.includes(x)) : [],
            keepDated: Boolean(saved.keepDated),
            skipEarlier: Boolean(saved.skipEarlier),
            compact: saved.compact === 'over' ? 'over' : 'all',
            withLate: saved.withLate !== false
        };
    }

    function savePrefs() {
        try {
            window.localStorage.setItem(config.storageKey, JSON.stringify(state.prefs));
        } catch (error) {
            // Only a convenience.
        }
    }

    // ------------------------------------------------------------------ tasks

    function workflowOf(parent) {
        const { workflow } = catalog.workflowFor(parent.project, parent.issueTypeId || parent.issueType);
        return workflow ? { statuses: catalog.statusesOf(workflow), transitions: workflow.transitions || [] } : null;
    }

    /** A row of the Requests rules as a task of jira-schedule-rules.js, with the draft on top of what Jira holds. */
    function taskOf(row, draft) {
        const { issue, parent, virtual } = row;
        const own = draft.get(row.id) || {};
        const open = virtual || issue.statusCategory !== 'done';
        const jiraDate = virtual ? null : issue.dueDate || null;
        const jiraEstimate = virtual ? null : issue.estimateHours || null;
        const estimate = own.estimate ?? jiraEstimate;
        const logged = virtual ? 0 : issue.loggedHours || 0;
        const task = {
            id: row.id, key: issue.key, row, issue, parent, virtual, open, jiraDate, jiraEstimate, estimate, logged,
            project: issue.project, title: issue.summary,
            date: own.date !== undefined ? own.date : jiraDate,
            need: open ? J.remainingHours({ estimateHours: estimate, loggedHours: logged }) : 0,
            load: J.loadHours({ statusTone: open ? 'todo' : 'done', estimateHours: estimate, loggedHours: logged }),
            estimated: estimate > 0,
            doing: !virtual && issue.statusCategory === 'indeterminate',
            todo: virtual || issue.statusCategory === 'new',
            waiting: !virtual && issue.isWaiting,
            locked: open && !virtual && state.prefs.locks.includes(row.id),
            priority: issue.priority,
            parentKey: parent?.key || issue.parent, parentDue: parent && parent.statusCategory !== 'done' ? parent.dueDate || null : null,
            parentCreated: parent?.created || null, parentStage: row.stage || 'none',
            changed: draft.has(row.id),
            // Put on a past day here: the log dialog writes it, with its log.
            placed: !virtual && Boolean(own.date) && own.date < state.today && own.date !== jiraDate
        };
        task.held = rules.heldFor(task, dayContext());
        return task;
    }

    const allTasks = (draft) => state.rows.map((row) => taskOf(row, draft));
    let cached = null;
    const tasks = () => cached || (cached = allTasks(state.draft));
    const taskById = (id) => tasks().find((x) => x.id === id) || null;
    /** Open work of a past day. It shows on that day while its week is on show, else in the "late" list. */
    const isLate = (task) => task.open && Boolean(task.date) && task.date < state.today;
    /** Late, and not only waiting for its log or its status. */
    const isOverdue = (task) => isLate(task) && !task.held;
    const onBoard = (task) => Boolean(task.date) && (!isLate(task) || rules.monday(task.date) === state.week);
    const loadOf = (list) => rules.round(list.reduce((sum, task) => sum + task.load, 0));
    const onDay = (iso) => tasks().filter((task) => task.date === iso && onBoard(task)).sort(rules.inDay);
    const limitOf = (iso) => (rules.isWorkday(iso, state.prefs.settings) ? rules.hoursPerDay(state.prefs.settings) : 0);
    const weekLoad = (monday) => rules.weekLoad(tasks(), monday, dayContext());
    const waitsForLog = (task) => task.held === 'log';
    const heldOn = (iso) => tasks().filter((task) => waitsForLog(task) && task.date === iso);
    const roomOn = (iso) => rules.pastRoom(tasks(), iso, dayContext());

    function shownDays() {
        const held = new Set(tasks().filter(onBoard).map((task) => task.date));
        return rules.columns(state.week, state.prefs.settings, held);
    }

    const poolOf = (task) => (!task.open || onBoard(task) ? null : task.date ? 'late' : task.virtual ? 'waiting' : 'nodate');

    function matches(task) {
        const words = state.query.toLowerCase().split(/\s+/).filter(Boolean);
        const all = [task.key, task.title, task.parentKey, task.parent?.summary || ''].join(' ').toLowerCase();
        return words.every((word) => all.includes(word));
    }

    function poolGroups() {
        const byDue = (a, b) => (a.date || a.parentDue || '9999').localeCompare(b.date || b.parentDue || '9999') || a.key.localeCompare(b.key, 'en', { numeric: true });
        return POOL.map((id) => ({ id, all: tasks().filter((task) => poolOf(task) === id).sort(byDue) }));
    }

    // ------------------------------------------------------------------ the draft

    /** Why a task cannot go to a day (null: back to the list); empty when it can. */
    function refusal(task, date) {
        if (!task.open) return text['Why.done'];
        if (task.locked) return text['Why.locked'];
        // Back to the day Jira has is no new plan, even when that day is over.
        if (date && date < state.today && date !== task.jiraDate) return pastWhy(task, date);
        if (date && date !== task.jiraDate && state.prefs.settings.off.includes(date)) return text['Why.off'];
        return '';
    }

    function pastWhy(task, date) {
        const why = rules.pastRefusal(task, date, tasks(), dayContext());
        if (!why) return '';
        if (why === 'unread') return text[state.pastStatus === 'loading' ? 'Why.pastReading' : 'Why.pastUnread'];
        if (why === 'old') {
            const limit = state.past.daysBack[task.project];
            return limit === undefined ? text['Why.pastFar'] : fmt(text['Why.pastOld'], task.project, number(limit), dayName(date));
        }
        if (why === 'full') return fmt(text['Why.pastFull'], dayName(date), hours(rules.loggedOn(date, state.past)), hours(loadOf(heldOn(date))));
        return text[why === 'off' ? 'Why.off' : 'Why.pastSubtask'];
    }

    /** Several changes as one step of undo. patches: Map id → { date?, estimate? }. */
    function change(patches, summary) {
        const next = new Map(state.draft);
        patches.forEach((patch, id) => {
            const row = state.rows.find((x) => x.id === id);
            if (!row) return;
            const own = Object.assign({}, next.get(id), patch);
            if (!row.virtual && own.date === (row.issue.dueDate || null)) delete own.date;
            if (row.virtual && !own.date) delete own.date;
            // A parent without a subtask is only planned while it has a day.
            if (row.virtual && !own.date) delete own.estimate;
            if (own.date === undefined && own.estimate === undefined) next.delete(id);
            else next.set(id, own);
        });
        state.history.push({ draft: state.draft, summary: state.summary });
        if (state.history.length > UNDO_STEPS) state.history.shift();
        setDraft(next, summary || null);
    }

    function setDraft(draft, summary) {
        state.draft = draft;
        state.summary = summary;
        cached = null;
        render();
    }

    function undo() {
        const last = state.history.pop();
        if (!last) return;
        setDraft(last.draft, last.summary);
        say(text['Said.undone']);
    }

    async function discard() {
        if (!state.draft.size) return;
        if (!await window.Toolbox.confirm({ title: text['Discard.Title'], message: fmt(text['Discard.Message'], number(state.draft.size)), okText: text['Discard.Ok'] })) return;
        state.history = [];
        setDraft(new Map(), null);
    }

    const say = (message) => { els.live.textContent = message; };

    function moveTo(id, date) {
        const task = taskById(id);
        if (!task || task.date === date) return false;
        const why = refusal(task, date);
        if (why) {
            notify(why, 'warning');
            return false;
        }
        const patch = { date };
        // A new subtask is always estimated; it can be changed before it is created.
        if (task.virtual && date && !task.estimated) patch.estimate = state.prefs.settings.estimate;
        change(new Map([[id, patch]]));
        say(date && date < state.today ? fmt(text['Said.placed'], task.key, fullDay(date), hours(Math.max(0, roomOn(date))))
            : date ? fmt(text['Said.moved'], task.key, fullDay(date), hours(loadOf(onDay(date)))) : fmt(text['Said.unplanned'], task.key));
        return true;
    }

    /** Off the calendar: work that came from the "late" list goes back there, other work loses its date. */
    function unplan(id) {
        const task = taskById(id);
        if (!task || !onBoard(task)) return;
        const why = refusal(task, null);
        if (why) {
            notify(why, 'warning');
            return;
        }
        change(new Map([[id, { date: task.jiraDate && task.jiraDate < state.today && rules.monday(task.jiraDate) !== state.week ? task.jiraDate : null }]]));
        say(fmt(text['Said.unplanned'], task.key));
    }

    /** Work that can be locked: open, on Jira, and with a day to hold on to. A lock whose day went away can still be opened. */
    const lockable = (list) => list.filter((task) => task.open && !task.virtual && (task.date || task.locked));

    /** Locks the days of the whole list, or opens them; what stands that way already is left alone. */
    function setLocks(list, locked) {
        const own = lockable(list);
        if (!own.length) {
            if (locked) notify(text['Why.nothingToLock'], 'info');
            return;
        }
        const rows = own.filter((task) => task.locked !== locked);
        if (!rows.length) return;
        const ids = rows.map((task) => task.id);
        const others = state.prefs.locks.filter((x) => !ids.includes(x));
        state.prefs.locks = locked ? others.concat(ids) : others;
        savePrefs();
        cached = null;
        render();
        say(rows.length === 1 ? fmt(text[locked ? 'Said.locked' : 'Said.unlocked'], rows[0].key)
            : fmt(text[locked ? 'Said.lockedMany' : 'Said.unlockedMany'], number(rows.length)));
    }

    /**
     * Open | Locked, picked like Day | Week | Month. Work locked in part has neither side down, and says how much is.
     * at: the attribute a press is read from; words: next to the icons; hints: what each side does.
     */
    function lockSwitch(list, { at, value = '', name, hints, words = false, small = true, css = '' }) {
        const own = lockable(list);
        const count = own.filter((task) => task.locked).length;
        const part = count > 0 && count < own.length ? fmt(text['LockSwitch.Part'], number(count), number(own.length)) : '';
        const side = (locked) => {
            const down = !part && locked === count > 0;
            const label = text[locked ? 'LockSwitch.Locked' : 'LockSwitch.Open'];
            return `<button type="button"${words ? '' : ' class="is-icon"'}${at === 'lock' && small ? ' tabindex="-1"' : ''} data-sch-${at}="${esc(value)}" data-sch-on="${locked}" aria-pressed="${down}" aria-label="${esc(label)}" title="${esc([hints[locked ? 1 : 0], part].filter(Boolean).join('. '))}">${icon(locked ? 'lock' : 'lock-open', small ? 12 : 14)}${words ? `<span>${esc(label)}</span>` : ''}</button>`;
        };
        return `<div class="tbx-segmented${small ? ' tbx-segmented--sm' : ''}${css ? ` ${css}` : ''}" role="group" aria-label="${esc([`${text['Menu.lock']}: ${name}`, part].filter(Boolean).join('. '))}">${side(false)}${side(true)}</div>`;
    }

    /** Every lock of every week; the days themselves stay as they are. */
    async function unlockAll() {
        const count = state.prefs.locks.length;
        if (!count) return;
        if (!await window.Toolbox.confirm({ title: text['UnlockAll.Title'], message: fmt(text['UnlockAll.Message'], number(count)), okText: text['UnlockAll.Ok'], tone: 'primary' })) return;
        state.prefs.locks = [];
        savePrefs();
        cached = null;
        render();
        notify(fmt(text['Said.unlockedMany'], number(count)), 'success');
    }

    function toggleOff(iso) {
        const { off } = state.prefs.settings;
        state.prefs.settings.off = off.includes(iso) ? off.filter((x) => x !== iso) : off.concat(iso).sort();
        savePrefs();
        // What waits for its log depends on the days off.
        cached = null;
        render();
    }

    // ------------------------------------------------------------------ reading

    // As on the Requests screen: the list is not shown before the catalog had a moment to arrive.
    const catalogReady = Promise.race([
        catalog.ensure().catch(() => null),
        new Promise((resolve) => window.addEventListener('toolbox:jira-catalog', resolve, { once: true })),
        new Promise((resolve) => window.setTimeout(resolve, 3000))
    ]);

    function rebuild() {
        state.rows = state.data ? requestRules.build(state.data, workflowOf, new Map()).filter((row) => !row.rejected && row.tab !== 'missing') : [];
        const known = new Map(state.rows.map((row) => [row.id, row]));
        // What was planned for a row that is gone, finished, or already as planned is no change any more.
        const next = new Map();
        state.draft.forEach((own, id) => {
            const row = known.get(id);
            if (!row || (!row.virtual && row.issue.statusCategory === 'done')) return;
            const left = Object.assign({}, own);
            if (!row.virtual && left.date === (row.issue.dueDate || null)) delete left.date;
            if (state.settled.has(id) && left.date && left.date < state.today) delete left.date;
            if (!row.virtual && row.issue.estimateHours) delete left.estimate;
            if (left.date !== undefined || left.estimate !== undefined) next.set(id, left);
        });
        if (next.size !== state.draft.size || state.settled.size) state.history = [];
        state.draft = next;
        state.settled.clear();
        if (state.data) {
            const open = new Set(state.rows.filter((row) => row.virtual || row.issue.statusCategory !== 'done').map((row) => row.id));
            const locks = state.prefs.locks.filter((id) => open.has(id));
            if (locks.length !== state.prefs.locks.length) {
                state.prefs.locks = locks;
                savePrefs();
            }
        }
        if (!known.has(state.selected)) state.selected = null;
        if (state.data) state.checked = new Set(Array.from(state.checked).filter((id) => known.has(id)));
        cached = null;
    }

    /** quiet: after a write or a log, the board stays on screen while Jira is read again. */
    async function load(quiet) {
        const token = ++state.token;
        if (quiet !== true) {
            state.status = state.pastStatus = 'loading';
            state.past = null;
        }
        view.clear();
        mover.live.clear();
        render();
        try {
            const [data] = await Promise.all([request(config.dataUrl), catalogReady]);
            if (token !== state.token) return;
            state.data = data;
            state.status = 'ready';
            state.loadedAt = new Date();
            state.today = data.today;
            const wanted = new URLSearchParams(window.location.search).get('week');
            if (!state.week && rules.isDate(wanted)) goWeek(wanted, true);
            if (!state.week) goWeek(rules.isWorkday(data.today, state.prefs.settings) || rules.weekday(data.today) < 6 ? data.today : rules.addDays(data.today, 7), true);
        } catch (error) {
            if (token !== state.token) return;
            if (quiet === true && state.data) {
                notify(error?.message || text.LoadFailed, 'error');
                return;
            }
            state.data = null;
            state.status = 'error';
            state.error = error?.message || text.LoadFailed;
        }
        rebuild();
        render();
        if (state.status === 'ready') loadPast();
    }

    /** What was logged on past days and how far back a log goes. The board is there already: without an answer past days count by due date, as before, and take no work. */
    async function loadPast() {
        const { token } = state;
        // Limits are given per project: one issue answers for all of its project.
        const keys = new Map(state.rows.filter((row) => !row.virtual && row.issue.statusCategory !== 'done').map((row) => [row.issue.project, row.issue.key]));
        let past = null;
        try {
            past = rules.pastOf(await request(config.pastUrl + '?keys=' + encodeURIComponent(Array.from(keys.values()).join(','))));
        } catch (error) {
            // Told above the board, with a way to try again.
        }
        if (token !== state.token) return;
        state.past = past;
        state.pastStatus = past?.daysBack ? 'ready' : 'error';
        cached = null;
        render();
    }

    // ------------------------------------------------------------------ rendering: week and notes

    const tone = (load, limit) => ({ over: 'is-over', full: 'is-full', free: '', off: '' })[rules.dayState(load, limit).state];

    function meter(load, limit) {
        const width = limit > 0 ? Math.min(100, (load / limit) * 100) : load > 0 ? 100 : 0;
        return `<span class="sch-meter ${tone(load, limit)}" aria-hidden="true"><span style="width:${width.toFixed(1)}%"></span></span>`;
    }

    function weekLabel(monday) {
        const days = rules.columns(monday, state.prefs.settings, new Set());
        return fmt(text['Week.Label'], rules.weekNumber(monday), J.shortDate(dayDate(days[0])), J.shortDate(dayDate(days[days.length - 1])));
    }

    function renderWeeks() {
        const ready = state.status === 'ready';
        [els.prev, els.next, els.today, els.auto, els.compact].forEach((button) => { button.disabled = !ready; });
        if (!ready) {
            els.week.textContent = '…';
            els.load.textContent = '';
            els.weeks.innerHTML = '';
            return;
        }
        const now = rules.monday(state.today);
        const away = rules.daysBetween(now, state.week) / 7;
        els.week.textContent = weekLabel(state.week);
        els.prev.disabled = away <= -WEEKS_BACK;
        els.next.disabled = away >= WEEKS_AHEAD;
        els.today.disabled = away === 0;
        const budget = state.prefs.settings.weekHours;
        const own = weekLoad(state.week);
        els.load.className = 'sch-week-load ' + tone(own, budget);
        els.load.textContent = fmt(text['Day.load'], hours(own), hours(budget));
        els.load.title = fmt(text['Week.Load'], hours(own), hours(budget));
        els.weeks.innerHTML = Array.from({ length: 5 }, (_, i) => rules.addDays(now, i * 7)).map((monday) => {
            const load = weekLoad(monday);
            const label = fmt(text['Week.Load'], hours(load), hours(budget));
            return `<button type="button" class="sch-week" data-sch-week="${monday}"${monday === state.week ? ' aria-current="true"' : ''} title="${esc(weekLabel(monday) + ' · ' + label)}">`
                + `<span class="${tone(load, budget)}">${esc(fmt(text['Week.Short'], rules.weekNumber(monday)))}</span>${meter(load, budget)}</button>`;
        }).join('');
    }

    let drawnNotes = '';

    function renderNotes() {
        const notes = [];
        if (state.status === 'ready') {
            if (state.data.truncated) notes.push(esc(fmt(text.Truncated, number(config.maxIssues))));
            const guessed = new Set(state.rows.filter((x) => x.guessed && x.virtual).map((x) => x.parent.key)).size;
            if (guessed) notes.push(`${esc(fmt(text['Note.Guessed'], number(guessed)))} <a href="${esc(config.catalogUrl)}">${esc(text.OpenCatalogs)}</a>`);
        }
        const html = notes.map((note) => `<p class="rq-note">${note}</p>`).join('') + (state.status === 'ready' ? pastNotes() : '');
        // Read aloud when it changes, not whenever a card moves.
        if (drawnNotes === html) return;
        els.notes.innerHTML = drawnNotes = html;
    }

    /** Days whose missing hours can soon not be logged any more. */
    function pastNotes() {
        if (state.pastStatus === 'error') {
            return `<p class="rq-note">${icon('triangle-alert', 14)}<span>${esc(text['Note.PastUnread'])}</span><button type="button" class="btn btn-link btn-sm" data-sch-past-retry>${esc(text.Retry)}</button></p>`;
        }
        const full = hours(rules.hoursPerDay(state.prefs.settings));
        return rules.logReminders(dayContext()).map(({ kind, date, logged, until, next }) => {
            const last = until === state.today;
            const message = kind === 'today' ? fmt(text['Note.LogToday'], hours(logged), full, dayName(until), dayName(next))
                : last ? fmt(text['Note.LogLast'], dayName(date), hours(logged), full) : fmt(text['Note.LogUntil'], dayName(date), hours(logged), full, dayName(until));
            return `<p class="rq-note${last ? ' sch-note-last' : ''}">${icon('clock', 14)}<span>${esc(message)}</span>${kind === 'past' ? fillButtons(date) : ''}</p>`;
        }).join('');
    }

    /** What can be done about the missing hours of a past day. */
    function fillButtons(iso) {
        const waiting = heldOn(iso).length;
        return (roomOn(iso) > 0 ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-sch-fill="${iso}">${icon('plus', 14)}${esc(text['Fill.Button'])}</button>` : '')
            + (waiting ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-sch-log-day="${iso}">${icon('clock', 14)}${esc(fmt(text['Fill.Log'], number(waiting)))}</button>` : '');
    }

    function renderSummary() {
        const { summary } = state;
        els.summary.hidden = !summary;
        if (!summary) {
            els.summary.innerHTML = '';
            return;
        }
        const left = summary.left.map(({ id, reason }) => ({ task: taskById(id), reason })).filter((x) => x.task);
        els.summary.innerHTML = `<div class="sch-summary-head">${icon(left.length ? 'triangle-alert' : 'circle-check')}<div><p><strong>${esc(summary.message)}</strong></p>`
            + summary.notes.map((note) => `<p>${esc(note)}</p>`).join('') + '</div>'
            + `<div class="sch-summary-actions"><button type="button" class="btn btn-outline-secondary btn-sm" data-sch-summary-undo>${icon('undo-2', 14)}${esc(text['Summary.Undo'])}</button>`
            + `<button type="button" class="btn-close" data-sch-summary-close aria-label="${esc(text['Summary.Close'])}"></button></div></div>`
            + (left.length ? `<details class="sch-left"${left.length <= 4 ? ' open' : ''}><summary>${esc(fmt(text['Summary.Left'], number(left.length)))}</summary><ul>`
                + left.map(({ task, reason }) => `<li>${keyLink(task.key)}<button type="button" class="rq-sibling-key sch-left-title" data-sch-show="${esc(task.id)}">${esc(task.title)}</button><span class="wf-muted">${esc(text['Left.' + reason])}</span></li>`).join('')
                + '</ul></details>' : '');
        els.summary.classList.toggle('is-warning', left.length > 0);
    }

    // ------------------------------------------------------------------ rendering: cards

    const TONES = { new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' };
    const pill = (name, category) => `<span class="tbx-pill ${TONES[category] || 'is-neutral'}">${esc(name)}</span>`;

    function tagsOf(task) {
        const tags = [];
        const add = (kind, label, title) => tags.push(`<span class="sch-tag ${kind}"${title ? ` title="${esc(title)}"` : ''}>${esc(label)}</span>`);
        // What must be seen at a glance is a pill with its icon; the rest stays plain text.
        const flag = (kind, glyph, label, title) => tags.push(`<span class="tbx-pill sch-flag ${kind}" title="${esc(title)}">${icon(glyph, 12)}${esc(label)}</span>`);
        if (waitsForLog(task)) flag('is-warning', 'clock', text['Tag.held'], heldHint(task));
        if (task.held === 'status') flag('is-success', 'circle-check', text['Tag.logged'], text['Tag.loggedHint']);
        if (isOverdue(task)) flag('is-danger', 'triangle-alert', fmt(text['Tag.late'], number(rules.daysBetween(task.date, state.today))), J.displayDate(task.date));
        if (task.locked) flag('is-accent', 'lock', text['Tag.locked'], text['Card.locked']);
        if (task.changed && task.virtual) add('is-accent', text['Tag.create'], text['Tag.createHint']);
        else if (task.changed && task.date !== task.jiraDate) {
            const from = task.jiraDate;
            const late = from && from < state.today;
            const near = from && task.date && rules.monday(from) === rules.monday(task.date);
            add('is-accent', !from ? text['Tag.planned'] : fmt(text['Tag.from'], near ? shortDay(from) : J.shortDate(dayDate(from))),
                late ? fmt(text['Tag.wasLate'], number(rules.daysBetween(from, state.today))) : '');
        }
        if (rules.pastParent(task) && !isLate(task)) add('is-warning', text['Tag.pastParent'], fmt(text['Tag.pastParentHint'], J.displayDate(task.parentDue)));
        return tags.join('');
    }

    function heldHint(task) {
        const limit = state.past.daysBack[task.project];
        return fmt(text['Tag.heldHint'], dayName(task.date)) + (limit === undefined ? '' : ' ' + fmt(text['Tag.heldUntil'], dayName(rules.addDays(task.date, limit))));
    }

    // Nearly every open card is "To Do": only another status is worth a pill.
    const isPlainStatus = (name) => /^to ?do$/i.test(name || '');

    const lockHints = () => [text['Menu.unlock'], text['Menu.lock']];

    function cardHtml(task) {
        const classes = ['wf-card', 'sch-card', task.open ? '' : 'is-done', task.locked ? 'is-locked' : '', task.held ? 'is-held' : isLate(task) ? 'is-late' : '', task.virtual ? 'is-virtual' : '', task.changed ? 'is-changed' : '', task.id === state.selected ? 'is-selected' : '', state.checked.has(task.id) ? 'is-checked' : ''].filter(Boolean).join(' ');
        const time = !task.open ? hours(task.logged)
            : task.estimated ? hours(task.need) : null;
        const timeHint = !task.open ? text['Card.logged'] : fmt(text['Card.need'], hours(task.need), hours(task.estimate || 0));
        const urgent = J.priorityTone(task.priority);
        const tick = task.virtual ? '' : `<input class="form-check-input wf-check" type="checkbox" tabindex="-1" data-sch-check="${esc(task.id)}" aria-label="${esc(fmt(text['Move.Select'], task.key))}"${state.checked.has(task.id) ? ' checked' : ''}>`;
        const more = `<button type="button" class="wf-icon-link sch-more" data-sch-menu="${esc(task.id)}" aria-label="${esc(fmt(text['Card.menu'], task.key))}" title="${esc(text['Card.menuHint'])}">${icon('ellipsis', 14)}</button>`;
        // Finished work takes one line, so that what is left to do stands out.
        if (!task.open) {
            return `<article class="${classes}" data-sch-card="${esc(task.id)}" draggable="true" tabindex="-1" aria-label="${esc(`${task.key}: ${task.title}. ${task.issue.status}`)}">`
                + `<div class="wf-card-top">${tick}<span class="sch-done-mark" title="${esc(task.issue.status)}">${icon('circle-check', 14)}</span>${keyLink(task.key, true)}`
                + `<p class="wf-card-title" title="${esc(task.title)}">${esc(task.title)}</p>`
                + `<span class="sch-hours" title="${esc(timeHint)}">${esc(time)}</span>${more}</div></article>`;
        }
        return `<article class="${classes}" data-sch-card="${esc(task.id)}" draggable="true" tabindex="-1" aria-label="${esc(`${task.key}: ${task.title}`)}">`
            + `<div class="wf-card-top">${tick}${keyLink(task.key, true)}`
            + (time ? `<span class="sch-hours" title="${esc(timeHint)}">${esc(time)}</span>`
                : `<button type="button" class="sch-hours is-missing" data-sch-edit="${esc(task.id)}" title="${esc(text['Card.addEstimate'])}">${esc(text['Card.noEstimate'])}</button>`)
            + (lockable([task]).length ? lockSwitch([task], { at: 'lock', value: task.id, name: task.key, hints: lockHints(), css: 'sch-lock' }) : '') + `${more}</div>`
            + `<p class="wf-card-title" title="${esc(task.title)}">${esc(task.title)}</p>`
            + `<div class="sch-card-meta">${task.virtual || isPlainStatus(task.issue.status) ? '' : pill(task.issue.status, task.issue.statusCategory)}`
            + (task.waiting ? `<span class="wf-waiting" title="${esc(text['Card.waiting'])}">${icon('pause', 14)}</span>` : '')
            + (urgent !== 'is-neutral' && task.open ? `<span class="wf-prio ${urgent}">${esc(task.priority)}</span>` : '')
            + tagsOf(task) + '</div></article>';
    }

    function skeleton(rows) {
        return `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">` + '<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>'.repeat(rows) + '</div>';
    }

    function errorBlock(message, action) {
        return `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<div><p class="mb-2">${esc(message)}</p><button type="button" class="btn btn-outline-secondary btn-sm" data-sch-${action}>${icon('refresh-cw')}${esc(text.Retry)}</button></div></div>`;
    }

    function renderPool() {
        if (state.status !== 'ready') {
            els.pool.innerHTML = state.status === 'loading' ? skeleton(5) : '';
            els.poolCount.textContent = '';
            return;
        }
        const { scrollTop } = els.pool;
        const groups = poolGroups();
        const total = groups.reduce((sum, group) => sum + group.all.length, 0);
        els.poolCount.textContent = number(total);
        const shown = groups.map((group) => Object.assign(group, { tasks: group.all.filter(matches) }));
        const searching = Boolean(state.query.trim());
        if (!total) {
            els.pool.innerHTML = `<div class="tbx-empty" role="status"><span class="tbx-empty-icon">${icon('circle-check', 20)}</span><p class="tbx-empty-text">${esc(text['Pool.Empty'])}</p></div>`;
        } else if (searching && !shown.some((group) => group.tasks.length)) {
            els.pool.innerHTML = `<div class="tbx-empty" role="status"><span class="tbx-empty-icon">${icon('search', 20)}</span><p class="tbx-empty-text">${esc(text['Pool.EmptySearch'])}</p></div>`;
        } else {
            els.pool.innerHTML = shown.filter((group) => group.tasks.length).map((group) => {
                const open = searching || !state.prefs.closed.includes(group.id);
                return `<section class="sch-group is-${group.id}"><h3><button type="button" data-sch-group="${group.id}" aria-expanded="${open}">${icon(open ? 'chevron-down' : 'chevron-right', 14)}<span>${esc(text['Pool.' + group.id])}</span>`
                    + `<span class="tbx-chip-count">${number(group.tasks.length)}</span></button></h3>${open ? group.tasks.map(cardHtml).join('') : ''}</section>`;
            }).join('');
        }
        els.pool.scrollTop = scrollTop;
    }

    function dayText(iso, load) {
        const limit = limitOf(iso);
        const { state: how, diff } = rules.dayState(load, limit);
        if (how === 'off') return text['Day.off'];
        if (limit <= 0) return fmt(text['Day.offLoad'], hours(load));
        return how === 'over' ? fmt(text['Day.over'], hours(diff)) : how === 'full' ? text['Day.full'] : fmt(text['Day.free'], hours(-diff));
    }

    const hasTodayNote = (iso) => iso === state.today && limitOf(iso) > 0 && rules.hoursAfter(minuteNow(), state.prefs.settings) < limitOf(iso);

    /** Hours of a past day: from the logs, or by due date while those are not known. */
    const doneOn = (iso, list) => (rules.isRead(iso, dayContext()) ? rules.loggedOn(iso, state.past) : loadOf(list.filter((task) => !task.open)));

    /** A past day: what was logged, what waits for its log, then what is late. */
    function pastMeter(iso, list) {
        const parts = [['', doneOn(iso, list)], ['is-held', loadOf(list.filter(waitsForLog))], ['is-late', loadOf(list.filter(isOverdue))]];
        const scale = Math.max(limitOf(iso), parts.reduce((sum, [, load]) => sum + load, 0)) || 1;
        return `<span class="sch-meter is-past" aria-hidden="true">${parts.map(([kind, load]) => `<span class="${kind}" style="width:${((load / scale) * 100).toFixed(1)}%"></span>`).join('')}</span>`;
    }

    function pastText(iso, list) {
        const read = rules.isRead(iso, dayContext());
        // Work without an estimate has no hours to show.
        const told = (own, key) => (!own.length ? '' : fmt(text[key], loadOf(own) > 0 ? hours(loadOf(own)) : fmt(text['Day.lateCount'], number(own.length))));
        const [held, late] = [list.filter(waitsForLog), list.filter(isOverdue)];
        const count = (own) => fmt(text['Day.lateCount'], number(own.length));
        // Hours of work that is due on no day, or on another one: they explain a sum the cards do not add up to.
        const here = new Set(list.map((task) => task.key));
        const elsewhere = read ? (state.past.items[iso] || []).filter((x) => !here.has(x.key)) : [];
        return {
            done: fmt(text[read ? 'Day.logged' : 'Day.done'], hours(doneOn(iso, list))),
            hint: elsewhere.length ? fmt(text['Day.loggedElse'], hours(elsewhere.reduce((sum, x) => sum + x.hours, 0)), elsewhere.map((x) => x.key).join(', ')) : read ? text['Day.loggedHint'] : '',
            held: told(held, 'Day.held'), heldCount: count(held), late: told(late, 'Day.late'), count: count(late)
        };
    }

    /** Above the cards of a past day that can still be filled. */
    function fillHtml(iso) {
        if (!rules.isOpenDay(iso, dayContext()) && !heldOn(iso).length) return '';
        const room = roomOn(iso);
        const label = room > 0 ? fmt(text['Day.missing'], hours(room)) : room < 0 ? fmt(text['Day.over'], hours(-room)) : text['Day.fullOnceLogged'];
        return `<div class="sch-fill${room < 0 ? ' is-over' : ''}"><strong>${esc(label)}</strong>${fillButtons(iso)}</div>`;
    }

    const tickable = (list) => list.filter((task) => !task.virtual);
    const dayTicked = (list) => tickable(list).length > 0 && tickable(list).every((task) => state.checked.has(task.id));

    /** One switch for the whole day; a narrow day keeps its icons only. */
    function dayLock(iso, list) {
        if (!lockable(list).length) return '';
        const day = dayName(iso);
        return lockSwitch(list, { at: 'lock-day', value: iso, name: day, hints: [fmt(text['Day.unlockAllHint'], day), fmt(text['Day.lockAllHint'], day)], words: true, css: 'sch-lock-day' });
    }

    function cardsHtml(list) {
        const open = list.filter((task) => task.open);
        const done = list.filter((task) => !task.open);
        return open.map(cardHtml).join('')
            + (open.length && done.length ? `<p class="sch-done-head">${esc(fmt(text['Day.finished'], number(done.length)))}</p>` : '')
            + (done.length ? `<div class="sch-done-list">${done.map(cardHtml).join('')}</div>` : '');
    }

    /** noted: another day has a line under its hours, so every head keeps the room for one and the cards start level. */
    function columnHtml(iso, noted) {
        const list = onDay(iso);
        const load = loadOf(list);
        const limit = limitOf(iso);
        const today = iso === state.today;
        const past = iso < state.today;
        const off = state.prefs.settings.off.includes(iso);
        const left = today ? rules.hoursAfter(minuteNow(), state.prefs.settings) : null;
        const need = today ? loadOf(list.filter((task) => task.open)) : 0;
        const was = past ? pastText(iso, list) : null;
        // A day somebody was away on is none to fill, so a past day can still be marked while it is asked about.
        const markable = !past || off || rules.isOpenDay(iso, dayContext());
        const todayNote = hasTodayNote(iso);
        const classes = ['sch-col', today ? 'is-today' : '', past ? 'is-past' : '', limit <= 0 ? 'is-off' : '', past ? '' : tone(load, limit), iso === state.day ? 'is-shown' : ''].filter(Boolean).join(' ');
        return `<section class="${classes}" data-sch-day="${iso}" aria-label="${esc(`${fullDay(iso)}. ${past ? [was.done, was.held, was.late].filter(Boolean).join('. ') : `${fmt(text['Day.load'], hours(load), hours(limit))}. ${dayText(iso, load)}`}`)}">`
            + `<header class="sch-col-head"><div class="sch-col-name"><strong>${esc(shortDay(iso))}</strong><span>${esc(J.shortDate(dayDate(iso)))}</span>`
            + (today ? `<span class="sch-today">${esc(text.Today)}</span>` : '')
            + (!markable ? '' : `<button type="button" class="wf-icon-link sch-off" data-sch-off="${iso}" aria-pressed="${off}" aria-label="${esc(fmt(text[off ? 'Day.unmarkOff' : 'Day.markOff'], dayName(iso)))}" title="${esc(fmt(text[off ? 'Day.unmarkOff' : 'Day.markOff'], dayName(iso)))}">${icon('ban', 14)}</button>`)
            + (list.some((task) => !task.virtual) ? `<button type="button" class="wf-icon-link sch-tick-day" data-sch-tick-day="${iso}" aria-pressed="${dayTicked(list)}" aria-label="${esc(fmt(text['Bulk.Day'], dayName(iso)))}" title="${esc(fmt(text['Bulk.Day'], dayName(iso)))}">${icon('list-checks', 14)}</button>` : '')
            + dayLock(iso, list)
            + `</div>${past ? pastMeter(iso, list) : meter(load, limit)}<div class="sch-col-load">`
            + (past ? `<span title="${esc(was.hint)}">${esc(was.done)}</span>${was.held ? `<span class="sch-col-held" title="${esc(was.heldCount)}">${esc(was.held)}</span>` : ''}${was.late ? `<span class="sch-col-late" title="${esc(was.count)}">${esc(was.late)}</span>` : ''}`
                : `<span>${limit > 0 ? esc(fmt(text['Day.load'], hours(load), hours(limit))) : ''}</span><span class="sch-col-state">${esc(dayText(iso, load))}</span>`) + '</div>'
            + (todayNote ? `<p class="sch-col-note${need > left + 0.005 ? ' is-warning' : ''}">${esc(fmt(text['Day.leftToday'], rules.writtenHours(left) || hours(0)))}</p>` : noted ? '<p class="sch-col-note" aria-hidden="true">&nbsp;</p>' : '')
            + `</header><div class="sch-col-body">${past ? fillHtml(iso) : ''}${cardsHtml(list)}<p class="sch-drop">${esc(off ? text['Why.off'] : text['Day.drop'])}</p></div></section>`;
    }

    function renderBoard() {
        if (state.status !== 'ready') {
            els.days.innerHTML = '';
            els.board.innerHTML = state.status === 'loading' ? skeleton(6) : errorBlock(state.error, 'reload');
            return;
        }
        const { scrollTop, scrollLeft } = els.board;
        const days = shownDays();
        if (!days.includes(state.day)) state.day = days.includes(state.today) ? state.today : days[0];
        els.days.innerHTML = days.map((iso) => {
            const list = onDay(iso);
            return `<button type="button" class="sch-day-pick" data-sch-pick="${iso}" aria-pressed="${iso === state.day}"><span>${esc(shortDay(iso))}</span><strong>${dayDate(iso).getDate()}</strong>${iso < state.today ? pastMeter(iso, list) : meter(loadOf(list), limitOf(iso))}</button>`;
        }).join('');
        const noted = days.some(hasTodayNote);
        els.board.innerHTML = `<div class="sch-cols" style="--sch-cols:${days.length}">${days.map((iso) => columnHtml(iso, noted)).join('')}</div>`;
        els.board.scrollTop = scrollTop;
        els.board.scrollLeft = scrollLeft;
    }

    function renderBar() {
        const count = state.draft.size;
        // Work placed on a past day is written with its log, not with the plan.
        const placed = placedTasks().length;
        const writable = count - placed;
        els.bar.hidden = !count;
        els.barText.textContent = [writable && fmt(text['Bar.Text'], number(writable)), placed && fmt(text['Bar.Placed'], number(placed))].filter(Boolean).join(' · ');
        els.save.hidden = !writable;
        els.logPlaced.hidden = !placed;
        els.logPlaced.classList.toggle('btn-primary', !writable);
        els.logPlaced.classList.toggle('btn-outline-secondary', writable > 0);
        els.undo.disabled = !state.history.length;
        els.unlockAll.hidden = state.status !== 'ready' || !state.prefs.locks.length;
        root.classList.toggle('has-draft', count > 0);
    }

    function render() {
        const active = document.activeElement;
        const focus = active?.closest?.('[data-sch-card]')?.dataset.schCard;
        const again = ['data-sch-group', 'data-sch-off', 'data-sch-lock-day', 'data-sch-bulk-lock', 'data-sch-week', 'data-sch-pick'].filter((name) => active?.hasAttribute?.(name))
            .map((name) => `[${name}="${active.getAttribute(name)}"]${active.hasAttribute('data-sch-on') ? `[data-sch-on="${active.getAttribute('data-sch-on')}"]` : ''}`)[0];
        renderWeeks();
        renderNotes();
        renderSummary();
        renderPool();
        renderBoard();
        renderBar();
        renderBulk();
        renderDetail();
        planner.refresh();
        // Each list is one Tab stop: the picked card, or its first one.
        [els.pool, els.board].forEach((box) => (box.querySelector('.sch-card.is-selected') || box.querySelector('.sch-card'))?.setAttribute('tabindex', '0'));
        if (focus) cardOf(focus)?.focus({ preventScroll: true });
        else if (again) root.querySelector(again)?.focus({ preventScroll: true });
        fitHeight();
    }

    const cardOf = (id) => root.querySelector(`[data-sch-card="${CSS.escape(id || '')}"]`);

    // List and board scroll on their own; on a phone the page does.
    function fitHeight() {
        if (narrow.matches) {
            els.body.style.height = '';
            return;
        }
        const below = (root.querySelector('[data-shortcuts-line]')?.getBoundingClientRect().height || 0) + 42 + (els.bar.hidden ? 0 : 56);
        els.body.style.height = Math.max(420, window.innerHeight - els.body.getBoundingClientRect().top - below) + 'px';
    }

    // ------------------------------------------------------------------ weeks

    function goWeek(iso, silent) {
        const now = rules.monday(state.today);
        const wanted = rules.monday(iso);
        const first = rules.addDays(now, -7 * WEEKS_BACK);
        const last = rules.addDays(now, 7 * WEEKS_AHEAD);
        state.week = wanted < first ? first : wanted > last ? last : wanted;
        state.day = null;
        if (silent) return;
        render();
        say(weekLabel(state.week));
    }

    /** Shows a task wherever it is: its week, its day on a phone, or its open group in the list. */
    function show(id) {
        const task = taskById(id);
        if (!task) return;
        if (onBoard(task) || (task.date && !isLate(task))) {
            goWeek(task.date, true);
            state.day = task.date;
        } else {
            state.query = els.search.value = '';
            state.prefs.closed = state.prefs.closed.filter((x) => x !== poolOf(task));
            root.classList.add('is-pool-open');
        }
        render();
        const card = cardOf(id);
        card?.scrollIntoView({ block: 'center', inline: 'nearest' });
        card?.focus({ preventScroll: true });
        card?.classList.add('is-flash');
        window.setTimeout(() => card?.classList.remove('is-flash'), 1600);
    }

    // ------------------------------------------------------------------ status changes and work logs

    const mover = window.ToolboxJiraMove.create({
        onDone: applyResults,
        onLive(key) {
            const task = taskById(state.selected);
            if (task && (task.key === key || task.parentKey === key)) renderDetail();
            logTime.onLive(key);
            saver.onLive(key);
            renderBulk();
            // The menu that was waiting for these steps gets them where it is.
            if (menu && menu.task.key === key && mover.menuOpen()) openMenu(taskById(menu.task.id), menu.x, menu.y, menu.origin);
        }
    });

    const choicesOf = (issues) => requestRules.moveChoices(issues, (issue) => {
        const routes = mover.routesFor(issue);
        if (routes) return routes;
        mover.loadLive(issue);
        return mover.live.get(issue.key)?.status === 'error' ? [] : null;
    })?.map((choice) => Object.assign(choice, { label: choice.skipped.length ? fmt(text['Bulk.Some'], choice.name, number(choice.rows.length), number(issues.length)) : choice.name })) ?? null;

    const moveOnly = (choice) => mover.start({ rows: choice.rows, parents: choice.parents, skipped: choice.skipped.map(({ issue, reason }) => ({ issue, reason: text['Skip.' + reason] })) });

    const logTime = window.ToolboxJiraWorklog.create({
        config, mover, choicesFor: choicesOf, onMoveOnly: moveOnly,
        onLogged(keys) {
            keys.forEach((key) => {
                state.checked.delete(key);
                state.settled.add(key);
            });
            load(true);
        },
        others: (keys) => tasks().filter((x) => !x.virtual && x.open && !keys.includes(x.key)).map((x) => x.issue),
        parentsReady: async () => []
    });

    /** Finishing a subtask asks for its hours first, as on the Requests screen. */
    function startChoice(choice) {
        const list = choice.rows.map((x) => taskById(x.issue.key)).filter(Boolean);
        if (requestRules.asksForLog(choice) && choice.rows.length <= config.maxLogIssues) logTime.open({ issues: choice.rows.map((x) => x.issue), today: state.today, choice, dates: datesOf(list), placed: placedKeys(list) });
        else moveOnly(choice);
    }

    const startLog = (task) => startLogOf([task]);

    // ------------------------------------------------------------------ several cards at once

    const checkedTasks = () => tasks().filter((task) => state.checked.has(task.id)).sort((a, b) => String(a.date || '9999').localeCompare(String(b.date || '9999')));

    /** Each on the day of its card; one without a day, or still to come, on today. */
    const datesOf = (list) => Object.fromEntries(list.map((task) => [task.key, task.date || state.today]));
    const placedTasks = () => tasks().filter((task) => task.placed);
    const placedKeys = (list) => list.filter((task) => task.placed).map((task) => task.key);

    function startLogOf(list) {
        if (list.length > config.maxLogIssues) notify(fmt(text['Log.TooMany'], number(config.maxLogIssues)), 'info');
        else if (list.length) logTime.open({ issues: list.map((task) => task.issue), today: state.today, dates: datesOf(list), placed: placedKeys(list) });
    }

    /** Everything that waits for its log on one day. */
    const logDay = (iso) => startLogOf(heldOn(iso));

    function renderBulk() {
        const list = checkedTasks();
        mover.unwidget(els.bulk);
        els.bulk.hidden = !list.length;
        root.classList.toggle('is-picking', list.length > 0);
        els.bulk.innerHTML = '';
        if (!list.length) return;
        const days = new Set(list.map((task) => task.date).filter(Boolean)).size;
        const elsewhere = list.filter((task) => !cardOf(task.id)).length;
        const choices = choicesOf(list.map((task) => task.issue));
        const own = lockable(list);
        els.bulk.innerHTML = `<span class="wf-bulk-count" role="status">${esc(fmt(text['Bulk.Count'], number(list.length), number(days)) + (elsewhere ? ' ' + fmt(text['Bulk.Hidden'], number(elsewhere)) : ''))}</span>`
            + `<button type="button" class="btn btn-primary btn-sm" data-sch-bulk-log>${icon('clock', 14)}${esc(text['Log.Button'])}</button>`
            + (own.length ? lockSwitch(own, { at: 'bulk-lock', name: fmt(text['Bulk.Count'], number(list.length), number(days)), hints: lockHints(), words: true, small: false }) : '')
            + (choices && choices.length ? `<label class="visually-hidden" for="sch-bulk-select">${esc(text['Move.Label'])}</label>${mover.picker('sch-bulk-select', choices, true)}`
                : `<span class="wf-muted">${esc(choices ? text['Move.NoSteps'] : text['Move.LoadingSteps'])}</span>`)
            + `<button type="button" class="btn btn-outline-secondary btn-sm" data-sch-bulk-clear>${esc(text['Move.ClearSelection'])}</button>`
            + `<span class="wf-muted sch-bulk-hint">${esc(text['Bulk.Hint'])}</span>`;
        if (choices && choices.length) mover.bindPicker(els.bulk, choices, startChoice);
    }

    /** Ticks or unticks cards; at most as many as one change of status takes. */
    function check(ids, on) {
        let left = 0;
        ids.forEach((id) => {
            const task = taskById(id);
            if (!task || task.virtual) return;
            if (!on) state.checked.delete(id);
            else if (state.checked.has(id) || state.checked.size < config.maxMoves) state.checked.add(id);
            else left++;
        });
        if (left) notify(fmt(text['Bulk.Limit'], number(config.maxMoves)), 'info');
        const { selected } = state;
        render();
        if (selected) cardOf(selected)?.classList.add('is-selected');
    }

    const toggleCheck = (id) => check([id], !state.checked.has(id));

    // The rows as Jira has them now replace the ones on the page.
    function applyResults(results) {
        if (!state.data || saver.busy()) return;
        const fresh = new Map(results.filter((r) => r.issue).map((r) => [r.key, r.issue]));
        const merge = (list) => list.map((old) => (fresh.has(old.key) ? Object.assign({}, fresh.get(old.key), { created: old.created, subtaskCount: old.subtaskCount }) : old));
        state.data.subtasks = merge(state.data.subtasks);
        state.data.parents = merge(state.data.parents);
        if (results.some((r) => (r.ok || r.stepsDone > 0) && !r.issue)) {
            load(true);
            return;
        }
        // A failed one stays ticked, to try again.
        results.filter((r) => r.ok).forEach((r) => state.checked.delete(r.key));
        results.forEach((r) => view.renew('issue', r.key));
        view.forget('siblings');
        rebuild();
        render();
    }

    // ------------------------------------------------------------------ menu

    let menu = null;   // the last one opened: { task, x, y, origin }

    function openMenu(task, x, y, origin) {
        menu = { task, x, y, origin };
        const extra = [];
        // A ticked card stands for every ticked one, but days are given one by one.
        const list = checkedTasks();
        if (state.checked.has(task.id) && list.length > 1) {
            mover.openMenu({
                key: task.key, x, y, origin, onPick: startChoice, choices: choicesOf(list.map((t) => t.issue)), title: fmt(text['Bulk.MenuTitle'], number(list.length)),
                extra: [{ label: text['Menu.log'], icon: 'clock', run: () => startLogOf(list) }]
            });
            return;
        }
        if (!task.virtual) extra.push({ label: text['Menu.log'], icon: 'clock', run: () => startLog(task) });
        if (task.open && !task.virtual) extra.push({ label: text[task.locked ? 'Menu.unlock' : 'Menu.lock'], icon: task.locked ? 'lock-open' : 'lock', run: () => setLocks([task], !task.locked) });
        if (task.open && !task.locked) {
            extra.push({ label: text[task.estimated && !task.virtual ? 'Menu.date' : 'Menu.dateEstimate'], icon: 'calendar', run: () => edit.open(task) });
            if (onBoard(task)) extra.push({ label: text['Menu.unplan'], icon: 'undo-2', run: () => unplan(task.id) });
        }
        const days = task.open && !task.locked ? shownDays().filter((iso) => iso !== task.date && (iso >= state.today || iso === task.jiraDate || !refusal(task, iso))) : [];
        mover.openMenu({
            key: task.key, x, y, origin, extra, onPick: startChoice,
            choices: task.virtual ? undefined : choicesOf([task.issue]),
            groups: days.length ? [{
                title: text['Menu.days'],
                items: days.map((iso) => ({
                    label: `${shortDay(iso)} (${J.shortDate(dayDate(iso))})`, hint: refusal(task, iso) ? text['Day.off'] : iso === task.jiraDate && iso < state.today ? text['Menu.jiraDay'] : iso < state.today ? fmt(text['Day.missing'], hours(roomOn(iso))) : fmt(text['Day.load'], hours(loadOf(onDay(iso))), hours(limitOf(iso))),
                    disabled: Boolean(refusal(task, iso)), run: () => moveTo(task.id, iso)
                }))
            }] : []
        });
    }

    function menuAt(task) {
        const card = cardOf(task.id);
        const box = (card || els.board).getBoundingClientRect();
        openMenu(task, box.left + 24, Math.min(box.top + 32, window.innerHeight - 48), card);
    }

    // ------------------------------------------------------------------ date and estimate of one task

    const edit = (function () {
        const modal = document.getElementById('sch-edit-modal');
        const field = (name) => document.getElementById('sch-edit-' + name);
        const error = (name, message) => {
            field(name + '-error').textContent = message || '';
            if (message) field(name).setAttribute('aria-invalid', 'true');
            else field(name).removeAttribute('aria-invalid');
        };
        let picker = null;
        let id = null;

        function date() {
            if (!field('date').value.trim()) return null;
            return (picker ? J.dates.formatIsoDate(picker.value()) : field('date').value) || undefined;
        }

        modal.querySelector('form').addEventListener('submit', (event) => {
            event.preventDefault();
            const task = taskById(id);
            if (!task) return;
            const wanted = date();
            const estimates = !field('estimate-box').hidden;
            const seconds = estimates ? requestRules.secondsOf(field('estimate').value, 8) : 0;
            error('date', wanted === undefined ? text['Edit.DateWrong'] : task.virtual && !wanted ? text['Edit.DateNeeded'] : wanted && wanted !== task.date ? refusal(task, wanted) : '');
            error('estimate', estimates && (seconds === null || (task.virtual && !seconds)) ? text['Edit.EstimateWrong'] : '');
            const wrong = modal.querySelector('[aria-invalid="true"]');
            if (wrong) {
                wrong.focus();
                return;
            }
            const patch = {};
            if (wanted !== task.date) patch.date = wanted;
            if (estimates && (seconds ? seconds / 3600 : undefined) !== (task.changed ? state.draft.get(id)?.estimate : undefined)) patch.estimate = seconds ? seconds / 3600 : undefined;
            window.bootstrap?.Modal.getInstance(modal)?.hide();
            if (Object.keys(patch).length) change(new Map([[id, patch]]));
            if (wanted && rules.monday(wanted) !== state.week) notify(fmt(text['Said.otherWeek'], task.key, weekLabel(rules.monday(wanted))), 'info');
        });
        modal.addEventListener('shown.bs.modal', () => field('estimate-box').hidden || taskById(id)?.date === null ? field('date').focus() : field('estimate').focus());
        modal.addEventListener('hidden.bs.modal', () => cardOf(id)?.focus());

        return {
            open(task) {
                id = task.id;
                const $ = window.jQuery;
                if (!picker && $?.fn?.kendoDatePicker) {
                    if (window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                    picker = $(field('date')).kendoDatePicker({ format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy' }).data('kendoDatePicker');
                } else if (!picker) {
                    field('date').type = 'date';
                }
                field('task').innerHTML = `${keyLink(task.key)} ${esc(task.title)}`;
                if (picker) picker.value(dayDate(task.date));
                else field('date').value = task.date || '';
                // An estimate Jira already holds is changed there: it is what the work was agreed on.
                field('estimate-box').hidden = Boolean(task.jiraEstimate);
                field('estimate').value = task.estimate ? rules.writtenHours(task.estimate) : task.virtual ? rules.writtenHours(state.prefs.settings.estimate) : '';
                ['date', 'estimate'].forEach((name) => error(name, ''));
                window.bootstrap?.Modal.getOrCreateInstance(modal).show();
            }
        };
    })();

    // ------------------------------------------------------------------ detail

    const drawer = () => (window.bootstrap?.Offcanvas ? window.bootstrap.Offcanvas.getOrCreateInstance(els.drawer) : null);
    const drawerOpen = () => els.drawer.classList.contains('show') || els.drawer.classList.contains('showing');

    const field = (label, value) => `<div class="wf-field"><dt>${esc(label)}</dt><dd>${value}</dd></div>`;

    const ownTask = (key) => tasks().find((x) => !x.virtual && x.key === key);

    // The tabs under the panel's head: texts, files, comments and the workflow.
    const view = window.ToolboxJiraIssueView.create({
        config, mover,
        siblings: { here: (key) => Boolean(ownTask(key)), open: (key) => select(ownTask(key).id, true) }
    });

    /** opening: the panel is about to show. A card only picked reads nothing from Jira. */
    function renderDetail(opening) {
        const task = taskById(state.selected);
        const back = view.hold();
        mover.unwidget(els.drawerBody);
        if (!task) {
            if (drawerOpen()) drawer()?.hide();
            els.drawerBody.innerHTML = '';
            return;
        }
        const { issue, parent, virtual } = task;
        els.drawerTitle.innerHTML = keyLink(task.key);
        const tags = tagsOf(task);
        const due = (iso) => (iso ? esc(J.displayDate(iso)) : `<span class="wf-muted">${esc(text.NoDue)}</span>`);
        els.drawerBody.innerHTML = '<div class="wf-detail">'
            + `<h2 class="wf-detail-title">${esc(task.title)}</h2>`
            + `<div class="wf-detail-status">${virtual ? `<span class="wf-muted">${esc(text['Detail.virtual'])}</span>` : pill(issue.status, issue.statusCategory)}${tags}`
            + `<a class="wf-open-jira sch-open" href="${esc(J.browseUrl(config.browseBase, issue.key))}" target="_blank" rel="noopener noreferrer">${esc(text.OpenInJira)}${icon('external-link', 14)}</a></div>`
            + '<div class="sch-detail-actions">'
            + (task.open && !task.locked ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-sch-edit="${esc(task.id)}">${icon('calendar', 14)}${esc(text[task.estimated && !virtual ? 'Menu.date' : 'Menu.dateEstimate'])}</button>` : '')
            + (virtual ? '' : `<button type="button" class="btn btn-outline-secondary btn-sm" data-sch-log="${esc(task.id)}">${icon('clock', 14)}${esc(text['Menu.log'])}</button>`)
            + (task.open && !virtual ? lockSwitch([task], { at: 'lock', value: task.id, name: task.key, hints: lockHints(), words: true, small: false }) : '') + '</div>'
            + (virtual ? '' : mover.block(issue))
            + '<dl class="wf-fields">'
            + field(text['Detail.day'], task.date ? esc(fullDay(task.date)) : `<span class="wf-muted">${esc(text['Detail.noDay'])}</span>`)
            + (task.changed && !virtual && task.date !== task.jiraDate ? field(text['Detail.jiraDay'], due(task.jiraDate)) : '')
            + field(text['Field.Estimate'], esc(task.estimate ? hours(task.estimate) : text.NoEstimate))
            + (virtual ? '' : field(text['Detail.logged'], esc(hours(task.logged))))
            + field(text['Detail.priority'], `<span class="wf-prio ${J.priorityTone(task.priority)}">${esc(task.priority || '–')}</span>`) + '</dl>'
            + (parent && !virtual ? `<p class="sch-parent">${esc(text['Field.Parent'])}: ${keyLink(parent.key)} ${esc(parent.summary)}</p>` : virtual ? `<dl class="wf-fields">${field(text['Detail.status'], pill(issue.status, issue.statusCategory))}${field(text['Field.Due'], due(issue.dueDate))}${field(text['Detail.type'], esc(issue.issueType))}</dl>` : '')
            + '<div data-sch-view></div></div>';
        if (opening === true || drawerOpen()) {
            view.show(els.drawerBody.querySelector('[data-sch-view]'), { key: task.key, parent: virtual ? '' : parent?.key || issue.parent, subtask: !virtual, issue });
            back();
        }
        if (!virtual) mover.bindBlock(els.drawerBody, issue, (route) => startChoice({ name: route.to.name, category: route.to.category, rows: [{ issue, route }], skipped: [] }));
    }

    function select(id, open) {
        state.selected = id;
        root.querySelectorAll('.sch-card.is-selected').forEach((card) => card.classList.remove('is-selected'));
        const card = cardOf(id);
        card?.classList.add('is-selected');
        card?.focus({ preventScroll: true });
        card?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        if (!open && !drawerOpen()) return;
        renderDetail(true);
        els.drawerBody.scrollTop = 0;
        if (!drawerOpen()) drawer()?.show();
    }

    function closeDrawer() {
        const id = state.selected;
        drawer()?.hide();
        cardOf(id)?.focus({ preventScroll: true });
    }

    els.drawer.addEventListener('hidden.bs.offcanvas', () => {
        const id = state.selected;
        state.selected = null;
        mover.unwidget(els.drawerBody);
        els.drawerBody.innerHTML = '';
        cardOf(id)?.classList.remove('is-selected');
        if (!document.activeElement || document.activeElement === document.body) cardOf(id)?.focus({ preventScroll: true });
    });

    // ------------------------------------------------------------------ planning and saving

    /** What the panels and the save dialog work with. */
    const board = {
        text, config, mover, prefs: state.prefs, savePrefs, tasks, change, shortDay, dayName, fullDay, hours, number,
        rows: () => state.rows,
        data: () => state.data,
        today: () => state.today,
        minute: minuteNow,
        week: () => state.week,
        isLate, context: dayContext, heldOn, roomOn, say, logDay, taskById,
        projectName: (key) => catalog.items(catalog.state, 'projects').find((p) => p.key === key)?.name || '',
        tasksWith: (draft) => allTasks(draft),
        draft: () => state.draft,
        render() { cached = null; render(); }
    };

    const planner = window.ToolboxJiraSchedulePlan.create(board);
    const filler = window.ToolboxJiraScheduleFill.create(board);
    const saver = window.ToolboxJiraScheduleSave.create(board, {
        /** ids whose change is in Jira now; anything else stays in the draft. */
        onSaved(ids) {
            const next = new Map(state.draft);
            ids.forEach((id) => next.delete(id));
            state.draft = next;
            state.history = [];
            state.summary = null;
            cached = null;
            load(true);
        }
    });

    window.Toolbox?.pendingChanges?.add(() => state.draft.size);
    window.addEventListener('beforeunload', (event) => {
        if (!state.draft.size) return;
        event.preventDefault();
        event.returnValue = '';
    });

    // ------------------------------------------------------------------ dragging

    function clearDrag() {
        state.dragging = null;
        root.classList.remove('is-dragging');
        root.querySelectorAll('.is-allowed, .is-blocked, .is-over-drop, .is-dragged').forEach((el) => el.classList.remove('is-allowed', 'is-blocked', 'is-over-drop', 'is-dragged'));
    }

    const zoneOf = (target) => target.closest?.('[data-sch-day], [data-sch-pool-zone]');
    const zoneDate = (zone) => zone.dataset.schDay || null;

    root.addEventListener('dragstart', (event) => {
        const card = event.target.closest?.('[data-sch-card]');
        const task = card && taskById(card.dataset.schCard);
        if (!task) return;
        const why = refusal(task, null);
        if (why) {
            event.preventDefault();
            notify(why, 'info');
            return;
        }
        state.dragging = task.id;
        event.dataTransfer.setData('text/plain', task.key);
        event.dataTransfer.effectAllowed = 'move';
        // After the browser took its picture of the card.
        window.setTimeout(() => {
            if (state.dragging !== task.id) return;
            root.classList.add('is-dragging');
            card.classList.add('is-dragged');
            root.querySelectorAll('[data-sch-day], [data-sch-pool-zone]').forEach((zone) => {
                const date = zoneDate(zone);
                const here = date ? date === task.date && onBoard(task) : !onBoard(task);
                if (here) return;
                const refused = refusal(task, date);
                zone.classList.add(refused ? 'is-blocked' : 'is-allowed');
                const hint = zone.querySelector('.sch-drop');
                if (hint) hint.textContent = refused || text['Day.drop'];
            });
        }, 0);
    });
    root.addEventListener('dragover', (event) => {
        const zone = state.dragging && zoneOf(event.target);
        if (!zone?.classList.contains('is-allowed')) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'move';
        if (zone.classList.contains('is-over-drop')) return;
        root.querySelectorAll('.is-over-drop').forEach((el) => el.classList.remove('is-over-drop'));
        zone.classList.add('is-over-drop');
    });
    root.addEventListener('dragleave', (event) => {
        const zone = zoneOf(event.target);
        if (zone && !zone.contains(event.relatedTarget)) zone.classList.remove('is-over-drop');
    });
    root.addEventListener('drop', (event) => {
        const zone = state.dragging && zoneOf(event.target);
        if (!zone?.classList.contains('is-allowed')) return;
        event.preventDefault();
        const id = state.dragging;
        clearDrag();
        if (zoneDate(zone)) moveTo(id, zoneDate(zone));
        else unplan(id);
    });
    root.addEventListener('dragend', clearDrag);

    // ------------------------------------------------------------------ events

    els.prev.addEventListener('click', () => goWeek(rules.addDays(state.week, -7)));
    els.next.addEventListener('click', () => goWeek(rules.addDays(state.week, 7)));
    els.today.addEventListener('click', () => goWeek(state.today));
    els.refresh.addEventListener('click', () => load(Boolean(state.data)));
    els.settings.addEventListener('click', () => planner.openSettings());
    els.auto.addEventListener('click', () => planner.openAuto());
    els.compact.addEventListener('click', () => planner.openCompact());
    els.unlockAll.addEventListener('click', unlockAll);
    els.undo.addEventListener('click', undo);
    els.discard.addEventListener('click', discard);
    els.save.addEventListener('click', () => saver.open());
    els.logPlaced.addEventListener('click', () => startLogOf(placedTasks()));
    els.search.addEventListener('input', () => {
        state.query = els.search.value;
        renderPool();
    });
    els.poolToggle.addEventListener('click', () => {
        const open = root.classList.toggle('is-pool-open');
        els.poolToggle.setAttribute('aria-expanded', String(open));
    });

    root.addEventListener('click', (event) => {
        if (J.onKeyLink(event)) return;
        const at = (name) => event.target.closest(`[data-sch-${name}]`);
        const week = at('week');
        if (week && week.dataset.schWeek) return void goWeek(week.dataset.schWeek);
        const pick = at('pick');
        if (pick) {
            state.day = pick.dataset.schPick;
            render();
            return;
        }
        const group = at('group');
        if (group) {
            const id = group.dataset.schGroup;
            state.prefs.closed = state.prefs.closed.includes(id) ? state.prefs.closed.filter((x) => x !== id) : state.prefs.closed.concat(id);
            savePrefs();
            render();
            return;
        }
        const box = at('check');
        if (box) {
            check([box.dataset.schCheck], box.checked);
            cardOf(box.dataset.schCheck)?.focus({ preventScroll: true });
            return;
        }
        const tick = at('tick-day');
        if (tick) {
            const list = tickable(onDay(tick.dataset.schTickDay));
            check(list.map((task) => task.id), !dayTicked(list));
            return;
        }
        const lock = at('lock') || at('lock-day') || at('bulk-lock');
        if (lock) {
            const { schLock: id, schLockDay: day, schOn } = lock.dataset;
            return void setLocks(id ? [taskById(id)] : day ? onDay(day) : checkedTasks(), schOn === 'true');
        }
        if (at('bulk-log')) return void startLogOf(checkedTasks());
        if (at('bulk-clear')) {
            state.checked.clear();
            render();
            return;
        }
        if (at('off')) return void toggleOff(at('off').dataset.schOff);
        if (at('show')) return void show(at('show').dataset.schShow);
        if (at('summary-undo')) return void undo();
        if (at('summary-close')) {
            state.summary = null;
            render();
            return;
        }
        if (at('reload')) return void load();
        if (at('past-retry')) {
            state.pastStatus = 'loading';
            render();
            return void loadPast();
        }
        if (at('fill')) return void filler.open(at('fill').dataset.schFill);
        if (at('log-day')) return void logDay(at('log-day').dataset.schLogDay);
        if (at('edit')) return void edit.open(taskById(at('edit').dataset.schEdit));
        const more = at('menu');
        if (more) {
            const box = more.getBoundingClientRect();
            openMenu(taskById(more.dataset.schMenu), box.left, box.bottom + 4, more);
            return;
        }
        const card = at('card');
        if (!card) return;
        // While cards are being picked, and with Ctrl, a click picks one more instead of opening it.
        const task = taskById(card.dataset.schCard);
        if ((state.checked.size || event.ctrlKey || event.metaKey) && !task?.virtual) {
            toggleCheck(card.dataset.schCard);
            cardOf(card.dataset.schCard)?.focus({ preventScroll: true });
        } else select(card.dataset.schCard, true);
    });
    root.addEventListener('contextmenu', (event) => {
        const card = event.target.closest('[data-sch-card]');
        const task = card && taskById(card.dataset.schCard);
        if (!task) return;
        event.preventDefault();
        openMenu(task, event.clientX, event.clientY, card);
    });
    root.addEventListener('keydown', (event) => {
        const card = event.target.closest?.('[data-sch-card]');
        if (!card || event.target !== card) return;
        const task = taskById(card.dataset.schCard);
        if ((event.key === 'F10' && event.shiftKey) || event.key === 'ContextMenu') {
            event.preventDefault();
            menuAt(task);
        } else if (event.key === 'Enter' || event.key === ' ') {
            event.preventDefault();
            select(task.id, true);
        } else if (!event.shiftKey && ['ArrowDown', 'ArrowUp'].includes(event.key)) {
            event.preventDefault();
            step(event.key === 'ArrowDown' ? 1 : -1);
        }
    });

    els.drawer.addEventListener('click', (event) => {
        const at = (name) => event.target.closest(`[data-sch-${name}]`);
        if (at('drawer-close')) closeDrawer();
        else if (at('edit')) edit.open(taskById(at('edit').dataset.schEdit));
        else if (at('log')) startLog(taskById(at('log').dataset.schLog));
        else if (at('lock')) {
            const { schLock, schOn } = at('lock').dataset;
            setLocks([taskById(schLock)], schOn === 'true');
            els.drawerBody.querySelector(`[data-sch-lock][data-sch-on="${schOn}"]`)?.focus();
        }
    });

    window.addEventListener('resize', fitHeight);

    // ------------------------------------------------------------------ keys and Ctrl+K

    /** The card the keys act on: the one with the focus, else the picked one. */
    function current() {
        const card = document.activeElement?.closest?.('[data-sch-card]');
        return taskById(card?.dataset.schCard || state.selected);
    }

    function step(delta) {
        // On a phone the cards of the other days are there but not shown.
        const cards = Array.from(root.querySelectorAll('[data-sch-card]')).filter((card) => card.offsetParent);
        if (!cards.length) return;
        const at = cards.findIndex((card) => card.dataset.schCard === current()?.id);
        const next = cards[at < 0 ? (delta > 0 ? 0 : cards.length - 1) : Math.max(0, Math.min(cards.length - 1, at + delta))];
        select(next.dataset.schCard, false);
    }

    /** One working day earlier or later, a past one only while it takes work; from the list, onto the first day from today on. */
    function shift(delta) {
        const task = current();
        if (!task) return;
        const days = shownDays().filter((iso) => iso === task.date || (iso >= state.today ? !state.prefs.settings.off.includes(iso) : !refusal(task, iso)));
        const at = onBoard(task) ? days.indexOf(task.date) : -1;
        const next = at < 0 ? (delta > 0 ? days.find((iso) => iso >= state.today) : null) : days[at + delta];
        if (refusal(task, null)) notify(refusal(task, null), 'info');
        else if (!next) notify(text['Why.weekEdge'], 'info');
        else if (moveTo(task.id, next)) {
            state.day = next;
            if (narrow.matches) render();
            cardOf(task.id)?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        }
    }

    const keys = window.Toolbox?.keys;
    const idle = () => !mover.menuOpen() && state.status === 'ready';
    const picked = () => idle() && Boolean(current());
    if (keys) {
        const focusSearch = () => {
            root.classList.add('is-pool-open');
            els.search.focus();
            els.search.select();
        };
        keys.add({ keys: '/', label: keys.label('search'), run: focusSearch });
        keys.add({ keys: 'j', display: ['J', 'K'], label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && idle(), run: () => step(1) });
        keys.add({ keys: 'k', hidden: true, label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && idle(), run: () => step(-1) });
        keys.add({ keys: 'shift+arrowright', display: ['Shift ←', '→'], label: text['Keys.Shift'], when: picked, run: () => shift(1) });
        keys.add({ keys: 'shift+arrowleft', hidden: true, label: text['Keys.Shift'], when: picked, run: () => shift(-1) });
        keys.add({ keys: '[', display: ['[ ]'], label: text['Keys.Week'], when: () => idle() && !els.prev.disabled, run: () => els.prev.click() });
        keys.add({ keys: ']', hidden: true, label: text['Keys.Week'], when: () => idle() && !els.next.disabled, run: () => els.next.click() });
        keys.add({ keys: 't', label: text['Keys.Menu'], when: picked, run: () => menuAt(current()) });
        keys.add({ keys: 'e', label: text['Keys.Edit'], when: () => picked() && current().open && !current().locked, run: () => edit.open(current()) });
        keys.add({ keys: 'l', label: text['Keys.Log'], when: () => picked() && !current().virtual, run: () => (state.checked.has(current().id) ? startLogOf(checkedTasks()) : startLog(current())) });
        keys.add({ keys: 'x', label: text['Keys.Tick'], when: () => picked() && !current().virtual, run: () => toggleCheck(current().id) });
        keys.add({ keys: 'p', label: text['Keys.Lock'], when: () => picked() && current().open && !current().virtual, run: () => setLocks([current()], !current().locked) });
        keys.add({ keys: 'mod+z', label: text['Keys.Undo'], when: () => state.history.length > 0, run: undo });
        keys.add({
            keys: 'escape', hidden: true, label: text['Keys.Close'], when: () => (drawerOpen() || state.checked.size > 0) && idle(),
            run() {
                if (drawerOpen()) return void closeDrawer();
                state.checked.clear();
                render();
            }
        });
    }

    const palette = window.Toolbox?.palette;
    if (palette) {
        const command = (id, glyph, keywords, run) => palette.add({ id: 'sch-' + id, label: text['Cmd.' + id], icon: glyph, keywords, run });
        command('auto', 'wand-sparkles', 'xep lich tu dong auto schedule uu tien', () => els.auto.click());
        command('compact', 'arrow-left-right', 'don lich qua tai task chen overload', () => els.compact.click());
        command('save', 'upload', 'ghi luu lich jira due date save', () => (state.draft.size > placedTasks().length ? saver.open() : notify(text['Said.nothing'], 'info')));
        command('fill', 'clock', 'bo sung gio ngay da qua thieu gio log fill past day', () => {
            const day = Array.from({ length: rules.HOLD_DAYS }, (_, i) => rules.addDays(state.today, -1 - i)).find((iso) => rules.isOpenDay(iso, dayContext()));
            if (day) filler.open(day);
            else notify(text['Said.noFill'], 'info');
        });
        command('today', 'calendar', 'tuan nay hom nay today week', () => els.today.click());
        command('settings', 'settings', 'cai dat gio lam ngay nghi settings', () => planner.openSettings());
        command('refresh', 'refresh-cw', 'refresh lam moi lich', () => els.refresh.click());
    }

    // A sync of the workflows can tell better which parents still wait for a subtask.
    window.addEventListener('toolbox:jira-catalog', () => {
        if (state.status !== 'ready') return;
        rebuild();
        render();
    });

    load();
})(window, document);
