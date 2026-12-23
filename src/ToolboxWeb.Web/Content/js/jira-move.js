// Status changes on the Jira screens (window.ToolboxJiraMove): where an issue can go, the pickers,
// the right-click menu and the one dialog every change is confirmed in. Used by the Workflow and
// Requests screens with Views/Shared/_JiraMoveDialog.cshtml, which holds the markup and the texts.
//
// const mover = window.ToolboxJiraMove.create({
//   onDone(results),   // after writing: one result per issue, with the issue as Jira has it now
//   onLive(key)        // the steps Jira offers for an issue of an unknown workflow were read
// });
// mover.start({ rows: [{ issue, route }], skipped, notes }) asks first, then writes.
// Finishing subtasks also offers their parents (parentsPanel): nothing moves unless a status is picked.
// Every row has its own route, so issues in different statuses can move together. The server
// (Services/JiraTransitionService.cs) matches each step again with what Jira offers.
(function (window, document) {
    'use strict';

    const MAX_STEPS = 4;
    const TONES = { new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' };

    function create(options) {
        const J = window.ToolboxJira;
        const catalog = window.ToolboxJiraCatalog;
        const $ = window.jQuery;
        const config = J.parseJsonScript('jira-move-config') || {};
        const text = config.text || {};
        const els = {
            menu: document.querySelector('[data-wf-menu]'),
            modal: document.getElementById('wf-move-modal'),
            form: document.querySelector('[data-wf-move-form]'),
            body: document.querySelector('[data-wf-move-body]'),
            parents: document.querySelector('[data-wf-move-parents]'),
            ok: document.querySelector('[data-wf-move-ok]')
        };

        // Dialogs paint under the backdrop inside .app-shell: move this one to <body> (as list-page.js does).
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(els.modal);
        document.body.appendChild(host);

        const esc = J.escapeHtml;
        const fmt = J.template;
        const request = (url, body) => J.request(url, body, config);
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
        const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
        const notify = (message, type) => window.Toolbox?.notify?.(message, type);
        const toneOf = (category) => TONES[category] || 'is-neutral';
        const pill = (name, category) => `<span class="tbx-pill ${toneOf(category)}">${esc(name)}</span>`;
        const keyLink = (key) => J.keyLink(key, config.browseBase, text.OpenInJira);

        // -------------------------------------------------------------- where an issue can go

        const live = new Map();   // issue key → steps Jira offers now (issues whose workflow is not known)
        const panels = [];        // the parentsPanel of each dialog

        function statusOf(id) {
            const data = catalog.data(catalog.state, 'workflows');
            return (data?.statuses || []).find((s) => s.id === id) || { id: id, name: id, category: 'undefined' };
        }

        // The workflow an issue follows. A project missing from the catalog (the account does not
        // administer it) gets the workflow its shared scheme gives ("inferred"), but only while the
        // issue's status is one of that workflow's: otherwise the project uses another scheme.
        function workflowOf(issue) {
            const match = catalog.workflowFor(issue.project, issue.issueTypeId || issue.issueType) || { workflow: null, scheme: null, source: 'unknown' };
            if (match.workflow && match.source === 'inferred' && !statusIn(match.workflow, issue)) {
                return { workflow: null, scheme: null, source: 'unknown' };
            }
            return match;
        }

        /**
         * The id the issue's status has in a workflow: its own id, or the workflow's status with the
         * same name (Jira can hold two statuses of one name); null when the workflow has neither.
         */
        function statusIn(workflow, issue) {
            if (!workflow) return null;
            if (workflow.statuses.includes(issue.statusId)) return issue.statusId;
            const name = String(issue.status || '').trim().toLowerCase();
            return workflow.statuses.find((id) => String(statusOf(id).name || '').trim().toLowerCase() === name) || null;
        }

        /** The issue's status as its workflow knows it (columns, steps); Jira's own id otherwise. */
        function wfStatus(issue) {
            return statusIn(workflowOf(issue).workflow, issue) || issue.statusId;
        }

        /**
         * Where an issue can go, as [{ to: { id, name, category }, steps: [{ to, name, status }], label }]
         * (status: the name of the status the step leads to): the steps its workflow offers from its status (direct), then the
         * statuses reached only through other steps (shortest path, at most MAX_STEPS steps).
         * Issues whose workflow the catalog does not know use the steps Jira offers now (direct
         * only); null while those are not read (loadLive).
         */
        function routesFor(issue) {
            const match = workflowOf(issue);
            if (!match.workflow) {
                const read = live.get(issue.key);
                if (!read || read.status !== 'ready') return null;
                return read.options.map((o) => ({ to: { id: o.toStatusId, name: o.toStatus, category: o.toCategory }, steps: [{ to: o.toStatusId, name: o.name, status: o.toStatus }], label: o.name }));
            }
            const transitions = match.workflow.transitions;
            const current = wfStatus(issue);
            const direct = transitions
                .filter((t) => t.from === current && t.to !== current)
                .map((t) => ({ to: statusOf(t.to), steps: [{ to: t.to, name: t.name, status: statusOf(t.to).name }], label: t.name }));
            const reached = new Set([current, ...direct.map((d) => d.to.id)]);
            const multi = [];
            let frontier = direct.map((d) => ({ at: d.to.id, steps: d.steps }));
            for (let depth = 2; depth <= MAX_STEPS && frontier.length; depth++) {
                const next = [];
                frontier.forEach((path) => {
                    transitions.filter((t) => t.from === path.at && !reached.has(t.to)).forEach((t) => {
                        reached.add(t.to);
                        const steps = path.steps.concat([{ to: t.to, name: t.name, status: statusOf(t.to).name }]);
                        multi.push({ to: statusOf(t.to), steps, label: t.name });
                        next.push({ at: t.to, steps });
                    });
                });
                frontier = next;
            }
            // One choice per status the issue can reach, in the workflow's order: whether it takes one
            // step or several is told in the confirm dialog, not in the pickers.
            const seen = new Set();
            const order = match.workflow.statuses;
            return direct.concat(multi)
                .filter((r) => (seen.has(r.to.id) ? false : seen.add(r.to.id)))
                .sort((a, b) => order.indexOf(a.to.id) - order.indexOf(b.to.id));
        }

        async function loadLive(issue) {
            if (workflowOf(issue).workflow || live.has(issue.key)) return;
            live.set(issue.key, { status: 'loading' });
            try {
                const found = await request(config.transitionsUrl + '?key=' + encodeURIComponent(issue.key));
                live.set(issue.key, { status: 'ready', options: found || [] });
            } catch (error) {
                live.set(issue.key, { status: 'error', error: error?.message });
            }
            panels.forEach((panel) => panel.refresh());
            options.onLive?.(issue.key);
        }

        /** A workflow's name for people: the version at the end ("ver1.0", "v1.0") is left out. */
        function shortName(name) {
            const short = String(name || '').replace(/[\s_-]+v(?:er(?:sion)?)?\.?\s*\d+(?:\.\d+)*\s*$/i, '').trim();
            return short || String(name || '');
        }

        // -------------------------------------------------------------- Kendo ComboBox for the pickers

        /** Removes the Kendo widgets inside a box before it is drawn again. */
        function unwidget(box) {
            if (box && window.kendo?.destroy) window.kendo.destroy(box);
        }

        /** The value of a picker, whether Kendo dressed it or not. */
        function pickedValue(select) {
            if (!select) return '';
            const box = $ ? $(select).data('kendoComboBox') : null;
            return box ? String(box.value() ?? '') : select.value;
        }

        /**
         * Dresses a <select> as a Kendo ComboBox (type to filter; only listed values are taken) and
         * calls onChange(value). Without Kendo the plain select stays and calls the same function.
         * items: [{ text, value, group? }]; groups keep the order they first appear in.
         */
        function combo(select, items, placeholder, onChange, pills) {
            if (!select) return;
            if (!$?.fn?.kendoComboBox || !window.kendo?.data) {
                select.addEventListener('change', () => onChange(select.value));
                return;
            }
            // Kendo copies the select's classes onto its own box: Bootstrap's would size it twice.
            select.classList.remove('form-select', 'form-select-sm');
            const initial = select.value || '';
            const grouped = items.some((i) => i.group);
            const order = Array.from(new Set(items.map((i) => i.group || '')));
            const data = items.map((i) => Object.assign({ order: order.indexOf(i.group || '') }, i));
            $(select).kendoComboBox({
                dataTextField: 'text',
                dataValueField: 'value',
                dataSource: new window.kendo.data.DataSource({
                    data,
                    group: grouped ? { field: 'group', compare: (a, b) => data.find((d) => d.group === a.value).order - data.find((d) => d.group === b.value).order } : undefined
                }),
                filter: 'contains',
                suggest: true,
                clearButton: false,
                placeholder,
                // Statuses show as their pill, as everywhere else on the page.
                template: pills || items.some((i) => i.category) ? (d) => (d.category ? pill(d.text, d.category) : esc(d.text)) : undefined,
                index: -1,
                change() {
                    if (this.value() && this.select() < 0) this.value('');
                    onChange(String(this.value() ?? ''));
                }
            });
            // Nothing is picked until the person picks: the button beside it stays off till then.
            $(select).data('kendoComboBox')?.value(initial);
        }

        /**
         * A <select> as a ComboBox that always holds one of its values: what is typed and fits none of
         * them goes back to the last one. onChange(value) is called for the person's own changes only.
         * Returns { value, input, enable(on), draw(items, value) }; items: [{ text, value, category? }], '' is a value too.
         */
        function list(select, onChange, pills) {
            // Kendo reads an empty value as "nothing picked".
            const NONE = '~';
            const inner = (v) => (v === '' ? NONE : String(v));
            const kendoBox = () => ($ ? $(select).data('kendoComboBox') : null);
            let items = Array.from(select.options, (o) => ({ text: o.text.trim(), value: o.value }));
            let value = select.value;
            let drawn = JSON.stringify(items);
            const show = () => {
                const shown = items.length ? inner(value) : '';
                if (kendoBox()) kendoBox().value(shown);
                else select.value = shown;
            };
            const data = () => items.map((i) => Object.assign({}, i, { value: inner(i.value) }));

            Array.from(select.options).forEach((o) => { o.value = inner(o.value); });
            combo(select, data(), '', (picked) => {
                const next = picked === NONE ? '' : picked;
                if (picked === '') show();
                if (picked === '' || next === value) return;
                value = next;
                onChange?.(value);
            }, pills);
            const input = kendoBox()?.input?.[0] || select;
            ['aria-describedby', 'aria-label'].forEach((name) => { if (input !== select && select.hasAttribute(name)) input.setAttribute(name, select.getAttribute(name)); });

            return {
                input,
                get value() { return value; },
                set value(next) {
                    value = items.some((i) => i.value === String(next)) ? String(next) : items[0]?.value ?? '';
                    show();
                },
                enable(on) {
                    if (kendoBox()) kendoBox().enable(on);
                    else select.disabled = !on;
                },
                draw(next, picked) {
                    if (JSON.stringify(next) !== drawn) {
                        drawn = JSON.stringify(next);
                        items = next;
                        if (kendoBox()) kendoBox().setDataSource(new window.kendo.data.DataSource({ data: data() }));
                        else select.innerHTML = data().map((i) => `<option value="${esc(i.value)}">${esc(i.text)}</option>`).join('');
                    }
                    this.value = picked;
                }
            };
        }

        /**
         * A picker of statuses with its button. choices: [{ label, category }].
         * picker() is the markup; bindPicker(box, choices, onGo) dresses it and calls onGo(choice).
         */
        function picker(id, choices, small) {
            const size = small ? ' form-select-sm' : '';
            return `<select class="form-select${size}" id="${esc(id)}" data-wf-move-select><option value="">${esc(text['Move.Pick'])}</option>`
                + choices.map((c, i) => `<option value="${i}">${esc(c.label)}</option>`).join('') + '</select>'
                + `<button type="button" class="btn btn-primary${small ? ' btn-sm' : ''}" data-wf-move-go disabled>${icon(small ? 'workflow' : 'chevron-right')}${esc(text['Move.Button'])}</button>`;
        }

        function bindPicker(box, choices, onGo) {
            const select = box.querySelector('[data-wf-move-select]');
            const go = box.querySelector('[data-wf-move-go]');
            if (!select || !go) return;
            combo(select, choices.map((c, i) => ({ text: c.label, value: String(i), category: c.category })), text['Move.Pick'], (value) => { go.disabled = value === ''; });
            go.addEventListener('click', () => {
                const value = pickedValue(select);
                if (value !== '' && choices[Number(value)]) onGo(choices[Number(value)]);
            });
        }

        /** A choice is the status to reach; the steps it takes are shown when the change is confirmed. */
        const choicesOf = (routes) => routes.map((route) => ({ label: route.to.name, category: route.to.category, route }));

        /** The "change status" block of an issue's detail; bindBlock(box, issue, onGo) after it is drawn. */
        function block(issue) {
            const routes = routesFor(issue);
            if (routes === null) {
                loadLive(issue);
                const read = live.get(issue.key);
                return `<p class="wf-muted wf-move-note">${esc(read?.status === 'error' ? (read.error || text['Move.Failed']) : text['Move.LoadingSteps'])}</p>`;
            }
            const match = workflowOf(issue);
            const intro = match.workflow
                ? fmt(text['Move.CardIntro'], issue.status, number(routes.length), shortName(match.workflow.displayName || match.workflow.name))
                : fmt(text['Move.CardIntroLive'], issue.status, number(new Set(routes.map((r) => r.to.id)).size));
            const id = 'wf-move-select-' + issue.key;
            return '<section class="wf-move-card">'
                + `<h3 class="wf-move-title"><label for="${esc(id)}">${esc(text['Move.CardTitle'])}</label></h3>`
                + `<p class="wf-move-intro">${esc(intro)}</p>`
                + (routes.length ? `<div class="wf-move-row">${picker(id, choicesOf(routes))}</div>` : `<p class="wf-muted wf-move-note">${esc(text['Move.NoSteps'])}</p>`)
                + '</section>';
        }

        function bindBlock(box, issue, onGo) {
            const card = box.querySelector('.wf-move-card');
            if (card) bindPicker(card, choicesOf(routesFor(issue) || []), (choice) => onGo(choice.route));
        }

        // -------------------------------------------------------------- right-click menu

        let menuReturn = null;

        const menuOpen = () => !els.menu.hidden;

        function closeMenu() {
            if (!menuOpen()) return;
            els.menu.hidden = true;
            els.menu.innerHTML = '';
            menuReturn?.focus();
            menuReturn = null;
        }

        /**
         * choices: [{ label, category, … }], or null while the steps are being read; undefined shows
         * no status part. title: instead of "Change status". onPick(choice). origin: the element that gets the focus back.
         * extra: the page's own commands, [{ label, icon, run }]; groups: more of them under a title,
         * after the statuses, [{ title, items: [{ label, icon, hint, disabled, run }] }].
         */
        function openMenu({ key, choices, title, onPick, extra, groups, x, y, origin }) {
            const own = extra || [];
            const more = groups || [];
            const items = own.map((c, i) => `<button type="button" role="menuitem" data-wf-menu-extra="${i}">${icon(c.icon, 14)}<span>${esc(c.label)}</span></button>`);
            if (own.length) items.push('<hr>');
            if (choices === null) items.push(`<p class="wf-menu-note">${esc(text['Move.LoadingSteps'])}</p>`, '<hr>');
            else if (choices && !choices.length) items.push(`<p class="wf-menu-note">${esc(text['Move.NoSteps'])}</p>`, '<hr>');
            else if (choices) {
                items.push(`<p class="wf-menu-head">${esc(title || text['Move.Label'])}</p>`);
                choices.forEach((c, i) => items.push(`<button type="button" role="menuitem" data-wf-menu-route="${i}">${pill(c.label, c.category)}</button>`));
                items.push('<hr>');
            }
            more.forEach((group, g) => {
                items.push(`<p class="wf-menu-head">${esc(group.title)}</p>`);
                group.items.forEach((c, i) => items.push(`<button type="button" role="menuitem" data-wf-menu-group="${g}:${i}"${c.disabled ? ' aria-disabled="true"' : ''}>${c.icon ? icon(c.icon, 14) : ''}<span>${esc(c.label)}</span>${c.hint ? `<span class="wf-menu-hint">${esc(c.hint)}</span>` : ''}</button>`));
                items.push('<hr>');
            });
            items.push(
                `<button type="button" role="menuitem" data-wf-menu-open>${icon('external-link', 14)}<span>${esc(text.OpenInJira)}</span></button>`,
                `<button type="button" role="menuitem" data-wf-menu-copy>${icon('copy', 14)}<span>${esc(text.CopyKey)}</span></button>`);
            els.menu.innerHTML = items.join('');
            els.menu.setAttribute('aria-label', fmt(text['Move.Menu'], key));
            els.menu.hidden = false;
            menuReturn = origin || null;
            const box = els.menu.getBoundingClientRect();
            els.menu.style.left = Math.max(8, Math.min(x, window.innerWidth - box.width - 8)) + 'px';
            els.menu.style.top = Math.max(8, Math.min(y, window.innerHeight - box.height - 8)) + 'px';
            els.menu.querySelector('[role="menuitem"]')?.focus();
            els.menu.onclick = async (event) => {
                const button = event.target.closest('button');
                if (!button || button.getAttribute('aria-disabled') === 'true') return;
                closeMenu();
                if (button.hasAttribute('data-wf-menu-route')) onPick(choices[Number(button.dataset.wfMenuRoute)]);
                else if (button.hasAttribute('data-wf-menu-extra')) own[Number(button.dataset.wfMenuExtra)].run();
                else if (button.hasAttribute('data-wf-menu-group')) {
                    const [g, i] = button.dataset.wfMenuGroup.split(':').map(Number);
                    more[g].items[i].run();
                } else if (button.hasAttribute('data-wf-menu-open')) window.open(J.browseUrl(config.browseBase, key), '_blank', 'noopener');
                else if (await J.copyText(key)) notify(fmt(text.Copied, key), 'success');
            };
        }

        els.menu.addEventListener('keydown', (event) => {
            const items = Array.from(els.menu.querySelectorAll('[role="menuitem"]'));
            const at = items.indexOf(document.activeElement);
            if (event.key === 'Escape') {
                event.preventDefault();
                closeMenu();
            } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
                event.preventDefault();
                items[(at + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length]?.focus();
            } else if (event.key === 'Tab') {
                closeMenu();
            }
        });
        document.addEventListener('mousedown', (event) => {
            if (menuOpen() && !els.menu.contains(event.target)) closeMenu();
        });
        window.addEventListener('blur', closeMenu);
        window.addEventListener('resize', closeMenu);

        // -------------------------------------------------------------- the parents of finished subtasks

        const finishes = (to) => to.category === 'done' && !/reject|cancel/i.test(to.name || '');
        const named = (routes, name) => (routes || []).find((x) => x.to.name.trim().toLowerCase() === name);

        /**
         * The parents of the subtasks a dialog is about to finish, each with a picker of where to move
         * it afterwards. Nothing is picked by itself. box: an empty element that stays in the dialog;
         * onChange(): what is picked, or what Jira says of it, changed.
         * show(rows) as the rows of the dialog change; run(done, resolution) once they are written.
         */
        function parentsPanel(box, onChange) {
            const fresh = () => ({ keys: [], counts: new Map(), known: new Map(), picks: new Map(), results: new Map(), locked: false, drawn: '' });
            let panel = fresh();
            const shown = () => panel.keys.map((key) => panel.known.get(key)).filter((x) => x?.status === 'ready');
            const routesOf = ({ issue }) => {
                const routes = routesFor(issue);
                if (routes) return routes;
                loadLive(issue);
                return live.get(issue.key)?.status === 'error' ? [] : null;
            };
            /** What was picked and can be written: [{ issue, route }]. */
            const picked = () => shown().map(({ issue }) => ({ issue, pick: panel.picks.get(issue.key) }))
                .filter(({ pick }) => pick && pick.check?.ok !== false).map(({ issue, pick }) => ({ issue, route: pick.route }));

            async function read(keys) {
                const current = panel;
                keys.forEach((key) => current.known.set(key, { status: 'loading' }));
                try {
                    const found = new Map((await request(config.parentsUrl, { keys })).map((x) => [x.issue.key, x]));
                    keys.forEach((key) => current.known.set(key, found.has(key) ? Object.assign({ status: 'ready' }, found.get(key)) : { status: 'error', error: text['Parent.Failed'] }));
                } catch (error) {
                    keys.forEach((key) => current.known.set(key, { status: 'error', error: error?.message || text['Parent.Failed'] }));
                }
                if (panel === current) draw();
            }

            async function pick(parent, name) {
                const { key } = parent.issue;
                const route = name && named(routesOf(parent), name.trim().toLowerCase());
                if (!route) {
                    panel.picks.delete(key);
                    draw();
                    onChange();
                    return;
                }
                const own = { route, check: null };
                panel.picks.set(key, own);
                draw();
                onChange();
                own.check = (await check([{ issue: parent.issue, route }])).get(key) || { key, ok: false, message: text['Move.CheckFailed'] };
                draw();
                onChange();
            }

            function resultHtml({ issue }) {
                const { route } = panel.picks.get(issue.key);
                const result = panel.results.get(issue.key);
                return !result ? `<span class="wf-muted">${esc(fmt(text['Parent.Moving'], route.to.name))}</span>`
                    : result.ok ? `<span class="wf-move-ok">${icon('check', 14)}${esc(fmt(text['Parent.Moved'], route.to.name))}</span>`
                        : result.waits ? `<span class="wf-muted">${esc(fmt(text['Parent.Waits'], route.to.name))}</span>`
                            : `<span class="wf-move-bad">${icon('triangle-alert', 14)}${esc(fmt(text['Parent.NotMoved'], route.to.name))} ${esc(result.message || '')}</span>`;
            }

            function parentHtml(key) {
                const parent = panel.known.get(key);
                const head = (more) => `<div class="wf-parent-head">${keyLink(key)}${more || ''}</div>`;
                if (parent.status === 'loading') return head(`<span class="wf-muted">${esc(text['Parent.Reading'])}</span>`);
                if (parent.status === 'error') return head(`<span class="wf-move-bad">${icon('triangle-alert', 14)}${esc(parent.error)}</span>`);
                const { issue, subtasks, open } = parent;
                const top = head(`${pill(issue.status, issue.statusCategory)}<span class="wf-move-summary" title="${esc(issue.summary)}">${esc(issue.summary)}</span>`);
                if (panel.locked) return top + resultHtml(parent);
                if (issue.statusCategory === 'done') return top;
                const left = Math.max(0, open - (panel.counts.get(key) || 0));
                const progress = `<span class="wf-muted">${esc(left ? fmt(text['Parent.Left'], number(subtasks - left), number(subtasks)) : text['Parent.AllDone'])}</span>`;
                const routes = routesOf(parent);
                if (routes === null) return top + `<p class="wf-muted wf-move-note">${esc(text['Move.LoadingSteps'])}</p>`;
                if (!routes.length) return top + `<p class="wf-muted wf-move-note">${esc(text['Move.NoSteps'])}</p>`;
                const own = panel.picks.get(key);
                // Testing is next once every subtask is done; an issue without that step is finished itself.
                const next = !left && !own ? named(routes, 'ready to test') || named(routes, 'done') : null;
                const id = 'wf-parent-' + key;
                const notes = [];
                if (own) {
                    const { route } = own;
                    if (own.check?.ok === false) notes.push(own.check.message || text['Move.CheckFailed']);
                    if (route.steps.length > 1) notes.push(fmt(text['Parent.Path'], [issue.status].concat(route.steps.map((s) => s.status)).join(' → ')));
                    if (left) notes.push(fmt(text['Parent.WarnOpen'], number(left)));
                    if (route.steps.slice(0, -1).some((s) => /\breview code\b|\bcode review\b/i.test(s.status || ''))) notes.push(text['Parent.WarnReview']);
                    if (parent.foreign) notes.push(issue.assignee ? fmt(text['Parent.WarnForeign'], issue.assignee) : text['Parent.WarnUnassigned']);
                }
                return top + `<div class="wf-parent-pick"><label class="visually-hidden" for="${esc(id)}">${esc(fmt(text['Parent.Label'], key))}</label>`
                    + `<select class="form-select" id="${esc(id)}" data-wf-parent-select="${esc(key)}"></select>`
                    + (next ? `<button type="button" class="btn btn-link btn-sm" data-wf-parent-next="${esc(key)}" data-name="${esc(next.to.name)}">${esc(fmt(text['Parent.Next'], next.to.name))}</button>` : '')
                    + progress + '</div>'
                    + notes.map((note) => `<p class="wf-move-warn">${icon('triangle-alert', 14)}<span>${esc(note)}</span></p>`).join('');
            }

            function draw() {
                // While it is written, and after it, only what was asked for is worth a line.
                const keys = panel.locked ? panel.keys.filter((key) => panel.picks.has(key)) : panel.keys;
                const html = keys.map((key) => `<li>${parentHtml(key)}</li>`).join('');
                const id = html + JSON.stringify(Array.from(panel.picks, ([key, x]) => [key, x.route.to.name]));
                if (id === panel.drawn) return;
                panel.drawn = id;
                // The box being used keeps the focus when it is drawn again.
                const active = box.contains(document.activeElement) ? document.activeElement.closest('li') : null;
                const at = active ? Array.from(active.parentNode.children).indexOf(active) : -1;
                unwidget(box);
                box.hidden = !keys.length;
                box.innerHTML = keys.length ? `<h3 class="wf-move-title">${esc(text['Parent.Title'])}</h3>${panel.locked ? '' : `<p class="wf-move-intro">${esc(text['Parent.Intro'])}</p>`}<ul>${html}</ul>` : '';
                box.querySelectorAll('[data-wf-parent-select]').forEach((select) => {
                    const parent = panel.known.get(select.dataset.wfParentSelect);
                    const keep = { text: fmt(text['Parent.Keep'], parent.issue.status), value: '' };
                    const items = [keep].concat((routesOf(parent) || []).map(({ to }) => ({ text: to.name, value: to.name, category: to.category })));
                    // Drawn again after Kendo has finished its own change.
                    list(select, (value) => window.setTimeout(() => pick(parent, value), 0), true).draw(items, panel.picks.get(parent.issue.key)?.route.to.name || '');
                });
                if (at >= 0) box.querySelectorAll('li')[at]?.querySelector('input, select')?.focus();
            }

            box.addEventListener('click', (event) => {
                const next = event.target.closest('[data-wf-parent-next]');
                if (next) pick(panel.known.get(next.dataset.wfParentNext), next.dataset.name);
            });

            const api = {
                picked,
                refresh: draw,
                reset() {
                    panel = fresh();
                    unwidget(box);
                    box.innerHTML = '';
                    box.hidden = true;
                },
                /** rows: [{ issue, route }], what the dialog would write now. */
                show(rows) {
                    const own = rows.filter(({ issue, route }) => issue.parent && finishes(route.to));
                    panel.locked = false;
                    panel.keys = Array.from(new Set(own.map(({ issue }) => issue.parent)));
                    panel.counts = new Map(panel.keys.map((key) => [key, own.filter(({ issue }) => issue.parent === key && issue.statusCategory !== 'done').length]));
                    const missing = panel.keys.filter((key) => !panel.known.has(key));
                    if (missing.length) {
                        read(missing).then(() => {
                            const mine = new Map(own.map(({ issue }) => [issue.parent, String(issue.assigneeName || '').toLowerCase()]));
                            missing.forEach((key) => {
                                const parent = panel.known.get(key);
                                if (parent?.issue) parent.foreign = String(parent.issue.assigneeName || '').toLowerCase() !== mine.get(key);
                            });
                        });
                    }
                    draw();
                },
                /** The answers about the picked ones, for resolutionOf; ready: none is still being asked. */
                checks: () => picked().map(({ issue }) => [issue.key, panel.picks.get(issue.key).check]).filter(([, x]) => x),
                ready: () => picked().every(({ issue }) => panel.picks.get(issue.key).check),
                settled: () => picked().every(({ issue }) => panel.results.get(issue.key)?.ok),
                lock() {
                    panel.locked = true;
                    draw();
                },
                /**
                 * Moves the picked parents, one by one; one whose subtasks (rows: [{ issue, ok }]) are
                 * not all finished stays. Returns [{ key, ok, message }] of those it tried.
                 */
                async run(rows, resolution) {
                    const current = panel;
                    const todo = picked().filter(({ issue }) => !current.results.get(issue.key)?.ok);
                    const tried = [];
                    for (const { issue, route } of todo) {
                        const parent = current.known.get(issue.key);
                        if (rows.some((row) => row.issue.parent === issue.key && !row.ok)) {
                            current.results.set(issue.key, { key: issue.key, ok: false, waits: true });
                        } else {
                            // Some steps may have been taken by an earlier try: the rest is another route.
                            const again = current.results.has(issue.key) ? named(routesFor(parent.issue), route.to.name.trim().toLowerCase()) || route : route;
                            const result = await write({ issue: parent.issue, route: again, resolution });
                            if (result.issue) parent.issue = result.issue;
                            current.results.set(issue.key, result);
                            tried.push(result);
                        }
                        if (panel === current) draw();
                    }
                    return tried;
                }
            };
            panels.push(api);
            return api;
        }

        // -------------------------------------------------------------- confirm and write

        // { rows, skipped, notes, checks, phase: 'checking'|'ready'|'running'|'done', results, resolution }
        let move = null;
        let writing = false;   // one write at a time, also after its dialog was closed
        const parents = parentsPanel(els.parents, () => render());

        /**
         * rows: [{ issue, route }], what is written.
         * skipped: [{ issue, reason }], listed as left alone.
         * notes: warnings shown above the button.
         */
        function start({ rows, skipped, notes }) {
            if (!rows.length) return;
            if (writing) {
                notify(text['Move.Running'], 'info');
                return;
            }
            const current = move = {
                rows, skipped: skipped || [], notes: notes || [],
                checks: null, phase: 'checking', results: null, resolution: ''
            };
            parents.reset();
            parents.show(rows);
            render();
            window.bootstrap?.Modal.getOrCreateInstance(els.modal).show();
            check(rows).then((checks) => {
                current.checks = checks;
                if (move !== current) return;
                current.phase = 'ready';
                render();
            });
        }

        /** What Jira says of each row's first step, by issue key; never throws: a failed read is the row's message. */
        async function check(rows) {
            try {
                const checks = await request(config.checkUrl, { items: itemsOf(rows), resolutionId: null });
                return new Map((checks || []).map((c) => [c.key, c]));
            } catch (error) {
                return new Map(rows.map(({ issue }) => [issue.key, { key: issue.key, ok: false, message: error?.message || text['Move.CheckFailed'] }]));
            }
        }

        const itemsOf = (rows) => rows.map(({ issue, route }) => ({ key: issue.key, from: issue.statusId, steps: route.steps.map((s) => ({ to: s.to, name: s.name })) }));

        function payload(current, onlyOk) {
            const rows = onlyOk ? current.rows.filter(({ issue }) => current.checks?.get(issue.key)?.ok) : current.rows;
            return { items: itemsOf(rows), resolutionId: current.resolution || null };
        }

        /** Moves one issue ({ issue, route, resolution? }) without a dialog of its own: only for a change the person already confirmed in another one. */
        async function write(row) {
            const failed = (message) => ({ key: row.issue.key, ok: false, message });
            if (writing) return failed(text['Move.Running']);
            writing = true;
            let result;
            try {
                [result] = await request(config.transitionUrl, { items: itemsOf([row]), resolutionId: row.resolution || null });
            } catch (error) {
                result = failed(error?.message || text['Move.Failed']);
            }
            writing = false;
            live.delete(row.issue.key);
            options.onDone([result]);
            return result;
        }

        /** Whether to ask for a resolution, and whether Jira insists on one. */
        function resolutionOf(rows, found) {
            if (!found) return { show: false, required: false };
            const checks = Array.from(found.values()).filter((c) => c.ok);
            const required = checks.some((c) => c.needsResolution);
            // Later steps of a longer path are checked only when taken: offer a resolution when one ends in "done".
            const laterDone = rows.some(({ route }) => route.steps.slice(1).some((s) => statusOf(s.to).category === 'done'));
            return { show: required || laterDone || checks.some((c) => c.offersResolution), required };
        }

        /** The rows that take the same steps from the same status, together. */
        function pathGroups() {
            const groups = new Map();
            move.rows.forEach((row) => {
                const id = JSON.stringify([row.issue.statusId, row.route.steps]);
                if (!groups.has(id)) groups.set(id, []);
                groups.get(id).push(row);
            });
            return Array.from(groups.values());
        }

        function pathHtml(group) {
            const { issue, route } = group[0];
            return `<li>${pill(issue.status, issue.statusCategory)}</li>`
                + route.steps.map((s) => `<li>${pill(s.status, s.to === route.to.id ? route.to.category : statusOf(s.to).category)}<span class="wf-muted">${esc(s.name || '')}</span></li>`).join('');
        }

        function noteHtml({ issue }) {
            const check = move.checks?.get(issue.key);
            const result = move.results?.find((r) => r.key === issue.key);
            const bad = (message) => `<span class="wf-move-bad">${icon('triangle-alert', 14)}${esc(message)}</span>`;
            if (result) {
                return result.ok ? `<span class="wf-move-ok">${icon('check', 14)}${esc(text['Move.ResultOk'])}</span>`
                    : bad((result.stepsDone ? fmt(text['Move.ResultSteps'], result.stepsDone, result.stepsTotal) + ' ' : '') + (result.message || text['Move.Failed']));
            }
            if (move.phase === 'checking' || !check) return `<span class="wf-muted">${esc(text['Move.Checking'])}</span>`;
            return check.ok ? '' : bad(check.message || text['Move.CheckFailed']);
        }

        function render() {
            if (!move) return;
            const groups = pathGroups();
            const longer = groups.filter(([row]) => row.route.steps.length > 1);
            const only = groups.length === 1 ? groups[0][0] : null;
            const done = move.phase === 'done';
            let html = '';
            const alert = (title, message) => `<div class="wf-move-alert" role="alert">${icon('triangle-alert', 16)}<div><strong>${esc(title)}</strong><p>${esc(message)}</p></div></div>`;
            // Not one step away: say so before anything is written, and ask to go on.
            if (longer.length && only) {
                const { workflow } = workflowOf(only.issue);
                html += alert(fmt(text['Move.MultiTitle'], only.route.to.name, only.issue.status),
                    fmt(text['Move.MultiWarn'], number(only.route.steps.length), workflow ? (workflow.displayName || workflow.name) : ''));
            } else if (longer.length) {
                html += alert(fmt(text['Move.MixedTitle'], number(longer.reduce((sum, g) => sum + g.length, 0))), text['Move.MixedWarn']);
            }
            html += `<p>${esc(fmt(text['Move.Intro'], number(move.rows.length)))}</p>`;
            longer.forEach((group) => {
                html += `<p class="wf-label">${esc(only ? text['Move.Path'] : fmt(text['Move.PathOf'], number(group.length)))}</p><ol class="wf-move-path">${pathHtml(group)}</ol>`;
            });
            html += '<ul class="wf-move-issues">' + move.rows.map((row) => `<li>${keyLink(row.issue.key)}<span class="wf-move-summary">${esc(row.issue.summary)}</span>`
                + `<span class="wf-move-change">${pill(row.issue.status, row.issue.statusCategory)}${icon('chevron-right', 14)}${pill(row.route.to.name, row.route.to.category)}</span>${noteHtml(row)}</li>`).join('') + '</ul>';
            if (move.skipped.length) {
                html += `<p class="wf-label">${esc(fmt(text['Move.Skipped'], number(move.skipped.length)))}</p><ul class="wf-move-issues">`
                    + move.skipped.map(({ issue, reason }) => `<li>${keyLink(issue.key)}<span class="wf-move-summary">${esc(issue.summary)}</span>`
                        + `<span class="wf-move-change">${pill(issue.status, issue.statusCategory)}</span><span class="wf-muted">${esc(reason)}</span></li>`).join('') + '</ul>';
            }
            if (!done) html += move.notes.map((note) => `<p class="wf-move-warn">${icon('triangle-alert', 14)}${esc(note)}</p>`).join('');

            const resolution = resolutionOf(move.rows.concat(parents.picked()), move.checks && new Map(Array.from(move.checks).concat(parents.checks())));
            const resolutionHint = resolution.required ? text['Move.ResolutionNeeded'] : text['Move.ResolutionOptional'];
            const resolutions = catalog.items(catalog.state, 'resolutions');
            if (resolution.show && !done) {
                html += '<div class="tbx-field wf-move-resolution">'
                    + `<label class="tbx-field-label" for="wf-move-resolution">${esc(text['Move.Resolution'])}</label>`
                    + `<select class="form-select" id="wf-move-resolution" data-wf-move-resolution${move.phase === 'running' ? ' disabled' : ''}>`
                    + `<option value="">${esc(resolutionHint)}</option>`
                    + resolutions.map((r) => `<option value="${esc(r.id)}"${r.id === move.resolution ? ' selected' : ''}>${esc(r.name)}</option>`).join('')
                    + '</select></div>';
            }
            if (done) html += `<p class="wf-move-summary-line" role="status">${esc(summary(move.results))}</p>`;
            else if (move.phase === 'ready' && !okCount()) html += `<p class="wf-move-bad">${esc(text['Move.NoneOk'])}</p>`;
            unwidget(els.body);
            els.body.innerHTML = html;
            combo(els.body.querySelector('[data-wf-move-resolution]:not(:disabled)'), resolutions.map((r) => ({ text: r.name, value: String(r.id) })), resolutionHint, (value) => {
                if (!move || move.resolution === value) return;
                move.resolution = value;
                // Drawn again after Kendo has finished its own change.
                window.setTimeout(render, 0);
            });

            els.ok.textContent = done ? text['Move.Close'] : move.phase === 'running' ? text['Move.Running']
                : longer.length && only ? fmt(text['Move.ConfirmMulti'], number(only.route.steps.length))
                    : okCount() === 1 && move.rows.length === 1 ? text['Move.ConfirmOne'] : fmt(text['Move.Confirm'], number(okCount()));
            els.ok.disabled = !done && (move.phase !== 'ready' || !okCount() || !parents.ready() || (resolution.required && !move.resolution));
            focusMove();
        }

        const okCount = () => (move.checks ? Array.from(move.checks.values()).filter((c) => c.ok).length : 0);

        function summary(results) {
            const ok = results.filter((r) => r.ok).length;
            return ok === results.length ? text['Move.Done'] : fmt(text['Move.Partial'], number(ok), number(results.length));
        }

        // Keys stay in the dialog (Esc closes it, Enter confirms): focus the next useful control.
        function focusMove() {
            if (!move || !els.modal.classList.contains('show')) return;
            const active = document.activeElement;
            if (els.parents.contains(active)) return;
            if (els.modal.contains(active) && active !== els.modal && !(active === els.ok && els.ok.disabled)) return;
            const select = els.body.querySelector('[data-wf-move-resolution]:not(:disabled)');
            const field = select && ($ ? $(select).data('kendoComboBox')?.input?.[0] : null) || select;
            // An unchosen resolution first; once it is chosen, the confirm button.
            const target = (field && !move.resolution ? field : null)
                || (!els.ok.disabled ? els.ok : field || els.modal.querySelector('[data-wf-move-cancel]'));
            target?.focus();
        }

        els.modal.addEventListener('shown.bs.modal', focusMove);

        els.form.addEventListener('submit', async (event) => {
            event.preventDefault();
            if (!move) return;
            if (move.phase === 'done') {
                window.bootstrap?.Modal.getInstance(els.modal)?.hide();
                return;
            }
            if (els.ok.disabled) return;
            const current = move;
            current.phase = 'running';
            writing = true;
            parents.lock();
            render();
            const body = payload(current, true);
            let results;
            try {
                results = await request(config.transitionUrl, body);
            } catch (error) {
                results = body.items.map((i) => ({ key: i.key, ok: false, message: error?.message || text['Move.Failed'] }));
            }
            writing = false;
            // Issues not sent (the check refused them) keep their check message.
            current.rows.filter(({ issue }) => !results.some((r) => r.key === issue.key)).forEach(({ issue }) => {
                results.push({ key: issue.key, ok: false, message: current.checks?.get(issue.key)?.message || text['Move.CheckFailed'] });
            });
            current.results = results;
            results.filter((r) => r.issue).forEach((r) => live.delete(r.key));
            options.onDone(results);
            if (move === current) render();
            const moved = await parents.run(current.rows.map(({ issue }) => ({ issue, ok: results.some((r) => r.key === issue.key && r.ok) })), current.resolution);
            current.phase = 'done';
            if (move === current) {
                render();
                els.ok.focus();
            } else {
                // The dialog was closed while Jira was being written: the outcome is still told.
                notify(summary(results.concat(moved)), results.concat(moved).every((r) => r.ok) ? 'success' : 'error');
            }
        });

        els.modal.addEventListener('hidden.bs.modal', () => {
            move = null;
            unwidget(els.body);
            els.body.innerHTML = '';
            parents.reset();
        });

        return {
            live, statusOf, statusIn, workflowOf, wfStatus, routesFor, loadLive, shortName, toneOf,
            unwidget, combo, list, picker, bindPicker, choicesOf, block, bindBlock, openMenu, closeMenu, menuOpen, start, write, check, resolutionOf, parentsPanel
        };
    }

    window.ToolboxJiraMove = { create };
})(window, document);
