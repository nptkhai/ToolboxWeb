// Catalogs page (/catalogs.html, Views/JiraCatalog/Index.cshtml). Reads and syncs through
// window.ToolboxJiraCatalog (Content/js/jira-catalog.js). Tab "Catalogs": one row per catalog with
// its count and last sync, "Sync" per row and "Sync all", a dialog to look through the items.
// Tab "Settings": waiting statuses, parent issue types and projects for Versions in Kendo
// MultiSelects; a change stays in its box until it is saved or cancelled, also when a sync or
// another page brings a new state meanwhile.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-jira-catalog-page]');
    const catalog = window.ToolboxJiraCatalog;
    if (!root || !catalog) {
        return;
    }

    const config = readJson('jira-catalog-page-config') || {};
    const text = config.text || {};
    const kinds = config.kinds || [];
    const MAX_ROWS = 300;
    const $ = window.jQuery;
    const els = {
        summary: root.querySelector('[data-jc-summary]'),
        note: root.querySelector('[data-jc-note]'),
        syncAll: root.querySelector('[data-jc-sync-all]'),
        about: root.querySelector('[data-jc-about]'),
        pickProjects: root.querySelector('[data-jc-pick-projects]'),
        settingsTab: root.querySelector('#jc-tab-settings'),
        dirtyMark: root.querySelector('[data-jc-dirty-mark]'),
        saveBar: root.querySelector('[data-jc-save-bar]'),
        cancel: root.querySelector('[data-jc-cancel-settings]'),
        settings: root.querySelector('[data-jc-settings]'),
        waiting: root.querySelector('[data-jc-waiting]'),
        versionProjects: root.querySelector('[data-jc-version-projects]'),
        parentTypes: root.querySelector('[data-jc-parent-types]'),
        versionHint: root.querySelector('[data-jc-version-hint]'),
        save: root.querySelector('[data-jc-save-settings]'),
        modal: document.getElementById('jc-view-modal'),
        viewTitle: document.querySelector('[data-jc-view-title]'),
        viewSearch: document.querySelector('[data-jc-view-search]'),
        viewBody: document.querySelector('[data-jc-view-body]'),
        viewNote: document.querySelector('[data-jc-view-note]')
    };
    let busy = false;
    let viewing = null;
    // The settings boxes by name, and what each holds when nothing is changed.
    const boxes = {};
    const savedValues = {};
    // What a running save sent: a box that still shows it takes the saved value.
    let submitted = null;

    // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
    if (els.modal) {
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(els.modal);
        document.body.appendChild(host);
    }

    function readJson(id) {
        try {
            return JSON.parse(document.getElementById(id)?.textContent || 'null');
        } catch (error) {
            return null;
        }
    }

    function fmt(template) {
        const args = Array.prototype.slice.call(arguments, 1);
        return String(template || '').replace(/\{(\d+)\}/g, (m, i) => (args[i] === undefined ? m : args[i]));
    }

    function escapeHtml(value) {
        return String(value ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    }

    function number(value) {
        return window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value);
    }

    function when(iso) {
        const date = iso ? new Date(iso) : null;
        if (!date || Number.isNaN(date.getTime()) || date.getFullYear() < 2000) return '';
        return window.Toolbox?.format ? window.Toolbox.format.dateTime(date) : date.toLocaleString();
    }

    /** Shows "18 days ago" with the date and time as the tooltip. */
    function showTime(el, iso) {
        const full = when(iso);
        if (full) {
            el.dateTime = iso;
            el.title = full;
            el.textContent = window.Toolbox?.format?.relative(iso) || full;
        } else {
            el.removeAttribute('datetime');
            el.removeAttribute('title');
            el.textContent = text.NotSynced;
        }
    }

    function notify(message, type) {
        if (window.Toolbox?.notify) window.Toolbox.notify(message, type);
    }

    function kindName(kind) {
        return text['Kind.' + kind] || kind;
    }

    // ------------------------------------------------------------------ rows and summary

    function hasData(entry) {
        return Boolean(entry) && entry.data !== undefined && entry.data !== null;
    }

    function renderSummary(state) {
        const catalogs = state?.catalogs || {};
        const have = kinds.filter((kind) => hasData(catalogs[kind]));
        // The oldest sync, not the latest: it says how far behind the catalogs can be.
        const oldest = have.map((kind) => catalogs[kind].syncedAt).filter((iso) => when(iso))
            .sort((a, b) => Date.parse(a) - Date.parse(b))[0];
        els.summary.textContent = have.length
            ? fmt(text.Summary, number(have.length), number(kinds.length), window.Toolbox?.format?.relative(oldest) || when(oldest))
            : text.SummaryEmpty;
    }

    function renderTimes(state) {
        kinds.forEach((kind) => {
            const entry = state?.catalogs?.[kind];
            showTime(root.querySelector(`[data-jc-kind="${kind}"] [data-jc-time]`), hasData(entry) ? entry.syncedAt : null);
        });
    }

    function render(state) {
        const catalogs = state?.catalogs || {};
        renderSummary(state);
        renderTimes(state);

        if (state?.storedInBrowser) {
            const kb = Math.max(1, Math.round(catalog.storedBytes() / 1024));
            els.note.textContent = fmt(text.NoteBrowser, number(kb) + ' KB');
        } else {
            els.note.textContent = text.NoteServer;
        }

        kinds.forEach((kind) => {
            const row = root.querySelector(`[data-jc-kind="${kind}"]`);
            const entry = catalogs[kind];
            const filled = hasData(entry);
            row.querySelector('[data-jc-count]').textContent = filled ? number(entry.count || 0) : '–';
            const error = row.querySelector('[data-jc-error]');
            error.hidden = !entry?.error;
            error.textContent = entry?.error || '';
            row.querySelector('[data-jc-view]').disabled = !filled;
            row.querySelector('[data-jc-sync]').disabled = busy;
            row.classList.toggle('is-empty', !filled);
        });

        // Versions come only from chosen projects: with none chosen, the row leads to the setting.
        const noProjects = !(state?.settings?.versionProjects || []).length;
        els.pickProjects.hidden = !noProjects;
        els.pickProjects.parentElement.querySelector('[data-jc-hint]').hidden = noProjects;
        els.syncAll.disabled = busy;
        renderSettings(state);
    }

    function setBusy(on, kind) {
        busy = on;
        els.syncAll.disabled = on;
        root.querySelectorAll('[data-jc-sync]').forEach((button) => { button.disabled = on; });
        root.querySelectorAll('[data-jc-kind]').forEach((row) => {
            row.classList.toggle('is-syncing', on && (!kind || row.dataset.jcKind === kind));
        });
        if (on) els.summary.textContent = text.Syncing;
    }

    // The Workflow sync asks every project: show how far it is while it runs.
    function watchProgress() {
        let stopped = false;
        const tick = async () => {
            if (stopped) return;
            try {
                const p = await catalog.progress();
                if (!stopped && p && p.total) els.summary.textContent = fmt(text.Progress, number(p.done), number(p.total));
            } catch (error) {
                // Only a hint: the sync itself reports errors.
            }
            if (!stopped) timer = window.setTimeout(tick, 1000);
        };
        let timer = window.setTimeout(tick, 800);
        return () => { stopped = true; window.clearTimeout(timer); };
    }

    async function run(list) {
        if (busy) return;
        setBusy(true, list.length === 1 ? list[0] : null);
        const stopProgress = list.includes('workflows') ? watchProgress() : null;
        try {
            const state = await catalog.sync(list);
            const failed = list.filter((kind) => state.catalogs?.[kind]?.error);
            const done = list.filter((kind) => !failed.includes(kind));
            if (done.length) notify(fmt(text.SyncDone, done.map(kindName).join(', ')), failed.length ? 'warning' : 'success');
            if (failed.length) notify(fmt(text.SyncPartial, failed.map(kindName).join(', ')), 'error');
        } catch (error) {
            notify(error?.message || text.SyncFailed, 'error');
        } finally {
            stopProgress?.();
            setBusy(false);
            render(catalog.state);
        }
    }

    // ------------------------------------------------------------------ settings

    function multiSelect(select, items, value) {
        if ($?.fn?.kendoMultiSelect) {
            let box = $(select).data('kendoMultiSelect');
            if (!box) {
                box = $(select).kendoMultiSelect({
                    dataSource: items,
                    dataTextField: 'text',
                    dataValueField: 'value',
                    filter: 'contains',
                    autoClose: false,
                    change: showDirty
                }).data('kendoMultiSelect');
            } else {
                box.setDataSource(new window.kendo.data.DataSource({ data: items }));
            }
            box.value(value);
            return box;
        }

        // Without Kendo: a plain multiple select.
        select.innerHTML = items.map((x) => `<option value="${escapeHtml(x.value)}">${escapeHtml(x.text)}</option>`).join('');
        Array.from(select.options).forEach((option) => { option.selected = value.includes(option.value); });
        return { value: () => Array.from(select.selectedOptions).map((x) => x.value), enable: (on) => { select.disabled = !on; } };
    }

    function sameValues(a, b) {
        const key = (list) => JSON.stringify(Array.from(list || []).sort());
        return key(a) === key(b);
    }

    function isDirty(name) {
        return Boolean(boxes[name]) && !sameValues(boxes[name].value(), savedValues[name]);
    }

    function dirtyCount() {
        return Object.keys(boxes).filter(isDirty).length;
    }

    function showDirty() {
        const dirty = dirtyCount() > 0;
        els.saveBar.hidden = !dirty;
        els.dirtyMark.hidden = !dirty;
    }

    // The value typed in a box and not saved yet, or null when the box may take the saved one.
    function unsaved(name) {
        if (!isDirty(name)) return null;
        const value = Array.from(boxes[name].value());
        return submitted && sameValues(value, submitted[name]) ? null : value;
    }

    function setBox(name, select, items, saved, kept) {
        savedValues[name] = saved;
        boxes[name] = multiSelect(select, items, kept || saved);
    }

    /** Fills the boxes from the state; changes not saved yet stay, unless `discard`. */
    function renderSettings(state, discard) {
        const settings = state?.settings || {};
        const kept = (name) => (discard ? null : unsaved(name));

        const statusNames = catalog.items(state, 'statuses').map((x) => x.name);
        const waiting = settings.waitingStatuses || [];
        const keptWaiting = kept('waiting');
        const names = Array.from(new Set([].concat(statusNames, config.defaultWaiting || [], waiting, keptWaiting || [])))
            .sort((a, b) => a.localeCompare(b));
        setBox('waiting', els.waiting, names.map((x) => ({ text: x, value: x })), waiting, keptWaiting);

        const projects = catalog.items(state, 'projects');
        const chosen = settings.versionProjects || [];
        const keptProjects = kept('projects');
        const projectItems = projects.map((x) => ({ text: x.key + ' · ' + x.name, value: x.key }));
        Array.from(new Set(chosen.concat(keptProjects || []))).filter((key) => !projects.some((x) => x.key === key))
            .forEach((key) => projectItems.push({ text: key, value: key }));
        setBox('projects', els.versionProjects, projectItems, chosen, keptProjects);
        boxes.projects.enable?.(projectItems.length > 0);

        const types = settings.parentSyncTypes || [];
        const keptTypes = kept('parentTypes');
        const typeNames = Array.from(new Map(catalog.items(state, 'issuetypes').filter((x) => !x.subtask).map((x) => x.name.trim())
            .concat(config.defaultParentTypes || [], types, keptTypes || []).map((x) => [x.trim().toLowerCase(), x])).values()).sort((a, b) => a.localeCompare(b));
        const same = (x) => typeNames.find((name) => name.trim().toLowerCase() === x.trim().toLowerCase());
        setBox('parentTypes', els.parentTypes, typeNames.map((x) => ({ text: x, value: x })), types.map(same), keptTypes && keptTypes.map(same));

        els.versionHint.textContent = projectItems.length ? els.versionHint.dataset.hint : text['Settings.NeedProjects'];
        showDirty();
    }

    els.versionHint.dataset.hint = els.versionHint.textContent.trim();

    // Leaving or closing the screen asks first while a change is not saved (screens.js).
    window.Toolbox?.pendingChanges?.add(dirtyCount);

    els.settings.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!dirtyCount() || submitted) return;
        submitted = {
            waiting: Array.from(boxes.waiting.value()),
            projects: Array.from(boxes.projects.value()),
            parentTypes: Array.from(boxes.parentTypes.value())
        };
        els.save.disabled = true;
        els.cancel.disabled = true;
        try {
            // Saving publishes the new state, which fills the boxes (renderSettings).
            await catalog.saveSettings({
                waitingStatuses: submitted.waiting,
                versionProjects: submitted.projects,
                parentSyncTypes: submitted.parentTypes
            });
            notify(text['Settings.Saved'], 'success');
        } catch (error) {
            notify(error?.message || text['Settings.SaveFailed'], 'error');
        } finally {
            submitted = null;
            els.save.disabled = false;
            els.cancel.disabled = false;
            if (els.saveBar.hidden) els.settingsTab.focus();
        }
    });

    els.cancel.addEventListener('click', () => {
        renderSettings(catalog.state, true);
        els.settingsTab.focus();
    });

    // Without Kendo the boxes are plain selects, which report their changes here.
    els.settings.addEventListener('change', showDirty);

    root.querySelector('[data-jc-reset-waiting]').addEventListener('click', () => {
        boxes.waiting?.value(config.defaultWaiting || []);
        showDirty();
    });
    root.querySelector('[data-jc-reset-parent-types]').addEventListener('click', () => {
        boxes.parentTypes?.value(config.defaultParentTypes || []);
        showDirty();
    });

    // ------------------------------------------------------------------ view dialog

    function columns(kind) {
        switch (kind) {
            case 'projects': return [[text['Col.Key'], (x) => x.key], [text['Col.Name'], (x) => x.name], [text['Col.Category'], (x) => x.category], [text['Col.Lead'], (x) => x.lead]];
            case 'statuses': return [[text['Col.Name'], (x) => x.name], [text['Col.Group'], (x) => text['Category.' + x.category] || x.category]];
            case 'issuetypes': return [[text['Col.Name'], (x) => x.name], [text['Col.Subtask'], (x) => (x.subtask ? text.Yes : text.No)]];
            case 'priorities':
            case 'resolutions': return [[text['Col.Key'], (x) => x.id], [text['Col.Name'], (x) => x.name]];
            case 'filters': return [[text['Col.Name'], (x) => x.name], [text['Col.Jql'], (x) => x.jql]];
            case 'users': return [[text['Col.Name'], (x) => x.displayName], [text['Col.Username'], (x) => x.name]];
            case 'versions': return [[text['Col.Project'], (x) => x.project], [text['Col.Name'], (x) => x.name], [text['Col.Released'], (x) => (x.released ? text.Yes : text.No)], [text['Col.ReleaseDate'], (x) => x.releaseDate || '']];
            case 'config': return [[text['Col.Item'], (x) => x.label], [text['Col.Value'], (x) => x.value]];
            default: return [[text['Col.Name'], (x) => (typeof x === 'string' ? x : x.name)]];
        }
    }

    function rowsOf(kind) {
        const data = catalog.data(catalog.state, kind);
        if (kind === 'versions' && data && !Array.isArray(data)) {
            return Object.keys(data).flatMap((project) => (data[project] || []).map((v) => Object.assign({ project: project }, v)));
        }
        if (kind === 'config' && data && !Array.isArray(data)) {
            return Object.keys(data).filter((key) => text['Config.' + key]).map((key) => ({ label: text['Config.' + key], value: data[key] ?? '' }));
        }
        return Array.isArray(data) ? data : [];
    }

    // ------------------------------------------------------------------ workflows view

    function pill(status) {
        const tone = { new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[status.category] || 'is-neutral';
        return `<span class="tbx-pill ${tone}">${escapeHtml(status.name)}</span>`;
    }

    function table(headers, rows, from) {
        return '<div class="jc-table-wrap"><table class="jc-table"><thead><tr>'
            + headers.map((h) => `<th scope="col">${escapeHtml(h)}</th>`).join('') + '</tr></thead><tbody>'
            + rows.map((cells, i) => `<tr${from ? ` data-wf-from="${escapeHtml(from[i])}"` : ''}>` + cells.map((c) => `<td>${c}</td>`).join('') + '</tr>').join('')
            + '</tbody></table></div>';
    }

    function statusButton(status) {
        const tone = { new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[status.category] || 'is-neutral';
        return `<button type="button" class="tbx-pill ${tone} jc-wf-status" data-wf-status="${escapeHtml(status.id)}" aria-pressed="false">${escapeHtml(status.name)}</button>`;
    }

    // ------------------------------------------------------------------ workflow diagrams

    // Top to bottom: one row per step away from the start, statuses side by side within a row.
    const COL = 190;
    const ROW = 88;
    // Opens on the matrix (owner's choice); a switch holds while the page stays open.
    let wfView = 'matrix';
    let wfStates = [];
    let echartsLoading = null;

    // From × To: one row per status a step leaves, one column per status it reaches, the step
    // names in the cell. Readable for any number of steps, unlike a drawing.
    function matrix(w, status) {
        const cells = new Map();
        w.transitions.forEach((t) => {
            const key = t.from + '>' + t.to;
            const names = cells.get(key) || [];
            if (!names.includes(t.name)) names.push(t.name);
            cells.set(key, names);
        });
        const head = `<th scope="col" class="jc-wf-corner">${escapeHtml(text['Wf.MatrixCorner'])}</th>`
            + w.statuses.map((id) => `<th scope="col">${pill(status(id))}</th>`).join('');
        const rows = w.statuses.map((from) => `<tr data-wf-from="${escapeHtml(from)}"><th scope="row">${statusButton(status(from))}</th>`
            + w.statuses.map((to) => {
                const names = cells.get(from + '>' + to) || [];
                const self = from === to ? ' is-self' : '';
                return `<td class="jc-wf-cell${self}${names.length ? ' has-step' : ''}" data-wf-to="${escapeHtml(to)}">`
                    + names.map((n) => `<span>${escapeHtml(n)}</span>`).join('') + '</td>';
            }).join('') + '</tr>').join('');
        return `<div class="jc-table-wrap jc-wf-matrix-wrap"><table class="jc-table jc-wf-matrix"><thead><tr>${head}</tr></thead><tbody>${rows}</tbody></table></div>`;
    }

    function loadEcharts() {
        if (window.echarts) return Promise.resolve();
        if (!echartsLoading) {
            echartsLoading = new Promise((resolve, reject) => {
                const script = document.createElement('script');
                script.src = config.echartsUrl;
                script.onload = () => resolve();
                script.onerror = () => { script.remove(); echartsLoading = null; reject(new Error('echarts')); };
                document.body.appendChild(script);
            });
        }
        return echartsLoading;
    }

    // Rows by distance from the first status (Jira lists the start first), Jira's order within a row.
    function layoutOf(workflow) {
        const ids = workflow.statuses;
        const next = new Map(ids.map((id) => [id, []]));
        workflow.transitions.forEach((t) => next.get(t.from)?.push(t.to));
        const column = new Map();
        ids.forEach((start) => {
            if (column.has(start)) return;
            const first = column.size ? Math.max(...column.values()) + 1 : 0;
            const queue = [start];
            column.set(start, first);
            while (queue.length) {
                const id = queue.shift();
                (next.get(id) || []).forEach((to) => {
                    if (!column.has(to) && next.has(to)) {
                        column.set(to, column.get(id) + 1);
                        queue.push(to);
                    }
                });
            }
        });
        const columns = [];
        ids.forEach((id) => { (columns[column.get(id)] = columns[column.get(id)] || []).push(id); });
        const place = new Map();
        columns.forEach((list, y) => (list || []).forEach((id, i) => place.set(id, { x: (i - (list.length - 1) / 2) * COL, y: y * ROW, column: y })));
        return { place, levels: columns.length, across: Math.max(1, ...columns.map((list) => (list || []).length)) };
    }

    function buildDiagram(index) {
        const entry = wfStates[index];
        const data = catalog.data(catalog.state, 'workflows') || {};
        const statuses = new Map((data.statuses || []).map((s) => [s.id, s]));
        const status = (id) => statuses.get(id) || { id: id, name: id, category: 'undefined' };
        const w = entry.workflow;
        const picked = entry.picked;
        const targets = new Set(w.transitions.filter((t) => t.from === picked).map((t) => t.to));

        // One arrow per pair of statuses; several steps between the same pair share it.
        const pairs = new Map();
        w.transitions.forEach((t) => {
            const key = t.from + '>' + t.to;
            const pair = pairs.get(key) || { from: t.from, to: t.to, names: [] };
            if (!pair.names.includes(t.name)) pair.names.push(t.name);
            pairs.set(key, pair);
        });

        return (t) => {
            const tone = (category) => ({
                new: { fill: t.surface2, border: t.muted, text: t.text },
                indeterminate: { fill: t.accentTint, border: t.accent, text: t.accentStrong },
                done: { fill: t.successTint, border: t.success, text: t.success }
            }[category] || { fill: t.surface2, border: t.muted, text: t.text });
            const nodes = w.statuses.map((id) => {
                const s = status(id);
                const p = entry.layout.place.get(id);
                const c = tone(s.category);
                const dim = picked && id !== picked && !targets.has(id);
                return {
                    id: id,
                    name: s.name,
                    x: p.x,
                    y: p.y,
                    symbol: 'roundRect',
                    symbolSize: [Math.max(96, s.name.length * 7.5 + 28), 34],
                    itemStyle: { color: c.fill, borderColor: id === picked ? t.accent : c.border, borderWidth: id === picked ? 3 : (targets.has(id) ? 2 : 1), opacity: dim ? 0.35 : 1 },
                    label: { show: true, color: c.text, fontSize: 12, fontWeight: id === picked ? 600 : 500 }
                };
            });
            const links = Array.from(pairs.values()).map((pair) => {
                const from = entry.layout.place.get(pair.from);
                const to = entry.layout.place.get(pair.to);
                const back = pairs.has(pair.to + '>' + pair.from);
                const backward = !to || !from || to.column <= from.column;
                const mine = picked && pair.from === picked;
                return {
                    source: pair.from,
                    target: pair.to,
                    name: pair.names.join(' / '),
                    lineStyle: {
                        color: mine ? t.accent : t.muted,
                        width: mine ? 2 : 1,
                        opacity: picked ? (mine ? 1 : 0.15) : 0.7,
                        curveness: back || backward ? 0.3 : 0
                    },
                    label: { show: !picked || mine, color: mine ? t.accentStrong : t.muted }
                };
            });
            return {
                tooltip: { show: false },
                series: [{
                    type: 'graph',
                    layout: 'none',
                    roam: 'move',
                    zoom: entry.zoom,
                    edgeSymbol: ['none', 'arrow'],
                    edgeSymbolSize: 9,
                    emphasis: { disabled: true },
                    edgeLabel: { show: true, fontSize: 12, formatter: (p) => p.data.name, backgroundColor: t.surface, padding: [1, 3] },
                    data: nodes,
                    links: links
                }]
            };
        };
    }

    function disposeDiagrams() {
        wfStates.forEach((entry) => entry?.chart?.dispose());
        wfStates = [];
    }

    function pickStatus(section, index, id) {
        const entry = wfStates[index];
        if (!entry) return;
        entry.picked = entry.picked === id ? null : id;
        section.querySelectorAll('[data-wf-status]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.wfStatus === entry.picked)));
        section.querySelectorAll('tr[data-wf-from]').forEach((row) => row.classList.toggle('is-picked', Boolean(entry.picked) && row.dataset.wfFrom === entry.picked));
        section.querySelectorAll('td[data-wf-to]').forEach((cell) => cell.classList.toggle('is-into', Boolean(entry.picked) && cell.dataset.wfTo === entry.picked && cell.classList.contains('has-step')));
        const note = section.querySelector('[data-wf-steps]');
        if (!entry.picked) {
            note.textContent = text['Wf.PickStatus'];
        } else {
            const name = section.querySelector(`[data-wf-status="${CSS.escape(entry.picked)}"]`)?.textContent || entry.picked;
            const steps = catalog.stepsFrom(entry.workflow.name, entry.picked).map((s) => `${s.name} → ${s.to.name}`);
            note.textContent = steps.length ? fmt(text['Wf.StepsFrom'], name, steps.join('; ')) : fmt(text['Wf.NoStepsFrom'], name);
        }
        if (entry.chart) {
            entry.chart.update(buildDiagram(index));
            entry.chart.instance.setOption({ series: [{ zoom: entry.zoom }] });
        }
    }

    async function drawDiagrams() {
        if (wfView !== 'diagram' || !wfStates.length) return;
        try {
            await loadEcharts();
        } catch (error) {
            notify(text['Wf.DiagramFailed'], 'warning');
            setWorkflowView('table');
            return;
        }
        els.viewBody.querySelectorAll('[data-wf-index]').forEach((section) => {
            const index = Number(section.dataset.wfIndex);
            const entry = wfStates[index];
            if (!entry || entry.chart) return;
            const el = section.querySelector('[data-wf-chart]');
            el.style.height = Math.max(200, entry.layout.levels * ROW + 40) + 'px';
            el.style.minWidth = Math.max(300, entry.layout.across * COL + 20) + 'px';
            entry.chart = window.ToolboxCharts?.create(el, buildDiagram(index));
            if (!entry.chart) return;
            entry.chart.instance.on('click', (p) => {
                if (p.dataType === 'node') pickStatus(section, index, p.data.id);
            });
            entry.chart.instance.getZr().on('click', (event) => {
                if (!event.target && entry.picked) pickStatus(section, index, entry.picked);
            });
        });
    }

    function setWorkflowView(value) {
        wfView = value;
        const diagram = value === 'diagram';
        els.viewBody.querySelectorAll('[data-wf-index]').forEach((section) => {
            section.querySelectorAll('[data-wf-view]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.wfView === value)));
            section.querySelectorAll('.jc-wf-tool').forEach((b) => { b.hidden = !diagram; });
            section.querySelector('[data-wf-diagram]').hidden = !diagram;
            section.querySelector('[data-wf-table]').hidden = value !== 'table';
            section.querySelector('[data-wf-matrix]').hidden = value !== 'matrix';
        });
        drawDiagrams();
    }

    async function savePng(section, index) {
        const entry = wfStates[index];
        const url = entry?.chart && window.ToolboxCharts?.toPng ? await window.ToolboxCharts.toPng(entry.chart) : null;
        if (!url) {
            notify(text['Wf.PngFailed'], 'error');
            return;
        }
        const link = document.createElement('a');
        link.href = url;
        link.download = 'workflow-' + entry.workflow.name.replace(/[^\p{L}\p{N}]+/gu, '-').replace(/^-+|-+$/g, '').toLowerCase() + '.png';
        document.body.appendChild(link);
        link.click();
        link.remove();
    }

    els.viewBody.addEventListener('click', (event) => {
        const section = event.target.closest('[data-wf-index]');
        if (!section) return;
        const index = Number(section.dataset.wfIndex);
        const view = event.target.closest('[data-wf-view]');
        const statusButtonEl = event.target.closest('[data-wf-status]');
        const zoom = event.target.closest('[data-wf-zoom]');
        if (view) {
            setWorkflowView(view.dataset.wfView);
        } else if (statusButtonEl) {
            pickStatus(section, index, statusButtonEl.dataset.wfStatus);
        } else if (zoom) {
            const entry = wfStates[index];
            if (!entry?.chart) return;
            if (zoom.dataset.wfZoom === 'fit') {
                entry.zoom = 1;
                entry.chart.update(buildDiagram(index));
            } else {
                entry.zoom = Math.min(3, Math.max(0.4, entry.zoom * (zoom.dataset.wfZoom === 'in' ? 1.25 : 0.8)));
                entry.chart.instance.setOption({ series: [{ zoom: entry.zoom }] });
            }
        } else if (event.target.closest('[data-wf-png]')) {
            savePng(section, index);
        }
    });

    els.modal?.addEventListener('hidden.bs.modal', disposeDiagrams);

    function renderWorkflows() {
        disposeDiagrams();
        const data = catalog.data(catalog.state, 'workflows') || {};
        const query = els.viewSearch.value.trim().toLowerCase();
        const has = (...values) => !query || values.some((v) => String(v ?? '').toLowerCase().includes(query));
        const statuses = new Map((data.statuses || []).map((s) => [s.id, s]));
        const status = (id) => statuses.get(id) || { id: id, name: id, category: 'undefined' };
        const types = data.issueTypes || [];
        const schemes = data.schemes || [];
        const workflows = data.workflows || [];

        // Issue type → workflow, per scheme (the scheme's own mapping, else its default).
        const typeRows = [];
        const usedBy = new Map();
        schemes.forEach((scheme) => {
            types.forEach((type) => {
                const mapped = scheme.issueTypes?.[type.id];
                const workflow = mapped || scheme.defaultWorkflow;
                if (!workflow) return;
                const list = usedBy.get(workflow) || [];
                if (!list.includes(type.name)) list.push(type.name);
                usedBy.set(workflow, list);
                if (has(scheme.name, type.name, workflow)) {
                    typeRows.push([escapeHtml(scheme.name), escapeHtml(type.name), escapeHtml(workflow), escapeHtml(mapped ? text['Wf.Mapped'] : text['Wf.Default'])]);
                }
            });
        });

        const summary = fmt(text['Wf.Summary'], number(schemes.length), number(workflows.length), number(data.projectsRead || 0),
            number(data.projectsTotal || 0), number(Object.keys(data.projects || {}).length));
        const schemeNotes = schemes.map((s) => `<li>${escapeHtml(fmt(text['Wf.SchemeProjects'], s.name, number(s.totalProjects ?? s.projects.length), s.projects.join(', ')))}</li>`).join('');

        const shown = workflows
            .filter((w) => has(w.name, w.displayName, ...(usedBy.get(w.name) || []), ...w.statuses.map((id) => status(id).name), ...w.transitions.map((t) => t.name)));
        const diagram = wfView === 'diagram';
        const sections = shown.map((w, index) => {
            const steps = w.transitions.map((t) => [pill(status(t.from)), escapeHtml(t.name), pill(status(t.to))]);
            const used = usedBy.get(w.name) || [];
            const icon = (name) => (window.Toolbox?.icon ? window.Toolbox.icon(name, 16) : '');
            const tool = (attr, name, label) => `<button type="button" class="btn btn-outline-secondary btn-sm jc-wf-tool" ${attr} aria-label="${escapeHtml(label)}" title="${escapeHtml(label)}" ${diagram ? '' : 'hidden'}>${icon(name)}</button>`;
            return `<section class="jc-wf-item" data-wf-index="${index}">`
                + '<div class="jc-wf-head">'
                + `<div><h4 class="jc-wf-name">${escapeHtml(w.displayName || w.name)}</h4>`
                + `<p class="jc-wf-used">${escapeHtml(used.length ? fmt(text['Wf.UsedBy'], used.join(', ')) : text['Wf.Unused'])}</p>`
                + (w.description ? `<p class="jc-wf-used">${escapeHtml(w.description)}</p>` : '') + '</div>'
                + '<div class="jc-wf-tools">'
                + `<div class="btn-group btn-group-sm" role="group" aria-label="${escapeHtml(text['Wf.ViewAs'])}">`
                + `<button type="button" class="btn btn-outline-secondary" data-wf-view="matrix" aria-pressed="${wfView === 'matrix'}">${icon('layout-grid')}<span>${escapeHtml(text['Wf.Matrix'])}</span></button>`
                + `<button type="button" class="btn btn-outline-secondary" data-wf-view="diagram" aria-pressed="${diagram}">${icon('workflow')}<span>${escapeHtml(text['Wf.Diagram'])}</span></button>`
                + `<button type="button" class="btn btn-outline-secondary" data-wf-view="table" aria-pressed="${wfView === 'table'}">${icon('list')}<span>${escapeHtml(text['Wf.Table'])}</span></button>`
                + '</div>'
                + tool('data-wf-zoom="in"', 'zoom-in', text['Wf.ZoomIn']) + tool('data-wf-zoom="out"', 'zoom-out', text['Wf.ZoomOut'])
                + tool('data-wf-zoom="fit"', 'maximize', text['Wf.Fit']) + tool('data-wf-png', 'download', text['Wf.SavePng'])
                + '</div></div>'
                + `<p class="jc-wf-label">${escapeHtml(text['Wf.Statuses'])}</p><div class="jc-wf-statuses">`
                + w.statuses.map((id) => statusButton(status(id))).join('') + '</div>'
                + `<p class="jc-wf-steps-note" data-wf-steps aria-live="polite">${escapeHtml(text['Wf.PickStatus'])}</p>`
                + `<div class="jc-wf-diagram-wrap" data-wf-diagram ${diagram ? '' : 'hidden'}><div class="jc-wf-diagram" data-wf-chart></div></div>`
                + `<div data-wf-matrix ${wfView === 'matrix' ? '' : 'hidden'}>${w.transitions.length ? matrix(w, status) : `<p class="jc-wf-used">${escapeHtml(text['Wf.NoSteps'])}</p>`}</div>`
                + `<div data-wf-table ${wfView === 'table' ? '' : 'hidden'}>`
                + (steps.length ? table([text['Wf.From'], text['Wf.Step'], text['Wf.To']], steps, w.transitions.map((t) => t.from)) : `<p class="jc-wf-used">${escapeHtml(text['Wf.NoSteps'])}</p>`)
                + '</div></section>';
        });

        const missing = (data.missing || []).length ? `<p class="jc-view-note">${escapeHtml(fmt(text['Wf.Missing'], data.missing.join(', ')))}</p>` : '';
        els.viewTitle.textContent = fmt(text.ViewTitle, kindName('workflows'), number(workflows.length));
        els.viewBody.innerHTML = `<div class="jc-wf"><p class="jc-note">${escapeHtml(summary)}</p><ul class="jc-wf-schemes">${schemeNotes}</ul>${missing}`
            + `<h3 class="jc-wf-title">${escapeHtml(text['Wf.TypesTitle'])}</h3>`
            + (typeRows.length ? table([text['Wf.Scheme'], text['Wf.IssueType'], text['Wf.Workflow'], text['Wf.Source']], typeRows) : `<p class="jc-wf-used">${escapeHtml(text.SearchEmpty)}</p>`)
            + `<h3 class="jc-wf-title">${escapeHtml(text['Wf.WorkflowsTitle'])}</h3>`
            + (sections.length ? sections.join('') : `<p class="jc-wf-used">${escapeHtml(text.SearchEmpty)}</p>`) + '</div>';
        els.viewNote.textContent = '';
        wfStates = shown.map((w) => ({ workflow: w, layout: layoutOf(w), zoom: 1, picked: null, chart: null }));
        drawDiagrams();
    }

    function renderView() {
        if (!viewing) return;
        if (viewing === 'workflows') {
            renderWorkflows();
            return;
        }
        const cols = columns(viewing);
        const query = els.viewSearch.value.trim().toLowerCase();
        const all = rowsOf(viewing);
        const matches = query
            ? all.filter((x) => cols.some(([, get]) => String(get(x) ?? '').toLowerCase().includes(query)))
            : all;
        const shown = matches.slice(0, MAX_ROWS);
        els.viewTitle.textContent = fmt(text.ViewTitle, kindName(viewing), number(all.length));
        els.viewBody.innerHTML = shown.length
            ? '<table class="jc-table"><thead><tr>' + cols.map(([label]) => `<th scope="col">${escapeHtml(label)}</th>`).join('') + '</tr></thead><tbody>'
                + shown.map((x) => '<tr>' + cols.map(([, get]) => `<td>${escapeHtml(get(x))}</td>`).join('') + '</tr>').join('')
                + '</tbody></table>'
            : `<div class="tbx-empty"><p class="tbx-empty-text">${escapeHtml(text.SearchEmpty)}</p></div>`;
        els.viewNote.textContent = matches.length > MAX_ROWS ? fmt(text.ShowingFirst, number(MAX_ROWS)) : '';
    }

    els.viewSearch.addEventListener('input', renderView);

    // ------------------------------------------------------------------ wiring

    els.syncAll.addEventListener('click', () => run(kinds));

    els.about.addEventListener('click', () => {
        els.note.hidden = !els.note.hidden;
        els.about.setAttribute('aria-expanded', String(!els.note.hidden));
    });

    els.pickProjects.addEventListener('click', () => {
        window.bootstrap?.Tab.getOrCreateInstance(els.settingsTab).show();
        if (boxes.projects?.focus) boxes.projects.focus();
        else els.versionProjects.focus();
    });

    // "5 minutes ago" moves on while the page stays open.
    window.setInterval(() => {
        if (!catalog.state) return;
        renderTimes(catalog.state);
        if (!busy) renderSummary(catalog.state);
    }, 60000);

    root.querySelectorAll('[data-jc-kind]').forEach((row) => {
        const kind = row.dataset.jcKind;
        row.querySelector('[data-jc-sync]').addEventListener('click', () => run([kind]));
        row.querySelector('[data-jc-view]').addEventListener('click', () => {
            viewing = kind;
            els.viewSearch.value = '';
            renderView();
            window.bootstrap?.Modal.getOrCreateInstance(els.modal).show();
        });
    });

    window.addEventListener('toolbox:jira-catalog', (event) => render(event.detail));

    catalog.ensure().then(render).catch(() => {
        els.summary.textContent = text.LoadFailed;
        els.syncAll.disabled = false;
        root.querySelectorAll('[data-jc-sync]').forEach((button) => { button.disabled = false; });
    });
})(window, document);
