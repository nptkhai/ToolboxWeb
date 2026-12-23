// The "log time" dialog of the Requests, Schedule and Workflow screens (window.ToolboxJiraWorklog,
// markup in Views/JiraRequests/_LogDialog.cshtml).
//
// const dialog = window.ToolboxJiraWorklog.create({
//   config,               // the page's config: logFormUrl, logDayUrl, logUrl, limits, text
//   mover,                // jira-move.js: moves a subtask once its time is logged
//   choicesFor(issues),   // where they can go together (rules.moveChoices), null while it is being read
//   onMoveOnly(choice),   // the person wants to change the status without logging
//   onLogged(keys, times),   // time was logged on these issues, or taken back; times: key → JiraIssueTime
//   others(keys),         // the page's other subtasks, to add to the dialog
//   parentsReady(keys),   // parents whose subtasks are all done: a promise of [{ key, to, push() }]
// });
// dialog.open({ issues, today, choice, dates })
//   choice: the status picked before the dialog opened; its notes, if any, are shown as warnings
//   dates: issue key → the day to log it on (yyyy-MM-dd); a day still to come counts as today
//
// The logs go to one day, or each row has its own (now.split): then every day has its own total,
// and what WorklogPRO allows is told per row.
//
// Each row opens with its estimate as the time (rules.suggestedTime); the person changes it as needed.
//
// Per subtask: the log first, and its status only when the log is in Jira, since a finished
// subtask often cannot be opened again. One that fails does not stop the others. A log without an
// answer is "unknown": the only way on is to look in Jira first (checkOnly), so a lost connection
// never logs twice (Services/JiraWorklogService.cs looks again before each log too).
//
// A log can be taken back only here, right after it was written, and after asking once more.
(function (window, document) {
    'use strict';

    function create({ config, mover, choicesFor, onMoveOnly, onLogged, others, parentsReady }) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraRequestRules;
        const $ = window.jQuery;
        const text = config.text;
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
        const hours = (seconds) => J.displayHours(Math.round(seconds / 36) / 100);
        const notify = (message, tone) => window.Toolbox?.notify?.(message, tone);
        const pill = (name, category) => `<span class="tbx-pill ${mover.toneOf(category)}">${esc(name)}</span>`;
        const keyLink = (key) => J.keyLink(key, config.browseBase, text.OpenInJira);

        const modal = document.getElementById('rq-log-modal');
        const find = (name) => modal.querySelector(`[data-rq-log-${name}]`);
        const field = (name) => document.getElementById('rq-log-' + name);
        const els = {
            form: find('form'), state: find('state'), fields: find('fields'), day: find('day'), titles: find('titles'), rows: find('rows'), add: find('add'), warnings: find('warnings'),
            overtimeBox: find('overtime'), dateBox: find('date-box'), splitBox: find('split-box'), parents: find('parents'), resolutionBox: find('resolution'), moveOnly: find('move-only'), cancel: find('cancel'), edit: find('edit'), ok: find('ok'), close: modal.querySelector('.btn-close')
        };
        const inputs = { date: field('date'), split: field('split'), target: mover.list(field('target'), targetPicked, true), remaining: mover.list(field('remaining')), overtime: field('overtime'),
            resolution: mover.list(field('resolution'), (value) => {
                now.resolution = value;
                setError(inputs.resolution.input, field('resolution-error'), '');
            })
        };

        // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(modal);
        document.body.appendChild(host);

        // The parents of what is finished here, and where to move them (jira-move.js).
        const parentsBox = mover.parentsPanel(els.parents, () => update());

        // { id, issues, today, choice, dates, split, form, days, target, resolution, checks, phase: 'loading'|'error'|'edit'|'running'|'done', error, rows, moves, parents }
        //   id: the issues it was opened with, and their days; days: date → { date, status, logs, workingDay }; moves: status changes by issue key; parents: from parentsReady
        // rows: [{ issue, time, date, spent, auto, start, own, comment, keep, tried, log, move, sent, route, message, warning, moveError, id, before, after, ask }]
        //   date: its own day, used while split; spent, start, comment: as typed; auto: spent is still the suggested time; own: the start was typed, not placed; keep: its status stays
        //   id, before, after: the log as written, and the remaining estimate around it; ask: asked whether to delete it
        //   log: none | wait | running | created | failed | missing | unknown | deleting | deleted;  move: none | wait | running | ok | failed
        let now = null;
        const drafts = new Map();   // issue keys → what was typed in a dialog that was closed

        const logged = (row) => row.log === 'created';
        // Nothing left to do for it; a row nobody asked anything of is settled once the button was pressed.
        const settled = (row) => row.tried && (logged(row) || row.log === 'none' || row.log === 'deleted') && (row.move === 'ok' || row.move === 'none');

        // -------------------------------------------------------------- the date

        let picker = null;

        function setDate(iso) {
            if (!picker && $?.fn?.kendoDatePicker) {
                const locale = window.Toolbox?.format?.locale;
                if (locale && window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                picker = $(inputs.date).kendoDatePicker({ format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy', change: dateChanged }).data('kendoDatePicker');
            } else if (!picker) {
                inputs.date.type = 'date';
                inputs.date.addEventListener('change', dateChanged);
            }
            if (picker) picker.value(J.dates.parseIsoDate(iso));
            else inputs.date.value = iso;
        }

        /** yyyy-MM-dd, or null when what is typed is not a date. */
        const pickedDate = () => (inputs.date.value.trim() && (picker ? J.dates.formatIsoDate(picker.value()) : inputs.date.value)) || null;

        function dateChanged() {
            setError(inputs.date, field('date-error'), '');
            readDays();
        }

        /** The day a row is logged on; null while what is typed is no date. */
        const dateOf = (row) => (now.split ? row.date : pickedDate());
        const dayOf = (row) => now.days.get(dateOf(row));
        /** The days in use, oldest first. */
        const dates = () => (now.split ? Array.from(new Set(unsettled().filter((row) => !logged(row)).map((row) => row.date))) : [pickedDate()]).filter(Boolean).sort();

        /** The days of the rows, each with its own picker. */
        function dressDates() {
            if (!now.split) return;
            els.rows.querySelectorAll('[data-rq-log-input="date"]').forEach((input) => {
                const row = rowAt(input);
                const changed = (iso) => {
                    row.date = iso;
                    setRowError(row, 'date', '');
                    readDays();
                };
                if (!$?.fn?.kendoDatePicker) {
                    input.type = 'date';
                    input.value = row.date || '';
                    input.addEventListener('change', () => changed(input.value || null));
                    return;
                }
                $(input).kendoDatePicker({
                    format: window.Toolbox?.format?.datePattern || 'dd/MM/yyyy', value: row.date ? J.dates.parseIsoDate(row.date) : null, max: J.dates.parseIsoDate(now.today),
                    change() { changed(this.value() ? J.dates.formatIsoDate(this.value()) : null); }
                });
            });
        }

        /** The minute of the day it is now, in the app time zone. */
        function minuteNow() {
            const zone = document.documentElement.dataset.timeZone;
            const parts = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: zone || undefined }).format(new Date());
            return rules.minuteOf(parts);
        }

        // -------------------------------------------------------------- open and read

        const draftId = (issues) => issues.map((x) => x.key).sort().join(' ');

        async function open({ issues, today, choice, dates: wanted }) {
            const own = Object.fromEntries(Object.entries(wanted || {}).map(([key, iso]) => [key, !iso || iso > today ? today : iso]));
            const id = draftId(issues) + (issues.some((x) => own[x.key] && own[x.key] !== today) ? '|' + issues.map((x) => own[x.key] || today).join(' ') : '');
            const added = drafts.get(id)?.added || [];
            const all = added.length ? issues.concat(others(issues.map((x) => x.key)).filter((x) => added.includes(x.key))) : issues;
            const current = now = { id, opened: issues.map((x) => x.key), issues: all, today, moves: {}, parents: [], choice: choice || null, dates: own, split: false, form: null, days: new Map(), target: '', resolution: '', checks: { id: '', found: new Map() }, phase: 'loading', error: '', rows: [] };
            parentsBox.reset();
            render();
            window.bootstrap?.Modal.getOrCreateInstance(modal).show();
            await read(current);
        }

        async function read(current) {
            current.phase = 'loading';
            render();
            try {
                current.form = await J.request(config.logFormUrl + '?keys=' + encodeURIComponent(current.issues.map((x) => x.key).join(',')), null, config);
                current.phase = 'edit';
            } catch (error) {
                current.phase = 'error';
                current.error = (error?.answered && error.message) || text['Log.FormFailed'];
            }
            if (now !== current) return;
            if (current.phase === 'edit') fill();
            render();
            focus();
            if (current.phase === 'edit') {
                readDays();
                checkSteps();
                readMoves(current, current.issues);
            }
        }

        const timeOf = (issue, form) => form.issues.find((x) => x.key.toUpperCase() === issue.key.toUpperCase()) || form.issues[0];
        const newRow = (issue, form) => ({
            issue, time: timeOf(issue, form), date: now.dates[issue.key] || now.today, auto: true, start: '',
            // Another issue than a subtask is only here to change its status: its estimate is the subtasks'.
            spent: issue.subtask === false ? '' : rules.suggestedTime(timeOf(issue, form)), own: false, comment: '', keep: false, tried: false, log: 'none', move: 'none', sent: null, route: null,
            message: '', warning: '', moveError: '', id: '', before: 0, after: 0, ask: false
        });

        /** The status changes behind the "worked about …" hint; without them there is just no hint. */
        async function readMoves(current, issues) {
            const keys = issues.filter((x) => x.statusCategory !== 'new').map((x) => x.key);
            if (!keys.length) return;
            try {
                Object.assign(current.moves, await J.request(config.historyUrl, { keys }, config));
            } catch (error) {
                return;
            }
            if (now === current) update();
        }

        function fill() {
            const draft = drafts.get(now.id);
            now.rows = now.issues.map((issue) => {
                const row = newRow(issue, now.form);
                const { spent } = row;
                Object.assign(row, draft?.rows[issue.key]);
                // The estimate may have changed since the draft was left.
                return row.auto ? Object.assign(row, { spent }) : row;
            });
            const own = Array.from(new Set(now.rows.map((row) => row.date)));
            now.split = draft ? Boolean(draft.split) : own.length > 1;
            inputs.split.checked = now.split;
            now.rows.sort((a, b) => (now.split ? String(a.date).localeCompare(String(b.date)) : 0));
            setDate(draft?.date || (own.length === 1 && own[0]) || now.today);
            inputs.remaining.value = draft?.remaining || 'auto';
            inputs.overtime.checked = Boolean(draft?.overtime);
            [[inputs.date, 'date'], [inputs.resolution.input, 'resolution']].forEach(([input, name]) => setError(input, field(name + '-error'), ''));
            els.overtimeBox.hidden = !now.form.overtime;
            now.target = now.choice?.name || draft?.target || '';
            now.initial = JSON.stringify(typed());
        }

        const typed = () => ({
            date: pickedDate(), split: now.split, remaining: inputs.remaining.value, overtime: inputs.overtime.checked, target: now.target,
            added: now.rows.map((x) => x.issue.key).filter((key) => !now.opened.includes(key)),
            rows: Object.fromEntries(now.rows.map((x) => [x.issue.key, { date: x.date, spent: x.spent, auto: x.auto, start: x.own ? x.start : '', own: x.own, comment: x.comment, keep: x.keep }]))
        });

        /** What is logged on the days in use already: the progress lines, and where new logs can start. */
        async function readDays() {
            const current = now;
            const missing = dates().filter((date) => !current.days.has(date));
            missing.forEach((date) => current.days.set(date, { date, status: 'loading', logs: [], workingDay: true }));
            update();
            await Promise.all(missing.map(async (date) => {
                let day;
                try {
                    day = Object.assign({ status: 'ready' }, await J.request(config.logDayUrl + '?date=' + date, null, config));
                } catch (error) {
                    day = { date, status: 'error', logs: [], workingDay: true };
                }
                current.days.set(date, day);
                if (now === current) update();
            }));
        }

        // -------------------------------------------------------------- where they go afterwards

        const choices = () => choicesFor(now.rows.filter((row) => row.move !== 'ok').map((row) => row.issue));
        const staying = (issue) => now.rows.some((row) => row.issue.key === issue.key && row.keep);

        /** The route of each row to the picked status; rows without one stay where they are. */
        function routes() {
            if (!now.target) return new Map();
            const choice = (choices() || []).find((x) => x.name === now.target);
            return new Map((choice?.rows || []).filter(({ issue }) => !staying(issue)).map(({ issue, route }) => [issue.key, route]));
        }

        const moving = () => {
            const steps = routes();
            return unsettled().filter((row) => steps.has(row.issue.key)).map((row) => ({ issue: row.issue, route: steps.get(row.issue.key) }));
        };

        /** Asks Jira about the picked change before anything is logged: a missing resolution must not show up after the log. */
        async function checkSteps() {
            const current = now;
            const rows = moving();
            const id = JSON.stringify(rows.map(({ issue, route }) => [issue.key, issue.statusId, route.steps]));
            if (current.checks.id === id) return;
            const checks = current.checks = { id, found: rows.length ? null : new Map() };
            update();
            if (!rows.length) return;
            checks.found = await mover.check(rows);
            if (now === current && current.checks === checks) update();
        }

        function drawResolution() {
            const asked = mover.resolutionOf(moving().concat(parentsBox.picked()), now.checks.found && new Map(Array.from(now.checks.found).concat(parentsBox.checks())));
            const catalog = window.ToolboxJiraCatalog;
            els.resolutionBox.hidden = !asked.show;
            inputs.resolution.draw([{ text: text[asked.required ? 'Move.ResolutionNeeded' : 'Move.ResolutionOptional'], value: '' }]
                .concat((asked.show ? catalog.items(catalog.state, 'resolutions') : []).map((x) => ({ text: x.name, value: String(x.id) }))), now.resolution);
            return asked;
        }

        function drawTargets() {
            const list = choices();
            const known = list || [];
            // A status picked before the dialog opened stays picked while the steps are being read.
            if (list && now.target && !list.some((x) => x.name === now.target)) now.target = '';
            const targets = known.concat(now.target && !known.length ? [{ name: now.target }] : []);
            inputs.target.draw([{ text: text['Log.Target.none'], value: '' }].concat(targets.map((x) => ({ text: x.name, value: x.name, category: x.category }))), now.target);
        }

        function targetPicked(value) {
            now.target = value;
            checkSteps();
            update();
        }

        // -------------------------------------------------------------- more subtasks, and fewer

        function drawAdd() {
            mover.unwidget(els.add);
            const list = now.rows.length < config.maxLogIssues ? others(now.rows.map((row) => row.issue.key)) : [];
            els.add.hidden = !list.length;
            els.add.innerHTML = !list.length ? '' : `<label class="visually-hidden" for="rq-log-add">${esc(text['Log.Add'])}</label><select class="form-select" id="rq-log-add"><option value=""></option>`
                + list.map((x) => `<option value="${esc(x.key)}">${esc(x.key + ' · ' + x.summary)}</option>`).join('') + '</select>';
            if (list.length) mover.combo(els.add.querySelector('select'), list.map((x) => ({ text: x.key + ' · ' + x.summary, value: x.key })), text['Log.Add'], (key) => addRow(list.find((x) => x.key === key)));
        }

        async function addRow(issue) {
            const current = now;
            if (!issue || current.adding) return;
            current.adding = true;
            update();
            let form = null;
            try {
                form = await J.request(config.logFormUrl + '?keys=' + encodeURIComponent(issue.key), null, config);
            } catch (error) {
                notify((error?.answered && error.message) || text['Log.FormFailed'], 'error');
            }
            current.adding = false;
            if (now !== current || current.phase !== 'edit') return;
            if (form) {
                Object.assign(current.form.daysBack, form.daysBack);
                // It was picked for its hours: the status chosen for the others does not carry over by itself.
                current.rows.push(Object.assign(newRow(issue, form), { keep: true }));
                readMoves(current, [issue]);
            }
            render();
            if (form) readDays();
            if (form) inputOf(current.rows[current.rows.length - 1], 'spent')?.focus();
        }

        // -------------------------------------------------------------- the rows while they are filled in

        const unsettled = () => now.rows.filter((row) => !settled(row));

        function rowForm(row) {
            const { issue, time } = row;
            const id = 'rq-log-' + issue.key;
            const facts = time.estimateSeconds
                ? fmt(text['Log.Facts'], hours(time.spentSeconds), hours(time.estimateSeconds), hours(time.remainingSeconds))
                : fmt(text['Log.FactsNoEstimate'], hours(time.spentSeconds));
            const head = `<div class="rq-log-head">${keyLink(issue.key)}${pill(issue.status, issue.statusCategory)}`
                + `<span class="rq-log-name" title="${esc(issue.summary)}">${esc(issue.summary)}</span><span class="wf-muted rq-log-facts">${esc(facts)}</span>`
                + (now.rows.length > 1 && !row.sent ? `<button type="button" class="btn btn-link btn-sm" data-rq-log-remove aria-label="${esc(fmt(text['Log.Remove'], issue.key))}" title="${esc(fmt(text['Log.Remove'], issue.key))}">${icon('x')}</button>` : '') + '</div>'
                + `<p class="wf-muted rq-log-path" hidden><label><input class="form-check-input" type="checkbox" data-rq-log-keep${row.keep ? '' : ' checked'} hidden disabled><span data-rq-log-path></span></label></p>`;
            if (logged(row)) return `<li data-rq-log-key="${esc(issue.key)}">${head}<p class="wf-move-ok">${icon('check')}${esc(fmt(text['Log.Row.created'], hours(row.sent.seconds)))}</p></li>`;
            return `<li data-rq-log-key="${esc(issue.key)}">${head}<div class="rq-log-inputs">`
                + (!now.split ? '' : `<div class="tbx-field"><label class="tbx-field-label" for="${esc(id)}-date">${esc(text['Log.Date'])}</label>`
                    + `<input class="form-control" id="${esc(id)}-date" data-rq-log-input="date" autocomplete="off" aria-describedby="${esc(id)}-date-error">`
                    + `<span class="tbx-field-error" id="${esc(id)}-date-error" data-rq-log-error="date"></span></div>`)
                + `<div class="tbx-field"><label class="tbx-field-label" for="${esc(id)}-spent">${esc(text['Log.Spent'])}</label>`
                + `<input class="form-control" id="${esc(id)}-spent" data-rq-log-input="spent" autocomplete="off" maxlength="20" placeholder="${esc(text['Log.SpentExample'])}" value="${esc(row.spent)}" aria-describedby="${esc(id)}-spent-error">`
                + `<span class="tbx-field-error" id="${esc(id)}-spent-error" data-rq-log-error="spent"></span></div>`
                + `<div class="tbx-field"><label class="tbx-field-label" for="${esc(id)}-start">${esc(text['Log.Start'])}</label>`
                + `<input class="form-control" id="${esc(id)}-start" data-rq-log-input="start" autocomplete="off" maxlength="5" inputmode="numeric" placeholder="08:00" value="${esc(row.start)}" aria-describedby="${esc(id)}-start-error">`
                + `<span class="tbx-field-error" id="${esc(id)}-start-error" data-rq-log-error="start"></span></div>`
                + `<div class="tbx-field rq-log-comment"><div class="rq-new-label-row"><label class="tbx-field-label" for="${esc(id)}-comment">${esc(text['Log.Comment'])}${now.form.commentRequired ? '<span class="tbx-required" aria-hidden="true">*</span>' : ''}</label>`
                + `<button type="button" class="btn btn-link btn-sm" data-rq-log-title>${icon('copy')}${esc(text['Log.UseTitle'])}</button></div>`
                + `<textarea class="form-control" id="${esc(id)}-comment" data-rq-log-input="comment" rows="2" maxlength="${config.maxLogComment}"${now.form.commentRequired ? ' aria-required="true"' : ''} aria-describedby="${esc(id)}-comment-error">${esc(row.comment)}</textarea>`
                + `<span class="tbx-field-error" id="${esc(id)}-comment-error" data-rq-log-error="comment"></span></div>`
                + `<div class="rq-log-chips"><button type="button" class="tbx-chip" data-rq-log-fill="worked" title="${esc(text['Log.WorkedHint'])}" hidden></button>`
                + '<button type="button" class="tbx-chip" data-rq-log-fill="left" hidden></button><button type="button" class="tbx-chip" data-rq-log-fill="day" hidden></button></div>'
                + '</div></li>';
        }

        const boxOf = (row) => els.rows.querySelector(`[data-rq-log-key="${CSS.escape(row.issue.key)}"]`);
        const inputOf = (row, name) => boxOf(row)?.querySelector(`[data-rq-log-input="${name}"]`);
        const seconds = (row) => rules.secondsOf(row.spent, now.form.hoursPerDay) || 0;

        function setError(input, box, message) {
            if (box) box.textContent = message || '';
            if (message) input?.setAttribute('aria-invalid', 'true');
            else input?.removeAttribute('aria-invalid');
        }

        const setRowError = (row, name, message) => setError(inputOf(row, name), boxOf(row)?.querySelector(`[data-rq-log-error="${name}"]`), message);

        /** Items of plan() by their day: [[date, items]]. */
        function byDate(items) {
            const groups = new Map();
            items.forEach((item) => groups.set(item.date, (groups.get(item.date) || []).concat(item)));
            return Array.from(groups);
        }

        const sum = (list) => list.reduce((total, x) => total + x.seconds, 0);

        /** The rows to log, with their days and starts: the typed ones, and the free time of the day for the others. */
        function plan() {
            const items = unsettled().filter((row) => !logged(row)).map((row) => ({ row, date: dateOf(row), seconds: seconds(row), start: row.own ? rules.minuteOf(row.start) : null }));
            byDate(items).forEach(([date, own]) => {
                // A start that cannot be read is an error to show, never one to replace.
                const wanted = own.map((x) => (x.row.own && x.start === null ? { seconds: 0, start: null } : { seconds: x.seconds, start: x.start }));
                rules.placeLogs(wanted, now.days.get(date)?.logs, inputs.overtime.checked).forEach((start, i) => { own[i].start = start; });
            });
            return items;
        }

        /** About how long somebody worked on it that day and did not log yet: from its status changes, a hint only. */
        function workedOn(row) {
            const { form, today } = now;
            const day = dayOf(row);
            const moves = now.moves[row.issue.key];
            if (!moves || day?.status !== 'ready' || inputs.overtime.checked) return 0;
            const waiting = form.waitingStatuses.map((x) => x.toLowerCase());
            const isActive = (move) => {
                const { category } = mover.statusOf(move.toId);
                const known = category !== 'undefined' ? category : move.toId === row.issue.statusId ? row.issue.statusCategory : /in progress/i.test(move.to) ? 'indeterminate' : '';
                return known === 'indeterminate' && !waiting.includes(String(move.to).toLowerCase());
            };
            const { total, onDay } = rules.workedTime(moves, isActive, { date: day.date, minute: day.date === today ? minuteNow() : 1440 }, day.logs);
            const logs = row.time.mine.reduce((sum, x) => sum + x.seconds, 0);
            return Math.max(0, Math.floor(Math.min(onDay, total - logs) / 900) * 900);
        }

        /** Rows whose day is further back than WorklogPRO lets this account log on them. */
        function tooOld(items) {
            const age = (date) => Math.round((J.dates.parseIsoDate(now.today) - J.dates.parseIsoDate(date)) / 86400000);
            return items.filter(({ row, date }) => date && age(date) > (now.form.daysBack[row.issue.key] ?? Infinity));
        }

        /** The first day WorklogPRO takes a log of this row on. */
        function firstDay(row) {
            const first = J.dates.parseIsoDate(now.today);
            first.setDate(first.getDate() - now.form.daysBack[row.issue.key]);
            return J.dates.formatIsoDate(first);
        }

        const oldText = (row) => fmt(text['Log.TooOld'], number(now.form.daysBack[row.issue.key]), J.displayDate(firstDay(row)));

        // Under the narrow box of one row.
        const shortOld = (row) => fmt(text['Log.TooOldShort'], J.displayDate(firstDay(row)));

        /** Moves every row that is too far back to the first day that is still taken. */
        function clampDates() {
            const old = tooOld(plan());
            if (now.split) old.forEach(({ row }) => { row.date = firstDay(row); });
            else if (old.length) setDate(old.map(({ row }) => firstDay(row)).sort().pop());
            render();
            readDays();
        }

        /** The error under the date; '' while the rows with hours may be logged on it. */
        function limitError(items) {
            const old = tooOld(items);
            if (!old.length || (old.length < items.length && !old.some((x) => x.seconds))) return '';
            const strictest = old.reduce((a, b) => (now.form.daysBack[b.row.issue.key] < now.form.daysBack[a.row.issue.key] ? b : a));
            return oldText(strictest.row)
                + (old.length < items.length ? ' ' + fmt(text['Log.TooOldRows'], old.map(({ row }) => row.issue.key).join(', ')) : '');
        }

        /**
         * What is missing in a day, shared among its the rows nobody typed a time in (empty, or still the
         * suggested one): { missing, parts }. items: those of the day. No parts when they have exactly that already.
         */
        function shares(items) {
            const free = items.filter(({ row }) => row.auto || !row.spent.trim());
            const day = now.days.get(items[0]?.date);
            const missing = day?.workingDay ? now.form.hoursPerDay * 3600 - sum(day.logs.concat(items.filter((x) => !free.includes(x)))) : 0;
            if (free.length < 2 || missing < 900 || day.status !== 'ready' || inputs.overtime.checked) return { missing, parts: [] };
            const parts = rules.shareTime(missing, free.map(({ row }) => row.time.remainingSeconds || row.time.estimateSeconds));
            return { missing, parts: free.every((x, i) => x.seconds === parts[i]) ? [] : free.map(({ row }, i) => ({ row, seconds: parts[i] })) };
        }

        /** Everything that follows from what is typed, without drawing the inputs again. */
        function update() {
            if (now?.phase !== 'edit') return;
            const items = plan();
            const { form } = now;
            const groups = new Map(byDate(items));
            /** A day: what it holds already, what these rows add, and what a full one is. */
            const totals = (date) => {
                const day = now.days.get(date);
                return { day, before: sum(day?.logs || []), added: sum(groups.get(date) || []), target: day?.workingDay ? form.hoursPerDay * 3600 : 0 };
            };
            const steps = routes();

            items.forEach(({ row, date, seconds: own, start }) => {
                const { day, before, added, target } = totals(date);
                const input = inputOf(row, 'start');
                if (input && !row.own) input.value = row.start = start === null ? '' : rules.clockOf(start);
                const chip = (name, value) => {
                    const button = boxOf(row).querySelector(`[data-rq-log-fill="${name}"]`);
                    button.hidden = !(value >= 60) || value === own;
                    button.dataset.value = rules.writtenTime(value);
                    button.textContent = fmt(text['Log.Fill.' + name], button.dataset.value);
                };
                chip('worked', workedOn(row));
                chip('left', row.time.remainingSeconds <= 86400 ? row.time.remainingSeconds : 0);
                // What is missing in the day once the other rows are counted.
                chip('day', day?.status === 'ready' && !inputs.overtime.checked ? target - before - (added - own) : 0);
            });
            unsettled().forEach((row) => {
                const path = boxOf(row).querySelector('[data-rq-log-path]');
                const route = steps.get(row.issue.key);
                const several = now.rows.length > 1;
                path.closest('p').hidden = !now.target || row.move === 'ok';
                const box = boxOf(row).querySelector('[data-rq-log-keep]');
                box.hidden = box.disabled = !several || (!route && !row.keep);
                path.textContent = !now.target ? '' : row.keep ? fmt(text['Log.Kept'], row.issue.status) : route ? fmt(text['Log.Path'], [row.issue.status].concat(route.steps.map((s) => s.status)).join(' → '))
                    : choices() === null ? text['Move.LoadingSteps'] : text['Log.NoPath'];
            });

            els.day.innerHTML = dates().map((date) => {
                const { day, before, added, target } = totals(date);
                const { missing, parts: split } = shares(groups.get(date) || []);
                const label = J.displayDate(date);
                const line = !day || day.status === 'loading' ? fmt(text['Log.DayReading'], label)
                    : day.status === 'error' ? fmt(text['Log.DayFailed'], label)
                        : target ? fmt(text['Log.Day'], label, hours(before), hours(target), hours(before + added)) : fmt(text['Log.DayOff'], label, hours(before), hours(before + added));
                return `<div class="rq-log-day-line"><span>${esc(line)}</span>` + (target && day.status === 'ready' ? `<progress max="${target}" value="${Math.min(target, before + added)}" aria-hidden="true"></progress>` : '')
                + (split.length ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-rq-log-share="${date}">${esc(fmt(text['Log.Share'], hours(missing), number(split.filter((x) => x.seconds).length)))}</button>` : '') + '</div>';
            }).join('');
            const bare = items.filter(({ row, seconds: own }) => own && !row.comment.trim()).length;
            els.titles.hidden = bare < 2;
            els.titles.textContent = fmt(text['Log.UseTitles'], number(bare));

            const old = now.split ? '' : limitError(items);
            // Shown as soon as the day is picked; another error of the date stays until it is changed.
            if (old || now.old) setError(inputs.date, field('date-error'), old);
            now.old = Boolean(old);
            if (now.split) {
                const late = new Set(tooOld(items).filter((x) => x.seconds).map(({ row }) => row));
                items.forEach(({ row }) => {
                    if (late.has(row) || row.old) setRowError(row, 'date', late.has(row) ? shortOld(row) : '');
                    row.old = late.has(row);
                });
            }
            parentsBox.show(moving());
            drawResolution();
            warn(items, totals, steps);
            els.moveOnly.hidden = !now.target || now.rows.some(logged);
            els.ok.textContent = now.target ? fmt(text['Log.SubmitMove'], now.target) : text['Log.Submit'];
            els.ok.disabled = dates().some((date) => now.days.get(date)?.status === 'loading') || !now.checks.found || !parentsBox.ready() || Boolean(now.adding);
        }

        /** What a person should know before pressing the button; none of it stops them. */
        function warn(items, totals, steps) {
            const { form, today } = now;
            const overtime = inputs.overtime.checked;
            const filled = items.filter((x) => x.seconds);
            const keys = (list) => list.map((x) => x.row.issue.key).join(', ');
            const notes = (now.choice?.notes || []).slice();
            const old = tooOld(filled);
            byDate(items).filter(([date]) => date).forEach(([date, own]) => {
                const { day, before, added, target } = totals(date);
                const add = (note) => notes.push((now.split ? J.displayDate(date) + ': ' : '') + note);
                if (added && !overtime && target && before + added > target) add(fmt(text['Log.WarnOver'], hours(before + added), hours(target)) + (form.overtime ? ' ' + text['Log.WarnOverHint'] : ''));
                if (added && !overtime && day?.workingDay === false) add(text['Log.WarnDayOff'] + (form.overtime ? ' ' + text['Log.WarnOverHint'] : ''));
                const both = rules.overlapping(own, day?.logs, overtime).map((i) => own[i]);
                if (both.length) add(fmt(text['Log.WarnOverlap'], keys(both)));
                const later = date === today ? own.filter((x) => x.seconds && x.start !== null && x.start > minuteNow()) : [];
                if (later.length) add(fmt(text['Log.WarnLater'], keys(later)));
            });
            const past = filled.filter(({ row, seconds: own }) => row.time.estimateSeconds && row.time.spentSeconds + own > row.time.estimateSeconds);
            if (past.length) notes.push(fmt(text['Log.WarnEstimate'], keys(past)));
            const bare = items.filter((x) => !x.seconds);
            const idle = bare.filter((x) => steps.has(x.row.issue.key));
            if (filled.length && idle.length) notes.push(fmt(text['Log.WarnNoTime'], keys(idle)));
            (now.checks.found || new Map()).forEach((check) => { if (!check.ok) notes.push(check.key + ': ' + check.message); });
            (now.choice?.skipped || []).forEach(({ issue, reason }) => notes.push(fmt(text['Log.Skipped'], issue.key, text['Skip.' + reason])));
            els.warnings.innerHTML = notes.map((note) => `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(note)}</span></p>`).join('')
                + (old.length ? `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(fmt(text['Log.WarnOld'], number(old.length)))}</span>`
                    + `<button type="button" class="btn btn-outline-secondary btn-sm" data-rq-log-clamp>${esc(fmt(text['Log.Clamp'], J.displayDate(old.map(({ row }) => firstDay(row)).sort()[0])))}</button></p>` : '');
        }

        // -------------------------------------------------------------- checking and writing

        /** Marks what is wrong, or fixes what each row sends and returns true. */
        function prepare() {
            const items = plan();
            const steps = routes();
            const date = pickedDate();
            setError(inputs.date, field('date-error'), now.split ? '' : !date ? text['Create.DueWrong'] : date > now.today ? text['Log.DateLater'] : limitError(items));
            const old = new Set(tooOld(items).map(({ row }) => row));
            items.forEach(({ row, date: day, seconds: own, start }) => {
                if (now.split) setRowError(row, 'date', !own ? '' : !day ? text['Create.DueWrong'] : day > now.today ? text['Log.DateLater'] : old.has(row) ? shortOld(row) : '');
                setRowError(row, 'spent', rules.secondsOf(row.spent, now.form.hoursPerDay) === null ? text['Log.SpentWrong'] : '');
                setRowError(row, 'start', own && start === null ? text[row.own ? 'Log.StartWrong' : 'Log.DayFull'] : '');
                // WorklogPRO refuses a log without a text, and does not say that this is why.
                setRowError(row, 'comment', own && now.form.commentRequired && !row.comment.trim() ? text['Log.CommentNeeded'] : '');
            });
            // Only a change of status has its own button; a row whose log is there already may still have to move.
            if (!items.some((x) => x.seconds) && !now.rows.some((row) => logged(row) && !settled(row)) && items.length && !modal.querySelector('[aria-invalid="true"]')) setRowError(items[0].row, 'spent', text['Log.SpentNeeded']);
            setError(inputs.resolution.input, field('resolution-error'), drawResolution().required && !inputs.resolution.value ? text['Move.ResolutionNeeded'] : '');
            const wrong = modal.querySelector('[aria-invalid="true"]');
            if (wrong) {
                wrong.focus();
                return false;
            }
            items.forEach(({ row, date: day, seconds: own, start }) => {
                row.log = own ? 'wait' : 'none';
                row.sent = own ? {
                    key: row.issue.key, started: day + 'T' + rules.clockOf(start), seconds: own, comment: row.comment.trim(),
                    overtime: inputs.overtime.checked, remaining: inputs.remaining.value, known: row.time.mine.map((x) => x.id)
                } : null;
            });
            unsettled().forEach((row) => {
                row.tried = true;
                row.route = steps.get(row.issue.key) || null;
                row.move = row.route ? 'wait' : 'none';
                row.message = row.moveError = '';
            });
            return true;
        }

        async function send(row) {
            const checkOnly = row.log === 'unknown';
            row.log = 'running';
            row.message = '';
            const before = row.time.remainingSeconds;
            render();
            try {
                const result = await J.request(config.logUrl, Object.assign({ checkOnly }, row.sent), config);
                row.log = { created: 'created', found: 'created', failed: 'failed', missing: 'missing' }[result.outcome] || 'unknown';
                row.message = result.message || '';
                row.warning = result.warning || '';
                if (logged(row)) {
                    if (result.time) row.time = result.time;
                    Object.assign(row, { id: result.id, before, after: row.time.remainingSeconds });
                }
            } catch (error) {
                // Toolkit said no: nothing was sent to Jira. No answer at all: it may have been.
                row.log = error?.answered && !checkOnly ? 'failed' : 'unknown';
                row.message = error?.answered ? error.message : text['Log.NoAnswer'];
            }
        }

        async function move(row) {
            row.move = 'running';
            row.moveError = '';
            render();
            const result = await mover.write({ issue: row.issue, route: row.route, resolution: now.resolution });
            if (result.issue) row.issue = result.issue;
            row.move = result.ok ? 'ok' : 'failed';
            row.moveError = result.ok ? '' : result.message || '';
        }

        const finished = () => now.rows.every(settled) && parentsBox.settled();
        const timesOf = (keys) => new Map(now.rows.filter((row) => keys.includes(row.issue.key)).map((row) => [row.issue.key, row.time]));

        /** Goes on with what is not there yet, row by row; a row that fails does not stop the others. */
        async function run() {
            const current = now;
            current.phase = 'running';
            parentsBox.lock();
            render();
            const fresh = [];
            for (const row of current.rows.filter((x) => !settled(x))) {
                if (row.move === 'failed') {
                    // Some steps may have been taken: the rest is another route.
                    row.route = (mover.routesFor(row.issue) || []).find((x) => x.to.name === row.route.to.name) || row.route;
                }
                if (row.log !== 'none' && !logged(row)) {
                    await send(row);
                    if (logged(row)) fresh.push(row.issue.key);
                }
                if ((logged(row) || row.log === 'none') && row.route && row.move !== 'ok') await move(row);
            }
            // Their parents last, and only those whose subtasks here are all finished.
            await parentsBox.run(current.rows.filter((row) => row.route).map((row) => ({ issue: row.issue, ok: row.move === 'ok' })), current.resolution);
            current.phase = 'done';
            if (finished()) drafts.delete(current.id);
            if (fresh.length) {
                current.days.clear();
                onLogged(fresh, timesOf(fresh));
            }
            render();
            focus();
            const moved = current.rows.filter((row) => row.move === 'ok').map((row) => row.issue.key);
            if (!moved.length) return;
            current.parents = await parentsReady(moved).catch(() => []);
            if (now === current && current.phase === 'done' && current.parents.length) render();
        }

        /** Takes back the log of a row; its status stays, whatever the log had changed. */
        async function remove(row) {
            const current = now;
            row.ask = false;
            row.log = 'deleting';
            row.message = '';
            current.phase = 'running';
            render();
            let gone = false;
            try {
                const { key, started, seconds: spent, remaining } = row.sent;
                const result = await J.request(config.logDeleteUrl, { key, id: row.id, started, seconds: spent, remaining, before: row.before, after: row.after }, config);
                gone = result.outcome === 'deleted';
                row.message = result.message || '';
                if (gone && result.time) row.time = result.time;
            } catch (error) {
                // Trying again does no harm: a log that is gone already counts as deleted.
                row.message = error?.answered ? error.message : text['Log.DeleteNoAnswer'];
            }
            row.log = gone ? 'deleted' : 'created';
            if (gone) row.warning = '';
            current.phase = 'done';
            current.days.clear();
            if (gone) onLogged([row.issue.key], timesOf([row.issue.key]));
            render();
            focus();
        }

        // -------------------------------------------------------------- what comes next

        /** Logged subtasks with nothing left to do that were not moved: probably finished. */
        function finishChoice() {
            const rows = now.rows.filter((row) => logged(row) && row.move === 'none' && row.issue.statusCategory !== 'done' && row.time.estimateSeconds && !row.time.remainingSeconds);
            return rows.length ? (choicesFor(rows.map((row) => row.issue)) || []).find(rules.asksForLog) : null;
        }

        function nextHtml() {
            const finish = finishChoice();
            const line = (message, attribute, label) => `<p class="rq-log-next">${icon('info')}<span>${esc(message)}</span><button type="button" class="btn btn-outline-secondary btn-sm" ${attribute}>${esc(label)}</button></p>`;
            return (finish ? line(fmt(text['Log.NextFinish'], finish.rows.map((x) => x.issue.key).join(', ')), 'data-rq-log-finish', fmt(text['Log.NextMove'], finish.name)) : '')
                + now.parents.map((x, i) => line(fmt(text['Log.NextParent'], x.key), `data-rq-log-parent="${i}"`, fmt(text['Log.NextParentMove'], x.key, x.to))).join('');
        }

        /** The other dialog opens when this one is gone: two at once would share a backdrop. */
        function leaveFor(action) {
            modal.addEventListener('hidden.bs.modal', action, { once: true });
            window.bootstrap?.Modal.getInstance(modal)?.hide();
        }

        // -------------------------------------------------------------- drawing

        const ok = (message) => `<span class="wf-move-ok">${icon('check')}${esc(message)}</span>`;
        const bad = (message) => `<span class="wf-move-bad">${icon('triangle-alert')}${esc(message)}</span>`;
        const calm = (message) => `<span class="wf-muted">${esc(message)}</span>`;

        function resultHtml(row) {
            const marks = {
                none: '', deleting: calm(text['Log.Row.deleting']), deleted: calm(text['Log.Row.deleted']), wait: calm(text['Create.Row.wait']), running: calm(text['Log.Row.running']),
                created: ok(fmt(text['Log.Row.created'], hours(row.sent?.seconds || 0))), failed: bad(text['Log.Row.failed']), missing: bad(text['Log.Row.failed']),
                unknown: `<span class="rq-new-unknown">${icon('circle-alert')}${esc(text['Create.Row.unknown'])}</span>`
            };
            const blocked = row.log !== 'none' && row.log !== 'deleted' && !logged(row) && now.phase === 'done';
            const moved = !row.route ? '' : row.move === 'ok' ? ok(fmt(text['Log.Row.moved'], row.route.to.name))
                : row.move === 'failed' ? bad(fmt(text['Log.Row.notMoved'], row.route.to.name))
                    : calm(blocked ? fmt(text['Log.Row.notMovedYet'], row.route.to.name) : row.move === 'running' ? text['Log.Row.moving'] : '');
            return `<li><div class="rq-new-row">${keyLink(row.issue.key)}`
                + `<span class="rq-new-name">${esc(row.issue.summary)}</span>${now.split && row.sent ? `<span class="wf-muted">${esc(J.displayDate(row.sent.started.slice(0, 10)))}</span>` : ''}${pill(row.issue.status, row.issue.statusCategory)}${marks[row.log]}${moved}`
                + (logged(row) && now.phase === 'done' && !row.ask ? `<button type="button" class="btn btn-link btn-sm rq-log-delete" data-rq-log-delete="${esc(row.issue.key)}">${icon('trash-2')}${esc(text['Log.Delete'])}</button>` : '') + '</div>'
                + (row.ask ? `<div class="rq-log-ask" role="alert"><span>${esc(fmt(text['Log.DeleteAsk'], hours(row.sent.seconds), row.issue.key) + (row.move === 'ok' ? ' ' + text['Log.DeleteStatus'] : ''))}</span>`
                    + `<button type="button" class="btn btn-danger btn-sm" data-rq-log-delete-yes="${esc(row.issue.key)}">${esc(text['Log.Delete'])}</button>`
                    + `<button type="button" class="btn btn-outline-secondary btn-sm" data-rq-log-delete-no="${esc(row.issue.key)}">${esc(text['Log.DeleteNo'])}</button></div>` : '')
                + [row.message, row.moveError].filter(Boolean).map((x) => `<p class="wf-muted">${esc(x)}</p>`).join('')
                + (row.warning ? `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(row.warning)}</span></p>` : '') + '</li>';
        }

        function stateHtml() {
            if (now.phase === 'loading') return `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">${'<div class="wf-skeleton-row"><span class="tbx-skeleton"></span><span class="tbx-skeleton"></span></div>'.repeat(3)}</div>`;
            if (now.phase === 'error') return `<div class="tbx-error-state" role="alert">${icon('triangle-alert', 16)}<p class="mb-0">${esc(now.error)}</p></div>`;
            if (now.phase === 'edit') return '';
            const asked = now.rows.filter((row) => row.sent || row.route);
            const counted = asked.filter((row) => row.log !== 'deleted');
            const line = now.phase === 'running' ? text['Log.Working'] : counted.length ? fmt(text['Log.Summary'], number(counted.filter(settled).length), number(counted.length)) : '';
            return `<ul class="rq-new-rows">${asked.map(resultHtml).join('')}</ul><p class="wf-move-summary-line" role="status">${esc(line)}</p>${now.phase === 'done' ? nextHtml() : ''}`;
        }

        function render() {
            if (!now) return;
            const { phase, rows } = now;
            const running = phase === 'running';
            const all = rows.length > 0 && finished();
            const unknown = rows.some((row) => row.log === 'unknown');
            els.state.innerHTML = stateHtml();
            els.warnings.innerHTML = '';
            els.fields.hidden = phase !== 'edit';
            els.moveOnly.hidden = true;
            els.close.disabled = els.cancel.disabled = running;
            els.cancel.hidden = phase === 'done' && all;
            els.cancel.textContent = phase === 'done' || phase === 'error' ? text['Create.Close'] : text['Create.Cancel'];
            // An unknown one has to be looked for before anything in it can change.
            els.edit.hidden = phase !== 'done' || unknown || !rows.some((row) => ['failed', 'missing', 'deleted'].includes(row.log) || row.move === 'failed');
            els.ok.disabled = running || phase === 'loading';
            els.ok.textContent = running ? text['Log.Working'] : phase === 'error' ? text.Retry
                : phase === 'done' ? (all ? text['Create.Close'] : unknown ? text['Create.Check'] : text['Log.Again']) : text['Log.Submit'];
            if (phase !== 'edit') return;
            drawTargets();
            drawAdd();
            els.dateBox.hidden = now.split;
            els.splitBox.hidden = !now.split && rows.length < 2;
            mover.unwidget(els.rows);
            els.rows.classList.toggle('is-split', now.split);
            els.rows.innerHTML = unsettled().map(rowForm).join('');
            dressDates();
            update();
        }

        function focus() {
            if (!now || !modal.classList.contains('show')) return;
            if (now.phase === 'edit') {
                const first = els.rows.querySelector('[data-rq-log-input="spent"]');
                first?.focus();
                // Typing replaces the suggested time.
                first?.select();
            } else (els.ok.disabled ? els.cancel : els.ok).focus();
        }

        // -------------------------------------------------------------- events

        els.form.addEventListener('submit', (event) => {
            event.preventDefault();
            if (!now || els.ok.disabled) return;
            if (now.phase === 'error') read(now);
            else if (now.phase === 'done' && finished()) window.bootstrap?.Modal.getInstance(modal)?.hide();
            else if (now.phase === 'done' || prepare()) run();
        });

        els.edit.addEventListener('click', () => {
            now.rows.forEach((row) => {
                if (row.log === 'failed' || row.log === 'missing') row.log = 'wait';
                if (row.log === 'deleted') Object.assign(row, { log: 'none', sent: null, tried: false });
                row.ask = false;
            });
            now.phase = 'edit';
            render();
            focus();
            readDays();
            checkSteps();
        });

        els.moveOnly.addEventListener('click', () => {
            const { choice, target } = now;
            const found = target === choice?.name ? choice : (choices() || []).find((x) => x.name === target);
            const here = (issue) => now.rows.some((row) => row.issue.key === issue.key && !row.keep);
            const picked = found && Object.assign({}, found, { rows: found.rows.filter(({ issue }) => here(issue)) });
            if (picked?.rows.length) leaveFor(() => onMoveOnly(picked));
        });

        els.state.addEventListener('click', (event) => {
            if (now?.phase !== 'done') return;
            const button = event.target.closest('button');
            if (!button) return;
            const { rqLogDelete, rqLogDeleteYes, rqLogDeleteNo, rqLogParent } = button.dataset;
            const row = now.rows.find((x) => x.issue.key === (rqLogDelete || rqLogDeleteYes || rqLogDeleteNo));
            if (rqLogDeleteYes) {
                remove(row);
            } else if (row) {
                row.ask = Boolean(rqLogDelete);
                render();
                els.state.querySelector(`[data-rq-log-delete${row.ask ? '-no' : ''}="${CSS.escape(row.issue.key)}"]`)?.focus();
            } else if (button.hasAttribute('data-rq-log-finish')) {
                const choice = finishChoice();
                if (choice) leaveFor(() => onMoveOnly(choice));
            } else if (rqLogParent) {
                leaveFor(now.parents[Number(rqLogParent)].push);
            }
        });

        els.day.addEventListener('click', (event) => {
            const button = event.target.closest('[data-rq-log-share]');
            if (!button || now?.phase !== 'edit') return;
            const split = shares(plan().filter((x) => x.date === button.dataset.rqLogShare)).parts;
            split.forEach(({ row, seconds: own }) => {
                row.auto = false;
                inputOf(row, 'spent').value = row.spent = rules.writtenTime(own);
                setRowError(row, 'spent', '');
            });
            update();
            if (split.length) inputOf(split[0].row, 'spent').focus();
        });

        const rowAt = (target) => now?.rows.find((row) => row.issue.key === target.closest('[data-rq-log-key]')?.dataset.rqLogKey);

        els.rows.addEventListener('input', (event) => {
            const name = event.target.dataset.rqLogInput;
            const row = name && rowAt(event.target);
            // A day is taken when its picker says so, not while it is typed.
            if (!row || name === 'date') return;
            row[name] = event.target.value;
            if (name === 'spent') row.auto = false;
            // Emptied: the start is placed again.
            if (name === 'start') row.own = Boolean(row.start.trim());
            setRowError(row, name, '');
            // While the start is being typed it must not be filled in again.
            if (name !== 'start' || row.own) update();
        });
        els.rows.addEventListener('focusout', (event) => {
            if (event.target.dataset.rqLogInput === 'start') update();
        });
        els.rows.addEventListener('change', (event) => {
            const row = event.target.closest('[data-rq-log-keep]') && rowAt(event.target);
            if (!row) return;
            row.keep = !event.target.checked;
            checkSteps();
            update();
        });
        els.rows.addEventListener('click', (event) => {
            const row = rowAt(event.target);
            if (row && event.target.closest('[data-rq-log-remove]')) {
                now.rows = now.rows.filter((x) => x !== row);
                render();
                checkSteps();
                focus();
                return;
            }
            const chip = event.target.closest('[data-rq-log-fill]');
            const title = event.target.closest('[data-rq-log-title]');
            if (row && chip) {
                const input = inputOf(row, 'spent');
                input.value = row.spent = chip.dataset.value;
                row.auto = false;
                setRowError(row, 'spent', '');
                update();
                input.focus();
            } else if (row && title) {
                const input = inputOf(row, 'comment');
                input.value = row.comment = [row.comment.trim(), row.issue.summary].filter(Boolean).join('\n');
                setRowError(row, 'comment', '');
                input.focus();
            }
        });

        inputs.overtime.addEventListener('change', update);
        inputs.split.addEventListener('change', () => {
            now.split = inputs.split.checked;
            // Each row starts from the day they shared.
            if (now.split) now.rows.forEach((row) => { row.date = pickedDate() || now.today; });
            render();
            readDays();
            inputs.split.focus();
        });
        els.warnings.addEventListener('click', (event) => {
            if (event.target.closest('[data-rq-log-clamp]') && now?.phase === 'edit') clampDates();
        });
        els.titles.addEventListener('click', () => {
            plan().filter(({ row, seconds: own }) => own && !row.comment.trim()).forEach(({ row }) => {
                inputOf(row, 'comment').value = row.comment = row.issue.summary;
                setRowError(row, 'comment', '');
            });
            update();
            els.ok.focus();
        });
        inputs.date.addEventListener('input', () => setError(inputs.date, field('date-error'), ''));

        modal.addEventListener('shown.bs.modal', focus);
        modal.addEventListener('hide.bs.modal', (event) => {
            if (now?.phase !== 'running') return;
            // Leaving now would hide what became of the logs.
            event.preventDefault();
            notify(text['Log.Working'], 'info');
        });
        modal.addEventListener('hidden.bs.modal', () => {
            const current = now;
            if (!current) return;
            mover.unwidget(els.add);
            els.add.innerHTML = '';
            mover.unwidget(els.rows);
            els.rows.innerHTML = '';
            parentsBox.reset();
            if (current.phase === 'edit') {
                const left = typed();
                const same = JSON.stringify(left) === current.initial;
                if (!same && !current.rows.some((row) => row.sent)) drafts.set(current.id, left);
            }
            now = null;
            const lost = current.rows.filter((row) => row.log === 'unknown').map((row) => row.issue.key);
            if (lost.length) notify(fmt(text['Log.LeftUnknown'], lost.join(', ')), 'error');
        });

        return {
            open,
            /** The steps of an issue of an unknown workflow were read. */
            onLive(key) {
                if (!now || !now.rows.some((row) => row.issue.key === key)) return;
                if (now.phase === 'done') render();
                if (now.phase !== 'edit') return;
                drawTargets();
                checkSteps();
                update();
            }
        };
    }

    window.ToolboxJiraWorklog = { create };
})(window, document);
