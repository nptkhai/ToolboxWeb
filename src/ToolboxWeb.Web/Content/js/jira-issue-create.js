// The "new issue" dialog of the Project tree (window.ToolboxJiraIssueCreate, markup in
// Views/JiraTree/_IssueDialog.cshtml).
//
// const dialog = window.ToolboxJiraIssueCreate.create({
//   config,                      // the page's config: issueFormUrl, issueUrl, limits, text, issueText
//   mover,                       // jira-move.js: its pickers
//   users(),                     // the people of the catalog: [{ name, displayName }]
//   onCreated(issue, epicKey)    // the new issue as the tree lists it, or null when it could not be read
// });
// dialog.open({ project, projectName, epic, today })   // epic: '' for an issue right under the project
//
// The project and the branch are shown, never asked: the server checks them again before writing.
// A request without an answer leaves the outcome "unknown": the only way on is to look in Jira
// first (checkOnly). When Jira does not show it, trying again asks to confirm that, since its
// search can be behind (Services/JiraIssueCreateService.cs).
(function (window, document) {
    'use strict';

    function create({ config, mover, users, onCreated }) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraRequestRules;
        const treeRules = window.ToolboxJiraTreeRules;
        const $ = window.jQuery;
        // Some texts have the name of one of the "new subtask" dialog's: here the issue's own win.
        const text = Object.assign({}, config.text, config.issueText);
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
        const notify = (message, tone) => window.Toolbox?.notify?.(message, tone);

        const modal = document.getElementById('jt-new-modal');
        const find = (name) => modal.querySelector(`[data-jt-new-${name}]`);
        const field = (name) => document.getElementById('jt-new-' + name);
        const els = {
            form: find('form'), place: find('place'), state: find('state'), fields: find('fields'), warnings: find('warnings'), sure: find('sure'),
            cancel: find('cancel'), edit: find('edit'), ok: find('ok'), close: modal.querySelector('.btn-close')
        };
        const inputs = {
            type: mover.list(field('type'), () => fitType()), title: field('title'), estimate: field('estimate'), due: field('due'),
            priority: mover.list(field('priority')), assignee: mover.list(field('assignee')), description: field('description'), sure: field('sure')
        };

        // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(modal);
        document.body.appendChild(host);

        // { project, projectName, epic, today, form, phase, error, blocked, body, message, key, initial }
        // phase: loading | error | edit | running | failed | unknown | missing | done
        let now = null;
        const drafts = new Map();   // "project:epic" → what was typed in a dialog that was closed

        // -------------------------------------------------------------- the due date

        let picker = null;

        function setDue(iso) {
            if (!picker && $?.fn?.kendoDatePicker) {
                const locale = window.Toolbox?.format?.locale;
                if (locale && window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                picker = $(inputs.due).kendoDatePicker({ format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy', change: warn }).data('kendoDatePicker');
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

        const draftId = () => now.project + ':' + now.epic;

        async function open({ project, projectName, epic, today }) {
            now = { project, projectName, epic, today, form: null, phase: 'loading', error: '', body: null, message: '', key: '' };
            render();
            window.bootstrap?.Modal.getOrCreateInstance(modal).show();
            await read(now);
        }

        async function read(current) {
            current.phase = 'loading';
            current.blocked = false;
            render();
            try {
                const query = new URLSearchParams({ project: current.project, epic: current.epic, full: 'true' });
                current.form = await J.request(config.issueFormUrl + '?' + query.toString(), null, config);
                current.phase = 'edit';
            } catch (error) {
                current.phase = 'error';
                current.error = error?.message || text['Create.FormFailed'];
            }
            if (now !== current) return;
            if (current.form) {
                current.types = treeRules.issueTypes(current.form.types).filter((x) => !current.epic || x.takesEpic);
                const blocked = !current.form.types.length ? fmt(text['Create.NotAllowed'], current.project)
                    : current.epic && !current.form.epic ? fmt(text['Create.WrongBranch'], current.epic, current.project)
                        : !current.types.length ? fmt(text['Why.noEpicField'], current.project) : '';
                if (blocked) Object.assign(current, { phase: 'error', error: blocked, blocked: true });
                else fill();
            }
            render();
            focus();
        }

        const typeNow = () => now.types.find((x) => x.id === inputs.type.value) || now.types[0];

        function fill() {
            const draft = drafts.get(draftId());
            const people = users();
            // Me first; without a synced catalog there is still me and "nobody yet".
            const { me } = now.form;
            inputs.type.draw(now.types.map((x) => ({ text: x.name, value: x.id })), now.types[0].id);
            inputs.assignee.draw([{ text: text['Create.Me'], value: me }, { text: text['Create.Nobody'], value: '' }]
                .concat(people.filter((x) => x.name.toLowerCase() !== me.toLowerCase()).map((x) => ({ text: x.displayName ? `${x.displayName} (${x.name})` : x.name, value: x.name }))), me);
            inputs.title.value = inputs.estimate.value = inputs.description.value = '';
            setDue('');
            fitType();
            if (draft) {
                ['type', 'title', 'estimate', 'assignee', 'description'].forEach((name) => { inputs[name].value = draft[name]; });
                fitType();
                inputs.priority.value = draft.priority;
                setDue(draft.due);
            }
            clearErrors();
            now.initial = JSON.stringify(typed());
        }

        /** Each type has its own create screen: only its fields show. */
        function fitType() {
            if (!now?.types) return;
            const type = typeNow();
            modal.querySelectorAll('[data-jt-new-field]').forEach((box) => { box.hidden = !type.fields.includes(box.dataset.jtNewField); });
            const kept = inputs.priority.value;
            inputs.priority.draw(type.priorities.map((x) => ({ text: x.name, value: x.id })), type.priorities.some((x) => x.id === kept) ? kept : type.defaultPriorityId);
            warn();
        }

        const typed = () => ({
            type: inputs.type.value, title: inputs.title.value, estimate: inputs.estimate.value, due: due(), priority: inputs.priority.value,
            assignee: inputs.assignee.value, description: inputs.description.value
        });

        // -------------------------------------------------------------- checking what is typed

        function setError(name, message) {
            field(name + '-error').textContent = message || '';
            if (message) inputs[name].setAttribute('aria-invalid', 'true');
            else inputs[name].removeAttribute('aria-invalid');
        }

        const clearErrors = () => ['title', 'estimate', 'due'].forEach((name) => setError(name, ''));

        /** The issue as it is sent, or null after showing what is wrong. */
        function values() {
            clearErrors();
            const title = inputs.title.value.replace(/\s+/g, ' ').trim();
            const estimate = rules.estimateOf(inputs.estimate.value);
            const date = due();
            if (!title) setError('title', text['Create.TitleNeeded']);
            else if (title.length > config.maxTitleLength) setError('title', fmt(text['Create.TitleTooLong'], number(config.maxTitleLength), number(title.length)));
            if (estimate === null) setError('estimate', text['Create.EstimateWrong']);
            if (date === null) setError('due', text['Create.DueWrong']);
            const wrong = modal.querySelector('[aria-invalid="true"]');
            if (wrong) {
                wrong.focus();
                return null;
            }
            const has = (name) => typeNow().fields.includes(name);
            return {
                project: now.project, epicKey: now.epic, typeId: typeNow().id, summary: title,
                priorityId: has('priority') ? inputs.priority.value : '',
                estimate: has('timetracking') ? estimate : '',
                dueDate: has('duedate') ? date : '',
                assigneeName: has('assignee') ? inputs.assignee.value : '',
                description: has('description') ? inputs.description.value.trim() : '',
                lastNumber: now.form.lastNumber
            };
        }

        /** What a person should know before pressing the button; only a field Toolkit cannot fill stops them. */
        function warn() {
            if (now?.phase !== 'edit') return;
            const type = typeNow();
            const notes = [];
            const twin = rules.titleTaken(inputs.title.value.trim(), now.form.recent);
            const date = due();
            const missing = type.otherRequired.length > 0;
            if (missing) notes.push(fmt(text['Create.OtherRequired'], type.name, type.otherRequired.join(', ')));
            if (inputs.title.value.trim() && twin) notes.push(fmt(text['Create.WarnTwin'], twin.key, twin.status));
            if (now.form.epic?.statusCategory === 'done') notes.push(fmt(text['Create.WarnEpicDone'], now.form.epic.key, now.form.epic.status));
            if (date && date < now.today) notes.push(text['Create.WarnDuePast']);
            if (date && now.form.epic?.dueDate && date > now.form.epic.dueDate) notes.push(fmt(text['Create.WarnDueLater'], J.displayDate(now.form.epic.dueDate)));
            els.warnings.innerHTML = notes.map((x) => `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(x)}</span></p>`).join('');
            els.ok.disabled = missing;
            els.ok.textContent = fmt(text['Create.Submit'], type.name);
        }

        // -------------------------------------------------------------- writing

        async function send(checkOnly) {
            const current = now;
            current.phase = 'running';
            render();
            let result;
            try {
                result = await J.request(config.issueUrl, Object.assign({}, current.body, { checkOnly }), config);
            } catch (error) {
                // Toolkit said no: nothing was sent to Jira. No answer at all: it may have been.
                result = { outcome: error?.answered && !checkOnly ? 'failed' : 'unknown', message: error?.answered ? error.message : text['Create.NoAnswer'] };
            }
            const phase = { created: 'done', found: 'done', failed: 'failed', missing: 'missing' }[result.outcome] || 'unknown';
            Object.assign(current, { phase, message: result.message || '', key: result.key || '' });
            if (phase !== 'done') {
                inputs.sure.checked = false;
                render();
                focus();
                return;
            }
            drafts.delete(draftId());
            now = null;
            window.bootstrap?.Modal.getInstance(modal)?.hide();
            notify(fmt(text['Create.Done'], current.key, current.epic || current.project), 'success');
            onCreated(result.issue || null, current.epic);
        }

        // -------------------------------------------------------------- drawing

        function stateHtml() {
            const { phase } = now;
            if (phase === 'loading') return `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">${'<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>'.repeat(3)}</div>`;
            if (phase === 'error') return `<div class="tbx-error-state" role="alert">${icon('triangle-alert', 16)}<p class="mb-0">${esc(now.error)}</p></div>`;
            if (phase === 'edit') return '';
            const title = `<p class="jt-new-sent">${esc(now.body.summary)}</p>`;
            if (phase === 'running') return `${title}<p class="wf-move-summary-line" role="status">${esc(text['Create.Working'])}</p>`;
            const bad = phase === 'failed';
            return `${title}<div class="tbx-error-state" role="alert">${icon(bad ? 'triangle-alert' : 'circle-alert', 16)}<div><p class="mb-1"><strong>${esc(text['Create.State.' + phase])}</strong></p><p class="mb-0">${esc(now.message)}</p></div></div>`;
        }

        function render() {
            if (!now) return;
            const { phase, form, epic, project, projectName } = now;
            const locked = (label, value, title) => `<div><span class="jt-new-label">${icon('lock', 12)}${esc(label)}</span><strong>${esc(value)}</strong>${title ? `<span class="jt-new-name">${esc(title)}</span>` : ''}</div>`;
            els.place.innerHTML = locked(text.Project, project, projectName)
                + (epic ? locked(text['Create.Branch'], epic, form?.epic?.summary || '') : locked(text['Create.Branch'], text['Create.RootBranch'], text['Create.RootNote']));
            els.state.innerHTML = stateHtml();
            els.fields.hidden = phase !== 'edit';
            els.warnings.innerHTML = '';
            const running = phase === 'running';
            els.sure.hidden = phase !== 'missing';
            els.close.disabled = els.cancel.disabled = running;
            els.cancel.textContent = phase === 'edit' || phase === 'loading' || running ? text['Create.Cancel'] : text['Create.Close'];
            els.edit.hidden = phase !== 'failed' && phase !== 'missing';
            els.ok.hidden = Boolean(now.blocked) || phase === 'failed';
            els.ok.disabled = running || phase === 'loading' || phase === 'missing' && !inputs.sure.checked;
            els.ok.textContent = running ? text['Create.Working'] : phase === 'error' ? text.Retry : phase === 'unknown' ? text['Create.Check']
                : phase === 'missing' ? text['Create.AgainIssue'] : fmt(text['Create.Submit'], 'issue');
            if (phase === 'edit') warn();
        }

        function focus() {
            if (!now || !modal.classList.contains('show')) return;
            if (now.phase === 'edit') inputs.title.focus();
            else ([els.ok, els.edit, els.cancel].find((x) => !x.hidden && !x.disabled) || els.cancel).focus();
        }

        // -------------------------------------------------------------- events

        els.form.addEventListener('submit', (event) => {
            event.preventDefault();
            if (!now || els.ok.hidden || els.ok.disabled) return;
            if (now.phase === 'error') read(now);
            else if (now.phase === 'unknown') send(true);
            else if (now.phase === 'missing') send(false);
            else if (now.phase === 'edit') {
                const body = values();
                if (!body) return;
                now.body = body;
                send(false);
            }
        });

        els.edit.addEventListener('click', () => {
            now.phase = 'edit';
            render();
            focus();
        });

        inputs.sure.addEventListener('change', () => { els.ok.disabled = !inputs.sure.checked; });

        modal.querySelectorAll('[data-jt-new-quick]').forEach((chip) => chip.addEventListener('click', () => {
            inputs.estimate.value = chip.dataset.jtNewQuick;
            setError('estimate', '');
        }));
        inputs.title.addEventListener('input', () => { setError('title', ''); warn(); });
        inputs.estimate.addEventListener('input', () => setError('estimate', ''));
        inputs.due.addEventListener('input', () => { setError('due', ''); warn(); });

        modal.addEventListener('shown.bs.modal', focus);
        modal.addEventListener('hide.bs.modal', (event) => {
            if (now?.phase !== 'running') return;
            // Leaving now would hide what became of the issue.
            event.preventDefault();
            notify(text['Create.Working'], 'info');
        });
        modal.addEventListener('hidden.bs.modal', () => {
            const current = now;
            if (!current) return;
            const left = current.form && !current.blocked ? JSON.stringify(typed()) : '';
            if (left && (current.phase === 'edit' && left !== current.initial || current.phase === 'failed')) drafts.set(draftId(), JSON.parse(left));
            now = null;
            if (current.phase === 'unknown' || current.phase === 'missing') notify(fmt(text['Create.LeftUnknownIssue'], current.body.summary), 'error');
        });

        return { open };
    }

    window.ToolboxJiraIssueCreate = { create };
})(window, document);
