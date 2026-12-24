// The viewer of the files attached to a Jira issue (window.ToolboxJiraFiles), used by the detail of
// an issue on every Jira screen (Content/js/jira-issue-view.js). Files come through GET
// /JiraIssue/File?id=, so nothing has to be downloaded first and the browser needs no sign-in to Jira.
//   open(files, id)      files: the issue's attachments [{ id, name, size, mimeType, author, created }]
//   url(id, download)    address of a file;  thumbnailUrl(id)  its small picture
//   icon(file), sizeText(bytes)
// How a file is shown is Content/js/jira-issue-rules.js (kindOf). Its content is never trusted:
// pictures, PDFs and media are shown by the browser, tables and texts are written as text, and a
// Word file is drawn in a frame that runs no scripts. Libraries load with the first file that needs them.
(function (window, document) {
    'use strict';

    const config = JSON.parse(document.getElementById('jira-issue-view-config')?.textContent || 'null');
    const modal = document.getElementById('iv-viewer');
    const J = window.ToolboxJira;
    const rules = window.ToolboxJiraIssueRules;
    if (!config || !modal || !J || !rules) {
        return;
    }

    const { text, vendor } = config;
    const esc = J.escapeHtml;
    const fmt = J.template;
    const icon = (name, size) => window.Toolbox.icon(name, size || 16);
    const number = (value, decimals) => window.Toolbox.format.number(value, decimals || 0);
    const find = (name) => modal.querySelector(`[data-iv-${name}]`);
    const els = {
        title: find('title'), meta: find('meta'), stage: find('stage'), zoom: find('zoom'), zoomLevel: find('zoom-level'), zoomOut: find('zoom-out'), zoomIn: find('zoom-in'),
        tab: find('open-tab'), download: find('download'), previous: find('previous'), next: find('next')
    };

    const ICONS = {
        image: 'file-image', pdf: 'file-text', video: 'file-video', audio: 'file-audio', sheet: 'file-spreadsheet', csv: 'file-spreadsheet',
        word: 'file-text', json: 'braces', markdown: 'file-text', text: 'file-code', other: 'file'
    };
    const MAX_ROWS = 1000;
    const MAX_COLUMNS = 60;
    const ZOOMS = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4];

    const state = { files: [], at: 0, turn: 0, zoom: 0, back: null };

    const url = (id, download) => `${config.urls.file}?id=${encodeURIComponent(id)}${download ? '&download=true' : ''}`;
    const thumbnailUrl = (id) => `${config.urls.thumbnail}?id=${encodeURIComponent(id)}`;
    const iconOf = (file) => (rules.kindOf(file) === 'other' && /^(zip|rar|7z|gz|tar)$/.test(rules.extension(file.name)) ? 'file-archive' : ICONS[rules.kindOf(file)]);

    function sizeText(bytes) {
        if (bytes < 1024) return `${number(bytes)} B`;
        if (bytes < 1024 * 1024) return `${number(bytes / 1024)} KB`;
        return `${number(bytes / 1024 / 1024, 1)} MB`;
    }

    // ------------------------------------------------------------------ what a kind of file needs

    const loading = new Map();

    /** A script, once; a failed one (no network) is tried again the next time. */
    function script(src) {
        if (!loading.has(src)) {
            loading.set(src, new Promise((resolve, reject) => {
                const node = document.createElement('script');
                node.src = src;
                node.onload = resolve;
                node.onerror = () => {
                    loading.delete(src);
                    node.remove();
                    reject(new Error(src));
                };
                document.head.appendChild(node);
            }));
        }
        return loading.get(src);
    }

    function style(href) {
        if (document.querySelector(`link[href="${CSS.escape(href)}"]`)) return;
        const node = document.createElement('link');
        node.rel = 'stylesheet';
        node.href = href;
        document.head.appendChild(node);
    }

    async function read(file) {
        const response = await fetch(url(file.id));
        if (!response.ok) throw new Error(String(response.status));
        return response.arrayBuffer();
    }

    /** UTF-8 or UTF-16 when it says so or reads as such; older files here are Vietnamese Windows text. */
    function decode(buffer) {
        const bytes = new Uint8Array(buffer);
        const start = bytes[0] === 0xFF && bytes[1] === 0xFE ? 'utf-16le' : bytes[0] === 0xFE && bytes[1] === 0xFF ? 'utf-16be' : 'utf-8';
        try {
            return new TextDecoder(start, { fatal: true }).decode(bytes);
        } catch (error) {
            return new TextDecoder('windows-1258').decode(bytes);
        }
    }

    // ------------------------------------------------------------------ one function per kind: (stage, file, isCurrent)

    function showImage(stage, file) {
        stage.innerHTML = '<div class="iv-canvas"></div>';
        const img = document.createElement('img');
        img.alt = file.name;
        img.draggable = false;
        img.addEventListener('error', () => failed(stage));
        img.addEventListener('load', () => zoomTo(0));
        img.src = url(file.id);
        stage.firstChild.appendChild(img);
    }

    function showPdf(stage, file) {
        const frame = document.createElement('iframe');
        frame.className = 'iv-frame';
        frame.title = file.name;
        frame.src = url(file.id);
        stage.replaceChildren(frame);
    }

    function showMedia(stage, file, tag) {
        const media = document.createElement(tag);
        media.className = 'iv-media';
        media.controls = true;
        media.preload = 'metadata';
        media.addEventListener('error', () => {
            // The browser says so itself for a file that never arrives; here it knows no way to play it.
            info(stage, file, text['Viewer.NoPlay']);
        });
        media.src = url(file.id);
        const box = document.createElement('div');
        box.className = 'iv-canvas';
        box.appendChild(media);
        stage.replaceChildren(box);
    }

    const columnName = (n) => (n >= 26 ? columnName(Math.floor(n / 26) - 1) : '') + String.fromCharCode(65 + n % 26);

    /** rows: [[{ text, number, colspan, rowspan } | null]]; null is a cell another one covers. */
    function tableHtml(rows, columns) {
        const head = Array.from({ length: columns }, (_, c) => `<th scope="col">${columnName(c)}</th>`).join('');
        return `<table class="iv-table"><thead><tr><th></th>${head}</tr></thead><tbody>`
            + rows.map((row, r) => `<tr><th scope="row">${r + 1}</th>${row.map((cell) => (cell === null ? ''
                : `<td${cell.number ? ' class="is-number"' : ''}${cell.colspan > 1 ? ` colspan="${cell.colspan}"` : ''}${cell.rowspan > 1 ? ` rowspan="${cell.rowspan}"` : ''}>${esc(cell.text)}</td>`)).join('')}</tr>`).join('')
            + '</tbody></table>';
    }

    /** sheets: [{ name, rows, columns, cut }]: tabs when there are several. */
    function showTables(stage, sheets, note) {
        const id = 'iv-sheet';
        stage.innerHTML = '<div class="iv-sheets">'
            + `<div class="iv-sheet" id="${id}" role="tabpanel" tabindex="0"></div>`
            + (sheets.length > 1 ? `<div class="iv-sheet-tabs" role="tablist" aria-label="${esc(text['Viewer.Sheets'])}">`
                + sheets.map((sheet, i) => `<button type="button" role="tab" class="iv-sheet-tab" aria-controls="${id}" data-iv-sheet="${i}">${esc(sheet.name)}</button>`).join('') + '</div>' : '')
            + '<p class="iv-stage-note"></p></div>';
        const panel = stage.querySelector('.iv-sheet');
        const tabs = Array.from(stage.querySelectorAll('[data-iv-sheet]'));
        const pick = (at, focus) => {
            const sheet = sheets[at];
            tabs.forEach((tab, i) => {
                tab.setAttribute('aria-selected', String(i === at));
                tab.tabIndex = i === at ? 0 : -1;
            });
            panel.innerHTML = sheet.rows.length ? tableHtml(sheet.rows, sheet.columns) : `<p class="iv-stage-text">${esc(text['Viewer.EmptySheet'])}</p>`;
            panel.scrollTop = 0;
            stage.querySelector('.iv-stage-note').textContent = [sheet.cut ? fmt(text['Viewer.Cut'], number(sheet.rows.length), number(sheet.columns)) : '', note].filter(Boolean).join(' ');
            if (focus) tabs[at].focus();
        };
        tabs.forEach((tab, i) => {
            tab.addEventListener('click', () => pick(i));
            tab.addEventListener('keydown', (event) => {
                const next = { ArrowRight: (i + 1) % tabs.length, ArrowLeft: (i + tabs.length - 1) % tabs.length }[event.key];
                if (next === undefined) return;
                event.preventDefault();
                pick(next, true);
            });
        });
        pick(0);
    }

    async function showSheet(stage, file, isCurrent) {
        const [buffer] = await Promise.all([read(file), script(vendor.sheet)]);
        if (!isCurrent()) return;
        const { XLSX } = window;
        const book = XLSX.read(buffer, { type: 'array', cellDates: true, sheetRows: MAX_ROWS + 1 });
        const sheets = book.SheetNames
            .filter((_, i) => !book.Workbook?.Sheets?.[i]?.Hidden)
            .map((name) => {
                const sheet = book.Sheets[name];
                if (!sheet?.['!ref']) return { name, rows: [], columns: 0, cut: false };
                const shown = XLSX.utils.decode_range(sheet['!ref']);
                const full = XLSX.utils.decode_range(sheet['!fullref'] || sheet['!ref']);
                const rowCount = Math.min(shown.e.r + 1, MAX_ROWS);
                const columns = Math.min(shown.e.c + 1, MAX_COLUMNS);
                const covered = new Set();
                const spans = new Map();
                (sheet['!merges'] || []).forEach(({ s, e }) => {
                    spans.set(s.r + ':' + s.c, { colspan: Math.min(e.c, columns - 1) - s.c + 1, rowspan: Math.min(e.r, rowCount - 1) - s.r + 1 });
                    for (let r = s.r; r <= Math.min(e.r, rowCount - 1); r++) {
                        for (let c = s.c; c <= Math.min(e.c, columns - 1); c++) if (r !== s.r || c !== s.c) covered.add(r + ':' + c);
                    }
                });
                const rows = Array.from({ length: rowCount }, (_, r) => Array.from({ length: columns }, (__, c) => {
                    if (covered.has(r + ':' + c)) return null;
                    const cell = sheet[XLSX.utils.encode_cell({ r, c })];
                    return Object.assign({ text: cell ? cell.w ?? XLSX.utils.format_cell(cell) : '', number: cell?.t === 'n' }, spans.get(r + ':' + c));
                }));
                return { name, rows, columns, cut: full.e.r + 1 > rowCount || full.e.c + 1 > columns };
            });
        if (!sheets.length) throw new Error('no sheet');
        showTables(stage, sheets, text['Viewer.SheetNote']);
    }

    async function showCsv(stage, file, isCurrent) {
        const [buffer] = await Promise.all([read(file), script(vendor.csv)]);
        if (!isCurrent()) return;
        const { data } = window.Papa.parse(decode(buffer), { skipEmptyLines: 'greedy', delimitersToGuess: [',', ';', '\t', '|'], preview: MAX_ROWS + 1 });
        const widest = data.reduce((max, row) => Math.max(max, row.length), 0);
        const columns = Math.min(widest, MAX_COLUMNS);
        const rows = data.slice(0, MAX_ROWS).map((row) => Array.from({ length: columns }, (_, c) => ({ text: row[c] ?? '', number: /^-?\d+([.,]\d+)?$/.test(row[c] ?? '') })));
        showTables(stage, [{ name: file.name, rows, columns, cut: data.length > MAX_ROWS || widest > columns }], '');
    }

    /**
     * A Word file, drawn by docx-preview into a frame without scripts: the file chooses its links
     * and its styles, and neither may reach Toolkit's page.
     */
    async function showWord(stage, file, isCurrent) {
        const [buffer] = await Promise.all([read(file), script(vendor.zip).then(() => script(vendor.word))]);
        if (!isCurrent()) return;
        const frame = document.createElement('iframe');
        frame.className = 'iv-frame';
        frame.title = file.name;
        frame.setAttribute('sandbox', 'allow-same-origin allow-popups allow-popups-to-escape-sandbox');
        const ready = new Promise((resolve) => frame.addEventListener('load', resolve, { once: true }));
        frame.srcdoc = '<!DOCTYPE html><html><head><meta charset="utf-8"></head><body></body></html>';
        // Drawn while out of sight; the loading lines stay in front of it.
        frame.classList.add('is-hidden');
        stage.appendChild(frame);
        await ready;
        if (!isCurrent()) return;
        const inner = frame.contentDocument;
        await window.docx.renderAsync(buffer, inner.body, inner.head, { renderAltChunks: false, useBase64URL: true, ignoreLastRenderedPageBreak: true });
        if (!isCurrent()) return;
        inner.querySelectorAll('a[href]').forEach((link) => {
            const href = link.getAttribute('href') || '';
            if (/^(https?:|mailto:)/i.test(href)) {
                link.target = '_blank';
                link.rel = 'noopener noreferrer';
            } else if (!href.startsWith('#')) {
                link.removeAttribute('href');
            }
        });
        const own = inner.createElement('style');
        const back = getComputedStyle(document.documentElement).getPropertyValue('--surface-2');
        own.textContent = `body { background: ${back}; margin: 0; } .docx-wrapper { background: none; padding: 16px; }`;
        inner.head.appendChild(own);
        // Taking the frame out and in again would empty it: only what stands beside it goes.
        Array.from(stage.children).forEach((x) => { if (x !== frame) x.remove(); });
        frame.classList.remove('is-hidden');
        // A page is as wide as its paper: on a narrow window it is made to fit.
        const page = inner.querySelector('section.docx');
        const room = frame.clientWidth - 48;
        if (page && page.offsetWidth > room && room > 0) inner.body.style.zoom = String(Math.max(0.35, room / page.offsetWidth));
    }

    // Texts, JSON and Markdown look as in "Files & folders" (Content/js/files/files-viewers.js).
    async function showText(stage, file, isCurrent, kind) {
        style(config.assets.filesCss);
        const [buffer] = await Promise.all([
            read(file),
            script(vendor.highlight).then(() => Promise.all([script(vendor.powershell), script(config.assets.filesViewers)])),
            kind === 'markdown' ? script(vendor.markdown).then(() => script(config.assets.filesMarkdown)) : null
        ]);
        if (!isCurrent()) return;
        const box = document.createElement('div');
        box.className = 'iv-text';
        box.tabIndex = 0;
        stage.replaceChildren(box);
        const other = (name) => state.files.find((x) => x.name === decodeURIComponent(String(name).split('/').pop()));
        window.ToolboxFiles.viewers.render(box, { name: file.name, path: file.name, text: decode(buffer), kind }, {
            text: config.fileText,
            // A picture or file named in the Markdown can be another file of the same issue.
            rawUrl: (path) => (other(path) ? url(other(path).id) : 'data:,'),
            openPath: (path) => { if (other(path)) show(state.files.indexOf(other(path))); }
        });
    }

    function info(stage, file, message) {
        stage.innerHTML = `<div class="tbx-empty iv-info" role="status"><span class="tbx-empty-icon">${icon(iconOf(file), 20)}</span><p class="tbx-empty-text iv-info-name">${esc(file.name)}</p>`
            + `<p class="tbx-empty-text">${esc(message)}</p><a class="btn btn-primary" href="${esc(url(file.id, true))}" download>${icon('download')}${esc(text['Viewer.Download'])}</a></div>`;
    }

    function failed(stage) {
        stage.innerHTML = `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<div><p class="mb-2">${esc(text['Viewer.Failed'])}</p>`
            + `<button type="button" class="btn btn-outline-secondary btn-sm" data-iv-again>${icon('refresh-cw')}${esc(text.Retry)}</button></div></div>`;
    }

    const SHOW = {
        image: showImage, pdf: showPdf, video: (s, f) => showMedia(s, f, 'video'), audio: (s, f) => showMedia(s, f, 'audio'),
        sheet: showSheet, csv: showCsv, word: showWord,
        text: (s, f, c) => showText(s, f, c, 'text'), json: (s, f, c) => showText(s, f, c, 'json'), markdown: (s, f, c) => showText(s, f, c, 'markdown')
    };

    // ------------------------------------------------------------------ zoom of a picture

    /** 0 fits the picture into the window; any other number is its share of the real size. */
    function zoomTo(zoom) {
        const img = els.stage.querySelector('.iv-canvas img');
        if (!img?.naturalWidth) return;
        state.zoom = zoom;
        img.classList.toggle('is-fit', zoom === 0);
        img.style.width = zoom ? Math.round(img.naturalWidth * zoom) + 'px' : '';
        const now = zoom || img.clientWidth / img.naturalWidth;
        els.zoomLevel.textContent = `${number(now * 100)}%`;
        els.zoomLevel.setAttribute('aria-pressed', String(zoom === 0));
        els.zoomOut.disabled = now <= ZOOMS[0];
        els.zoomIn.disabled = now >= ZOOMS[ZOOMS.length - 1];
    }

    function zoomBy(direction) {
        const img = els.stage.querySelector('.iv-canvas img');
        if (!img?.naturalWidth) return;
        const now = state.zoom || img.clientWidth / img.naturalWidth;
        const next = direction > 0 ? ZOOMS.find((z) => z > now + 0.01) : ZOOMS.slice().reverse().find((z) => z < now - 0.01);
        if (next) zoomTo(next);
    }

    // A picture larger than the window is moved by dragging it.
    let drag = null;
    els.stage.addEventListener('pointerdown', (event) => {
        const canvas = event.target.closest('.iv-canvas');
        if (event.button !== 0 || event.pointerType !== 'mouse' || !canvas || !event.target.matches('img')) return;
        drag = { canvas, x: event.clientX, y: event.clientY, left: canvas.scrollLeft, top: canvas.scrollTop };
        canvas.setPointerCapture(event.pointerId);
    });
    els.stage.addEventListener('pointermove', (event) => {
        if (!drag) return;
        drag.canvas.scrollLeft = drag.left - (event.clientX - drag.x);
        drag.canvas.scrollTop = drag.top - (event.clientY - drag.y);
    });
    ['pointerup', 'pointercancel'].forEach((name) => els.stage.addEventListener(name, () => { drag = null; }));
    els.stage.addEventListener('dblclick', (event) => {
        if (event.target.matches('.iv-canvas img')) zoomTo(state.zoom ? 0 : 1);
    });

    // ------------------------------------------------------------------ the window

    async function show(at) {
        const file = state.files[at];
        if (!file) return;
        state.at = at;
        const turn = ++state.turn;
        const isCurrent = () => turn === state.turn;
        const kind = rules.kindOf(file);
        els.title.textContent = file.name;
        els.title.title = file.name;
        els.meta.textContent = [
            state.files.length > 1 ? fmt(text['Viewer.Position'], number(at + 1), number(state.files.length)) : '',
            sizeText(file.size), file.author, file.created ? J.wallDateTime(file.created) : ''
        ].filter(Boolean).join(' · ');
        els.zoom.hidden = kind !== 'image';
        els.tab.hidden = !['image', 'pdf', 'video', 'audio'].includes(kind);
        els.tab.href = url(file.id);
        els.download.href = url(file.id, true);
        els.previous.hidden = els.next.hidden = state.files.length < 2;
        const { stage } = els;
        if (rules.tooLarge(file)) {
            info(stage, file, text['Viewer.TooLarge']);
            return;
        }
        if (!SHOW[kind]) {
            info(stage, file, text['Viewer.Other']);
            return;
        }
        stage.innerHTML = `<div class="wf-loading iv-loading" role="status" aria-label="${esc(text.Loading)}"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>`;
        try {
            await SHOW[kind](stage, file, isCurrent);
        } catch (error) {
            if (isCurrent()) failed(stage);
        }
    }

    const step = (delta) => show((state.at + delta + state.files.length) % state.files.length);
    const isOpen = () => modal.classList.contains('show');

    function open(files, id) {
        const at = files.findIndex((x) => x.id === String(id));
        if (at < 0) return false;
        state.files = files.slice();
        state.back = document.activeElement;
        window.bootstrap.Modal.getOrCreateInstance(modal).show();
        show(at);
        return true;
    }

    modal.addEventListener('hidden.bs.modal', () => {
        // Stops a video and drops what is still on its way.
        state.turn++;
        els.stage.replaceChildren();
        if (state.back?.isConnected) state.back.focus({ preventScroll: true });
    });
    els.previous.addEventListener('click', () => step(-1));
    els.next.addEventListener('click', () => step(1));
    els.zoomOut.addEventListener('click', () => zoomBy(-1));
    els.zoomIn.addEventListener('click', () => zoomBy(1));
    els.zoomLevel.addEventListener('click', () => zoomTo(state.zoom ? 0 : 1));
    els.stage.addEventListener('click', (event) => {
        if (event.target.closest('[data-iv-again]')) show(state.at);
    });
    window.addEventListener('resize', () => { if (isOpen() && !state.zoom) zoomTo(0); });

    const keys = window.Toolbox?.keys;
    if (keys) {
        // A player, a sheet and its tabs use the arrows themselves.
        const free = (event) => isOpen() && !event.target.closest?.('video, audio, .iv-sheet, .iv-sheet-tabs, .iv-text');
        const add = (name, run) => keys.add({ keys: name, hidden: true, inModal: true, when: (event) => free(event), run });
        add('arrowleft', () => { if (state.files.length > 1) step(-1); });
        add('arrowright', () => { if (state.files.length > 1) step(1); });
        add('=', () => zoomBy(1));
        add('-', () => zoomBy(-1));
        add('0', () => zoomTo(0));
    }

    window.ToolboxJiraFiles = { open, url, thumbnailUrl, icon: iconOf, sizeText };
})(window, document);
