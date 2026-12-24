// "AI connections", the third tab of Catalogs (Views/JiraCatalog/_AiConnections.cshtml).
// The state (connections, rules, use) is read when the tab is first shown; every change posts to
// AiController and draws the state it answers with. Keys are only ever sent, never received.
// "Try it" goes the way every AI feature goes: prepare (the server masks the text and keeps it),
// show exactly that, then send it by its id. Everything from the server is written as text.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-ai]');
    const tab = document.getElementById('jc-tab-ai');
    const modalElement = document.getElementById('ai-connection-modal');
    if (!root || !tab || !modalElement) {
        return;
    }

    const config = JSON.parse(document.getElementById('ai-connections-config').textContent);
    const text = config.text;
    const $ = window.jQuery;
    const el = (name, from) => (from || root).querySelector(`[data-ai-${name}]`);
    const form = el('form', modalElement);
    const field = (name) => form.querySelector(`[data-ai-field="${name}"]`);

    let state = null;
    let loading = null;
    let editing = null;
    let modelBox = null;
    // Try it: the connection picked with a row's button (else the first enabled one), the preview and the running request.
    let trialId = null;
    let preview = null;
    let running = null;
    const checking = new Set();
    // The other open screens show or hide their AI buttons at once (ai-assist.js).
    const channel = window.BroadcastChannel ? new window.BroadcastChannel('toolbox.ai') : null;

    // As the other dialogs do: painted under the backdrop inside .app-shell, so it moves to <body>.
    const host = document.createElement('div');
    host.className = 'content-area tbx-modal-host';
    host.appendChild(modalElement);
    document.body.appendChild(host);
    const modal = window.bootstrap.Modal.getOrCreateInstance(modalElement);

    function fmt(template, ...args) {
        return String(template || '').replace(/\{(\d+)\}/g, (m, i) => (args[i] === undefined ? m : args[i]));
    }

    function number(value, decimals) {
        return window.Toolbox.format.number(value, decimals || 0);
    }

    function notify(message, type) {
        window.Toolbox.notify(message, type);
    }

    function make(tag, className, content) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (content !== undefined) node.textContent = content;
        return node;
    }

    async function request(url, body, signal) {
        let response;
        try {
            response = await fetch(url, {
                method: body ? 'POST' : 'GET',
                headers: Object.assign({ 'X-Requested-With': 'XMLHttpRequest' },
                    body ? { 'Content-Type': 'application/json', RequestVerificationToken: config.token } : {}),
                body: body ? JSON.stringify(body) : undefined,
                signal
            });
        } catch (error) {
            if (error.name === 'AbortError') throw error;
            throw new Error(text.RequestFailed);
        }
        const result = await response.json().catch(() => null);
        if (!response.ok || !result || result.success === false) {
            throw new Error(result?.message || text.RequestFailed);
        }
        return result.data;
    }

    // ------------------------------------------------------------------ state

    function load() {
        if (loading) return loading;
        el('load-error').hidden = true;
        el('skeleton').hidden = Boolean(state);
        loading = request(config.urls.state).then(render, (error) => {
            el('summary').textContent = '';
            el('load-error-text').textContent = error.message || text.LoadFailed;
            el('load-error').hidden = false;
            el('skeleton').hidden = true;
        }).finally(() => { loading = null; });
        return loading;
    }

    /** Posts a change and draws the answer; on failure says why and draws the last state again. */
    async function change(url, body) {
        try {
            render(await request(url, body));
            return true;
        } catch (error) {
            notify(error.message, 'error');
            if (state) render(state);
            return false;
        }
    }

    function isCli(kind) {
        return config.cli.includes(kind);
    }

    function enabledConnections() {
        return state ? state.connections.filter((x) => x.enabled) : [];
    }

    function trialConnection() {
        const list = enabledConnections();
        return list.find((x) => x.id === trialId) || list[0] || null;
    }

    function render(next) {
        state = next;
        const count = enabledConnections().length;
        const toggle = el('enabled');
        toggle.disabled = false;
        toggle.checked = state.rules.enabled;
        el('add').disabled = !config.takesKey;
        el('summary').textContent = !state.connections.length
            ? text['Summary.None']
            : fmt(text[state.rules.enabled ? 'Summary.On' : 'Summary.Off'], number(count), number(state.connections.length));
        el('skeleton').hidden = true;
        el('load-error').hidden = true;
        el('content').hidden = false;
        renderRows();
        renderPrograms();
        renderRules();
        renderUsage();
        renderTrialTarget();
        window.ToolboxAiCheck?.render(state);
        window.ToolboxAiMcp?.render(state);
        window.ToolboxAi?.setReady(state.ready);
        channel?.postMessage(state.ready);
    }

    // ------------------------------------------------------------------ connections

    function button(act, icon, label, extra) {
        const node = make('button', 'btn tbx-icon-button' + (extra || ''));
        node.type = 'button';
        node.dataset.aiAct = act;
        node.title = label;
        node.setAttribute('aria-label', label);
        node.innerHTML = window.Toolbox.icon(icon);
        return node;
    }

    function statusCell(x) {
        const cell = make('td', 'ai-col-status');
        const known = x.checkResult === 'ok' ? 'ok' : x.checkResult ? 'error' : 'unchecked';
        cell.appendChild(make('span', 'tbx-pill ' + { ok: 'is-success', error: 'is-danger', unchecked: 'is-neutral' }[known], text['Status.' + known]));
        if (x.checkMessage) cell.appendChild(make('span', 'ai-sub is-error', x.checkMessage));
        if (x.checkedAt) {
            const at = make('span', 'ai-sub', fmt(text.Checked, window.Toolbox.format.relative(x.checkedAt)));
            at.title = window.Toolbox.format.dateTime(x.checkedAt);
            cell.appendChild(at);
        }
        return cell;
    }

    function row(x, index, all) {
        const tr = make('tr', 'ai-row' + (x.enabled ? '' : ' is-off') + (checking.has(x.id) ? ' is-checking' : ''));
        tr.dataset.aiId = x.id;

        const order = make('td', 'ai-col-order');
        const box = make('span', 'ai-order');
        const grip = make('span', 'ai-grip');
        grip.title = text['Row.Drag'];
        grip.innerHTML = window.Toolbox.icon('grip-vertical');
        grip.draggable = true;
        const up = button('up', 'arrow-up', fmt(text['Row.Up'], x.name));
        const down = button('down', 'arrow-down', fmt(text['Row.Down'], x.name));
        up.disabled = index === 0;
        down.disabled = index === all.length - 1;
        box.append(grip, up, down);
        order.appendChild(box);

        const on = make('td', 'ai-col-on');
        const toggle = make('input', 'form-check-input');
        toggle.type = 'checkbox';
        toggle.setAttribute('role', 'switch');
        toggle.setAttribute('aria-label', fmt(text['Row.Enable'], x.name));
        toggle.checked = x.enabled;
        toggle.dataset.aiAct = 'enable';
        const wrap = make('span', 'form-switch p-0');
        wrap.appendChild(toggle);
        on.appendChild(wrap);

        const name = make('th', 'ai-col-name');
        name.scope = 'row';
        name.append(make('span', 'ai-name', x.name), make('span', 'ai-sub', text['Kind.' + x.kind] + (x.baseUrl ? ' · ' + x.baseUrl : '')));

        const model = make('td', 'ai-col-model');
        model.append(make('span', 'ai-model', x.model), make('span', 'ai-sub', text['Effort.' + (x.effort || 'default')]));

        const actions = make('td', 'ai-col-actions');
        const buttons = make('span', 'ai-row-actions');
        const attempt = button('try', 'play', fmt(text['Row.Try'], x.name));
        attempt.disabled = !x.enabled;
        const check = button('check', 'refresh-cw', fmt(text['Row.Check'], x.name));
        check.disabled = checking.has(x.id);
        buttons.append(attempt, check, button('edit', 'pencil', fmt(text['Row.Edit'], x.name)), button('delete', 'trash-2', fmt(text['Row.Delete'], x.name), ' is-danger'));
        actions.appendChild(buttons);

        tr.append(order, on, name, model, statusCell(x), actions);
        return tr;
    }

    function renderRows() {
        const list = el('rows');
        // Drawing again must not throw the keyboard back to the top of the page.
        const active = list.contains(document.activeElement) ? document.activeElement : null;
        const focus = active && { id: active.closest('[data-ai-id]')?.dataset.aiId, act: active.dataset.aiAct };
        list.replaceChildren(...state.connections.map(row));
        el('table').hidden = !state.connections.length;
        el('empty').hidden = state.connections.length > 0;
        if (focus?.act) {
            const again = list.querySelector(`[data-ai-id="${focus.id}"]`);
            const same = again?.querySelector(`[data-ai-act="${focus.act}"]`);
            (same && !same.disabled ? same : again?.querySelector('[data-ai-act]:not(:disabled)'))?.focus();
        }
    }

    function moveTo(id, index) {
        const ids = state.connections.map((x) => x.id);
        const from = ids.indexOf(id);
        if (from < 0 || index < 0 || index >= ids.length || from === index) return;
        ids.splice(from, 1);
        ids.splice(index, 0, id);
        change(config.urls.order, { ids });
    }

    async function check(id) {
        if (checking.has(id)) return;
        checking.add(id);
        renderRows();
        try {
            const result = await request(config.urls.check, { id });
            checking.delete(id);
            render(result.state);
            notify(result.message, result.ok ? 'success' : 'error');
        } catch (error) {
            checking.delete(id);
            renderRows();
            notify(error.message, 'error');
        }
    }

    async function remove(x) {
        const sure = await window.Toolbox.confirm({ title: text['Delete.Title'], message: fmt(text[isCli(x.kind) ? 'Delete.TextCli' : 'Delete.Text'], x.name), okText: text['Delete.Ok'] });
        if (sure && await change(config.urls.remove, { id: x.id })) notify(fmt(text.Deleted, x.name), 'success');
    }

    el('rows').addEventListener('click', (event) => {
        const act = event.target.closest('button[data-ai-act]');
        if (!act) return;
        const id = Number(act.closest('[data-ai-id]').dataset.aiId);
        const index = state.connections.findIndex((x) => x.id === id);
        const x = state.connections[index];
        switch (act.dataset.aiAct) {
            case 'up': moveTo(id, index - 1); break;
            case 'down': moveTo(id, index + 1); break;
            case 'check': check(id); break;
            case 'edit': open(x); break;
            case 'delete': remove(x); break;
            case 'try':
                trialId = id;
                dropPreview();
                renderTrialTarget();
                el('trial-text').focus();
                break;
        }
    });

    el('rows').addEventListener('change', (event) => {
        if (event.target.dataset.aiAct !== 'enable') return;
        change(config.urls.connectionEnabled, { id: Number(event.target.closest('[data-ai-id]').dataset.aiId), enabled: event.target.checked });
    });

    // Dragging by the grip; the arrow buttons do the same from the keyboard and on a phone.
    let dragged = null;
    const clearOver = () => el('rows').querySelectorAll('.is-over').forEach((x) => x.classList.remove('is-over'));
    el('rows').addEventListener('dragstart', (event) => {
        const tr = event.target.closest?.('.ai-row');
        if (!tr) return;
        dragged = Number(tr.dataset.aiId);
        tr.classList.add('is-dragging');
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', '');
        event.dataTransfer.setDragImage(tr, 20, 20);
    });
    el('rows').addEventListener('dragover', (event) => {
        const tr = event.target.closest('.ai-row');
        if (dragged === null || !tr) return;
        event.preventDefault();
        clearOver();
        tr.classList.add('is-over');
    });
    el('rows').addEventListener('drop', (event) => {
        const tr = event.target.closest('.ai-row');
        if (dragged === null || !tr) return;
        event.preventDefault();
        const id = dragged;
        dragged = null;
        moveTo(id, state.connections.findIndex((x) => x.id === Number(tr.dataset.aiId)));
    });
    el('rows').addEventListener('dragend', () => {
        dragged = null;
        clearOver();
        el('rows').querySelector('.is-dragging')?.classList.remove('is-dragging');
    });

    el('enabled').addEventListener('change', (event) => change(config.urls.enabled, { enabled: event.target.checked }));
    el('add').addEventListener('click', () => open(null));
    el('reload').addEventListener('click', load);

    // ------------------------------------------------------------------ programs on this computer

    let programs = null;
    let looking = false;

    function program(x) {
        const item = make('li', 'ai-program');
        item.dataset.aiProgram = x.kind;
        const name = text['Kind.' + x.kind];
        const head = make('div', 'ai-program-head');
        const [tone, label] = !x.path ? ['is-neutral', 'Cli.Missing'] : x.signedIn ? ['is-success', 'Cli.Ready'] : ['is-warning', 'Cli.SignedOut'];
        head.append(make('span', 'ai-name', name), make('span', 'tbx-pill ' + tone, text[label]));
        item.appendChild(head);
        if (x.path) item.appendChild(make('span', 'ai-sub', fmt(text['Cli.Version'], x.version, x.path)));
        if (!x.path) {
            item.appendChild(make('p', 'ai-plain', text['Cli.MissingText.' + x.kind]));
        } else if (x.command) {
            const line = make('div', 'ai-command');
            const copy = button('copy', 'copy', text['Cli.Copy']);
            const command = make('code', '', x.command);
            copy.addEventListener('click', () => window.ToolboxAi.copy(x.command, command, text['Cli.Copied']));
            line.append(command, copy);
            item.append(make('p', 'ai-plain', text['Cli.SignInText']), line);
        } else if (state && !state.connections.some((c) => c.kind === x.kind)) {
            const add = make('button', 'btn btn-outline-secondary btn-sm', fmt(text['Cli.Add'], name));
            add.type = 'button';
            add.addEventListener('click', () => open(null, x.kind));
            item.appendChild(add);
        }
        return item;
    }

    // Programs, the source folder and MCP are the computer's own: the IIS site has none of them.
    function renderPrograms() {
        if (!el('programs')) return;
        el('programs-check').disabled = looking;
        el('programs-state').textContent = looking ? text['Cli.Looking'] : '';
        if (programs) el('programs').replaceChildren(...programs.map(program));
    }

    async function look() {
        if (looking || !el('programs')) return;
        looking = true;
        renderPrograms();
        let problem = '';
        try {
            programs = await request(config.urls.programs);
        } catch (error) {
            problem = error.message;
        }
        looking = false;
        renderPrograms();
        el('programs-state').textContent = problem;
    }

    el('programs-check')?.addEventListener('click', look);

    // ------------------------------------------------------------------ dialog

    function setModels(models) {
        const items = models.map((x) => ({ text: x.name === x.id ? x.id : x.name + ' · ' + x.id, value: x.id }));
        if (modelBox) {
            const value = modelBox.value();
            modelBox.setDataSource(new window.kendo.data.DataSource({ data: items }));
            modelBox.value(value);
        }
    }

    function modelValue() {
        // A picked line gives its id, a typed name gives itself.
        return String(modelBox ? modelBox.value() : field('model').value).trim();
    }

    function setModel(value) {
        if (modelBox) modelBox.value(value); else field('model').value = value;
    }

    if ($?.fn?.kendoComboBox) {
        modelBox = $(field('model')).kendoComboBox({ dataTextField: 'text', dataValueField: 'value', dataSource: [], filter: 'contains', clearButton: false }).data('kendoComboBox');
        const input = modelBox.input[0];
        input.setAttribute('aria-describedby', 'ai-model-hint');
        input.removeAttribute('name');
        input.spellcheck = false;
        document.querySelector('label[for="ai-model"]').addEventListener('click', () => input.focus());
    }

    function result(message, tone) {
        const box = el('result', form);
        box.textContent = message || '';
        box.className = 'ai-result' + (tone ? ' is-' + tone : '');
    }

    function sameService() {
        return Boolean(editing) && editing.kind === field('kind').value && (editing.baseUrl || '') === field('baseUrl').value.trim().replace(/\/+$/, '');
    }

    function dress() {
        const openai = field('kind').value === 'openai';
        const kind = field('kind').value;
        el('address', form).hidden = !openai || !config.ownAddress;
        field('secret').disabled = !config.takesKey;
        el('key', form).hidden = isCli(kind);
        el('cli-note', form).hidden = !isCli(kind);
        el('model-hint', form).textContent = text['Dialog.ModelHint' + { anthropic: 'Anthropic', openai: 'OpenAi', 'codex-cli': 'Codex', 'claude-cli': 'ClaudeCli' }[kind]];
        // The saved key is kept only for the service it belongs to (AiConnectionService.Read).
        el('secret-hint', form).textContent = (editing?.hasSecret && sameService() ? text['Dialog.SecretKeep'] + ' ' : '')
            + (openai && field('baseUrl').value.trim() ? text['Dialog.SecretOptional'] : text['Dialog.SecretHint']);
    }

    // What a new connection starts with; a model is only suggested where its name is sure to exist.
    const suggested = {
        anthropic: { name: 'Claude', model: config.defaults.model, effort: config.defaults.effort },
        openai: { name: 'OpenAI', model: '', effort: '' },
        'codex-cli': { name: 'Codex', model: '', effort: config.defaults.effort },
        'claude-cli': { name: 'Claude Code', model: 'opus', effort: config.defaults.effort }
    };
    let shownKind = 'anthropic';

    function open(x, kind) {
        // Every field is set here; form.reset() would empty the Kendo boxes a moment later.
        editing = x;
        setModels([]);
        shownKind = x ? x.kind : kind || 'anthropic';
        window.ToolboxSelect.set(field('kind'), shownKind);
        window.ToolboxSelect.set(field('effort'), x ? x.effort || '' : suggested[shownKind].effort);
        field('name').value = x ? x.name : suggested[shownKind].name;
        field('baseUrl').value = x?.baseUrl || '';
        field('secret').value = '';
        setModel(x ? x.model : suggested[shownKind].model);
        result('');
        dress();
        document.getElementById('ai-connection-title').textContent = x ? fmt(text['Dialog.EditTitle'], x.name) : text['Dialog.AddTitle'];
        modal.show();
        // Codex knows its own models: fetch them, so there is a list to choose from.
        if (!x && shownKind === 'codex-cli') tryForm();
    }

    function values() {
        return {
            id: editing?.id ?? null,
            name: field('name').value,
            kind: field('kind').value,
            baseUrl: field('kind').value === 'openai' ? field('baseUrl').value : '',
            model: modelValue(),
            effort: field('effort').value,
            secret: isCli(field('kind').value) ? '' : field('secret').value
        };
    }

    async function busy(work) {
        const buttons = [el('try', form), el('save', form)];
        buttons.forEach((x) => { x.disabled = true; });
        try {
            await work();
        } catch (error) {
            result(error.message, 'error');
        } finally {
            buttons.forEach((x) => { x.disabled = false; });
        }
    }

    field('kind').addEventListener('change', () => {
        // The suggestions of a new connection follow its service; what was typed stays.
        const before = suggested[shownKind];
        shownKind = field('kind').value;
        const after = suggested[shownKind];
        if (!editing) {
            if (modelValue() === before.model) {
                setModel(after.model);
                window.ToolboxSelect.set(field('effort'), after.effort);
            }
            if (field('name').value === before.name) field('name').value = after.name;
        }
        setModels([]);
        result('');
        dress();
    });
    field('baseUrl').addEventListener('input', dress);

    function tryForm() {
        return busy(async () => {
            const asked = field('kind').value;
            result(text['Dialog.Checking']);
            const answer = await request(config.urls.tryForm, values());
            // The person may have chosen another service, or closed the dialog, meanwhile.
            if (field('kind').value !== asked) return;
            setModels(answer.models);
            result(answer.message, answer.ok ? 'ok' : 'error');
        });
    }

    el('try', form).addEventListener('click', tryForm);

    form.addEventListener('submit', (event) => {
        event.preventDefault();
        busy(async () => {
            const answer = await request(config.urls.connection, values());
            field('secret').value = '';
            render(answer.state);
            modal.hide();
            notify(text.Saved, 'success');
            check(answer.id);
        });
    });

    modalElement.addEventListener('hidden.bs.modal', () => {
        // The key does not stay in the page.
        field('secret').value = '';
        editing = null;
    });

    // ------------------------------------------------------------------ rules

    const daily = el('daily');
    const parallel = el('parallel');
    const boxes = {};

    function numberBox(input, max) {
        if (!$?.fn?.kendoNumericTextBox) {
            input.addEventListener('input', showDirty);
            return { value: (v) => (v === undefined ? Number(input.value) : (input.value = v)) };
        }
        return $(input).kendoNumericTextBox({ min: 1, max, step: 1, format: 'n0', decimals: 0, change: showDirty, spin: showDirty }).data('kendoNumericTextBox');
    }

    function projectItems(chosen) {
        const catalog = window.ToolboxJiraCatalog;
        const items = (catalog?.state ? catalog.items(catalog.state, 'projects') : []).map((x) => ({ text: x.key + ' · ' + x.name, value: x.key }));
        chosen.filter((key) => !items.some((x) => x.value === key)).forEach((key) => items.push({ text: key, value: key }));
        return items;
    }

    function blockedBox(chosen) {
        const select = el('blocked');
        const items = projectItems(chosen);
        if ($?.fn?.kendoMultiSelect) {
            if (!boxes.blocked) {
                boxes.blocked = $(select).kendoMultiSelect({ dataTextField: 'text', dataValueField: 'value', filter: 'contains', autoClose: false, change: showDirty }).data('kendoMultiSelect');
            }
            boxes.blocked.setDataSource(new window.kendo.data.DataSource({ data: items }));
            boxes.blocked.value(chosen);
            return;
        }
        select.replaceChildren(...items.map((x) => new Option(x.text, x.value, false, chosen.includes(x.value))));
        boxes.blocked = { value: () => Array.from(select.selectedOptions, (x) => x.value) };
    }

    // Which connection a feature uses; "auto" is the first one that is on.
    function featureBoxes(chosen) {
        const items = [{ text: text['Rules.FeatureAuto'], value: '' }].concat(state.connections.map((x) => ({ text: x.name + ' · ' + x.model, value: String(x.id) })));
        boxes.features ||= {};
        config.features.forEach((feature) => {
            const known = items.some((x) => x.value === String(chosen[feature] ?? '')) ? String(chosen[feature] ?? '') : '';
            const input = root.querySelector(`[data-ai-feature="${feature}"]`);
            if (!$?.fn?.kendoComboBox) {
                const select = make('select', 'form-select');
                select.id = input.id;
                select.dataset.aiFeature = feature;
                select.setAttribute('aria-describedby', input.getAttribute('aria-describedby'));
                select.append(...items.map((x) => new Option(x.text, x.value, false, x.value === known)));
                select.addEventListener('change', showDirty);
                input.replaceWith(select);
                boxes.features[feature] = { value: () => select.value };
                return;
            }
            let box = boxes.features[feature];
            if (!box) {
                box = boxes.features[feature] = $(input).kendoComboBox({
                    dataTextField: 'text', dataValueField: 'value', filter: 'contains', suggest: true, clearButton: false, autoWidth: true,
                    change() {
                        // Only one of the list: what fits none goes back to "auto", an emptied box once it is left.
                        if (this.selectedIndex < 0 && !window.ToolboxSelect.emptied(this)) this.select(0);
                        showDirty();
                    }
                }).data('kendoComboBox');
                window.ToolboxSelect.whenLeft(box, () => { if (box.selectedIndex < 0) box.select(0); });
                box.input.attr('aria-describedby', input.getAttribute('aria-describedby'));
                document.querySelector(`label[for="${input.id}"]`).addEventListener('click', () => box.input[0].focus());
            }
            box.setDataSource(new window.kendo.data.DataSource({ data: items }));
            box.select(items.findIndex((x) => x.value === known));
        });
    }

    function featuresNow() {
        return Object.fromEntries(config.features.map((x) => [x, Number(boxes.features[x].value()) || 0]).filter(([, id]) => id > 0));
    }

    function rulesNow() {
        return { sourceEnabled: Boolean(el('source-on')?.checked), sourceFolder: el('source-folder')?.value.trim() || '', featureConnections: featuresNow(), blockedProjects: Array.from(boxes.blocked.value()), dailyLimit: Number(boxes.daily.value()) || 1, maxParallel: Number(boxes.parallel.value()) || 1 };
    }

    function rulesKey(x) {
        return JSON.stringify([Array.from(x.blockedProjects).sort(), x.dailyLimit, x.maxParallel, x.sourceEnabled, x.sourceFolder || '', config.features.map((f) => x.featureConnections[f] || 0)]);
    }

    // What the boxes were filled with; a change stays in them when another answer brings a new state.
    let filled = null;

    function isDirty() {
        return Boolean(filled) && rulesKey(rulesNow()) !== filled;
    }

    function showDirty() {
        el('save-bar').hidden = !isDirty();
    }

    function renderRules(discard) {
        if (!boxes.daily) {
            boxes.daily = numberBox(daily, config.defaults.maxDaily);
            boxes.parallel = numberBox(parallel, config.defaults.maxParallel);
        }
        if (discard || !isDirty()) {
            blockedBox(state.rules.blockedProjects);
            featureBoxes(state.rules.featureConnections);
            if (el('source-on')) {
                el('source-on').checked = state.rules.sourceEnabled;
                el('source-folder').value = state.rules.sourceFolder || '';
            }
            boxes.daily.value(state.rules.dailyLimit);
            boxes.parallel.value(state.rules.maxParallel);
            filled = rulesKey(rulesNow());
        }
        showDirty();
    }

    window.Toolbox.pendingChanges?.add(() => (isDirty() ? 1 : 0));

    el('rules').addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!isDirty()) return;
        const save = el('rules-save');
        save.disabled = true;
        try {
            const next = await request(config.urls.rules, rulesNow());
            filled = null;
            render(next);
            notify(text['Rules.Saved'], 'success');
        } catch (error) {
            notify(error.message, 'error');
        } finally {
            save.disabled = false;
        }
    });
    el('source-on')?.addEventListener('change', showDirty);
    el('source-folder')?.addEventListener('input', showDirty);
    el('source-pick')?.addEventListener('click', async (event) => {
        const pick = event.currentTarget;
        pick.disabled = true;
        try {
            const { path } = await request(config.urls.pickFolder, { path: el('source-folder').value.trim() });
            if (path) {
                el('source-folder').value = path;
                showDirty();
            }
        } catch (error) {
            notify(error.message, 'error');
        } finally {
            pick.disabled = false;
        }
    });
    el('rules-cancel').addEventListener('click', () => renderRules(true));
    // The projects may arrive after this tab was drawn.
    window.addEventListener('toolbox:jira-catalog', () => { if (state && !isDirty()) renderRules(true); });

    // ------------------------------------------------------------------ use

    function renderUsage() {
        const cell = (value, isNumber) => make('td', isNumber ? 'is-number' : '', value);
        el('usage').replaceChildren(...state.usage.map((x) => {
            const tr = make('tr');
            tr.append(
                cell(x.connection), cell(x.model),
                cell(x.failed ? fmt(text['Usage.RunsFailed'], number(x.runs), number(x.failed)) : fmt(text['Usage.Runs'], number(x.runs)), true),
                cell(number(x.inputTokens), true), cell(number(x.outputTokens), true),
                cell(fmt(text['Usage.Seconds'], number(x.averageMs / 1000, 1)), true),
                cell(x.onPlan ? text['Usage.OnPlan'] : x.costUsd === null ? text['Usage.CostUnknown'] : number(x.costUsd, 4) + ' USD', true));
            return tr;
        }));
        el('usage-wrap').hidden = !state.usage.length;
        el('usage-empty').hidden = state.usage.length > 0;
        el('usage-today').textContent = fmt(text['Usage.Today'], number(state.usedToday), number(state.rules.dailyLimit));
    }

    // ------------------------------------------------------------------ try it

    function renderTrialTarget() {
        const x = trialConnection();
        el('trial-target').textContent = x ? fmt(text['Trial.To'], x.name, x.model) : text['Trial.NeedConnection'];
        el('trial-preview').disabled = !x || !state.rules.enabled || Boolean(running);
    }

    function dropPreview() {
        running?.abort();
        preview = null;
        el('preview').hidden = true;
    }

    /** The text with every [SECRET], [EMAIL]… marked, built from text nodes. */
    function marked(target, content) {
        target.replaceChildren(...content.split(/(\[(?:CONNECTION|SECRET|EMAIL|PHONE)\])/).map((part, i) => (i % 2 ? make('mark', '', part) : document.createTextNode(part))));
    }

    function showTarget() {
        const title = fmt(text['Trial.To'], preview.connectionName, preview.model);
        el('preview-title').textContent = title;
        el('send-text').textContent = fmt(text['Trial.Send'], preview.connectionName);
        el('preview-adds').textContent = preview.adds || '';
        el('preview-adds').hidden = !preview.adds;
    }

    function clearOutcome() {
        el('answer').hidden = true;
        el('failure').hidden = true;
        el('run-state').textContent = '';
    }

    el('trial-text').addEventListener('input', () => { if (preview) dropPreview(); });

    el('trial-preview').addEventListener('click', async () => {
        const target = trialConnection();
        const start = el('trial-preview');
        start.disabled = true;
        try {
            preview = await request(config.urls.trial, { text: el('trial-text').value, connectionId: target.id });
            clearOutcome();
            showTarget();
            marked(el('preview-content'), preview.content);
            el('preview-instructions').textContent = preview.instructions;
            const kinds = Object.keys(preview.masked);
            el('preview-masks').replaceChildren(...(kinds.length
                ? kinds.map((kind) => make('span', 'tbx-pill is-warning', text['Mask.' + kind] + ' × ' + number(preview.masked[kind])))
                : [make('span', '', text['Trial.NothingMasked'])]));
            el('preview').hidden = false;
            el('preview-title').focus();
        } catch (error) {
            notify(error.message, 'error');
        } finally {
            renderTrialTarget();
        }
    });

    async function send() {
        if (!preview || running) return;
        const sent = preview;
        running = new AbortController();
        const mine = running;
        clearOutcome();
        el('send').disabled = true;
        el('cancel').hidden = false;
        el('run-state').textContent = text['Trial.Sending'];
        renderTrialTarget();
        try {
            const answer = await request(config.urls.run, { previewId: sent.id, connectionId: sent.connectionId }, mine.signal);
            if (preview !== sent) return;
            el('run-state').textContent = '';
            if (answer.ok) {
                el('answer-text').textContent = answer.text;
                const parts = [answer.model, number(answer.inputTokens), number(answer.outputTokens), number(answer.durationMs / 1000, 1)];
                el('answer-meta').textContent = fmt(text['Trial.Meta'], ...parts) + (answer.costUsd === null ? '' : ' · ' + fmt(text['Trial.MetaCost'], number(answer.costUsd, 4)));
                el('answer').hidden = false;
            } else {
                fail(answer.message, answer.next);
            }
        } catch (error) {
            if (preview === sent) {
                el('run-state').textContent = '';
                if (error.name === 'AbortError') el('run-state').textContent = text['Trial.Cancelled']; else fail(error.message, null);
            }
        } finally {
            running = null;
            el('send').disabled = false;
            el('cancel').hidden = true;
            renderTrialTarget();
            // The counts of today and of the last 30 days changed.
            load();
        }
    }

    // Another service gets the same text only when the person says so.
    function fail(message, next) {
        el('failure-text').textContent = message;
        const other = el('next');
        other.hidden = !next;
        el('next-adds').textContent = next?.adds || '';
        el('next-adds').hidden = !next?.adds;
        if (next) {
            other.textContent = fmt(text['Trial.TryNext'], next.name, next.model);
            other.onclick = () => {
                preview = Object.assign({}, preview, { connectionId: next.id, connectionName: next.name, model: next.model, adds: next.adds });
                showTarget();
                send();
            };
        }
        el('failure').hidden = false;
    }

    el('send').addEventListener('click', send);
    el('cancel').addEventListener('click', () => running?.abort());

    root.addEventListener('ai:reload', load);

    // ------------------------------------------------------------------ start

    tab.addEventListener('shown.bs.tab', () => {
        if (!state) load();
        if (!programs) look();
    });
    // The Jira assistant links here when there is no connection yet.
    if (window.location.hash === '#ai') window.bootstrap.Tab.getOrCreateInstance(tab).show();
})(window, document);
