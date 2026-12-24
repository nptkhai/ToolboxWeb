// The "pick up several" dialog of the Requests screen (window.ToolboxJiraAccept, markup in
// Views/JiraRequests/_AcceptDialog.cshtml): one subtask for each ticked parent, a row each.
//
// const dialog = window.ToolboxJiraAccept.create({
//   config,             // the page's config: subtaskFormUrl, limits, text
//   mover,              // jira-move.js: the parents' steps, and moving them
//   onCreated(groups)   // [{ issues, parentKey }]: new subtasks as Jira has them
// });
// dialog.open({ parents, today })
//
// Each parent is its own piece of work: its subtask is created first, then the parent moves on to
// "In Developing" (or "In Progress"). A row that fails does not stop the others; one whose outcome
// is unknown does, because Jira or the connection is probably down. The creation itself, and never
// making a second one, is shared with the dialog for one parent (jira-subtask.js).
(function (window, document) {
    'use strict';

    const READS_AT_ONCE = 4;

    function create({ config, mover, onCreated }) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraRequestRules;
        const single = window.ToolboxJiraSubtask;
        const $ = window.jQuery;
        const text = config.text;
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
        const notify = (message, tone) => window.Toolbox?.notify?.(message, tone);
        const pill = (name, category) => `<span class="tbx-pill ${mover.toneOf(category)}">${esc(name)}</span>`;

        const modal = document.getElementById('rq-accept-modal');
        const find = (name) => modal.querySelector(`[data-rq-accept-${name}]`);
        const els = {
            form: find('form'), fields: find('fields'), rows: find('rows'), state: find('state'),
            aiBar: find('ai-bar'), cancel: find('cancel'), edit: find('edit'), ok: find('ok'), close: modal.querySelector('.btn-close')
        };

        // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(modal);
        document.body.appendChild(host);

        // { today, phase: 'edit'|'running'|'done', rows }
        // rows: [{ parent, status: 'loading'|'error'|'blocked'|'ready', form, error, box, type, start, picker, initial,
        //          sent, route, move, state, key, issue, message, startError, fresh, ai }]   ai: the panel that suggests hours
        //   box: its <li>, kept while the results are shown; type, start: mover.list; sent: what is written
        //   state: wait | running | created | failed | missing | unknown;  move: { state } or the result of mover.write
        let now = null;
        const drafts = new Map();   // parent key → what was typed in a dialog that was closed

        const made = (row) => row.state === 'created';
        const complete = (row) => made(row) && !row.startError && (!row.route || Boolean(row.move?.ok));
        const open = () => now.rows.filter((row) => row.status === 'ready' && !made(row));
        const input = (row, name) => row.box.querySelector(`[data-rq-accept-input="${name}"]`);

        // One button for every row, once the estimate check let it (ToolboxAi.all).
        const ai = window.ToolboxAi;
        const aiAll = ai?.all(find('ai-all'), find('ai-state'), () => (now?.phase === 'edit' ? open().map((row) => row.ai).filter(Boolean) : []));
        if (!ai) els.aiBar.remove();

        // -------------------------------------------------------------- open and read

        async function start({ parents, today }) {
            const current = now = { today, phase: 'edit', rows: parents.map((parent) => ({ parent, status: 'loading', form: null, error: '', state: 'wait', key: '', message: '', startError: '' })) };
            mover.unwidget(els.rows);
            els.rows.innerHTML = '';
            current.rows.forEach((row) => {
                row.box = document.createElement('li');
                row.box.className = 'rq-accept-row';
                row.box.dataset.rqAcceptKey = row.parent.key;
                els.rows.appendChild(row.box);
                mover.loadLive(row.parent);
                draw(row);
            });
            render();
            window.bootstrap?.Modal.getOrCreateInstance(modal).show();
            const waiting = current.rows.slice();
            await Promise.all(Array.from({ length: READS_AT_ONCE }, async () => {
                while (waiting.length && now === current) await read(current, waiting.shift());
            }));
            if (now === current) focus();
        }

        async function read(current, row) {
            row.status = 'loading';
            draw(row);
            try {
                const form = row.form = await J.request(config.subtaskFormUrl + '?key=' + encodeURIComponent(row.parent.key), null, config);
                // What makes a subtask impossible is said instead of the fields.
                row.error = single.refusal(text, form);
                row.status = row.error ? 'blocked' : 'ready';
            } catch (error) {
                row.status = 'error';
                row.error = (error?.answered && error.message) || text['Create.FormFailed'];
            }
            // Closed, or taken out, in the meantime.
            if (now !== current || !current.rows.includes(row)) return;
            draw(row);
            update();
        }

        // -------------------------------------------------------------- a row

        function draw(row) {
            const { parent, form, box, status } = row;
            const id = 'rq-accept-' + parent.key;
            const priority = form?.priorities.find((p) => p.id === form.parentPriorityId)?.name || parent.priority;
            const field = (name, label, control) => `<div class="tbx-field rq-accept-${name}"><label class="tbx-field-label" for="${esc(id)}-${name}">${esc(label)}</label>${control}`
                + `<span class="tbx-field-error" id="${esc(id)}-${name}-error" data-rq-accept-error="${name}"></span></div>`;
            const textBox = (name, more) => `<input class="form-control" id="${esc(id)}-${name}" data-rq-accept-input="${name}" autocomplete="off" aria-describedby="${esc(id)}-${name}-error"${more || ''}>`;
            const pick = (name) => `<select class="form-select" id="${esc(id)}-${name}"></select>`;
            mover.unwidget(box);
            box.innerHTML = `<div class="rq-accept-parent">${J.keyLink(parent.key, config.browseBase, text.OpenInJira)}${form ? pill(form.parentStatus, form.parentStatusCategory) : pill(parent.status, parent.statusCategory)}`
                + `<span class="wf-prio ${J.priorityTone(priority)}">${esc(priority || '–')}</span></div>`
                + (status === 'ready'
                    ? field('title', text['Create.Titles'], `<textarea class="form-control" id="${esc(id)}-title" data-rq-accept-input="title" rows="1" aria-describedby="${esc(id)}-title-error"></textarea>`)
                        + field('type', text['Create.Type'], pick('type')) + field('start', text['Create.Start'], pick('start'))
                        + field('estimate', text['Field.Estimate'], textBox('estimate', ' maxlength="40"')) + field('due', text['Field.Due'], textBox('due'))
                    : `<div class="rq-accept-wait">${status === 'loading' ? `<span class="tbx-skeleton" role="status" aria-label="${esc(text.Loading)}"></span>`
                        : `<span class="wf-move-bad">${icon('triangle-alert')}<span>${esc(row.error)}</span></span>`
                            + (status === 'error' ? `<button type="button" class="btn btn-link btn-sm" data-rq-accept-retry>${esc(text.Retry)}</button>` : '')}</div>`)
                + `<button type="button" class="btn btn-link btn-sm rq-accept-remove" data-rq-accept-remove aria-label="${esc(fmt(text['Log.Remove'], parent.key))}" title="${esc(fmt(text['Log.Remove'], parent.key))}">${icon('x')}</button>`
                + '<div class="rq-accept-notes" data-rq-accept-notes></div><div class="ai-slot rq-accept-ai" data-rq-accept-ai></div>';
            if (status === 'ready') fill(row);
        }

        function fill(row) {
            const { form, box, parent } = row;
            row.type = mover.list(box.querySelector('.rq-accept-type select'));
            row.type.draw([{ text: text['Create.NoType'], value: '' }].concat(form.types.map((x) => ({ text: x.name, value: x.id }))), single.usualType(form));
            row.type.enable(form.types.length > 0);
            row.start = mover.list(box.querySelector('.rq-accept-start select'), null, true);
            row.start.draw([{ text: 'To Do', value: '', category: 'new' }, { text: 'In Progress', value: '1', category: 'indeterminate' }], '');
            input(row, 'title').value = rules.titleFor('accept', form.parentSummary, form.subtasks, '', config.maxTitleLength);
            // A field the project's create screen does not have is not sent.
            const has = (name, id) => { input(row, name).disabled = !form.fields.includes(id); return form.fields.includes(id); };
            input(row, 'estimate').value = has('estimate', 'timetracking') ? '2h' : '';
            if ($?.fn?.kendoDatePicker) {
                const locale = window.Toolbox?.format?.locale;
                if (locale && window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                row.picker = $(input(row, 'due')).kendoDatePicker({ format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy', change: () => { setError(row, 'due', ''); update(); } }).data('kendoDatePicker');
            } else {
                input(row, 'due').type = 'date';
            }
            const dated = has('due', 'duedate');
            row.picker?.enable(dated);
            setDue(row, dated ? now.today : '');
            if (ai && form.fields.includes('timetracking')) dressAi(row);
            row.initial = JSON.stringify(typed(row));
            const draft = drafts.get(parent.key);
            if (!draft) return;
            ['title', 'estimate'].forEach((name) => { input(row, name).value = draft[name]; });
            row.type.value = draft.type;
            row.start.value = draft.start;
            setDue(row, draft.due);
        }

        /** "Suggest hours" of one row: fills its estimate only when the person says so. */
        function dressAi(row) {
            row.ai = ai.estimate({
                browseBase: config.browseBase,
                request: () => ({ key: row.parent.key, title: titleOf(row) }),
                changed: () => aiAll.update(),
                onUse(written) {
                    const before = input(row, 'estimate').value;
                    const put = (value) => { input(row, 'estimate').value = value; setError(row, 'estimate', ''); };
                    put(written);
                    return () => put(before);
                }
            });
            row.box.querySelector('[data-rq-accept-ai]').replaceChildren(row.ai.el);
        }

        function setDue(row, iso) {
            if (row.picker) row.picker.value(J.dates.parseIsoDate(iso));
            else input(row, 'due').value = iso || '';
        }

        /** yyyy-MM-dd, '' when empty, null when what was typed is not a date. */
        function dueOf(row) {
            const box = input(row, 'due');
            if (!box.value.trim()) return '';
            return (row.picker ? J.dates.formatIsoDate(row.picker.value()) : box.value) || null;
        }

        const titleOf = (row) => input(row, 'title').value.replace(/\s+/g, ' ').trim();
        const typed = (row) => ({ title: titleOf(row), type: row.type.value, start: row.start.value, estimate: input(row, 'estimate').value, due: dueOf(row) });

        /** Where the parent goes afterwards: a route, null when it stays, undefined while its steps are being read. */
        function routeOf(row) {
            const { parent, form } = row;
            // Moved by someone since the list was read: its steps are not these any more.
            if (form && form.parentStatus !== parent.status) return null;
            const routes = mover.routesFor(parent);
            if (routes === null) return mover.live.get(parent.key)?.status === 'error' ? null : undefined;
            return rules.parentStart(parent, routes);
        }

        // -------------------------------------------------------------- what follows from what is typed

        function setError(row, name, message) {
            row.box.querySelector(`[data-rq-accept-error="${name}"]`).textContent = message || '';
            if (message) input(row, name).setAttribute('aria-invalid', 'true');
            else input(row, name).removeAttribute('aria-invalid');
        }

        function update() {
            if (now?.phase !== 'edit') return;
            const rows = open();
            now.rows.forEach((row) => {
                row.box.hidden = made(row);
                if (row.status !== 'ready' || made(row)) return;
                const route = routeOf(row);
                const { form } = row;
                const taken = rules.titleTaken(titleOf(row), form.subtasks);
                const due = dueOf(row);
                const notes = [
                    taken && fmt(text['Create.WarnTaken'], taken.key, taken.status),
                    due && form.parentDueDate && due > form.parentDueDate && fmt(text['Create.WarnDueLater'], J.displayDate(form.parentDueDate)),
                    due && due < now.today && text['Create.WarnDuePast']
                ].filter(Boolean);
                row.box.querySelector('[data-rq-accept-notes]').innerHTML = `<p class="wf-muted">${route ? icon('info') : ''}<span>${esc(
                    route ? fmt(text['Accept.ParentPath'], [form.parentStatus].concat(route.steps.map((s) => s.status)).join(' → '))
                        : route === null ? fmt(text['Accept.ParentStays'], form.parentStatus) : text['Accept.ParentReading'])}</span></p>`
                    + notes.map((note) => `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(note)}</span></p>`).join('');
            });
            const reading = now.rows.some((row) => row.status === 'loading') || rows.some((row) => routeOf(row) === undefined);
            els.ok.disabled = reading || !rows.length;
            els.ok.textContent = rows.length ? fmt(text['Accept.Submit'], number(rows.length)) : text['New.accept'];
            aiAll?.update();
            const last = now.rows.filter((row) => !made(row)).length < 2;
            els.rows.querySelectorAll('[data-rq-accept-remove]').forEach((button) => { button.disabled = last; });
        }

        /** Marks what is wrong, or fixes what each row sends and returns true. */
        function prepare() {
            open().forEach((row) => {
                const { title, type, start: started, due } = typed(row);
                const estimate = rules.estimateOf(input(row, 'estimate').value);
                setError(row, 'title', !title ? text['Accept.TitleNeeded'] : title.length > config.maxTitleLength ? fmt(text['Create.TitleLong'], number(config.maxTitleLength), title.slice(0, 40) + '…') : '');
                setError(row, 'estimate', estimate === null ? text['Accept.EstimateWrong'] : '');
                setError(row, 'due', due === null ? text['Create.DueWrong'] : '');
                row.sent = single.payload(row.parent.key, row.form, { title, type, estimate, due, start: started });
                row.route = routeOf(row) || null;
                row.state = 'wait';
                row.message = '';
            });
            const wrong = modal.querySelector('[aria-invalid="true"]');
            wrong?.focus();
            return !wrong;
        }

        // -------------------------------------------------------------- writing

        async function send(row, checkOnly) {
            const wasMade = made(row);
            row.state = 'running';
            row.message = row.startError = '';
            render();
            Object.assign(row, await single.write(config, Object.assign({ checkOnly }, row.sent), wasMade));
        }

        async function moveParent(row) {
            row.move = { state: 'running' };
            render();
            row.move = await mover.write({ issue: row.parent, route: row.route });
            const { issue, ok } = row.move;
            if (!issue) return;
            // Stopped half-way: what is left starts from where it is now.
            row.parent = Object.assign({}, row.parent, issue);
            if (!ok) row.route = rules.parentStart(row.parent, mover.routesFor(row.parent) || []) || row.route;
        }

        async function run() {
            const current = now;
            current.phase = 'running';
            for (const row of current.rows.filter((x) => x.sent && !complete(x))) {
                if (!made(row)) await send(row, row.state === 'unknown');
                if (row.state === 'unknown') break;
                if (made(row) && row.route && !row.move?.ok) await moveParent(row);
            }
            finish(current);
        }

        function finish(current) {
            const fresh = current.rows.filter((row) => row.fresh);
            fresh.forEach((row) => { row.fresh = false; drafts.delete(row.parent.key); ai?.used(row.ai?.runId, row.sent.estimate); });
            current.phase = 'done';
            if (fresh.length) onCreated(fresh.map((row) => ({ issues: [row.issue], parentKey: row.parent.key })));
            render();
            focus();
        }

        async function restart(row) {
            now.phase = 'running';
            await send(row, true);
            finish(now);
        }

        // -------------------------------------------------------------- drawing

        function resultHtml(row, i) {
            const { parent, issue, move, route } = row;
            const link = row.key ? `<a class="wf-key" href="${esc(J.browseUrl(config.browseBase, row.key))}" target="_blank" rel="noopener noreferrer">${esc(row.key)}</a>` : '';
            const bad = (message, more) => `<p class="wf-move-bad">${icon('triangle-alert')}<span>${esc(message)}${more || ''}</span></p>`;
            const retry = now.phase === 'done' ? ` <button type="button" class="btn btn-link btn-sm" data-rq-accept-restart="${i}">${esc(text['Create.StartRetry'])}</button>` : '';
            const name = route?.to.name;
            const parentLine = !route || !made(row) ? ''
                : !move || move.state === 'running' ? `<p class="wf-muted">${esc(fmt(text['Accept.ParentMoving'], parent.key, name))}</p>`
                    : move.ok ? `<p class="wf-move-ok">${icon('check')}<span>${esc(fmt(text['Accept.ParentMoved'], parent.key, name))}</span></p>`
                        : bad(fmt(text['Accept.ParentNotMoved'], parent.key, name) + (move.message ? ' ' + move.message : ''));
            return `<li><div class="rq-new-row">${J.keyLink(parent.key, config.browseBase, text.OpenInJira)}${icon('chevron-right', 12)}${link}<span class="rq-new-name">${esc(row.sent.summary)}</span>`
                + `${issue ? pill(issue.status, issue.statusCategory) : ''}${single.mark(config, row.state)}</div>`
                + (row.message ? `<p class="wf-muted">${esc(row.message)}</p>` : '')
                + (row.startError ? bad(fmt(text['Create.StartFailed'], row.startError), retry) : '')
                + parentLine + '</li>';
        }

        function render() {
            if (!now) return;
            const { phase } = now;
            const sent = now.rows.filter((row) => row.sent);
            const running = phase === 'running';
            const all = sent.length > 0 && sent.every(complete);
            const unknown = sent.some((row) => row.state === 'unknown');
            els.fields.hidden = phase !== 'edit';
            els.close.disabled = els.cancel.disabled = running;
            els.cancel.hidden = phase === 'done' && all;
            els.cancel.textContent = phase === 'done' ? text['Create.Close'] : text['Create.Cancel'];
            // An unknown one has to be looked for before its title can be sent again.
            els.edit.hidden = phase !== 'done' || unknown || !sent.some((row) => !made(row));
            els.state.innerHTML = phase === 'edit' ? ''
                : `<ul class="rq-new-rows">${sent.map(resultHtml).join('')}</ul><p class="wf-move-summary-line" role="status">${esc(running ? text['Create.Working'] : fmt(text['Accept.Summary'], number(sent.filter(complete).length), number(sent.length)))}</p>`;
            if (phase === 'edit') {
                update();
                return;
            }
            // A first move that failed has its own button.
            const again = sent.some((row) => !made(row) || (row.route && !row.move?.ok));
            els.ok.disabled = running;
            els.ok.textContent = running ? text['Create.Working'] : !again ? text['Create.Close'] : unknown ? text['Create.Check'] : text['Accept.Again'];
        }

        function focus() {
            if (!now || !modal.classList.contains('show')) return;
            if (now.phase !== 'edit') (els.ok.disabled ? els.cancel : els.ok).focus();
            else if (!els.rows.contains(document.activeElement)) (open().length ? input(open()[0], 'title') : els.cancel).focus();
        }

        // -------------------------------------------------------------- events

        els.form.addEventListener('submit', (event) => {
            event.preventDefault();
            if (!now || els.ok.disabled) return;
            const again = now.rows.some((row) => row.sent && (!made(row) || (row.route && !row.move?.ok)));
            if (now.phase === 'done' && !again) window.bootstrap?.Modal.getInstance(modal)?.hide();
            else if (now.phase === 'done' || prepare()) run();
        });

        els.edit.addEventListener('click', () => {
            now.phase = 'edit';
            render();
            focus();
        });

        els.state.addEventListener('click', (event) => {
            const button = event.target.closest('[data-rq-accept-restart]');
            if (button && now?.phase === 'done') restart(now.rows.filter((row) => row.sent)[Number(button.dataset.rqAcceptRestart)]);
        });

        const rowAt = (target) => now?.rows.find((row) => row.box === target.closest('[data-rq-accept-key]'));

        els.rows.addEventListener('input', (event) => {
            const name = event.target.dataset.rqAcceptInput;
            const row = name && rowAt(event.target);
            if (!row) return;
            // A title is one line, also when several are pasted.
            if (name === 'title' && /[\r\n]/.test(event.target.value)) event.target.value = event.target.value.replace(/\s*[\r\n]+\s*/g, ' ');
            setError(row, name, '');
            update();
        });
        els.rows.addEventListener('keydown', (event) => {
            if (event.key === 'Enter' && event.target.dataset.rqAcceptInput === 'title') event.preventDefault();
        });
        els.rows.addEventListener('click', (event) => {
            const row = rowAt(event.target);
            if (row && event.target.closest('[data-rq-accept-retry]')) {
                read(now, row);
            } else if (row && event.target.closest('[data-rq-accept-remove]')) {
                now.rows = now.rows.filter((x) => x !== row);
                row.ai?.close();
                mover.unwidget(row.box);
                row.box.remove();
                update();
                focus();
            }
        });

        modal.addEventListener('shown.bs.modal', focus);
        modal.addEventListener('hide.bs.modal', (event) => {
            if (now?.phase !== 'running') return;
            // Leaving now would hide what became of the subtasks.
            event.preventDefault();
            notify(text['Create.Working'], 'info');
        });
        modal.addEventListener('hidden.bs.modal', () => {
            const current = now;
            if (!current) return;
            if (current.phase === 'edit') {
                current.rows.filter((row) => row.status === 'ready' && !made(row)).forEach((row) => {
                    const left = typed(row);
                    if (JSON.stringify(left) !== row.initial) drafts.set(row.parent.key, left);
                    else drafts.delete(row.parent.key);
                });
            }
            now = null;
            current.rows.forEach((row) => row.ai?.close());
            mover.unwidget(els.rows);
            els.rows.innerHTML = '';
            const lost = current.rows.filter((row) => row.state === 'unknown').map((row) => row.parent.key);
            if (lost.length) notify(fmt(text['Create.LeftUnknown'], lost.join(', ')), 'error');
        });

        return {
            open: start,
            /** The steps of a parent of an unknown workflow were read. */
            onLive(key) {
                if (now?.rows.some((row) => row.parent.key === key)) update();
            }
        };
    }

    window.ToolboxJiraAccept = { create };
})(window, document);
