// Requests screen (/requests.html, Views/JiraRequests/Index.cshtml).
// - GET /JiraRequests/Data gives my subtasks, their parents and my open parents; the tabs come from
//   Content/js/jira-request-rules.js, with each parent's workflow from the Workflow catalog.
// - The list shows at once; the history that tells a reopened parent is read after it, only for the
//   parents it can matter for (POST /JiraRequests/History).
// - The detail reads its text, sibling subtasks and history when their tab opens.
// - Status changes go through Content/js/jira-move.js: one subtask, several ticked ones (each by its
//   own steps), or the parent of a finished subtask on to Ready To Test. Always confirmed first.
// - Time is logged through Content/js/jira-worklog.js, on its own or before subtasks are finished.
// - New subtasks go through Content/js/jira-subtask.js: picking a parent up, working on one that
//   came back, or one more under the same parent. Several waiting parents are picked up at once
//   through Content/js/jira-accept.js.
// Nothing reloads on a timer: Refresh, or another choice of days, reads Jira again.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-rq-page]');
    const J = window.ToolboxJira;
    const catalog = window.ToolboxJiraCatalog;
    const rules = window.ToolboxJiraRequestRules;
    if (!root || !J || !catalog || !rules) {
        return;
    }

    const config = J.parseJsonScript('jira-requests-config') || {};
    const text = config.text || {};
    const find = (name) => root.querySelector(`[data-rq-${name}]`);
    const els = {
        search: find('search'), hideDone: find('hide-done'), daysField: find('days-field'), days: find('days'), sort: find('sort'), logged: find('logged'), refresh: find('refresh'),
        tabs: find('tabs'), chips: find('chips'), chipsRow: find('chips-row'), counter: find('counter'), notes: find('notes'),
        body: find('body'), list: find('list'), detail: find('detail'), bulk: find('bulk'), checkAll: find('check-all')
    };

    const ICONS = {
        all: 'list', waiting: 'inbox', accepted: 'square-check', doing: 'play', done: 'circle-check',
        pending: 'clock', reopened: 'undo-2', missing: 'file-warning', today: 'calendar', rejected: 'ban'
    };
    const TONES = { pending: 'is-warning', reopened: 'is-danger', missing: 'is-warning' };
    const TAB_CHIPS = ['nosubtask', 'nolog'];   // only under "missing"
    const DETAIL_TABS = ['content', 'siblings', 'history'];

    const state = {
        prefs: loadPrefs(),
        status: 'loading',      // loading | ready | error
        error: '',
        data: null,
        items: [],
        histories: new Map(),   // issue key → status moves
        historyStatus: 'idle',  // idle | loading | error
        loadedAt: null,
        token: 0,               // answers of an older read are dropped
        query: '',
        chips: new Set(),
        selected: null,         // item id
        checked: new Set(),     // ids of rows ticked for a change of several at once, shown or not
        anchor: null,           // the last ticked row: Shift+click ticks from there
        detailTab: 'content',
        reads: new Map()        // "kind:key" → { status, value, error }: what the detail read
    };

    // ------------------------------------------------------------------ helpers

    const esc = J.escapeHtml;
    const fmt = J.template;
    const { wallDateTime, priorityTone } = J;
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
    const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
    const request = (url, body) => J.request(url, body, config);
    const withKey = (url, key) => url + '?key=' + encodeURIComponent(key);
    const pill = (issue) => J.statusPill(issue.status, issue.statusTone);
    const keyLink = (key, inRow) => J.keyLink(key, config.browseBase, text.OpenInJira, inRow);
    const estimate = (issue) => (issue.estimateHours ? J.displayHours(issue.estimateHours) : text.NoEstimate);
    const priority = (issue) => `<span class="wf-prio ${priorityTone(issue.priority)}">${esc(issue.priority || '–')}</span>`;

    // Where an issue can go, the menu and the confirm dialog.
    const mover = window.ToolboxJiraMove.create({
        onDone: applyResults,
        onLive(key) {
            const item = selectedItem();
            if (item && (item.issue.key === key || item.parent?.key === key)) renderDetail();
            renderBulk();
            newSubtask.onLive(key);
            acceptMany.onLive(key);
            logTime.onLive(key);
        }
    });

    const newSubtask = window.ToolboxJiraSubtask.create({ config, mover, onCreated: (issues, parentKey) => applyCreated([{ issues, parentKey }]) });

    const acceptMany = window.ToolboxJiraAccept.create({ config, mover, onCreated: applyCreated });

    const logTime = window.ToolboxJiraWorklog.create({
        config, mover, onLogged,
        choicesFor: (issues) => choicesOf(issues.map((issue) => ({ issue }))),
        onMoveOnly: moveOnly,
        others: (keys) => state.items.filter((x) => !x.virtual && !x.rejected && !keys.includes(x.issue.key)).map((x) => x.issue)
            .sort((a, b) => (a.statusCategory === 'done') - (b.statusCategory === 'done')),
        parentsReady
    });

    const canLog = (item) => Boolean(item) && !item.virtual;

    function startLog(items) {
        if (items.length > config.maxLogIssues) window.Toolbox?.notify?.(fmt(text['Log.TooMany'], number(config.maxLogIssues)), 'info');
        else if (items.length) logTime.open({ issues: items.map((x) => x.issue), today: state.data.today });
    }

    // The hours of the day and the history of these issues changed; a finished one is not missing its hours any more.
    function onLogged(keys, times) {
        (state.data?.subtasks || []).filter((x) => times.has(x.key)).forEach((x) => {
            x.spentSeconds = times.get(x.key).spentSeconds;
            x.loggedHours = x.spentSeconds / 3600;
        });
        rebuild();
        render();
        keys.forEach((key) => state.reads.delete('timeline:' + key));
        loadLogged();
        loadPane();
    }

    /** Parents of these subtasks that can go on to testing now: every subtask of theirs is done, other people's too. */
    async function parentsReady(keys) {
        const token = state.token;
        const items = new Map(state.items.filter((x) => x.tab === 'pending' && keys.includes(x.issue.key)).map((x) => [x.parent.key, x]));
        const found = await Promise.all(Array.from(items.values(), async (item) => {
            const { key } = item.parent;
            let value;
            try {
                value = await READERS.siblings(key);
            } catch (error) {
                return null;
            }
            if (token !== state.token) return null;
            // Jira's search can be behind: what was just moved is known here.
            const own = new Map(state.data.subtasks.map((x) => [x.key, x]));
            state.reads.set('siblings:' + key, { status: 'ready', value: Object.assign({}, value, { mine: value.mine.map((x) => own.get(x.key) || x) }) });
            if (mover.routesFor(item.parent) === null) await mover.loadLive(item.parent);
            const push = pushOf(item);
            return push?.ready ? { key, to: push.route.to.name, push: () => startPush(item) } : null;
        }));
        return found.filter(Boolean);
    }

    const canAdd = (item) => Boolean(item?.parent);

    /** Picks waiting parents up: one in its own dialog with every field, several with a row each. */
    function startAccept(items) {
        if (items.length > config.maxAccept) window.Toolbox?.notify?.(fmt(text['Accept.TooMany'], number(config.maxAccept)), 'info');
        else if (items.length === 1) startNew(items[0]);
        else if (items.length) acceptMany.open({ parents: items.map((x) => x.issue), today: state.data.today });
    }

    function startNew(item) {
        if (!canAdd(item)) return;
        const isMine = item.virtual || item.parent.assigneeName.toLowerCase() === item.issue.assigneeName.toLowerCase();
        newSubtask.open({ parent: Object.assign({ isMine }, item.parent), kind: rules.subtaskKind(item), today: state.data.today });
    }

    function loadPrefs() {
        const prefs = { tab: 'all', hideDone: true, days: '30', sort: 'due' };
        try {
            const saved = JSON.parse(window.localStorage.getItem(config.storageKey) || 'null') || {};
            prefs.hideDone = saved.hideDone !== false;
            if (rules.TABS.includes(saved.tab) && !(prefs.hideDone && saved.tab === 'done')) prefs.tab = saved.tab;
            if (Array.from(els.days.options).some((o) => o.value === saved.days)) prefs.days = saved.days;
            if (Array.from(els.sort.options).some((o) => o.value === saved.sort)) prefs.sort = saved.sort;
        } catch (error) {
            // A browser without storage starts from the defaults.
        }
        return prefs;
    }

    function savePrefs() {
        try {
            window.localStorage.setItem(config.storageKey, JSON.stringify(state.prefs));
        } catch (error) {
            // Only a convenience.
        }
    }

    // ------------------------------------------------------------------ sorting into tabs

    /** The parent's workflow as the rules read it, or null when the catalog has none for it. */
    function workflowOf(parent) {
        const { workflow } = catalog.workflowFor(parent.project, parent.issueTypeId || parent.issueType);
        return workflow ? { statuses: catalog.statusesOf(workflow), transitions: workflow.transitions || [] } : null;
    }

    function rebuild() {
        state.items = state.data ? rules.build(state.data, workflowOf, state.histories) : [];
        if (!state.items.some((x) => x.id === state.selected)) state.selected = null;
        // A failed read empties the list for a moment only: what was ticked stays ticked.
        if (state.data) state.checked = new Set(state.items.filter((x) => state.checked.has(x.id)).map((x) => x.id));
    }

    // What is finished stays out of sight, with its tab, until it is asked for (owner decision 2026-12-22).
    const listed = () => (state.prefs.hideDone ? state.items.filter((x) => !rules.isSettled(x)) : state.items);
    const tabs = () => rules.TABS.filter((tab) => tab !== 'done' || !state.prefs.hideDone);
    // What is finished without a subtask or an hour still asks for something: hiding does not touch it.
    const rowsOf = (tab) => (tab === 'missing' ? state.items : listed()).filter((item) => rules.inTab(item, tab));
    const inTab = () => rowsOf(state.prefs.tab);
    const visible = () => rules.sort(inTab().filter((item) => rules.matches(item, state.query, state.chips)), state.prefs.sort);
    const selectedItem = () => state.items.find((x) => x.id === state.selected) || null;
    const checkedItems = () => state.items.filter((x) => !x.virtual && state.checked.has(x.id));
    const checkedWaiting = () => state.items.filter((x) => x.virtual && state.checked.has(x.id));

    // ------------------------------------------------------------------ reading

    // The catalog usually answers first (it is kept on this machine). Without waiting for it the
    // list would show once told by names and jump when it arrives; a slow one is not waited for.
    const catalogReady = Promise.race([
        catalog.ensure().catch(() => null),
        new Promise((resolve) => window.addEventListener('toolbox:jira-catalog', resolve, { once: true })),
        new Promise((resolve) => window.setTimeout(resolve, 3000))
    ]);

    async function load() {
        const token = ++state.token;
        state.status = 'loading';
        state.histories = new Map();
        state.historyStatus = 'idle';
        state.reads.clear();
        mover.live.clear();
        render();
        loadLogged();
        try {
            const [data] = await Promise.all([request(config.dataUrl + '?days=' + state.prefs.days), catalogReady]);
            if (token !== state.token) return;
            state.data = data;
            state.status = 'ready';
            state.loadedAt = new Date();
        } catch (error) {
            if (token !== state.token) return;
            state.data = null;
            state.status = 'error';
            state.error = error?.message || text.LoadFailed;
        }
        rebuild();
        render();
        loadPane();
        if (state.data) readHistories();
    }

    async function fetchHistories(keys, token) {
        for (let i = 0; i < keys.length; i += config.maxKeys) {
            const part = keys.slice(i, i + config.maxKeys);
            const found = await request(config.historyUrl, { keys: part });
            if (token !== state.token) return false;
            part.forEach((key) => state.histories.set(key, found[key] || []));
        }
        return true;
    }

    /** The parents first, then the subtasks of those that came back. */
    async function readHistories() {
        const token = state.token;
        const missing = (keys) => keys.filter((key) => !state.histories.has(key));
        const parents = missing(rules.parentsToCheck(state.items));
        if (state.historyStatus === 'loading') return;
        state.historyStatus = 'loading';
        renderNotes();
        try {
            if (!await fetchHistories(parents, token)) return;
            if (!await fetchHistories(missing(rules.subtasksToCheck(state.items, state.histories)), token)) return;
            state.historyStatus = 'idle';
        } catch (error) {
            if (token !== state.token) return;
            state.historyStatus = 'error';
        }
        rebuild();
        render();
        // A status changed meanwhile can bring in another parent to check.
        if (state.historyStatus === 'idle' && missing(rules.parentsToCheck(state.items)).length) readHistories();
    }

    async function loadLogged() {
        try {
            const { hours, target } = await request(config.todayHoursUrl);
            els.logged.textContent = target > 0 ? fmt(text.LoggedOf, J.displayHours(hours), J.displayHours(target)) : fmt(text.Logged, J.displayHours(hours));
        } catch (error) {
            // Only an extra: the list does not depend on it.
            els.logged.textContent = '';
        }
    }

    // What the open detail tab needs, each read once until Refresh.
    const READERS = {
        issue: (key) => request(withKey(config.issueUrl, key)),
        siblings: (key) => request(withKey(config.siblingsUrl, key)),
        timeline: (key) => request(withKey(config.timelineUrl, key)),
        history: async (key) => state.histories.get(key) || (await request(config.historyUrl, { keys: [key] }))[key] || []
    };

    function neededReads(item) {
        const parentKey = item.parent?.key || item.issue.parent;
        const siblings = parentKey ? [['siblings', parentKey]] : [];
        if (state.detailTab === 'siblings') return siblings;
        // The button in the "not finished" banner says how many subtasks of the parent are done.
        const forBanner = item.tab === 'pending' ? siblings : [];
        if (state.detailTab === 'history') {
            return forBanner.concat([['timeline', item.issue.key]], !item.virtual && parentKey ? [['history', parentKey]] : []);
        }
        return forBanner.concat([['issue', item.issue.key]], !item.virtual && parentKey ? [['issue', parentKey]] : []);
    }

    const readOf = (kind, key) => state.reads.get(kind + ':' + key) || { status: 'loading' };

    function loadPane() {
        const item = selectedItem();
        if (!item) return;
        const token = state.token;
        neededReads(item).forEach(async ([kind, key]) => {
            const id = kind + ':' + key;
            if (state.reads.has(id) && state.reads.get(id).status !== 'error') return;
            state.reads.set(id, { status: 'loading' });
            let read;
            try {
                read = { status: 'ready', value: await READERS[kind](key) };
            } catch (error) {
                read = { status: 'error', error: error?.message || text.DetailFailed };
            }
            if (token !== state.token) return;
            state.reads.set(id, read);
            const now = selectedItem();
            if (now && neededReads(now).some(([k, v]) => k + ':' + v === id)) renderPane();
        });
        renderDetail();
    }

    // ------------------------------------------------------------------ rendering: tabs, chips, notes

    function renderTabs() {
        const counts = Object.fromEntries(rules.TABS.map((tab) => [tab, rowsOf(tab).length]));
        els.tabs.style.setProperty('--rq-tab-count', tabs().length);
        els.tabs.innerHTML = tabs().map((tab) => {
            const active = tab === state.prefs.tab;
            const tone = counts[tab] ? TONES[tab] || '' : '';
            return `<div class="wf-tab rq-tab ${tone}${active ? ' is-active' : ''}" role="presentation">`
                + `<button type="button" class="wf-tab-open" role="tab" aria-selected="${active}" tabindex="${active ? 0 : -1}" data-rq-tab="${tab}" title="${esc(text['Tab.' + tab])}">`
                + `${icon(ICONS[tab], 14)}<span class="wf-tab-label">${esc(text['Tab.' + tab])}</span>`
                + `<span class="wf-tab-count">${state.status === 'ready' ? number(counts[tab]) : state.status === 'error' ? '–' : '…'}</span></button></div>`;
        }).join('');
    }

    function renderChips() {
        const items = inTab();
        els.chipsRow.hidden = state.status !== 'ready';
        els.chips.innerHTML = Object.keys(rules.CHIPS)
            // Rejected subtasks are listed under All only.
            .filter((chip) => chip !== 'rejected' || (state.prefs.tab === 'all' && !state.prefs.hideDone))
            .filter((chip) => !TAB_CHIPS.includes(chip) || state.prefs.tab === 'missing')
            .map((chip) => `<button type="button" class="tbx-chip" data-rq-chip="${chip}" aria-pressed="${state.chips.has(chip)}">${esc(text['Chip.' + chip])}`
                + `<span class="tbx-chip-count">${number(items.filter(rules.CHIPS[chip]).length)}</span></button>`)
            .join('');
        const loaded = state.loadedAt && window.Toolbox?.format ? ' · ' + fmt(text.Loaded, window.Toolbox.format.time(state.loadedAt)) : '';
        els.counter.textContent = state.status === 'ready' ? fmt(text.Counter, number(visible().length), number(items.length)) + loaded : '';
    }

    function renderNotes() {
        const notes = [];
        const retry = `<button type="button" class="btn btn-link btn-sm" data-rq-history-retry>${esc(text.Retry)}</button>`;
        if (state.status === 'ready') {
            if (state.prefs.tab === 'missing') notes.push(esc(text['Note.missing']));
            if (state.data.truncated) notes.push(esc(fmt(text.Truncated, number(config.maxIssues))));
            const guessed = new Set(state.items.filter((x) => x.guessed).map((x) => x.parent.key)).size;
            if (guessed) notes.push(`${esc(fmt(text['Note.Guessed'], number(guessed)))} <a href="${esc(config.catalogUrl)}">${esc(text.OpenCatalogs)}</a>`);
            if (state.historyStatus === 'loading' && rules.parentsToCheck(state.items).length) notes.push(esc(text['Note.HistoryReading']));
            if (state.historyStatus === 'error') notes.push(esc(text['Note.HistoryFailed']) + ' ' + retry);
        }
        els.notes.innerHTML = notes.map((note) => `<p class="rq-note">${note}</p>`).join('');
        fitHeight();
    }

    // ------------------------------------------------------------------ rendering: list

    function skeleton(rows) {
        return `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">`
            + '<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>'.repeat(rows) + '</div>';
    }

    function errorBlock(message, action) {
        return `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<div><p class="mb-2">${esc(message)}</p>`
            + `<button type="button" class="btn btn-outline-secondary btn-sm" data-rq-${action}>${icon('refresh-cw')}${esc(text.Retry)}</button></div></div>`;
    }

    function emptyBlock(message, glyph) {
        return `<div class="tbx-empty" role="status"><span class="tbx-empty-icon">${icon(glyph, 20)}</span><p class="tbx-empty-text">${esc(message)}</p></div>`;
    }

    function dueHtml(issue) {
        const open = issue.statusCategory !== 'done';
        if (!issue.dueDate) return `<span class="rq-due is-plain">${esc(open ? text.NoDue : '')}</span>`;
        const date = J.displayDate(issue.dueDate);
        if (issue.daysLate > 0) return `<span class="rq-due is-late" title="${esc(date)}">${esc(fmt(text.Late, number(issue.daysLate)))}</span>`;
        if (open && issue.dueDate === state.data.today) return `<span class="rq-due is-today" title="${esc(date)}">${esc(text.Today)}</span>`;
        return `<span class="rq-due is-plain">${esc(date)}</span>`;
    }

    function parentText(item) {
        if (item.virtual) return [item.issue.issueType, item.issue.project].filter(Boolean).join(' · ');
        if (!item.parent) return text.ParentUnreadable;
        return [item.parent.issueType, item.parent.status].filter(Boolean).join(' · ');
    }

    const noSubtaskText = (item) => (item.issue.subtaskCount > 0 ? text.NoOwnSubtask : text.NoSubtask);

    function rowHtml(item) {
        const { issue } = item;
        const selected = item.id === state.selected;
        const checked = state.checked.has(item.id);
        const kind = item.rejected ? 'rejected' : item.tab;
        const parentKey = item.virtual ? '' : item.parent?.key || issue.parent;
        const warn = (tone, label) => `<span class="tbx-pill ${tone}">${esc(label)}</span>`;
        const sync = (TONES[kind] && kind !== 'missing' ? warn(TONES[kind], text['Sync.' + kind]) : '')
            + (item.missing ? warn('is-warning', item.missing === 'log' ? text['Sync.missingLog'] : issue.subtaskCount > 0 ? text['Sync.missingOwn'] : text['Sync.missingSubtask']) : '');
        return `<li class="wf-row rq-row is-${kind}${item.virtual ? ' is-virtual' : ''}${selected ? ' is-selected' : ''}${checked ? ' is-checked' : ''}" role="option" aria-selected="${selected}" tabindex="${selected ? 0 : -1}" data-rq-id="${esc(item.id)}">`
            + `<input class="form-check-input wf-check" type="checkbox" tabindex="-1" data-rq-check="${esc(item.id)}" aria-label="${esc(fmt(text['Move.Select'], issue.key))}"${checked ? ' checked' : ''}>`
            + `<span class="rq-row-icon" title="${esc(text['Tab.' + kind])}">${icon(ICONS[kind], 16)}</span>`
            + '<div class="wf-row-body"><div class="wf-row-top">'
            + keyLink(issue.key, true)
            + (item.virtual && !item.missing ? `<span class="rq-row-hint">(${esc(noSubtaskText(item))})</span>` : '')
            + pill(issue) + sync
            + (issue.isWaiting ? `<span class="wf-waiting" title="${esc(text.Waiting)}">${icon('pause', 14)}</span>` : '')
            + dueHtml(issue)
            + '</div>'
            + `<div class="wf-row-title" title="${esc(issue.summary)}">${esc(issue.summary)}</div>`
            + `<div class="wf-row-meta"><span class="wf-row-where" title="${esc(item.parent?.summary || '')}">${parentKey ? keyLink(parentKey, true) + ' · ' : ''}${esc(parentText(item))}</span>`
            + `<span class="wf-row-facts">${priority(issue)}<span>${esc(estimate(issue))}</span></span></div></div></li>`;
    }

    function renderList() {
        const { scrollTop } = els.list;
        drawList();
        els.list.scrollTop = scrollTop;
        renderCheckAll();
    }

    function drawList() {
        if (state.status === 'loading') {
            els.list.innerHTML = skeleton(8);
            return;
        }
        if (state.status === 'error') {
            els.list.innerHTML = errorBlock(state.error, 'reload');
            return;
        }
        const items = visible();
        if (!items.length) {
            const { tab } = state.prefs;
            els.list.innerHTML = inTab().length ? emptyBlock(text.EmptySearch, 'search') : emptyBlock(text['Empty.' + tab], ICONS[tab]);
            return;
        }
        els.list.innerHTML = `<ul class="wf-list" role="listbox" aria-label="${esc(text.ListLabel)}">${items.map(rowHtml).join('')}</ul>`;
        // The list is one Tab stop: the picked row, or the first one.
        if (!els.list.querySelector('[tabindex="0"]')) els.list.querySelector('[data-rq-id]').tabIndex = 0;
    }

    // ------------------------------------------------------------------ rendering: detail

    const field = (label, value) => `<div class="wf-field"><dt>${esc(label)}</dt><dd>${value}</dd></div>`;

    // A finished parent is not picked up any more: it only gets the subtask it lacks.
    const newText = (item) => text['New.' + (item.missing === 'subtask' ? 'missing' : rules.subtaskKind(item))];
    const newButton = (item, tone) => `<button type="button" class="btn btn-sm ${tone}" data-rq-new>${icon('plus', 14)}${esc(newText(item))}</button>`;

    function banner(item) {
        const { issue, parent } = item;
        const parts = [];
        const add = (tone, glyph, message, action) => parts.push(`<div class="rq-banner ${tone}">${icon(glyph)}<div><p>${esc(message)}</p>${action ? `<div class="rq-push">${action}</div>` : ''}</div></div>`);
        if (item.missing === 'log') {
            add('is-warning', 'file-warning', issue.statusCategory === 'done' ? text['Banner.missingLog'] : fmt(text['Banner.missingLogParent'], parent.status));
        }
        if (item.virtual && item.missing) {
            add('is-warning', 'file-warning', issue.subtaskCount > 0 ? fmt(text['Banner.missingOwn'], issue.status, number(issue.subtaskCount)) : fmt(text['Banner.missingSubtask'], issue.status), newButton(item, 'btn-primary'));
        } else if (item.virtual) {
            add('', 'inbox', issue.subtaskCount > 0 ? fmt(text['Banner.waitingOthers'], number(issue.subtaskCount)) : text['Banner.waiting'], newButton(item, 'btn-primary'));
        } else if (item.tab === 'reopened') {
            add('is-danger', 'undo-2', fmt(text['Banner.reopened'], wallDateTime(item.reopen.at), item.reopen.from, item.reopen.to, item.reopen.by || '–'), newButton(item, 'btn-primary'));
        } else if (item.tab === 'pending') {
            parts.push(`<div class="rq-banner is-warning">${icon('clock')}<div><p>${esc(fmt(text['Banner.pending'], parent.status))}</p>${pushHtml(item)}</div></div>`);
        } else if (issue.statusCategory !== 'done' && (item.stage === 'after' || item.stage === 'closed')) {
            add('is-warning', 'triangle-alert', fmt(text['Banner.ahead'], parent.status));
        }
        return parts.join('') + (item.guessed ? `<p class="wf-muted mb-0">${esc(text['Banner.guessed'])}</p>` : '');
    }

    /** What moving this row's parent on to Ready To Test takes; undefined while its steps are being read. */
    function pushOf(item) {
        const routes = mover.routesFor(item.parent);
        if (routes === null) {
            mover.loadLive(item.parent);
            const read = mover.live.get(item.parent.key);
            return read?.status === 'error' ? null : undefined;
        }
        const siblings = readOf('siblings', item.parent.key);
        return rules.parentPush(item, routes, siblings.status === 'ready' ? siblings.value : null);
    }

    function pushHtml(item) {
        const push = pushOf(item);
        if (push === undefined) return `<p class="wf-muted">${esc(text['Push.Reading'])}</p>`;
        if (push === null) return `<p class="wf-muted">${esc(fmt(text[mover.workflowOf(item.parent).workflow ? 'Push.NoRoute' : 'Push.NoDirect'], item.parent.status))}</p>`;
        const counting = readOf('siblings', item.parent.key).status === 'loading';
        const progress = counting ? text['Push.Counting'] : push.total === null ? text['Push.CountFailed'] : fmt(text['Push.Progress'], number(push.done), number(push.total));
        return `<div class="rq-push"><button type="button" class="btn btn-sm ${push.ready ? 'btn-primary' : 'btn-outline-secondary'}" data-rq-push${counting ? ' disabled' : ''}>`
            + `${icon('chevron-right', 14)}${esc(fmt(text['Push.Button'], item.parent.key))}</button><span class="wf-muted">${esc(progress)}</span></div>`;
    }

    /** Asks first, as every change does, with what a person should know before testing starts. */
    function startPush(item) {
        const push = pushOf(item);
        if (!push) return;
        const notes = [];
        if (!push.ready) notes.push(push.total === null ? text['Push.WarnUnknown'] : fmt(text['Push.WarnOpen'], number(push.total - push.done), number(push.total)));
        if (push.review) notes.push(text['Push.WarnReview']);
        if (push.foreign) notes.push(item.parent.assignee ? fmt(text['Push.WarnForeign'], item.parent.assignee) : text['Push.WarnUnassigned']);
        mover.start({ rows: [{ issue: item.parent, route: push.route }], notes });
    }

    function issueBlock(key, heading) {
        const read = readOf('issue', key);
        const head = `<p class="wf-label">${esc(heading)} · ${keyLink(key)}</p>`;
        if (read.status === 'loading') return `<div class="rq-block">${head}${skeleton(2)}</div>`;
        if (read.status === 'error') return `<div class="rq-block">${head}${errorBlock(read.error, 'pane-retry')}</div>`;
        const html = J.cleanHtml(read.value.descriptionHtml, config.browseBase);
        const comments = read.value.comments || [];
        return `<div class="rq-block">${head}`
            + (html.trim() ? `<div class="wf-rich">${html}</div>` : `<p class="wf-muted">${esc(text.NoDescription)}</p>`)
            + (comments.length
                ? `<p class="wf-label">${esc(fmt(text.Comments, number(read.value.commentTotal || comments.length)))}</p><ul class="wf-comments">`
                    + comments.map((c) => `<li><div class="wf-comment-head"><strong>${esc(c.author)}</strong><span class="wf-muted">${esc(c.created ? wallDateTime(c.created) : '')}</span></div>`
                        + `<div class="wf-rich">${J.cleanHtml(c.bodyHtml, config.browseBase)}</div></li>`).join('')
                    + `</ul><p class="wf-muted"><a href="${esc(J.browseUrl(config.browseBase, key))}" target="_blank" rel="noopener noreferrer">${esc(text.CommentsMore)}</a></p>`
                : '')
            + '</div>';
    }

    function contentHtml(item) {
        const parentKey = item.parent?.key || item.issue.parent;
        return item.virtual
            ? issueBlock(item.issue.key, text['Content.Parent'])
            : issueBlock(item.issue.key, text['Content.Subtask']) + (parentKey ? issueBlock(parentKey, text['Content.Parent']) : '');
    }

    function siblingsHtml(item) {
        const read = readOf('siblings', item.parent?.key || item.issue.parent);
        if (read.status === 'loading') return skeleton(3);
        if (read.status === 'error') return errorBlock(read.error, 'pane-retry');
        const { mine, others, othersDone } = read.value;
        const done = mine.filter((x) => x.statusCategory === 'done').length;
        // Other people's subtasks are counted, never listed (owner decision 2026-12-22).
        const rest = others > 0 ? `<p class="wf-muted mt-2">${esc(fmt(text['Siblings.Others'], number(others), number(othersDone)))}</p>` : '';
        // The banner of the other two kinds has the button already.
        const more = canAdd(item) && rules.subtaskKind(item) === 'add' ? newButton(item, 'btn-outline-secondary') : '';
        const head = (message) => `<div class="rq-siblings-head"><p class="wf-muted">${esc(message)}</p>${more}</div>`;
        if (!mine.length) return head(text['Siblings.None']) + rest;
        return head(fmt(text['Siblings.Done'], number(done), number(mine.length))) + '<ul class="rq-siblings">'
            + mine.map((x) => {
                const current = x.key === item.issue.key;
                const here = !current && listed().some((i) => i.id === x.key);
                // The key opens Jira, the title the row on this page.
                const title = here ? `<button type="button" class="rq-sibling-key rq-sibling-title" data-rq-open="${esc(x.key)}" title="${esc(x.summary)}">${esc(x.summary)}</button>`
                    : `<span class="rq-sibling-title" title="${esc(x.summary)}">${esc(x.summary)}</span>`;
                return `<li${current ? ' class="is-current" aria-current="true"' : ''}>${keyLink(x.key)}${pill(x)}${title}<span class="wf-muted">${esc(estimate(x))}</span></li>`;
            }).join('') + '</ul>' + rest;
    }

    function historyHtml(item) {
        const parentKey = item.virtual ? null : item.parent?.key || item.issue.parent;
        const own = readOf('timeline', item.issue.key);
        const parent = parentKey ? readOf('history', parentKey) : { status: 'ready', value: [] };
        const failed = [own, parent].find((x) => x.status === 'error');
        if (failed) return errorBlock(failed.error, 'pane-retry');
        if (own.status === 'loading' || parent.status === 'loading') return skeleton(4);

        const move = (m, on) => ({
            at: m.at, by: m.by, on, glyph: 'chevron-right', tone: on && item.reopen?.at === m.at ? 'is-back' : '',
            what: `${esc(text['History.Move'])} <strong>${esc(m.from)}</strong>${icon('chevron-right', 12)}<strong>${esc(m.to)}</strong>`
        });
        const { moves, logs, created } = own.value;
        const entries = moves.map((m) => move(m, null))
            .concat(parent.value.map((m) => move(m, parentKey)))
            .concat(logs.map((l) => ({ at: l.at, by: l.by, glyph: 'clock', tone: 'is-log', comment: l.comment, what: `${esc(text['History.Log'])} <strong>${esc(J.displayHours(l.seconds / 3600))}</strong>` })))
            .concat(created ? [{ at: created, by: '', glyph: 'square-check', tone: '', what: esc(text['History.Created']) }] : [])
            .sort((a, b) => b.at.localeCompare(a.at));
        if (!entries.length) return `<p class="wf-muted">${esc(text['History.Empty'])}</p>`;
        const logged = logs.reduce((sum, l) => sum + l.seconds, 0) / 3600;
        const total = item.virtual ? '' : item.issue.estimateHours
            ? fmt(text['History.LogTotalOf'], J.displayHours(logged), J.displayHours(item.issue.estimateHours))
            : fmt(text['History.LogTotal'], J.displayHours(logged));
        return (total ? `<p class="wf-muted">${esc(total)}</p>` : '') + '<ul class="rq-timeline">'
            + entries.map((e) => `<li><span class="rq-timeline-icon ${e.tone}">${icon(e.glyph, 14)}</span>`
                + `<span class="rq-timeline-what">${e.what}${e.on ? ` <span class="tbx-pill is-neutral">${esc(fmt(text['History.OnParent'], e.on))}</span>` : ''}</span>`
                + `<span class="wf-muted">${esc([wallDateTime(e.at), e.by].filter(Boolean).join(' · '))}</span>`
                + (e.comment ? `<p class="rq-timeline-text">${esc(e.comment)}</p>` : '') + '</li>').join('')
            + '</ul>';
    }

    const PANES = { content: contentHtml, siblings: siblingsHtml, history: historyHtml };

    function renderDetail() {
        const item = selectedItem();
        root.classList.toggle('is-detail-open', Boolean(item));
        mover.unwidget(els.detail);
        if (!item) {
            els.detail.innerHTML = state.status === 'ready' && state.items.length ? emptyBlock(text.PickIssue, 'inbox') : '';
            return;
        }
        const { issue, parent, virtual } = item;
        const project = catalog.items(catalog.state, 'projects').find((p) => p.key === issue.project);
        const separator = icon('chevron-right', 12);
        const parentField = parent ? `${keyLink(parent.key)} ${esc(parent.summary)}` : issue.parent ? `${keyLink(issue.parent)} ${esc(text.ParentUnreadable)}` : '–';
        els.detail.innerHTML = '<div class="wf-detail">'
            + `<button type="button" class="btn btn-link btn-sm wf-back" data-rq-back>${icon('arrow-left', 14)}${esc(text.Back)}</button>`
            + `<div class="wf-detail-top"><nav class="wf-crumbs" aria-label="${esc(text.Crumbs)}"><span>${esc(project ? project.name : issue.project)}</span>${separator}`
            + (virtual || !issue.parent ? '' : `<span>${keyLink(issue.parent)}</span>${separator}`)
            + keyLink(issue.key)
            + `<button type="button" class="wf-icon-link" data-rq-copy="${esc(issue.key)}" aria-label="${esc(text.CopyKey + ' ' + issue.key)}" title="${esc(text.CopyKey)}">${icon('copy', 14)}</button></nav>`
            + `<a class="wf-open-jira" href="${esc(J.browseUrl(config.browseBase, issue.key))}" target="_blank" rel="noopener noreferrer">${esc(text.OpenInJira)}${icon('external-link', 14)}</a></div>`
            + `<h2 class="wf-detail-title">${esc(issue.summary)}</h2>`
            + `<div class="wf-detail-status">${pill(issue)}<span class="wf-muted">${esc(virtual ? (item.missing ? text['Tab.missing'] : noSubtaskText(item)) : text['Tab.' + (item.rejected ? 'rejected' : item.tab)])}</span>`
            + (canLog(item) ? `<button type="button" class="btn btn-outline-secondary btn-sm rq-log-button" data-rq-log>${icon('clock', 14)}${esc(text['Log.Button'])}</button>` : '') + '</div>'
            + `<div class="rq-banners" data-rq-banner>${banner(item)}</div>`
            + (virtual ? '' : mover.block(issue))
            + '<dl class="wf-fields">'
            + (virtual ? field(text['Field.Reporter'], esc(issue.reporter || '–'))
                : field(text['Field.Parent'], parentField)
                    + (parent ? field(text['Field.ParentStatus'], pill(parent)) + field(text['Field.ParentAssignee'], esc(parent.assignee || text.Unassigned)) : ''))
            + field(text['Field.TypePriority'], `${esc(issue.issueType)} · ${priority(issue)}`)
            + field(text['Field.Due'], `${dueHtml(issue)}${issue.daysLate > 0 ? ` <span class="wf-muted">(${esc(J.displayDate(issue.dueDate))})</span>` : ''}`)
            + field(text['Field.Estimate'], esc(estimate(issue)))
            + field(text['Field.Created'], esc(wallDateTime(issue.created)))
            + field(text['Field.Updated'], esc(wallDateTime(issue.updated)))
            + '</dl><div class="ai-slot wf-ai" data-ai-summary-slot></div>'
            + `<div class="wf-detail-tabs" role="tablist" aria-label="${esc(text.DetailTabs)}">`
            + DETAIL_TABS.map((tab) => `<button type="button" role="tab" class="wf-detail-tab" aria-selected="${state.detailTab === tab}" data-rq-detail-tab="${tab}">${esc(text['DetailTab.' + tab])}</button>`).join('')
            + `</div><div class="wf-detail-body" role="tabpanel">${PANES[state.detailTab](item)}</div></div>`;
        window.ToolboxAi?.mountSummary(els.detail.querySelector('[data-ai-summary-slot]'), issue.key);
        if (!virtual) mover.bindBlock(els.detail, issue, (route) => startChoice({ name: route.to.name, category: route.to.category, rows: [{ issue, route }], skipped: [] }));
    }

    /** Only what a read fills: the tab's content and the banner. A status being picked stays picked. */
    function renderPane() {
        const item = selectedItem();
        const pane = els.detail.querySelector('.wf-detail-body');
        if (!item || !pane) return;
        pane.innerHTML = PANES[state.detailTab](item);
        els.detail.querySelector('[data-rq-banner]').innerHTML = banner(item);
    }

    // ------------------------------------------------------------------ several at once

    function renderCheckAll() {
        const shown = state.status === 'ready' ? visible() : [];
        const on = shown.filter((x) => state.checked.has(x.id)).length;
        els.checkAll.disabled = !shown.length;
        els.checkAll.checked = on > 0 && on === shown.length;
        els.checkAll.indeterminate = on > 0 && on < shown.length;
    }

    const choicesOf = (items) => {
        const choices = rules.moveChoices(items.map((x) => x.issue), (issue) => {
            const routes = mover.routesFor(issue);
            if (routes) return routes;
            mover.loadLive(issue);
            return mover.live.get(issue.key)?.status === 'error' ? [] : null;
        });
        // Some of the ticked ones stay where they are: the choice says how many do move.
        return choices && choices.map((c) => Object.assign(c, { label: c.skipped.length ? fmt(text['Bulk.Some'], c.name, number(c.rows.length), number(items.length)) : c.name }));
    };

    /** Finishing subtasks asks for their hours first; any other change is confirmed as it is. */
    function startChoice(choice) {
        if (rules.asksForLog(choice) && choice.rows.length <= config.maxLogIssues) {
            logTime.open({ issues: choice.rows.map((x) => x.issue), today: state.data.today, choice });
        } else {
            moveOnly(choice);
        }
    }

    function moveOnly(choice) {
        mover.start({ rows: choice.rows, parents: choice.parents, skipped: choice.skipped.map(({ issue, reason }) => ({ issue, reason: text['Skip.' + reason] })) });
    }

    function renderBulk() {
        const items = checkedItems();
        const waiting = checkedWaiting();
        const all = items.concat(waiting);
        mover.unwidget(els.bulk);
        els.bulk.hidden = !all.length;
        els.bulk.innerHTML = '';
        if (!all.length) {
            fitHeight();
            return;
        }
        const shown = new Set(visible().map((x) => x.id));
        const hidden = all.filter((x) => !shown.has(x.id)).length;
        const choices = items.length ? choicesOf(items) : null;
        const count = [items.length && fmt(text['Bulk.Subtasks'], number(items.length)), waiting.length && fmt(text['Bulk.Waiting'], number(waiting.length))].filter(Boolean).join(', ');
        els.bulk.innerHTML = `<span class="wf-bulk-count" role="status">${esc(fmt(text['Bulk.Selected'], count) + (hidden ? ' ' + fmt(text['Bulk.Hidden'], number(hidden)) : ''))}</span>`
            + (waiting.length ? `<button type="button" class="btn btn-primary btn-sm" data-rq-bulk-accept>${icon('inbox', 14)}${esc(fmt(text['Accept.Submit'], number(waiting.length)))}</button>` : '')
            + (!items.length ? '' : choices && choices.length
                ? `<label class="visually-hidden" for="rq-bulk-select">${esc(text['Move.Label'])}</label>${mover.picker('rq-bulk-select', choices, true)}`
                : `<span class="wf-muted">${esc(choices ? text['Move.NoSteps'] : text['Move.LoadingSteps'])}</span>`)
            + (items.length ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-rq-bulk-log>${icon('clock', 14)}${esc(text['Log.Button'])}</button>` : '')
            + `<button type="button" class="btn btn-outline-secondary btn-sm" data-rq-bulk-clear>${esc(text['Move.ClearSelection'])}</button>`;
        if (choices && choices.length) mover.bindPicker(els.bulk, choices, startChoice);
        fitHeight();
    }

    /** Ticks or unticks rows; the server moves at most config.maxMoves issues in one change. */
    function check(ids, on) {
        const known = new Set(state.items.map((x) => x.id));
        let left = 0;
        ids.filter((id) => known.has(id)).forEach((id) => {
            if (!on) state.checked.delete(id);
            else if (state.checked.has(id) || state.checked.size < config.maxMoves) state.checked.add(id);
            else left++;
        });
        if (left) window.Toolbox?.notify?.(fmt(text['Bulk.Limit'], number(config.maxMoves)), 'info');
        renderBulk();
        renderList();
    }

    // The rows as Jira has them now replace the ones on the page, so each goes to its new tab.
    function applyResults(results) {
        if (!state.data) return;
        const fresh = new Map(results.filter((r) => r.issue).map((r) => [r.key, r.issue]));
        // The answer has no creation date and no number of subtasks: neither changes with a status.
        const merge = (list) => list.map((old) => (fresh.has(old.key) ? Object.assign({}, fresh.get(old.key), { created: old.created, subtaskCount: old.subtaskCount }) : old));
        state.data.subtasks = merge(state.data.subtasks);
        state.data.parents = merge(state.data.parents);
        results.forEach((r) => {
            // A failed one stays ticked, to try again.
            if (r.ok) state.checked.delete(r.key);
            state.histories.delete(r.key);
            ['timeline', 'history'].forEach((kind) => state.reads.delete(kind + ':' + r.key));
        });
        state.reads.forEach((read, id) => { if (id.startsWith('siblings:')) state.reads.delete(id); });
        // Jira could not be read again after the change: only a full read tells where things are.
        if (results.some((r) => (r.ok || r.stepsDone > 0) && !r.issue)) {
            load();
            return;
        }
        rebuild();
        render();
        loadPane();
        readHistories();
    }

    // New subtasks join the list without reading everything again; their parent is picked up now.
    // groups: [{ issues, parentKey }]
    function applyCreated(groups) {
        if (!state.data) return;
        const issues = groups.flatMap((x) => x.issues);
        if (issues.some((issue) => !issue)) {
            load();
            return;
        }
        const keys = new Set(issues.map((x) => x.key));
        const known = new Set(state.data.subtasks.map((x) => x.key));
        state.data.subtasks = state.data.subtasks.filter((x) => !keys.has(x.key)).concat(issues);
        groups.forEach(({ issues: made, parentKey }) => {
            state.data.unclaimed = state.data.unclaimed.filter((key) => key !== parentKey);
            state.data.finished = state.data.finished.filter((key) => key !== parentKey);
            const parent = state.data.parents.find((x) => x.key === parentKey);
            if (parent) parent.subtaskCount = (parent.subtaskCount || 0) + made.filter((x) => !known.has(x.key)).length;
            state.reads.delete('siblings:' + parentKey);
        });
        keys.forEach((key) => ['timeline', 'history'].forEach((kind) => state.reads.delete(kind + ':' + key)));
        const { selected } = state;
        rebuild();
        // The row it was made from is gone (picked up): show the new one when this tab has it.
        if (!state.selected && selected) state.selected = visible().find((x) => keys.has(x.id))?.id || null;
        render();
        loadPane();
        readHistories();
    }

    // ------------------------------------------------------------------ right-click menu

    function openMenu(item, x, y, origin) {
        // A ticked row moves every ticked subtask, also those not shown; another row only itself. A waiting one picks up every ticked one.
        const ticked = state.checked.has(item.id);
        const items = !ticked ? [item] : item.virtual ? checkedWaiting() : checkedItems();
        mover.openMenu({
            key: item.issue.key, x, y, origin, onPick: startChoice,
            choices: item.virtual ? undefined : choicesOf(items),
            extra: (item.virtual ? [] : [{ label: text['Log.Button'] + '…', icon: 'clock', run: () => startLog(items) }])
                .concat(item.virtual && items.length > 1 ? [{ label: fmt(text['Accept.Submit'], number(items.length)) + '…', icon: 'inbox', run: () => startAccept(items) }] : [])
                .concat(canAdd(item) && items.length === 1 ? [{ label: newText(item) + '…', icon: 'plus', run: () => startNew(item) }] : []),
            title: !item.virtual && items.length > 1 ? fmt(text['Bulk.MenuTitle'], number(items.length)) : undefined
        });
    }

    function menuAt(item, origin) {
        const box = (origin || els.detail).getBoundingClientRect();
        openMenu(item, box.left + 24, Math.min(box.bottom - 4, window.innerHeight - 48), origin);
    }

    function render() {
        renderTabs();
        renderChips();
        renderNotes();
        renderBulk();
        renderList();
        renderDetail();
    }

    // The two columns scroll on their own; on a phone the page does.
    const narrow = window.matchMedia('(max-width: 899.98px)');

    function fitHeight() {
        if (narrow.matches) {
            els.body.style.height = '';
            return;
        }
        const below = (root.querySelector('[data-shortcuts-line]')?.getBoundingClientRect().height || 0) + 24;
        els.body.style.height = Math.max(360, window.innerHeight - els.body.getBoundingClientRect().top - below) + 'px';
    }

    // ------------------------------------------------------------------ actions

    const rowOf = (id) => els.list.querySelector(`[data-rq-id="${CSS.escape(id || '')}"]`);

    function select(id, focus) {
        state.selected = id;
        renderList();
        renderDetail();
        els.detail.scrollTop = 0;
        loadPane();
        if (narrow.matches) els.detail.scrollIntoView({ block: 'start', behavior: 'instant' });
        else if (focus) rowOf(id)?.focus();
    }

    function openTab(tab, focus) {
        if (tab === 'done') hideDone(false);
        state.prefs.tab = tab;
        if (tab !== 'all') state.chips.delete('rejected');
        if (tab !== 'missing') TAB_CHIPS.forEach((chip) => state.chips.delete(chip));
        showDays();
        savePrefs();
        // A picked row that is not in this tab would leave a detail with no row beside it.
        if (!inTab().some((x) => x.id === state.selected)) state.selected = null;
        render();
        els.list.scrollTop = 0;
        const button = els.tabs.querySelector(`[data-rq-tab="${tab}"]`);
        button?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        if (focus) button?.focus();
    }

    function hideDone(on) {
        state.prefs.hideDone = els.hideDone.checked = on;
        if (on) {
            state.chips.delete('rejected');
            if (state.prefs.tab === 'done') state.prefs.tab = 'all';
        }
        showDays();
    }

    // How far back finished work goes matters while it is shown, and for what it lacks.
    const showDays = () => { els.daysField.hidden = state.prefs.hideDone && state.prefs.tab !== 'missing'; };

    function step(delta) {
        const items = visible();
        if (!items.length) return;
        const at = items.findIndex((x) => x.id === state.selected);
        select(items[at < 0 ? (delta > 0 ? 0 : items.length - 1) : Math.max(0, Math.min(items.length - 1, at + delta))].id, true);
    }

    function focusSearch() {
        els.search.focus();
        els.search.select();
    }

    els.tabs.addEventListener('click', (event) => {
        const button = event.target.closest('[data-rq-tab]');
        if (button) openTab(button.dataset.rqTab, true);
    });
    els.tabs.addEventListener('keydown', (event) => {
        const shown = tabs();
        const at = shown.indexOf(state.prefs.tab);
        const last = shown.length - 1;
        const next = { ArrowRight: at === last ? 0 : at + 1, ArrowLeft: at === 0 ? last : at - 1, Home: 0, End: last }[event.key];
        if (next === undefined) return;
        event.preventDefault();
        openTab(shown[next], true);
    });

    els.chips.addEventListener('click', (event) => {
        const chip = event.target.closest('[data-rq-chip]')?.dataset.rqChip;
        if (!chip) return;
        if (!state.chips.delete(chip)) state.chips.add(chip);
        renderChips();
        renderBulk();
        renderList();
        els.chips.querySelector(`[data-rq-chip="${chip}"]`)?.focus();
    });

    els.search.addEventListener('input', () => {
        state.query = els.search.value;
        renderChips();
        renderBulk();
        renderList();
    });

    mover.list(els.days, (value) => {
        state.prefs.days = value;
        savePrefs();
        load();
    }).value = state.prefs.days;
    mover.list(els.sort, (value) => {
        state.prefs.sort = value;
        savePrefs();
        renderList();
    }).value = state.prefs.sort;
    hideDone(state.prefs.hideDone);
    els.hideDone.addEventListener('change', () => {
        hideDone(els.hideDone.checked);
        openTab(state.prefs.tab);
    });

    els.refresh.addEventListener('click', load);
    els.notes.addEventListener('click', (event) => {
        if (event.target.closest('[data-rq-history-retry]')) readHistories();
    });

    els.list.addEventListener('click', (event) => {
        if (J.onKeyLink(event)) return;
        if (event.target.closest('[data-rq-reload]')) {
            load();
            return;
        }
        const row = event.target.closest('[data-rq-id]');
        const box = event.target.closest('[data-rq-check]');
        if (box) {
            const id = box.dataset.rqCheck;
            check(event.shiftKey && state.anchor ? rules.range(visible().map((x) => x.id), state.anchor, id) : [id], box.checked);
            state.anchor = id;
            rowOf(id)?.querySelector('[data-rq-check]')?.focus();
            return;
        }
        if (row) select(row.dataset.rqId, true);
    });
    // Shift+click ticks a range: the browser would select the text between the rows too.
    els.list.addEventListener('mousedown', (event) => {
        if (event.shiftKey && event.target.closest('[data-rq-check]')) event.preventDefault();
    });
    els.list.addEventListener('contextmenu', (event) => {
        const row = event.target.closest('[data-rq-id]');
        const item = row && state.items.find((x) => x.id === row.dataset.rqId);
        if (!item) return;
        event.preventDefault();
        openMenu(item, event.clientX, event.clientY, row);
    });
    els.checkAll.addEventListener('change', () => check(visible().map((x) => x.id), els.checkAll.checked));
    els.bulk.addEventListener('click', (event) => {
        if (event.target.closest('[data-rq-bulk-accept]')) startAccept(checkedWaiting());
        if (event.target.closest('[data-rq-bulk-log]')) startLog(checkedItems());
        if (!event.target.closest('[data-rq-bulk-clear]')) return;
        state.checked.clear();
        renderBulk();
        renderList();
    });
    els.list.addEventListener('keydown', (event) => {
        const row = event.target.closest('[data-rq-id]');
        if (!row || event.target.matches('[data-rq-check]')) return;
        if ((event.key === 'F10' && event.shiftKey) || event.key === 'ContextMenu') {
            event.preventDefault();
            menuAt(state.items.find((x) => x.id === row.dataset.rqId), row);
            return;
        }
        const rows = Array.from(els.list.querySelectorAll('[data-rq-id]'));
        const at = rows.indexOf(row);
        const next = { ArrowDown: Math.min(rows.length - 1, at + 1), ArrowUp: Math.max(0, at - 1), Home: 0, End: rows.length - 1, Enter: at, ' ': at }[event.key];
        if (next === undefined) return;
        event.preventDefault();
        select(rows[next].dataset.rqId, true);
    });

    els.detail.addEventListener('click', async (event) => {
        const tab = event.target.closest('[data-rq-detail-tab]');
        if (tab) {
            state.detailTab = tab.dataset.rqDetailTab;
            loadPane();
            els.detail.querySelector(`[data-rq-detail-tab="${state.detailTab}"]`)?.focus();
            return;
        }
        if (event.target.closest('[data-rq-back]')) {
            const id = state.selected;
            state.selected = null;
            renderList();
            renderDetail();
            rowOf(id)?.focus();
            return;
        }
        if (event.target.closest('[data-rq-log]')) {
            startLog([selectedItem()]);
            return;
        }
        if (event.target.closest('[data-rq-new]')) {
            startNew(selectedItem());
            return;
        }
        if (event.target.closest('[data-rq-push]')) {
            const item = selectedItem();
            if (item) startPush(item);
            return;
        }
        if (event.target.closest('[data-rq-pane-retry]')) {
            loadPane();
            return;
        }
        const open = event.target.closest('[data-rq-open]');
        if (open) {
            const id = open.dataset.rqOpen;
            if (!visible().some((x) => x.id === id)) {
                // It sits in another tab, or the search hides it: All without filters shows every row.
                state.query = els.search.value = '';
                state.chips.clear();
                openTab('all');
            }
            select(id, true);
            return;
        }
        const copy = event.target.closest('[data-rq-copy]');
        if (copy && await J.copyText(copy.dataset.rqCopy)) window.Toolbox?.notify?.(fmt(text.Copied, copy.dataset.rqCopy), 'success');
    });

    window.addEventListener('resize', fitHeight);

    // ------------------------------------------------------------------ keys and Ctrl+K

    const noMenu = () => !mover.menuOpen();
    const keys = window.Toolbox?.keys;
    if (keys) {
        keys.add({ keys: 'mod+p', label: keys.label('search'), inInputs: true, run: focusSearch });
        keys.add({ keys: '/', hidden: true, label: keys.label('search'), run: focusSearch });
        keys.add({ keys: 'j', display: ['J', 'K'], label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && noMenu(), run: () => step(1) });
        keys.add({ keys: 'k', hidden: true, label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && noMenu(), run: () => step(-1) });
        keys.add({
            keys: 't', label: text['Keys.Move'], when: () => Boolean(selectedItem()) && !selectedItem().virtual && noMenu(),
            run: () => menuAt(selectedItem(), rowOf(state.selected))
        });
        keys.add({
            keys: 'l', label: text['Keys.Log'], when: () => canLog(selectedItem()) && noMenu(),
            run: () => startLog(state.checked.has(state.selected) ? checkedItems() : [selectedItem()])
        });
        keys.add({
            keys: 'n', label: text['Keys.New'], when: () => canAdd(selectedItem()) && noMenu(),
            run: () => (selectedItem().virtual && state.checked.has(state.selected) ? startAccept(checkedWaiting()) : startNew(selectedItem()))
        });
        keys.add({
            keys: 'x', label: text['Keys.Tick'], when: () => Boolean(selectedItem()) && noMenu(),
            run: () => {
                const id = state.selected;
                check([id], !state.checked.has(id));
                state.anchor = id;
                // The row keeps the focus: a focused box would swallow the next keys.
                rowOf(id)?.focus();
            }
        });
    }

    const palette = window.Toolbox?.palette;
    if (palette) {
        rules.TABS.forEach((tab) => palette.add({
            id: 'rq-tab:' + tab, label: fmt(text['Cmd.Tab'], text['Tab.' + tab]), icon: ICONS[tab], keywords: 'yeu cau requests tab ' + text['Tab.' + tab], run: () => openTab(tab, true)
        }));
        palette.add({
            id: 'rq-new', label: text['Cmd.New'], icon: 'plus', keywords: 'tao subtask tiep nhan xu ly lai create',
            run: () => (canAdd(selectedItem()) ? startNew(selectedItem()) : window.Toolbox?.notify?.(text.PickIssue, 'info'))
        });
        palette.add({
            id: 'rq-log', label: text['Cmd.Log'], icon: 'clock', keywords: 'log gio worklog ot overtime thoi gian',
            run: () => (canLog(selectedItem()) ? startLog([selectedItem()]) : window.Toolbox?.notify?.(text.PickIssue, 'info'))
        });
        palette.add({ id: 'rq-refresh', label: text['Cmd.Refresh'], icon: 'refresh-cw', keywords: 'refresh lam moi reload yeu cau', run: load });
    }

    // A sync of the workflows (on the Catalogs screen or in another window) can move rows.
    window.addEventListener('toolbox:jira-catalog', () => {
        if (state.status !== 'ready') return;
        rebuild();
        render();
        loadPane();
        readHistories();
    });

    load();
})(window, document);
