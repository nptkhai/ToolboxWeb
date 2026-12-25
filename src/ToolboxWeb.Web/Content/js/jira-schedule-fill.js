// "Fill the day" on the Schedule screen (window.ToolboxJiraScheduleFill, markup in
// Views/JiraSchedule/_FillDialog.cshtml): what may have been done on a past day that lacks hours.
//
// const filler = window.ToolboxJiraScheduleFill.create(board);   // board: see jira-schedule.js
// filler.open('2026-12-24');
//
// The list and its order come from rules.fillCandidates. What fits into the missing hours is only
// marked: ticking says "I did this that day", which the page cannot know. The ticked work goes on that
// day in the draft (one step of undo) and waits for its log; Jira is written by the log dialog.
(function (window, document) {
    'use strict';

    function create(board) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraScheduleRules;
        const { text, hours, number } = board;
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');

        const modal = document.getElementById('sch-fill-modal');
        const find = (name) => modal.querySelector(`[data-sch-fill-${name}]`);
        const els = { form: find('form'), title: find('title'), sum: find('sum'), meter: find('meter'), state: find('state'), list: find('list'), note: find('note'), place: find('place'), ok: find('ok') };

        // { date, rows: fillCandidates, picked: Set of ids, logged, held, limit }
        let now = null;

        function open(date) {
            const tasks = board.tasks();
            const context = board.context();
            const rows = rules.fillCandidates(tasks, date, context);
            now = {
                date, rows, picked: new Set(), logged: rules.loggedOn(date, context.past), limit: rules.hoursPerDay(context.settings),
                held: board.heldOn(date).reduce((sum, task) => sum + task.need, 0)
            };
            const closed = tasks.filter((task) => task.open && !task.virtual && !task.held && task.date !== date && !rules.canLog(task.project, date, context)).length;
            els.title.textContent = fmt(text['Fill.Title'], board.dayName(date));
            els.note.textContent = closed ? fmt(text['Fill.Closed'], number(closed)) : '';
            els.note.hidden = !closed;
            els.list.innerHTML = rows.length ? `<ul class="sch-save-list sch-fill-list">${rows.map(rowHtml).join('')}</ul>`
                : `<div class="tbx-empty" role="status"><span class="tbx-empty-icon">${icon('circle-check', 20)}</span><p class="tbx-empty-text">${esc(text['Fill.Empty'])}</p></div>`;
            update();
            window.bootstrap?.Modal.getOrCreateInstance(modal).show();
        }

        function rowHtml({ task, group }) {
            const id = 'sch-fill-' + task.key;
            const where = !task.date ? text['Fill.NoDay'] : fmt(text[group === 'late' ? 'Fill.LateFrom' : 'Fill.From'], board.dayName(task.date));
            return `<li class="has-check"><input class="form-check-input" type="checkbox" id="${esc(id)}" data-sch-fill-pick="${esc(task.id)}">`
                + `<label for="${esc(id)}">${J.keyLink(task.key, board.config.browseBase, text.OpenInJira)} <span class="sch-save-title" title="${esc(task.title)}">${esc(task.title)}</span></label>`
                + `<span class="sch-hours${task.estimated ? '' : ' is-missing'}">${esc(task.estimated ? hours(task.need) : text['Card.noEstimate'])}</span>`
                + `<div class="sch-save-notes sch-fill-notes"><span class="${group === 'late' ? 'sch-tag is-danger' : 'wf-muted'}">${esc(where)}</span>`
                + (task.doing ? `<span class="tbx-pill is-accent">${esc(task.issue.status)}</span>` : '')
                + `<span class="tbx-pill is-success" data-sch-fill-fits hidden>${esc(text['Fill.Fits'])}</span></div></li>`;
        }

        const pickedRows = () => now.rows.filter(({ task }) => now.picked.has(task.id));

        /** Everything that follows from the ticks, without drawing the boxes again. */
        function update() {
            const picked = pickedRows().reduce((sum, { task }) => sum + task.need, 0);
            const total = rules.round(now.logged + now.held + picked);
            const { state, diff } = rules.dayState(total, now.limit);
            els.sum.textContent = fmt(text['Fill.Sum'], hours(now.logged), hours(now.held), hours(picked));
            els.state.textContent = state === 'over' ? fmt(text['Day.over'], hours(diff)) : state === 'full' ? text['Day.full'] : fmt(text['Day.missing'], hours(-diff));
            els.state.className = 'sch-fill-state ' + ({ over: 'is-over', full: 'is-full' }[state] || '');
            const scale = Math.max(now.limit, total) || 1;
            els.meter.innerHTML = [['', now.logged], ['is-held', now.held], ['is-picked', picked]].map(([kind, load]) => `<span class="${kind}" style="width:${((load / scale) * 100).toFixed(1)}%"></span>`).join('');
            const fits = new Set(rules.suggestFill(now.rows.filter(({ task }) => !now.picked.has(task.id)), Math.max(0, -diff)));
            els.list.querySelectorAll('li').forEach((item) => { item.querySelector('[data-sch-fill-fits]').hidden = !fits.has(item.querySelector('[data-sch-fill-pick]').dataset.schFillPick); });
            els.place.disabled = els.ok.disabled = !now.picked.size;
        }

        /** The ticked work goes on the day; log: then the log dialog opens with all that waits there. */
        function place(log) {
            const { date } = now;
            // Locked or finished meanwhile: it stays where it is.
            const ids = pickedRows().map(({ task }) => task.id).filter((id) => { const task = board.taskById(id); return task && task.open && !task.locked; });
            if (!ids.length) return;
            board.change(new Map(ids.map((id) => [id, { date }])));
            board.say(fmt(text['Said.placedMany'], number(ids.length), board.fullDay(date)));
            // Two dialogs at once would share a backdrop.
            if (log) modal.addEventListener('hidden.bs.modal', () => board.logDay(date), { once: true });
            window.bootstrap?.Modal.getInstance(modal)?.hide();
        }

        els.list.addEventListener('change', (event) => {
            const id = event.target.dataset.schFillPick;
            if (!id) return;
            if (event.target.checked) now.picked.add(id);
            else now.picked.delete(id);
            update();
        });
        els.form.addEventListener('submit', (event) => {
            event.preventDefault();
            place(true);
        });
        els.place.addEventListener('click', () => place(false));
        modal.addEventListener('shown.bs.modal', () => (els.list.querySelector('[data-sch-fill-pick]') || modal.querySelector('.btn-close')).focus());

        return { open };
    }

    window.ToolboxJiraScheduleFill = { create };
})(window, document);
