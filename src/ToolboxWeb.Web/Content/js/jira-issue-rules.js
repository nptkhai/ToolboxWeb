// What the detail of an issue shows on every Jira screen: its tabs, how a file can be viewed, which
// comments are new. Pure functions: no DOM, no requests, so the same file runs in the browser
// (window.ToolboxJiraIssueRules) and in the tests (node --test tests/js/jira-issue-rules.test.js).
// Agreed with the owner on 2026-12-25.
(function (root, factory) {
    'use strict';
    const rules = factory();
    if (typeof module === 'object' && module.exports) module.exports = rules;
    else root.ToolboxJiraIssueRules = rules;
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    /**
     * The tabs of a detail, in order. A subtask has its own text first and its parent's second; an
     * issue without a parent only its own. The workflow is always the last one.
     * extra: tabs only one screen has, such as the history on Requests.
     */
    function tabs(target, extra) {
        return ['own'].concat(target.parent ? ['parent'] : [], extra || [], ['flow']);
    }

    /** The tab to show: the one picked before when this issue has it too, else the first. */
    const tabFor = (picked, shown) => (shown.includes(picked) ? picked : shown[0]);

    // ------------------------------------------------------------------ files

    // The same list as Infrastructure/Jira/JiraFileTypes.cs: what the server sends to be shown.
    const SHOWN = {
        'image/png': 'image', 'image/jpeg': 'image', 'image/gif': 'image', 'image/webp': 'image', 'image/bmp': 'image', 'image/x-ms-bmp': 'image',
        'image/avif': 'image', 'image/svg+xml': 'image', 'application/pdf': 'pdf',
        'video/mp4': 'video', 'video/webm': 'video', 'video/ogg': 'video', 'video/quicktime': 'video',
        'audio/mpeg': 'audio', 'audio/wav': 'audio', 'audio/x-wav': 'audio', 'audio/ogg': 'audio', 'audio/mp4': 'audio'
    };
    const SHOWN_EXTENSIONS = {
        png: 'image', jpg: 'image', jpeg: 'image', jfif: 'image', gif: 'image', webp: 'image', bmp: 'image', avif: 'image', svg: 'image', pdf: 'pdf',
        mp4: 'video', m4v: 'video', webm: 'video', ogv: 'video', mov: 'video', mp3: 'audio', wav: 'audio', ogg: 'audio', m4a: 'audio'
    };
    const SHEETS = ['xlsx', 'xls', 'xlsm', 'xlsb', 'ods'];
    const TEXTS = [
        'txt', 'log', 'sql', 'xml', 'html', 'htm', 'xsl', 'xslt', 'css', 'scss', 'less', 'js', 'mjs', 'cjs', 'jsx', 'ts', 'tsx', 'cs', 'cshtml', 'razor', 'vb', 'java', 'kt',
        'py', 'rb', 'php', 'go', 'rs', 'c', 'h', 'cpp', 'hpp', 'swift', 'lua', 'r', 'sh', 'ps1', 'psm1', 'bat', 'cmd', 'yml', 'yaml', 'ini', 'toml', 'config', 'props', 'targets',
        'csproj', 'sln', 'properties', 'graphql', 'diff', 'patch', 'env', 'editorconfig', 'gitignore', 'eml', 'srt', 'vtt'
    ];

    /** Larger files of these kinds are offered as a download: the browser would hang on them. */
    const LIMITS = { sheet: 15 * 1024 * 1024, word: 15 * 1024 * 1024, csv: 5 * 1024 * 1024, json: 2 * 1024 * 1024, markdown: 2 * 1024 * 1024, text: 2 * 1024 * 1024 };

    function extension(name) {
        const text = String(name || '').toLowerCase();
        const dot = text.lastIndexOf('.');
        return dot >= 0 ? text.slice(dot + 1) : '';
    }

    /** How a file is viewed: image, pdf, video, audio, sheet, word, csv, json, markdown, text, or other (a download only). */
    function kindOf(file) {
        const type = String(file.mimeType || '').split(';')[0].trim().toLowerCase();
        const ext = extension(file.name);
        const unknown = !type || type === 'application/octet-stream';
        const shown = SHOWN[type] || (unknown && SHOWN_EXTENSIONS[ext]);
        if (shown) return shown;
        if (SHEETS.includes(ext)) return 'sheet';
        if (ext === 'docx') return 'word';
        if (ext === 'csv' || ext === 'tsv') return 'csv';
        if (ext === 'json') return 'json';
        if (ext === 'md' || ext === 'markdown') return 'markdown';
        // A name without a known ending: a plain text says so in its type. RTF is text only by name.
        return TEXTS.includes(ext) || (type === 'text/plain' && ext !== 'rtf') ? 'text' : 'other';
    }

    const tooLarge = (file) => file.size > (LIMITS[kindOf(file)] || Infinity);

    /** The id of the file an address of Jira stands for, with whether it is the small picture; null for any other address. */
    function fileAt(url, browseBase) {
        const base = String(browseBase || '').replace(/\/+$/, '');
        const text = String(url || '');
        const path = base && text.toLowerCase().startsWith(base.toLowerCase() + '/') ? text.slice(base.length) : text;
        const found = /^\/secure\/(attachment|thumbnail)\/(\d{1,18})(?:[/?#]|$)/.exec(path);
        return found ? { id: found[2], thumbnail: found[1] === 'thumbnail' } : null;
    }

    // ------------------------------------------------------------------ new comments

    // seen: { since, keys: { issue key → time of the newest comment seen } }. Times are the app's
    // wall clock without an offset ("2026-12-25T01:02:03"), so they compare as texts. Comments older
    // than the first use of this browser (since) are never called new.
    const seenAt = (seen, key) => {
        const own = seen.keys[key] || '';
        return own > seen.since ? own : seen.since;
    };
    const clock = (value) => String(value || '').slice(0, 19);

    /** Written by somebody else after what was seen. */
    const isNew = (comment, at) => !comment.mine && clock(comment.created) > at;

    /** Has the issue of a list row (its mark) a comment nobody here has seen? */
    const hasNew = (mark, seen) => Boolean(mark?.lastOther) && clock(mark.lastOther) > seenAt(seen, mark.key);

    /** seen after the comments of an issue were shown; the same object when nothing changes. */
    function markSeen(seen, key, comments, limit) {
        const newest = comments.reduce((max, c) => (clock(c.created) > max ? clock(c.created) : max), '');
        if (newest <= seenAt(seen, key)) return seen;
        const entries = Object.entries(seen.keys).filter(([k]) => k !== key).concat([[key, newest]]);
        // The oldest go first: they are the least likely to get another comment.
        const kept = entries.length > limit ? entries.sort((a, b) => a[1].localeCompare(b[1])).slice(entries.length - limit) : entries;
        return { since: seen.since, keys: Object.fromEntries(kept) };
    }

    /** What storage held, or a fresh start from now on. */
    function readSeen(value, now) {
        const ok = value && typeof value === 'object' && /^\d{4}-\d\d-\d\dT/.test(value.since) && value.keys && typeof value.keys === 'object';
        return ok ? { since: value.since, keys: Object.fromEntries(Object.entries(value.keys).filter(([, at]) => typeof at === 'string')) } : { since: clock(now), keys: {} };
    }

    /** The numbers of a list row: its own issue and, for a subtask, its parent; null while neither was read. */
    function rowMarks(own, parent, seen) {
        if (!own && !parent) return null;
        const sum = (name) => (own?.[name] || 0) + (parent?.[name] || 0);
        return { comments: sum('comments'), files: sum('files'), isNew: hasNew(own, seen) || hasNew(parent, seen) };
    }

    // ------------------------------------------------------------------ writing

    /** The name of a pasted picture: when it was pasted, so two of them never share one. */
    function pastedName(prefix, now, type, taken) {
        const two = (n) => String(n).padStart(2, '0');
        const ending = { 'image/jpeg': 'jpg', 'image/gif': 'gif', 'image/webp': 'webp', 'image/bmp': 'bmp' }[type] || 'png';
        const stem = `${prefix}-${now.getFullYear()}${two(now.getMonth() + 1)}${two(now.getDate())}-${two(now.getHours())}${two(now.getMinutes())}${two(now.getSeconds())}`;
        let name = `${stem}.${ending}`;
        for (let n = 2; taken.includes(name); n++) name = `${stem}-${n}.${ending}`;
        return name;
    }

    /** Jira's wiki text for a picture of the same issue. */
    const pictureText = (name) => `!${name}|thumbnail!`;

    /** The text without a picture that is no longer sent with it. */
    const withoutPicture = (body, name) => body.split(pictureText(name)).join('').replace(/\n{3,}/g, '\n\n');

    return { LIMITS, tabs, tabFor, extension, kindOf, tooLarge, fileAt, seenAt, isNew, hasNew, markSeen, readSeen, rowMarks, pastedName, pictureText, withoutPicture };
});
