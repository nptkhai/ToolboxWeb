// AI work (/ai-work.html): the two things this screen writes to Jira, each only after the person
// pressed for it in a dialog that names the issue.
//   openSubtasks(row, dossier)   makes the subtasks the AI proposed (06-subtasks.md), or fills in the
//                                hours of those that have none, on days that still have room
//   openSettle(rows)             "Mark done": with a work log (and a status, both picked in the log
//                                dialog of the Requests screen), or in Toolkit alone
// Creating is ToolboxJiraSubtask.write and hours are POST /JiraSchedule/Save: both look in Jira before
// they write. An answer that did not come makes a row "unknown": it can only be looked for.
//   const jira = ToolboxAgentWorkJira.create({ config, jiraOf, titleOf, madeOf, onMade, markDone, onWritten })
//   madeOf(key), onMade(key, made)   proposed title → subtask made from it, kept in this browser
//   markDone(keys)      these issues are done in Toolkit now
//   onWritten(parentKey, issues)   subtasks as Jira has them after a write
(function (window, document) {
    'use strict';

    function create({ config, jiraOf, titleOf, madeOf, onMade, markDone, onWritten }) {
        const rules = window.ToolboxAgentWorkRules;
        const schedule = window.ToolboxJiraScheduleRules;
        const requestRules = window.ToolboxJiraRequestRules;
        const subtasks = window.ToolboxJiraSubtask;
        const catalog = window.ToolboxJiraCatalog;
        const J = window.ToolboxJira;
        const Toolbox = window.Toolbox;
        const $ = window.jQuery;
        const { text, jira } = config;
        const esc = J.escapeHtml;
        const fmt = (template, ...args) => String(template).replace(/\{(\d)\}/g, (_, n) => args[Number(n)] ?? '');
        const t = (key, ...args) => esc(fmt(text[key], ...args));
        const icon = (name, size) => Toolbox.icon(name, size || 16);
        const get = (url) => J.request(url, null, jira);
        const warn = (html) => `<p class="aw-warn">${icon('triangle-alert')}<span>${html}</span></p>`;

        const dialog = document.getElementById('aw-jira-modal');
        document.body.appendChild(dialog);
        const modal = () => window.bootstrap.Modal.getOrCreateInstance(dialog);
        const body = dialog.querySelector('[data-aw-jira-body]');
        const foot = dialog.querySelector('[data-aw-jira-foot]');
        let now = null;   // { kind: 'subtasks' | 'settle', … }: what the dialog shows

        const mover = window.ToolboxJiraMove.create({
            onDone(results) {
                results.filter((x) => x.issue).forEach((x) => onWritten(x.issue.parent || x.issue.key, [x.issue]));
                // "Only change the status", picked in the log dialog.
                if (settling?.moving) finish(results.map((x) => ({ key: x.key, written: x.ok, left: !x.ok })));
            },
            onLive: (key) => logTime.onLive(key)
        });

        function open(kind, title) {
            dialog.querySelector('[data-aw-jira-title]').textContent = title;
            now.kind = kind;
            render();
            modal().show();
        }

        function render() {
            mover.unwidget(body);
            if (now.kind === 'subtasks') renderSubtasks();
            else renderSettle();
        }

        const button = (action, label, tone) => `<button type="button" class="btn btn-${tone}" data-aw-jira="${action}">${label}</button>`;
        const closeButton = (label) => `<button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal"${now.phase === 'running' ? ' disabled' : ''}>${label}</button>`;

        // -------------------------------------------------------------- subtasks from the proposal

        const readJson = (key) => { try { return JSON.parse(window.localStorage.getItem(key) || 'null'); } catch (error) { return null; } };

        async function openSubtasks(row, dossier) {
            now = { key: row.key, title: titleOf(row), phase: 'loading', error: '', rows: [], form: null, plan: null };
            open('subtasks', fmt(text['Make.Title'], row.key));
            const current = now;
            // Without the plan there are no days to suggest; the subtasks can still be made.
            const [form, plan] = await Promise.all([
                get(jira.subtaskFormUrl + '?key=' + encodeURIComponent(row.key)).catch((error) => ({ failed: (error.answered && error.message) || jira.text['Create.FormFailed'] })),
                get(jira.scheduleUrl).catch(() => null)
            ]);
            if (now !== current) return;
            const refused = form.failed || subtasks.refusal(jira.text, form);
            if (refused) Object.assign(now, { phase: 'error', error: refused });
            else {
                // The list may be older than Jira: what is there now decides.
                const known = new Map((jiraOf(row)?.subtasks || []).map((x) => [x.key, x]));
                (plan?.subtasks || []).filter((x) => x.parent === row.key).forEach((x) => known.set(x.key, { ...known.get(x.key), ...x, mine: true }));
                const there = form.subtasks.map((x) => ({ mine: false, estimateHours: null, dueDate: null, ...known.get(x.key), key: x.key, summary: x.summary }));
                now.there = there;
                now.form = form;
                now.rows = rules.proposedRows(dossier.proposed, there, madeOf(row.key)).map((x) => ({ ...x, type: subtasks.usualType(form), due: x.due || '', state: '', message: '' }));
                if (plan) {
                    const settings = schedule.normalise(readJson(jira.scheduleKey)?.settings, plan.today);
                    const time = new Date();
                    now.plan = { settings, today: plan.today, minute: time.getHours() * 60 + time.getMinutes(), tasks: plan.subtasks.map(taskOf), all: !plan.truncated };
                    suggest();
                }
                now.phase = 'edit';
            }
            render();
        }

        const taskOf = (x) => {
            const isOpen = x.statusCategory !== 'done';
            const need = Math.max(0, (x.estimateHours || 0) - (x.loggedHours || 0));
            return { key: x.key, open: isOpen, date: x.dueDate || null, need, load: isOpen ? need : x.loggedHours || 0 };
        };

        const picked = () => now.rows.filter((x) => x.on && !x.done);
        const hoursOf = (row) => { const value = Number(String(row.hours).trim().replace(',', '.')); return value > 0 ? value : 0; };
        const has = (field) => now.form.fields.includes(field);

        /** The first days with room, one subtask after the other. One that has a day in Jira keeps it. */
        function suggest() {
            const rows = picked().filter((x) => !x.isDated);
            const held = now.rows.filter((x) => x.isDated && x.on && !x.done).map((x) => ({ open: true, date: x.due, need: hoursOf(x), load: hoursOf(x) }));
            schedule.placeNew(rows.map(hoursOf), now.plan.tasks.concat(held), now.plan).forEach((date, n) => { rows[n].due = date || ''; });
        }

        function problemOf(row) {
            const title = row.title.trim();
            const same = (x) => x.trim().toLowerCase() === title.toLowerCase();
            if (row.kind === 'new' && !title) return text['Make.NeedTitle'];
            if (row.title.length > jira.maxTitleLength) return text['Make.LongTitle'];
            if (row.kind === 'new' && (now.there.some((x) => same(x.summary)) || picked().some((x) => x !== row && x.kind === 'new' && same(x.title)))) return text['Make.SameTitle'];
            if (!hoursOf(row)) return text['Make.NeedHours'];
            if (rules.isTooLong({ hours: hoursOf(row) })) return text['Make.TooLong'];
            return '';
        }

        /** Days that hold more than a day's work with these, and what else is worth a look. */
        function notes() {
            const rows = picked().filter((x) => x.due);
            const list = [];
            if (!now.plan) list.push(t('Make.NoPlan'));
            else {
                const { today } = now.plan;
                schedule.fullDays(rows.map((x) => ({ date: x.due, hours: hoursOf(x) })), now.plan.tasks, now.plan)
                    .forEach((x) => list.push(t(x.limit ? 'Make.FullDay' : 'Make.DayOff', J.displayDate(x.date), J.displayHours(x.hours), J.displayHours(x.limit))));
                if (rows.some((x) => x.due < today)) list.push(t('Make.PastDay'));
                if (picked().some((x) => !x.due)) list.push(t('Make.NoDay'));
                if (!now.plan.all) list.push(t('Make.PlanCut'));
            }
            const parentDue = now.form.parentDueDate;
            if (parentDue && rows.some((x) => x.due > parentDue)) list.push(t('Make.AfterParent', J.displayDate(parentDue)));
            return list;
        }

        function rowHtml(row, n) {
            const id = 'aw-make-' + n;
            const edit = now.phase === 'edit' && !row.done;
            const off = edit ? '' : ' disabled';
            const words = row.kind === 'estimate' ? `<p class="m-0">${J.keyLink(row.key, config.jiraBase, '')} ${esc(row.title)} <span class="aw-flow">${t('Make.OnlyHours')}</span></p>`
                : `<label for="${id}-title">${t('Make.Name')}</label><input class="form-control form-control-sm" id="${id}-title" data-aw-make="title" maxlength="${jira.maxTitleLength}" value="${esc(row.title)}"${off}>`;
            const state = row.done ? `<span class="aw-muted">${row.kind === 'estimate' ? t('Make.HasHours') : `${t('Make.There')} ${J.keyLink(row.done, config.jiraBase, '')}`}</span>`
                : row.state ? `${row.state === 'saved' ? `<span class="wf-move-ok">${icon('check', 14)}${t('Make.Saved')}</span>` : subtasks.mark(jira, row.state)}${row.key && row.kind === 'new' ? ' ' + J.keyLink(row.key, config.jiraBase, '') : ''}${row.message ? `<span class="aw-muted">${esc(row.message)}</span>` : ''}` : '';
            return `<li class="aw-make-row${row.on && !row.done ? '' : ' is-off'}" data-aw-make-row="${n}">
                <input class="form-check-input" type="checkbox" data-aw-make="on" aria-label="${t('Make.Pick', row.title)}"${row.on && !row.done ? ' checked' : ''}${off}>
                <div class="aw-make-main"><div class="aw-make-field">${words}</div>${row.work ? `<p class="aw-muted m-0">${esc(row.work)}</p>` : ''}
                    ${row.done ? '' : `<div class="aw-make-fields">
                        ${row.kind === 'new' && now.form.types.length ? `<div class="aw-make-field"><label for="${id}-type">${t('Make.Type')}</label><select class="form-select form-select-sm" id="${id}-type" data-aw-make="type"${off}><option value="">${esc(jira.text['Create.NoType'])}</option>${now.form.types.map((x) => `<option value="${esc(x.id)}"${x.id === row.type ? ' selected' : ''}>${esc(x.name)}</option>`).join('')}</select></div>` : ''}
                        <div class="aw-make-field is-hours"><label for="${id}-hours">${t('Make.Hours')}</label><input class="form-control form-control-sm" id="${id}-hours" inputmode="decimal" autocomplete="off" maxlength="6" data-aw-make="hours" value="${esc(typeof row.hours === 'number' ? Toolbox.format.number(row.hours, 2) : row.hours)}"${off}></div>
                        <div class="aw-make-field is-due"><label for="${id}-due">${t('Subtasks.Due')}</label><input class="form-control form-control-sm" id="${id}-due" data-aw-make="due"${off || (row.isDated ? ' disabled' : '')}></div>
                        ${edit ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-aw-make-split${row.kind === 'new' && hoursOf(row) > rules.MAX_HOURS ? '' : ' hidden'}>${t('Make.Split')}</button>` : ''}
                    </div>`}
                    <p class="tbx-field-error" role="alert" data-aw-make-error hidden></p>${state ? `<p class="aw-make-state">${state}</p>` : ''}</div></li>`;
        }

        function renderSubtasks() {
            const { phase } = now;
            if (phase === 'loading' || phase === 'error') {
                body.innerHTML = phase === 'loading' ? `<p class="aw-muted" role="status">${t('Make.Reading')}</p>` : `<div class="tbx-error-state" role="alert">${icon('circle-alert')}<p class="m-0">${esc(now.error)}</p></div>`;
                foot.innerHTML = closeButton(t('Setup.Cancel'));
                return;
            }

            const focused = document.activeElement?.id;
            body.innerHTML = `<p class="m-0"><strong>${esc(now.title)}</strong></p><p class="aw-muted m-0">${t('Make.Hint')}</p>
                <ul class="aw-make">${now.rows.map(rowHtml).join('')}</ul><div data-aw-make-notes role="status"></div>`;
            const rows = picked();
            const left = rows.filter((x) => !['created', 'saved'].includes(x.state));
            const lost = left.some((x) => x.state === 'unknown');
            foot.innerHTML = phase === 'edit'
                ? `${now.plan ? `${button('suggest', `${icon('calendar')}${t('Make.Suggest')}`, 'outline-secondary')}<span class="tbx-toolbar-spacer"></span>` : ''}${closeButton(t('Setup.Cancel'))}${button('make', '', 'primary')}`
                : `${closeButton(esc(jira.text['Create.Close']))}${phase === 'done' && left.length ? `${lost ? '' : button('edit', t('Make.Edit'), 'outline-secondary')}${button('make', lost ? esc(jira.text['Create.Check']) : t('Make.Again'), 'primary')}` : ''}`;
            now.rows.forEach((row, n) => dressDate(row, document.getElementById(`aw-make-${n}-due`)));
            if (phase === 'edit') refresh();
            if (focused?.startsWith('aw-make-')) document.getElementById(focused)?.focus();
        }

        function dressDate(row, input) {
            if (!input) return;
            const changed = (iso) => { row.due = iso || ''; refresh(); };
            if (!$?.fn?.kendoDatePicker) {
                input.type = 'date';
                input.value = row.due;
                input.addEventListener('change', () => changed(input.value));
                return;
            }
            const locale = Toolbox.format?.locale;
            if (locale && window.kendo.cultures?.[locale]) window.kendo.culture(locale);
            const picker = $(input).kendoDatePicker({
                format: Toolbox.format?.datePattern || 'dd/MM/yyyy', value: row.due ? J.dates.parseIsoDate(row.due) : null,
                change() {
                    // Words that are no date are not a day: the box says so by being empty.
                    if (!this.value()) this.value(null);
                    changed(this.value() ? J.dates.formatIsoDate(this.value()) : '');
                }
            }).data('kendoDatePicker');
            picker.enable(!input.disabled);
        }

        /** What follows from the fields, without drawing them again. */
        function refresh() {
            let bad = false;
            now.rows.forEach((row, n) => {
                const box = body.querySelector(`[data-aw-make-row="${n}"]`);
                const problem = row.on && !row.done ? problemOf(row) : '';
                bad ||= Boolean(problem);
                const line = box.querySelector('[data-aw-make-error]');
                line.textContent = problem;
                line.hidden = !problem;
                const split = box.querySelector('[data-aw-make-split]');
                if (split) split.hidden = !(row.kind === 'new' && hoursOf(row) > rules.MAX_HOURS);
            });
            body.querySelector('[data-aw-make-notes]').innerHTML = notes().map(warn).join('');
            const make = foot.querySelector('[data-aw-jira="make"]');
            const added = picked().filter((x) => x.kind === 'new').length;
            const hours = picked().length - added;
            make.textContent = added && hours ? fmt(text['Make.GoBoth'], added, hours) : hours ? fmt(text['Make.GoHours'], hours) : fmt(text['Make.Go'], added);
            make.disabled = bad || !picked().length;
        }

        async function writeOne(row) {
            const hours = hoursOf(row);
            if (row.kind === 'estimate') {
                try {
                    const [result] = await J.request(jira.saveUrl, { changes: [{ key: row.key, estimateMinutes: Math.round(hours * 60), setDueDate: Boolean(row.due) && !row.isDated, dueDate: row.due || null, previousDueDate: null }] }, jira);
                    return { state: result.outcome === 'saved' ? 'saved' : 'failed', message: result.message || '', issue: result.issue };
                } catch (error) {
                    // Writing the same hours again does no harm: the server reads the issue first.
                    return { state: 'failed', message: error.answered ? error.message : jira.text['Create.NoAnswer'] };
                }
            }

            return subtasks.write(jira, {
                ...subtasks.payload(now.key, now.form, { title: row.title.trim(), type: row.type, estimate: has('timetracking') ? schedule.writtenHours(hours) : '', due: has('duedate') ? row.due : '' }),
                description: has('description') ? row.work : '', checkOnly: row.state === 'unknown'
            });
        }

        async function make() {
            const current = now;
            const left = picked().filter((x) => !['created', 'saved'].includes(x.state));
            current.phase = 'running';
            const wasLost = left.filter((x) => x.state === 'unknown');
            // One that may exist is looked for before anything else is made.
            for (const row of wasLost.length ? wasLost : left) {
                const sent = writeOne(row);
                Object.assign(row, { state: 'running', message: '' });
                render();
                const result = await sent;
                Object.assign(row, { state: result.state, message: result.message || '', key: result.key || row.key });
                if (result.state === 'created' || result.state === 'saved') {
                    onWritten(current.key, [result.issue || { key: row.key, summary: row.title.trim(), parent: current.key, status: '', statusCategory: 'new', assignee: '', dueDate: row.due || null, daysLate: 0, estimateHours: hoursOf(row), loggedHours: 0 }]);
                }
                render();
                if (result.state === 'unknown') break;
            }
            // A proposal is made once every part of it is.
            const made = {};
            picked().filter((x) => x.kind === 'new').forEach((x) => { made[x.source] = made[x.source] === '' || x.state !== 'created' ? '' : x.key; });
            onMade(current.key, Object.fromEntries(Object.entries(made).filter(([, key]) => key)));
            current.phase = 'done';
            render();
            foot.querySelector('.btn-primary, .btn')?.focus();
        }

        // -------------------------------------------------------------- marking issues done

        const ownOf = (row) => (jiraOf(row)?.subtasks || []).filter((x) => x.mine);
        let settling = null;   // the issues that are done once their logs are in Jira: { rows, data, moving }

        function openSettle(rows) {
            const able = config.jiraBase ? rows.filter((x) => ownOf(x).length) : [];
            now = { rows, able, mode: able.length ? 'log' : 'mark', error: '', phase: 'edit' };
            open('settle', rows.length === 1 ? fmt(text['Settle.Title'], rows[0].key) : fmt(text['Settle.TitleMany'], rows.length));
        }

        function renderSettle() {
            const { rows, able, mode, phase } = now;
            const rest = rows.filter((x) => !able.includes(x));
            const option = (id, label, hint, off) => `<label class="aw-ask-option"><input class="form-check-input" type="radio" name="aw-settle" value="${id}" data-aw-settle${mode === id ? ' checked' : ''}${off || phase === 'running' ? ' disabled' : ''}><span>${label}<span class="aw-muted">${hint}</span></span></label>`;
            body.innerHTML = `<ul class="aw-settle-list">${rows.map((x) => `<li>${J.keyLink(x.key, config.jiraBase, '')} ${esc(titleOf(x))}</li>`).join('')}</ul>
                ${option('log', t('Settle.Log'), t(able.length ? 'Settle.LogText' : 'Settle.LogNone'), !able.length)}
                ${option('mark', t('Settle.Mark'), t('Settle.Message'))}
                ${mode === 'log' && rest.length ? warn(t('Settle.LogRest', rest.map((x) => x.key).join(', '))) : ''}
                ${now.error ? `<p class="tbx-field-error" role="alert">${esc(now.error)}</p>` : ''}`;
            foot.innerHTML = closeButton(t('Setup.Cancel')) + `<button type="button" class="btn btn-primary" data-aw-jira="settle"${phase === 'running' ? ' disabled' : ''}>${t(phase === 'running' ? 'Settle.Reading' : mode === 'log' ? 'Settle.OpenLog' : 'Settle')}</button>`;
        }

        async function settle() {
            const current = now;
            if (now.mode === 'mark') {
                modal().hide();
                markDone(current.rows.map((x) => x.key));
                return;
            }

            Object.assign(now, { phase: 'running', error: '' });
            render();
            let data = null;
            try {
                [data] = await Promise.all([get(jira.dataUrl + '?days=30'), catalog.ensure().catch(() => null)]);
            } catch (error) {
                current.error = error.message || text.LoadFailed;
            }
            if (now !== current) return;
            current.phase = 'edit';
            const keys = current.able.map((x) => x.key);
            // Work that is finished in Jira but has no hours is logged here too.
            const own = data?.subtasks.filter((x) => keys.includes(x.parent)) || [];
            const asked = own.filter((x) => x.statusCategory !== 'done' || !(x.loggedHours > 0));
            if (data && !asked.length) current.error = text['Settle.Logged'];
            else if (asked.length > jira.maxLogIssues) current.error = fmt(text['Settle.TooMany'], asked.length, jira.maxLogIssues);
            if (current.error) { render(); return; }
            settling = { own, parents: new Set(asked.map((x) => x.parent)), moving: false };
            // Two dialogs at once would share a backdrop.
            dialog.addEventListener('hidden.bs.modal', () => logTime.open({ issues: asked, today: data.today }), { once: true });
            modal().hide();
        }

        /** What the dialogs wrote: an issue is done when none of its rows was left behind. */
        function finish(rows) {
            const result = rules.settledIssues(rows, settling.own);
            if (result.done.length) markDone(result.done);
            if (result.left.length) Toolbox.notify(fmt(text['Settle.Left'], result.left.join(', ')), 'warning');
        }

        const choicesFor = (issues) => requestRules.moveChoices(issues, (issue) => {
            const routes = mover.routesFor(issue);
            if (routes) return routes;
            mover.loadLive(issue);
            return mover.live.get(issue.key)?.status === 'error' ? [] : null;
        });

        const logTime = window.ToolboxJiraWorklog.create({
            config: jira, mover, choicesFor,
            onMoveOnly(choice) {
                settling.moving = true;
                mover.start({ rows: choice.rows, parents: choice.parents, skipped: (choice.skipped || []).map(({ issue, reason }) => ({ issue, reason: jira.text['Skip.' + reason] })), notes: choice.notes });
            },
            onLogged() {},
            others: (keys) => settling.own.filter((x) => !keys.includes(x.key)),
            parentsReady: async () => [],
            onClosed(rows) {
                rows.filter((x) => x.written).forEach((x) => onWritten(x.issue.parent, [{ ...x.issue, loggedHours: x.spentSeconds / 3600 }]));
                finish(rows);
            }
        });

        // -------------------------------------------------------------- events

        const rowAt = (target) => now.rows[Number(target.closest('[data-aw-make-row]').dataset.awMakeRow)];

        dialog.addEventListener('input', (event) => {
            const field = event.target.dataset.awMake;
            if (field !== 'title' && field !== 'hours') return;
            rowAt(event.target)[field] = event.target.value;
            refresh();
        });
        dialog.addEventListener('change', (event) => {
            const field = event.target.dataset.awMake;
            if (field === 'on') { const at = rowAt(event.target); at.on = event.target.checked; event.target.closest('li').classList.toggle('is-off', !at.on); refresh(); }
            else if (field === 'type') rowAt(event.target).type = event.target.value;
            else if (event.target.matches('[data-aw-settle]')) { now.mode = event.target.value; now.error = ''; render(); body.querySelector('[data-aw-settle]:checked').focus(); }
        });
        dialog.addEventListener('click', (event) => {
            if (event.target.closest('[data-aw-make-split]')) {
                const row = rowAt(event.target);
                now.rows.splice(now.rows.indexOf(row), 1, ...rules.splitRow(row, hoursOf(row), text['Make.Part']));
                if (now.plan) suggest();
                render();
                return;
            }
            const action = event.target.closest('[data-aw-jira]')?.dataset.awJira;
            if (action === 'make') make();
            else if (action === 'settle') settle();
            else if (action === 'suggest') { suggest(); render(); }
            else if (action === 'edit') { now.rows.forEach((x) => { if (['created', 'saved'].includes(x.state)) x.done = x.key; x.state = x.message = ''; }); now.phase = 'edit'; render(); }
        });
        dialog.addEventListener('hide.bs.modal', (event) => { if (now?.kind === 'subtasks' && now.phase === 'running') event.preventDefault(); });
        dialog.addEventListener('hidden.bs.modal', () => {
            const lost = now?.kind === 'subtasks' ? now.rows.filter((x) => x.state === 'unknown').map((x) => x.title) : [];
            if (lost.length) Toolbox.notify(fmt(text['Make.LeftUnknown'], lost.join(', ')), 'error');
            mover.unwidget(body);
            body.innerHTML = '';
            now = null;
        });

        return { mover, openSubtasks, openSettle };
    }

    window.ToolboxAgentWorkJira = { create };
})(window, document);
