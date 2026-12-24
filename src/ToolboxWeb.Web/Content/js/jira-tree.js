// Project tree screen (/project-tree.html, Views/JiraTree/Index.cshtml).
// - GET /JiraTree/Issues gives a project's epics and issues, and the tree shows; its subtasks follow
//   on their own (GET /JiraTree/Subtasks). Content/js/jira-tree-rules.js puts them together.
// - The tree draws only the rows in sight, so a project with 12,000 issues opens in full at once.
// - The picked branch is read when it is picked (GET /JiraTree/Branch), the people and hours of its
//   table after it (POST /JiraTree/Rows), each once until Reload. Its files and comments are the
//   blocks shared by the Jira screens (Content/js/jira-issue-view.js); it has no tabs, because the
//   parent is one click away.
// - Issue keys here open their branch, not Jira; the small icon beside them opens Jira. The address
//   follows the branch (?project=…&key=…), so Back and a sent link work.
// - New issues go through Content/js/jira-issue-create.js, new subtasks, status changes and logs
//   through the dialogs of the Requests and Workflow screens.
// Nothing reloads on a timer: Reload reads the project again.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-jt-page]');
    const J = window.ToolboxJira;
    const catalog = window.ToolboxJiraCatalog;
    const rules = window.ToolboxJiraTreeRules;
    const requestRules = window.ToolboxJiraRequestRules;
    if (!root || !J || !catalog || !rules || !requestRules || !window.ToolboxJiraIssueView) {
        return;
    }

    const config = J.parseJsonScript('jira-tree-config') || {};
    const text = config.text || {};
    const find = (name) => root.querySelector(`[data-jt-${name}]`);
    const els = {
        project: find('project'), reload: find('reload'), expand: find('expand'), collapse: find('collapse'), hideDone: find('hide-done'), loaded: find('loaded'),
        workspace: find('workspace'), side: find('side'), resizer: find('resizer'), title: find('title'), reading: find('reading'), filter: find('filter'),
        notes: find('notes'), state: find('state'), tree: find('tree'), canvas: find('canvas'), main: find('main'), bar: find('bar'), body: find('body')
    };

    const ROOT = rules.ROOT;
    const ROW = 32;             // px, as .jt-row in jira-tree.css
    const SPARE = 10;           // rows drawn above and below what is in sight
    const EPIC_ROWS = 200;      // an epic with more children than this does not add their hours up
    const SIDE = { min: 280, share: 0.65, start: 0.4 };
    const TYPES = {
        epic: ['zap', 'is-epic'], story: ['bookmark', 'is-story'], task: ['square-check', ''], bug: ['bug', 'is-bug'], 'bug after release': ['bug', 'is-bug'],
        support: ['life-buoy', ''], 'build release': ['package', ''], wbs: ['folder-tree', '']
    };

    const state = {
        prefs: loadPrefs(),
        project: '',
        status: 'none',         // none | loading | ready | error
        error: '',
        today: '',
        issues: [], links: [], subtasks: [],
        subtaskStatus: 'idle',  // idle | loading | ready | error
        truncated: false,
        tree: rules.build('', [], []),
        expanded: new Set(),
        query: '',
        rows: [],
        selected: ROOT,
        cursor: ROOT,           // the row the keyboard is on
        wanted: null,           // { key, push }: the branch to open, which may be a subtask not read yet
        rights: null,           // what can be created in the project (GET /JiraTree/IssueForm)
        branches: new Map(),    // key → { status, value, error }
        info: new Map(),        // key → row of the branch table (POST /JiraTree/Rows)
        infoError: '',
        childLimit: config.maxRows,
        descOpen: false,
        loadedAt: null,
        token: 0                // answers of an older read are dropped
    };

    // ------------------------------------------------------------------ helpers

    const esc = J.escapeHtml;
    const fmt = J.template;
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
    const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
    const notify = (message, tone) => window.Toolbox?.notify?.(message, tone);
    const request = (url, body) => J.request(url, body, config);
    const nodeOf = (key) => state.tree.byKey.get(key) || null;
    const selectedNode = () => nodeOf(state.selected) || state.tree.root;
    const projectInfo = (key) => catalog.items(catalog.state, 'projects').find((p) => p.key === key) || null;
    const lower = (value) => String(value || '').trim().toLowerCase();
    const tone = (category) => ({ new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[category] || 'is-neutral');
    const pill = (status, category) => `<span class="tbx-pill ${tone(category)}">${esc(status)}</span>`;
    const narrow = window.matchMedia('(max-width: 899.98px)');

    function typeIcon(issue) {
        const [name, look] = !issue ? ['folder-open', 'is-epic'] : issue.subtask ? ['corner-down-right', ''] : TYPES[lower(issue.type)] || ['file-text', ''];
        const label = issue ? issue.type : text.Project;
        return `<span class="jt-type ${look}" title="${esc(label)}">${icon(name, 13)}<span class="visually-hidden">${esc(label)}</span></span>`;
    }

    const hrefOf = (key) => {
        const query = new URLSearchParams({ project: key ? rules.projectOf(key) : state.project });
        if (key) query.set('key', key);
        return config.pageUrl + '?' + query.toString();
    };

    /** An issue key that opens its branch here, with a small link to Jira. */
    const keyLink = (key) => `<span class="jt-keys"><a class="wf-key" href="${esc(hrefOf(key))}" data-jt-open="${esc(key)}">${esc(key)}</a>${jiraLink(key)}</span>`;
    const jiraLink = (key) => `<a class="jt-jira" href="${esc(J.browseUrl(config.browseBase, key))}" target="_blank" rel="noopener noreferrer" aria-label="${esc(text.OpenInJira + ' ' + key)}" title="${esc(text.OpenInJira)}">${icon('external-link', 12)}</a>`;

    function loadPrefs() {
        const prefs = { last: '', pins: {}, width: 0, hideDone: false };
        try {
            const saved = JSON.parse(window.localStorage.getItem(config.storageKey) || 'null') || {};
            if (typeof saved.last === 'string') prefs.last = saved.last;
            if (saved.pins && typeof saved.pins === 'object') prefs.pins = saved.pins;
            if (Number.isFinite(saved.width)) prefs.width = saved.width;
            prefs.hideDone = saved.hideDone === true;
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

    // ------------------------------------------------------------------ dialogs shared with the other Jira screens

    const mover = window.ToolboxJiraMove.create({
        noTree: true,
        onDone: applyResults,
        onLive(key) {
            if (key === state.selected) renderDetail();
            if (menu?.key === key && mover.menuOpen()) openMenu(nodeOf(key), menu.x, menu.y, menu.origin);
            newSubtask.onLive(key);
            logTime.onLive(key);
        }
    });

    // The files and comments of the picked branch.
    const view = window.ToolboxJiraIssueView.create({ config, mover });

    const newSubtask = window.ToolboxJiraSubtask.create({
        config, mover,
        onCreated(issues, parentKey) {
            if (issues.some((x) => !x)) reload();
            else added(issues.map(toNode), parentKey);
        }
    });

    const newIssue = window.ToolboxJiraIssueCreate.create({
        config, mover,
        users: () => catalog.items(catalog.state, 'users'),
        onCreated(issue, epicKey) {
            if (issue) added([issue], epicKey);
            else reload();
        }
    });

    const logTime = window.ToolboxJiraWorklog.create({
        config, mover,
        choicesFor: (issues) => requestRules.moveChoices(issues, routesOf),
        onMoveOnly: (choice) => mover.start({ rows: choice.rows, parents: choice.parents, skipped: [] }),
        onLogged(keys, times) {
            Array.from(times.keys()).forEach(forget);
            refreshDetail();
        },
        others: () => [],
        parentsReady: async () => []
    });

    function routesOf(issue) {
        const routes = mover.routesFor(issue);
        if (routes) return routes;
        mover.loadLive(issue);
        return mover.live.get(issue.key)?.status === 'error' ? [] : null;
    }

    // ------------------------------------------------------------------ reading

    const issueUrl = (name, params) => config[name] + '?' + new URLSearchParams(params).toString();

    /** Reads a project and opens the wanted branch, the pinned one, or the project itself. */
    async function openProject(project, { key = '', push = true, keepOpen = false } = {}) {
        const token = ++state.token;
        const before = keepOpen ? { expanded: state.expanded, selected: state.selected } : null;
        Object.assign(state, {
            project, status: 'loading', error: '', issues: [], links: [], subtasks: [], subtaskStatus: 'idle', truncated: false, rights: null,
            tree: rules.build(project, [], []), expanded: new Set([ROOT]), selected: ROOT, cursor: ROOT, wanted: null
        });
        state.branches.clear();
        view.clear();
        state.info.clear();
        mover.live.clear();
        if (!before) state.query = els.filter.value = '';
        state.prefs.last = project;
        savePrefs();
        drawProjects();
        render();

        let data;
        try {
            data = await request(issueUrl('issuesUrl', { project }));
        } catch (error) {
            if (token !== state.token) return;
            state.status = 'error';
            state.error = error?.message || text.LoadFailed;
            render();
            return;
        }
        if (token !== state.token) return;
        Object.assign(state, { status: 'ready', today: data.today, issues: data.issues, links: data.links, truncated: data.truncated, loadedAt: new Date(), subtaskStatus: 'loading' });
        rebuild();
        if (before) state.expanded = before.expanded;
        openStart(before ? before.selected : key, push);
        fitHeight();
        loadRights(token);
        loadSubtasks(token);
    }

    /** The branch to show first. One that is not there yet may be a subtask: looked for again once those are read. */
    function openStart(key, push) {
        const pinned = state.prefs.pins[state.project] || '';
        const start = rules.startAt(state.tree, key, pinned);
        const waits = start.missing && state.subtaskStatus !== 'ready';
        state.wanted = waits ? { key, push } : null;
        select(start.key, { push: push && !waits, replace: !push && !waits, reveal: true });
        if (waits || !start.missing) return;
        if (start.missing === 'wanted') notify(fmt(text.NotInProject, key, state.project), 'warning');
        else notify(fmt(text.PinGone, pinned, state.project), 'warning');
    }

    async function loadSubtasks(token) {
        state.subtaskStatus = 'loading';
        renderSide();
        try {
            const data = await request(issueUrl('subtasksUrl', { project: state.project }));
            if (token !== state.token) return;
            // One made here meanwhile may not be in the search index yet.
            const read = new Set(data.issues.map((x) => x.key));
            state.subtasks = data.issues.concat(state.subtasks.filter((x) => !read.has(x.key)));
            state.truncated = state.truncated || data.truncated;
            state.subtaskStatus = 'ready';
        } catch (error) {
            if (token !== state.token) return;
            state.subtaskStatus = 'error';
        }
        rebuild();
        if (state.wanted && state.subtaskStatus === 'ready') openStart(state.wanted.key, state.wanted.push);
        else {
            state.wanted = null;
            renderTree();
            renderDetail();
            loadBranchRows();
        }
    }

    async function loadRights(token) {
        try {
            const form = await request(issueUrl('issueFormUrl', { project: state.project }));
            if (token !== state.token) return;
            state.rights = { issueTypes: form.types.length, canLinkEpic: form.types.some((x) => x.takesEpic), subtask: form.subtask };
            renderBar();
            renderChildrenHead();
        } catch (error) {
            // The dialog reads it again and says what is wrong.
        }
    }

    const reload = () => (state.project ? openProject(state.project, { keepOpen: true, push: false }) : null);

    function rebuild() {
        state.tree = rules.build(state.project, state.issues.concat(state.subtasks), state.links);
        if (!nodeOf(state.selected)) state.selected = ROOT;
        if (!nodeOf(state.cursor)) state.cursor = state.selected;
    }

    function readBranch(key) {
        const known = state.branches.get(key);
        if (known && known.status !== 'error') return known.promise;
        const token = state.token;
        const entry = { status: 'loading' };
        entry.promise = request(issueUrl('branchUrl', { key })).then((value) => {
            Object.assign(entry, { status: 'ready', value });
            if (token === state.token) state.info.set(key, value.row);
            return value;
        }, (error) => {
            Object.assign(entry, { status: 'error', error: error?.message || text.BranchFailed });
            return null;
        });
        state.branches.set(key, entry);
        entry.promise.then(() => {
            if (token === state.token && state.selected === key && state.branches.get(key) === entry) renderDetail();
        });
        return entry.promise;
    }

    /** What was read of an issue is old: its hours or its status changed. Its parent's hours too. */
    function forget(key) {
        const parent = nodeOf(key)?.parent?.key;
        [key, parent].filter(Boolean).forEach((x) => {
            state.branches.delete(x);
            state.info.delete(x);
        });
    }

    /** People and hours of the children on show; every child of an epic, whose hours are added up. */
    async function loadBranchRows() {
        const node = selectedNode();
        const token = state.token;
        const shown = node.children.slice(0, state.childLimit);
        const all = node.isEpic && node.children.length <= EPIC_ROWS ? node.children : shown;
        const missing = all.map((x) => x.key).filter((key) => !state.info.has(key));
        state.infoError = '';
        for (let i = 0; i < missing.length; i += config.maxRows) {
            const keys = missing.slice(i, i + config.maxRows);
            try {
                const rows = await request(config.rowsUrl, { keys });
                if (token !== state.token) return;
                keys.forEach((key) => state.info.set(key, null));
                rows.forEach((row) => state.info.set(row.issue.key, row));
            } catch (error) {
                if (token !== state.token) return;
                state.infoError = error?.message || text.BranchFailed;
            }
            if (state.selected !== node.key) return;
            renderChildren();
            renderHours();
            if (state.infoError) return;
        }
    }

    // ------------------------------------------------------------------ going to a branch

    /**
     * Shows a branch. push: a new step for Back; replace: the address follows without one.
     * reveal: opens the tree down to it and scrolls there.
     */
    function select(key, { push = true, replace = false, reveal = false, focus = false } = {}) {
        const changed = state.selected !== key;
        state.selected = key;
        state.cursor = key;
        if (changed || !els.body.innerHTML) {
            state.childLimit = config.maxRows;
            state.descOpen = false;
        }
        // Going to a branch from elsewhere also shows what is in it.
        rules.pathTo(state.tree, key).slice(0, reveal ? undefined : -1).forEach((x) => state.expanded.add(x.key));
        // The filter would hide where it is.
        if (reveal && state.query && !rules.rows(state.tree, viewOptions()).some((x) => x.node.key === key)) state.query = els.filter.value = '';
        renderTree();
        if (reveal) scrollTo(key);
        renderDetail();
        els.body.scrollTop = 0;
        if (key) readBranch(key);
        loadBranchRows();
        if (push || replace) address(push);
        if (narrow.matches && changed && push) els.main.scrollIntoView({ block: 'start', behavior: 'instant' });
        if (focus) els.tree.focus({ preventScroll: true });
    }

    function address(push) {
        const url = hrefOf(state.selected);
        if (url === window.location.pathname + window.location.search) return;
        window.history[push ? 'pushState' : 'replaceState']({}, '', url);
        window.Toolbox?.screenFrame?.setUrl?.(url);
    }

    /** Opens the branch of an issue key, in another project's tree when it is not one of this project. */
    function go(key) {
        // The person chose something: what the page was still looking for no longer matters.
        state.wanted = null;
        const project = key ? rules.projectOf(key) : state.project;
        if (project !== state.project) openProject(project, { key });
        else if (nodeOf(key)) select(key, { reveal: true });
        else if (state.subtaskStatus === 'loading') state.wanted = { key, push: true };
        else notify(fmt(text.NotInProject, key, state.project), 'warning');
    }

    window.addEventListener('popstate', () => {
        const query = new URLSearchParams(window.location.search);
        const project = query.get('project') || '';
        const key = query.get('key') || '';
        if (!project) return;
        window.Toolbox?.screenFrame?.setUrl?.(window.location.pathname + window.location.search);
        if (project !== state.project) openProject(project, { key, push: false });
        else if (nodeOf(key)) select(key, { push: false, reveal: true });
    });

    // ------------------------------------------------------------------ pin

    const pinOf = () => state.prefs.pins[state.project] ?? null;

    function togglePin(key) {
        const label = key || state.project;
        if (pinOf() === key) {
            delete state.prefs.pins[state.project];
            notify(fmt(text.Unpinned, label), 'info');
        } else {
            state.prefs.pins[state.project] = key;
            notify(fmt(text.Pinned, label, state.project), 'success');
        }
        savePrefs();
        const inDetail = els.body.contains(document.activeElement);
        renderRows();
        renderDetail();
        if (inDetail) els.body.querySelector('[data-jt-pin]')?.focus();
    }

    // ------------------------------------------------------------------ rendering: toolbar

    function drawProjects() {
        const projects = catalog.items(catalog.state, 'projects');
        const nameOf = (key) => {
            const name = projects.find((p) => p.key === key)?.name;
            return name ? `${key} — ${name}` : key;
        };
        const keys = projects.map((p) => p.key);
        // The open project may not be in the catalog (not synced yet, or opened from a link).
        if (state.project && !keys.includes(state.project)) keys.unshift(state.project);
        const items = keys.map((key) => ({ text: nameOf(key), value: key }));
        const drawn = JSON.stringify([items, state.project]);
        if (els.project.dataset.drawn === drawn) return;
        els.project.dataset.drawn = drawn;
        mover.unwidget(els.project);
        els.project.innerHTML = `<select class="form-select form-select-sm" id="jt-project"><option value=""></option>${items.map((x) => `<option value="${esc(x.value)}">${esc(x.text)}</option>`).join('')}</select>`;
        const select = els.project.querySelector('select');
        select.value = state.project;
        mover.combo(select, items, text.ProjectPlaceholder, (value) => {
            if (value && value !== state.project) openProject(value);
        });
        // Left without a pick, the box says the open project again.
        const box = window.jQuery?.(select).data('kendoComboBox');
        window.ToolboxSelect?.whenLeft(box, () => { if (box.value() !== state.project) box.value(state.project); });
    }

    function renderToolbar() {
        const ready = state.status === 'ready';
        els.reload.disabled = !state.project || state.status === 'loading';
        els.expand.disabled = els.collapse.disabled = els.filter.disabled = !ready;
        els.hideDone.checked = state.prefs.hideDone;
        els.loaded.textContent = ready ? fmt(text.Loaded, state.loadedAt.toLocaleTimeString(window.Toolbox?.format?.locale, { hour: '2-digit', minute: '2-digit' })) : '';
    }

    // ------------------------------------------------------------------ rendering: tree

    const viewOptions = () => ({
        expanded: state.expanded, query: state.query, hideDone: state.prefs.hideDone,
        keep: state.query.trim() ? new Set() : new Set(rules.pathTo(state.tree, state.selected).map((x) => x.key))
    });

    function renderSide() {
        const info = projectInfo(state.project);
        els.title.textContent = state.project ? (info ? `${state.project} · ${info.name}` : state.project) : text.Tree;
        els.reading.hidden = state.subtaskStatus !== 'loading';
        const notes = [];
        if (state.truncated) notes.push(`<p>${icon('triangle-alert', 14)}<span>${esc(fmt(text.Truncated, number(config.maxIssues)))}</span></p>`);
        if (state.subtaskStatus === 'error') {
            notes.push(`<p>${icon('triangle-alert', 14)}<span>${esc(text.SubtasksFailed)} <button type="button" class="btn btn-link btn-sm" data-jt-subtasks>${esc(text.Retry)}</button></span></p>`);
        }
        els.notes.innerHTML = notes.join('');
    }

    const skeleton = (rows) => `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">${'<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>'.repeat(rows)}</div>`;
    const empty = (message, glyph) => `<div class="tbx-empty" role="status"><span class="tbx-empty-icon">${icon(glyph, 20)}</span><p class="tbx-empty-text">${esc(message)}</p></div>`;
    const failed = (message, action) => `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<div><p class="mb-2">${esc(message)}</p>`
        + `<button type="button" class="btn btn-outline-secondary btn-sm" data-jt-${action}>${icon('refresh-cw')}${esc(text.Retry)}</button></div></div>`;

    function renderTree() {
        renderSide();
        const ready = state.status === 'ready';
        state.rows = ready ? rules.rows(state.tree, viewOptions()) : [];
        // Only the project's own row is left when nothing matches.
        const none = ready && state.query.trim() && state.rows.length <= 1;
        els.state.innerHTML = state.status === 'loading' ? skeleton(8) : state.status === 'error' ? failed(state.error, 'retry')
            : none ? empty(state.subtaskStatus === 'loading' ? text.FilterReading : text.FilterNone, 'search') : '';
        els.tree.hidden = !ready || none;
        els.canvas.style.height = state.rows.length * ROW + 'px';
        if (!state.rows.some((x) => x.node.key === state.cursor)) state.cursor = state.rows[0]?.node.key ?? ROOT;
        renderRows();
    }

    const rowId = (key) => 'jt-row-' + (key || 'project');

    function rowHtml(row, index) {
        const { node } = row;
        const { issue } = node;
        const pinned = pinOf() === node.key;
        const marked = (value) => (state.query.trim() ? rules.marks(value, state.query).map((x) => (x.mark ? `<mark>${esc(x.text)}</mark>` : esc(x.text))).join('') : esc(value));
        const title = issue ? issue.summary : projectInfo(state.project)?.name || text.Project;
        const pin = text[pinned ? 'Unpin' : 'Pin'];
        return `<div role="treeitem" id="${esc(rowId(node.key))}" class="jt-row${node.key === state.selected ? ' is-selected' : ''}${node.key === state.cursor ? ' is-cursor' : ''}"`
            + ` aria-level="${row.level}" aria-posinset="${row.position}" aria-setsize="${row.size}" aria-selected="${node.key === state.selected}"${row.hasChildren ? ` aria-expanded="${row.open}"` : ''}`
            + ` data-jt-row="${esc(node.key)}" style="top:${index * ROW}px;--jt-level:${row.level - 1}">`
            + (row.hasChildren ? `<span class="jt-toggle" data-jt-toggle>${icon(row.open ? 'chevron-down' : 'chevron-right', 14)}</span>` : '<span class="jt-toggle"></span>')
            + typeIcon(issue)
            + `<span class="jt-row-key">${marked(node.key || state.project)}</span><span class="jt-row-title" title="${esc(title)}">${issue ? marked(title) : esc(title)}</span>`
            + `<button type="button" class="jt-pin${pinned ? ' is-on' : ''}" tabindex="-1" data-jt-pin="${esc(node.key)}" aria-pressed="${pinned}" aria-label="${esc(pin)}" title="${esc(pin)}">${icon('pin', 14)}</button></div>`;
    }

    /** The rows in sight, with a few more on both sides. */
    function renderRows() {
        const first = Math.max(0, Math.floor(els.tree.scrollTop / ROW) - SPARE);
        const last = Math.min(state.rows.length, Math.ceil((els.tree.scrollTop + els.tree.clientHeight) / ROW) + SPARE);
        els.canvas.innerHTML = state.rows.slice(first, last).map((row, i) => rowHtml(row, first + i)).join('');
        els.tree.setAttribute('aria-activedescendant', rowId(state.cursor));
    }

    function scrollTo(key) {
        const at = state.rows.findIndex((x) => x.node.key === key);
        if (at < 0) return;
        const top = at * ROW;
        const { scrollTop, clientHeight } = els.tree;
        if (top < scrollTop) els.tree.scrollTop = top;
        else if (top + ROW > scrollTop + clientHeight) els.tree.scrollTop = Math.max(0, top - Math.max(0, clientHeight - ROW) / 2);
        renderRows();
    }

    function toggle(key, open) {
        const on = open ?? !state.expanded.has(key);
        if (on) state.expanded.add(key);
        else state.expanded.delete(key);
        renderTree();
    }

    // ------------------------------------------------------------------ rendering: detail

    const field = (label, value) => `<div class="wf-field"><dt>${esc(label)}</dt><dd>${value}</dd></div>`;

    function renderBar() {
        if (state.status !== 'ready') {
            els.bar.innerHTML = '';
            return;
        }
        const node = selectedNode();
        const can = rules.creation(node, state.rights);
        const path = rules.pathTo(state.tree, node.key);
        const crumbs = path.map((x, i) => (i === path.length - 1
            ? `<span aria-current="true">${esc(x.key || state.project)}</span>`
            : `<a class="wf-key" href="${esc(hrefOf(x.key))}" data-jt-open="${esc(x.key)}" title="${esc(x.issue ? x.issue.summary : '')}">${esc(x.key || state.project)}</a>`)).join(icon('chevron-right', 12));
        const label = node.issue ? node.issue.type : '';
        const blocked = [can.issue, can.subtask].find((x) => x === 'noRight' || x === 'noEpicField');
        const hint = blocked ? fmt(text['Why.' + blocked], state.project)
            : fmt(text[!node.issue ? 'Hint.project' : node.isEpic ? 'Hint.epic' : node.issue.subtask ? 'Hint.subtask' : 'Hint.issue'], label, node.key);
        // One main button: what is made at this level most.
        const button = (kind, glyph, why) => {
            const main = kind === (can.issue ? 'subtask' : 'issue');
            return `<button type="button" class="btn ${main && !why ? 'btn-primary' : 'btn-outline-secondary'} btn-sm" data-jt-new="${kind}"${why ? ' disabled' : ''} aria-describedby="jt-hint" title="${esc(why ? fmt(text['Why.' + why], state.project) : '')}">${icon(why ? 'lock' : glyph, 14)}${esc(text['New.' + kind])}</button>`;
        };
        els.bar.innerHTML = `<div class="jt-bar-row"><span class="jt-lock">${icon('lock', 12)}${esc(fmt(text.Locked, state.project))}</span>`
            + `<nav class="wf-crumbs" aria-label="${esc(text.Crumbs)}">${crumbs}</nav>`
            + `<span class="jt-new">${button('issue', 'plus', can.issue)}${button('subtask', 'corner-down-right', can.subtask)}</span></div>`
            + `<p class="jt-hint" id="jt-hint">${esc(hint)}</p>`;
    }

    function renderDetail() {
        const back = view.hold();
        renderToolbar();
        renderBar();
        mover.unwidget(els.body);
        if (state.status !== 'ready') {
            els.body.innerHTML = state.status === 'loading' ? skeleton(4) : state.status === 'error' ? '' : empty(text.PickProject, 'list-tree');
            return;
        }
        const node = selectedNode();
        els.body.innerHTML = node.issue ? issueHtml(node) : projectHtml(node);
        const branch = state.branches.get(node.key);
        if (branch?.status === 'ready') {
            mover.bindBlock(els.body, branch.value.row.issue, (route) => startMove(branch.value.row.issue, { name: route.to.name, category: route.to.category, rows: [{ issue: branch.value.row.issue, route }], skipped: [] }));
            clipDescription();
            view.showParts(els.body, { files: els.body.querySelector('[data-jt-files]'), comments: els.body.querySelector('[data-jt-comments]') }, node.key);
            back();
        }
        renderHours();
        renderChildren();
    }

    /** Status or hours changed under the page: the picked branch is read again, the rest when it is opened. */
    function refreshDetail() {
        renderDetail();
        if (state.selected) readBranch(state.selected);
        loadBranchRows();
    }

    function headHtml(node, title, status) {
        const up = node.parent;
        const pinned = pinOf() === node.key;
        const key = node.key || state.project;
        return '<div class="jt-head"><div class="jt-head-top">'
            + `<span class="jt-head-id">${typeIcon(node.issue)}<span class="jt-head-type">${esc(node.issue ? node.issue.type : text.Project)}</span><strong>${esc(key)}</strong>${status}</span>`
            + '<span class="jt-head-actions">'
            + (up ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-jt-open="${esc(up.key)}">${icon('arrow-up', 14)}${esc(fmt(text.Up, up.key || state.project))}</button>` : '')
            + `<button type="button" class="btn btn-outline-secondary btn-sm${pinned ? ' is-pinned' : ''}" data-jt-pin="${esc(node.key)}" aria-pressed="${pinned}">${icon('pin', 14)}${esc(text[pinned ? 'PinnedShort' : 'PinShort'])}</button>`
            + (node.issue?.subtask ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-jt-log>${icon('clock', 14)}${esc(text['Log.Button'])}</button>` : '')
            + `<button type="button" class="wf-icon-link" data-jt-copy="${esc(key)}" aria-label="${esc(text.CopyKey + ' ' + key)}" title="${esc(text.CopyKey)}">${icon('copy', 14)}</button>`
            + `<a class="wf-open-jira" href="${esc(J.browseUrl(config.browseBase, key))}" target="_blank" rel="noopener noreferrer">${esc(text.OpenInJira)}${icon('external-link', 14)}</a>`
            + `</span></div><h2 class="wf-detail-title">${esc(title)}</h2></div>`;
    }

    const progressLine = (node) => {
        const { done, total } = rules.progress(state.tree, node.key);
        return total ? `<div class="jt-progress"><p>${esc(fmt(text.DoneOf, number(done), number(total)))}</p>${bar(done / total)}</div>` : '';
    };

    const bar = (share, over) => `<div class="jt-meter${over ? ' is-over' : ''}" aria-hidden="true"><span style="width:${Math.round(Math.min(1, share) * 100)}%"></span></div>`;

    function projectHtml(node) {
        const info = projectInfo(state.project);
        return headHtml(node, info?.name || state.project, '')
            + `<div class="jt-cards"><section class="jt-card"><h3>${esc(text.Details)}</h3><dl class="jt-fields">`
            + field(text['Field.Key'], esc(state.project)) + field(text['Field.Category'], esc(info?.category || '–')) + field(text['Field.Lead'], esc(info?.lead || '–'))
            + `</dl></section><section class="jt-card"><h3>${esc(text.People)}</h3>${progressLine(node)}</section></div>`
            + '<section data-jt-children></section>';
    }

    function noteHtml(node, branch) {
        const notes = [];
        if (node.foreignEpic) notes.push(fmt(esc(text.ForeignEpic), keyLink(node.foreignEpic)));
        if (node.lost && state.subtaskStatus !== 'loading') notes.push(fmt(esc(text.LostParent), keyLink(branch?.row.issue.parent || node.issue.parent)));
        return notes.map((x) => `<p class="wf-note">${icon('info', 14)}<span>${x}</span></p>`).join('');
    }

    function issueHtml(node) {
        const { issue } = node;
        const entry = state.branches.get(node.key);
        const branch = entry?.status === 'ready' ? entry.value : null;
        const head = headHtml(node, issue.summary, pill(issue.status, issue.category)) + noteHtml(node, branch);
        if (entry?.status === 'error') return head + failed(entry.error, 'branch') + '<section data-jt-children></section>';
        if (!branch) return head + skeleton(3) + '<section data-jt-children></section>';
        const full = branch.row.issue;
        const due = full.dueDate ? `${esc(J.displayDate(full.dueDate))}${full.daysLate > 0 ? ` <span class="wf-late">(${esc(fmt(text.Late, number(full.daysLate)))})</span>` : ''}` : esc(text.NoDue);
        const description = window.ToolboxJiraIssueView.clean(branch.descriptionHtml, config.browseBase);
        return head + mover.block(full)
            + `<div class="jt-cards"><section class="jt-card"><h3>${esc(text.Details)}</h3><dl class="jt-fields">`
            + field(text['Field.Type'], esc(full.issueType)) + field(text['Field.Status'], pill(full.status, full.statusCategory))
            + field(text['Field.Priority'], `<span class="wf-prio ${J.priorityTone(full.priority)}">${esc(full.priority || '–')}</span>`) + field(text['Field.Due'], due)
            + `</dl></section><section class="jt-card"><h3>${esc(text.People)}</h3><dl class="jt-fields">`
            + field(text['Field.Assignee'], esc(full.assignee || text.Unassigned)) + field(text['Field.Creator'], esc(branch.creator || '–'))
            + (full.reporter && full.reporter !== branch.creator ? field(text['Field.Reporter'], esc(full.reporter)) : '') + field(text['Field.Updated'], esc(J.wallDateTime(full.updated)))
            + `</dl><div data-jt-hours></div>${node.isEpic ? progressLine(node) : ''}</section></div>`
            + `<section class="jt-block" data-iv-of="${esc(node.key)}"><h3>${esc(text.Description)}</h3>`
            + (description.trim() ? `<div class="wf-rich jt-description${state.descOpen ? '' : ' is-clipped'}" id="jt-description">${description}</div>`
                + `<button type="button" class="btn btn-link btn-sm jt-more" data-jt-more aria-controls="jt-description" aria-expanded="${state.descOpen}" hidden>${esc(text[state.descOpen ? 'Less' : 'More'])}</button>`
                : `<p class="wf-muted">${esc(text.NoDescription)}</p>`)
            + `</section><div class="jt-block" data-jt-files></div><section data-jt-children></section>${linksHtml(branch.links)}<div class="jt-block" data-jt-comments></div>`;
    }

    /** "More" shows only when the text is really cut. */
    function clipDescription() {
        const box = els.body.querySelector('.jt-description');
        const more = els.body.querySelector('[data-jt-more]');
        if (box && more) more.hidden = !state.descOpen && box.scrollHeight <= box.clientHeight + 4;
    }

    function renderHours() {
        const box = els.body.querySelector('[data-jt-hours]');
        const node = selectedNode();
        const own = state.branches.get(node.key)?.value?.row;
        if (!box || !own) return;
        // Jira adds an issue's subtasks to it, but not an epic's issues.
        const issues = node.isEpic ? node.children.filter((x) => !x.issue.subtask && !x.isEpic) : [];
        const complete = node.children.length <= EPIC_ROWS && issues.every((x) => state.info.has(x.key));
        const rows = [own].concat(complete ? issues.map((x) => state.info.get(x.key)).filter(Boolean) : []);
        const sum = (name) => rows.reduce((total, row) => total + row[name], 0);
        const [estimate, spent, left] = [sum('estimateHours'), sum('spentHours'), sum('leftHours')];
        const whole = Math.max(estimate, spent + left);
        const over = estimate > 0 && spent > estimate;
        const scope = node.isEpic ? text[complete ? 'Hours.epic' : 'Hours.epicOwn'] : node.children.length ? text['Hours.issue'] : '';
        const item = (label, value) => `<div><dt>${esc(label)}</dt><dd>${esc(value)}</dd></div>`;
        box.innerHTML = `<dl class="jt-hours">${item(text['Hours.Estimate'], estimate ? J.displayHours(estimate) : text.NoEstimate)}${item(text['Hours.Spent'], J.displayHours(spent))}${item(text['Hours.Left'], J.displayHours(left))}</dl>`
            + (whole > 0 ? bar(spent / whole, over) : '')
            + (over ? `<p class="wf-late">${esc(fmt(text['Hours.Over'], J.displayHours(spent - estimate)))}</p>` : '')
            + (scope ? `<p class="wf-muted">${esc(scope)}</p>` : '');
    }

    const childTitle = (node) => fmt(text[!node.issue ? 'Children.project' : node.isEpic ? 'Children.epic' : 'Children.issue'], number(node.children.length));

    function childButton(node) {
        const can = rules.creation(node, state.rights);
        const kind = !can.issue ? 'issue' : !can.subtask ? 'subtask' : '';
        return kind ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-jt-new="${kind}">${icon('plus', 14)}${esc(text['Add.' + kind])}</button>` : '';
    }

    function renderChildrenHead() {
        const head = els.body.querySelector('[data-jt-children-head]');
        if (head) head.innerHTML = `<h3>${esc(childTitle(selectedNode()))}</h3>${childButton(selectedNode())}`;
    }

    function renderChildren() {
        const box = els.body.querySelector('[data-jt-children]');
        const node = selectedNode();
        if (!box) return;
        // A subtask has nothing under it.
        if (node.issue?.subtask) {
            box.innerHTML = '';
            return;
        }
        box.className = 'jt-block';
        const shown = node.children.slice(0, state.childLimit);
        const waiting = '<span class="tbx-skeleton jt-cell-wait"></span>';
        const cell = (key, draw) => {
            const row = state.info.get(key);
            return row === undefined ? (state.infoError ? '–' : waiting) : row ? draw(row) : '–';
        };
        const lines = shown.map(({ key, issue, children }) => `<tr><td class="jt-c jt-kind">${typeIcon(issue)}</td><td class="jt-c">${keyLink(key)}</td>`
            + `<td><a class="jt-child-title" href="${esc(hrefOf(key))}" data-jt-open="${esc(key)}">${esc(issue.summary)}</a>${children.length ? ` <span class="wf-muted jt-inside">${esc(fmt(text.Inside, number(children.length)))}</span>` : ''}</td>`
            + `<td class="jt-c">${pill(issue.status, issue.category)}</td><td class="jt-wide">${cell(key, (row) => esc(row.issue.assignee || text.Unassigned))}</td>`
            + `<td class="jt-r jt-wide">${cell(key, (row) => esc(row.estimateHours ? J.displayHours(row.estimateHours) : '–'))}</td></tr>`).join('');
        const rest = node.children.length - shown.length;
        const reading = state.subtaskStatus === 'loading' && !node.children.length;
        box.innerHTML = '<div class="jt-block-head" data-jt-children-head></div>'
            + (shown.length ? `<div class="jt-table-box"><table class="jt-table"><thead><tr><th scope="col" class="jt-kind">${esc(text['Col.Type'])}</th><th scope="col">${esc(text['Col.Key'])}</th><th scope="col">${esc(text['Col.Title'])}</th><th scope="col">${esc(text['Col.Status'])}</th>`
                + `<th scope="col" class="jt-wide">${esc(text['Col.Assignee'])}</th><th scope="col" class="jt-wide">${esc(text['Col.Estimate'])}</th></tr></thead><tbody>${lines}</tbody></table></div>`
                : reading ? skeleton(2) : empty(text[!node.issue ? 'Empty.project' : node.isEpic ? 'Empty.epic' : 'Empty.issue'], 'inbox'))
            + (state.infoError ? `<p class="wf-note">${icon('triangle-alert', 14)}<span>${esc(state.infoError)} <button type="button" class="btn btn-link btn-sm" data-jt-rows>${esc(text.Retry)}</button></span></p>` : '')
            + (rest > 0 ? `<button type="button" class="btn btn-outline-secondary btn-sm jt-next" data-jt-next>${esc(fmt(text.Next, number(Math.min(rest, config.maxRows)), number(rest)))}</button>` : '');
        renderChildrenHead();
    }

    function linksHtml(links) {
        if (!links.length) return '';
        const groups = new Map();
        links.forEach((x) => groups.set(x.relation, (groups.get(x.relation) || []).concat(x)));
        return `<section class="jt-block"><h3>${esc(fmt(text.Links, number(links.length)))}</h3>` + Array.from(groups, ([relation, list]) => `<p class="wf-label">${esc(relation)}</p><ul class="jt-links">`
            + list.map((x) => `<li>${typeIcon({ type: x.type })}${keyLink(x.key)}<span class="jt-link-title">${esc(x.summary)}</span>${pill(x.status, x.category)}</li>`).join('') + '</ul>').join('') + '</section>';
    }

    function render() {
        renderToolbar();
        renderTree();
        renderDetail();
        fitHeight();
    }

    // ------------------------------------------------------------------ writing

    const toNode = (x) => ({
        key: x.key, summary: x.summary, typeId: x.issueTypeId, type: x.issueType, subtask: x.subtask, statusId: x.statusId, status: x.status, category: x.statusCategory, parent: x.parent, epic: ''
    });

    /** New issues join the tree without reading the project again; a single one is shown. */
    function added(nodes, parentKey) {
        if (!nodes.length || rules.projectOf(nodes[0].key) !== state.project) return;
        const keys = new Set(nodes.map((x) => x.key));
        const list = nodes[0].subtask ? 'subtasks' : 'issues';
        state[list] = state[list].filter((x) => !keys.has(x.key)).concat(nodes);
        rebuild();
        state.branches.delete(parentKey);
        state.info.delete(parentKey);
        state.expanded.add(parentKey);
        // Several at once: their branch shows them all.
        select(nodes.length === 1 ? nodes[0].key : parentKey, { reveal: true });
    }

    /** The issue as Jira has it now; the dialogs need more than the tree knows. */
    async function fullIssue(key) {
        const branch = await readBranch(key);
        if (!branch) notify(state.branches.get(key)?.error || text.BranchFailed, 'error');
        return branch?.row.issue || null;
    }

    async function create(kind, node) {
        const can = rules.creation(node, state.rights);
        if (can[kind]) {
            notify(fmt(text['Why.' + can[kind]], state.project), 'info');
            return;
        }
        if (kind === 'issue') {
            newIssue.open({ project: state.project, projectName: projectInfo(state.project)?.name || '', epic: node.issue ? node.key : '', today: state.today });
            return;
        }
        const parent = await fullIssue(node.key);
        // An epic's title says nothing about the subtask; an issue's often is the subtask's.
        if (parent) newSubtask.open({ parent: Object.assign({ isMine: false }, parent), kind: 'add', today: state.today, title: node.isEpic ? '' : undefined });
    }

    async function startLog(node) {
        const issue = node?.issue?.subtask ? await fullIssue(node.key) : null;
        if (issue) logTime.open({ issues: [issue], today: state.today });
    }

    /** Finishing a subtask asks for its hours first, as on the other screens; any other change is confirmed as it is. */
    function startMove(issue, choice) {
        if (issue.subtask && requestRules.asksForLog(choice)) logTime.open({ issues: [issue], today: state.today, choice });
        else mover.start({ rows: choice.rows, skipped: [] });
    }

    function applyResults(results) {
        const fresh = new Map(results.filter((r) => r.issue).map((r) => [r.key, r.issue]));
        const merge = (list) => list.map((old) => (fresh.has(old.key) ? Object.assign({}, old, { status: fresh.get(old.key).status, statusId: fresh.get(old.key).statusId, category: fresh.get(old.key).statusCategory }) : old));
        state.issues = merge(state.issues);
        state.subtasks = merge(state.subtasks);
        results.forEach((r) => forget(r.key));
        if (results.some((r) => (r.ok || r.stepsDone > 0) && !r.issue)) {
            reload();
            return;
        }
        rebuild();
        renderTree();
        refreshDetail();
    }

    // ------------------------------------------------------------------ menu

    let menu = null;    // the last one opened: { key, x, y, origin }

    function openMenu(node, x, y, origin) {
        if (!node) return;
        menu = { key: node.key, x, y, origin };
        const { issue } = node;
        const can = rules.creation(node, state.rights);
        const light = issue && {
            key: issue.key, summary: issue.summary, project: state.project, statusId: issue.statusId, status: issue.status, statusCategory: issue.category,
            issueTypeId: issue.typeId, issueType: issue.type, subtask: issue.subtask, parent: issue.parent
        };
        mover.openMenu({
            key: node.key || state.project, x, y, origin,
            choices: light ? requestRules.moveChoices([light], routesOf)?.map((c) => Object.assign(c, { label: c.name })) ?? null : undefined,
            async onPick(choice) {
                const full = await fullIssue(node.key);
                if (!full) return;
                // It may have moved since the tree was read: its steps are taken from where it is now.
                const now = requestRules.moveChoices([full], routesOf)?.find((c) => c.name === choice.name);
                if (now) startMove(full, now);
                else notify(fmt(text.Moved, full.key, full.status), 'warning');
            },
            extra: [
                can.issue ? null : { label: text['New.issue'] + '…', icon: 'plus', run: () => create('issue', node) },
                can.subtask ? null : { label: text['New.subtask'] + '…', icon: 'corner-down-right', run: () => create('subtask', node) },
                issue?.subtask ? { label: text['Log.Button'] + '…', icon: 'clock', run: () => startLog(node) } : null,
                { label: text[pinOf() === node.key ? 'Unpin' : 'Pin'], icon: 'pin', run: () => togglePin(node.key) }
            ].filter(Boolean)
        });
    }

    function menuAt(key) {
        const row = document.getElementById(rowId(key));
        const box = (row || els.tree).getBoundingClientRect();
        openMenu(nodeOf(key), box.left + 40, Math.min(box.bottom, window.innerHeight - 48), els.tree);
    }

    // ------------------------------------------------------------------ layout

    /** The two columns fill what the window has left; on a phone they stand one under the other. */
    function fitHeight() {
        if (narrow.matches) {
            els.workspace.style.height = '';
        } else {
            const below = (root.querySelector('[data-shortcuts-line]')?.getBoundingClientRect().height || 0) + 24;
            const height = window.innerHeight - els.workspace.getBoundingClientRect().top - window.scrollY - below;
            els.workspace.style.height = Math.max(420, height) + 'px';
            // Whatever the page still has under it: the two columns scroll, not the page.
            const over = document.documentElement.scrollHeight - window.innerHeight;
            if (over > 0) els.workspace.style.height = Math.max(420, height - over) + 'px';
        }
        applyWidth(state.prefs.width);
        renderRows();
    }

    function applyWidth(width) {
        const whole = els.workspace.clientWidth;
        const most = Math.max(SIDE.min, Math.round(whole * SIDE.share));
        const value = Math.min(most, Math.max(SIDE.min, Math.round(width || whole * SIDE.start)));
        els.workspace.style.setProperty('--jt-side', value + 'px');
        els.resizer.setAttribute('aria-valuemin', String(SIDE.min));
        els.resizer.setAttribute('aria-valuemax', String(most));
        els.resizer.setAttribute('aria-valuenow', String(value));
        return value;
    }

    const setWidth = (width) => {
        state.prefs.width = width ? applyWidth(width) : 0;
        if (!width) applyWidth(0);
        savePrefs();
    };

    els.resizer.addEventListener('pointerdown', (event) => {
        if (event.button !== 0) return;
        event.preventDefault();
        els.resizer.focus();
        const startX = event.clientX;
        const startWidth = els.side.getBoundingClientRect().width;
        let width = 0;
        els.resizer.setPointerCapture(event.pointerId);
        els.resizer.classList.add('is-dragging');
        const move = (e) => {
            if (e.clientX !== startX || width) width = applyWidth(startWidth + e.clientX - startX);
        };
        const up = () => {
            els.resizer.removeEventListener('pointermove', move);
            els.resizer.removeEventListener('pointerup', up);
            els.resizer.removeEventListener('pointercancel', up);
            els.resizer.classList.remove('is-dragging');
            if (width) setWidth(width);
        };
        els.resizer.addEventListener('pointermove', move);
        els.resizer.addEventListener('pointerup', up);
        els.resizer.addEventListener('pointercancel', up);
    });
    els.resizer.addEventListener('dblclick', () => setWidth(0));
    els.resizer.addEventListener('keydown', (event) => {
        if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
        event.preventDefault();
        setWidth(els.side.getBoundingClientRect().width + (event.key === 'ArrowRight' ? 24 : -24));
    });
    window.addEventListener('resize', fitHeight);
    // The toolbar can take another line once the project is read.
    if (window.ResizeObserver) new ResizeObserver(fitHeight).observe(root.querySelector('.wf-toolbar'));

    // ------------------------------------------------------------------ events

    let drawing = 0;
    els.tree.addEventListener('scroll', () => {
        if (drawing) return;
        drawing = window.requestAnimationFrame(() => {
            drawing = 0;
            renderRows();
        });
    });

    const keyOfRow = (event) => event.target.closest('[data-jt-row]')?.dataset.jtRow;

    els.tree.addEventListener('click', (event) => {
        const key = keyOfRow(event);
        if (key === undefined) return;
        els.tree.focus({ preventScroll: true });
        if (event.target.closest('[data-jt-pin]')) togglePin(key);
        else if (event.target.closest('[data-jt-toggle]') && nodeOf(key)?.children.length) {
            state.cursor = key;
            toggle(key);
        } else {
            state.wanted = null;
            select(key);
        }
    });
    els.tree.addEventListener('dblclick', (event) => {
        const key = keyOfRow(event);
        if (key !== undefined && !event.target.closest('button, [data-jt-toggle]') && nodeOf(key)?.children.length) toggle(key);
    });
    els.tree.addEventListener('contextmenu', (event) => {
        const key = keyOfRow(event);
        if (key === undefined) return;
        event.preventDefault();
        openMenu(nodeOf(key), event.clientX, event.clientY, els.tree);
    });

    els.tree.addEventListener('keydown', (event) => {
        if (event.ctrlKey || event.metaKey || event.altKey) return;
        const at = state.rows.findIndex((x) => x.node.key === state.cursor);
        const row = state.rows[at];
        if (!row) return;
        const page = Math.max(1, Math.floor(els.tree.clientHeight / ROW) - 1);
        const to = (index) => {
            state.cursor = state.rows[Math.min(state.rows.length - 1, Math.max(0, index))].node.key;
            renderRows();
            scrollTo(state.cursor);
        };
        const actions = {
            ArrowDown: () => to(at + 1), ArrowUp: () => to(at - 1), Home: () => to(0), End: () => to(state.rows.length - 1), PageDown: () => to(at + page), PageUp: () => to(at - page),
            ArrowRight() {
                if (row.hasChildren && !row.open) toggle(row.node.key, true);
                else if (row.open) to(at + 1);
            },
            ArrowLeft() {
                if (row.open && state.expanded.has(row.node.key)) toggle(row.node.key, false);
                else if (row.node.parent) to(state.rows.findIndex((x) => x.node === row.node.parent));
            },
            Enter: () => select(row.node.key), ' ': () => select(row.node.key), ContextMenu: () => menuAt(row.node.key),
            F10: event.shiftKey ? () => menuAt(row.node.key) : null
        };
        const run = actions[event.key];
        if (!run) return;
        event.preventDefault();
        run();
    });

    els.reload.addEventListener('click', reload);
    els.expand.addEventListener('click', () => {
        state.expanded = rules.openable(state.tree);
        renderTree();
        scrollTo(state.cursor);
    });
    els.collapse.addEventListener('click', () => {
        // The project's own row stays open: the first level is what is left.
        state.expanded = new Set([ROOT]);
        renderTree();
        scrollTo(state.cursor);
    });
    els.hideDone.addEventListener('change', () => {
        state.prefs.hideDone = els.hideDone.checked;
        savePrefs();
        renderTree();
        scrollTo(state.selected);
    });

    let typing = 0;
    els.filter.addEventListener('input', () => {
        window.clearTimeout(typing);
        typing = window.setTimeout(() => {
            const was = state.query.trim();
            state.query = els.filter.value;
            renderTree();
            if (state.query.trim()) els.tree.scrollTop = 0;
            else if (was) scrollTo(state.selected);
            renderRows();
        }, 120);
    });
    els.filter.addEventListener('keydown', (event) => {
        if (event.key === 'ArrowDown') {
            event.preventDefault();
            els.tree.focus();
        } else if (event.key === 'Enter') {
            event.preventDefault();
            const hit = state.rows.find((x) => x.hit);
            if (hit) select(hit.node.key, { reveal: true });
        }
    });

    root.addEventListener('click', async (event) => {
        const on = (name) => event.target.closest(`[data-jt-${name}]`);
        const open = on('open');
        if (open) {
            // Ctrl or a middle click opens it in a new tab, as any link.
            if (event.ctrlKey || event.metaKey || event.shiftKey) return;
            event.preventDefault();
            const inMain = els.main.contains(open);
            go(open.dataset.jtOpen);
            // The link is gone with the branch it was in: the keyboard goes on from the new one.
            if (inMain) els.body.focus({ preventScroll: true });
        } else if (on('new')) create(on('new').dataset.jtNew, selectedNode());
        else if (on('retry')) reload();
        else if (on('subtasks')) loadSubtasks(state.token);
        else if (on('branch')) {
            readBranch(state.selected);
            renderDetail();
        } else if (on('rows')) loadBranchRows();
        else if (on('next')) {
            state.childLimit += config.maxRows;
            renderChildren();
            loadBranchRows();
        } else if (on('log')) startLog(selectedNode());
        else if (on('more')) {
            state.descOpen = !state.descOpen;
            const more = on('more');
            els.body.querySelector('.jt-description').classList.toggle('is-clipped', !state.descOpen);
            more.setAttribute('aria-expanded', String(state.descOpen));
            more.textContent = text[state.descOpen ? 'Less' : 'More'];
        } else if (on('copy')) {
            const key = on('copy').dataset.jtCopy;
            if (await J.copyText(key)) notify(fmt(text.Copied, key), 'success');
        } else if (on('pin') && !on('pin').classList.contains('jt-pin')) {
            // Those of the rows are handled by the tree, which has drawn its rows again by now.
            togglePin(on('pin').dataset.jtPin);
        }
    });

    // ------------------------------------------------------------------ keys and Ctrl+K

    const noMenu = () => state.status === 'ready' && !mover.menuOpen();
    const focusFilter = () => {
        els.filter.focus();
        els.filter.select();
    };
    /** What "new" makes here: an issue where one can be, else a subtask. */
    const createHere = () => {
        const can = rules.creation(selectedNode(), state.rights);
        create(can.issue && !can.subtask ? 'subtask' : 'issue', selectedNode());
    };
    const keys = window.Toolbox?.keys;
    if (keys) {
        keys.add({ keys: 'mod+p', label: keys.label('search'), inInputs: true, run: focusFilter });
        keys.add({ keys: '/', hidden: true, label: keys.label('search'), run: focusFilter });
        keys.add({ keys: 'u', label: text['Keys.Up'], when: () => noMenu() && Boolean(selectedNode().parent), run: () => go(selectedNode().parent.key) });
        keys.add({ keys: 'p', label: text['Keys.Pin'], when: noMenu, run: () => togglePin(state.selected) });
        keys.add({ keys: 'n', label: text['Keys.New'], when: noMenu, run: createHere });
        keys.add({ keys: 't', label: text['Keys.Move'], when: () => noMenu() && Boolean(state.selected), run: () => menuAt(state.selected) });
        keys.add({ keys: 'l', label: text['Keys.Log'], when: () => noMenu() && Boolean(selectedNode().issue?.subtask), run: () => startLog(selectedNode()) });
    }

    const palette = window.Toolbox?.palette;
    if (palette) {
        palette.add({ id: 'jt-new', label: text['Cmd.New'], icon: 'plus', keywords: 'tao issue subtask create', run: () => (state.status === 'ready' ? createHere() : notify(text.PickProject, 'info')) });
        palette.add({ id: 'jt-expand', label: text['Cmd.Expand'], icon: 'chevrons-up-down', keywords: 'mo het expand all', run: () => els.expand.click() });
        palette.add({ id: 'jt-collapse', label: text['Cmd.Collapse'], icon: 'chevrons-down-up', keywords: 'thu gon collapse all', run: () => els.collapse.click() });
        palette.add({ id: 'jt-reload', label: text['Cmd.Reload'], icon: 'refresh-cw', keywords: 'tai lai reload refresh cay du an', run: reload });
    }

    // Project names, people and workflows come from the catalogs, which can be synced meanwhile.
    window.addEventListener('toolbox:jira-catalog', () => {
        drawProjects();
        if (state.status !== 'ready') return;
        renderSide();
        renderRows();
        renderDetail();
    });

    // ------------------------------------------------------------------ start

    const query = new URLSearchParams(window.location.search);
    const asked = (query.get('project') || '').toUpperCase();
    const askedKey = (query.get('key') || '').toUpperCase();
    const first = asked || (askedKey ? rules.projectOf(askedKey) : '') || state.prefs.last;
    drawProjects();
    render();
    catalog.ensure().catch(() => null);
    if (first) openProject(first, { key: askedKey, push: false });
})(window, document);
