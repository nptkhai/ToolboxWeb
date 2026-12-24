// Jira catalogs in the browser (window.ToolboxJiraCatalog), loaded by Views/Shared/_JiraCatalogScript.
// - load(): the catalogs and settings. The IIS site and the desktop keep them on the server
//   (GET /JiraCatalog/State); the web copy keeps the catalogs in this browser's localStorage
//   (one key per account, checked against the Jira address) and its settings in a cookie.
// - ensure(): load(), and when there is no catalog yet, read them from Jira once (the first,
//   automatic sync). After that, only sync() changes them: Toolkit never reads catalogs on
//   sign-in or on page load by itself.
// - sync(kinds): POST /JiraCatalog/Sync for the chosen catalogs.
// - saveSettings(settings): waiting statuses, the projects of the Versions catalog and the issue
//   types whose issue follows its subtask (syncsParent(issueType) answers for one type).
// - progress(): how far a running Workflow sync is ({ done, total } projects, or null).
// - workflowFor(projectKey, issueType), statusesOf(workflow), stepsFrom(workflow, status): answers
//   over the Workflow catalog, the same as Services/JiraWorkflowLookup.cs on the server. Issue
//   types and statuses by Jira id or name. Steps carry no Jira id: to move an issue, read its
//   steps from Jira at that moment (/rest/api/2/issue/{key}/transitions) and match the name.
// Every change fires the "toolbox:jira-catalog" event on window with the new state. A sync or a
// change of settings is passed to the other pages of this browser open on the same Jira account
// (other screens of the shell, other windows) through a BroadcastChannel; they load it again.
(function (window, document) {
    'use strict';

    const config = readJson('jira-catalog-config');
    if (!config) {
        return;
    }

    const text = config.text || {};
    const FIRST_TRY_KEY = 'toolbox.jiraCatalog.firstTried:' + (config.storageKey || config.baseUrl);
    let current = null;
    let loading = null;

    function readJson(id) {
        try {
            return JSON.parse(document.getElementById(id)?.textContent || 'null');
        } catch (error) {
            return null;
        }
    }

    function notify(message, type) {
        if (message && window.Toolbox?.notify) {
            window.Toolbox.notify(message, type);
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
        if (!response.ok || !result || result.success === false) {
            const error = new Error(result?.message || String(response.status));
            error.requiresLogin = Boolean(result?.requiresLogin);
            throw error;
        }
        return result.data;
    }

    // ------------------------------------------------------------------ browser storage (web copy)

    function readLocal() {
        try {
            const saved = JSON.parse(window.localStorage.getItem(config.storageKey) || 'null');
            return saved && saved.baseUrl === config.baseUrl && saved.catalogs ? saved : null;
        } catch (error) {
            return null;
        }
    }

    function writeLocal(state) {
        try {
            window.localStorage.setItem(config.storageKey, JSON.stringify({
                baseUrl: config.baseUrl,
                catalogs: state.catalogs || {},
                versionProjects: state.settings?.versionProjects || [],
                parentSyncTypes: state.settings?.parentSyncTypes
            }));
            return true;
        } catch (error) {
            notify(text.storageFull, 'warning');
            return false;
        }
    }

    /** Bytes this browser uses for the catalogs (web copy), for the note on the catalog page. */
    function storedBytes() {
        try {
            const raw = window.localStorage.getItem(config.storageKey) || '';
            return new Blob([raw]).size;
        } catch (error) {
            return 0;
        }
    }

    // ------------------------------------------------------------------ state

    function publish(state) {
        current = state;
        window.dispatchEvent(new CustomEvent('toolbox:jira-catalog', { detail: state }));
        return state;
    }

    const channel = 'BroadcastChannel' in window
        ? new window.BroadcastChannel('toolbox.jiraCatalog:' + (config.storageKey || config.baseUrl))
        : null;

    /** Tells the other pages that the catalogs changed (only a signal: each reads its own copy). */
    function announce(state) {
        try {
            channel?.postMessage('changed');
        } catch (error) {
            // A closed channel: the other pages see the change when they load next.
        }
        return state;
    }

    if (channel) {
        channel.onmessage = () => {
            if (current) load(true).catch(() => {});
        };
    }

    function normalise(state) {
        return {
            baseUrl: state?.baseUrl || config.baseUrl,
            storedInBrowser: Boolean(config.storedInBrowser),
            catalogs: state?.catalogs || {},
            settings: {
                waitingStatuses: state?.settings?.waitingStatuses || [],
                versionProjects: state?.settings?.versionProjects || [],
                // Never saved: the defaults. An empty list is a choice too.
                parentSyncTypes: state?.settings?.parentSyncTypes ?? config.defaultParentTypes ?? []
            }
        };
    }

    async function fetchState() {
        const server = normalise(await request(config.stateUrl));
        if (!config.storedInBrowser) {
            return server;
        }

        const local = readLocal();
        server.catalogs = local?.catalogs || {};
        server.settings.versionProjects = local?.versionProjects || [];
        server.settings.parentSyncTypes = local?.parentSyncTypes ?? server.settings.parentSyncTypes;
        return server;
    }

    function load(force) {
        if (current && !force) {
            return Promise.resolve(current);
        }
        if (!loading || force) {
            loading = fetchState().then(publish).finally(() => { loading = null; });
        }
        return loading;
    }

    function isEmpty(state) {
        return !state || Object.keys(state.catalogs || {}).filter((kind) => !state.catalogs[kind]?.error).length === 0;
    }

    /** Items of one catalog (array), or [] when it has not been synced. */
    function items(state, kind) {
        const data = (state || current)?.catalogs?.[kind]?.data;
        return Array.isArray(data) ? data : [];
    }

    function data(state, kind) {
        return (state || current)?.catalogs?.[kind]?.data ?? null;
    }

    async function sync(kinds, options) {
        const settings = options?.settings || current?.settings || {};
        const answer = normalise(await request(config.syncUrl, {
            kinds: kinds,
            versionProjects: settings.versionProjects || [],
            first: Boolean(options?.first)
        }));

        let state = answer;
        if (config.storedInBrowser) {
            // The server only answers with what it read: merge it into what this browser keeps.
            const base = current ? normalise(current) : normalise({ catalogs: readLocal()?.catalogs, settings: Object.assign({}, answer.settings, { parentSyncTypes: readLocal()?.parentSyncTypes }) });
            Object.keys(answer.catalogs).forEach((kind) => {
                const entry = answer.catalogs[kind];
                base.catalogs[kind] = entry.error
                    ? Object.assign({}, base.catalogs[kind] || {}, { error: entry.error })
                    : entry;
            });
            base.settings.waitingStatuses = answer.settings.waitingStatuses;
            state = base;
            const toStore = normalise(state);
            Object.keys(toStore.catalogs).forEach((kind) => {
                if (toStore.catalogs[kind]?.error && !toStore.catalogs[kind].data) delete toStore.catalogs[kind];
            });
            writeLocal(toStore);
        }

        return announce(publish(state));
    }

    async function saveSettings(settings) {
        const saved = await request(config.settingsUrl, settings);
        const state = normalise(current);
        state.settings.waitingStatuses = saved.waitingStatuses || [];
        state.settings.versionProjects = config.storedInBrowser ? (settings.versionProjects || []) : (saved.versionProjects || []);
        state.settings.parentSyncTypes = saved.parentSyncTypes ?? config.defaultParentTypes ?? [];
        if (config.storedInBrowser) {
            writeLocal(state);
        }
        return announce(publish(state));
    }

    /** load(), and the first automatic sync while there are no catalogs (once per browser session). */
    async function ensure() {
        const state = await load();
        if (!isEmpty(state)) {
            return state;
        }

        try {
            if (window.sessionStorage.getItem(FIRST_TRY_KEY)) {
                return state;
            }
            window.sessionStorage.setItem(FIRST_TRY_KEY, '1');
        } catch (error) {
            // No session storage: try anyway.
        }

        notify(text.firstSyncStart, 'info');
        try {
            const synced = await sync(config.firstSync || [], { first: true });
            notify(isEmpty(synced) ? text.firstSyncFailed : text.firstSyncDone, isEmpty(synced) ? 'warning' : 'success');
            return synced;
        } catch (error) {
            notify(text.firstSyncFailed, 'warning');
            return state;
        }
    }

    // ------------------------------------------------------------------ workflows

    function workflowCatalog(state) {
        const value = data(state, 'workflows');
        return value && !Array.isArray(value) ? value : null;
    }

    function statusById(catalog, id) {
        return (catalog?.statuses || []).find((s) => s.id === id) || { id: id, name: id, category: 'undefined' };
    }

    function workflowByName(catalog, name) {
        return (catalog?.workflows || []).find((w) => w.name === name) || null;
    }

    /** The project of an issue key ("VLUM-900" → "VLUM"). */
    function projectOf(issueKey) {
        const key = String(issueKey || '');
        const dash = key.lastIndexOf('-');
        return dash > 0 ? key.slice(0, dash) : key;
    }

    /**
     * The workflow an issue of this project and issue type follows: { workflow, scheme, source }
     * with source "mapped" (the scheme names it), "default" (the scheme's default), "inferred"
     * (the project is not in the catalog but a scheme shared with projects this account cannot
     * see gives this workflow; callers check the issue's status against it) or "unknown".
     */
    function workflowFor(projectKey, issueType, state) {
        const catalog = workflowCatalog(state);
        const projects = catalog?.projects || {};
        const wanted = String(projectKey || '').trim().toUpperCase();
        const schemeId = Object.keys(projects).filter((key) => key.toUpperCase() === wanted).map((key) => projects[key])[0];
        const scheme = (catalog?.schemes || []).find((s) => s.id === schemeId) || null;

        const value = String(issueType ?? '').trim();
        const types = catalog?.issueTypes || [];
        const type = types.find((t) => t.id === value) || types.find((t) => t.name.toLowerCase() === value.toLowerCase());
        const typeId = type ? type.id : (/^\d+$/.test(value) ? value : null);
        const nameIn = (s) => (typeId && s.issueTypes?.[typeId]) || s.defaultWorkflow || null;

        if (!scheme) {
            // A project the account does not administer is missing from the catalog. Jira lists a
            // shared scheme's projects only partly (totalProjects is larger), so the project most
            // likely uses one of those schemes: when all of them agree for this type, use it.
            const all = catalog?.schemes || [];
            let shared = all.filter((s) => (s.totalProjects || 0) > (s.projects || []).length);
            if (!shared.length && all.length === 1) shared = all;
            const names = Array.from(new Set(shared.map(nameIn)));
            const workflow = shared.length && names.length === 1 && names[0] ? workflowByName(catalog, names[0]) : null;
            return workflow
                ? { workflow, scheme: shared.length === 1 ? shared[0] : null, source: 'inferred' }
                : { workflow: null, scheme: null, source: 'unknown' };
        }

        const name = nameIn(scheme);
        if (!name) return { workflow: null, scheme: scheme, source: 'unknown' };
        return { workflow: workflowByName(catalog, name), scheme: scheme, source: typeId && scheme.issueTypes?.[typeId] ? 'mapped' : 'default' };
    }

    function nameOf(workflow) {
        return typeof workflow === 'string' ? workflow : workflow?.name;
    }

    /** The workflow's statuses ({ id, name, category }) in Jira's order. */
    function statusesOf(workflow, state) {
        const catalog = workflowCatalog(state);
        const found = workflowByName(catalog, nameOf(workflow));
        return found ? found.statuses.map((id) => statusById(catalog, id)) : [];
    }

    /** The steps ({ name, to: { id, name, category } }) an issue in this status (id or name) can take. */
    function stepsFrom(workflow, status, state) {
        const catalog = workflowCatalog(state);
        const found = workflowByName(catalog, nameOf(workflow));
        if (!found) return [];
        const value = String(status ?? '').trim();
        const from = found.statuses.includes(value)
            ? value
            : found.statuses.find((id) => statusById(catalog, id).name.toLowerCase() === value.toLowerCase());
        return from
            ? found.transitions.filter((t) => t.from === from).map((t) => ({ name: t.name, to: statusById(catalog, t.to) }))
            : [];
    }

    /** Whether an issue of this type follows its subtask by default (dialogs of jira-move.js and jira-worklog.js). */
    function syncsParent(issueType) {
        const plain = (value) => String(value || '').trim().toLowerCase();
        return (current?.settings?.parentSyncTypes ?? config.defaultParentTypes ?? []).some((x) => plain(x) === plain(issueType));
    }

    async function progress() {
        return config.progressUrl ? request(config.progressUrl) : null;
    }

    window.ToolboxJiraCatalog = {
        config: config,
        load: load,
        ensure: ensure,
        sync: sync,
        saveSettings: saveSettings,
        isEmpty: isEmpty,
        items: items,
        data: data,
        storedBytes: storedBytes,
        progress: progress,
        projectOf: projectOf,
        workflowFor: workflowFor,
        statusesOf: statusesOf,
        stepsFrom: stepsFrom,
        syncsParent: syncsParent,
        get state() { return current; }
    };
})(window, document);
