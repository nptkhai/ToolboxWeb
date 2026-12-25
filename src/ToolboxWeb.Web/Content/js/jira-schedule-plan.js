// The two ways of planning on the Schedule screen and its settings
// (window.ToolboxJiraSchedulePlan, markup in Views/JiraSchedule/_PlanDialogs.cshtml).
//
// const planner = window.ToolboxJiraSchedulePlan.create(board);   // board: see jira-schedule.js
// planner.openAuto(); planner.openCompact(); planner.openSettings();
// planner.refresh();   // the board changed (a lock, a date): what the open panel says is worked out again
//
// Both plans are worked out while the choices change, so the panel says what will happen before the
// button is pressed. The button puts the plan into the draft as one step of undo; nothing goes to
// Jira here, and new subtasks are only made when the draft is saved.
(function (window, document) {
    'use strict';

    function create(board) {
        const J = window.ToolboxJira;
        const rules = window.ToolboxJiraScheduleRules;
        const requestRules = window.ToolboxJiraRequestRules;
        const $ = window.jQuery;
        const { text, mover, prefs, hours, number } = board;
        const esc = J.escapeHtml;
        const fmt = J.template;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const notify = (message, tone) => window.Toolbox?.notify?.(message, tone || 'info');
        const show = (id) => window.bootstrap?.Modal.getOrCreateInstance(document.getElementById(id)).show();
        const hide = (id) => window.bootstrap?.Modal.getInstance(document.getElementById(id))?.hide();
        const datePattern = window.Toolbox?.format?.datePattern || 'dd/MM/yyyy';

        function datePicker(input, change) {
            if ($?.fn?.kendoDatePicker) {
                const locale = window.Toolbox?.format?.locale;
                if (locale && window.kendo.cultures?.[locale]) window.kendo.culture(locale);
                const picker = $(input).kendoDatePicker({ format: datePattern, change }).data('kendoDatePicker');
                return { get: () => (input.value.trim() ? J.dates.formatIsoDate(picker.value()) || undefined : ''), set: (iso) => picker.value(J.dates.parseIsoDate(iso)) };
            }
            input.type = 'date';
            input.addEventListener('change', change);
            return { get: () => input.value, set: (iso) => { input.value = iso || ''; } };
        }

        const heldFor = (why) => board.tasks().filter((task) => task.held === why);
        /** The tasks a plan works with. Work that waits for its log stays out, unless the person says it was not done yet. */
        const tasksFor = (keep) => (keep ? board.tasks() : board.tasks().map((task) => (task.held === 'log' ? Object.assign({}, task, { held: '' }) : task)));

        /** The box that keeps it, on every time a dialog opens: the other way round must be meant. */
        function drawHeld(box, input) {
            const list = heldFor('log');
            box.hidden = !list.length;
            box.querySelector('label').textContent = fmt(text['Plan.KeepHeld'], number(list.length), hours(list.reduce((sum, task) => sum + task.need, 0)));
            return !list.length || input.checked;
        }

        /** What a plan did, as the banner above the board tells it. */
        function outcome(plan, patches, draftTasks) {
            const placed = Array.from(patches.values()).filter((x) => x.date).length;
            const past = draftTasks.filter((task) => patches.get(task.id)?.date && rules.pastParent(task)).length;
            const weeks = new Set(Array.from(patches.values()).filter((x) => x.date).map((x) => rules.monday(x.date)).filter((x) => x !== board.week())).size;
            return {
                message: placed ? fmt(text['Plan.Done'], number(placed)) : text['Plan.Nothing'],
                left: plan.left,
                notes: [
                    weeks && fmt(text['Plan.OtherWeeks'], number(weeks)),
                    plan.big.length && fmt(text['Plan.Big'], number(plan.big.length), hours(rules.hoursPerDay(prefs.settings))),
                    past && fmt(text['Plan.PastParent'], number(past))
                ].filter(Boolean)
            };
        }

        function commit(plan, patches) {
            const next = new Map(board.draft());
            patches.forEach((patch, id) => next.set(id, Object.assign({}, next.get(id), patch)));
            board.change(patches, outcome(plan, patches, board.tasksWith(next)));
        }

        // -------------------------------------------------------------- auto schedule

        const auto = (function () {
            const panel = document.getElementById('sch-auto');
            const find = (name) => panel.querySelector(`[data-sch-auto-${name}]`);
            const els = { form: find('form'), groups: find('groups'), extra: find('extra'), preview: find('preview'), ok: find('ok'), keep: document.getElementById('sch-auto-keep'), skip: document.getElementById('sch-auto-skip'), held: document.getElementById('sch-auto-held'), heldBox: find('held-box'), weeks: find('weeks'), error: find('error') };
            const inputs = { start: document.getElementById('sch-auto-start'), limit: document.getElementById('sch-auto-limit'), budget: document.getElementById('sch-auto-budget') };
            const start = datePicker(inputs.start, () => { drawAll(); update(); });
            // id → { on, value }: work without an estimate, and parents without a subtask, to plan too
            let extra = new Map();
            let weeks = 1;
            let plan = null;
            let timer = 0;
            const api = () => window.bootstrap?.Offcanvas.getOrCreateInstance(panel);

            /** Work of earlier weeks, while it is left out, and work that waits for its log: neither planned nor offered. */
            const skips = (task) => task.held === 'status' || (task.held && els.held.checked) || (els.skip.checked && rules.ofEarlierWeek(task, start.get() || board.today()));
            const candidates = () => board.tasks().filter((task) => task.open && !task.virtual);
            const missing = () => board.tasks().filter((task) => !skips(task) && task.open && !task.waiting && !task.locked && !task.estimated && !(task.virtual && task.date));

            function open() {
                const today = board.today();
                const { settings } = prefs;
                start.set(today);
                inputs.limit.value = rules.hoursPerDay(settings);
                inputs.budget.value = settings.weekHours;
                weeks = settings.weeks;
                els.keep.checked = prefs.keepDated;
                els.skip.checked = prefs.skipEarlier;
                els.held.checked = true;
                extra = new Map();
                drawAll();
                update();
                api()?.show();
            }

            let listed = '';   // the ids drawExtra drew last

            function drawAll() {
                drawGroups();
                drawExtra();
            }

            /** What is asked for now: a row that is not shown (any more) counts for nothing. */
            const asked = () => { const shown = new Set(missing().map((task) => task.id)); return Array.from(extra).filter(([id, own]) => own.on && shown.has(id)); };

            function refresh() {
                if (!panel.classList.contains('show') || panel.classList.contains('hiding')) return;
                if (missing().map((task) => task.id).join(' ') !== listed) drawExtra();
                update();
            }

            // ---- the priority groups

            /** all: also the work that is left out now, to keep what was picked of it. */
            function listOf(group, whole) {
                const open = candidates().filter((task) => task.todo && (whole || !skips(task)));
                if (group.id === 'codes') {
                    const all = open.filter((task) => !task.locked && !task.waiting);
                    return { picked: group.keys.map((key) => all.find((x) => x.id === key)).filter(Boolean).map((x) => ({ value: x.id, name: x.key, title: x.title, issue: true })), all: all.map((x) => ({ value: x.id, text: `${x.key} · ${x.title}` })) };
                }
                const counts = new Map();
                open.forEach((task) => counts.set(task.project, (counts.get(task.project) || 0) + 1));
                const name = (key) => { const long = board.projectName(key); return long && long !== key ? `${key} · ${long}` : key; };
                return {
                    picked: group.keys.filter((key) => counts.has(key)).map((key) => ({ value: key, name: name(key), title: fmt(text['Auto.ProjectCount'], number(counts.get(key))) })),
                    all: Array.from(counts.keys()).sort().map((key) => ({ value: key, text: `${name(key)} (${number(counts.get(key))})` }))
                };
            }

            function drawGroups() {
                mover.unwidget(els.groups);
                const last = prefs.order.length - 2;
                els.groups.innerHTML = prefs.order.map((group, i) => {
                    const { id, on } = group;
                    const label = text['Auto.Group.' + id];
                    let body = '';
                    if (id === 'late') {
                        body = rules.LATE_KINDS.map((kind) => `<div class="form-check"><input class="form-check-input" type="checkbox" id="sch-late-${kind}" data-sch-late-kind="${kind}"${group.keys.includes(kind) ? ' checked' : ''}${on ? '' : ' disabled'}><label class="form-check-label" for="sch-late-${kind}">${esc(fmt(text['Auto.Late.' + kind], number(prefs.settings.lateDays)))}</label></div>`).join('');
                    } else if (id !== 'rest' && on) {
                        const { picked, all } = listOf(group);
                        const rest = all.filter((x) => !picked.some((y) => y.value === x.value));
                        body = (picked.length ? `<ol class="sch-picked">${picked.map((x, at) => `<li><span class="sch-picked-no">${at + 1}</span><span class="sch-picked-name">${x.issue ? J.keyLink(x.name, board.config.browseBase, board.text.OpenInJira) : `<strong>${esc(x.name)}</strong>`} ${esc(x.title)}</span>`
                                + `<button type="button" class="wf-icon-link" data-sch-pick-up="${id}:${at}"${at ? '' : ' disabled'} aria-label="${esc(fmt(text['Auto.Up'], x.name))}">${icon('chevron-up')}</button>`
                                + `<button type="button" class="wf-icon-link" data-sch-pick-remove="${id}:${at}" aria-label="${esc(fmt(text['Auto.Remove'], x.name))}">${icon('x')}</button></li>`).join('')}</ol>` : '')
                            + (rest.length ? `<label class="visually-hidden" for="sch-pick-${id}">${esc(text['Auto.Add.' + id])}</label><select class="form-select form-select-sm" id="sch-pick-${id}" data-sch-pick-add="${id}"><option value=""></option>${rest.map((x) => `<option value="${esc(x.value)}">${esc(x.text)}</option>`).join('')}</select>`
                                : picked.length ? '' : `<p class="wf-muted">${esc(text['Auto.NoneToPick'])}</p>`);
                    }
                    return `<li class="sch-rule${on ? '' : ' is-off'}"><div class="sch-rule-head"><span class="sch-rule-no">${i + 1}</span>`
                        + (id === 'rest' ? `<span class="sch-rule-name">${esc(label)}</span><span class="tbx-pill is-neutral">${esc(text['Auto.Last'])}</span>`
                            : `<div class="form-check"><input class="form-check-input" type="checkbox" id="sch-rule-${id}" data-sch-rule="${id}"${on ? ' checked' : ''}><label class="form-check-label sch-rule-name" for="sch-rule-${id}">${esc(label)}</label></div>`
                                + `<button type="button" class="wf-icon-link" data-sch-rule-move="${id}:-1"${i ? '' : ' disabled'} aria-label="${esc(fmt(text['Auto.Up'], label))}" title="${esc(fmt(text['Auto.Up'], label))}">${icon('arrow-up')}</button>`
                                + `<button type="button" class="wf-icon-link" data-sch-rule-move="${id}:1"${i < last ? '' : ' disabled'} aria-label="${esc(fmt(text['Auto.Down'], label))}" title="${esc(fmt(text['Auto.Down'], label))}">${icon('arrow-down')}</button>`)
                        + `</div>${body ? `<div class="sch-rule-body">${body}</div>` : ''}</li>`;
                }).join('');
                els.groups.querySelectorAll('[data-sch-pick-add]').forEach((select) => {
                    const id = select.dataset.schPickAdd;
                    const items = Array.from(select.options).slice(1).map((o) => ({ text: o.text, value: o.value }));
                    mover.combo(select, items, text['Auto.Add.' + id], (value) => {
                        if (!value) return;
                        groupOf(id).keys.push(value);
                        // Drawn again after Kendo has finished its own change.
                        window.setTimeout(() => {
                            changed();
                            const next = document.getElementById('sch-pick-' + id);
                            (($ && next ? $(next).data('kendoComboBox')?.input?.[0] : null) || next)?.focus();
                        }, 0);
                    });
                });
            }

            const groupOf = (id) => prefs.order.find((x) => x.id === id);

            function changed() {
                board.savePrefs();
                drawGroups();
                update();
            }

            // ---- work to complete first

            function drawExtra() {
                const list = missing();
                listed = list.map((task) => task.id).join(' ');
                list.filter((task) => !extra.has(task.id)).forEach((task) => extra.set(task.id, { on: !task.virtual, value: rules.writtenHours(prefs.settings.estimate) }));
                const row = (task) => {
                    const own = extra.get(task.id);
                    const id = 'sch-extra-' + task.key;
                    return `<li><input class="form-check-input" type="checkbox" id="${esc(id)}" data-sch-extra="${esc(task.id)}"${own.on ? ' checked' : ''}>`
                        + `<label for="${esc(id)}">${J.keyLink(task.key, board.config.browseBase, board.text.OpenInJira)} ${esc(task.title)}</label>`
                        + `<input class="form-control form-control-sm" type="text" data-sch-extra-value="${esc(task.id)}" value="${esc(own.value)}" aria-label="${esc(fmt(text['Auto.EstimateOf'], task.key))}" autocomplete="off"></li>`;
                };
                els.extra.hidden = !list.length;
                els.extra.innerHTML = [['noestimate', list.filter((x) => !x.virtual)], ['nosubtask', list.filter((x) => x.virtual)]].filter(([, all]) => all.length).map(([kind, all]) => {
                    const on = all.filter((x) => extra.get(x.id).on).length;
                    return `<section class="sch-extra"><div class="sch-extra-head"><input class="form-check-input" type="checkbox" id="sch-extra-all-${kind}" data-sch-extra-all="${kind}"${on === all.length ? ' checked' : ''}><label for="sch-extra-all-${kind}">${esc(fmt(text['Auto.Extra.' + kind], number(all.length)))}</label></div>`
                        + `<p class="wf-muted">${esc(text['Auto.ExtraHint.' + kind])}</p><ul>${all.map(row).join('')}</ul></section>`;
                }).join('');
                syncAll();
            }

            const estimateOf = (value) => {
                const seconds = requestRules.secondsOf(value, 8);
                return seconds ? seconds / 3600 : null;
            };

            function syncAll() {
                els.extra.querySelectorAll('[data-sch-extra-all]').forEach((all) => {
                    const boxes = Array.from(all.closest('.sch-extra').querySelectorAll('[data-sch-extra]'));
                    const on = boxes.filter((x) => x.checked).length;
                    all.checked = on === boxes.length;
                    all.indeterminate = on > 0 && on < boxes.length;
                });
                els.extra.querySelectorAll('[data-sch-extra-value]').forEach((box) => {
                    const own = extra.get(box.dataset.schExtraValue);
                    box.disabled = !own.on;
                    if (own.on && !estimateOf(own.value)) box.setAttribute('aria-invalid', 'true');
                    else box.removeAttribute('aria-invalid');
                });
            }

            // ---- the plan

            function options() {
                const limit = Number(inputs.limit.value);
                const weekHours = Number(inputs.budget.value);
                const from = start.get();
                const today = board.today();
                const error = !from ? text['Auto.StartWrong'] : from < today ? text['Auto.StartPast'] : rules.daysBetween(today, from) > 60 ? text['Auto.StartFar']
                    : !(limit >= 0.5 && limit <= 24) ? text['Auto.LimitWrong'] : !(weekHours >= 1 && weekHours <= 100) ? text['Auto.BudgetWrong']
                        : asked().some(([, x]) => !estimateOf(x.value)) ? text['Auto.EstimateWrong'] : '';
                return { error, settings: prefs.settings, today, minute: board.minute(), order: prefs.order, start: from, weeks, limit, weekHours, keepDated: els.keep.checked, skipEarlier: els.skip.checked, past: board.context().past };
            }

            function work() {
                plan = null;
                const with_ = options();
                els.error.textContent = with_.error;
                els.ok.disabled = Boolean(with_.error);
                els.preview.hidden = Boolean(with_.error);
                if (with_.error) return;
                const wanted = new Map(asked());
                const keep = drawHeld(els.heldBox, els.held);
                const waiting = keep ? heldFor('log').length : 0;
                const logged = heldFor('status').length;
                const tasks = tasksFor(keep).map((task) => {
                    const own = wanted.get(task.id);
                    const estimate = own ? estimateOf(own.value) : null;
                    return estimate ? Object.assign({}, task, { estimate, estimated: true, need: Math.max(0, estimate - task.logged), load: Math.max(0, estimate - task.logged) }) : task;
                });
                plan = rules.autoPlan(tasks, with_);
                // A parent nobody asked to plan is not work that was left out.
                plan.left = plan.left.filter((x) => x.reason !== 'nosubtask');
                const full = plan.left.filter((x) => x.reason === 'full').length;
                const made = Array.from(plan.moves.keys()).filter((id) => tasks.find((x) => x.id === id).virtual).length;
                els.preview.innerHTML = `<p><strong>${esc(plan.moves.size ? fmt(text['Auto.Preview'], number(plan.moves.size)) : text['Plan.Nothing'])}</strong></p>`
                    + (made ? `<p>${esc(fmt(text['Auto.PreviewMade'], number(made)))}</p>` : '')
                    + (full ? `<p class="wf-move-warn">${icon('triangle-alert')}<span>${esc(fmt(text['Auto.PreviewFull'], number(full), number(weeks)))}</span></p>` : '')
                    + (plan.skipped.length ? `<p class="wf-muted">${esc(fmt(text['Auto.PreviewSkipped'], number(plan.skipped.length)))}</p>` : '')
                    + (waiting ? `<p class="wf-muted">${esc(fmt(text['Auto.PreviewHeld'], number(waiting)))}</p>` : '')
                    + (logged ? `<p class="wf-muted">${esc(fmt(text['Auto.PreviewLogged'], number(logged)))}</p>` : '');
                els.ok.disabled = !plan.moves.size && !wanted.size;
            }

            function update() {
                els.weeks.querySelectorAll('[data-sch-weeks-value]').forEach((button) => button.setAttribute('aria-pressed', String(Number(button.dataset.schWeeksValue) === weeks)));
                window.clearTimeout(timer);
                timer = window.setTimeout(work, 60);
            }

            els.form.addEventListener('submit', (event) => {
                event.preventDefault();
                window.clearTimeout(timer);
                work();
                if (!plan || els.ok.disabled) return;
                const patches = new Map();
                plan.moves.forEach((date, id) => patches.set(id, { date }));
                asked().forEach(([id, own]) => {
                    const task = board.tasks().find((x) => x.id === id);
                    // A parent that found no day is not planned; an estimate is worth keeping anyway.
                    if (task && (!task.virtual || patches.has(id))) patches.set(id, Object.assign({}, patches.get(id), { estimate: estimateOf(own.value) }));
                });
                api()?.hide();
                commit(plan, patches);
            });

            els.groups.addEventListener('change', (event) => {
                const rule = event.target.dataset.schRule;
                const kind = event.target.dataset.schLateKind;
                if (rule) groupOf(rule).on = event.target.checked;
                else if (kind) {
                    const group = groupOf('late');
                    group.keys = rules.LATE_KINDS.filter((x) => (x === kind ? event.target.checked : group.keys.includes(x)));
                } else return;
                const { id } = event.target;
                changed();
                document.getElementById(id)?.focus();
            });
            els.groups.addEventListener('click', (event) => {
                const button = event.target.closest('button');
                if (!button) return;
                const { schRuleMove, schPickUp, schPickRemove } = button.dataset;
                if (schRuleMove) {
                    const [id, by] = schRuleMove.split(':');
                    const at = prefs.order.findIndex((x) => x.id === id);
                    const to = at + Number(by);
                    [prefs.order[at], prefs.order[to]] = [prefs.order[to], prefs.order[at]];
                    changed();
                    (els.groups.querySelector(`[data-sch-rule-move="${id}:${by}"]:not(:disabled)`) || els.groups.querySelector(`[data-sch-rule="${id}"]`))?.focus();
                } else if (schPickUp || schPickRemove) {
                    const [id, at] = (schPickUp || schPickRemove).split(':');
                    // What is shown can be fewer than what is kept: finished work stays out of sight.
                    const keys = listOf(groupOf(id)).picked.map((x) => x.value);
                    const hidden = listOf(groupOf(id), true).picked.map((x) => x.value).filter((x) => !keys.includes(x));
                    if (schPickRemove) keys.splice(Number(at), 1);
                    else [keys[at - 1], keys[at]] = [keys[at], keys[at - 1]];
                    groupOf(id).keys = keys.concat(hidden);
                    changed();
                    els.groups.querySelector(`[data-sch-pick-remove^="${id}:"]`)?.focus();
                }
            });
            els.extra.addEventListener('change', (event) => {
                const { schExtra, schExtraAll } = event.target.dataset;
                if (schExtra) extra.get(schExtra).on = event.target.checked;
                else if (schExtraAll) event.target.closest('.sch-extra').querySelectorAll('[data-sch-extra]').forEach((box) => { box.checked = extra.get(box.dataset.schExtra).on = event.target.checked; });
                else return;
                syncAll();
                update();
            });
            els.extra.addEventListener('input', (event) => {
                const id = event.target.dataset.schExtraValue;
                if (!id) return;
                extra.get(id).value = event.target.value;
                syncAll();
                update();
            });
            els.weeks.addEventListener('click', (event) => {
                const button = event.target.closest('[data-sch-weeks-value]');
                if (!button) return;
                weeks = Number(button.dataset.schWeeksValue);
                update();
            });
            [inputs.limit, inputs.budget].forEach((input) => input.addEventListener('input', update));
            els.keep.addEventListener('change', () => {
                prefs.keepDated = els.keep.checked;
                board.savePrefs();
                update();
            });
            els.held.addEventListener('change', () => {
                drawAll();
                update();
            });
            els.skip.addEventListener('change', () => {
                prefs.skipEarlier = els.skip.checked;
                board.savePrefs();
                drawAll();
                update();
            });
            return { open, refresh };
        })();

        // -------------------------------------------------------------- make room again

        const compact = (function () {
            const modal = document.getElementById('sch-compact-modal');
            const lateBox = modal.querySelector('[data-sch-compact-late-box]');
            const late = document.getElementById('sch-compact-late');
            const heldBox = modal.querySelector('[data-sch-compact-held-box]');
            const keepHeld = document.getElementById('sch-compact-held');
            const ok = modal.querySelector('[data-sch-compact-ok]');
            const plans = {};

            const options = (mode) => ({ settings: prefs.settings, today: board.today(), minute: board.minute(), mode, withLate: !lateBox.hidden && late.checked, past: board.context().past });

            function update() {
                const tasks = tasksFor(drawHeld(heldBox, keepHeld));
                const count = tasks.filter((task) => board.isLate(task) && rules.movable(task)).length;
                lateBox.hidden = !count;
                lateBox.querySelector('label').textContent = fmt(text['Compact.WithLate'], number(count));
                ['all', 'over'].forEach((mode) => {
                    const plan = plans[mode] = rules.compactPlan(tasks, options(mode));
                    const count = plan.moves.size;
                    modal.querySelector(`[data-sch-compact-count="${mode}"]`).textContent = (count ? fmt(text['Compact.Count'], number(count)) : text['Compact.None'])
                        + (plan.left.length ? ' ' + fmt(text['Compact.Left'], number(plan.left.length)) : '');
                    modal.querySelector(`[data-sch-compact-option="${mode}"]`).classList.toggle('is-picked', prefs.compact === mode);
                    document.getElementById('sch-compact-' + mode).checked = prefs.compact === mode;
                });
                ok.disabled = !plans[prefs.compact].moves.size;
            }

            modal.addEventListener('change', (event) => {
                if (event.target.name === 'sch-compact') prefs.compact = event.target.value;
                else if (event.target === late) prefs.withLate = late.checked;
                board.savePrefs();
                update();
            });
            modal.querySelector('form').addEventListener('submit', (event) => {
                event.preventDefault();
                const plan = plans[prefs.compact];
                if (ok.disabled) return;
                hide('sch-compact-modal');
                commit(plan, new Map(Array.from(plan.moves, ([id, date]) => [id, { date }])));
            });
            modal.addEventListener('shown.bs.modal', () => document.getElementById('sch-compact-' + prefs.compact).focus());

            return {
                open() {
                    late.checked = prefs.withLate;
                    keepHeld.checked = true;
                    update();
                    show('sch-compact-modal');
                }
            };
        })();

        // -------------------------------------------------------------- settings

        const settings = (function () {
            const modal = document.getElementById('sch-settings-modal');
            const find = (name) => modal.querySelector(`[data-sch-set-${name}]`);
            const field = (name) => document.getElementById('sch-set-' + name);
            const TIMES = ['morning-from', 'morning-to', 'afternoon-from', 'afternoon-to'];
            const off = datePicker(field('off'), () => { field('off-error').textContent = ''; });
            let draft = null;

            const clock = (minute) => requestRules.clockOf(minute);

            function read() {
                const [a, b, c, d] = TIMES.map((name) => requestRules.minuteOf(field(name).value));
                draft.times = [a, b, c, d];
                draft.error = [a, b, c, d].some((x) => x === null) ? text['Set.TimeWrong'] : a > b || c > d ? text['Set.TimeOrder'] : b > c ? text['Set.TimeOverlap'] : b - a + d - c < 30 ? text['Set.TimeNone'] : '';
                draft.hours = draft.error ? 0 : rules.round((b - a + d - c) / 60);
            }

            function draw() {
                read();
                const [a, b, c, d] = draft.times;
                field('time-error').textContent = draft.error;
                find('hours').textContent = draft.error ? '–' : fmt(text['Set.PerDay'], hours(draft.hours));
                find('timeline').innerHTML = draft.error ? '' : [[b - a, text['Set.Shift.morning'], `${clock(a)}–${clock(b)}`, ''], [c - b, text['Set.Break'], '', 'is-break'], [d - c, text['Set.Shift.afternoon'], `${clock(c)}–${clock(d)}`, '']]
                    .filter(([size]) => size > 0).map(([size, name, range, kind]) => `<span class="${kind}" style="flex-grow:${size}"><strong>${esc(name)}</strong>${range ? ` ${range}` : ''}</span>`).join('');
                find('days').querySelectorAll('[data-sch-set-day]').forEach((button) => button.setAttribute('aria-pressed', String(draft.days.includes(Number(button.dataset.schSetDay)))));
                const suggested = rules.round(draft.days.length * draft.hours);
                if (!draft.ownBudget && !draft.error) field('budget').value = suggested;
                find('budget-hint').textContent = draft.error ? '' : fmt(text['Set.Suggest'], number(draft.days.length), hours(draft.hours), hours(suggested));
                find('weeks').querySelectorAll('[data-sch-set-week]').forEach((button) => button.setAttribute('aria-pressed', String(Number(button.dataset.schSetWeek) === draft.weeks)));
                const today = board.today();
                const coming = draft.off.filter((iso) => iso >= rules.addDays(today, -60));
                find('off-list').innerHTML = coming.length ? coming.map((iso) => `<li class="tbx-chip"><span>${esc(`${board.shortDay(iso)} ${J.displayDate(iso)}`)}</span><button type="button" class="wf-icon-link" data-sch-off-remove="${iso}" aria-label="${esc(fmt(text['Set.OffRemove'], J.displayDate(iso)))}">${icon('x', 12)}</button></li>`).join('') : `<li class="wf-muted">${esc(text['Set.OffNone'])}</li>`;
            }

            function addOff() {
                const iso = off.get();
                if (!iso) {
                    field('off-error').textContent = text['Edit.DateWrong'];
                    return;
                }
                draft.off = Array.from(new Set(draft.off.concat(iso))).sort();
                off.set('');
                draw();
            }

            modal.addEventListener('input', (event) => {
                if (event.target === field('budget')) draft.ownBudget = true;
                if (TIMES.includes(event.target.id.replace('sch-set-', ''))) draw();
            });
            // "8h30" or "0830" reads as well; it is shown the usual way once the box is left.
            modal.addEventListener('change', (event) => {
                if (!TIMES.includes(event.target.id.replace('sch-set-', ''))) return;
                const minute = requestRules.minuteOf(event.target.value);
                if (minute !== null) event.target.value = clock(minute);
            });
            modal.addEventListener('click', (event) => {
                const button = event.target.closest('button');
                if (!button) return;
                const { schSetDay, schSetWeek, schOffRemove } = button.dataset;
                if (schSetDay) {
                    const day = Number(schSetDay);
                    const next = draft.days.includes(day) ? draft.days.filter((x) => x !== day) : draft.days.concat(day);
                    if (!next.length) {
                        notify(text['Set.OneDay']);
                        return;
                    }
                    draft.days = next;
                } else if (schSetWeek) draft.weeks = Number(schSetWeek);
                else if (schOffRemove) draft.off = draft.off.filter((x) => x !== schOffRemove);
                else if (button.hasAttribute('data-sch-set-off-add')) return void addOff();
                else return;
                draw();
            });
            modal.querySelector('form').addEventListener('submit', (event) => {
                event.preventDefault();
                // Enter in the date box adds the day instead of closing the dialog.
                if (document.activeElement === field('off') && field('off').value.trim()) return void addOff();
                draw();
                const wrong = (name, bad, message) => {
                    field(name + '-error').textContent = bad ? message : '';
                    return bad ? field(name) : null;
                };
                const estimate = requestRules.secondsOf(field('estimate').value, 8);
                const bad = (draft.error ? field('morning-from') : null)
                    || wrong('budget', !(Number(field('budget').value) >= 1 && Number(field('budget').value) <= 100), text['Auto.BudgetWrong'])
                    || wrong('late', !(Number(field('late').value) >= 1 && Number(field('late').value) <= 365), text['Set.LateWrong'])
                    || wrong('estimate', !(estimate >= 900), text['Edit.EstimateWrong']);
                if (bad) {
                    bad.focus();
                    return;
                }
                const [a, b, c, d] = draft.times;
                prefs.settings = rules.normalise({
                    morning: [a, b], afternoon: [c, d], days: draft.days, off: draft.off, weekHours: Number(field('budget').value), weeks: draft.weeks,
                    lateDays: Number(field('late').value), estimate: estimate / 3600
                }, board.today());
                board.savePrefs();
                hide('sch-settings-modal');
                board.render();
                notify(text['Set.Saved'], 'success');
            });

            return {
                open() {
                    const { settings: now } = prefs;
                    [now.morning[0], now.morning[1], now.afternoon[0], now.afternoon[1]].forEach((minute, i) => { field(TIMES[i]).value = clock(minute); });
                    draft = { days: now.days.slice(), off: now.off.slice(), weeks: now.weeks, times: [], hours: 0, error: '', ownBudget: now.weekHours !== rules.round(now.days.length * rules.hoursPerDay(now)) };
                    field('budget').value = now.weekHours;
                    field('late').value = now.lateDays;
                    field('estimate').value = rules.writtenHours(now.estimate);
                    ['budget', 'late', 'estimate', 'off'].forEach((name) => { field(name + '-error').textContent = ''; });
                    off.set('');
                    draw();
                    show('sch-settings-modal');
                }
            };
        })();

        return { openAuto: auto.open, openCompact: compact.open, openSettings: settings.open, refresh: auto.refresh };
    }

    window.ToolboxJiraSchedulePlan = { create };
})(window, document);
