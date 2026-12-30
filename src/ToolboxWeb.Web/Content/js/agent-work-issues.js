// AI work (/ai-work.html): what the screen knows of an issue besides its files. Which issues are listed
// (the person's own, or those a query finds), the choices kept for each (workflow, repositories, prompt,
// done; /AgentWork/Choice), the bar that starts the next steps, everybody's subtasks and the shared
// issue view. The page (agent-work.js) draws the list and the rest of the detail and calls this:
//   const issues = ToolboxAgentWorkIssues.create({ config, prefs, savePrefs, request, runner, jiraOf, startRun, onChange, onFrom })
//   issues.load()                choices and prompts; issues.choices: key → { workflow, sources, promptId, closedAt }
//   issues.barHtml(row), issues.subtasksHtml(row), issues.rowHtml(row), issues.mount(host, row), issues.hold()
//   issues.from(), issues.fromLabel(), issues.openFrom()      which issues are listed
// Nothing here writes to Jira.
(function (window, document) {
    'use strict';

    const MAX_SAVED = 20;

    function create({ config, prefs, savePrefs, request, runner, jiraOf, startRun, onChange, onFrom }) {
        const rules = window.ToolboxAgentWorkRules;
        const J = window.ToolboxJira;
        const Toolbox = window.Toolbox;
        const { text } = config;
        const esc = J.escapeHtml;
        const fmt = (template, ...args) => String(template).replace(/\{(\d)\}/g, (_, n) => args[Number(n)] ?? '');
        const t = (key, ...args) => esc(fmt(text[key], ...args));
        const icon = (name, size) => Toolbox.icon(name, size || 16);
        const choices = {};
        let prompts = [];
        const drafts = new Map();       // issue key → { steps, note }: only until the next run

        const draftOf = (key) => { if (!drafts.has(key)) drafts.set(key, { steps: 1, note: '' }); return drafts.get(key); };
        const flowName = (id) => text[id === 'eight' ? 'Flow.eightFull' : 'Flow.docs'];

        // -------------------------------------------------------------- what was chosen for an issue

        async function load() {
            const answer = await request('Choices');
            Object.keys(choices).forEach((key) => delete choices[key]);
            answer.issues.forEach((x) => { choices[x.key] = x; });
            prompts = answer.prompts;
        }

        async function choose(row, change) {
            const now = choices[row.key] || { key: row.key, workflow: '', sources: row.isNew ? row.sources : [], promptId: null, closedAt: null };
            const next = { ...now, ...change };
            choices[row.key] = next;
            onChange();
            try {
                await request('Choice', { key: row.key, workflow: next.workflow, sources: next.sources, promptId: next.promptId, closed: Boolean(next.closedAt) });
            } catch (error) {
                if (choices[row.key] === next) choices[row.key] = now;
                onChange();
                Toolbox.notify(error.message || text.LoadFailed, 'error');
            }
        }

        const promptOf = (row) => (prompts.some((x) => x.id === choices[row.key]?.promptId) ? choices[row.key].promptId : null);

        // -------------------------------------------------------------- the bar that starts the next steps

        /** What the person typed or picked for the run only goes to the AI with Step 1; the eight steps always take it. */
        const takesWords = (row, steps) => row.workflow === 'eight' || steps.split(',').includes('1');

        function barHtml(row) {
            const left = rules.nextSteps(row);
            if (!left.length) return '';
            const draft = draftOf(row.key);
            const count = Math.min(draft.steps, left.length);
            const steps = rules.stepsFor(row, count);
            const have = runner()?.workflows;
            const repos = runner()?.repos || [];
            const begins = left[0] === 1;
            const needsRepo = begins && row.workflow === 'docs' && !row.sources.length;
            const flows = row.isNew
                ? `<select class="form-select form-select-sm" id="aw-bar-flow" data-aw-bar="flow">${Object.keys(rules.WORKFLOWS).map((id) => `<option value="${id}"${id === row.workflow ? ' selected' : ''}${have && !have.includes(id) && id !== row.workflow ? ' disabled' : ''}>${esc(have && !have.includes(id) ? fmt(text['Bar.FlowMissing'], flowName(id)) : flowName(id))}</option>`).join('')}</select>`
                : `<span class="aw-bar-fixed">${esc(flowName(row.workflow))}</span>`;
            const sources = begins
                ? `<div class="dropdown aw-source"><button type="button" class="btn btn-outline-secondary btn-sm" id="aw-bar-repos" data-bs-toggle="dropdown" data-bs-auto-close="outside" aria-expanded="false" aria-describedby="aw-bar-repos-label"><span data-aw-bar-repos>${esc(row.sources.join(', ') || text['Bar.ReposNone'])}</span>${icon('chevron-down')}</button><div class="dropdown-menu aw-source-menu" role="group" aria-labelledby="aw-bar-repos-label">${repos.map((x) => `<label><input class="form-check-input" type="checkbox" value="${esc(x)}" data-aw-bar="repo"${row.sources.some((s) => s.toLowerCase() === x.toLowerCase()) ? ' checked' : ''}>${esc(x)}</label>`).join('') || `<span class="aw-muted">${t('Loading')}</span>`}</div></div>`
                : `<span class="aw-bar-fixed">${esc(row.sources.join(', ') || text['Sources.None'])}</span>`;
            const words = takesWords(row, steps);
            const missing = have && !have.includes(row.workflow) && row.isNew;
            const field = (id, label, control) => `<div class="aw-bar-field">${/<select|<input|<textarea/.test(control) && id !== 'repos' ? `<label for="aw-bar-${id}">${label}</label>` : `<span class="aw-bar-label" id="aw-bar-${id}-label">${label}</span>`}${control}</div>`;
            return `<section class="aw-bar" aria-label="${t('Bar.Label')}"><div class="aw-bar-fields">
                    ${field('flow', t('Order.Flow'), flows)}
                    ${field('repos', t('Bar.Repos'), sources)}
                    ${words ? field('prompt', t('Bar.Prompt'), `<select class="form-select form-select-sm" id="aw-bar-prompt" data-aw-bar="prompt"><option value="">${t('Bar.PromptNone')}</option>${prompts.map((x) => `<option value="${x.id}"${x.id === promptOf(row) ? ' selected' : ''}>${esc(x.name)}</option>`).join('')}</select>`) : ''}
                    ${field('steps', t('Bar.Steps'), `<select class="form-select form-select-sm" id="aw-bar-steps" data-aw-bar="steps">${left.map((_, n) => `<option value="${n + 1}"${n + 1 === count ? ' selected' : ''}>${n + 1}</option>`).join('')}</select>`)}
                    <button type="button" class="btn btn-primary btn-sm" id="aw-bar-go" data-aw-bar-go${needsRepo || missing ? ' disabled' : ''}>${icon('play')}${t('Bar.Go', steps.replace(/,/g, ', '))}</button>
                </div>
                ${words ? `<div class="aw-bar-field"><label for="aw-bar-note">${t('Bar.Note')}</label><textarea class="form-control form-control-sm" id="aw-bar-note" rows="1" maxlength="4000" placeholder="${t('Bar.NoteHint')}" data-aw-bar-note>${esc(draft.note)}</textarea></div>` : ''}
                ${begins && !missing ? `<p class="aw-muted" data-aw-bar-hint>${t(needsRepo ? 'Bar.NeedRepo' : 'Now.startText')}</p>` : missing ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Order.FlowMissing')} <button type="button" class="btn btn-link btn-sm p-0" data-aw-act="createflow">${t('Order.FlowCreate')}</button></span></p>` : ''}</section>`;
        }

        async function go(row) {
            const draft = draftOf(row.key);
            const steps = rules.stepsFor(row, draft.steps);
            const words = takesWords(row, steps);
            const button = document.querySelector('[data-aw-bar-go]');
            if (button) button.disabled = true;
            // The detail is drawn again from now on, also when the message still had the caret.
            document.activeElement?.blur?.();
            const started = await startRun({ key: row.key, steps, sources: row.sources, workflow: row.workflow, question: words ? draft.note.trim() : '', promptId: words ? promptOf(row) : null, follow: false });
            // One step again for the next time (owner, 2026-12-30).
            if (started) drafts.delete(row.key);
            onChange(true);
        }

        /** The bar is in use: drawing the detail again would close its list or move the caret. */
        const isBusy = () => Boolean(document.querySelector('.aw-bar .dropdown-menu.show') || document.activeElement?.matches?.('[data-aw-bar-note], select[data-aw-bar]'));

        function bind(rowNow) {
            document.addEventListener('change', (event) => {
                const what = event.target.dataset?.awBar;
                const row = what && rowNow();
                if (!row) return;
                if (what === 'steps') { draftOf(row.key).steps = Number(event.target.value); onChange(true); }
                else if (what === 'flow') { prefs.workflow = event.target.value; savePrefs(); choose(row, { workflow: event.target.value, sources: row.sources }); }
                else if (what === 'prompt') choose(row, { workflow: row.isNew ? row.workflow : '', promptId: Number(event.target.value) || null });
                else {
                    const sources = Array.from(document.querySelectorAll('[data-aw-bar="repo"]:checked')).map((x) => x.value);
                    document.querySelector('[data-aw-bar-repos]').textContent = sources.join(', ') || text['Bar.ReposNone'];
                    choose(row, { workflow: row.isNew ? row.workflow : '', sources });
                    // The bar is not drawn again before its list is closed.
                    const needs = row.workflow === 'docs' && !sources.length;
                    document.querySelector('[data-aw-bar-go]').disabled = needs || Boolean(document.querySelector('.aw-bar .aw-warn'));
                    const hint = document.querySelector('[data-aw-bar-hint]');
                    if (hint) hint.textContent = text[needs ? 'Bar.NeedRepo' : 'Now.startText'];
                }
            });
            document.addEventListener('input', (event) => { if (event.target.matches('[data-aw-bar-note]')) draftOf(rowNow().key).note = event.target.value; });
            document.addEventListener('click', (event) => { if (event.target.closest('[data-aw-bar-go]')) go(rowNow()); });
            // The list was kept from being drawn while it was open.
            document.addEventListener('hidden.bs.dropdown', (event) => { if (event.target.closest?.('.aw-bar')) onChange(true); });
        }

        // -------------------------------------------------------------- subtasks

        const hours = (value) => (value ? J.displayHours(value) : '–');
        const dueHtml = (x) => (x.dueDate ? `<span${x.daysLate > 0 ? ' class="aw-late"' : ''}>${esc(J.displayDate(x.dueDate))}</span>` : '–');
        const toneOf = (x) => ({ done: 'done', new: 'todo' }[x.statusCategory] || 'doing');

        /** For a row of the list: how many subtasks, how many are mine, how many are done. */
        function rowHtml(row) {
            const subtasks = jiraOf(row)?.subtasks;
            if (!subtasks) return '';
            return `<span>${subtasks.length ? t('Row.Subtasks', subtasks.length, subtasks.filter((x) => x.mine).length, subtasks.filter((x) => x.statusCategory === 'done').length) : t('Row.NoSubtasks')}</span>`;
        }

        function subtasksHtml(row) {
            const at = jiraOf(row);
            if (!at?.subtasks) return `<p class="aw-muted">${t(at?.gone ? 'Now.goneText' : 'Subtasks.NotRead')}</p>`;
            const list = at.subtasks;
            const sum = (name) => list.reduce((total, x) => total + (Number(x[name]) || 0), 0);
            return `<div class="aw-pane-head"><p class="aw-muted m-0">${list.length ? t('Subtasks.Total', list.length, list.filter((x) => x.statusCategory === 'done').length, hours(sum('estimateHours')), hours(sum('loggedHours'))) : t('Subtasks.None')}</p></div>
                ${list.length ? `<div class="aw-table-wrap"><table class="aw-table aw-subtasks"><thead><tr><th>${t('Subtasks.Name')}</th><th>${t('Subtasks.Assignee')}</th><th>${t('Subtasks.Status')}</th><th>${t('Subtasks.Estimate')}</th><th>${t('Subtasks.Logged')}</th><th>${t('Subtasks.Due')}</th></tr></thead><tbody>
                ${list.map((x) => `<tr${x.mine ? ' class="is-mine"' : ''}><td>${J.keyLink(x.key, config.jiraBase, '')} ${esc(x.summary)}</td><td>${esc(x.assignee || text['Subtasks.Nobody'])}${x.mine ? ` <span class="aw-flow">${t('Subtasks.Mine')}</span>` : ''}</td><td class="is-mid">${J.statusPill(x.status, toneOf(x))}</td><td class="is-number">${esc(hours(x.estimateHours))}</td><td class="is-number">${esc(hours(x.loggedHours))}</td><td class="is-mid">${dueHtml(x)}</td></tr>`).join('')}
                </tbody></table></div>` : ''}`;
        }

        // -------------------------------------------------------------- the issue itself, as on every Jira screen

        let view = null;
        let shown = null;

        function mount(host, row) {
            if (!host) return;
            const at = jiraOf(row);
            if (!config.jiraBase || at?.gone || !window.ToolboxJiraIssueView) {
                host.innerHTML = `<p class="aw-muted">${t(at?.gone ? 'Now.goneText' : 'Issue.NoJira')}</p>`;
                return;
            }
            view ||= window.ToolboxJiraIssueView.create({
                config: { browseBase: config.jiraBase }, mover: window.ToolboxJiraMove.create({ onDone() {}, onLive() {} }),
                // The list has too little of an issue for its workflow tab: the issue itself has it all.
                onRead: (kind, key) => { if (kind === 'issue' && shown?.key === key && shown.host.isConnected) mount(shown.host, shown.row); }
            });
            shown = { host, row, key: row.key };
            const known = view.readOf('issue', row.key);
            const issue = (known.status === 'ready' && known.value.issue) || { key: row.key, summary: row.title, status: at?.status || '', statusCategory: at?.statusCategory || '', statusId: '', issueType: at?.issueType || '', issueTypeId: '', project: row.key.slice(0, row.key.lastIndexOf('-')) };
            view.show(host, { key: row.key, parent: '', subtask: false, issue });
        }

        const hold = () => (view ? view.hold() : () => {});
        /** After a sync the issue is read again when it is opened. */
        const forget = () => view?.clear();

        // -------------------------------------------------------------- which issues are listed

        const dialog = document.getElementById('aw-from-modal');
        document.body.appendChild(dialog);
        const form = { mode: 'mine', jql: '', name: '', mineOnly: true, filters: null, error: '' };
        const from = () => prefs.from || { mode: 'mine', jql: '', name: '', mineOnly: true };
        const saved = () => prefs.savedJql || [];
        const fromLabel = () => (from().mode === 'mine' ? text['From.Mine'] : from().name || 'JQL');

        function renderFrom() {
            const pick = (list, kind) => `<ul class="aw-from-list">${list.map((x, n) => `<li><button type="button" class="btn btn-link btn-sm" data-aw-from-pick="${kind}:${n}" title="${esc(x.jql)}">${esc(x.name)}</button>${kind === 'saved' ? `<button type="button" class="btn btn-link btn-sm" data-aw-from-drop="${n}" aria-label="${t('From.Delete', x.name)}" title="${t('From.Delete', x.name)}">${icon('x', 14)}</button>` : ''}</li>`).join('')}</ul>`;
            const radio = (mode, label, hint) => `<label class="aw-ask-option"><input class="form-check-input" type="radio" name="aw-from" value="${mode}" data-aw-from-mode${form.mode === mode ? ' checked' : ''}><span>${label}<span class="aw-muted">${hint}</span></span></label>`;
            dialog.querySelector('[data-aw-from-body]').innerHTML = `${radio('mine', t('From.Mine'), t('From.MineText'))}${radio('jql', t('From.Jql'), t('From.JqlText'))}
                ${form.mode === 'jql' ? `<div class="tbx-field"><label class="tbx-field-label" for="aw-from-jql">JQL<span class="tbx-required" aria-hidden="true">*</span></label><textarea class="form-control" id="aw-from-jql" rows="3" spellcheck="false" placeholder="project = ABC AND sprint in openSprints()" data-aw-from-jql>${esc(form.jql)}</textarea>${form.error ? `<p class="tbx-field-error" role="alert">${esc(form.error)}</p>` : ''}</div>
                    <label class="aw-ask-option"><input class="form-check-input" type="checkbox" data-aw-from-only${form.mineOnly ? ' checked' : ''}><span>${t('From.MineOnly')}<span class="aw-muted">${t('From.MineOnlyText')}</span></span></label>
                    <div class="tbx-field"><label class="tbx-field-label" for="aw-from-name">${t('From.SaveName')}</label><div class="aw-path"><input class="form-control" id="aw-from-name" maxlength="60" autocomplete="off" value="${esc(form.name)}" data-aw-from-name><button type="button" class="btn btn-outline-secondary" data-aw-from-save>${icon('bookmark')}${t('From.Save')}</button></div></div>
                    ${saved().length ? `<div><h3 class="aw-h">${t('From.Saved')}</h3>${pick(saved(), 'saved')}</div>` : ''}
                    <div><h3 class="aw-h">${t('From.Favourites')}</h3>${!form.filters ? `<p class="aw-muted">${t('Loading')}</p>` : form.filters.length ? pick(form.filters, 'jira') : `<p class="aw-muted">${t('From.None')}</p>`}</div>` : ''}`;
        }

        function readFrom() {
            const value = (name) => dialog.querySelector(`[data-aw-from-${name}]`);
            if (value('jql')) Object.assign(form, { jql: value('jql').value.trim(), name: value('name').value.trim(), mineOnly: value('only').checked });
        }

        const redrawFrom = (id) => { renderFrom(); if (id) document.getElementById(id)?.focus(); };

        async function openFrom() {
            Object.assign(form, from(), { error: '' });
            renderFrom();
            window.bootstrap.Modal.getOrCreateInstance(dialog).show();
            if (form.filters) return;
            try {
                form.filters = await request('Filters');
            } catch (error) {
                form.filters = [];
            }
            readFrom();
            renderFrom();
        }

        dialog.addEventListener('change', (event) => {
            if (!event.target.matches('[data-aw-from-mode]')) return;
            readFrom();
            form.mode = event.target.value;
            renderFrom();
            dialog.querySelector('[data-aw-from-mode]:checked').focus();
        });

        dialog.addEventListener('click', (event) => {
            const on = (name) => event.target.closest(`[data-aw-from-${name}]`);
            readFrom();
            if (on('pick')) {
                const [kind, n] = on('pick').dataset.awFromPick.split(':');
                const picked = (kind === 'saved' ? saved() : form.filters)[Number(n)];
                Object.assign(form, { jql: picked.jql, name: picked.name, error: '' });
                redrawFrom('aw-from-jql');
            } else if (on('drop')) {
                prefs.savedJql = saved().filter((_, n) => n !== Number(on('drop').dataset.awFromDrop));
                savePrefs();
                redrawFrom('aw-from-name');
            } else if (on('save') || on('apply')) {
                if (form.mode === 'jql' && !form.jql) { form.error = text['From.NeedJql']; redrawFrom('aw-from-jql'); return; }
                if (on('save')) {
                    form.name ||= form.jql.slice(0, 60);
                    prefs.savedJql = [{ name: form.name, jql: form.jql }, ...saved().filter((x) => x.name !== form.name)].slice(0, MAX_SAVED);
                    savePrefs();
                    redrawFrom('aw-from-name');
                    return;
                }
                prefs.from = { mode: form.mode, jql: form.mode === 'jql' ? form.jql : '', name: form.mode === 'jql' ? form.name : '', mineOnly: form.mineOnly };
                savePrefs();
                window.bootstrap.Modal.getOrCreateInstance(dialog).hide();
                onFrom();
            }
        });

        return { choices, load, choose, barHtml, bind, isBusy, rowHtml, subtasksHtml, mount, hold, forget, from, fromLabel, openFrom };
    }

    window.ToolboxAgentWorkIssues = { create };
})(window, document);
