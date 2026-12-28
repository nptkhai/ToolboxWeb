// The "write the plan to Jira" dialog of the Schedule screen (window.ToolboxJiraScheduleSave, markup
// in Views/JiraSchedule/_SaveDialog.cshtml).
//
// const saver = window.ToolboxJiraScheduleSave.create(board, { onSaved(ids) });
// saver.open()       // lists every change of the draft; writes after the button is pressed
//
// Order of writing: new subtasks (each parent then moves on, as when it is picked up on the Requests
// screen), dates and estimates of subtasks, then the due dates of parents, worked out again from
// what did get written. One that fails does not stop the others and stays in the draft. A creation
// without an answer is "unknown": the only way on is to look in Jira first, so no second subtask is
// made (jira-subtask.js, Services/JiraSubtaskService.cs).
//
// Work placed on a past day is not written here: a due date in the past without its log would only
// make it late. The log dialog writes both; until then its parent counts with the date Jira has.
(function (window, document) {
    'use strict';

    const READS_AT_ONCE = 4;
    const PER_REQUEST = 5;

    function create(board, { onSaved }) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraScheduleRules;
        const requestRules = window.ToolboxJiraRequestRules;
        const subtask = window.ToolboxJiraSubtask;
        const { text, config, mover, hours, number } = board;
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const notify = (message, tone) => window.Toolbox?.notify?.(message, tone || 'info');
        const lower = (value) => String(value || '').toLowerCase();

        const modal = document.getElementById('sch-save-modal');
        const find = (name) => modal.querySelector(`[data-sch-save-${name}]`);
        const els = { form: find('form'), body: find('body'), ok: find('ok'), cancel: find('cancel'), close: modal.querySelector('.btn-close') };

        // { phase: 'edit'|'running'|'done', tasks, creates, changes, parents, skip, placed }
        // creates: [{ task, parent, form, status: loading|error|blocked|ready, error, sent, route, state, key, message, startError, move }]
        // changes: [{ task, state: wait|running|saved|failed|conflict, message }]
        // parents: [{ parent, from, to, foreign, state, message }];  skip: keys of parents not to change
        let now = null;
        const unknown = new Map();   // task id → what was sent and never answered, for the next time the dialog opens

        const made = (row) => row.state === 'created';
        /** Its subtask is there, but the parent did not get to work yet. */
        const stuck = (row) => made(row) && Boolean(row.move) && row.move.state !== 'running' && !row.move.ok;
        const stopped = () => now.creates.some((row) => row.state === 'unknown');

        // -------------------------------------------------------------- open

        async function open() {
            const tasks = board.tasks();
            const changed = tasks.filter((task) => task.changed && !task.placed);
            if (!changed.length || now) return;
            const byDate = (a, b) => (a.task.date || '9999').localeCompare(b.task.date || '9999') || a.task.key.localeCompare(b.task.key, 'en', { numeric: true });
            const current = now = {
                phase: 'edit', tasks, skip: new Set(), placed: tasks.filter((task) => task.placed).length,
                creates: changed.filter((x) => x.virtual).map((task) => Object.assign({ task, parent: task.parent, status: 'loading', state: 'wait', message: '', error: '' }, unknown.get(task.id))).sort(byDate),
                changes: changed.filter((x) => !x.virtual).map((task) => ({ task, state: 'wait', message: '' })).sort(byDate),
                parents: []
            };
            current.creates.forEach((row) => mover.loadLive(row.parent));
            planParents(() => true);
            current.parents.filter((x) => x.foreign).forEach((x) => current.skip.add(x.parent.key));
            render();
            window.bootstrap?.Modal.getOrCreateInstance(modal).show();
            const waiting = current.creates.filter((row) => row.status === 'loading');
            await Promise.all(Array.from({ length: READS_AT_ONCE }, async () => {
                while (waiting.length && now === current) await read(current, waiting.shift());
            }));
        }

        async function read(current, row) {
            row.status = 'loading';
            try {
                row.form = await J.request(config.subtaskFormUrl + '?key=' + encodeURIComponent(row.task.key), null, config);
                row.error = subtask.refusal(text, row.form);
                row.status = row.error ? 'blocked' : 'ready';
            } catch (error) {
                row.status = 'error';
                row.error = (error?.answered && error.message) || text['Create.FormFailed'];
            }
            if (now !== current || current.phase !== 'edit') return;
            planParents(() => true);
            render();
        }

        /** Where the parent goes once its subtask is there: a route, null when it stays, undefined while its steps are being read. */
        function routeOf(row) {
            const routes = mover.routesFor(row.parent);
            if (routes === null) return mover.live.get(row.parent.key)?.status === 'error' ? null : undefined;
            return requestRules.parentStart(row.parent, routes);
        }

        /** Due dates of parents after the changes for which done(id) holds; the others count with the date Jira has. */
        function planParents(done) {
            const ids = new Set(now.creates.concat(now.changes).filter((row) => row.status !== 'blocked' && row.status !== 'error' && done(row)).map((row) => row.task.id));
            const found = new Map(now.changes.filter((row) => row.found !== undefined).map((row) => [row.task.id, row.found]));
            const dated = now.tasks.filter((task) => !task.virtual || ids.has(task.id))
                .map((task) => (task.changed && !ids.has(task.id) ? Object.assign({}, task, { date: found.has(task.id) ? found.get(task.id) : task.jiraDate }) : task));
            const parents = new Map(board.data().parents.map((x) => [x.key, x]));
            const moved = new Set(dated.filter((task) => ids.has(task.id) && task.date !== task.jiraDate).map((task) => task.id));
            const me = lower(board.data().me);
            const old = new Map(now.parents.map((x) => [x.parent.key, x]));
            now.parents = rules.parentDues(dated, moved, parents, board.data().othersDue)
                .map((x) => Object.assign({ state: 'wait', message: '', foreign: lower(x.parent.assigneeName) !== me }, old.get(x.parent.key), x));
        }

        // -------------------------------------------------------------- writing

        const minutes = (estimate) => Math.max(1, Math.round(estimate * 60));

        function changeOf(row) {
            const { task } = row;
            const own = board.draft().get(task.id) || {};
            return {
                key: task.key, setDueDate: task.date !== task.jiraDate, dueDate: task.date, previousDueDate: task.jiraDate,
                estimateMinutes: own.estimate && !task.jiraEstimate ? minutes(own.estimate) : null
            };
        }

        async function createOne(row) {
            const { task, form } = row;
            const checkOnly = row.state === 'unknown';
            if (!row.sent) {
                const has = (field) => form.fields.includes(field);
                row.sent = subtask.payload(task.key, form, {
                    title: requestRules.titleFor('accept', form.parentSummary, form.subtasks, '', config.maxTitleLength), type: subtask.usualType(form),
                    estimate: has('timetracking') ? rules.writtenHours(task.estimate) : '', due: has('duedate') ? task.date : '', start: false
                });
            }
            row.state = 'running';
            render();
            Object.assign(row, await subtask.write(config, Object.assign({ checkOnly }, row.sent), false));
            if (row.state === 'unknown') unknown.set(task.id, { sent: row.sent, form, status: 'ready', state: 'unknown', message: row.message });
            else unknown.delete(task.id);
            // Looked for and not there: it can be sent again.
            if (row.state === 'missing') row.sent = null;
            if (made(row) && !(form && form.parentStatus !== row.parent.status)) await moveParent(row);
        }

        async function moveParent(row) {
            const route = routeOf(row);
            if (!route) {
                // Tried before, and it is there by now.
                if (row.move && lower(row.parent.status) === lower(row.move.name)) row.move = { name: row.move.name, ok: true };
                return;
            }
            row.move = { state: 'running', name: route.to.name };
            render();
            const result = await mover.write({ issue: row.parent, route });
            if (result.issue) row.parent = Object.assign({}, row.parent, result.issue);
            row.move = Object.assign({ name: route.to.name }, result);
        }

        async function saveAll(rows, changeFor) {
            for (let i = 0; i < rows.length; i += PER_REQUEST) {
                const part = rows.slice(i, i + PER_REQUEST);
                part.forEach((row) => { row.state = 'running'; row.message = ''; });
                render();
                let results;
                try {
                    results = await J.request(config.saveUrl, { changes: part.map(changeFor) }, config);
                } catch (error) {
                    // Setting a date twice changes nothing more, so "try again" is safe here.
                    results = part.map(() => ({ outcome: 'failed', message: (error?.answered && error.message) || text['Save.NoAnswer'] }));
                }
                part.forEach((row, at) => {
                    row.state = results[at]?.outcome || 'failed';
                    row.message = results[at]?.message || '';
                    // Somebody moved it: parents are worked out from the date Jira has now.
                    if (row.state === 'conflict' && row.task && results[at].issue) row.found = results[at].issue.dueDate || null;
                });
            }
        }

        async function run() {
            const current = now;
            current.phase = 'running';
            render();
            const ready = (row) => row.status === 'ready' && !made(row);
            for (const row of current.creates.filter(stuck)) await moveParent(row);
            for (const row of current.creates.filter(ready)) {
                await createOne(row);
                if (row.state === 'unknown') break;
            }
            await saveAll(current.changes.filter((row) => row.state !== 'saved' && row.state !== 'conflict'), changeOf);
            const before = new Set(current.parents.filter((x) => x.state === 'saved').map((x) => x.parent.key));
            planParents((row) => made(row) || row.state === 'saved');
            await saveAll(current.parents.filter((x) => !current.skip.has(x.parent.key) && !before.has(x.parent.key) && x.state !== 'conflict'),
                (x) => ({ key: x.parent.key, setDueDate: true, dueDate: x.to, previousDueDate: x.from, estimateMinutes: null }));
            current.phase = 'done';
            render();
            els.ok.focus();
        }

        // -------------------------------------------------------------- drawing

        const date = (iso) => (iso ? esc(J.displayDate(iso)) : `<span class="wf-muted">${esc(text.NoDue)}</span>`);
        const arrow = (from, to) => `<span class="sch-save-dates">${from}${icon('chevron-right', 14)}<strong>${to}</strong></span>`;
        const good = (message) => `<span class="wf-move-ok">${icon('check')}${esc(message)}</span>`;
        const bad = (message) => `<span class="wf-move-bad">${icon('triangle-alert')}${esc(message)}</span>`;
        const wait = (message) => `<span class="wf-muted">${esc(message)}</span>`;

        function mark(row) {
            if (row.state === 'saved') return good(text['Save.Saved']);
            if (row.state === 'running') return wait(text['Create.Row.running']);
            if (row.state === 'failed') return bad(row.message || text['Save.Failed']);
            if (row.state === 'conflict') return bad(row.message || text['Save.Conflict']);
            return now.phase === 'edit' ? '' : wait(text['Save.Waiting']);
        }

        function createHtml(row, at) {
            const { task } = row;
            const notes = [];
            if (row.status === 'loading') notes.push(wait(text['Save.Reading']));
            else if (row.status === 'blocked') notes.push(bad(row.error));
            else if (row.status === 'error') notes.push(bad(row.error) + ` <button type="button" class="btn btn-link btn-sm" data-sch-save-retry="${at}">${esc(text.Retry)}</button>`);
            else if (row.state === 'wait') {
                const route = routeOf(row);
                const taken = requestRules.titleTaken(row.form.parentSummary, row.form.subtasks);
                if (route !== undefined) notes.push(wait(route ? fmt(text['Accept.ParentPath'], [row.parent.status].concat(route.steps.map((s) => s.status)).join(' → ')) : fmt(text['Accept.ParentStays'], row.parent.status)));
                if (taken) notes.push(`<span class="wf-move-warn">${icon('triangle-alert')}${esc(fmt(text['Create.WarnTaken'], taken.key, taken.status))}</span>`);
            } else {
                const link = row.key ? `<a class="wf-key" href="${esc(J.browseUrl(config.browseBase, row.key))}" target="_blank" rel="noopener noreferrer">${esc(row.key)}</a> ` : '';
                notes.push(link + subtask.mark(config, row.state) + (row.message ? ` ${wait(row.message)}` : ''));
                if (row.move) notes.push(row.move.state === 'running' ? wait(fmt(text['Accept.ParentMoving'], task.key, row.move.name)) : row.move.ok ? good(fmt(text['Accept.ParentMoved'], task.key, row.move.name)) : bad(fmt(text['Accept.ParentNotMoved'], task.key, row.move.name) + (row.move.message ? ' ' + row.move.message : '')));
            }
            return `<li>${J.keyLink(task.key, board.config.browseBase, board.text.OpenInJira)}<span class="sch-save-title">${esc(task.title)}</span><span class="sch-save-dates"><strong>${date(task.date)}</strong> · ${esc(hours(task.estimate || 0))}</span>`
                + `<div class="sch-save-notes">${notes.map((x) => `<div>${x}</div>`).join('')}</div></li>`;
        }

        function changeHtml(row) {
            const { task } = row;
            const { setDueDate, estimateMinutes } = changeOf(row);
            const late = task.jiraDate && task.jiraDate < board.today() ? rules.daysBetween(task.jiraDate, board.today()) : 0;
            const notes = [
                setDueDate && late && row.state !== 'saved' ? `<span class="wf-move-warn">${icon('triangle-alert')}${esc(fmt(text['Save.WasLate'], number(late)))}</span>` : '',
                rules.pastParent(task) && now.phase === 'edit' ? wait(fmt(text['Save.PastParent'], J.displayDate(task.parentDue))) : '', mark(row)
            ].filter(Boolean);
            return `<li>${J.keyLink(task.key, board.config.browseBase, board.text.OpenInJira)}<span class="sch-save-title">${esc(task.title)}</span><span>${setDueDate ? arrow(date(task.jiraDate), date(task.date)) : ''}`
                + `${estimateMinutes ? `<span class="sch-save-dates">${esc(fmt(text['Save.Estimate'], hours(estimateMinutes / 60)))}</span>` : ''}</span>`
                + (notes.length ? `<div class="sch-save-notes">${notes.map((x) => `<div>${x}</div>`).join('')}</div>` : '') + '</li>';
        }

        function parentHtml(x) {
            const { parent } = x;
            const on = !now.skip.has(parent.key);
            const id = 'sch-save-parent-' + parent.key;
            const notes = [x.foreign ? `<span class="wf-move-warn">${icon('triangle-alert')}${esc(parent.assignee ? fmt(text['Save.Foreign'], parent.assignee) : text['Save.Unassigned'])}</span>` : '', on ? mark(x) : now.phase === 'edit' ? '' : wait(text['Save.Skipped'])].filter(Boolean);
            return `<li class="has-check"><input class="form-check-input" type="checkbox" id="${esc(id)}" data-sch-save-parent="${esc(parent.key)}"${on ? ' checked' : ''}${now.phase === 'edit' ? '' : ' disabled'}>`
                + `<label for="${esc(id)}">${J.keyLink(parent.key, board.config.browseBase, board.text.OpenInJira)} <span class="sch-save-title">${esc(parent.summary)}</span></label>${arrow(date(x.from), date(x.to))}`
                + (notes.length ? `<div class="sch-save-notes">${notes.map((n) => `<div>${n}</div>`).join('')}</div>` : '') + '</li>';
        }

        const usable = () => now.creates.filter((row) => row.status !== 'blocked' && row.status !== 'error');
        const total = () => usable().length + now.changes.length + now.parents.filter((x) => !now.skip.has(x.parent.key)).length;
        const finished = () => now.creates.filter(made).length + now.changes.concat(now.parents.filter((x) => !now.skip.has(x.parent.key))).filter((x) => x.state === 'saved').length;
        /** Something that another press of the button could still write. */
        const again = () => usable().some((row) => !made(row) || stuck(row)) || now.changes.concat(now.parents.filter((x) => !now.skip.has(x.parent.key))).some((x) => x.state === 'failed');

        function render() {
            if (!now) return;
            const { phase, creates, changes, parents } = now;
            const running = phase === 'running';
            const section = (title, hint, list) => (list.length ? `<section class="sch-save-part"><h3>${esc(title)}</h3>${hint ? `<p class="wf-muted">${esc(hint)}</p>` : ''}<ul class="sch-save-list">${list.join('')}</ul></section>` : '');
            const { scrollTop } = els.body;
            const focus = els.body.contains(document.activeElement) ? document.activeElement.id : null;
            els.body.innerHTML = (phase === 'edit' ? `<p>${esc(text['Save.Intro'])}</p>${now.placed ? `<p class="wf-muted">${esc(fmt(text['Save.Placed'], number(now.placed)))}</p>` : ''}` : `<div class="sch-save-progress" role="status"><progress max="${total()}" value="${finished()}"></progress><span>${esc(fmt(text[running ? 'Save.Progress' : again() || changes.concat(parents).some((x) => x.state === 'conflict') ? 'Save.Partial' : 'Save.Done'], number(finished()), number(total())))}</span></div>`)
                + (phase === 'done' && stopped() ? `<p class="wf-move-warn">${icon('triangle-alert')}${esc(text['Save.Unknown'])}</p>` : '')
                + section(fmt(text['Save.Part.creates'], number(creates.length)), text['Save.PartHint.creates'], creates.map(createHtml))
                + section(fmt(text['Save.Part.changes'], number(changes.length)), '', changes.map(changeHtml))
                + section(fmt(text['Save.Part.parents'], number(parents.length)), text['Save.PartHint.parents'], parents.map(parentHtml));
            els.body.scrollTop = scrollTop;
            if (focus) document.getElementById(focus)?.focus();
            const reading = creates.some((row) => row.status === 'loading' || (row.status === 'ready' && row.state === 'wait' && routeOf(row) === undefined));
            els.close.disabled = els.cancel.disabled = running;
            els.cancel.hidden = phase === 'done' && !again();
            els.cancel.textContent = phase === 'done' ? text['Create.Close'] : text['Create.Cancel'];
            els.ok.disabled = running || (phase === 'edit' && (reading || !total()));
            els.ok.textContent = running ? text['Save.Running'] : phase === 'edit' ? (reading ? text['Save.Reading'] : fmt(text['Save.Submit'], number(total())))
                : !again() ? text['Create.Close'] : stopped() ? text['Create.Check'] : text['Save.Again'];
        }

        // -------------------------------------------------------------- events

        els.form.addEventListener('submit', (event) => {
            event.preventDefault();
            if (!now || els.ok.disabled) return;
            if (now.phase === 'done' && !again()) window.bootstrap?.Modal.getInstance(modal)?.hide();
            else run();
        });
        els.body.addEventListener('change', (event) => {
            const key = event.target.dataset.schSaveParent;
            if (!key || now?.phase !== 'edit') return;
            if (event.target.checked) now.skip.delete(key);
            else now.skip.add(key);
            render();
        });
        els.body.addEventListener('click', (event) => {
            const button = event.target.closest('[data-sch-save-retry]');
            if (!button || now?.phase !== 'edit') return;
            const row = now.creates[Number(button.dataset.schSaveRetry)];
            read(now, row);
            render();
        });
        modal.addEventListener('hide.bs.modal', (event) => {
            if (now?.phase !== 'running') return;
            // Leaving now would hide what became of the changes.
            event.preventDefault();
            notify(text['Save.Running']);
        });
        modal.addEventListener('shown.bs.modal', () => (els.ok.disabled ? els.cancel : els.ok).focus());
        modal.addEventListener('hidden.bs.modal', () => {
            const current = now;
            now = null;
            els.body.innerHTML = '';
            if (!current || current.phase !== 'done') return;
            const left = current.creates.concat(current.changes).filter((row) => !made(row) && row.state !== 'saved');
            if (left.length) notify(fmt(text['Save.Left'], number(left.length)), 'warning');
            onSaved(current.creates.filter(made).concat(current.changes.filter((row) => row.state === 'saved')).map((row) => row.task.id));
        });

        return {
            open,
            /** While it writes, the page leaves its rows alone: it reads Jira again afterwards. */
            busy: () => Boolean(now) && now.phase !== 'edit',
            onLive(key) {
                if (now?.phase === 'edit' && now.creates.some((row) => row.parent.key === key)) render();
            }
        };
    }

    window.ToolboxJiraScheduleSave = { create };
})(window, document);
