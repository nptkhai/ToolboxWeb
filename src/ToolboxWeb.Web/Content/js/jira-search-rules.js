// The Issue search page (/search.html): what a search is, how it is written in the address, and the
// searches kept in this browser. Pure functions: no DOM, no requests, so the same file runs in the
// browser (window.ToolboxJiraSearchRules) and in the tests (node --test tests/js/jira-search-rules.test.js).
//
// A search: { mode: 'simple' | 'jql', text, jql, projects, statuses, assignees, reporters, types,
//   subTaskTypes, state: '' | 'open' | 'done', due, dueFrom, dueTo, updatedDays }.
// The server (Services/JiraSearchQuery.cs) turns it into JQL; days like "this week" are worked out
// there, on the day the search runs, so a kept search stays right.
(function (root, factory) {
    'use strict';
    const rules = factory();
    if (typeof module === 'object' && module.exports) module.exports = rules;
    else root.ToolboxJiraSearchRules = rules;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    const ME = 'currentUser()';
    const NOBODY = 'EMPTY';
    const LISTS = ['projects', 'statuses', 'assignees', 'reporters', 'types', 'subTaskTypes'];
    const DUES = ['overdue', 'today', 'week', 'nextweek', 'none', 'range'];
    const UPDATED = [1, 7, 30, 90];
    // Short names in the address.
    const PARAMS = { projects: 'project', statuses: 'status', assignees: 'assignee', reporters: 'reporter', types: 'type', subTaskTypes: 'subtype' };
    const MAX_VALUES = 50;
    const MAX_SAVED = 50;
    const MAX_RECENT = 10;
    const MAX_NAME = 80;

    const isDay = (value) => /^\d{4}-\d{2}-\d{2}$/.test(value || '');
    const text = (value, max) => (typeof value === 'string' ? value.trim().slice(0, max) : '');

    /** A complete search out of whatever was kept, typed in the address or left out. */
    function normalise(value) {
        const from = value && typeof value === 'object' ? value : {};
        const search = { mode: from.mode === 'jql' ? 'jql' : 'simple', text: text(from.text, 500), jql: text(from.jql, 20000) };
        LISTS.forEach((name) => {
            search[name] = Array.isArray(from[name]) ? Array.from(new Set(from[name].filter((x) => typeof x === 'string' && x.trim()).map((x) => x.trim()))).slice(0, MAX_VALUES) : [];
        });
        search.state = from.state === 'open' || from.state === 'done' ? from.state : '';
        search.due = DUES.includes(from.due) ? from.due : '';
        search.dueFrom = search.due === 'range' && isDay(from.dueFrom) ? from.dueFrom : '';
        search.dueTo = search.due === 'range' && isDay(from.dueTo) ? from.dueTo : '';
        if (search.due === 'range' && !search.dueFrom && !search.dueTo) search.due = '';
        search.updatedDays = UPDATED.includes(Number(from.updatedDays)) ? Number(from.updatedDays) : 0;
        return search;
    }

    const empty = () => normalise(null);

    /** How many filters are set; the text and the JQL are none. */
    const filterCount = (search) => LISTS.filter((name) => search[name].length).length + (search.state ? 1 : 0) + (search.due ? 1 : 0) + (search.updatedDays ? 1 : 0);

    /** Nothing to ask Jira. */
    const isEmpty = (search) => (search.mode === 'jql' ? !search.jql : !search.text && !filterCount(search));

    /** What counts for two searches to be the same: the other mode's leftovers do not. */
    function essence(search) {
        if (search.mode === 'jql') return JSON.stringify({ jql: search.jql.replace(/\s+/g, ' ') });
        const { mode, jql, ...rest } = search;
        LISTS.forEach((name) => { rest[name] = rest[name].slice().sort(); });
        return JSON.stringify(rest);
    }
    const same = (a, b) => essence(a) === essence(b);

    // ------------------------------------------------------------------ the address

    /** "?q=…&project=AB&project=CD&due=week"; '' for an empty search. */
    function toQuery(search) {
        if (isEmpty(search)) return '';
        const params = new URLSearchParams();
        if (search.mode === 'jql') params.set('jql', search.jql);
        else {
            if (search.text) params.set('q', search.text);
            LISTS.forEach((name) => search[name].forEach((value) => params.append(PARAMS[name], value)));
            ['state', 'due'].forEach((name) => { if (search[name]) params.set(name, search[name]); });
            if (search.dueFrom) params.set('from', search.dueFrom);
            if (search.dueTo) params.set('to', search.dueTo);
            if (search.updatedDays) params.set('updated', String(search.updatedDays));
        }
        return '?' + params.toString();
    }

    function fromQuery(query) {
        const params = new URLSearchParams(query);
        if (params.get('jql')) return normalise({ mode: 'jql', jql: params.get('jql') });
        const search = { text: params.get('q') || '', state: params.get('state'), due: params.get('due'), dueFrom: params.get('from'), dueTo: params.get('to'), updatedDays: params.get('updated') };
        LISTS.forEach((name) => { search[name] = params.getAll(PARAMS[name]); });
        return normalise(search);
    }

    // ------------------------------------------------------------------ one click

    /** The searches offered without typing. */
    const PRESETS = [
        { id: 'mine', search: { assignees: [ME], state: 'open' } },
        { id: 'overdue', search: { assignees: [ME], due: 'overdue' } },
        { id: 'week', search: { assignees: [ME], state: 'open', due: 'week' } },
        { id: 'reported', search: { reporters: [ME], state: 'open' } },
        { id: 'changed', search: { assignees: [ME], updatedDays: 7 } }
    ].map((preset) => ({ id: preset.id, search: normalise(preset.search) }));

    // ------------------------------------------------------------------ kept in this browser

    /** { saved: [{ id, name, pinned, search }], recent: [search], columns: [id] | null, group } */
    function readKept(value) {
        const from = value && typeof value === 'object' ? value : {};
        const saved = (Array.isArray(from.saved) ? from.saved : []).filter((x) => x && typeof x.id === 'string' && text(x.name, MAX_NAME))
            .map((x) => ({ id: x.id, name: text(x.name, MAX_NAME), pinned: Boolean(x.pinned), search: normalise(x.search) })).filter((x) => !isEmpty(x.search)).slice(0, MAX_SAVED);
        return {
            saved,
            recent: (Array.isArray(from.recent) ? from.recent : []).map(normalise).filter((x) => !isEmpty(x)).slice(0, MAX_RECENT),
            columns: Array.isArray(from.columns) ? from.columns.filter((x) => typeof x === 'string') : null,
            group: typeof from.group === 'string' ? from.group : 'parent'
        };
    }

    /** The newest on top, each search once. */
    const remember = (recent, search) => [normalise(search)].concat(recent.filter((x) => !same(x, search))).slice(0, MAX_RECENT);

    /** Saves a search under a name; the same name (in any case) takes the new search and keeps its pin. */
    function save(saved, name, search, id) {
        const title = text(name, MAX_NAME);
        const old = saved.find((x) => x.name.toLowerCase() === title.toLowerCase());
        if (old) return saved.map((x) => (x === old ? Object.assign({}, x, { name: title, search: normalise(search) }) : x));
        return [{ id, name: title, pinned: false, search: normalise(search) }].concat(saved).slice(0, MAX_SAVED);
    }

    const pin = (saved, id) => saved.map((x) => (x.id === id ? Object.assign({}, x, { pinned: !x.pinned }) : x));
    const remove = (saved, id) => saved.filter((x) => x.id !== id);

    // ------------------------------------------------------------------ the result

    const COLUMNS = ['key', 'summary', 'status', 'type', 'subTaskType', 'priority', 'assignee', 'reporter', 'project', 'parent', 'dueDate', 'estimate', 'logged', 'updated', 'created'];
    const USUAL = ['key', 'summary', 'status', 'assignee', 'dueDate', 'estimate', 'logged'];
    const GROUPS = ['none', 'parent', 'assignee', 'status', 'project'];

    /** Shown columns in their fixed order; the key and the title always show. */
    const columnsOf = (wanted) => COLUMNS.filter((id) => id === 'key' || id === 'summary' || (wanted || USUAL).includes(id));

    /** The chips over the table narrow what was read, without asking Jira again. */
    const REFINE = {
        late: (issue) => issue.daysLate > 0,
        noestimate: (issue) => issue.statusCategory !== 'done' && !(issue.estimateHours > 0),
        mine: (issue, me) => Boolean(me) && String(issue.assigneeName || '').toLowerCase() === me.toLowerCase()
    };
    const refine = (issues, chips, me) => issues.filter((issue) => Array.from(chips).every((chip) => !REFINE[chip] || REFINE[chip](issue, me)));

    /** Typed into the search box, but written as JQL: offer the other mode. */
    const looksLikeJql = (value) => /(^|\s)(project|assignee|reporter|status|statusCategory|issuetype|type|key|parent|due|duedate|updated|created|priority|labels|sprint|text|summary)\s*(!?=|!?~|<=?|>=?|\s(not\s+)?in\s*\(|\sis\s)/i.test(value || '');

    return {
        ME, NOBODY, LISTS, DUES, UPDATED, PRESETS, COLUMNS, GROUPS, REFINE, MAX_NAME, MAX_SAVED,
        normalise, empty, isEmpty, filterCount, same, toQuery, fromQuery, readKept, remember, save, pin, remove, columnsOf, refine, looksLikeJql
    };
});
