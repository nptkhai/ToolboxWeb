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
// Preferences (status filter per tab, pinned tab, view, Kanban pins and limits) stay in
// localStorage under config.storageKey.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-wf-page]');
    const catalog = window.ToolboxJiraCatalog;
    const J = window.ToolboxJira;
    if (!root || !catalog || !J) {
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
        menu: document.querySelector('[data-wf-menu]'),
        modal: document.getElementById('wf-move-modal'),
        moveForm: document.querySelector('[data-wf-move-form]'),
        moveBody: document.querySelector('[data-wf-move-body]'),
        moveOk: document.querySelector('[data-wf-move-ok]'),
        limitModal: document.getElementById('wf-limit-modal'),
        limitForm: document.querySelector('[data-wf-limit-form]'),
        limitTitle: document.querySelector('[data-wf-limit-title]'),
        limitValue: document.querySelector('[data-wf-limit-value]'),
        limitClear: document.querySelector('[data-wf-limit-clear]')
    };

    // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
    if (els.modal) {
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(els.modal);
        if (els.limitModal) host.appendChild(els.limitModal);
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
        checked: new Set(),     // issue keys ticked for a change of several at once
        live: new Map()         // issue key → steps Jira offers now (issues whose workflow is not known)
    };
    let statusBox = null;

    // ------------------------------------------------------------------ helpers

    function fmt(template) {
        const args = Array.prototype.slice.call(arguments, 1);
        return String(template || '').replace(/\{(\d+)\}/g, (m, i) => (args[i] === undefined ? m : args[i]));
    }

    const esc = J.escapeHtml;
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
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

    async function request(url, body) {
        const response = await fetch(url, {
            method: body ? 'POST' : 'GET',
            headers: Object.assign(
                { 'X-Requested-With': 'XMLHttpRequest' },
                body ? { 'Content-Type': 'application/json', 'RequestVerificationToken': config.token || '' } : {}),
            body: body ? JSON.stringify(body) : undefined
        });
        const result = await response.json().catch(() => null);
        if (result?.requiresLogin) {
            (window.Toolbox?.goTop || ((href) => { window.location.href = href; }))(config.loginUrl);
            throw new Error(result.message || '');
        }
        if (!response.ok || !result || result.success === false) {
            throw new Error(result?.message || String(response.status));
        }
        return result.data;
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
        state.live.clear();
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

    // The workflow an issue follows. A project missing from the catalog (the account does not
    // administer it) gets the workflow its shared scheme gives ("inferred"), but only while the
    // issue's status is one of that workflow's: otherwise the project uses another scheme.
    function workflowOf(issue) {
        const match = catalog.workflowFor(issue.project, issue.issueTypeId || issue.issueType) || { workflow: null, scheme: null, source: 'unknown' };
        if (match.workflow && match.source === 'inferred' && !statusIn(match.workflow, issue)) {
            return { workflow: null, scheme: null, source: 'unknown' };
        }
        return match;
    }

    /**
     * The id the issue's status has in a workflow: its own id, or the workflow's status with the
     * same name (Jira can hold two statuses of one name); null when the workflow has neither.
     */
    function statusIn(workflow, issue) {
        if (!workflow) return null;
        if (workflow.statuses.includes(issue.statusId)) return issue.statusId;
        const name = String(issue.status || '').trim().toLowerCase();
        return workflow.statuses.find((id) => String(statusOf(id).name || '').trim().toLowerCase() === name) || null;
    }

    /** The issue's status as its workflow knows it (columns, steps); Jira's own id otherwise. */
    function wfStatus(issue) {
        return statusIn(workflowOf(issue).workflow, issue) || issue.statusId;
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

    /** A workflow's name for the tab: the version at the end ("ver1.0", "v1.0") is left out. */
    function shortName(name) {
        const short = String(name || '').replace(/[\s_-]+v(?:er(?:sion)?)?\.?\s*\d+(?:\.\d+)*\s*$/i, '').trim();
        return short || String(name || '');
    }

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

    function priorityTone(priority) {
        const p = String(priority || '').toLowerCase();
        if (p === 'highest' || p === 'blocker' || p === 'critical') return 'is-danger';
        if (p === 'high' || p === 'major') return 'is-warning';
        return 'is-neutral';
    }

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

    /** Two letters for a person: first and last word of the name ("Khai Nguyen" → "KN"). */
    function initials(name) {
        const words = String(name || '').trim().split(/\s+/).filter(Boolean);
        if (!words.length) return '–';
        const first = words[0].charAt(0);
        const last = words.length > 1 ? words[words.length - 1].charAt(0) : (words[0].charAt(1) || '');
        return (first + last).toUpperCase();
    }

    // Jira times come from the server already in the app's time zone, without an offset
    // ("2026-12-11T09:42:00"): read them as that wall clock, never through the browser's zone.
    function wallClock(value) {
        const m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(String(value || ''));
        if (!m || !window.Toolbox?.format) return null;
        const local = new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3]), Number(m[4]), Number(m[5]));
        const f = window.Toolbox.format;
        return {
            date: f.date(local),
            time: local.toLocaleTimeString(f.locale, { hour: '2-digit', minute: '2-digit', hour12: !/^vi/i.test(f.locale) })
        };
    }

    function wallDateTime(value) {
        const w = wallClock(value);
        return w ? `${w.date} ${w.time}` : '–';
    }

    /** The time of the last change: the hour when it was today (in the app's time zone), the date otherwise. */
    function whenText(value) {
        const w = wallClock(value);
        if (!w) return '';
        return w.date === window.Toolbox.format.instantDate(new Date()) ? w.time : w.date;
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
            + `<span class="wf-key">${esc(issue.key)}</span>${statusPill(issue)}`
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

    // Jira's rendered HTML, cleaned: no scripts or handlers, links and images pointed at Jira.
    function cleanHtml(html) {
        if (!window.DOMPurify) {
            const div = document.createElement('div');
            div.textContent = String(html || '').replace(/<[^>]*>/g, ' ');
            return esc(div.textContent);
        }
        const clean = window.DOMPurify.sanitize(String(html || ''), { USE_PROFILES: { html: true }, FORBID_TAGS: ['style', 'form', 'input', 'button'] });
        const holder = document.createElement('div');
        holder.innerHTML = clean;
        const base = config.browseBase || '';
        // Addresses Jira wrote relative to itself point at Jira, not at Toolkit.
        const onJira = (url) => (/^[a-z][a-z0-9+.-]*:/i.test(url) || url.startsWith('#') ? url : base + (url.startsWith('/') ? '' : '/') + url);
        holder.querySelectorAll('a[href]').forEach((a) => {
            a.setAttribute('href', onJira(a.getAttribute('href') || ''));
            a.setAttribute('target', '_blank');
            a.setAttribute('rel', 'noopener noreferrer');
        });
        holder.querySelectorAll('img[src]').forEach((img) => {
            img.setAttribute('src', onJira(img.getAttribute('src') || ''));
            img.setAttribute('loading', 'lazy');
        });
        return holder.innerHTML;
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
            + `<span class="wf-key">${esc(issue.key)}</span>`
            + `<button type="button" class="wf-icon-link" data-wf-copy="${esc(issue.key)}" aria-label="${esc(text.CopyKey + ' ' + issue.key)}" title="${esc(text.CopyKey)}">${icon('copy', 14)}</button></nav>`
            + `<a class="wf-open-jira" href="${esc(J.browseUrl(config.browseBase, issue.key))}" target="_blank" rel="noopener noreferrer">${esc(text.OpenInJira)}${icon('external-link', 14)}</a>`
            + '</div>'
            + `<h2 class="wf-detail-title">${esc(issue.summary)}</h2>`
            + `<div class="wf-detail-status">${statusPill(issue)}${issue.isWaiting ? `<span class="wf-muted">${icon('pause', 12)}${esc(text.Waiting)}</span>` : ''}`
            + `<span class="wf-wf-chip">${icon('workflow', 12)}${esc(match.workflow ? fmt(text.WorkflowChip, match.workflow.displayName || match.workflow.name, number(steps)) : text['Flow.Unknown'])}</span></div>`
            + moveBlock(issue)
            + '<dl class="wf-fields">'
            + field(text['Field.Reporter'], esc(issue.reporter || '–'))
            + field(text['Field.TypePriority'], `${esc(issue.issueType)} · <span class="wf-prio ${priorityTone(issue.priority)}">${esc(issue.priority || '–')}</span>`)
            + field(text['Field.Due'], `<span class="${issue.daysLate > 0 ? 'wf-late' : ''}">${esc(dueText(issue))}</span>`)
            + field(text['Field.Estimate'], esc(hours(issue)))
            + field(text['Field.Assignee'], esc(issue.assignee || text.Unassigned))
            + field(text['Field.Updated'], esc(updated))
            + '</dl>'
            + `<div class="wf-detail-tabs" role="tablist" aria-label="${esc(text.DetailTabs)}">`
            + tabs.map(([id, label, n]) => `<button type="button" role="tab" class="wf-detail-tab" aria-selected="${state.detailTab === id}" data-wf-detail-tab="${id}">${esc(label)}${n !== null ? ` <span class="wf-detail-tab-count">(${number(n)})</span>` : ''}</button>`).join('')
            + '</div>'
            + `<div class="wf-detail-body" role="tabpanel">${body}</div>`
            + '</div>';
        const routes = routesFor(issue);
        if (routes && routes.length) {
            combo(box.querySelector('[data-wf-move-select]'), routeItems(routes), text['Move.Pick'], (value) => {
                const go = box.querySelector('[data-wf-move-go]');
                if (go) go.disabled = value === '';
            });
        }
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

    // ------------------------------------------------------------------ status changes

    const MAX_STEPS = 4;

    function statusOf(id) {
        const data = workflowData();
        return (data?.statuses || []).find((s) => s.id === id) || { id: id, name: id, category: 'undefined' };
    }

    /**
     * Where an issue can go: the steps its workflow offers from its status (direct), then the
     * statuses reached only through other steps (shortest path, at most MAX_STEPS steps).
     * Issues whose workflow the catalog does not know use the steps Jira offers now (direct only).
     */
    function routesFor(issue) {
        const match = workflowOf(issue);
        if (!match.workflow) {
            const live = state.live.get(issue.key);
            if (!live || live.status !== 'ready') return null;
            return live.options.map((o) => ({ to: { id: o.toStatusId, name: o.toStatus, category: o.toCategory }, steps: [{ to: o.toStatusId, name: o.name }], label: o.name }));
        }
        const transitions = match.workflow.transitions;
        const current = wfStatus(issue);
        const direct = transitions
            .filter((t) => t.from === current && t.to !== current)
            .map((t) => ({ to: statusOf(t.to), steps: [{ to: t.to, name: t.name }], label: t.name }));
        const reached = new Set([current, ...direct.map((d) => d.to.id)]);
        const multi = [];
        let frontier = direct.map((d) => ({ at: d.to.id, steps: d.steps }));
        for (let depth = 2; depth <= MAX_STEPS && frontier.length; depth++) {
            const next = [];
            frontier.forEach((path) => {
                transitions.filter((t) => t.from === path.at && !reached.has(t.to)).forEach((t) => {
                    reached.add(t.to);
                    const steps = path.steps.concat([{ to: t.to, name: t.name }]);
                    multi.push({ to: statusOf(t.to), steps, label: t.name });
                    next.push({ at: t.to, steps });
                });
            });
            frontier = next;
        }
        // One choice per status the issue can reach, in the workflow's order: whether it takes one
        // step or several is told in the confirm dialog, not in the pickers.
        const seen = new Set();
        const order = match.workflow.statuses;
        return direct.concat(multi)
            .filter((r) => (seen.has(r.to.id) ? false : seen.add(r.to.id)))
            .sort((a, b) => order.indexOf(a.to.id) - order.indexOf(b.to.id));
    }

    async function loadLive(issue) {
        if (workflowOf(issue).workflow || state.live.has(issue.key)) return;
        state.live.set(issue.key, { status: 'loading' });
        try {
            const options = await request(config.transitionsUrl + '?key=' + encodeURIComponent(issue.key));
            state.live.set(issue.key, { status: 'ready', options: options || [] });
        } catch (error) {
            state.live.set(issue.key, { status: 'error', error: error?.message });
        }
        if (state.selected === issue.key) renderDetail();
        renderBulk();
    }

    /** A choice is the status to reach; the steps it takes are shown when the change is confirmed. */
    function routeLabel(route) {
        return route.to.name;
    }

    function toneOf(category) {
        return { new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[category] || 'is-neutral';
    }

    // ------------------------------------------------------------------ Kendo ComboBox for the pickers

    /** Removes the Kendo widgets inside a box before it is drawn again. */
    function unwidget(box) {
        if (box && window.kendo?.destroy) window.kendo.destroy(box);
    }

    /** The value of a picker, whether Kendo dressed it or not. */
    function pickedValue(select) {
        if (!select) return '';
        const box = $ ? $(select).data('kendoComboBox') : null;
        return box ? String(box.value() ?? '') : select.value;
    }

    /**
     * Dresses a <select> as a Kendo ComboBox (type to filter; only listed values are taken) and
     * calls onChange(value). Without Kendo the plain select stays and calls the same function.
     * items: [{ text, value, group? }]; groups keep the order they first appear in.
     */
    function combo(select, items, placeholder, onChange) {
        if (!select) return;
        if (!$?.fn?.kendoComboBox || !window.kendo?.data) {
            select.addEventListener('change', () => onChange(select.value));
            return;
        }
        // Kendo copies the select's classes onto its own box: Bootstrap's would size it twice.
        select.classList.remove('form-select', 'form-select-sm');
        const initial = select.value || '';
        const grouped = items.some((i) => i.group);
        const order = Array.from(new Set(items.map((i) => i.group || '')));
        const data = items.map((i) => Object.assign({ order: order.indexOf(i.group || '') }, i));
        $(select).kendoComboBox({
            dataTextField: 'text',
            dataValueField: 'value',
            dataSource: new window.kendo.data.DataSource({
                data,
                group: grouped ? { field: 'group', compare: (a, b) => data.find((d) => d.group === a.value).order - data.find((d) => d.group === b.value).order } : undefined
            }),
            filter: 'contains',
            suggest: true,
            clearButton: false,
            placeholder,
            // Statuses show as their pill, as everywhere else on the page.
            template: items.some((i) => i.category) ? (d) => `<span class="tbx-pill ${toneOf(d.category)}">${esc(d.text)}</span>` : undefined,
            index: -1,
            change() {
                if (this.value() && this.select() < 0) this.value('');
                onChange(String(this.value() ?? ''));
            }
        });
        // Nothing is picked until the person picks: the button beside it stays off till then.
        $(select).data('kendoComboBox')?.value(initial);
    }

    function routeItems(routes) {
        return routes.map((r, i) => ({ text: routeLabel(r), value: String(i), category: r.to.category }));
    }

    function routeOptions(routes) {
        return `<option value="">${esc(text['Move.Pick'])}</option>`
            + routes.map((r, i) => `<option value="${i}">${esc(routeLabel(r))}</option>`).join('');
    }

    function moveBlock(issue) {
        const routes = routesFor(issue);
        if (routes === null) {
            loadLive(issue);
            const live = state.live.get(issue.key);
            return `<p class="wf-muted wf-move-note">${esc(live?.status === 'error' ? (live.error || text['Move.Failed']) : text['Move.LoadingSteps'])}</p>`;
        }
        const match = workflowOf(issue);
        const reach = new Set(routes.map((r) => r.to.id)).size;
        const intro = match.workflow
            ? fmt(text['Move.CardIntro'], issue.status, number(reach), shortName(match.workflow.displayName || match.workflow.name))
            : fmt(text['Move.CardIntroLive'], issue.status, number(reach));
        return '<section class="wf-move-card">'
            + `<h3 class="wf-move-title"><label for="wf-move-select-${esc(issue.key)}">${esc(text['Move.CardTitle'])}</label></h3>`
            + `<p class="wf-move-intro">${esc(intro)}</p>`
            + (routes.length
                ? '<div class="wf-move-row">'
                  + `<select class="form-select" id="wf-move-select-${esc(issue.key)}" data-wf-move-select>${routeOptions(routes)}</select>`
                  + `<button type="button" class="btn btn-primary" data-wf-move-go disabled>${icon('chevron-right')}${esc(text['Move.Button'])}</button>`
                  + '</div>'
                : `<p class="wf-muted wf-move-note">${esc(text['Move.NoSteps'])}</p>`)
            + '</section>';
    }

    // ------------------------------------------------------------------ several at once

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
                ? `<label class="visually-hidden" for="wf-bulk-select">${esc(text['Move.Label'])}</label><select class="form-select form-select-sm" id="wf-bulk-select" data-wf-bulk-select>${routeOptions(routes)}</select>`
                  + `<button type="button" class="btn btn-primary btn-sm" data-wf-bulk-go disabled>${icon('workflow')}${esc(text['Move.Button'])}</button>`
                : `<span class="wf-muted">${esc(routes ? text['Move.NoSteps'] : text['Move.LoadingSteps'])}</span>`)
            + `<button type="button" class="btn btn-outline-secondary btn-sm" data-wf-bulk-clear>${esc(text['Move.ClearSelection'])}</button>`;
        if (routes && routes.length) {
            combo(els.bulk.querySelector('[data-wf-bulk-select]'), routeItems(routes), text['Move.Pick'], (value) => {
                const go = els.bulk.querySelector('[data-wf-bulk-go]');
                if (go) go.disabled = value === '';
            });
        }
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

    function closeMenu() {
        if (els.menu.hidden) return;
        els.menu.hidden = true;
        els.menu.innerHTML = '';
        menuReturn?.focus();
        menuReturn = null;
    }

    let menuReturn = null;

    function openMenu(issue, x, y, origin) {
        // A ticked row moves every ticked issue; another row moves only itself.
        const issues = state.checked.has(issue.key) && state.checked.size > 1 ? checkedIssues() : [issue];
        const routes = routesFor(issue);
        if (routes === null) loadLive(issue);
        const items = [];
        if (routes === null) items.push(`<p class="wf-menu-note">${esc(text['Move.LoadingSteps'])}</p>`);
        else if (!routes.length) items.push(`<p class="wf-menu-note">${esc(text['Move.NoSteps'])}</p>`);
        else {
            items.push(`<p class="wf-menu-head">${esc(text['Move.Label'])}</p>`);
            routes.forEach((r, i) => items.push(`<button type="button" role="menuitem" data-wf-menu-route="${i}">`
                + `<span class="tbx-pill ${toneOf(r.to.category)}">${esc(routeLabel(r))}</span></button>`));
        }
        items.push('<hr>',
            `<button type="button" role="menuitem" data-wf-menu-open>${icon('external-link', 14)}<span>${esc(text.OpenInJira)}</span></button>`,
            `<button type="button" role="menuitem" data-wf-menu-copy>${icon('copy', 14)}<span>${esc(text.CopyKey)}</span></button>`);
        els.menu.innerHTML = items.join('');
        els.menu.setAttribute('aria-label', fmt(text['Move.Menu'], issue.key));
        els.menu.hidden = false;
        menuReturn = origin || null;
        const box = els.menu.getBoundingClientRect();
        els.menu.style.left = Math.max(8, Math.min(x, window.innerWidth - box.width - 8)) + 'px';
        els.menu.style.top = Math.max(8, Math.min(y, window.innerHeight - box.height - 8)) + 'px';
        els.menu.querySelector('[role="menuitem"]')?.focus();
        els.menu.onclick = async (event) => {
            const button = event.target.closest('button');
            if (!button) return;
            if (button.hasAttribute('data-wf-menu-route')) {
                const route = routes[Number(button.dataset.wfMenuRoute)];
                closeMenu();
                startMove(issues, route);
            } else if (button.hasAttribute('data-wf-menu-open')) {
                closeMenu();
                window.open(J.browseUrl(config.browseBase, issue.key), '_blank', 'noopener');
            } else if (button.hasAttribute('data-wf-menu-copy')) {
                closeMenu();
                if (await copyText(issue.key)) notify(fmt(text.Copied, issue.key), 'success');
            }
        };
    }

    els.menu.addEventListener('keydown', (event) => {
        const items = Array.from(els.menu.querySelectorAll('[role="menuitem"]'));
        const at = items.indexOf(document.activeElement);
        if (event.key === 'Escape') {
            event.preventDefault();
            closeMenu();
        } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault();
            items[(at + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length]?.focus();
        } else if (event.key === 'Tab') {
            closeMenu();
        }
    });
    document.addEventListener('mousedown', (event) => {
        if (!els.menu.hidden && !els.menu.contains(event.target)) closeMenu();
    });
    window.addEventListener('blur', closeMenu);
    window.addEventListener('resize', closeMenu);

    // ------------------------------------------------------------------ confirm and write

    let move = null;   // { issues, route, checks, phase: 'checking'|'ready'|'running'|'done', results }

    function startMove(issues, route) {
        if (!issues.length || !route) return;
        move = { issues, route, checks: null, phase: 'checking', results: null, resolution: '' };
        renderMove();
        window.bootstrap?.Modal.getOrCreateInstance(els.modal).show();
        request(config.checkUrl, payload()).then((checks) => {
            if (!move) return;
            move.checks = new Map((checks || []).map((c) => [c.key, c]));
            move.phase = 'ready';
            renderMove();
        }).catch((error) => {
            if (!move) return;
            move.checks = new Map(move.issues.map((i) => [i.key, { key: i.key, ok: false, message: error?.message || text['Move.CheckFailed'] }]));
            move.phase = 'ready';
            renderMove();
        });
    }

    function payload(onlyOk) {
        const issues = onlyOk ? move.issues.filter((i) => move.checks?.get(i.key)?.ok) : move.issues;
        return {
            items: issues.map((i) => ({ key: i.key, from: i.statusId, steps: move.route.steps })),
            resolutionId: move.resolution || null
        };
    }

    function needsResolution() {
        if (!move?.checks) return { show: false, required: false };
        const checks = Array.from(move.checks.values()).filter((c) => c.ok);
        const required = checks.some((c) => c.needsResolution);
        // Later steps of a longer path are checked only when taken: offer a resolution when one ends in "done".
        const laterDone = move.route.steps.slice(1).some((s) => statusOf(s.to).category === 'done');
        return { show: required || laterDone || checks.some((c) => c.offersResolution), required };
    }

    function renderMove() {
        if (!move) return;
        const route = move.route;
        const path = [move.issues[0].status].concat(route.steps.map((s) => statusOf(s.to).name || s.to));
        const tone = (category) => ({ new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[category] || 'is-neutral');
        const pill = (name, category) => `<span class="tbx-pill ${tone(category)}">${esc(name)}</span>`;
        let html = '';
        if (route.steps.length > 1) {
            // Not one step away: say so before anything is written, and ask to go on.
            const workflow = workflowOf(move.issues[0]).workflow;
            html += `<div class="wf-move-alert" role="alert">${icon('triangle-alert', 16)}<div><strong>${esc(fmt(text['Move.MultiTitle'], route.to.name, move.issues[0].status))}</strong>`
                + `<p>${esc(fmt(text['Move.MultiWarn'], number(route.steps.length), workflow ? (workflow.displayName || workflow.name) : ''))}</p></div></div>`;
        }
        html += `<p>${esc(fmt(text['Move.Intro'], number(move.issues.length)))}</p>`;
        if (route.steps.length > 1) {
            html += `<p class="wf-label">${esc(text['Move.Path'])}</p><ol class="wf-move-path">`
                + path.map((name, i) => `<li>${pill(name, i === 0 ? move.issues[0].statusCategory : statusOf(route.steps[i - 1].to).category)}${i > 0 ? `<span class="wf-muted">${esc(route.steps[i - 1].name || '')}</span>` : ''}</li>`).join('')
                + '</ol>';
        }
        html += '<ul class="wf-move-issues">' + move.issues.map((issue) => {
            const check = move.checks?.get(issue.key);
            const result = move.results?.find((r) => r.key === issue.key);
            let note = '';
            if (result) {
                note = result.ok
                    ? `<span class="wf-move-ok">${icon('check', 14)}${esc(text['Move.ResultOk'])}</span>`
                    : `<span class="wf-move-bad">${icon('triangle-alert', 14)}${esc((result.stepsDone ? fmt(text['Move.ResultSteps'], result.stepsDone, result.stepsTotal) + ' ' : '') + (result.message || text['Move.Failed']))}</span>`;
            } else if (move.phase === 'checking' || !check) {
                note = `<span class="wf-muted">${esc(text['Move.Checking'])}</span>`;
            } else if (!check.ok) {
                note = `<span class="wf-move-bad">${icon('triangle-alert', 14)}${esc(check.message || text['Move.CheckFailed'])}</span>`;
            }
            return `<li><span class="wf-key">${esc(issue.key)}</span><span class="wf-move-summary">${esc(issue.summary)}</span>`
                + `<span class="wf-move-change">${pill(issue.status, issue.statusCategory)}${icon('chevron-right', 14)}${pill(route.to.name, route.to.category)}</span>${note}</li>`;
        }).join('') + '</ul>';

        const wouldExceed = move.phase !== 'done' ? limitWarning() : '';
        if (wouldExceed) html += `<p class="wf-move-warn">${icon('triangle-alert', 14)}${esc(wouldExceed)}</p>`;

        const resolution = needsResolution();
        if (resolution.show && move.phase !== 'done') {
            const resolutions = catalog.items(catalog.state, 'resolutions');
            html += '<div class="tbx-field wf-move-resolution">'
                + `<label class="tbx-field-label" for="wf-move-resolution">${esc(text['Move.Resolution'])}</label>`
                + `<select class="form-select" id="wf-move-resolution" data-wf-move-resolution${move.phase === 'running' ? ' disabled' : ''}>`
                + `<option value="">${esc(resolution.required ? text['Move.ResolutionNeeded'] : text['Move.ResolutionOptional'])}</option>`
                + resolutions.map((r) => `<option value="${esc(r.id)}"${r.id === move.resolution ? ' selected' : ''}>${esc(r.name)}</option>`).join('')
                + '</select></div>';
        }
        if (move.phase === 'done') {
            const ok = move.results.filter((r) => r.ok).length;
            html += `<p class="wf-move-summary-line" role="status">${esc(ok === move.results.length ? text['Move.Done'] : fmt(text['Move.Partial'], number(ok), number(move.results.length)))}</p>`;
        }
        unwidget(els.moveBody);
        els.moveBody.innerHTML = html;
        const resolutionSelect = els.moveBody.querySelector('[data-wf-move-resolution]:not(:disabled)');
        if (resolutionSelect) {
            combo(resolutionSelect,
                catalog.items(catalog.state, 'resolutions').map((r) => ({ text: r.name, value: String(r.id) })),
                resolution.required ? text['Move.ResolutionNeeded'] : text['Move.ResolutionOptional'],
                (value) => {
                    if (!move || move.resolution === value) return;
                    move.resolution = value;
                    // Drawn again after Kendo has finished its own change.
                    window.setTimeout(renderMove, 0);
                });
        }

        const okCount = move.checks ? Array.from(move.checks.values()).filter((c) => c.ok).length : 0;
        if (move.phase === 'done') {
            els.moveOk.textContent = text['Move.Close'];
            els.moveOk.disabled = false;
        } else {
            els.moveOk.textContent = move.phase === 'running' ? text['Move.Running']
                : route.steps.length > 1 ? fmt(text['Move.ConfirmMulti'], number(route.steps.length))
                    : okCount === 1 && move.issues.length === 1 ? text['Move.ConfirmOne'] : fmt(text['Move.Confirm'], number(okCount));
            els.moveOk.disabled = move.phase !== 'ready' || !okCount || (resolution.required && !move.resolution);
        }
        if (move.phase === 'ready' && !okCount) {
            els.moveBody.insertAdjacentHTML('beforeend', `<p class="wf-move-bad">${esc(text['Move.NoneOk'])}</p>`);
        }
        focusMove();
    }

    // A Kanban limit the move would go over (a warning only: Jira has no such limit).
    function limitWarning() {
        const workflow = workflowOf(move.issues[0]).workflow;
        const limit = workflow ? limitOf(workflow.name, move.route.to.id) : 0;
        if (!limit || state.active?.workflow?.name !== workflow.name) return '';
        const after = issuesOf(state.active).filter((x) => workflowOf(x).workflow?.name === workflow.name && wfStatus(x) === move.route.to.id).length
            + move.issues.filter((x) => wfStatus(x) !== move.route.to.id).length;
        return after > limit ? fmt(text['Kanban.LimitWillExceed'], move.route.to.name, number(after), number(limit)) : '';
    }

    // Keys stay in the dialog (Esc closes it, Enter confirms): focus the next useful control.
    function focusMove() {
        if (!move || !els.modal.classList.contains('show')) return;
        const active = document.activeElement;
        if (els.modal.contains(active) && active !== els.modal && !(active === els.moveOk && els.moveOk.disabled)) return;
        const select = els.moveBody.querySelector('[data-wf-move-resolution]:not(:disabled)');
        const field = select && ($ ? $(select).data('kendoComboBox')?.input?.[0] : null) || select;
        // An unchosen resolution first; once it is chosen, the confirm button.
        const target = (field && !move.resolution ? field : null)
            || (!els.moveOk.disabled ? els.moveOk : field || els.modal.querySelector('[data-wf-move-cancel]'));
        target?.focus();
    }

    els.modal.addEventListener('shown.bs.modal', focusMove);


    els.moveForm.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!move) return;
        if (move.phase === 'done') {
            window.bootstrap?.Modal.getInstance(els.modal)?.hide();
            return;
        }
        if (els.moveOk.disabled) return;
        move.phase = 'running';
        renderMove();
        try {
            move.results = await request(config.transitionUrl, payload(true));
        } catch (error) {
            move.results = payload(true).items.map((i) => ({ key: i.key, ok: false, message: error?.message || text['Move.Failed'] }));
        }
        // Issues not sent (the check refused them) keep their check message.
        move.issues.filter((i) => !move.results.some((r) => r.key === i.key)).forEach((i) => {
            move.results.push({ key: i.key, ok: false, message: move.checks?.get(i.key)?.message || text['Move.CheckFailed'] });
        });
        move.phase = 'done';
        applyResults(move.results);
        renderMove();
        els.moveOk.focus();
    });

    els.modal.addEventListener('hidden.bs.modal', () => {
        move = null;
        els.moveBody.innerHTML = '';
    });

    // The rows as Jira has them now replace the old ones in every tab read; counts are read again.
    function applyResults(results) {
        const fresh = new Map(results.filter((r) => r.issue).map((r) => [r.key, r.issue]));
        if (!fresh.size) return;
        state.data.forEach((entry) => {
            if (entry.status !== 'ready') return;
            entry.issues = entry.issues.map((issue) => fresh.get(issue.key) || issue);
        });
        fresh.forEach((issue, key) => {
            state.live.delete(key);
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
            + `<span class="wf-key">${esc(issue.key)}</span>`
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
            els.drawerTitle.textContent = issue.key;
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
        if (event.target.closest('[data-wf-bulk-clear]')) {
            state.checked.clear();
            renderBulk();
            renderList();
            renderBoard();
            return;
        }
        if (event.target.closest('[data-wf-bulk-go]')) {
            const issues = checkedIssues();
            const routes = issues.length ? routesFor(issues[0]) : null;
            const value = pickedValue(els.bulk.querySelector('[data-wf-bulk-select]'));
            const route = value === '' ? null : routes?.[Number(value)];
            if (route) startMove(issues, route);
        }
    });

    [els.detail, els.drawerBody].forEach((box) => box.addEventListener('click', async (event) => {
        if (event.target.closest('[data-wf-move-go]')) {
            const issue = selectedIssue();
            const routes = issue ? routesFor(issue) : null;
            const value = pickedValue(box.querySelector('[data-wf-move-select]'));
            const route = value === '' ? null : routes?.[Number(value)];
            if (route) startMove([issue], route);
            return;
        }
        const tab = event.target.closest('[data-wf-detail-tab]');
        if (tab) {
            state.detailTab = tab.dataset.wfDetailTab;
            renderDetail();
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

    // Plain http has no clipboard API: a hidden text box and the copy command do the same.
    async function copyText(value) {
        try {
            await navigator.clipboard.writeText(value);
            return true;
        } catch (error) {
            const box = document.createElement('textarea');
            box.value = value;
            box.setAttribute('readonly', '');
            box.style.position = 'fixed';
            box.style.opacity = '0';
            document.body.appendChild(box);
            box.select();
            const done = document.execCommand && document.execCommand('copy');
            box.remove();
            return Boolean(done);
        }
    }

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

    const noMenu = () => els.menu.hidden;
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
