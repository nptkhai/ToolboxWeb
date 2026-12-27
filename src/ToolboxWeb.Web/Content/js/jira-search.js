// Issue search (/search.html, Views/JiraSearch/Index.cshtml): anybody's issues by key, words, filters or JQL.
// - Jira is asked only when a search runs (POST /JiraSearch/Run): the button, Enter, a quick or kept
//   search, a filter that was changed, or an address that holds a search. Opening the page asks nothing.
// - What a search is, the quick ones and what is kept in this browser is in jira-search-rules.js; the
//   JQL is written on the server (Services/JiraSearchQuery.cs).
// - The lists of the filters come from the Jira catalogs (jira-catalog.js).
// - The person's own subtasks can be logged on and moved with the Requests screen's dialogs
//   (jira-worklog.js, jira-move.js), always confirmed; other people's issues are only read.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-se-page]');
    const J = window.ToolboxJira;
    const catalog = window.ToolboxJiraCatalog;
    const rules = window.ToolboxJiraSearchRules;
    const requestRules = window.ToolboxJiraRequestRules;
    if (!root || !J || !catalog || !rules || !requestRules) return;

    const config = J.parseJsonScript('jira-search-config') || {};
    const text = config.text || {};
    const find = (name) => root.querySelector(`[data-se-${name}]`);
    const els = {
        form: find('form'), modes: Array.from(root.querySelectorAll('[data-se-mode]')), simple: find('simple'), text: find('text'), jqlBox: find('jql-box'), jql: find('jql'), jqlTools: find('jql-tools'),
        jiraFilter: find('jira-filter'), jqlFormat: find('jql-format'), run: find('run'), filters: find('filters'), filterChips: find('filter-chips'), states: Array.from(root.querySelectorAll('[data-se-state-value]')),
        clear: find('clear'), filtersToggle: find('filters-toggle'), filtersText: find('filters-text'), quick: find('quick'), save: find('save'), mine: find('mine'), problem: find('problem'), notes: find('notes'), start: find('start'), savedList: find('saved-list'), recentList: find('recent-list'),
        results: find('results'), count: find('count'), refine: find('refine'), groupText: find('group-text'), groups: find('groups'), columns: find('columns'), exportButton: find('export'),
        status: find('status'), grid: find('grid'), jqlUsed: root.querySelector('[data-jira-jql-block]')
    };
    const saveModal = document.getElementById('se-save-modal');

    // Dialogs paint under the backdrop inside .app-shell: this one lives in <body>.
    const host = document.createElement('div');
    host.className = 'content-area tbx-modal-host';
    host.appendChild(saveModal);
    document.body.appendChild(host);

    const PAGE_SIZE = 50;
    const SHOWN_OPTIONS = 200;
    J.grid.waitingLabel = text.Waiting || '';

    const state = {
        search: rules.empty(),   // what the form holds
        ran: null,               // the search the result belongs to
        kept: readKept(),
        status: 'idle',          // idle | loading | ready | error
        error: '',
        result: null,            // the answer without its issues
        issues: [],
        chips: new Set(),
        selected: null,
        token: 0,
        unsaved: false
    };
    let table = null;

    // ------------------------------------------------------------------ helpers

    const esc = J.escapeHtml;
    const fmt = J.template;
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
    const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
    const notify = (message, tone) => window.Toolbox?.notify?.(message, tone || 'info');
    const locale = window.Toolbox?.format?.locale || 'vi-VN';
    const plain = (value) => String(value || '').toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd');
    const isoToday = () => J.dates.formatIsoDate(J.dates.today());

    function readKept() {
        try {
            return rules.readKept(JSON.parse(window.localStorage.getItem(config.storageKey) || 'null'));
        } catch (error) {
            return rules.readKept(null);
        }
    }

    function keep() {
        try {
            window.localStorage.setItem(config.storageKey, JSON.stringify(state.kept));
        } catch (error) {
            // Full or blocked: said once, the page goes on.
            if (!state.unsaved) notify(text.Storage, 'warning');
            state.unsaved = true;
        }
    }

    // ------------------------------------------------------------------ the lists of the filters

    const byText = (a, b) => a.text.localeCompare(b.text, locale);
    const distinct = (items) => Array.from(new Map(items.filter((x) => x.value).map((x) => [x.value, x])).values());

    /** What a filter offers: [{ value, text, short? }]. */
    function optionsOf(name) {
        const items = (kind) => catalog.items(catalog.state, kind);
        const people = () => distinct(items('users').map((x) => ({ value: x.name, text: x.displayName || x.name }))).sort(byText);
        switch (name) {
            case 'projects': return items('projects').map((x) => ({ value: x.key, text: `${x.key} · ${x.name}`, short: x.key }));
            case 'statuses': return distinct(items('statuses').map((x) => ({ value: String(x.name).trim(), text: String(x.name).trim() }))).sort(byText);
            case 'types': return distinct(items('issuetypes').map((x) => ({ value: String(x.name).trim(), text: String(x.name).trim() }))).sort(byText);
            case 'subTaskTypes': return distinct(items('subtasktypes').map((x) => ({ value: String(x), text: String(x) })));
            case 'assignees': return [{ value: rules.ME, text: text.Me }, { value: rules.NOBODY, text: text.Nobody }].concat(people());
            case 'reporters': return [{ value: rules.ME, text: text.Me }].concat(people());
            default: return [];
        }
    }

    const labelOf = (name, value) => {
        const own = optionsOf(name).find((x) => x.value === value);
        return own ? own.short || own.text : value;
    };

    function dueText(search) {
        if (search.due !== 'range') return text['Due.' + search.due];
        const [from, to] = [search.dueFrom, search.dueTo].map((day) => (day ? J.displayDate(day) : ''));
        return from && to ? fmt(text['Due.Between'], from, to) : from ? fmt(text['Due.Since'], from) : fmt(text['Due.Until'], to);
    }

    /** A search in words, for the kept ones: "“xuất excel” · Dự án: HUFI · Chưa xong". */
    function describe(search) {
        if (search.mode === 'jql') return 'JQL: ' + search.jql.replace(/\s+/g, ' ');
        const parts = search.text ? [`“${search.text}”`] : [];
        rules.LISTS.forEach((name) => {
            if (search[name].length) parts.push(`${text['Filter.' + name]}: ${search[name].map((value) => labelOf(name, value)).join(', ')}`);
        });
        if (search.state) parts.push(text['State.' + search.state]);
        if (search.due) parts.push(`${text['Filter.due']}: ${dueText(search)}`);
        if (search.updatedDays) parts.push(`${text['Filter.updated']}: ${text['Updated.' + search.updatedDays]}`);
        return parts.join(' · ');
    }

    // ------------------------------------------------------------------ the form

    /** The two text boxes are read when they are needed; everything else is in state.search at once. */
    function readTexts() {
        state.search = rules.normalise(Object.assign({}, state.search, { text: els.text.value, jql: els.jql.value }));
        return state.search;
    }

    function setSearch(search) {
        state.search = rules.normalise(search);
        els.text.value = state.search.text;
        els.jql.value = state.search.jql;
        renderForm();
    }

    const FILTERS = rules.LISTS.concat('due', 'updated');

    function chipText(name) {
        const { search } = state;
        const label = text['Filter.' + name];
        if (name === 'due') return search.due ? `${label}: ${dueText(search)}` : label;
        if (name === 'updated') return search.updatedDays ? `${label}: ${text['Updated.' + search.updatedDays]}` : label;
        const values = search[name];
        return values.length ? `${label}: ${labelOf(name, values[0])}${values.length > 1 ? ' +' + (values.length - 1) : ''}` : label;
    }

    const isSet = (name) => (name === 'due' ? Boolean(state.search.due) : name === 'updated' ? state.search.updatedDays > 0 : state.search[name].length > 0);

    /** Drawn once: a list that is open must not go away while something in it is ticked. */
    function buildFilterChips() {
        els.filterChips.innerHTML = FILTERS.map((name) => `<div class="dropdown" data-se-filter="${name}">`
            + '<button type="button" class="tbx-chip" data-bs-toggle="dropdown" data-bs-auto-close="outside" aria-expanded="false" aria-pressed="false"><span class="se-chip-text"></span>' + icon('chevron-down', 14) + '</button>'
            + `<div class="dropdown-menu se-menu" role="group" aria-label="${esc(text['Filter.' + name])}"></div></div>`).join('');
        els.filterChips.querySelectorAll('[data-se-filter]').forEach((box) => {
            const name = box.dataset.seFilter;
            let before = '';
            box.addEventListener('show.bs.dropdown', () => {
                before = JSON.stringify(state.search);
                drawMenu(name, box.querySelector('.se-menu'));
            });
            box.addEventListener('shown.bs.dropdown', () => box.querySelector('.se-menu input')?.focus());
            box.addEventListener('hide.bs.dropdown', (event) => {
                // The calendar of a date box opens outside the menu.
                if (event.clickEvent?.composedPath?.().some((el) => el.classList?.contains('k-animation-container') || el.classList?.contains('k-calendar'))) event.preventDefault();
            });
            box.addEventListener('hidden.bs.dropdown', () => {
                const menu = box.querySelector('.se-menu');
                if (window.kendo?.destroy) window.kendo.destroy(menu);
                menu.innerHTML = '';
                if (JSON.stringify(state.search) !== before) filtersChanged();
            });
        });
    }

    /** A changed filter searches at once; with nothing left to ask, the last result goes away. */
    function filtersChanged() {
        renderForm();
        if (!rules.isEmpty(readTexts())) run();
    }

    function drawMenu(name, menu) {
        if (name === 'due') drawDue(menu);
        else if (name === 'updated') {
            const options = [0].concat(rules.UPDATED);
            menu.innerHTML = options.map((days) => radio('se-updated', days, days ? text['Updated.' + days] : text.Any, state.search.updatedDays === days)).join('');
            menu.onchange = (event) => {
                state.search = rules.normalise(Object.assign({}, state.search, { updatedDays: Number(event.target.value) }));
                renderChipTexts();
            };
        } else drawList(name, menu);
    }

    const radio = (group, value, label, on) => `<label class="se-option"><input class="form-check-input" type="radio" name="${group}" value="${esc(value)}" ${on ? 'checked' : ''} /><span>${esc(label)}</span></label>`;

    function drawList(name, menu) {
        const options = optionsOf(name);
        // Something picked that the catalog does not know (a kept search, another account) can still be taken off.
        state.search[name].filter((value) => !options.some((x) => x.value === value)).forEach((value) => options.unshift({ value, text: value }));
        const known = options.length > (name === 'assignees' ? 2 : name === 'reporters' ? 1 : 0);
        menu.innerHTML = (options.length > 8 ? `<div class="tbx-search se-menu-find">${icon('search')}<input class="form-control" type="search" autocomplete="off" aria-label="${esc(text['Filter.Find'])}" placeholder="${esc(text['Filter.Find'])}" data-se-find /></div>` : '')
            + '<div class="se-options" data-se-options></div>'
            + (known ? '' : `<p class="se-menu-note">${esc(text['Filter.NoCatalog'])} <a href="${esc(config.catalogUrl)}">${esc(text.OpenCatalogs || '')}</a></p>`)
            + `<div class="se-menu-foot"><button type="button" class="btn btn-link btn-sm" data-se-none>${esc(text['Filter.None'])}</button></div>`;
        const list = menu.querySelector('[data-se-options]');
        const findBox = menu.querySelector('[data-se-find]');
        const none = menu.querySelector('[data-se-none]');
        const draw = () => {
            const words = plain(findBox?.value).split(/\s+/).filter(Boolean);
            const picked = new Set(state.search[name]);
            // What is picked stands on top while nothing is typed.
            const found = options.filter((x) => words.every((word) => plain(x.text + ' ' + x.value).includes(word)));
            const ordered = words.length ? found : found.filter((x) => picked.has(x.value)).concat(found.filter((x) => !picked.has(x.value)));
            list.innerHTML = ordered.slice(0, SHOWN_OPTIONS).map((x) => `<label class="se-option"><input class="form-check-input" type="checkbox" value="${esc(x.value)}" ${picked.has(x.value) ? 'checked' : ''} /><span>${esc(x.text)}</span></label>`).join('')
                || `<p class="se-menu-note">${esc(text['Filter.NoMatch'])}</p>`;
            if (ordered.length > SHOWN_OPTIONS) list.insertAdjacentHTML('beforeend', `<p class="se-menu-note">${esc(fmt(text['Filter.TooMany'], number(SHOWN_OPTIONS), number(ordered.length)))}</p>`);
            none.disabled = !picked.size;
        };
        draw();
        findBox?.addEventListener('input', draw);
        findBox?.addEventListener('keydown', (event) => {
            if (event.key !== 'Enter') return;
            // Enter ticks the first one found.
            event.preventDefault();
            list.querySelector('input')?.click();
        });
        list.onchange = (event) => {
            const { value, checked } = event.target;
            const values = state.search[name].filter((x) => x !== value);
            state.search = rules.normalise(Object.assign({}, state.search, { [name]: checked ? values.concat(value) : values }));
            none.disabled = !state.search[name].length;
            renderChipTexts();
        };
        none.addEventListener('click', () => {
            state.search = rules.normalise(Object.assign({}, state.search, { [name]: [] }));
            draw();
            renderChipTexts();
        });
    }

    function drawDue(menu) {
        const { search } = state;
        menu.innerHTML = [''].concat(rules.DUES).map((due) => radio('se-due', due, due ? text['Due.' + due] : text.Any, search.due === due)).join('')
            + `<div class="se-range" data-se-range ${search.due === 'range' ? '' : 'hidden'}>`
            + ['From', 'To'].map((end) => `<div class="tbx-field"><label class="tbx-field-label" for="se-due-${end}">${esc(text['Due.' + end])}</label><input class="form-control" id="se-due-${end}" autocomplete="off" data-se-day="due${end}" /></div>`).join('')
            + '<p class="tbx-field-error" data-se-range-error></p></div>';
        const range = menu.querySelector('[data-se-range]');
        const problem = menu.querySelector('[data-se-range-error]');
        const $ = window.jQuery;
        const days = { dueFrom: search.dueFrom, dueTo: search.dueTo };
        const take = () => {
            const wrong = days.dueFrom && days.dueTo && days.dueFrom > days.dueTo;
            problem.textContent = wrong ? text['Due.Order'] : '';
            if (!wrong) state.search = rules.normalise(Object.assign({}, state.search, { due: 'range' }, days));
            renderChipTexts();
        };
        range.querySelectorAll('[data-se-day]').forEach((input) => {
            const name = input.dataset.seDay;
            if ($?.fn?.kendoDatePicker) {
                if (window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                $(input).kendoDatePicker({
                    format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy', value: J.dates.parseIsoDate(days[name]),
                    change() {
                        days[name] = this.value() ? J.dates.formatIsoDate(this.value()) : '';
                        take();
                    }
                });
            } else {
                input.type = 'date';
                input.value = days[name];
                input.addEventListener('change', () => { days[name] = input.value; take(); });
            }
        });
        menu.onchange = (event) => {
            if (event.target.name !== 'se-due') return;
            range.hidden = event.target.value !== 'range';
            if (event.target.value === 'range') {
                if (!days.dueFrom && !days.dueTo) range.querySelector('input').focus();
                take();
            } else {
                state.search = rules.normalise(Object.assign({}, state.search, { due: event.target.value }));
                renderChipTexts();
            }
        };
    }

    function renderChipTexts() {
        els.filterChips.querySelectorAll('[data-se-filter]').forEach((box) => {
            const chip = box.querySelector('.tbx-chip');
            chip.querySelector('.se-chip-text').textContent = chipText(box.dataset.seFilter);
            chip.setAttribute('aria-pressed', String(isSet(box.dataset.seFilter)));
        });
        const count = rules.filterCount(state.search);
        els.clear.hidden = !count;
        els.filtersText.textContent = count ? `${els.filtersText.dataset.label} (${number(count)})` : els.filtersText.dataset.label;
    }

    function renderForm() {
        const { search } = state;
        const jql = search.mode === 'jql';
        els.modes.forEach((button) => button.setAttribute('aria-pressed', String(button.dataset.seMode === search.mode)));
        els.simple.hidden = els.filters.hidden = els.filtersToggle.hidden = jql;
        els.jqlBox.hidden = els.jqlTools.hidden = !jql;
        els.states.forEach((button) => button.setAttribute('aria-pressed', String(button.dataset.seStateValue === search.state)));
        renderChipTexts();
        renderQuick();
    }

    // ------------------------------------------------------------------ quick and kept searches

    function renderQuick() {
        const now = state.ran || state.search;
        const chip = (kind, id, label, search, glyph) => `<button type="button" class="tbx-chip" data-se-${kind}="${esc(id)}" aria-pressed="${rules.same(search, now)}" title="${esc(describe(search))}">${glyph}<span class="se-chip-text">${esc(label)}</span></button>`;
        els.quick.innerHTML = rules.PRESETS.map((preset) => chip('preset', preset.id, text['Preset.' + preset.id], preset.search, '')).join('')
            + state.kept.saved.filter((x) => x.pinned).map((x) => chip('saved', x.id, x.name, x.search, icon('pin', 12))).join('');
        els.save.disabled = rules.isEmpty(readTexts());
    }

    function savedHtml(saved) {
        if (!saved.length) return `<p class="se-quiet">${esc(text['Saved.Empty'])}</p>`;
        return '<ul class="se-kept">' + saved.map((x) => {
            const pinText = text[x.pinned ? 'Saved.Unpin' : 'Saved.Pin'];
            return `<li><button type="button" class="se-kept-open" data-se-saved="${esc(x.id)}"><strong>${esc(x.name)}</strong><span>${esc(describe(x.search))}</span></button>`
                + `<button type="button" class="btn tbx-icon-button" data-se-pin="${esc(x.id)}" aria-pressed="${x.pinned}" aria-label="${esc(pinText + ': ' + x.name)}" title="${esc(pinText)}">${icon(x.pinned ? 'pin-off' : 'pin', 14)}</button>`
                + `<button type="button" class="btn tbx-icon-button is-danger" data-se-delete="${esc(x.id)}" aria-label="${esc(text['Saved.Delete'] + ': ' + x.name)}" title="${esc(text['Saved.Delete'])}">${icon('trash-2', 14)}</button></li>`;
        }).join('') + '</ul>';
    }

    const recentHtml = (recent) => (recent.length ? '<ul class="se-kept">' + recent.map((search, i) => `<li><button type="button" class="se-kept-open" data-se-recent="${i}"><span>${esc(describe(search))}</span></button></li>`).join('') + '</ul>'
        : `<p class="se-quiet">${esc(text['Recent.Empty'])}</p>`);

    function renderKept() {
        const { saved, recent } = state.kept;
        els.savedList.innerHTML = savedHtml(saved);
        els.recentList.innerHTML = recentHtml(recent);
        els.mine.innerHTML = `<h3 class="se-start-title">${esc(root.querySelector('[data-se-start] h2').textContent)}</h3>${savedHtml(saved)}<h3 class="se-start-title">${esc(root.querySelectorAll('[data-se-start] h2')[1].textContent)}</h3>${recentHtml(recent)}`;
        renderQuick();
    }

    function runKept(search) {
        window.bootstrap?.Dropdown.getInstance(root.querySelector('[data-se-mine-button]'))?.hide();
        setSearch(search);
        run();
    }

    root.addEventListener('click', async (event) => {
        const at = (name) => event.target.closest(`[data-se-${name}]`);
        const saved = (id) => state.kept.saved.find((x) => x.id === id);
        if (at('preset')) return void runKept(rules.PRESETS.find((x) => x.id === at('preset').dataset.sePreset).search);
        if (at('pin')) {
            const id = at('pin').dataset.sePin;
            const inMenu = Boolean(at('mine'));
            state.kept.saved = rules.pin(state.kept.saved, id);
            keep();
            renderKept();
            (inMenu ? els.mine : els.savedList).querySelector(`[data-se-pin="${CSS.escape(id)}"]`)?.focus();
            return;
        }
        if (at('delete')) {
            const own = saved(at('delete').dataset.seDelete);
            if (!own || !await window.Toolbox.confirm({ title: text['Saved.DeleteTitle'], message: fmt(text['Saved.DeleteAsk'], own.name), okText: text['Saved.Delete'] })) return;
            state.kept.saved = rules.remove(state.kept.saved, own.id);
            keep();
            renderKept();
            return;
        }
        if (at('saved')) return void (saved(at('saved').dataset.seSaved) && runKept(saved(at('saved').dataset.seSaved).search));
        if (at('recent')) return void runKept(state.kept.recent[Number(at('recent').dataset.seRecent)]);
        if (at('retry')) return void run();
        if (at('use-jql')) {
            setSearch({ mode: 'jql', jql: els.text.value });
            run();
        }
    });

    const saveName = saveModal.querySelector('[data-se-save-name]');
    const saveHint = saveModal.querySelector('[data-se-save-hint]');
    const nameTaken = () => state.kept.saved.find((x) => x.name.toLowerCase() === saveName.value.trim().toLowerCase());
    function hintName() {
        saveHint.classList.remove('is-error');
        saveHint.textContent = nameTaken() ? text['Saved.Replaces'] : '';
        saveName.removeAttribute('aria-invalid');
    }
    function openSave() {
        if (rules.isEmpty(readTexts())) return void notify(text.NothingAsked);
        const same = state.kept.saved.find((x) => rules.same(x.search, state.search));
        saveModal.querySelector('[data-se-save-what]').textContent = describe(state.search);
        saveName.value = same ? same.name : '';
        saveModal.querySelector('[data-se-save-pin]').checked = Boolean(same?.pinned);
        hintName();
        window.bootstrap?.Modal.getOrCreateInstance(saveModal).show();
    }
    els.save.addEventListener('click', openSave);
    saveName.addEventListener('input', hintName);
    saveModal.addEventListener('shown.bs.modal', () => saveName.select());
    saveModal.querySelector('[data-se-save-form]').addEventListener('submit', (event) => {
        event.preventDefault();
        const name = saveName.value.trim();
        const full = state.kept.saved.length >= rules.MAX_SAVED && !nameTaken();
        if (!name || full) {
            saveHint.classList.add('is-error');
            saveHint.textContent = full ? fmt(text['Saved.Full'], number(rules.MAX_SAVED)) : text['Saved.NameNeeded'];
            saveName.setAttribute('aria-invalid', 'true');
            saveName.focus();
            return;
        }
        const wantsPin = saveModal.querySelector('[data-se-save-pin]').checked;
        state.kept.saved = rules.save(state.kept.saved, name, state.search, Date.now().toString(36));
        const own = state.kept.saved.find((x) => x.name.toLowerCase() === name.toLowerCase());
        if (own.pinned !== wantsPin) state.kept.saved = rules.pin(state.kept.saved, own.id);
        keep();
        renderKept();
        window.bootstrap?.Modal.getInstance(saveModal)?.hide();
        notify(fmt(text['Saved.Done'], name), 'success');
    });

    // ------------------------------------------------------------------ running a search

    async function run() {
        const search = readTexts();
        els.problem.textContent = '';
        if (rules.isEmpty(search)) {
            els.problem.textContent = text.NothingAsked;
            (search.mode === 'jql' ? els.jql : els.text).focus();
            return;
        }
        const token = ++state.token;
        state.status = 'loading';
        state.ran = search;
        drawer.close();
        renderQuick();
        renderResults();
        try {
            const answer = await J.request(config.runUrl, Object.assign({ advanced: search.mode === 'jql' }, search), config);
            if (token !== state.token) return;
            const { issues, ...result } = answer;
            state.issues = issues;
            state.result = result;
            state.status = 'ready';
            state.chips.clear();
            state.selected = null;
            state.kept.recent = rules.remember(state.kept.recent, search);
            keep();
            renderKept();
            const url = window.location.pathname + rules.toQuery(search);
            window.history.replaceState(window.history.state, '', url);
            window.Toolbox?.screenFrame?.setUrl?.(url);
        } catch (error) {
            if (token !== state.token) return;
            state.status = 'error';
            state.error = error?.message || text.Failed;
        }
        renderResults();
    }

    // ------------------------------------------------------------------ status changes and work logs

    const isMine = (issue) => rules.REFINE.mine(issue, state.result?.me);
    const byKey = (key) => state.issues.find((x) => x.key === key) || null;
    const rowElement = (key) => (table && table.getRow(key) ? table.getRow(key).getElement() : null);

    /** Rows as Jira has them now; what only the search read stays. */
    function applyIssues(fresh) {
        const next = new Map(fresh.map((issue) => [issue.key, issue]));
        state.issues = state.issues.map((old) => (next.has(old.key) ? Object.assign({}, old, next.get(old.key), { created: old.created, subTaskType: old.subTaskType, subtaskCount: old.subtaskCount }) : old));
        if (table) table.updateData(state.issues.filter((x) => next.has(x.key)).map(rowOf)).then(() => { applyChips(); mark(state.selected); });
        renderHead();
        const open = drawer.id && byKey(drawer.id);
        if (open && next.has(open.key)) drawer.update({ issue: open });
    }

    let menu = null;

    const mover = window.ToolboxJiraMove.create({
        onDone(results) {
            results.forEach((r) => drawer.view.renew('issue', r.key));
            applyIssues(results.filter((r) => r.issue).map((r) => r.issue));
        },
        onLive(key) {
            if (drawer.issue && (drawer.issue.key === key || drawer.issue.parent === key)) drawer.redraw();
            logTime.onLive(key);
            if (menu?.key === key && mover.menuOpen()) openMenu(byKey(key), menu.x, menu.y, menu.origin);
        }
    });

    const choicesOf = (issues) => requestRules.moveChoices(issues, (issue) => {
        const routes = mover.routesFor(issue);
        if (routes) return routes;
        mover.loadLive(issue);
        return mover.live.get(issue.key)?.status === 'error' ? [] : null;
    })?.map((choice) => Object.assign(choice, { label: choice.skipped.length ? fmt(text['Bulk.Some'], choice.name, number(choice.rows.length), number(issues.length)) : choice.name })) ?? null;

    const moveOnly = (choice) => mover.start({ rows: choice.rows, parents: choice.parents, skipped: choice.skipped.map(({ issue, reason }) => ({ issue, reason: text['Skip.' + reason] })) });

    const logTime = window.ToolboxJiraWorklog.create({
        config, mover, choicesFor: choicesOf, onMoveOnly: moveOnly,
        onLogged(keys, times) {
            applyIssues(state.issues.filter((x) => times.has(x.key)).map((x) => Object.assign({}, x, { spentSeconds: times.get(x.key).spentSeconds, loggedHours: times.get(x.key).spentSeconds / 3600 })));
            keys.forEach((key) => drawer.view.forget('timeline', key));
        },
        others: (keys) => state.issues.filter((x) => x.subtask && isMine(x) && x.statusCategory !== 'done' && !keys.includes(x.key)),
        parentsReady: async () => []
    });

    const canLog = (issue) => Boolean(issue?.subtask) && isMine(issue);
    const startLog = (issue) => logTime.open({ issues: [issue], today: isoToday() });

    /** Finishing a subtask asks for its hours first, as on the Requests screen. */
    function startChoice(choice) {
        if (requestRules.asksForLog(choice) && choice.rows.every((x) => x.issue.subtask)) logTime.open({ issues: choice.rows.map((x) => x.issue), today: isoToday(), choice });
        else moveOnly(choice);
    }

    function openMenu(issue, x, y, origin) {
        if (!issue) return;
        menu = { key: issue.key, x, y, origin };
        mover.openMenu({
            key: issue.key, x, y, origin, onPick: startChoice, choices: isMine(issue) ? choicesOf([issue]) : undefined,
            extra: canLog(issue) ? [{ label: text['Menu.log'], icon: 'clock', run: () => startLog(issue) }] : []
        });
    }

    const drawer = window.ToolboxJiraDrawer.create({
        config, mover, mine: isMine, onLog: startLog, onPick: startChoice,
        siblings: { here: (key) => Boolean(byKey(key)), open: select },
        onClose: () => mark(null)
    });

    // ------------------------------------------------------------------ the result

    const lateText = (issue) => (issue.daysLate > 0 ? `<span class="jira-late">${esc(fmt(text['Tag.late'], number(issue.daysLate)))}</span>` : '');

    /** How late stands under the date, so the column stays narrow. */
    function dueCell(cell) {
        const issue = cell.getRow().getData();
        const date = issue.dueDate ? J.displayDate(issue.dueDate) : '-';
        return `<span class="se-due"><span class="${issue.daysLate > 0 ? 'jira-overdue' : ''}">${esc(date)}</span>${lateText(issue)}</span>`;
    }

    /** On a phone a row is a card; the rest of the columns is one tap away, in the panel. */
    function cardCell(cell) {
        const issue = cell.getRow().getData();
        const facts = [issue.assignee || text.Unassigned, issue.dueDate ? J.displayDate(issue.dueDate) : text.NoDue, issue.estimateHours ? J.displayHours(issue.estimateHours) : ''].filter(Boolean);
        return `<span class="se-card"><span class="se-card-top">${J.keyLink(issue.key, config.browseBase, text.OpenInJira)}${J.statusPill(issue.status, issue.statusTone)}${lateText(issue)}</span>`
            + `<span class="se-title">${esc(issue.summary)}</span><span class="se-card-facts">${esc(facts.join(' · '))}</span></span>`;
    }

    const COLUMN = {
        key: { field: 'key', width: 112, formatter: (cell) => J.keyLink(cell.getValue(), config.browseBase, text.OpenInJira) },
        summary: { field: 'summary', hozAlign: 'left', minWidth: 180, widthGrow: 4, variableHeight: true, formatter: (cell) => `<span class="se-title">${esc(cell.getValue())}</span>` },
        status: { field: 'status', width: 150, formatter: J.grid.formatters.status },
        type: { field: 'issueType', width: 120, formatter: J.grid.formatters.text },
        subTaskType: { field: 'subTaskType', width: 150, formatter: J.grid.formatters.text },
        priority: { field: 'priority', width: 124, sorter: (a, b) => rank(a) - rank(b), formatter: (cell) => (cell.getValue() ? `<span class="wf-prio ${J.priorityTone(cell.getValue())}">${esc(cell.getValue())}</span>` : '-') },
        assignee: { field: 'assignee', width: 134, hozAlign: 'left', formatter: (cell) => (cell.getValue() ? J.grid.formatters.text(cell) : `<span class="wf-muted">${esc(text.Unassigned)}</span>`) },
        reporter: { field: 'reporter', width: 134, hozAlign: 'left', formatter: J.grid.formatters.text },
        project: { field: 'project', width: 100, formatter: J.grid.formatters.text },
        parent: { field: 'parent', width: 124, formatter: (cell) => (cell.getValue() ? J.keyLink(cell.getValue(), config.browseBase, text.OpenInJira) : '-') },
        dueDate: { field: 'dueDate', width: 116, variableHeight: true, sorter: J.grid.dueDateSorter, formatter: dueCell },
        estimate: { field: 'estimateHours', hozAlign: 'right', width: 118, sorter: 'number', formatter: J.grid.formatters.estimate(text.NoEstimate) },
        logged: { field: 'loggedHours', hozAlign: 'right', width: 100, sorter: 'number', formatter: J.grid.formatters.hours },
        updated: { field: 'updated', width: 150, sorter: 'string', formatter: (cell) => esc(cell.getValue() ? J.wallDateTime(cell.getValue()) : '-') },
        created: { field: 'created', width: 150, sorter: 'string', formatter: (cell) => esc(cell.getValue() ? J.wallDateTime(cell.getValue()) : '-') }
    };
    const rank = (priority) => {
        const at = ['blocker', 'highest', 'high', 'medium', 'low', 'minor', 'lowest'].indexOf(String(priority || '').trim().toLowerCase());
        return at < 0 ? 7 : at;
    };

    /** An issue as the shared formatters of the Jira tables read it. */
    const rowOf = (issue) => Object.assign({}, issue, { daysOverdue: issue.daysLate, isOverdue: issue.daysLate > 0 });

    function groupHeader() {
        const { group } = state.kept;
        if (group === 'none') return {};
        if (group === 'parent') {
            // Without a single parent the groups would only repeat "no parent".
            if (!state.issues.some((x) => x.parent)) return {};
            return { groupBy: 'parent', groupHeader: J.grid.parentGroupHeader({ browseBaseUrl: config.browseBase, noParentText: text['Group.NoParent'], metaTemplate: text['Group.Meta'], summaryField: 'parentSummary' }) };
        }
        return {
            groupBy: group,
            groupHeader: (value, count, rows) => `<span class="jira-group-title">${esc(value || (group === 'assignee' ? text.Unassigned : '-'))}</span>`
                + `<span class="jira-group-meta">${esc(fmt(text['Group.Meta'], number(count), J.displayHours(rows.reduce((sum, row) => sum + (Number(row.loggedHours) || 0), 0))))}</span>`
        };
    }

    function destroyTable() {
        table?.destroy();
        table = null;
        els.grid.innerHTML = '';
    }

    function buildTable() {
        destroyTable();
        const narrow = J.grid.isNarrow();
        const paged = state.issues.length > PAGE_SIZE;
        const columns = narrow ? [{ title: text['Col.summary'], field: 'summary', hozAlign: 'left', variableHeight: true, tooltip: false, formatter: cardCell }]
            : rules.columnsOf(state.kept.columns).map((id) => Object.assign({ title: text['Col.' + id] }, COLUMN[id]));
        columns.push({
            title: '', field: 'menu', width: 44, minWidth: 44, headerSort: false, tooltip: false, cssClass: 'se-cell-menu',
            formatter: (cell) => `<button type="button" class="btn tbx-icon-button" data-se-row-menu aria-haspopup="menu" aria-label="${esc(fmt(text['Row.Menu'], cell.getRow().getData().key))}" title="${esc(fmt(text['Row.Menu'], cell.getRow().getData().key))}">${icon('ellipsis')}</button>`
        });
        table = new window.Tabulator(els.grid, J.grid.options(Object.assign({
            data: state.issues.map(rowOf), index: 'key', placeholder: text.EmptyRefined, columns, columnDefaults: { headerSort: true },
            // Columns the person picked are never left out: a wide table scrolls inside its frame.
            responsiveLayout: false, groupToggleElement: 'header',
            pagination: paged, paginationSize: PAGE_SIZE,
            paginationCounter: paged ? (size, first, _page, total) => fmt(text['Page.Counter'], number(first), number(Math.min(first + size - 1, total)), number(total)) : undefined,
            locale: 'app',
            langs: { app: { pagination: { first: text.PageFirst, first_title: text.PageFirst, prev: text.PagePrev, prev_title: text.PagePrev, next: text.PageNext, next_title: text.PageNext, last: text.PageLast, last_title: text.PageLast } } }
        }, groupHeader())));
        const built = table;
        built.on('tableBuilt', () => { if (built === table) applyChips(); });
        built.on('renderComplete', () => { if (built === table) mark(state.selected); });
        built.on('rowClick', (event, row) => {
            if (J.onKeyLink(event)) return;
            const button = event.target.closest('[data-se-row-menu]');
            const { key } = row.getData();
            if (!button) return void select(key);
            const box = button.getBoundingClientRect();
            openMenu(byKey(key), box.left, box.bottom + 4, button);
        });
        built.on('rowContext', (event, row) => {
            if (event.target.closest('a')) return;
            event.preventDefault();
            openMenu(byKey(row.getData().key), event.clientX, event.clientY, null);
        });
    }

    function applyChips() {
        if (!table) return;
        const shown = new Set(rules.refine(state.issues, state.chips, state.result?.me).map((x) => x.key));
        if (state.chips.size) table.setFilter((row) => shown.has(row.key));
        else table.clearFilter();
    }

    function mark(key) {
        state.selected = key;
        els.grid.querySelectorAll('.tabulator-row.is-selected').forEach((row) => row.classList.remove('is-selected'));
        if (key) rowElement(key)?.classList.add('is-selected');
    }

    function select(key) {
        const issue = byKey(key);
        if (!issue) return;
        mark(key);
        drawer.open({ id: key, issue, parent: null, origin: rowElement(key) });
    }

    const note = (tone, message, action) => `<p class="se-note is-${tone}">${icon(tone === 'info' ? 'info' : 'triangle-alert')}<span>${esc(message)}</span>${action || ''}</p>`;

    function renderNotes() {
        const { result, ran } = state;
        const notes = [];
        if (ran?.mode === 'simple' && rules.looksLikeJql(ran.text)) notes.push(note('info', text.LooksLikeJql, `<button type="button" class="btn btn-outline-secondary btn-sm" data-se-use-jql>${esc(text.UseJql)}</button>`));
        if (state.status === 'ready') {
            if (result.byKey && rules.filterCount(ran)) notes.push(note('info', text.ByKey));
            if (result.truncated) notes.push(note('warning', fmt(text.Truncated, number(result.total), number(result.limit))));
            (result.warnings || []).forEach((warning) => notes.push(note('warning', warning)));
        }
        els.notes.innerHTML = notes.join('');
    }

    function renderHead() {
        const ready = state.status === 'ready';
        const shown = rules.refine(state.issues, state.chips, state.result?.me).length;
        els.count.textContent = ready ? (state.chips.size ? fmt(text.CountOf, number(shown), number(state.issues.length)) : fmt(text.Count, number(state.issues.length))) : state.status === 'loading' ? text.Running : '';
        els.refine.innerHTML = ready ? Object.keys(rules.REFINE).map((chip) => [chip, rules.refine(state.issues, [chip], state.result?.me).length])
            .filter(([chip, count]) => (count && count < state.issues.length) || state.chips.has(chip))
            .map(([chip, count]) => `<button type="button" class="tbx-chip" data-se-refine-chip="${chip}" aria-pressed="${state.chips.has(chip)}">${esc(text['Refine.' + chip])}<span class="tbx-chip-count">${number(count)}</span></button>`).join('') : '';
        els.exportButton.disabled = !ready || !shown;
    }

    function renderResults() {
        const { status } = state;
        els.start.hidden = status !== 'idle';
        els.results.hidden = status === 'idle';
        els.run.disabled = status === 'loading';
        renderNotes();
        renderHead();
        els.groupText.textContent = text['Group.' + state.kept.group];
        els.grid.hidden = status !== 'ready' || !state.issues.length;
        J.jql.update(els.jqlUsed, status === 'ready' ? state.result.jql : '');
        if (status === 'loading') {
            destroyTable();
            els.status.innerHTML = `<div class="se-loading" role="status"><span class="visually-hidden">${esc(text.Running)}</span>${'<span class="tbx-skeleton"></span>'.repeat(6)}</div>`;
        } else if (status === 'error') {
            destroyTable();
            els.status.innerHTML = `<div class="tbx-error-state" role="alert">${icon('circle-alert')}<div class="se-failed"><p>${esc(state.error)}</p><button type="button" class="btn btn-outline-secondary btn-sm" data-se-retry>${esc(text.Retry)}</button></div></div>`;
        } else if (status === 'ready') {
            els.status.innerHTML = state.issues.length ? '' : `<div class="tbx-empty"><span class="tbx-empty-icon">${icon('search', 20)}</span><p class="tbx-empty-text">${esc(text.Empty)}</p></div>`;
            if (state.issues.length) buildTable();
            else destroyTable();
        }
    }

    function renderChoices() {
        els.groups.innerHTML = rules.GROUPS.map((id) => `<button type="button" class="dropdown-item" data-se-group="${id}" aria-pressed="${state.kept.group === id}">${icon('check', 14)}${esc(text['Group.' + id])}</button>`).join('');
        const shown = rules.columnsOf(state.kept.columns);
        els.columns.innerHTML = rules.COLUMNS.map((id) => {
            const fixed = id === 'key' || id === 'summary';
            return `<label class="se-option"><input class="form-check-input" type="checkbox" value="${id}" ${shown.includes(id) ? 'checked' : ''} ${fixed ? 'disabled' : ''} /><span>${esc(text['Col.' + id])}</span></label>`;
        }).join('');
    }

    els.groups.addEventListener('click', (event) => {
        const button = event.target.closest('[data-se-group]');
        if (!button) return;
        state.kept.group = button.dataset.seGroup;
        keep();
        renderChoices();
        renderResults();
    });
    els.columns.addEventListener('change', () => {
        state.kept.columns = Array.from(els.columns.querySelectorAll('input:checked'), (input) => input.value);
        keep();
        if (state.status === 'ready' && state.issues.length) buildTable();
    });
    els.refine.addEventListener('click', (event) => {
        const chip = event.target.closest('[data-se-refine-chip]')?.dataset.seRefineChip;
        if (!chip) return;
        if (!state.chips.delete(chip)) state.chips.add(chip);
        renderHead();
        applyChips();
        els.refine.querySelector(`[data-se-refine-chip="${chip}"]`)?.focus();
    });

    // ------------------------------------------------------------------ Excel: the rows and columns on show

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

    const CELL = {
        dueDate: (x) => (x.dueDate && J.dates.parseIsoDate(x.dueDate)) || '',
        estimate: (x) => (x.estimateHours ? Number(x.estimateHours) : ''),
        logged: (x) => (x.loggedHours ? Math.round(Number(x.loggedHours) * 100) / 100 : ''),
        updated: (x) => (x.updated ? J.wallDateTime(x.updated) : ''),
        created: (x) => (x.created ? J.wallDateTime(x.created) : '')
    };
    const WIDTH = { summary: 60, status: 18, subTaskType: 18, assignee: 24, reporter: 24, updated: 17, created: 17 };

    async function exportExcel() {
        if (!table) return;
        els.exportButton.disabled = true;
        try {
            const XLSX = await loadSheetJs();
            const columns = rules.columnsOf(state.kept.columns);
            const rows = table.getData('active').map((x) => columns.map((id) => (CELL[id] ? CELL[id](x) : x[COLUMN[id].field] || '')));
            const sheet = XLSX.utils.aoa_to_sheet([columns.map((id) => text['Col.' + id])].concat(rows), { cellDates: true, dateNF: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy' });
            sheet['!cols'] = columns.map((id) => ({ wch: WIDTH[id] || 14 }));
            const book = XLSX.utils.book_new();
            XLSX.utils.book_append_sheet(book, sheet, text['Export.Sheet'].slice(0, 31));
            XLSX.writeFile(book, `jira-${isoToday()}.xlsx`);
        } catch (error) {
            notify(text['Export.Failed'], 'error');
        } finally {
            renderHead();
        }
    }
    els.exportButton.addEventListener('click', exportExcel);

    // ------------------------------------------------------------------ the rest of the form

    els.form.addEventListener('submit', (event) => {
        event.preventDefault();
        run();
    });
    els.jql.addEventListener('keydown', (event) => {
        if (event.key !== 'Enter' || !(event.ctrlKey || event.metaKey)) return;
        event.preventDefault();
        run();
    });
    [els.text, els.jql].forEach((box) => box.addEventListener('input', () => {
        els.problem.textContent = '';
        els.save.disabled = rules.isEmpty(readTexts());
    }));
    els.modes.forEach((button) => button.addEventListener('click', () => {
        const jql = button.dataset.seMode === 'jql';
        readTexts();
        // Coming to JQL with nothing written: go on from what was just asked.
        const start = jql && !state.search.jql && state.result?.jql ? J.jql.format(state.result.jql) : state.search.jql;
        setSearch(Object.assign({}, state.search, { mode: button.dataset.seMode, jql: start }));
        els.problem.textContent = '';
        (jql ? els.jql : els.text).focus();
    }));
    els.states.forEach((button) => button.addEventListener('click', () => {
        if (state.search.state === button.dataset.seStateValue) return;
        state.search = rules.normalise(Object.assign({}, readTexts(), { state: button.dataset.seStateValue }));
        filtersChanged();
    }));
    els.clear.addEventListener('click', () => {
        setSearch({ mode: 'simple', text: els.text.value, jql: els.jql.value });
        els.text.focus();
        if (!rules.isEmpty(state.search)) run();
    });
    // A phone keeps the filters folded: they would push the result off the screen.
    els.filtersToggle.addEventListener('click', () => {
        const open = els.form.classList.toggle('is-filters-open');
        els.filtersToggle.setAttribute('aria-expanded', String(open));
    });
    els.jqlFormat.addEventListener('click', () => { els.jql.value = J.jql.format(els.jql.value); });

    /** The person's favourite filters in Jira, as JQL to start from. */
    function renderJiraFilters() {
        const filters = catalog.items(catalog.state, 'filters').filter((x) => x.jql);
        if (window.kendo?.destroy) window.kendo.destroy(els.jiraFilter);
        els.jiraFilter.innerHTML = `<select class="form-select" id="se-jira-filter" data-select-box ${filters.length ? '' : 'disabled'}><option value="">${esc(filters.length ? text.PickFilter : text.NoFilters)}</option>${filters.map((x, i) => `<option value="${i}">${esc(x.name)}</option>`).join('')}</select>`;
        const select = els.jiraFilter.querySelector('select');
        window.ToolboxSelect?.init(els.jiraFilter);
        select.addEventListener('change', () => {
            const filter = filters[Number(select.value)];
            if (select.value === '' || !filter) return;
            els.jql.value = J.jql.format(filter.jql);
            readTexts();
            run();
        });
    }

    // ------------------------------------------------------------------ keys and Ctrl+K

    const shownKeys = () => (table ? table.getRows('visible').map((row) => row.getData().key) : []);
    const current = () => byKey(state.selected);

    function step(delta) {
        const keysShown = shownKeys();
        const at = keysShown.indexOf(state.selected);
        const next = keysShown[at < 0 ? 0 : Math.min(keysShown.length - 1, Math.max(0, at + delta))];
        if (!next) return;
        if (drawer.isOpen()) select(next);
        else mark(next);
        rowElement(next)?.scrollIntoView({ block: 'nearest' });
    }

    const keys = window.Toolbox?.keys;
    if (keys) {
        const idle = () => !mover.menuOpen() && state.status === 'ready';
        const focusBox = () => {
            const box = state.search.mode === 'jql' ? els.jql : els.text;
            box.focus();
            box.select();
        };
        keys.add({ keys: '/', label: keys.label('search'), run: focusBox });
        keys.add({ keys: 'j', display: ['J', 'K'], label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && idle(), run: () => step(1) });
        keys.add({ keys: 'k', hidden: true, label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && idle(), run: () => step(-1) });
        keys.add({ keys: 'enter', hidden: true, label: '', when: (e) => idle() && Boolean(current()) && !drawer.isOpen() && !e.target.closest?.('button, a, summary'), run: () => select(state.selected) });
        keys.add({ keys: 'l', label: text['Keys.Log'], when: () => idle() && canLog(current()), run: () => startLog(current()) });
        keys.add({
            keys: 't', label: text['Keys.Menu'], when: () => idle() && Boolean(current()),
            run() {
                const box = (rowElement(state.selected) || els.grid).getBoundingClientRect();
                openMenu(current(), box.left + 24, Math.min(box.bottom, window.innerHeight - 48), null);
            }
        });
        keys.add({ keys: 'escape', hidden: true, label: '', when: () => drawer.isOpen() && !mover.menuOpen(), run: () => drawer.close() });
    }

    const palette = window.Toolbox?.palette;
    if (palette) {
        rules.PRESETS.forEach((preset) => palette.add({ id: 'se-' + preset.id, label: text['Preset.' + preset.id], icon: 'search', keywords: 'tim kiem issue nhanh search ' + preset.id, run: () => runKept(preset.search) }));
        palette.add({ id: 'se-save', label: text['Cmd.save'], icon: 'bookmark', keywords: 'luu bo loc tim kiem save filter', run: openSave });
        palette.add({ id: 'se-export', label: text['Cmd.export'], icon: 'file-spreadsheet', keywords: 'xuat excel ket qua export', run: exportExcel });
    }

    // ------------------------------------------------------------------ start

    function onCatalog() {
        renderChipTexts();
        renderKept();
        renderJiraFilters();
    }
    window.addEventListener('toolbox:jira-catalog', onCatalog);
    // The same account in another window or screen kept a search or changed the columns.
    window.addEventListener('storage', (event) => {
        if (event.key !== config.storageKey) return;
        state.kept = readKept();
        renderKept();
        renderChoices();
    });

    // Cards on a phone, a table otherwise: turning the phone or resizing the window past the limit draws the rows again.
    window.matchMedia('(max-width: 599.98px)').addEventListener('change', () => {
        if (table) buildTable();
    });

    els.filtersText.dataset.label = els.filtersText.textContent;
    buildFilterChips();
    setSearch(rules.fromQuery(window.location.search));
    renderKept();
    renderChoices();
    renderJiraFilters();
    renderResults();
    catalog.ensure().catch(() => null);
    // On a touch screen the focus would open the keyboard over the quick searches.
    if (!rules.isEmpty(state.search)) run();
    else if (window.matchMedia('(pointer: fine)').matches) els.text.focus({ preventScroll: true });
})(window, document);
