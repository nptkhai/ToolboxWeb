// The "new subtask" dialog of the Requests screen (window.ToolboxJiraSubtask, markup in
// Views/JiraRequests/_SubtaskDialog.cshtml).
//
// const dialog = window.ToolboxJiraSubtask.create({
//   config,            // the page's config: subtaskFormUrl, subtaskUrl, limits, text
//   mover,             // jira-move.js: the parent's steps, and moving it
//   onCreated(issues, parentKey)  // new subtasks as Jira has them; null in the list when one could not be read
// });
// dialog.open({ parent, kind, today, title })   // kind: "accept" | "redo" | "add" (rules.subtaskKind); today: yyyy-MM-dd;
//                                                // title: what the title box starts with, else worked out from the parent's
//
// One request per subtask, one after the other. A request without an answer leaves its row
// "unknown": the only way on is to look in Jira first (checkOnly), so a lost connection never makes
// a second subtask. The server looks again before each creation too (Services/JiraSubtaskService.cs).
(function (window, document) {
    'use strict';

    /**
     * Sends one creation (body: the server's JiraSubtaskRequest) and says what became of it, as the
     * fields of a row: { state: created | failed | missing | unknown, key, issue, message, startError, fresh }.
     * wasMade: the subtask is there already and only its first move is tried again.
     */
    async function write(config, body, wasMade) {
        try {
            const result = await window.ToolboxJira.request(config.subtaskUrl, body, config);
            const state = { created: 'created', found: 'created', failed: 'failed', missing: 'missing' }[result.outcome] || 'unknown';
            return { state, key: result.key, issue: result.issue, message: result.message || '', startError: result.startError || '', fresh: state === 'created' };
        } catch (error) {
            // Toolkit said no: nothing was sent to Jira. No answer at all: it may have been.
            const message = error?.answered ? error.message : config.text['Create.NoAnswer'];
            return { state: wasMade ? 'created' : error?.answered && !body.checkOnly ? 'failed' : 'unknown', message, startError: wasMade ? message : '' };
        }
    }

    /** Why no subtask can be made with this create form (GET subtaskFormUrl); empty when one can. */
    function refusal(text, form) {
        const fmt = window.ToolboxJira.template;
        return form.parentIsSubtask ? text['Create.ParentIsSubtask']
            : !form.issueTypeId ? fmt(text['Create.NotAllowed'], form.project)
                : form.otherRequired.length ? fmt(text['Create.OtherRequired'], form.otherRequired.join(', ')) : '';
    }

    /** The "Sub-task Type" a picked-up parent starts with. */
    const usualType = (form) => form.types.find((t) => t.name.toLowerCase() === 'developing')?.id || '';

    /** The body of write() for picking a parent up: its priority, and the subtasks there are now. */
    function payload(parentKey, form, { title, type, estimate, due, start }) {
        const { priorities } = form;
        return {
            parentKey, summary: title, typeId: type, estimate, dueDate: due, description: '', start: Boolean(start),
            priorityId: priorities.some((p) => p.id === form.parentPriorityId) ? form.parentPriorityId : priorities.length ? form.defaultPriorityId : '',
            known: form.subtasks.map((s) => s.key)
        };
    }

    /** What a row's state looks like in the list of results. */
    function mark(config, state) {
        const esc = window.ToolboxJira.escapeHtml;
        const icon = (name) => (window.Toolbox?.icon ? window.Toolbox.icon(name, 14) : '');
        const say = (key) => esc(config.text['Create.Row.' + key]);
        const bad = `<span class="wf-move-bad">${icon('triangle-alert')}${say('failed')}</span>`;
        return {
            wait: `<span class="wf-muted">${say('wait')}</span>`,
            running: `<span class="wf-muted">${say('running')}</span>`,
            created: `<span class="wf-move-ok">${icon('check')}${say('created')}</span>`,
            failed: bad, missing: bad,
            unknown: `<span class="rq-new-unknown">${icon('circle-alert')}${say('unknown')}</span>`
        }[state];
    }

    function create({ config, mover, onCreated }) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraRequestRules;
        const $ = window.jQuery;
        const text = config.text;
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
        const notify = (message, tone) => window.Toolbox?.notify?.(message, tone);
        const pill = (name, category) => `<span class="tbx-pill ${mover.toneOf(category)}">${esc(name)}</span>`;

        const modal = document.getElementById('rq-new-modal');
        const find = (name) => modal.querySelector(`[data-rq-new-${name}]`);
        const field = (name) => document.getElementById('rq-new-' + name);
        const els = {
            title: field('title'), form: find('form'), parent: find('parent'), state: find('state'), fields: find('fields'), warnings: find('warnings'),
            moveBox: find('parent-move'), ai: find('ai'), cancel: find('cancel'), edit: find('edit'), ok: find('ok'), close: modal.querySelector('.btn-close')
        };
        const inputs = {
            titles: field('titles'), type: mover.list(field('type')), start: mover.list(field('start'), null, true), estimate: field('estimate'), due: field('due'),
            priority: mover.list(field('priority')), description: field('description'), move: field('parent-move')
        };

        // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(modal);
        document.body.appendChild(host);

        // { parent, kind, form, phase: 'loading'|'error'|'edit'|'running'|'done', error, rows, move, ai }   ai: the panel that suggests hours
        // rows: [{ title, state, key, issue, message, startError }]; state: wait | running | created | failed | missing | unknown
        let now = null;
        const drafts = new Map();   // "kind:parent" → what was typed in a dialog that was closed

        // -------------------------------------------------------------- the due date

        let picker = null;

        function setDue(iso) {
            if (!picker && $?.fn?.kendoDatePicker) {
                const locale = window.Toolbox?.format?.locale;
                if (locale && window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                picker = $(inputs.due).kendoDatePicker({
                    format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy', change: warn
                }).data('kendoDatePicker');
            } else if (!picker) {
                inputs.due.type = 'date';
            }
            if (picker) picker.value(J.dates.parseIsoDate(iso));
            else inputs.due.value = iso || '';
        }

        /** yyyy-MM-dd, '' when empty, null when what was typed is not a date. */
        function due() {
            if (!inputs.due.value.trim()) return '';
            return (picker ? J.dates.formatIsoDate(picker.value()) : inputs.due.value) || null;
        }

        // -------------------------------------------------------------- open

        const draftId = () => now.kind + ':' + now.parent.key;

        async function open({ parent, kind, today, title }) {
            const current = now = { parent, kind, today, title, form: null, phase: 'loading', error: '', rows: [], move: null };
            els.title.textContent = text['Create.Title.' + kind];
            render();
            window.bootstrap?.Modal.getOrCreateInstance(modal).show();
            await read(current);
        }

        async function read(current) {
            current.phase = 'loading';
            render();
            try {
                current.form = await J.request(config.subtaskFormUrl + '?key=' + encodeURIComponent(current.parent.key), null, config);
                current.phase = 'edit';
            } catch (error) {
                current.phase = 'error';
                current.error = error?.message || text['Create.FormFailed'];
            }
            if (now !== current) return;
            // What makes a subtask impossible is said instead of the fields.
            const { form } = current;
            const blocked = !form ? '' : form.parentIsSubtask ? text['Create.ParentIsSubtask']
                : !form.issueTypeId ? fmt(text['Create.NotAllowed'], form.project)
                    : form.otherRequired.length ? fmt(text['Create.OtherRequired'], form.otherRequired.join(', ')) : '';
            if (blocked) Object.assign(current, { phase: 'error', error: blocked, blocked: true });
            if (current.phase === 'edit') fill();
            render();
            focus();
        }

        const options = (list) => list.map((x) => ({ text: x.name, value: x.id }));

        function fill() {
            const { form, kind } = now;
            const draft = drafts.get(draftId());
            const wanted = kind === 'redo' ? 'fixing bug' : 'developing';
            modal.querySelectorAll('[data-rq-new-field]').forEach((box) => {
                const id = box.dataset.rqNewField;
                box.hidden = id === 'type' ? !form.types.length : id === 'priority' ? !form.priorities.length : !form.fields.includes(id);
            });
            inputs.type.draw([{ text: text['Create.NoType'], value: '' }].concat(options(form.types)), form.types.find((t) => t.name.toLowerCase() === wanted)?.id || '');
            inputs.priority.draw(options(form.priorities), form.priorities.some((p) => p.id === form.parentPriorityId) ? form.parentPriorityId : form.defaultPriorityId);
            inputs.titles.value = now.title ?? rules.titleFor(kind, form.parentSummary, form.subtasks, text['Create.RedoPrefix'], config.maxTitleLength);
            // Picked up now, started on its day (owner decision 2026-12-22).
            inputs.start.draw([{ text: 'To Do', value: '', category: 'new' }, { text: 'In Progress', value: '1', category: 'indeterminate' }], '');
            inputs.estimate.value = '';
            inputs.description.value = '';
            inputs.move.checked = kind !== 'add';
            setDue(form.parentDueDate);
            if (draft) {
                ['titles', 'type', 'start', 'estimate', 'priority', 'description'].forEach((name) => { inputs[name].value = draft[name]; });
                setDue(draft.due);
                inputs.move.checked = draft.move;
            }
            dressAi();
            now.initial = JSON.stringify(typed());
            find('copy').disabled = !form.parentDescription.trim();
            field('description-hint').textContent = '';
            clearErrors();
        }

        /** "Suggest hours": fills the estimate only when the person says so. */
        function dressAi() {
            els.ai.replaceChildren();
            if (!window.ToolboxAi || !now.form.fields.includes('timetracking')) return;
            const { parent } = now;
            now.ai = window.ToolboxAi.estimate({
                browseBase: config.browseBase,
                request: () => ({ key: parent.key, title: inputs.titles.value.split('\n')[0].trim() }),
                onUse(written) {
                    const before = inputs.estimate.value;
                    const put = (value) => { inputs.estimate.value = value; setError('estimate', ''); };
                    put(written);
                    return () => put(before);
                }
            });
            els.ai.appendChild(now.ai.el);
        }

        const typed = () => ({
            titles: inputs.titles.value, type: inputs.type.value, start: inputs.start.value, estimate: inputs.estimate.value,
            due: due(), priority: inputs.priority.value, description: inputs.description.value, move: inputs.move.checked
        });

        // -------------------------------------------------------------- checking what is typed

        function setError(name, message) {
            const input = inputs[name];
            field(name + '-error').textContent = message || '';
            if (message) input.setAttribute('aria-invalid', 'true');
            else input.removeAttribute('aria-invalid');
        }

        const clearErrors = () => ['titles', 'estimate', 'due'].forEach((name) => setError(name, ''));

        /** The fields as they are sent, or null after showing what is wrong. */
        function values() {
            clearErrors();
            const { titles, twice, long } = rules.titlesOf(inputs.titles.value, config.maxTitleLength);
            const estimate = rules.estimateOf(inputs.estimate.value);
            const date = due();
            if (!titles.length) setError('titles', text['Create.TitleNeeded']);
            else if (titles.length > config.maxTitles) setError('titles', fmt(text['Create.TooMany'], number(config.maxTitles), number(titles.length)));
            else if (long.length) setError('titles', fmt(text['Create.TitleLong'], number(config.maxTitleLength), long[0].slice(0, 40) + '…'));
            else if (twice.length) setError('titles', fmt(text['Create.TitleTwice'], twice[0]));
            if (estimate === null) setError('estimate', text['Create.EstimateWrong']);
            if (date === null) setError('due', text['Create.DueWrong']);
            const wrong = modal.querySelector('[aria-invalid="true"]');
            if (wrong) {
                wrong.focus();
                return null;
            }
            const shown = (name) => !modal.querySelector(`[data-rq-new-field="${name}"]`).hidden;
            return {
                titles,
                fields: {
                    typeId: shown('type') ? inputs.type.value : '',
                    priorityId: shown('priority') ? inputs.priority.value : '',
                    estimate: shown('timetracking') ? estimate : '',
                    dueDate: shown('duedate') ? date : '',
                    description: shown('description') ? inputs.description.value.trim() : '',
                    start: Boolean(inputs.start.value)
                }
            };
        }

        /** What a person should know before pressing the button; none of it stops them. */
        function warn() {
            if (now?.phase !== 'edit') return;
            const { form, parent } = now;
            const there = form.subtasks.concat(now.rows.filter(made).map((row) => ({ key: row.key, summary: row.title, status: row.issue?.status || '' })));
            const { titles } = rules.titlesOf(inputs.titles.value, config.maxTitleLength);
            const date = due();
            const notes = [];
            titles.map((title) => rules.titleTaken(title, there)).filter(Boolean)
                .forEach((s) => notes.push(fmt(text['Create.WarnTaken'], s.key, s.status)));
            if (form.parentStatusCategory === 'done') notes.push(fmt(text['Create.WarnClosed'], form.parentStatus));
            if (date && form.parentDueDate && date > form.parentDueDate) notes.push(fmt(text['Create.WarnDueLater'], J.displayDate(form.parentDueDate)));
            if (date && date < now.today) notes.push(text['Create.WarnDuePast']);
            els.warnings.innerHTML = notes.map((note) => `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(note)}</span></p>`).join('');
            els.ok.textContent = titles.length > 1 ? fmt(text['Create.Submit.many'], number(titles.length)) : text['Create.Submit.one'];

            // Moving the parent too: only mine, only when it has not been started, only by steps that are known.
            const route = parentRoute();
            els.moveBox.hidden = !route;
            if (route) {
                els.moveBox.querySelector('label').textContent = fmt(text['Create.MoveParent'], parent.key, route.to.name);
                field('parent-move-hint').textContent = [parent.status].concat(route.steps.map((s) => s.status)).join(' → ');
            }
        }

        function parentRoute() {
            const { parent, form, kind } = now;
            // Moved by someone since the list was read: its steps are not these any more.
            if (form.parentStatus !== parent.status || (kind !== 'accept' && !parent.isMine)) return null;
            const routes = mover.routesFor(parent);
            if (routes === null) mover.loadLive(parent);
            return routes && rules.parentStart(parent, routes);
        }

        // -------------------------------------------------------------- writing

        const made = (row) => row.state === 'created';

        async function send(row, checkOnly) {
            const wasMade = made(row);
            row.state = 'running';
            row.message = row.startError = '';
            render();
            const known = now.form.subtasks.map((s) => s.key).concat(now.rows.filter((r) => r !== row && r.key).map((r) => r.key));
            Object.assign(row, await write(config, Object.assign({ parentKey: now.parent.key, summary: row.title, known, checkOnly }, now.fields), wasMade));
        }

        /** Goes on with what is not there yet, and stops at the first one that did not work. */
        async function run() {
            const current = now;
            current.phase = 'running';
            render();
            for (const row of current.rows.filter((r) => !made(r))) {
                await send(row, row.state === 'unknown');
                if (!made(row)) break;
            }
            await finish(current);
        }

        async function finish(current) {
            if (current.route && !current.move && current.rows.every(made)) {
                current.move = { state: 'running' };
                render();
                current.move = await mover.write({ issue: current.parent, route: current.route });
                const { issue } = current.move;
                if (issue) Object.assign(current.form, { parentStatus: issue.status, parentStatusCategory: issue.statusCategory });
            }
            const fresh = current.rows.filter((r) => r.fresh);
            fresh.forEach((r) => { r.fresh = false; });
            current.phase = 'done';
            if (current.rows.every(made)) drafts.delete(draftId());
            if (fresh.length) window.ToolboxAi?.used(current.ai?.runId, current.fields.estimate);
            if (fresh.length) onCreated(fresh.map((r) => r.issue), current.parent.key);
            render();
            focus();
        }

        async function restart(row) {
            now.phase = 'running';
            await send(row, true);
            await finish(now);
        }

        // -------------------------------------------------------------- drawing

        function rowHtml(row, i) {
            const link = row.key ? `<a class="wf-key" href="${esc(J.browseUrl(config.browseBase, row.key))}" target="_blank" rel="noopener noreferrer">${esc(row.key)}</a>` : '';
            const status = row.issue ? pill(row.issue.status, row.issue.statusCategory) : '';
            const retry = row.startError && now.phase === 'done'
                ? ` <button type="button" class="btn btn-link btn-sm" data-rq-new-restart="${i}">${esc(text['Create.StartRetry'])}</button>` : '';
            return `<li><div class="rq-new-row">${link}<span class="rq-new-name">${esc(row.title)}</span>${status}${mark(config, row.state)}</div>`
                + (row.message ? `<p class="wf-muted">${esc(row.message)}</p>` : '')
                + (row.startError ? `<p class="wf-move-bad">${icon('triangle-alert')}<span>${esc(fmt(text['Create.StartFailed'], row.startError))}${retry}</span></p>` : '')
                + '</li>';
        }

        function moveHtml() {
            const { parent, move, route } = now;
            if (!route) return '';
            const outcome = !move ? `<span class="wf-muted">${esc(text['Create.Row.wait'])}</span>`
                : move.state === 'running' ? `<span class="wf-muted">${esc(text['Create.Row.running'])}</span>`
                    : move.ok ? `<span class="wf-move-ok">${icon('check')}${esc(text['Create.ParentMoved'])}</span>`
                        : `<span class="wf-move-bad">${icon('triangle-alert')}${esc(text['Create.ParentNotMoved'])}</span>`;
            return `<li><div class="rq-new-row">${J.keyLink(parent.key, config.browseBase, text.OpenInJira)}<span class="rq-new-name">${esc(fmt(text['Create.MoveParent'], parent.key, route.to.name))}</span>${outcome}</div>`
                + (move?.message ? `<p class="wf-muted">${esc(move.message)}</p>` : '') + '</li>';
        }

        function stateHtml() {
            if (now.phase === 'loading') return `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">${'<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>'.repeat(3)}</div>`;
            if (now.phase === 'error') return `<div class="tbx-error-state" role="alert">${icon('triangle-alert', 16)}<p class="mb-0">${esc(now.error)}</p></div>`;
            if (now.phase === 'edit') return '';
            const count = now.rows.filter(made).length;
            const line = now.phase === 'running' ? text['Create.Working'] : fmt(text['Create.Summary'], number(count), number(now.rows.length));
            return `<ul class="rq-new-rows">${now.rows.map(rowHtml).join('')}${moveHtml()}</ul><p class="wf-move-summary-line" role="status">${esc(line)}</p>`;
        }

        function render() {
            if (!now) return;
            const { parent, form, phase, rows } = now;
            const status = form ? pill(form.parentStatus, form.parentStatusCategory) : pill(parent.status, parent.statusCategory);
            const date = form ? form.parentDueDate : parent.dueDate;
            els.parent.innerHTML = `${J.keyLink(parent.key, config.browseBase, text.OpenInJira)}${status}<span class="wf-muted">${esc(date ? fmt(text['Create.ParentDue'], J.displayDate(date)) : text.NoDue)}</span>`
                + `<p>${esc(form ? form.parentSummary : parent.summary)}</p>`;
            els.state.innerHTML = stateHtml();
            els.warnings.innerHTML = '';
            els.fields.hidden = phase !== 'edit';
            const running = phase === 'running';
            const all = rows.length > 0 && rows.every(made);
            const unknown = rows.some((r) => r.state === 'unknown');
            els.close.disabled = els.cancel.disabled = running;
            els.cancel.hidden = phase === 'done' && all;
            els.cancel.textContent = phase === 'done' || phase === 'error' ? text['Create.Close'] : text['Create.Cancel'];
            // An unknown one has to be looked for before its title can be sent again.
            els.edit.hidden = phase !== 'done' || all || unknown;
            els.ok.hidden = Boolean(now.blocked);
            els.ok.disabled = running || phase === 'loading';
            els.ok.textContent = running ? text['Create.Working'] : phase === 'error' ? text.Retry
                : phase === 'done' ? (all ? text['Create.Close'] : unknown ? text['Create.Check'] : text['Create.Again']) : text['Create.Submit.one'];
            if (phase === 'edit') warn();
        }

        function focus() {
            if (!now || !modal.classList.contains('show')) return;
            if (now.phase === 'edit') {
                inputs.titles.focus();
                inputs.titles.setSelectionRange(inputs.titles.value.length, inputs.titles.value.length);
            } else {
                (els.ok.hidden || els.ok.disabled ? els.cancel : els.ok).focus();
            }
        }

        // -------------------------------------------------------------- events

        els.form.addEventListener('submit', async (event) => {
            event.preventDefault();
            if (!now || els.ok.disabled) return;
            if (now.phase === 'error') {
                read(now);
            } else if (now.phase === 'done') {
                if (now.rows.every(made)) window.bootstrap?.Modal.getInstance(modal)?.hide();
                else run();
            } else if (now.phase === 'edit') {
                const sent = values();
                if (!sent) return;
                now.fields = sent.fields;
                now.route = !els.moveBox.hidden && inputs.move.checked ? parentRoute() : null;
                // Back from "edit": the ones already made stay in the list.
                now.rows = now.rows.filter(made).concat(sent.titles.map((title) => ({ title, state: 'wait', key: '', message: '' })));
                run();
            }
        });

        els.edit.addEventListener('click', () => {
            inputs.titles.value = now.rows.filter((r) => !made(r)).map((r) => r.title).join('\n');
            now.phase = 'edit';
            render();
            focus();
        });

        els.state.addEventListener('click', (event) => {
            const button = event.target.closest('[data-rq-new-restart]');
            if (button) restart(now.rows[Number(button.dataset.rqNewRestart)]);
        });

        find('copy').addEventListener('click', () => {
            const copied = now.form.parentDescription.trim();
            const own = inputs.description.value.trim();
            inputs.description.value = (own ? own + '\n\n' : '') + copied;
            // "!screen.png!" and "[^file.docx]" name files attached to the parent.
            field('description-hint').textContent = /![^!\s][^!\n]*\.\w{2,5}(\|[^!\n]*)?!|\[\^[^\]]+\]/.test(copied) ? text['Create.CopiedFiles'] : '';
            inputs.description.focus();
        });

        modal.querySelectorAll('[data-rq-new-quick]').forEach((chip) => chip.addEventListener('click', () => {
            inputs.estimate.value = chip.dataset.rqNewQuick;
            setError('estimate', '');
        }));

        inputs.titles.addEventListener('input', () => { setError('titles', ''); warn(); });
        inputs.estimate.addEventListener('input', () => setError('estimate', ''));
        inputs.due.addEventListener('input', () => { setError('due', ''); warn(); });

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
            current.ai?.close();
            const left = JSON.stringify(typed());
            if (current.phase === 'edit' && left !== current.initial) drafts.set(draftId(), JSON.parse(left));
            now = null;
            if (current.rows.some((r) => r.state === 'unknown')) notify(fmt(text['Create.LeftUnknown'], current.parent.key), 'error');
        });

        return {
            open,
            /** The steps of a parent of an unknown workflow were read. */
            onLive(key) {
                if (now?.parent.key === key) warn();
            }
        };
    }

    window.ToolboxJiraSubtask = { create, write, mark, refusal, usualType, payload };
})(window, document);
