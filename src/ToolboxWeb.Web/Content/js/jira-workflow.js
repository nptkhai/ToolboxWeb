// Workflow screen (/workflow.html, Views/JiraWorkflow/Index.cshtml).
// - Tabs come from the Workflow catalog (window.ToolboxJiraCatalog): one per workflow, plus "All"
//   (every issue of the person) and "Other" (issue types no workflow tab covers).
// - Each tab reads the issues assigned to the signed-in person (no project in the query): the
//   issue types that follow that workflow AND the statuses picked in the status filter (by
//   default every status but the finished ones). Issues the catalog places in another workflow
//   (by their project's scheme) are left out in the browser. Only the open tab reads its issues
//   (POST /JiraWorkflow/Search); the other tabs are only counted (POST /JiraWorkflow/Count).
//   A tab read once stays in memory until Refresh, a sync or a change of its status filter.
// - Master–detail: the list on the left, the picked issue on the right (fields, description and
//   comments read when opened, cleaned with DOMPurify, and its place in the workflow).
// - Time is logged on subtasks through Content/js/jira-worklog.js, on its own or before they are
//   finished, and every status change goes through Content/js/jira-move.js, as on the Requests screen.
// Preferences (status filter per tab, pinned tab, view, Kanban pins and limits) stay in
// localStorage under config.storageKey.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-wf-page]');
    const catalog = window.ToolboxJiraCatalog;
    const J = window.ToolboxJira;
    const requestRules = window.ToolboxJiraRequestRules;
    if (!root || !catalog || !J || !requestRules) {
        return;
    }

    const config = J.parseJsonScript('jira-workflow-config') || {};
    const text = config.text || {};
    const $ = window.jQuery;
    const els = {
        statusFilter: root.querySelector('[data-wf-statuses]'),
        search: root.querySelector('[data-wf-search]'),
        counter: root.querySelector('[data-wf-counter]'),
        refresh: root.querySelector('[data-wf-refresh]'),
        exportButton: root.querySelector('[data-wf-export]'),
        sync: root.querySelector('[data-wf-sync]'),
        tabs: root.querySelector('[data-wf-tabs]'),
        chips: root.querySelector('[data-wf-chips]'),
        chipsRow: root.querySelector('[data-wf-chips-row]'),
        note: root.querySelector('[data-wf-note]'),
        body: root.querySelector('[data-wf-body]'),
        list: root.querySelector('[data-wf-list]'),
        listCount: root.querySelector('[data-wf-list-count]'),
        detail: root.querySelector('[data-wf-detail]'),
        bulk: root.querySelector('[data-wf-bulk]'),
        board: root.querySelector('[data-wf-board]'),
        views: Array.from(root.querySelectorAll('[data-wf-view]')),
        drawer: document.getElementById('wf-drawer'),
        drawerBody: document.querySelector('[data-wf-drawer-body]'),
        drawerTitle: document.querySelector('[data-wf-drawer-title]'),
        drawerReopen: document.querySelector('[data-wf-drawer-reopen]'),
        limitModal: document.getElementById('wf-limit-modal'),
        limitForm: document.querySelector('[data-wf-limit-form]'),
        limitTitle: document.querySelector('[data-wf-limit-title]'),
        limitValue: document.querySelector('[data-wf-limit-value]'),
        limitClear: document.querySelector('[data-wf-limit-clear]')
    };

    // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
    if (els.limitModal) {
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(els.limitModal);
        if (els.drawer) host.appendChild(els.drawer);
        if (els.drawerReopen) host.appendChild(els.drawerReopen);
        document.body.appendChild(host);
    }

    const state = {
        prefs: loadPrefs(),
        tabs: [],
        active: null,
        data: new Map(),        // tab id → { status: 'loading'|'ready'|'error', issues, total, truncated, error }
        counts: new Map(),      // tab id → number | null (unknown)
        query: '',
        chips: new Set(),       // overdue | waiting | noestimate | status:<id>
        selected: null,         // issue key
        details: new Map(),     // issue key → { status, detail, error }
        detailTab: 'content',
        countToken: 0,
        boardStart: new Map(),  // tab id → first column shown on the board
        drawerCollapsed: false, // Kanban: detail slid away but the card stays picked
        checked: new Set()      // issue keys ticked for a change of several at once
    };
    let statusBox = null;

    // ------------------------------------------------------------------ helpers

    function fmt(template) {
        const args = Array.prototype.slice.call(arguments, 1);
        return String(template || '').replace(/\{(\d+)\}/g, (m, i) => (args[i] === undefined ? m : args[i]));
    }

    const esc = J.escapeHtml;
    const { wallDateTime, whenText, initials, priorityTone, copyText } = J;
    const request = (url, body) => J.request(url, body, config);

    // Where an issue can go, the menu and the confirm dialog (Content/js/jira-move.js).
    const mover = window.ToolboxJiraMove.create({
        onDone: applyResults,
        onLive(key) {
            if (state.selected === key) renderDetail();
            renderBulk();
            logTime.onLive(key);
        }
    });

    // The dialogs reach an issue also when its row left the open tab.
    const readIssues = () => Array.from(state.data.values()).flatMap((entry) => (entry.status === 'ready' ? entry.issues : []));
    const canLog = (issue) => Boolean(issue?.subtask);

    const logTime = window.ToolboxJiraWorklog.create({
        config, mover,
        choicesFor: (issues) => requestRules.moveChoices(issues, (issue) => {
            const routes = mover.routesFor(issue);
            if (routes) return routes;
            mover.loadLive(issue);
            return mover.live.get(issue.key)?.status === 'error' ? [] : null;
        }),
        onMoveOnly: (choice) => mover.start({ rows: choice.rows, parents: choice.parents, skipped: (choice.skipped || []).map(({ issue, reason }) => ({ issue, reason: text['Skip.' + reason] })), notes: choice.notes }),
        onLogged(keys, times) {
            readIssues().filter((issue) => times.has(issue.key)).forEach((issue) => { issue.loggedHours = times.get(issue.key).spentSeconds / 3600; });
            renderDetail();
        },
        others: (keys) => issuesOf(state.active).filter((x) => canLog(x) && x.statusCategory !== 'done' && !keys.includes(x.key)),
        parentsReady: async () => []
    });
    const today = () => J.dates.formatIsoDate(J.dates.today());

    function startLog(issues) {
        const own = issues.filter(canLog);
        if (own.length > config.maxLogIssues) notify(fmt(text['Log.TooMany'], number(config.maxLogIssues)), 'info');
        else if (own.length) logTime.open({ issues: own, today: today() });
    }

    const { statusOf, workflowOf, wfStatus, routesFor, loadLive, shortName, unwidget } = mover;
    const cleanHtml = (html) => J.cleanHtml(html, config.browseBase);
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
    const keyLink = (key, inRow) => J.keyLink(key, config.browseBase, text.OpenInJira, inRow);
    const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));

    function notify(message, type) {
        if (message && window.Toolbox?.notify) window.Toolbox.notify(message, type);
    }

    function loadPrefs() {
        try {
            const saved = JSON.parse(window.localStorage.getItem(config.storageKey) || 'null');
            if (saved && typeof saved === 'object') {
                return {
                    statuses: saved.statuses && typeof saved.statuses === 'object' ? saved.statuses : {},
                    pinnedTab: typeof saved.pinnedTab === 'string' ? saved.pinnedTab : null,
                    view: saved.view === 'kanban' ? 'kanban' : 'list',
                    pinnedColumns: saved.pinnedColumns && typeof saved.pinnedColumns === 'object' ? saved.pinnedColumns : {},
                    limits: saved.limits && typeof saved.limits === 'object' ? saved.limits : {}
                };
            }
        } catch (error) {
            // A browser without storage starts from the defaults.
        }
        return { statuses: {}, pinnedTab: null, view: 'list', pinnedColumns: {}, limits: {} };
    }

    function savePrefs() {
        try {
            window.localStorage.setItem(config.storageKey, JSON.stringify(state.prefs));
        } catch (error) {
            // Only a convenience.
        }
    }

    // ------------------------------------------------------------------ queries

    const quote = (value) => '"' + String(value).replace(/\\/g, '\\\\').replace(/"/g, '\\"') + '"';
    const list = (values) => '(' + values.map(quote).join(', ') + ')';

    // Issue types by id: a number goes without quotes (an id), anything else is quoted (a name).
    const typeValue = (value) => (/^\d+$/.test(String(value)) ? String(value) : quote(value));
    const BASE = 'assignee = currentUser()';

    function workflowData() {
        const data = catalog.data(catalog.state, 'workflows');
        return data && !Array.isArray(data) && Array.isArray(data.workflows) ? data : null;
    }

    function allTypeIds(data) {
        return (data.issueTypes || []).map((t) => String(t.id)).filter(Boolean);
    }

    // The issue types that follow a workflow somewhere: the types a scheme maps to it, and for a
    // scheme whose default it is, every type that scheme does not map. No project is named: the
    // tab reads the person's issues of these types, and issues whose project's scheme sends them
    // to another workflow are left out after reading (belongsTo).
    function typesOf(workflow, data) {
        const all = allTypeIds(data);
        const result = new Set();
        (data.schemes || []).forEach((scheme) => {
            if (!(scheme.projects || []).some(Boolean)) return;
            const mapping = scheme.issueTypes || {};
            Object.keys(mapping).filter((type) => mapping[type] === workflow.name).forEach((type) => result.add(String(type)));
            if (scheme.defaultWorkflow === workflow.name) all.filter((type) => !(type in mapping)).forEach((type) => result.add(type));
        });
        return Array.from(result).sort((a, b) => a.localeCompare(b, undefined, { numeric: true }));
    }

    function buildTabs() {
        const data = workflowData();
        if (!data) return [];
        const everyStatus = (data.statuses || []).map((s) => s.id);
        const tabs = [{ id: 'all', kind: 'all', label: text.TabAll, types: null, statuses: everyStatus }];
        const covered = new Set();
        data.workflows.forEach((workflow) => {
            const types = typesOf(workflow, data);
            if (!types.length) return;
            types.forEach((t) => covered.add(t));
            tabs.push({ id: 'wf:' + workflow.name, kind: 'workflow', label: workflow.displayName || workflow.name, workflow, types, statuses: workflow.statuses.slice() });
        });
        const rest = allTypeIds(data).filter((t) => !covered.has(t));
        if (rest.length && covered.size) {
            tabs.push({ id: 'other', kind: 'other', label: text.TabOther, types: rest, statuses: everyStatus });
        }
        return tabs;
    }

    /** The statuses a tab shows by default: every one but the finished ones. */
    function defaultStatuses(tab) {
        const open = tab.statuses.filter((id) => statusOf(id).category !== 'done');
        return open.length ? open : tab.statuses.slice();
    }

    function pickedStatuses(tab) {
        const saved = state.prefs.statuses[tab.id];
        if (!Array.isArray(saved)) return defaultStatuses(tab);
        return saved.filter((id) => tab.statuses.includes(id));
    }

    const sameSet = (a, b) => a.length === b.length && a.every((x) => b.includes(x));

    /** The tab's query; null while its status filter is empty. */
    function tabJql(tab) {
        const picked = pickedStatuses(tab);
        if (!picked.length) return null;
        const parts = [BASE];
        if (tab.types) parts.push(`issuetype in (${tab.types.map(typeValue).join(', ')})`);
        if (tab.kind !== 'workflow' && sameSet(picked, defaultStatuses(tab))) {
            // All / Other also hold issues of workflows the catalog does not know: "not finished"
            // says it for every status, known or not.
            parts.push('statusCategory != Done');
        } else if (!sameSet(picked, tab.statuses)) {
            parts.push(`status in (${picked.map(typeValue).join(', ')})`);
        }
        return parts.join(' AND ') + ' ORDER BY updated DESC';
    }

    /** Whether an issue read for a tab belongs there (the catalog may send its project elsewhere). */
    function belongsTo(tab, issue) {
        if (tab.kind !== 'workflow') return true;
        const match = workflowOf(issue);
        return match.source === 'unknown' || !match.workflow || match.workflow.name === tab.workflow.name;
    }

    // ------------------------------------------------------------------ loading

    async function loadTab(tab, force) {
        const current = state.data.get(tab.id);
        if (current && !force && current.status !== 'error') {
            render();
            return;
        }
        const jql = tabJql(tab);
        if (!jql) {
            state.data.delete(tab.id);
            render();
            return;
        }
        state.data.set(tab.id, { status: 'loading' });
        render();
        try {
            const result = await request(config.searchUrl, { jql });
            const read = result.issues || [];
            const issues = read.filter((issue) => belongsTo(tab, issue));
            const total = Math.max(issues.length, (result.total || 0) - (read.length - issues.length));
            state.data.set(tab.id, { status: 'ready', issues, total, truncated: Boolean(result.truncated), loadedAt: new Date() });
            state.counts.set(tab.id, total);
        } catch (error) {
            state.data.set(tab.id, { status: 'error', error: error?.message || text.LoadFailed });
        }
        if (state.active === tab) {
            if (!issuesOf(tab).some((x) => x.key === state.selected)) state.selected = null;
            render();
            // A picked issue kept through a sync reads its description and comments again.
            if (state.selected) loadDetail(state.selected);
        }
    }

    // The tabs not open are only counted (one light request), after the open tab is shown.
    async function countOthers() {
        const token = ++state.countToken;
        const pending = state.tabs.filter((tab) => tab !== state.active && !state.counts.has(tab.id) && tabJql(tab));
        if (!pending.length) return;
        try {
            const totals = await request(config.countUrl, { jqls: pending.map(tabJql) });
            if (token !== state.countToken) return;
            pending.forEach((tab, i) => state.counts.set(tab.id, totals[i] ?? null));
        } catch (error) {
            if (token !== state.countToken) return;
            pending.forEach((tab) => state.counts.set(tab.id, null));
        }
        renderTabs();
    }

    function resetData() {
        state.checked.clear();
        mover.live.clear();
        state.data.clear();
        state.counts.clear();
        state.details.clear();
        state.selected = null;
        state.countToken++;
    }

    function openTab(tab, focus) {
        if (!tab) return;
        state.active = tab;
        state.checked.clear();
        state.chips = new Set(Array.from(state.chips).filter((chip) => !chip.startsWith('status:')));
        renderStatusFilter();
        loadTab(tab).then(countOthers);
        renderTabs();
        if (focus) els.tabs.querySelector(`[data-wf-tab="${CSS.escape(tab.id)}"]`)?.focus();
    }

    // After a sync of the workflows: the same tab, view and picked issue; only that tab is read
    // again, the others are counted and read when opened.
    function rebuildTabs() {
        const previous = state.active?.id || state.prefs.pinnedTab;
        const picked = state.selected;
        state.tabs = buildTabs();
        resetData();
        state.selected = picked;
        const next = state.tabs.find((t) => t.id === previous)
            || state.tabs.find((t) => t.id === state.prefs.pinnedTab)
            || state.tabs.find((t) => t.kind === 'workflow')
            || state.tabs[0]
            || null;
        state.active = null;
        if (next) openTab(next);
        else render();
    }

    // ------------------------------------------------------------------ issues of the open tab

    function issuesOf(tab) {
        const entry = tab && state.data.get(tab.id);
        return entry?.status === 'ready' ? entry.issues : [];
    }

    function matchesChips(issue) {
        for (const chip of state.chips) {
            if (chip === 'overdue' && !(issue.daysLate > 0)) return false;
            if (chip === 'waiting' && !issue.isWaiting) return false;
            if (chip === 'noestimate' && issue.estimateSeconds) return false;
        }
        const statuses = Array.from(state.chips).filter((c) => c.startsWith('status:')).map((c) => c.slice(7));
        return !statuses.length || statuses.includes(issue.statusId);
    }

    function matchesQuery(issue) {
        const query = state.query.trim().toLowerCase();
        if (!query) return true;
        return [issue.key, issue.summary, issue.assignee, issue.assigneeName].some((v) => String(v || '').toLowerCase().includes(query));
    }

    function visibleIssues() {
        return issuesOf(state.active).filter((issue) => matchesQuery(issue) && matchesChips(issue));
    }

    // ------------------------------------------------------------------ rendering: tabs, chips, counter

    function renderTabs() {
        if (!state.tabs.length) {
            els.tabs.innerHTML = '';
            return;
        }
        els.tabs.innerHTML = state.tabs.map((tab) => {
            const selected = tab === state.active;
            const count = state.counts.has(tab.id) ? state.counts.get(tab.id) : undefined;
            const countText = count === undefined ? '…' : count === null ? '–' : number(count);
            const workflow = tab.kind === 'workflow';
            const short = workflow ? fmt(text.TabShort, number(tab.statuses.length), countText) : countText;
            const title = (workflow ? tab.label + ' · ' : '') + (workflow ? fmt(text.TabMeta, number(tab.statuses.length), countText) : fmt(text.TabMetaAll, countText));
            const pinned = state.prefs.pinnedTab === tab.id;
            const glyph = { all: 'list', other: 'inbox' }[tab.kind] || 'workflow';
            return `<div class="wf-tab${selected ? ' is-active' : ''}${pinned ? ' is-pinned' : ''}" role="presentation">`
                + `<button type="button" class="wf-tab-open" role="tab" id="wf-tab-${esc(tab.id)}" aria-selected="${selected}" tabindex="${selected ? 0 : -1}" data-wf-tab="${esc(tab.id)}" title="${esc(title)}">`
                + `${icon(glyph, 14)}<span class="wf-tab-label">${esc(workflow ? shortName(tab.label) : tab.label)}</span>`
                + `<span class="wf-tab-count${count === null ? ' is-unknown' : ''}">${esc(short)}</span></button>`
                + `<button type="button" class="wf-tab-pin" data-wf-pin="${esc(tab.id)}" aria-pressed="${pinned}" aria-label="${esc((pinned ? text.Unpin : text.Pin) + ': ' + tab.label)}" title="${esc(pinned ? text.Unpin : text.Pin)}">${icon('pin', 14)}</button>`
                + '</div>';
        }).join('');
    }

    function renderChips() {
        const issues = issuesOf(state.active);
        if (els.chipsRow) els.chipsRow.hidden = !issues.length;
        if (!issues.length) {
            els.chips.innerHTML = '';
            return;
        }
        const chip = (id, label, count) => `<button type="button" class="tbx-chip" data-wf-chip="${esc(id)}" aria-pressed="${state.chips.has(id)}">`
            + `${esc(label)}<span class="tbx-chip-count">${number(count)}</span></button>`;
        const parts = [
            chip('overdue', text['Chip.Overdue'], issues.filter((x) => x.daysLate > 0).length),
            chip('waiting', text['Chip.Waiting'], issues.filter((x) => x.isWaiting).length),
            chip('noestimate', text['Chip.NoEstimate'], issues.filter((x) => !x.estimateSeconds).length)
        ];
        // Statuses in the workflow's order (the tab's workflow, or as they come for All / Other).
        const order = state.active?.workflow?.statuses || [];
        const seen = new Map();
        issues.forEach((x) => seen.set(x.statusId, { id: x.statusId, name: x.status, count: (seen.get(x.statusId)?.count || 0) + 1 }));
        const statuses = Array.from(seen.values()).sort((a, b) => {
            const ia = order.indexOf(a.id);
            const ib = order.indexOf(b.id);
            return (ia < 0 ? 999 : ia) - (ib < 0 ? 999 : ib) || a.name.localeCompare(b.name);
        });
        parts.push('<span class="wf-chips-sep" aria-hidden="true"></span>');
        statuses.forEach((s) => parts.push(chip('status:' + s.id, s.name, s.count)));
        els.chips.innerHTML = parts.join('');
    }

    function renderCounter() {
        const entry = state.active && state.data.get(state.active.id);
        if (els.exportButton) els.exportButton.disabled = entry?.status !== 'ready' || !visibleIssues().length;
        if (entry?.status !== 'ready') {
            els.counter.textContent = '';
            return;
        }
        const shown = visibleIssues().length;
        const statuses = new Set(visibleIssues().map((x) => x.statusId)).size;
        const loaded = entry.loadedAt && window.Toolbox?.format ? ' · ' + fmt(text.Loaded, window.Toolbox.format.time(entry.loadedAt)) : '';
        els.counter.textContent = fmt(text.Counter, number(shown), number(entry.total), number(statuses)) + loaded;
    }

    // ------------------------------------------------------------------ rendering: list

    function statusPill(issue) {
        return J.statusPill(issue.status, issue.statusTone);
    }

    function hours(issue) {
        return issue.estimateHours ? J.displayHours(issue.estimateHours) : text.NoEstimate;
    }

    function dueText(issue) {
        if (!issue.dueDate) return text.NoDue;
        const date = J.displayDate(issue.dueDate);
        return issue.daysLate > 0 ? `${date} · ${fmt(text.Late, number(issue.daysLate))}` : date;
    }

    function stateBlock(kind, message, action) {
        if (kind === 'loading') {
            return `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">`
                + Array.from({ length: 6 }, () => '<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>').join('')
                + '</div>';
        }
        if (kind === 'error') {
            return `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<div><p class="mb-2">${esc(message)}</p>`
                + `<button type="button" class="btn btn-outline-secondary btn-sm" data-wf-retry>${icon('refresh-cw')}${esc(text.Retry)}</button></div></div>`;
        }
        return `<div class="tbx-empty" role="status"><span class="tbx-empty-icon">${icon(kind === 'catalog' ? 'workflow' : 'inbox', 20)}</span>`
            + `<p class="tbx-empty-text">${esc(message)}</p>${action || ''}</div>`;
    }

    function renderList() {
        if (els.listCount) els.listCount.textContent = '';
        if (!state.tabs.length) {
            els.list.innerHTML = stateBlock('catalog', text.NoCatalog,
                `<div class="wf-empty-actions"><button type="button" class="btn btn-primary btn-sm" data-wf-sync-now>${icon('workflow')}${esc(text.NoCatalogSync)}</button>`
                + `<a class="btn btn-outline-secondary btn-sm" href="${esc(config.catalogUrl)}">${esc(text.OpenCatalogs)}</a></div>`);
            return;
        }
        if (state.active && !tabJql(state.active)) {
            els.list.innerHTML = stateBlock('empty', text['Status.NeedOne']);
            return;
        }
        const entry = state.active && state.data.get(state.active.id);
        if (!entry || entry.status === 'loading') {
            els.list.innerHTML = stateBlock('loading');
            return;
        }
        if (entry.status === 'error') {
            els.list.innerHTML = stateBlock('error', entry.error || text.LoadFailed);
            return;
        }
        const issues = visibleIssues();
        if (els.listCount) els.listCount.textContent = number(issues.length);
        if (!issues.length) {
            els.list.innerHTML = stateBlock('empty', entry.issues.length ? text.EmptySearch : text.EmptyTab);
            return;
        }
        els.list.innerHTML = `<ul class="wf-list" role="listbox" aria-label="${esc(text.ListLabel)}" tabindex="-1">`
            + issues.map(rowHtml).join('')
            + '</ul>'
            + (entry.truncated ? `<p class="wf-note">${esc(fmt(text.Truncated, number(config.maxIssues || 1000), number(entry.total)))}</p>` : '');
    }

    function rowHtml(issue) {
        const selected = issue.key === state.selected;
        const checked = state.checked.has(issue.key);
        const blocked = !checked && !canCheck(issue);
        const match = workflowOf(issue);
        const where = [issue.issueType, match.workflow ? shortName(match.workflow.displayName || match.workflow.name) : ''].filter(Boolean).join(' · ');
        const person = issue.assignee || text.Unassigned;
        return `<li class="wf-row${selected ? ' is-selected' : ''}${checked ? ' is-checked' : ''}" role="option" aria-selected="${selected}" tabindex="${selected ? 0 : -1}" data-wf-key="${esc(issue.key)}">`
            + `<input class="form-check-input wf-check" type="checkbox" data-wf-check="${esc(issue.key)}" aria-label="${esc(fmt(text['Move.Select'], issue.key))}"${checked ? ' checked' : ''}${blocked ? ` disabled title="${esc(text['Move.OtherStatus'])}"` : ''}>`
            + '<div class="wf-row-body"><div class="wf-row-top">'
            + `${keyLink(issue.key, true)}${statusPill(issue)}`
            + (issue.isWaiting ? `<span class="wf-waiting" title="${esc(text.Waiting)}">${icon('pause', 14)}</span>` : '')
            + `<span class="wf-row-time" title="${esc(text['Field.Updated'])}">${esc(whenText(issue.updated))}</span>`
            + '</div>'
            + `<div class="wf-row-title">${esc(issue.summary)}</div>`
            + '<div class="wf-row-meta">'
            + `<span class="wf-row-where">${esc(where)}</span>`
            + '<span class="wf-row-facts">'
            + (issue.daysLate > 0 ? `<span class="wf-late">${esc(fmt(text.Late, number(issue.daysLate)))}</span>` : '')
            + `<span class="wf-prio ${priorityTone(issue.priority)}">${esc(issue.priority || '–')}</span>`
            + `<span>${esc(hours(issue))}</span>`
            + `<span class="wf-avatar" title="${esc(person)}" aria-label="${esc(text['Field.Assignee'] + ': ' + person)}">${esc(initials(issue.assignee))}</span>`
            + '</span></div></div></li>';
    }

    // ------------------------------------------------------------------ rendering: detail

    function selectedIssue() {
        return issuesOf(state.active).find((x) => x.key === state.selected) || null;
    }

    function field(label, value) {
        return `<div class="wf-field"><dt>${esc(label)}</dt><dd>${value}</dd></div>`;
    }

    function flowHtml(issue) {
        const match = workflowOf(issue);
        if (!match.workflow) {
            return `<p class="wf-muted">${esc(text['Flow.Unknown'])}</p>`;
        }
        const statuses = catalog.statusesOf(match.workflow);
        const tone = (s) => ({ new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[s.category] || 'is-neutral');
        const current = wfStatus(issue);
        const next = catalog.stepsFrom(match.workflow, current);
        const from = match.workflow.transitions
            .filter((t) => t.to === current)
            .map((t) => ({ name: t.name, from: statuses.find((s) => s.id === t.from) || { id: t.from, name: t.from, category: 'undefined' } }));
        const source = { default: text['Flow.ByDefault'], inferred: text['Flow.Inferred'] }[match.source] || text['Flow.Mapped'];
        return `<p class="wf-muted">${esc(match.workflow.displayName || match.workflow.name)} · ${esc(source)}</p>`
            + `<p class="wf-label">${esc(text['Flow.Statuses'])}</p><div class="wf-flow-statuses">`
            + statuses.map((s) => `<span class="tbx-pill ${tone(s)}${s.id === current ? ' is-current' : ''}"${s.id === current ? ` aria-current="step" title="${esc(text.Current)}"` : ''}>${esc(s.name)}</span>`).join('')
            + '</div>'
            + `<div class="wf-flow-cols"><div><p class="wf-label">${esc(text['Flow.Next'])}</p>`
            + (next.length ? '<ul class="wf-steps">' + next.map((s) => `<li><span class="wf-step-name">${esc(s.name)}</span>${icon('chevron-right', 14)}<span class="tbx-pill ${tone(s.to)}">${esc(s.to.name)}</span></li>`).join('') + '</ul>'
                : `<p class="wf-muted">${esc(text['Flow.NoNext'])}</p>`)
            + `</div><div><p class="wf-label">${esc(text['Flow.From'])}</p>`
            + (from.length ? '<ul class="wf-steps">' + from.map((s) => `<li><span class="tbx-pill ${tone(s.from)}">${esc(s.from.name)}</span>${icon('chevron-right', 14)}<span class="wf-step-name">${esc(s.name)}</span></li>`).join('') + '</ul>'
                : `<p class="wf-muted">${esc(text['Flow.NoFrom'])}</p>`)
            + '</div></div>';
    }

    function contentHtml(issue) {
        const entry = state.details.get(issue.key);
        if (!entry || entry.status === 'loading') return `<div class="wf-loading" role="status" aria-label="${esc(text.DetailLoading)}"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>`;
        if (entry.status === 'error') return stateBlock('error', entry.error || text.DetailFailed);
        const html = cleanHtml(entry.detail.descriptionHtml);
        return html.trim() ? `<div class="wf-rich">${html}</div>` : `<p class="wf-muted">${esc(text.NoDescription)}</p>`;
    }

    function commentsHtml(issue) {
        const entry = state.details.get(issue.key);
        if (!entry || entry.status === 'loading') return `<div class="wf-loading" role="status" aria-label="${esc(text.DetailLoading)}"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>`;
        if (entry.status === 'error') return stateBlock('error', entry.error || text.DetailFailed);
        const comments = entry.detail.comments || [];
        return (comments.length
            ? '<ul class="wf-comments">' + comments.map((c) => `<li><div class="wf-comment-head"><strong>${esc(c.author)}</strong><span class="wf-muted">${esc(c.created ? wallDateTime(c.created) : '')}</span></div><div class="wf-rich">${cleanHtml(c.bodyHtml)}</div></li>`).join('') + '</ul>'
            : `<p class="wf-muted">${esc(text.NoComments)}</p>`)
            // Read only here: the link opens the issue in Jira to see every comment and reply.
            + `<p class="wf-muted"><a href="${esc(J.browseUrl(config.browseBase, issue.key))}" target="_blank" rel="noopener noreferrer">${esc(fmt(text.CommentsMore, number(entry.detail.commentTotal || comments.length)))}</a></p>`;
    }

    // The detail goes into the right column of the list, or into the sliding panel of the board.
    function detailBox() {
        return kanbanOn() ? els.drawerBody : els.detail;
    }

    function renderDetail() {
        const issue = selectedIssue();
        const kanban = kanbanOn();
        root.classList.toggle('is-detail-open', Boolean(issue) && !kanban);
        unwidget(els.detail);
        unwidget(els.drawerBody);
        (kanban ? els.detail : els.drawerBody).innerHTML = '';
        syncDrawer(issue);
        if (!issue) {
            if (!kanban) els.detail.innerHTML = stateBlock('empty', text.PickIssue);
            return;
        }
        const match = workflowOf(issue);
        const steps = match.workflow ? catalog.statusesOf(match.workflow).length : 0;
        const comments = state.details.get(issue.key)?.detail ? state.details.get(issue.key).detail.commentTotal || 0 : null;
        const tabs = [
            ['content', text['Tab.Content'], null],
            ['flow', text['Tab.Flow'], steps || null],
            ['comments', text['Tab.Comments'], comments]
        ];
        const body = state.detailTab === 'flow' ? flowHtml(issue) : state.detailTab === 'comments' ? commentsHtml(issue) : contentHtml(issue);
        const updated = wallDateTime(issue.updated);
        const projectKey = issue.project || catalog.projectOf(issue.key);
        const project = catalog.items(catalog.state, 'projects').find((p) => p.key === projectKey);
        const box = detailBox();
        box.innerHTML = '<div class="wf-detail">'
            + `<button type="button" class="btn btn-link btn-sm wf-back" data-wf-back>${icon('arrow-left', 14)}${esc(text.Back)}</button>`
            + '<div class="wf-detail-top">'
            + `<nav class="wf-crumbs" aria-label="${esc(text.Crumbs)}"><span>Jira</span>${icon('chevron-right', 12)}<span>${esc(project ? project.name : projectKey)}</span>${icon('chevron-right', 12)}`
            + (issue.parent ? keyLink(issue.parent) + icon('chevron-right', 12) : '')
            + keyLink(issue.key)
            + `<button type="button" class="wf-icon-link" data-wf-copy="${esc(issue.key)}" aria-label="${esc(text.CopyKey + ' ' + issue.key)}" title="${esc(text.CopyKey)}">${icon('copy', 14)}</button></nav>`
            + `<a class="wf-open-jira" href="${esc(J.browseUrl(config.browseBase, issue.key))}" target="_blank" rel="noopener noreferrer">${esc(text.OpenInJira)}${icon('external-link', 14)}</a>`
            + '</div>'
            + `<h2 class="wf-detail-title">${esc(issue.summary)}</h2>`
            + `<div class="wf-detail-status">${statusPill(issue)}${issue.isWaiting ? `<span class="wf-muted">${icon('pause', 12)}${esc(text.Waiting)}</span>` : ''}`
            + `<span class="wf-wf-chip">${icon('workflow', 12)}${esc(match.workflow ? fmt(text.WorkflowChip, match.workflow.displayName || match.workflow.name, number(steps)) : text['Flow.Unknown'])}</span>`
            + (canLog(issue) ? `<button type="button" class="btn btn-outline-secondary btn-sm rq-log-button" data-wf-log>${icon('clock', 14)}${esc(text['Log.Button'])}</button>` : '') + '</div>'
            + mover.block(issue)
            + '<dl class="wf-fields">'
            + field(text['Field.Reporter'], esc(issue.reporter || '–'))
            + field(text['Field.TypePriority'], `${esc(issue.issueType)} · <span class="wf-prio ${priorityTone(issue.priority)}">${esc(issue.priority || '–')}</span>`)
            + field(text['Field.Due'], `<span class="${issue.daysLate > 0 ? 'wf-late' : ''}">${esc(dueText(issue))}</span>`)
            + field(text['Field.Estimate'], esc(hours(issue)) + (canLog(issue) ? ` <span class="wf-muted">${esc(fmt(text['Field.Logged'], J.displayHours(issue.loggedHours || 0)))}</span>` : ''))
            + (issue.parent ? field(text['Field.Parent'], `${keyLink(issue.parent)} ${esc(issue.parentSummary)}`) : '')
            + field(text['Field.Assignee'], esc(issue.assignee || text.Unassigned))
            + field(text['Field.Updated'], esc(updated))
            + '</dl><div class="ai-slot wf-ai" data-ai-summary-slot></div>'
            + `<div class="wf-detail-tabs" role="tablist" aria-label="${esc(text.DetailTabs)}">`
            + tabs.map(([id, label, n]) => `<button type="button" role="tab" class="wf-detail-tab" aria-selected="${state.detailTab === id}" data-wf-detail-tab="${id}">${esc(label)}${n !== null ? ` <span class="wf-detail-tab-count">(${number(n)})</span>` : ''}</button>`).join('')
            + '</div>'
            + `<div class="wf-detail-body" role="tabpanel">${body}</div>`
            + '</div>';
        window.ToolboxAi?.mountSummary(box.querySelector('[data-ai-summary-slot]'), issue.key);
        mover.bindBlock(box, issue, (route) => startMove([issue], route));
    }

    async function loadDetail(key) {
        if (state.details.has(key) && state.details.get(key).status !== 'error') return;
        state.details.set(key, { status: 'loading' });
        try {
            const detail = await request(config.issueUrl + '?key=' + encodeURIComponent(key));
            state.details.set(key, { status: 'ready', detail });
        } catch (error) {
            state.details.set(key, { status: 'error', error: error?.message || text.DetailFailed });
        }
        if (state.selected === key) renderDetail();
    }

    function select(key, focus) {
        state.selected = key;
        state.drawerCollapsed = false;
        renderList();
        renderBoard();
        renderDetail();
        if (key) loadDetail(key);
        if (focus) (kanbanOn() ? els.board : els.list).querySelector(`[data-wf-key="${CSS.escape(key)}"], [data-wf-card="${CSS.escape(key)}"]`)?.focus();
    }

    function render() {
        renderView();
        renderBulk();
        renderTabs();
        renderChips();
        renderCounter();
        renderList();
        renderBoard();
        renderDetail();
        fitHeight();
    }

    // ------------------------------------------------------------------ status changes: several at once

    function checkedIssues() {
        const issues = issuesOf(state.active);
        return Array.from(state.checked).map((key) => issues.find((x) => x.key === key)).filter(Boolean);
    }

    // Several issues move together only from one status of one workflow: their steps are the same.
    function canCheck(issue) {
        const first = checkedIssues()[0];
        if (!first) return true;
        const a = workflowOf(first).workflow?.name || 'live:' + first.key;
        const b = workflowOf(issue).workflow?.name || 'live:' + issue.key;
        return first.statusId === issue.statusId && a === b;
    }

    function renderBulk() {
        const issues = checkedIssues();
        if (issues.length !== state.checked.size) {
            state.checked = new Set(issues.map((x) => x.key));
        }
        els.bulk.hidden = !issues.length;
        if (!issues.length) {
            unwidget(els.bulk);
            els.bulk.innerHTML = '';
            return;
        }
        const routes = routesFor(issues[0]);
        if (routes === null) loadLive(issues[0]);
        unwidget(els.bulk);
        els.bulk.innerHTML = `<span class="wf-bulk-count">${esc(fmt(text['Move.Selected'], number(issues.length), issues[0].status))}</span>`
            + (routes && routes.length
                ? `<label class="visually-hidden" for="wf-bulk-select">${esc(text['Move.Label'])}</label>${mover.picker('wf-bulk-select', mover.choicesOf(routes), true)}`
                : `<span class="wf-muted">${esc(routes ? text['Move.NoSteps'] : text['Move.LoadingSteps'])}</span>`)
            + (issues.some(canLog) ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-wf-bulk-log>${icon('clock', 14)}${esc(text['Log.Button'])}</button>` : '')
            + `<button type="button" class="btn btn-outline-secondary btn-sm" data-wf-bulk-clear>${esc(text['Move.ClearSelection'])}</button>`;
        if (routes && routes.length) mover.bindPicker(els.bulk, mover.choicesOf(routes), (choice) => startMove(checkedIssues(), choice.route));
    }

    // From the keyboard (X) the row or card keeps the focus: a focused box would swallow the next keys.
    function toggleCheck(key, on, fromKey) {
        if (on) state.checked.add(key);
        else state.checked.delete(key);
        renderBulk();
        renderList();
        renderBoard();
        const box = kanbanOn() ? els.board : els.list;
        const k = CSS.escape(key);
        (fromKey ? box.querySelector(`[data-wf-key="${k}"], [data-wf-card="${k}"]`) : box.querySelector(`[data-wf-check="${k}"]`))?.focus();
    }

    // ------------------------------------------------------------------ right-click menu

    function openMenu(issue, x, y, origin) {
        // A ticked row moves every ticked issue; another row moves only itself.
        const issues = state.checked.has(issue.key) && state.checked.size > 1 ? checkedIssues() : [issue];
        const routes = routesFor(issue);
        if (routes === null) loadLive(issue);
        mover.openMenu({
            key: issue.key, choices: routes && mover.choicesOf(routes), onPick: (choice) => startMove(issues, choice.route), x, y, origin,
            extra: issues.some(canLog) ? [{ label: text['Log.Button'] + '…', icon: 'clock', run: () => startLog(issues) }] : []
        });
    }

    // ------------------------------------------------------------------ confirm and write

    function startMove(issues, route) {
        const warning = limitWarning(issues, route);
        const rows = issues.map((issue) => ({ issue, route }));
        const notes = warning ? [warning] : [];
        const choice = { name: route.to.name, category: route.to.category, rows, skipped: [], notes };
        // Finishing subtasks asks for their hours first, as on the Requests screen.
        if (requestRules.asksForLog(choice) && issues.some(canLog) && issues.length <= config.maxLogIssues) logTime.open({ issues, today: today(), choice });
        else mover.start({ rows, notes });
    }

    // A Kanban limit the move would go over (a warning only: Jira has no such limit).
    function limitWarning(issues, route) {
        const workflow = issues.length ? workflowOf(issues[0]).workflow : null;
        const limit = workflow ? limitOf(workflow.name, route.to.id) : 0;
        if (!limit || state.active?.workflow?.name !== workflow.name) return '';
        const after = issuesOf(state.active).filter((x) => workflowOf(x).workflow?.name === workflow.name && wfStatus(x) === route.to.id).length
            + issues.filter((x) => wfStatus(x) !== route.to.id).length;
        return after > limit ? fmt(text['Kanban.LimitWillExceed'], route.to.name, number(after), number(limit)) : '';
    }

    // The rows as Jira has them now replace the old ones in every tab read; counts are read again.
    function applyResults(results) {
        const fresh = new Map(results.filter((r) => r.issue).map((r) => [r.key, r.issue]));
        if (!fresh.size) return;
        state.data.forEach((entry) => {
            if (entry.status !== 'ready') return;
            entry.issues = entry.issues.map((issue) => fresh.get(issue.key) || issue);
        });
        state.checked.clear();
        const active = state.active && state.data.get(state.active.id);
        state.counts.clear();
        state.countToken++;
        if (active?.status === 'ready') state.counts.set(state.active.id, active.total);
        render();
        countOthers();
    }

    // ------------------------------------------------------------------ Kanban

    // The board needs one set of columns: only a workflow tab has one.
    function kanbanOn() {
        return state.prefs.view === 'kanban' && state.active?.kind === 'workflow';
    }

    function renderView() {
        const kanban = kanbanOn();
        const canKanban = state.active?.kind === 'workflow';
        els.views.forEach((button) => {
            const view = button.dataset.wfView;
            button.setAttribute('aria-pressed', String(view === (kanban ? 'kanban' : 'list')));
            if (view === 'kanban') {
                button.disabled = !canKanban && state.tabs.length > 0;
                button.title = button.disabled ? text['Kanban.OnlyWorkflow'] : '';
            }
        });
        els.body.hidden = kanban;
        els.board.hidden = !kanban;
        root.classList.toggle('is-kanban', kanban);
    }

    /** The cards of the board: issues the catalog places in this tab's workflow (unknown ones stay in the list). */
    function boardIssues() {
        const tab = state.active;
        return visibleIssues().filter((issue) => workflowOf(issue).workflow?.name === tab.workflow.name);
    }

    function perPage() {
        return window.matchMedia('(max-width: 899.98px)').matches ? 1 : 3;
    }

    // First column shown: kept per tab; the first time, the pinned column sits in the middle.
    function boardStart(tab, total) {
        const per = perPage();
        let start = state.boardStart.get(tab.id);
        if (start === undefined) {
            const pinned = state.prefs.pinnedColumns[tab.workflow.name];
            const at = pinned ? tab.workflow.statuses.indexOf(pinned) : -1;
            start = at >= 0 ? at - Math.floor(per / 2) : 0;
        }
        start = Math.max(0, Math.min(start, Math.max(0, total - per)));
        state.boardStart.set(tab.id, start);
        return start;
    }

    function cardHtml(issue) {
        const checked = state.checked.has(issue.key);
        const blocked = !checked && !canCheck(issue);
        const selected = issue.key === state.selected;
        return `<article class="wf-card${selected ? ' is-selected' : ''}${checked ? ' is-checked' : ''}" role="listitem" tabindex="0" draggable="true" data-wf-card="${esc(issue.key)}"`
            + ` aria-label="${esc(fmt(text['Kanban.Card'], issue.key, issue.summary))}">`
            + '<div class="wf-card-top">'
            + `<input class="form-check-input wf-check" type="checkbox" data-wf-check="${esc(issue.key)}" aria-label="${esc(fmt(text['Move.Select'], issue.key))}"${checked ? ' checked' : ''}${blocked ? ` disabled title="${esc(text['Move.OtherStatus'])}"` : ''}>`
            + keyLink(issue.key, true)
            + (issue.isWaiting ? `<span class="wf-waiting" title="${esc(text.Waiting)}">${icon('pause', 14)}</span>` : '')
            + `<span class="tbx-pill ${priorityTone(issue.priority)} wf-priority">${esc(issue.priority || '–')}</span>`
            + '</div>'
            + `<div class="wf-card-title">${esc(issue.summary)}</div>`
            + '<div class="wf-row-meta">'
            + `<span>${esc(issue.issueType)}</span><span>${esc(hours(issue))}</span>`
            + `<span class="${issue.daysLate > 0 ? 'wf-late' : ''}">${esc(dueText(issue))}</span>`
            + `<span class="wf-assignee">${icon('user', 12)}${esc(issue.assignee || text.Unassigned)}</span>`
            + '</div></article>';
    }

    function renderBoard() {
        if (!kanbanOn()) {
            els.board.innerHTML = '';
            return;
        }
        const tab = state.active;
        const entry = state.data.get(tab.id);
        if (!tabJql(tab) || !entry || entry.status !== 'ready') {
            // The list shows why (choose a scope, loading, error): reuse it.
            els.board.innerHTML = `<div class="tbx-panel wf-board-state">${els.list.innerHTML}</div>`;
            return;
        }
        const statuses = tab.workflow.statuses.map(statusOf);
        const issues = boardIssues();
        const listOnly = visibleIssues().length - issues.length;
        const per = perPage();
        const start = boardStart(tab, statuses.length);
        const shown = statuses.slice(start, start + per);
        const pinned = state.prefs.pinnedColumns[tab.workflow.name];
        const nav = `<div class="wf-board-nav">`
            + `<button type="button" class="btn btn-outline-secondary btn-sm wf-icon-btn" data-wf-cols="-1" aria-label="${esc(text['Kanban.Prev'])}" title="${esc(text['Kanban.Prev'])}"${start === 0 ? ' disabled' : ''}>${icon('chevron-left', 16)}</button>`
            + (listOnly > 0 ? `<span class="wf-muted wf-board-listonly">${esc(fmt(text['Kanban.ListOnly'], number(listOnly)))}</span>` : '')
            + `<span class="wf-muted" aria-live="polite">${esc(fmt(text['Kanban.Columns'], number(start + 1), number(start + shown.length), number(statuses.length)))}</span>`
            + `<button type="button" class="btn btn-outline-secondary btn-sm wf-icon-btn" data-wf-cols="1" aria-label="${esc(text['Kanban.Next'])}" title="${esc(text['Kanban.Next'])}"${start + per >= statuses.length ? ' disabled' : ''}>${icon('chevron-right', 16)}</button>`
            + '</div>';
        const columns = shown.map((status) => {
            const cards = issues.filter((x) => wfStatus(x) === status.id);
            const isPinned = pinned === status.id;
            const tone = { new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[status.category] || 'is-neutral';
            // A limit counts every issue of the column in this tab, not only those the search shows.
            const limit = limitOf(tab.workflow.name, status.id);
            const all = limit ? issuesOf(tab).filter((x) => workflowOf(x).workflow?.name === tab.workflow.name && wfStatus(x) === status.id).length : cards.length;
            const over = Boolean(limit) && all > limit;
            const count = limit
                ? `<span class="tbx-chip-count wf-col-count${over ? ' is-over' : ''}" title="${esc(over ? text['Kanban.OverLimit'] : text['Kanban.Limit'])}">${esc(fmt(text['Kanban.LimitOf'], number(all), number(limit)))}</span>`
                  + (over ? `<span class="visually-hidden">${esc(text['Kanban.OverLimit'])}</span>` : '')
                : `<span class="tbx-chip-count">${number(cards.length)}</span>`;
            return `<section class="wf-col${isPinned ? ' is-pinned' : ''}${over ? ' is-over-limit' : ''}" data-wf-col="${esc(status.id)}" aria-label="${esc(status.name)}">`
                + '<header class="wf-col-head">'
                + `<span class="tbx-pill ${tone}">${esc(status.name)}</span>${count}`
                + `<button type="button" class="wf-tab-pin wf-col-limit" data-wf-col-limit="${esc(status.id)}" aria-pressed="${Boolean(limit)}" aria-label="${esc(text['Kanban.Limit'] + ': ' + status.name)}" title="${esc(text['Kanban.Limit'])}">${icon('gauge', 14)}</button>`
                + `<button type="button" class="wf-tab-pin wf-col-pin" data-wf-col-pin="${esc(status.id)}" aria-pressed="${isPinned}" aria-label="${esc((isPinned ? text['Kanban.Unpin'] : text['Kanban.Pin']) + ': ' + status.name)}" title="${esc(isPinned ? text['Kanban.Unpin'] : text['Kanban.Pin'])}">${icon('pin', 14)}</button>`
                + '</header>'
                + '<div class="wf-col-body" role="list">'
                + (cards.length ? cards.map(cardHtml).join('') : `<p class="wf-muted wf-col-empty">${esc(text['Kanban.Empty'])}</p>`)
                + '</div></section>';
        }).join('');
        els.board.innerHTML = nav + `<div class="wf-cols" style="--wf-cols:${shown.length}">${columns}</div>`;
    }

    function limitOf(workflowName, statusId) {
        const value = Number(state.prefs.limits[workflowName]?.[statusId]);
        return value > 0 ? value : 0;
    }

    let limitFor = null;   // { workflow, status } of the column whose limit is being set

    function openLimit(statusId) {
        const workflow = state.active?.workflow;
        if (!workflow || !els.limitModal) return;
        limitFor = { workflow: workflow.name, status: statusId };
        els.limitTitle.textContent = fmt(text['Kanban.LimitTitle'], statusOf(statusId).name);
        const limit = limitOf(workflow.name, statusId);
        els.limitValue.value = limit ? String(limit) : '';
        els.limitClear.hidden = !limit;
        window.bootstrap?.Modal.getOrCreateInstance(els.limitModal).show();
    }

    function setLimit(value) {
        if (!limitFor) return;
        const limits = state.prefs.limits[limitFor.workflow] = Object.assign({}, state.prefs.limits[limitFor.workflow]);
        if (value > 0) limits[limitFor.status] = value;
        else delete limits[limitFor.status];
        if (!Object.keys(limits).length) delete state.prefs.limits[limitFor.workflow];
        savePrefs();
        window.bootstrap?.Modal.getInstance(els.limitModal)?.hide();
        renderBoard();
    }

    els.limitModal?.addEventListener('shown.bs.modal', () => {
        els.limitValue.focus();
        els.limitValue.select();
    });

    els.limitForm?.addEventListener('submit', (event) => {
        event.preventDefault();
        const value = Math.floor(Number(els.limitValue.value));
        if (els.limitValue.value !== '' && !(value >= 1 && value <= 999)) {
            els.limitValue.classList.add('is-invalid');
            els.limitValue.focus();
            return;
        }
        els.limitValue.classList.remove('is-invalid');
        setLimit(els.limitValue.value === '' ? 0 : value);
    });

    els.limitValue?.addEventListener('input', () => els.limitValue.classList.remove('is-invalid'));
    els.limitClear?.addEventListener('click', () => setLimit(0));

    function moveColumns(delta) {
        const tab = state.active;
        if (!tab || tab.kind !== 'workflow') return;
        state.boardStart.set(tab.id, (state.boardStart.get(tab.id) || 0) + delta * perPage());
        renderBoard();
    }

    // ------------------------------------------------------------------ Kanban: sliding detail

    let drawerSilent = false;

    function drawerApi() {
        return els.drawer && window.bootstrap?.Offcanvas ? window.bootstrap.Offcanvas.getOrCreateInstance(els.drawer) : null;
    }

    function syncDrawer(issue) {
        const api = drawerApi();
        const open = Boolean(issue) && kanbanOn() && !state.drawerCollapsed;
        els.drawerReopen.hidden = !(issue && kanbanOn() && state.drawerCollapsed);
        if (issue) {
            els.drawerTitle.innerHTML = keyLink(issue.key);
            els.drawerReopen.innerHTML = `${icon('chevron-left', 14)}<span>${esc(fmt(text['Drawer.Reopen'], issue.key))}</span>`;
        }
        if (!api) return;
        const shown = els.drawer.classList.contains('show') || els.drawer.classList.contains('showing');
        if (open && !shown) api.show();
        if (!open && shown) {
            drawerSilent = true;
            api.hide();
        }
    }

    els.drawer?.addEventListener('hidden.bs.offcanvas', () => {
        // Esc or the close button: the card is no longer picked. "Slide away" keeps it.
        if (drawerSilent) {
            drawerSilent = false;
            return;
        }
        if (!state.drawerCollapsed && kanbanOn() && state.selected) {
            const key = state.selected;
            state.selected = null;
            renderBoard();
            renderDetail();
            els.board.querySelector(`[data-wf-card="${CSS.escape(key)}"]`)?.focus();
        }
    });

    document.addEventListener('click', (event) => {
        if (event.target.closest('[data-wf-drawer-hide]')) {
            state.drawerCollapsed = true;
            renderDetail();
            els.drawerReopen.focus();
        } else if (event.target.closest('[data-wf-drawer-close]')) {
            drawerApi()?.hide();
        } else if (event.target.closest('[data-wf-drawer-reopen]')) {
            state.drawerCollapsed = false;
            renderDetail();
        }
    });

    // ------------------------------------------------------------------ Kanban: events

    function setView(view) {
        const button = els.views.find((b) => b.dataset.wfView === view);
        if (!button || button.disabled) return;
        state.prefs.view = view;
        savePrefs();
        state.selected = null;
        state.drawerCollapsed = false;
        render();
    }

    els.views.forEach((button) => button.addEventListener('click', () => setView(button.dataset.wfView)));

    els.board.addEventListener('click', (event) => {
        if (J.onKeyLink(event)) return;
        const nav = event.target.closest('[data-wf-cols]');
        if (nav) {
            moveColumns(Number(nav.dataset.wfCols));
            return;
        }
        const limitButton = event.target.closest('[data-wf-col-limit]');
        if (limitButton) {
            openLimit(limitButton.dataset.wfColLimit);
            return;
        }
        const pin = event.target.closest('[data-wf-col-pin]');
        if (pin) {
            const name = state.active.workflow.name;
            state.prefs.pinnedColumns[name] = state.prefs.pinnedColumns[name] === pin.dataset.wfColPin ? undefined : pin.dataset.wfColPin;
            if (!state.prefs.pinnedColumns[name]) delete state.prefs.pinnedColumns[name];
            savePrefs();
            renderBoard();
            return;
        }
        if (event.target.closest('[data-wf-retry]')) {
            if (state.active) loadTab(state.active, true).then(countOthers);
            return;
        }
        if (event.target.closest('[data-wf-sync-now]')) {
            syncWorkflows();
            return;
        }
        const box = event.target.closest('[data-wf-check]');
        if (box) {
            toggleCheck(box.dataset.wfCheck, box.checked);
            return;
        }
        const card = event.target.closest('[data-wf-card]');
        if (card) select(card.dataset.wfCard);
    });

    els.board.addEventListener('keydown', (event) => {
        const card = event.target.closest('[data-wf-card]');
        if (!card || event.target.matches('[data-wf-check]')) return;
        const issue = issuesOf(state.active).find((x) => x.key === card.dataset.wfCard);
        if (!issue) return;
        if ((event.key === 'F10' && event.shiftKey) || event.key === 'ContextMenu') {
            event.preventDefault();
            const box = card.getBoundingClientRect();
            openMenu(issue, box.left + 24, box.bottom - 4, card);
        } else if (event.key === 'Enter') {
            event.preventDefault();
            select(issue.key, true);
        }
    });

    els.board.addEventListener('contextmenu', (event) => {
        const card = event.target.closest('[data-wf-card]');
        const issue = card && issuesOf(state.active).find((x) => x.key === card.dataset.wfCard);
        if (!issue) return;
        event.preventDefault();
        openMenu(issue, event.clientX, event.clientY, card);
    });

    // Drag a card (or the ticked cards of its column) onto another column. Columns the workflow
    // reaches from that status light up; the others are dimmed and refuse the drop. The change
    // still asks first, through the same dialog as everywhere else.
    let drag = null;

    els.board.addEventListener('dragstart', (event) => {
        const card = event.target.closest('[data-wf-card]');
        const issue = card && issuesOf(state.active).find((x) => x.key === card.dataset.wfCard);
        const routes = issue ? routesFor(issue) : null;
        if (!issue || !routes) {
            event.preventDefault();
            return;
        }
        const issues = state.checked.has(issue.key) && state.checked.size > 1 ? checkedIssues() : [issue];
        drag = { issue, issues, routes };
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', issue.key);
        card.classList.add('is-dragging');
        els.board.querySelectorAll('[data-wf-col]').forEach((col) => {
            const id = col.dataset.wfCol;
            if (id === wfStatus(issue)) return;
            col.classList.add(routes.some((r) => r.to.id === id) ? 'is-allowed' : 'is-blocked');
        });
    });

    els.board.addEventListener('dragover', (event) => {
        if (!drag) return;
        const col = event.target.closest('[data-wf-col]');
        drag.over = col ? col.dataset.wfCol : null;
        els.board.querySelectorAll('.wf-col.is-over').forEach((c) => { if (c !== col) c.classList.remove('is-over'); });
        // Only a reachable column takes the drop; over a dimmed one the browser shows "no drop".
        if (!col || !col.classList.contains('is-allowed')) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'move';
        col.classList.add('is-over');
    });

    // Leaving the board forgets the column ("dragleave" also fires when the drop is refused).
    document.addEventListener('dragover', (event) => {
        if (drag && !els.board.contains(event.target)) drag.over = null;
    });

    els.board.addEventListener('drop', (event) => {
        const col = drag && event.target.closest('[data-wf-col]');
        if (!col) return;
        event.preventDefault();
        const current = drag;
        endDrag();
        const id = col.dataset.wfCol;
        if (id === wfStatus(current.issue)) return;
        // Routes come shortest first: the first one to that status is a direct step when there is one.
        const route = current.routes.find((r) => r.to.id === id);
        if (!route) {
            notify(fmt(text['Kanban.Refused'], current.issue.key, statusOf(id).name, current.issue.status), 'warning');
            return;
        }
        startMove(current.issues, route);
    });

    function endDrag() {
        drag = null;
        els.board.querySelectorAll('.is-allowed, .is-blocked, .is-over, .is-dragging').forEach((el) => el.classList.remove('is-allowed', 'is-blocked', 'is-over', 'is-dragging'));
    }

    // A drop on a dimmed column never fires "drop": say why when the drag ends there.
    els.board.addEventListener('dragend', () => {
        const current = drag;
        endDrag();
        if (!current?.over || current.over === wfStatus(current.issue)) return;
        if (!current.routes.some((r) => r.to.id === current.over)) {
            notify(fmt(text['Kanban.Refused'], current.issue.key, statusOf(current.over).name, current.issue.status), 'warning');
        }
    });

    // A phone turned sideways (or a window made wider) shows another number of columns.
    window.addEventListener('resize', () => {
        if (kanbanOn()) renderBoard();
    });

    // ------------------------------------------------------------------ layout: the two columns scroll on their own

    function fitHeight() {
        if (window.matchMedia('(max-width: 899.98px)').matches) {
            els.body.style.height = '';
            return;
        }
        const top = els.body.getBoundingClientRect().top;
        const line = root.querySelector('[data-shortcuts-line]');
        const below = line ? line.getBoundingClientRect().height + 24 : 24;
        els.body.style.height = Math.max(360, window.innerHeight - top - below) + 'px';
        if (!els.board.hidden) {
            const boardTop = els.board.getBoundingClientRect().top;
            els.board.style.height = Math.max(360, window.innerHeight - boardTop - below) + 'px';
        }
    }

    window.addEventListener('resize', fitHeight);

    // ------------------------------------------------------------------ status filter (Kendo MultiSelect)

    // Picks are applied when the list closes (or at once when a tag is removed while it is closed),
    // so ticking several statuses reads the tab once.
    let statusDirty = false;

    function statusItems(tab) {
        return tab.statuses.map((id) => {
            const s = statusOf(id);
            return { id, name: s.name, category: s.category };
        });
    }

    function applyStatuses(ids) {
        const tab = state.active;
        if (!tab) return;
        const picked = tab.statuses.filter((id) => ids.includes(id));
        if (sameSet(picked, pickedStatuses(tab))) return;
        if (sameSet(picked, defaultStatuses(tab))) delete state.prefs.statuses[tab.id];
        else state.prefs.statuses[tab.id] = picked;
        savePrefs();
        state.data.delete(tab.id);
        state.counts.delete(tab.id);
        state.checked.clear();
        state.chips = new Set(Array.from(state.chips).filter((chip) => !chip.startsWith('status:')));
        loadTab(tab);
    }

    function statusTag(values, total) {
        if (!values.length) return text['Status.None'];
        if (values.length === total) return text['Status.All'];
        return fmt(text['Status.Some'], number(values.length), number(total));
    }

    function renderStatusFilter() {
        const tab = state.active;
        const field = els.statusFilter?.closest('[data-wf-status-field]');
        if (!els.statusFilter || !field) return;
        field.hidden = !tab;
        if (!tab) return;
        const items = statusItems(tab);
        const picked = pickedStatuses(tab);
        if ($?.fn?.kendoMultiSelect) {
            if (!statusBox) {
                statusBox = $(els.statusFilter).kendoMultiSelect({
                    dataTextField: 'name',
                    dataValueField: 'id',
                    autoClose: false,
                    clearButton: false,
                    filter: 'contains',
                    tagMode: 'single',
                    tagTemplate: (data) => esc(statusTag(data.values, state.active ? state.active.statuses.length : data.maxTotal)),
                    itemTemplate: (item) => `<span class="wf-status-tick" aria-hidden="true">${icon('check', 14)}</span>`
                        + `<span class="tbx-pill ${{ new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[item.category] || 'is-neutral'}">${esc(item.name)}</span>`,
                    headerTemplate: `<div class="wf-status-head"><button type="button" class="btn btn-link btn-sm" data-wf-status-all>${esc(text['Status.PickAll'])}</button>`
                        + `<button type="button" class="btn btn-link btn-sm" data-wf-status-open>${esc(text['Status.PickOpen'])}</button></div>`,
                    noDataTemplate: () => esc(text['Status.NoMatch']),
                    change: () => {
                        if (statusBox.popup?.visible()) statusDirty = true;
                        else applyStatuses(statusBox.value());
                    },
                    close: () => {
                        if (!statusDirty) return;
                        statusDirty = false;
                        applyStatuses(statusBox.value());
                    }
                }).data('kendoMultiSelect');
                // The header buttons live in the popup (outside the page's root).
                statusBox.popup.element.on('click', '[data-wf-status-all], [data-wf-status-open]', (event) => {
                    const tabNow = state.active;
                    if (!tabNow) return;
                    statusBox.value(event.currentTarget.hasAttribute('data-wf-status-all') ? tabNow.statuses : defaultStatuses(tabNow));
                    statusDirty = true;
                });
            }
            statusBox.setDataSource(new window.kendo.data.DataSource({ data: items }));
            statusBox.value(picked);
        } else {
            els.statusFilter.innerHTML = items.map((s) => `<option value="${esc(s.id)}"${picked.includes(s.id) ? ' selected' : ''}>${esc(s.name)}</option>`).join('');
        }
    }

    els.statusFilter?.addEventListener('change', () => {
        if (!statusBox) applyStatuses(Array.from(els.statusFilter.selectedOptions).map((o) => o.value));
    });

    // ------------------------------------------------------------------ events

    els.search.addEventListener('input', () => {
        state.query = els.search.value;
        renderCounter();
        renderList();
        renderBoard();
    });

    els.refresh.addEventListener('click', () => {
        if (!state.active) return;
        state.details.clear();
        state.counts.clear();
        state.countToken++;
        loadTab(state.active, true).then(countOthers);
    });

    async function syncWorkflows() {
        els.sync.disabled = true;
        notify(text.Syncing, 'info');
        try {
            const synced = await catalog.sync(['workflows']);
            if (synced.catalogs?.workflows?.error) throw new Error(synced.catalogs.workflows.error);
            notify(text.SyncDone, 'success');
            // The toolbox:jira-catalog event of the sync rebuilds the tabs.
        } catch (error) {
            notify(error?.message || text.SyncFailed, 'error');
        } finally {
            els.sync.disabled = false;
        }
    }

    els.sync.addEventListener('click', syncWorkflows);

    els.tabs.addEventListener('click', (event) => {
        const pin = event.target.closest('[data-wf-pin]');
        if (pin) {
            state.prefs.pinnedTab = state.prefs.pinnedTab === pin.dataset.wfPin ? null : pin.dataset.wfPin;
            savePrefs();
            renderTabs();
            return;
        }
        const button = event.target.closest('[data-wf-tab]');
        if (button) openTab(state.tabs.find((t) => t.id === button.dataset.wfTab));
    });

    els.tabs.addEventListener('keydown', (event) => {
        const button = event.target.closest('[data-wf-tab]');
        if (!button || !['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
        event.preventDefault();
        const at = state.tabs.findIndex((t) => t.id === button.dataset.wfTab);
        const next = event.key === 'Home' ? 0 : event.key === 'End' ? state.tabs.length - 1
            : (at + (event.key === 'ArrowRight' ? 1 : -1) + state.tabs.length) % state.tabs.length;
        openTab(state.tabs[next], true);
    });

    els.chips.addEventListener('click', (event) => {
        const chip = event.target.closest('[data-wf-chip]');
        if (!chip) return;
        const id = chip.dataset.wfChip;
        if (state.chips.has(id)) state.chips.delete(id);
        else state.chips.add(id);
        renderChips();
        renderCounter();
        renderList();
        renderBoard();
    });

    els.list.addEventListener('click', (event) => {
        if (J.onKeyLink(event)) return;
        if (event.target.closest('[data-wf-retry]')) {
            if (state.active) loadTab(state.active, true).then(countOthers);
            return;
        }
        if (event.target.closest('[data-wf-sync-now]')) {
            syncWorkflows();
            return;
        }
        const box = event.target.closest('[data-wf-check]');
        if (box) {
            toggleCheck(box.dataset.wfCheck, box.checked);
            return;
        }
        const row = event.target.closest('[data-wf-key]');
        if (row) select(row.dataset.wfKey);
    });

    els.list.addEventListener('contextmenu', (event) => {
        const row = event.target.closest('[data-wf-key]');
        const issue = row && issuesOf(state.active).find((x) => x.key === row.dataset.wfKey);
        if (!issue) return;
        event.preventDefault();
        openMenu(issue, event.clientX, event.clientY, row);
    });

    // Up/Down move through the list (a listbox); Enter opens the issue's detail on a phone.
    els.list.addEventListener('keydown', (event) => {
        const row = event.target.closest('[data-wf-key]');
        if (!row || event.target.matches('[data-wf-check]')) return;
        if ((event.key === 'F10' && event.shiftKey) || event.key === 'ContextMenu') {
            event.preventDefault();
            const issue = issuesOf(state.active).find((x) => x.key === row.dataset.wfKey);
            const box = row.getBoundingClientRect();
            if (issue) openMenu(issue, box.left + 24, box.bottom - 4, row);
            return;
        }
        const rows = Array.from(els.list.querySelectorAll('[data-wf-key]'));
        const at = rows.indexOf(row);
        let next = null;
        if (event.key === 'ArrowDown') next = rows[Math.min(rows.length - 1, at + 1)];
        else if (event.key === 'ArrowUp') next = rows[Math.max(0, at - 1)];
        else if (event.key === 'Home') next = rows[0];
        else if (event.key === 'End') next = rows[rows.length - 1];
        else if (event.key === 'Enter' || event.key === ' ') next = row;
        if (!next) return;
        event.preventDefault();
        select(next.dataset.wfKey, true);
    });

    els.bulk.addEventListener('click', (event) => {
        if (event.target.closest('[data-wf-bulk-log]')) {
            startLog(checkedIssues());
            return;
        }
        if (event.target.closest('[data-wf-bulk-clear]')) {
            state.checked.clear();
            renderBulk();
            renderList();
            renderBoard();
            return;
        }
    });

    [els.detail, els.drawerBody].forEach((box) => box.addEventListener('click', async (event) => {
        const tab = event.target.closest('[data-wf-detail-tab]');
        if (tab) {
            state.detailTab = tab.dataset.wfDetailTab;
            renderDetail();
            return;
        }
        if (event.target.closest('[data-wf-log]')) {
            startLog([selectedIssue()]);
            return;
        }
        if (event.target.closest('[data-wf-back]')) {
            const key = state.selected;
            state.selected = null;
            renderList();
            renderDetail();
            els.list.querySelector(`[data-wf-key="${CSS.escape(key || '')}"]`)?.focus();
            return;
        }
        if (event.target.closest('[data-wf-retry]') && state.selected) {
            state.details.delete(state.selected);
            loadDetail(state.selected);
            renderDetail();
            return;
        }
        const copy = event.target.closest('[data-wf-copy]');
        if (copy) {
            if (await copyText(copy.dataset.wfCopy)) notify(fmt(text.Copied, copy.dataset.wfCopy), 'success');
        }
    }));

    // ------------------------------------------------------------------ Excel (what is shown now)

    let sheetLoader = null;

    function loadSheetJs() {
        if (window.XLSX) return Promise.resolve(window.XLSX);
        sheetLoader = sheetLoader || new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = config.sheetUrl;
            script.onload = () => resolve(window.XLSX);
            script.onerror = () => {
                sheetLoader = null;
                script.remove();
                reject(new Error('SheetJS'));
            };
            document.head.appendChild(script);
        });
        return sheetLoader;
    }

    async function exportExcel() {
        const issues = orderedIssues();
        if (!issues.length) {
            notify(text['Export.Empty'], 'info');
            return;
        }
        els.exportButton.disabled = true;
        try {
            const XLSX = await loadSheetJs();
            const columns = ['Key', 'Summary', 'Status', 'Workflow', 'Type', 'Priority', 'Assignee', 'Reporter', 'Due', 'DaysLate', 'Estimate', 'Project', 'Updated'];
            const rows = issues.map((issue) => {
                const workflow = workflowOf(issue).workflow;
                return [
                    issue.key,
                    issue.summary,
                    issue.status,
                    workflow ? (workflow.displayName || workflow.name) : '',
                    issue.issueType || '',
                    issue.priority || '',
                    issue.assignee || '',
                    issue.reporter || '',
                    (issue.dueDate && J.dates.parseIsoDate(issue.dueDate)) || '',
                    issue.daysLate > 0 ? issue.daysLate : '',
                    issue.estimateHours ? Number(issue.estimateHours) : '',
                    issue.project || catalog.projectOf(issue.key),
                    issue.updated ? wallDateTime(issue.updated) : ''
                ];
            });
            const sheet = XLSX.utils.aoa_to_sheet([columns.map((c) => text['Export.' + c])].concat(rows),
                { cellDates: true, dateNF: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy' });
            sheet['!cols'] = [14, 60, 18, 26, 14, 10, 22, 22, 12, 10, 10, 10, 17].map((wch) => ({ wch }));
            const book = XLSX.utils.book_new();
            const name = String(state.active?.label || 'Workflow').replace(/[\\/?*:\[\]]/g, ' ').trim().slice(0, 31) || 'Workflow';
            XLSX.utils.book_append_sheet(book, sheet, name);
            const slug = name.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'workflow';
            XLSX.writeFile(book, `${slug}-${J.dates.formatIsoDate(new Date())}.xlsx`);
        } catch (error) {
            notify(text['Export.Failed'], 'error');
        } finally {
            renderCounter();
        }
    }

    els.exportButton?.addEventListener('click', exportExcel);

    // ------------------------------------------------------------------ keys and Ctrl+K

    /** The issues in the order they are shown: the list's order, or column by column on the board. */
    function orderedIssues() {
        if (!kanbanOn()) return visibleIssues();
        const issues = boardIssues();
        return state.active.workflow.statuses.flatMap((id) => issues.filter((x) => wfStatus(x) === id));
    }

    function stepIssue(delta) {
        const issues = orderedIssues();
        if (!issues.length) return;
        const at = issues.findIndex((x) => x.key === state.selected);
        const next = issues[at < 0 ? (delta > 0 ? 0 : issues.length - 1) : Math.max(0, Math.min(issues.length - 1, at + delta))];
        if (kanbanOn()) {
            // Bring the card's column into view: it becomes the middle one.
            const tab = state.active;
            const index = tab.workflow.statuses.indexOf(wfStatus(next));
            const start = state.boardStart.get(tab.id) || 0;
            if (index >= 0 && (index < start || index >= start + perPage())) state.boardStart.set(tab.id, index - Math.floor(perPage() / 2));
        }
        select(next.key, true);
    }

    function pickedElement() {
        const key = CSS.escape(state.selected || '');
        const el = (kanbanOn() ? els.board : els.list).querySelector(`[data-wf-key="${key}"], [data-wf-card="${key}"]`);
        return el && el.offsetParent ? el : null;
    }

    const noMenu = () => !mover.menuOpen();
    const keys = window.Toolbox?.keys;
    if (keys) {
        keys.add({ keys: '/', label: keys.label('search'), run: () => { els.search.focus(); els.search.select(); } });
        // Shift+L / Shift+K first: a plain "k" would match Shift+K too.
        keys.add({
            keys: 'shift+l', display: ['Shift L', 'Shift K'], label: text['Keys.Views'],
            when: (event) => event.shiftKey, run: () => setView('list')
        });
        keys.add({
            keys: 'shift+k', hidden: true, label: text['Keys.Views'],
            when: (event) => event.shiftKey && state.active?.kind === 'workflow', run: () => setView('kanban')
        });
        keys.add({ keys: 'j', display: ['J', 'K'], label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && noMenu(), run: () => stepIssue(1) });
        keys.add({ keys: 'k', hidden: true, label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && noMenu(), run: () => stepIssue(-1) });
        keys.add({
            keys: 't', label: text['Keys.Move'], when: () => Boolean(selectedIssue()) && noMenu(),
            run: () => {
                const issue = selectedIssue();
                const origin = pickedElement();
                const box = (origin || detailBox()).getBoundingClientRect();
                openMenu(issue, box.left + 24, Math.min(box.bottom - 4, window.innerHeight - 48), origin);
            }
        });
        keys.add({
            keys: 'l', label: text['Keys.Log'], when: (e) => !e.shiftKey && canLog(selectedIssue()) && noMenu(),
            run: () => startLog(state.checked.has(state.selected) ? checkedIssues() : [selectedIssue()])
        });
        keys.add({
            keys: 'x', label: text['Keys.Tick'], when: () => Boolean(selectedIssue()) && noMenu(),
            run: () => {
                const issue = selectedIssue();
                const on = !state.checked.has(issue.key);
                if (on && !canCheck(issue)) {
                    notify(text['Move.OtherStatus'], 'info');
                    return;
                }
                toggleCheck(issue.key, on, true);
            }
        });
        keys.add({ keys: '[', display: ['[', ']'], label: text['Keys.Columns'], when: () => kanbanOn() && noMenu(), run: () => moveColumns(-1) });
        keys.add({ keys: ']', hidden: true, label: text['Keys.Columns'], when: () => kanbanOn() && noMenu(), run: () => moveColumns(1) });
    }

    // Page commands in Ctrl+K: open a workflow tab, switch the view, refresh, sync, export.
    const palette = window.Toolbox?.palette;
    let tabCommands = [];
    function paletteTabs() {
        if (!palette) return;
        tabCommands.forEach((remove) => remove?.());
        tabCommands = state.tabs.map((tab) => palette.add({
            id: 'wf-tab:' + tab.id,
            label: fmt(text['Cmd.Tab'], tab.label),
            icon: 'workflow',
            keywords: 'workflow quy trinh tab ' + tab.label,
            run: () => openTab(tab, true)
        }));
    }
    if (palette) {
        palette.add({ id: 'wf-view-list', label: text['Cmd.List'], icon: 'list', keywords: 'list danh sach', run: () => setView('list') });
        palette.add({ id: 'wf-view-kanban', label: text['Cmd.Kanban'], icon: 'kanban', keywords: 'kanban board bang', run: () => setView('kanban') });
        palette.add({
            id: 'wf-log', label: text['Cmd.Log'], icon: 'clock', keywords: 'log gio worklog ot overtime thoi gian',
            run: () => (canLog(selectedIssue()) ? startLog([selectedIssue()]) : notify(text['Log.PickSubtask'], 'info'))
        });
        palette.add({ id: 'wf-refresh', label: text['Cmd.Refresh'], icon: 'refresh-cw', keywords: 'refresh lam moi reload', run: () => els.refresh.click() });
        palette.add({ id: 'wf-sync', label: text['Cmd.Sync'], icon: 'workflow', keywords: 'sync dong bo workflow', run: syncWorkflows });
        palette.add({ id: 'wf-export', label: text['Cmd.Export'], icon: 'file-spreadsheet', keywords: 'excel xlsx export xuat', run: exportExcel });
    }

    // A sync of the workflows (here, on the Catalogs screen or in another window: jira-catalog.js
    // passes it on) rebuilds the tabs and reads the open tab again. Nothing reloads on a timer.
    let lastWorkflows;
    function onCatalog(loaded) {
        const workflows = loaded?.catalogs?.workflows?.syncedAt || null;
        if (workflows !== lastWorkflows) {
            lastWorkflows = workflows;
            rebuildTabs();
            paletteTabs();
        }
    }

    window.addEventListener('toolbox:jira-catalog', (event) => onCatalog(event.detail));
    catalog.ensure().then(onCatalog).catch(() => onCatalog(null));
})(window, document);
