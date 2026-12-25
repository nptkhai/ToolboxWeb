// How the Project tree screen (/project-tree.html) builds and shows its tree. Pure functions: no
// DOM, no requests, so the same file runs in the browser (window.ToolboxJiraTreeRules) and in the
// tests (node --test tests/js/jira-tree-rules.test.js). Agreed with the owner on 2026-12-24,
// docs/PROJECT_TREE_PLAN.md.
//
// A node as the server sends it: { key, summary, typeId, type, subtask, statusId, status, category,
// parent, epic }: parent is a subtask's parent, epic its Epic Link; '' when there is none.
(function (root, factory) {
    'use strict';
    const rules = factory();
    if (typeof module === 'object' && module.exports) module.exports = rules;
    else root.ToolboxJiraTreeRules = rules;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    /** The one node that is not an issue: the project itself. */
    const ROOT = '';

    // Offered first when an issue is created; the other types Jira allows follow by name.
    const FIRST_TYPES = ['task', 'story', 'bug'];

    const lower = (value) => String(value || '').trim().toLowerCase();

    /** "Đăng ký học phần" → "dang ky hoc phan": what the filter compares. */
    const plain = (value) => String(value || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[đĐ]/g, 'd').toLowerCase();

    /** "VLUM-900" → "VLUM". */
    function projectOf(key) {
        const dash = String(key || '').lastIndexOf('-');
        return dash > 0 ? key.slice(0, dash) : String(key || '');
    }

    const numberOf = (key) => Number(String(key).slice(String(key).lastIndexOf('-') + 1)) || 0;

    /**
     * Puts every issue under one parent. The parent is, in this order: the issue a subtask belongs
     * to, the Epic Link, the issue it "is child of" (links: [{ parent, child }]); one that was not
     * read (another project's) does not count. Without any the issue is right under the project.
     * issues come in Jira's rank order and keep it; subtasks follow by number.
     * Every issue is in the tree exactly once, whatever the links say: a loop is cut at the issue
     * read first.
     * Returns { project, root, byKey }; a node: { key, issue, parent, children, isEpic, foreignEpic, lost }.
     */
    function build(project, issues, links) {
        const root = { key: ROOT, issue: null, parent: null, children: [], isEpic: false };
        const byKey = new Map([[ROOT, root]]);
        const list = [];
        (issues || []).forEach((issue) => {
            // A page of a search can repeat an issue that moved while it was read.
            if (!issue?.key || byKey.has(issue.key)) return;
            const node = { key: issue.key, issue, parent: null, children: [], isEpic: lower(issue.type) === 'epic', foreignEpic: '', lost: false };
            byKey.set(issue.key, node);
            list.push(node);
        });

        const linked = new Map();
        (links || []).forEach(({ parent, child }) => {
            if (parent && child && parent !== child && byKey.has(parent) && !linked.has(child)) linked.set(child, parent);
        });

        list.forEach((node) => {
            const { issue } = node;
            const own = (key) => (key && key !== node.key && byKey.has(key) ? byKey.get(key) : null);
            if (issue.subtask) {
                node.parent = own(issue.parent) || root;
                node.lost = node.parent === root;
                return;
            }
            if (issue.epic && !byKey.has(issue.epic)) node.foreignEpic = issue.epic;
            node.parent = own(issue.epic) || own(linked.get(node.key)) || root;
        });

        // Cut loops: walk up from each issue; meeting the walk's own path again means a loop.
        const safe = new Set([root]);
        list.forEach((start) => {
            const path = new Set();
            let node = start;
            while (!safe.has(node)) {
                if (path.has(node)) {
                    node.parent = root;
                    break;
                }
                path.add(node);
                node = node.parent;
            }
            path.forEach((x) => safe.add(x));
        });

        list.forEach((node) => { node.parent.children.push(node); });
        byKey.forEach((node) => {
            if (!node.children.some((x) => x.issue.subtask)) return;
            const subtasks = node.children.filter((x) => x.issue.subtask).sort((a, b) => numberOf(a.key) - numberOf(b.key));
            node.children = node.children.filter((x) => !x.issue.subtask).concat(subtasks);
        });
        return { project, root, byKey };
    }

    /** From the project down to the node, both included; [] when it is not in the tree. */
    function pathTo(tree, key) {
        const path = [];
        for (let node = tree.byKey.get(key); node; node = node.parent) path.unshift(node);
        return path;
    }

    const isDone = (node) => node.issue?.category === 'done';

    /**
     * The rows to draw, top to bottom: [{ node, level, open, hasChildren, position, size, hit }].
     * expanded: keys of open nodes. query: matches a key or title; the way down to each match is
     * open whatever expanded says, and what is under a match shows when that match is open there.
     * hideDone: finished issues go, unless something open is under them. keep: keys always shown
     * (the picked branch and the way to it).
     */
    function rows(tree, { expanded, query, hideDone, keep }) {
        const wanted = plain(query).trim();
        const words = wanted.split(/\s+/).filter(Boolean);
        const kept = keep || new Set();
        const hit = (node) => {
            if (!words.length || !node.issue) return false;
            const text = plain(node.key + ' ' + node.issue.summary);
            return words.every((word) => text.includes(word));
        };

        // From the leaves up: does the node stay, and is a match under it? Children always come
        // after their parent in this order, so reading it backwards needs no recursion.
        const order = [tree.root];
        for (let i = 0; i < order.length; i++) order.push(...order[i].children);
        const info = new Map();
        for (let i = order.length - 1; i >= 0; i--) {
            const node = order[i];
            const below = node.children.map((x) => info.get(x));
            const own = hit(node);
            const alive = !hideDone || !isDone(node) || kept.has(node.key) || below.some((x) => x.alive);
            info.set(node, { alive, hit: own && alive, under: below.some((x) => x.hit || x.under) });
        }

        const out = [];
        const walk = [{ node: tree.root, level: 1, position: 1, size: 1, inside: false }];
        while (walk.length) {
            const { node, level, position, size, inside } = walk.pop();
            const own = info.get(node);
            const show = (child) => {
                const x = info.get(child);
                return x.alive && (!words.length || inside || own.hit || x.hit || x.under || kept.has(child.key));
            };
            const children = node.children.filter(show);
            const open = children.length > 0 && (node === tree.root && words.length > 0 || own.under || expanded.has(node.key));
            out.push({ node, level, open, hasChildren: children.length > 0, position, size, hit: own.hit });
            if (!open) continue;
            // Under a node opened only for its matches the rest stays out.
            const all = inside || own.hit;
            for (let i = children.length - 1; i >= 0; i--) {
                walk.push({ node: children[i], level: level + 1, position: i + 1, size: children.length, inside: all });
            }
        }
        return out;
    }

    /** Where the words of the filter are in a text: [{ text, mark }], for drawing. */
    function marks(text, query) {
        const source = String(text || '');
        const words = plain(query).trim().split(/\s+/).filter(Boolean);
        if (!words.length) return [{ text: source, mark: false }];
        // One entry per character, so places in the plain text are places in the source.
        const chars = Array.from(source);
        const flat = chars.map((c) => plain(c));
        const starts = [];
        let joined = '';
        flat.forEach((c, i) => {
            for (let k = 0; k < c.length; k++) starts.push(i);
            joined += c;
        });
        const on = new Array(chars.length).fill(false);
        words.forEach((word) => {
            for (let at = joined.indexOf(word); at >= 0; at = joined.indexOf(word, at + word.length)) {
                for (let k = at; k < at + word.length; k++) on[starts[k]] = true;
            }
        });
        const parts = [];
        chars.forEach((c, i) => {
            const last = parts[parts.length - 1];
            if (last && last.mark === on[i]) last.text += c;
            else parts.push({ text: c, mark: on[i] });
        });
        return parts;
    }

    /** Every key that has something under it. */
    const openable = (tree) => new Set(Array.from(tree.byKey.values()).filter((x) => x.children.length).map((x) => x.key));

    /** The work under a branch: issues, through the epics in it; subtasks count where they hang right on an epic. */
    function progress(tree, key) {
        const start = tree.byKey.get(key);
        let done = 0;
        let total = 0;
        const walk = start ? start.children.slice() : [];
        while (walk.length) {
            const node = walk.pop();
            if (node.isEpic) walk.push(...node.children);
            else {
                total++;
                if (isDone(node)) done++;
            }
        }
        return { done, total };
    }

    /**
     * What can be created under a node, checked on the real Jira on 2026-12-24: issues under the
     * project or an epic, subtasks under any issue, epics included (a quarter of the subtasks hang
     * right on one), nothing under a subtask.
     * rights: what Jira's create screens allow, { issueTypes, canLinkEpic, subtask }, null while not known.
     * Returns { issue, subtask }: '' when it can be created, else why not (the name of a text).
     */
    function creation(node, rights) {
        if (!node.issue) {
            return { issue: rights && !rights.issueTypes ? 'noRight' : '', subtask: 'pickIssue' };
        }
        if (node.issue.subtask) return { issue: 'lastLevel', subtask: 'lastLevel' };
        const subtask = rights && !rights.subtask ? 'noRight' : '';
        if (!node.isEpic) return { issue: 'pickEpic', subtask };
        return { issue: rights && !rights.issueTypes ? 'noRight' : rights && !rights.canLinkEpic ? 'noEpicField' : '', subtask };
    }

    /** Task, Story and Bug first, then the rest by name; an epic is not made here. */
    function issueTypes(types) {
        const place = (type) => {
            const at = FIRST_TYPES.indexOf(lower(type.name));
            return at < 0 ? FIRST_TYPES.length : at;
        };
        return (types || []).filter((x) => lower(x.name) !== 'epic')
            .sort((a, b) => place(a) - place(b) || String(a.name).localeCompare(String(b.name)));
    }

    /** The branch to open: the one in the address, else the pinned one, else the project. missing: which of them is gone. */
    function startAt(tree, wanted, pinned) {
        if (wanted && tree.byKey.has(wanted)) return { key: wanted, missing: '' };
        if (pinned && tree.byKey.has(pinned)) return { key: pinned, missing: wanted ? 'wanted' : '' };
        return { key: ROOT, missing: wanted ? 'wanted' : pinned ? 'pinned' : '' };
    }

    return { ROOT, plain, projectOf, build, pathTo, rows, marks, openable, progress, creation, issueTypes, startAt };
});
