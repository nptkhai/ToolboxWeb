// Task management (/tasks.html, Views/JiraToday/Index.cshtml): what to do today.
// - Opening the page never asks Jira: it draws the last sync, kept in this browser (config.storageKey,
//   per account, checked against the Jira address). Only the Sync button reads Jira (owner decision
//   2026-12-25), through the endpoints of Requests and Schedule.
// - What is counted, and how, is in jira-today-rules.js; it is counted again for the day it is now.
// - Logging time and changing a status are the Requests screen's dialogs (jira-worklog.js,
//   jira-move.js), always confirmed. What was written is put into the kept sync at once.
// - Something written from another screen since the sync is told above the numbers.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-td-page]');
    const J = window.ToolboxJira;
    const catalog = window.ToolboxJiraCatalog;
    const requestRules = window.ToolboxJiraRequestRules;
    const scheduleRules = window.ToolboxJiraScheduleRules;
    const issueRules = window.ToolboxJiraIssueRules;
    const api = window.ToolboxJiraTodayRules;
    if (!root || !J || !catalog || !requestRules || !scheduleRules || !api) return;

    const rules = api.create(requestRules, scheduleRules);
    const config = J.parseJsonScript('jira-today-config') || {};
    const text = config.text || {};
    const find = (name) => root.querySelector(`[data-td-${name}]`);
    const els = {
        day: find('day'), synced: find('synced'), syncs: Array.from(root.querySelectorAll('[data-td-sync]')), syncText: find('sync-text'), logAll: find('log-all'), notes: find('notes'),
        empty: find('empty'), body: find('body'), kpis: find('kpis'), focus: find('focus'), focusCount: find('focus-count'), ask: find('ask'), week: find('week'), parents: find('parents')
    };
    const SHOWN = 6;   // rows of a group before "more"

    const state = {
        kept: null,            // the last sync: { v, base, syncedAt, touchedAt, data, past, histories, marks, missing }
        step: '',              // what a running sync reads now; '' while none runs
        error: '',
        unsaved: false,        // the browser did not take the last sync
        today: '',
        tasks: [],
        context: null,
        open: new Set(),       // groups shown in full
        selected: null
    };

    // ------------------------------------------------------------------ helpers

    const esc = J.escapeHtml;
    const fmt = J.template;
    const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 16) : '');
    const number = (value) => (window.Toolbox?.format ? window.Toolbox.format.number(value, 0) : String(value));
    const hours = (value) => J.displayHours(Math.round(value * 100) / 100);
    const notify = (message, tone) => window.Toolbox?.notify?.(message, tone || 'info');
    const request = (url, body) => J.request(url, body, config);
    const f = window.Toolbox?.format;
    const locale = f?.locale || 'vi-VN';
    const vietnamese = locale.toLowerCase().startsWith('vi');
    const dayDate = (iso) => J.dates.parseIsoDate(iso);
    // Vietnamese keeps the usual short names T2…CN.
    const shortDay = (iso) => (vietnamese ? ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN'][scheduleRules.weekday(iso) - 1] : new Intl.DateTimeFormat(locale, { weekday: 'short' }).format(dayDate(iso)));
    const dayName = (iso) => `${shortDay(iso)} ${J.shortDate(dayDate(iso))}`;
    const fullDay = (iso) => {
        const name = new Intl.DateTimeFormat(locale, { weekday: 'long' }).format(dayDate(iso));
        return `${name.charAt(0).toUpperCase()}${name.slice(1)}, ${J.displayDate(iso)}`;
    };
    const isoToday = () => J.dates.formatIsoDate(J.dates.today());
    const link = (base, params) => `${base}?${new URLSearchParams(params).toString()}`;
    const taskById = (id) => state.tasks.find((task) => task.id === id) || null;

    // ------------------------------------------------------------------ the kept sync

    function readStorage(key) {
        try {
            return JSON.parse(window.localStorage.getItem(key) || 'null');
        } catch (error) {
            return null;
        }
    }

    function keep() {
        try {
            window.localStorage.setItem(config.storageKey, JSON.stringify(state.kept));
            state.unsaved = false;
        } catch (error) {
            // Full or blocked: the numbers stay while the page is open, and the page says so.
            state.unsaved = true;
        }
    }

    const load = () => { state.kept = api.readKept(readStorage(config.storageKey), config.browseBase); };

    function workflowOf(parent) {
        const { workflow } = catalog.workflowFor(parent.project, parent.issueTypeId || parent.issueType);
        return workflow ? { statuses: catalog.statusesOf(workflow), transitions: workflow.transitions || [] } : null;
    }

    function rebuild() {
        state.today = isoToday();
        const { kept } = state;
        if (!kept) {
            state.tasks = [];
            return;
        }
        const settings = scheduleRules.normalise(readStorage(config.scheduleKey)?.settings, state.today);
        state.context = { settings, today: state.today, past: kept.past ? scheduleRules.pastOf(kept.past) : null };
        const items = requestRules.build(rules.onDay(kept.data, state.today), workflowOf, new Map(kept.histories || []));
        state.tasks = items.filter((item) => !item.rejected).map((item) => rules.taskOf(item, state.context));
    }

    // ------------------------------------------------------------------ reading Jira, only when asked

    async function inParts(keys, read) {
        for (let i = 0; i < keys.length; i += config.maxKeys) await read(keys.slice(i, i + config.maxKeys));
    }

    async function readPast(data) {
        // Limits are given per project: one issue answers for all of its project.
        const keys = new Map(data.subtasks.filter((x) => x.statusCategory !== 'done').map((x) => [x.project, x.key]));
        return request(config.pastUrl + '?keys=' + encodeURIComponent(Array.from(keys.values()).join(',')));
    }

    /** The parents first, then the subtasks of those that came back, as Requests does. */
    async function readHistories(data) {
        const histories = new Map();
        const items = () => requestRules.build(data, workflowOf, histories);
        const read = (keys) => inParts(keys.filter((key) => !histories.has(key)), async (part) => {
            const found = await request(config.historyUrl, { keys: part });
            part.forEach((key) => histories.set(key, found[key] || []));
        });
        await read(requestRules.parentsToCheck(items()));
        await read(requestRules.subtasksToCheck(items(), histories));
        return Array.from(histories);
    }

    async function readMarks(data) {
        const items = requestRules.build(data, workflowOf, new Map()).filter((item) => !requestRules.isSettled(item) && item.tab !== 'missing' && item.tab !== 'waiting');
        const marks = [];
        await inParts(Array.from(new Set(items.flatMap((item) => [item.issue.key, item.parent?.key]).filter(Boolean))), async (part) => {
            marks.push(...await request(config.marksUrl, { keys: part }));
        });
        return marks;
    }

    function showStep(name) {
        state.step = name;
        renderSync();
    }

    async function sync() {
        if (state.step) return;
        state.error = '';
        showStep('data');
        try {
            // The first sync of the catalogs reads Jira too: it belongs to this button, not to opening the page.
            await catalog.ensure().catch(() => null);
            const data = await request(config.dataUrl + '?days=30');
            // Something can be written while the rest is read: the next sync tells more than this one.
            const next = api.kept(config.browseBase, Date.now(), { data, past: null, histories: [], marks: [], missing: [] });
            for (const [part, read] of [['past', readPast], ['history', readHistories], ['marks', readMarks]]) {
                showStep(part);
                try {
                    next[part === 'history' ? 'histories' : part] = await read(data);
                } catch (error) {
                    next.missing.push(part);
                }
            }
            state.kept = next;
            keep();
            notify(fmt(text.Synced, number(data.subtasks.length + data.parents.length)), next.missing.length ? 'warning' : 'success');
        } catch (error) {
            // The last good sync stays on show.
            state.error = error?.message || text.SyncFailed;
        }
        state.step = '';
        rebuild();
        render();
    }

    /** After a write from here: these rows as Jira has them, without another sync. */
    function touch(data) {
        if (!state.kept) return;
        state.kept = Object.assign({}, state.kept, { data, touchedAt: Date.now() });
        keep();
        rebuild();
        render();
        const open = taskById(drawer.id);
        if (open) drawer.update({ issue: open.issue, parent: open.virtual ? null : open.parent });
    }

    // ------------------------------------------------------------------ status changes and work logs

    let menu = null;   // the last one opened: { id, x, y, origin }

    const mover = window.ToolboxJiraMove.create({
        onDone(results) {
            results.forEach((r) => drawer.view.renew('issue', r.key));
            touch(api.merge(state.kept.data, results.filter((r) => r.issue).map((r) => r.issue)));
            // Written, but Jira did not say how it looks now.
            if (results.some((r) => (r.ok || r.stepsDone > 0) && !r.issue)) sync();
        },
        onLive(key) {
            const open = drawer.issue;
            if (open && (open.key === key || open.parent === key)) drawer.redraw();
            logTime.onLive(key);
            if (menu && taskById(menu.id)?.key === key && mover.menuOpen()) openMenu(taskById(menu.id), menu.x, menu.y, menu.origin);
        }
    });

    const choicesOf = (issues) => requestRules.moveChoices(issues, (issue) => {
        const routes = mover.routesFor(issue);
        if (routes) return routes;
        mover.loadLive(issue);
        return mover.live.get(issue.key)?.status === 'error' ? [] : null;
    })?.map((choice) => Object.assign(choice, { label: choice.skipped.length ? fmt(text['Bulk.Some'], choice.name, number(choice.rows.length), number(issues.length)) : choice.name })) ?? null;

    const moveOnly = (choice) => mover.start({ rows: choice.rows, parents: choice.parents, skipped: choice.skipped.map(({ issue, reason }) => ({ issue, reason: text['Skip.' + reason] })) });

    const logTime = window.ToolboxJiraWorklog.create({
        config, mover, choicesFor: choicesOf, onMoveOnly: moveOnly,
        async onLogged(keys, times) {
            touch(api.withTimes(state.kept.data, times));
            keys.forEach((key) => drawer.view.forget('timeline', key));
            // The hours of the day come from the logs: read again, those only.
            try {
                const past = await readPast(state.kept.data);
                state.kept = Object.assign({}, state.kept, { past, touchedAt: Date.now() });
                keep();
                rebuild();
                render();
            } catch (error) {
                // The next sync reads them.
            }
        },
        others: (keys) => state.tasks.filter((task) => !task.virtual && task.open && !keys.includes(task.key)).map((task) => task.issue),
        parentsReady: async () => []
    });

    const startLog = (tasks) => logTime.open({ issues: tasks.slice(0, config.maxLogIssues).map((task) => task.issue), today: state.today });

    /** Finishing a subtask asks for its hours first, as on the Requests screen. */
    function startChoice(choice) {
        if (requestRules.asksForLog(choice) && choice.rows.length <= config.maxLogIssues) logTime.open({ issues: choice.rows.map((x) => x.issue), today: state.today, choice });
        else moveOnly(choice);
    }

    function openMenu(task, x, y, origin) {
        menu = { id: task.id, x, y, origin };
        mover.openMenu({
            key: task.key, x, y, origin, onPick: startChoice, choices: task.virtual ? undefined : choicesOf([task.issue]),
            extra: task.virtual ? [{ label: text['Row.Accept'], icon: 'plus', run: () => accept(task) }] : [{ label: text['Row.Log'], icon: 'clock', run: () => startLog([task]) }]
        });
    }

    const accept = (task) => window.Toolbox.go(link(config.requestsUrl, { tab: 'waiting', key: task.key }));

    // ------------------------------------------------------------------ the panel at the side

    const drawer = window.ToolboxJiraDrawer.create({
        config, mover,
        mine: (issue) => state.tasks.some((task) => !task.virtual && task.key === issue.key),
        onLog: (issue) => startLog(state.tasks.filter((task) => task.key === issue.key)),
        onPick: startChoice,
        siblings: { here: (key) => state.tasks.some((task) => !task.virtual && task.key === key), open: (key) => select(key) },
        onSeen: () => { renderAsk(); renderFocus(); },
        onClose() {
            state.selected = null;
            root.querySelectorAll('.td-row.is-selected').forEach((row) => row.classList.remove('is-selected'));
        }
    });

    const rowOf = (id) => root.querySelector(`[data-td-row="${CSS.escape(id)}"]`);

    function mark(id) {
        state.selected = id;
        root.querySelectorAll('.td-row.is-selected').forEach((row) => row.classList.remove('is-selected'));
        rowOf(id)?.classList.add('is-selected');
    }

    function select(id) {
        const task = taskById(id);
        if (!task) return;
        mark(id);
        drawer.open({ id, issue: task.issue, parent: task.virtual ? null : task.parent, origin: rowOf(id) });
    }

    // ------------------------------------------------------------------ rendering

    function renderSync() {
        const { kept, step } = state;
        root.classList.toggle('is-syncing', Boolean(step));
        els.syncs.forEach((button) => { button.disabled = Boolean(step); });
        els.syncText.textContent = step ? text['Syncing.' + step] : text.Sync;
        const at = kept ? new Date(kept.syncedAt) : null;
        els.synced.textContent = at ? fmt(text.SyncedAt, f?.relative(at) || '') : text.Never;
        els.synced.title = at && f ? f.dateTime(at) : '';
    }

    const note = (tone, glyph, message, action) => `<p class="td-note is-${tone}">${icon(glyph, 16)}<span>${esc(message)}</span>${action || ''}</p>`;

    function renderNotes() {
        const { kept } = state;
        const notes = [];
        const again = `<button type="button" class="btn btn-outline-secondary btn-sm" data-td-again>${esc(text.Sync)}</button>`;
        if (state.error) notes.push(note('danger', 'circle-alert', state.error, `<button type="button" class="btn btn-outline-secondary btn-sm" data-td-again>${esc(text.Retry)}</button>`));
        if (kept) {
            const day = f ? f.instantDate(new Date(kept.syncedAt)) : '';
            if (day !== J.displayDate(state.today)) notes.push(note('warning', 'history', fmt(text['Note.Old'], f ? f.dateTime(new Date(kept.syncedAt)) : ''), again));
            else if (J.writtenAt() > Math.max(kept.syncedAt, kept.touchedAt || 0)) notes.push(note('info', 'refresh-cw', text['Note.Changed'], again));
            if (kept.missing?.length) notes.push(note('warning', 'triangle-alert', fmt(text['Note.Missing'], kept.missing.map((part) => text['Part.' + part]).join(', '))));
            if (kept.data.truncated) notes.push(note('warning', 'triangle-alert', fmt(text.Truncated, number(config.maxIssues))));
            if (state.unsaved) notes.push(note('warning', 'triangle-alert', text['Note.Storage']));
        }
        els.notes.innerHTML = notes.join('');
    }

    function kpi({ id, value, unit, detail, tone, href, share }) {
        return `<a class="td-kpi${tone ? ' is-' + tone : ''}" href="${esc(href)}" data-td-kpi="${id}">`
            + `<span class="td-kpi-label">${esc(text['Kpi.' + id])}</span>`
            + `<span class="td-kpi-value">${esc(value)}${unit ? `<small>${esc(unit)}</small>` : ''}</span>`
            + (share === undefined ? '' : `<span class="td-meter" aria-hidden="true"><i class="is-logged" style="width:${share}%"></i></span>`)
            + `<span class="td-kpi-detail">${esc(detail)}</span></a>`;
    }

    function renderKpis() {
        const n = rules.numbers(state.tasks, state.context);
        const left = n.logged === null ? 0 : Math.max(0, n.target - n.logged);
        els.kpis.innerHTML = [
            kpi({
                id: 'logged', value: n.logged === null ? '–' : hours(n.logged), unit: n.target ? fmt(text['Kpi.loggedOf'], hours(n.target)) : '', href: config.scheduleUrl,
                detail: n.logged === null ? text['Kpi.loggedUnknown'] : !n.target ? text['Kpi.loggedOff'] : left > 0 ? fmt(text['Kpi.loggedLeft'], hours(left)) : text['Kpi.loggedFull'],
                tone: n.target && n.logged !== null && !left ? 'success' : '', share: n.target ? Math.min(100, Math.round((n.logged || 0) / n.target * 100)) : 0
            }),
            kpi({ id: 'late', value: number(n.late), href: link(config.requestsUrl, { tab: 'all', chip: 'overdue' }), tone: n.late ? 'danger' : '', detail: n.late ? fmt(text['Kpi.lateDetail'], number(n.lateDoing), number(n.lateMost)) : text['Kpi.lateNone'] }),
            kpi({ id: 'today', value: number(n.today), href: config.scheduleUrl, tone: '', detail: n.today ? fmt(text['Kpi.todayDetail'], hours(n.todayHours)) : text['Kpi.todayNone'] }),
            kpi({ id: 'waiting', value: number(n.waiting), href: link(config.requestsUrl, { tab: 'waiting' }), tone: n.waiting ? 'warning' : '', detail: n.waiting ? text['Kpi.waitingDetail'] : text['Kpi.waitingNone'] })
        ].join('');
        els.focusCount.textContent = fmt(text['Focus.Count'], number(n.open));
    }

    const isFresh = (() => {
        let marks = null;
        let source = null;
        return (item) => {
            if (source !== state.kept?.marks) {
                source = state.kept?.marks;
                marks = new Map((source || []).map((m) => [m.key, m]));
            }
            return Boolean(issueRules.rowMarks(marks.get(item.issue.key), item.virtual ? null : marks.get(item.parent?.key), window.ToolboxJiraIssueView.seen.now)?.isNew);
        };
    })();

    function tags(task) {
        const pills = [];
        if (task.virtual) pills.push(`<span class="tbx-pill is-neutral">${esc(text['Row.NoSubtask'])}</span>`);
        if (task.daysLate > 0) pills.push(`<span class="tbx-pill is-danger">${esc(fmt(text['Tag.late'], number(task.daysLate)))}</span>`);
        if (task.held) pills.push(`<span class="tbx-pill is-warning">${esc(text[task.held === 'log' ? 'Tag.held' : 'Tag.logged'])}</span>`);
        return pills.join('');
    }

    function rowHtml(task) {
        const { issue, parent, virtual } = task;
        const sub = virtual ? [issue.issueType, issue.project].filter(Boolean).join(' · ') : parent ? `${parent.key} · ${parent.summary}` : issue.parentSummary || '';
        const time = virtual ? '' : task.estimated ? fmt(text['Row.Hours'], hours(task.logged), hours(task.estimate)) : text.NoEstimate;
        return `<li class="tbx-row tbx-row--two-line td-row${state.selected === task.id ? ' is-selected' : ''}" data-td-row="${esc(task.id)}" tabindex="0">`
            + '<div class="tbx-row-main">'
            + `<div class="td-row-top">${J.keyLink(issue.key, config.browseBase, text.OpenInJira, true)}${J.statusPill(issue.status, issue.statusTone)}${tags(task)}</div>`
            + `<div class="td-row-title">${esc(issue.summary)}</div>`
            + `<div class="tbx-row-sub">${esc(sub)}</div></div>`
            + `<div class="td-row-meta">${time ? `<span class="${task.estimated ? '' : 'is-warning'}">${esc(time)}</span>` : ''}<span>${issue.dueDate ? esc(J.displayDate(issue.dueDate)) : esc(text.NoDue)}</span></div>`
            + '<div class="td-row-actions">'
            + (virtual ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-td-accept>${icon('plus', 14)}${esc(text['Row.Accept'])}</button>`
                : `<button type="button" class="btn btn-outline-secondary btn-sm" data-td-log>${icon('clock', 14)}${esc(text['Row.Log'])}</button>`)
            + `<button type="button" class="btn tbx-icon-button" data-td-menu aria-haspopup="menu" aria-label="${esc(fmt(text['Row.Menu'], issue.key))}" title="${esc(fmt(text['Row.Menu'], issue.key))}">${icon('ellipsis', 16)}</button></div></li>`;
    }

    function renderFocus() {
        const groups = rules.focus(state.tasks, state.today);
        const shown = Object.keys(groups).filter((id) => groups[id].length);
        els.focus.innerHTML = shown.map((id) => {
            const list = groups[id];
            const all = state.open.has(id);
            const rows = all ? list : list.slice(0, SHOWN);
            return `<section class="td-group" aria-labelledby="td-group-${id}"><h3 class="td-group-title is-${id}" id="td-group-${id}">${esc(text['Group.' + id])}<span class="tbx-chip-count">${number(list.length)}</span></h3>`
                + `<ul class="td-rows">${rows.map(rowHtml).join('')}</ul>`
                + (list.length > SHOWN ? `<button type="button" class="td-more" data-td-more="${id}" aria-expanded="${all}">${esc(all ? text.Less : fmt(text.More, number(list.length - SHOWN)))}</button>` : '') + '</section>';
        }).join('') || `<div class="tbx-empty"><span class="tbx-empty-icon">${icon('circle-check', 20)}</span><p class="tbx-empty-text">${esc(text['Focus.Empty'])}</p>`
            + `<a class="btn btn-outline-secondary btn-sm" href="${esc(config.scheduleUrl)}">${esc(text['Open.Schedule'])}</a></div>`;
        els.logAll.disabled = !groups.doing.length && !groups.today.length;
    }

    const ASK_LINKS = {
        reopened: { tab: 'reopened' }, nolog: { tab: 'missing', chip: 'nolog' }, pending: { tab: 'pending' }, noestimate: { tab: 'all', chip: 'noestimate' },
        nodue: { tab: 'all', chip: 'nodue' }, nosubtask: { tab: 'missing', chip: 'nosubtask' }
    };
    const ASK_ICONS = { reopened: 'undo-2', nolog: 'clock', pending: 'circle-check', noestimate: 'timer', nodue: 'calendar', nosubtask: 'inbox', comments: 'message-square-text', hours: 'clock' };

    function reminderHtml(reminder) {
        const full = hours(scheduleRules.hoursPerDay(state.context.settings));
        const message = reminder.kind === 'today' ? fmt(text['Note.LogToday'], hours(reminder.logged), full, dayName(reminder.until), dayName(reminder.next))
            : reminder.until === state.today ? fmt(text['Note.LogLast'], dayName(reminder.date), hours(reminder.logged), full)
                : fmt(text['Note.LogUntil'], dayName(reminder.date), hours(reminder.logged), full, dayName(reminder.until));
        const monday = scheduleRules.monday(reminder.date);
        const href = monday === scheduleRules.monday(state.today) ? config.scheduleUrl : link(config.scheduleUrl, { week: monday });
        return `<li><a class="td-ask is-danger" href="${esc(href)}">${icon('clock', 16)}<span>${esc(message)}</span>${icon('chevron-right', 14)}</a></li>`;
    }

    function renderAsk() {
        const list = rules.attention(state.tasks, state.context, isFresh);
        els.ask.innerHTML = list.length ? '<ul class="td-asks">' + list.map((entry) => {
            if (entry.id === 'hours') return entry.reminders.map(reminderHtml).join('');
            const line = `${icon(ASK_ICONS[entry.id], 16)}<span>${esc(fmt(text['Ask.' + entry.id], number(entry.count)))}</span>`;
            if (entry.id !== 'comments') return `<li><a class="td-ask is-${entry.tone}" href="${esc(link(config.requestsUrl, ASK_LINKS[entry.id]))}">${line}${icon('chevron-right', 14)}</a></li>`;
            return `<li><p class="td-ask is-${entry.tone}">${line}</p><ul class="td-ask-items">${entry.items.slice(0, SHOWN).map((task) => `<li><button type="button" data-td-open="${esc(task.id)}"><strong>${esc(task.key)}</strong> ${esc(task.issue.summary)}</button></li>`).join('')}</ul></li>`;
        }).join('') + '</ul>' : `<p class="td-quiet">${icon('circle-check', 16)}${esc(text['Ask.Empty'])}</p>`;
    }

    function renderWeek() {
        const days = rules.week(state.tasks, state.context);
        const most = Math.max(...days.map((day) => Math.max(day.limit, day.logged + day.planned)), 1);
        els.week.innerHTML = days.map((day) => {
            const total = day.logged + day.planned;
            // What is above a full day is drawn in its own colour, taken off the last part.
            const over = day.limit ? Math.max(0, total - day.limit) : total;
            const planned = Math.max(0, day.planned - over);
            const logged = Math.max(0, day.logged - Math.max(0, over - day.planned));
            const share = (value) => `${Math.round(value / most * 1000) / 10}%`;
            const title = fmt(text['Week.Day'], fullDay(day.date), hours(day.logged), hours(day.planned), hours(day.limit));
            return `<div class="td-week-day${day.isToday ? ' is-today' : ''}${day.isPast ? ' is-past' : ''}" title="${esc(title)}"><span class="td-week-name">${esc(dayName(day.date))}</span>`
                + `<span class="td-meter" aria-hidden="true"><i class="is-logged" style="width:${share(logged)}"></i><i class="is-planned" style="width:${share(planned)}"></i><i class="is-over" style="width:${share(over)}"></i></span>`
                + `<span class="td-week-hours is-${day.state}">${esc(day.limit || total ? hours(total) : text['Week.Off'])}</span><span class="visually-hidden">${esc(title)}</span></div>`;
        }).join('');
    }

    function renderParents() {
        const list = rules.parents(state.tasks);
        const all = state.open.has('parents');
        els.parents.innerHTML = list.length ? `<ul class="td-parents">${(all ? list : list.slice(0, SHOWN)).map(({ parent, open, need, unestimated }) => `<li><button type="button" class="td-parent" data-td-parent="${esc(parent.key)}">`
            + `<span class="td-parent-top"><strong>${esc(parent.key)}</strong><span class="${parent.daysLate > 0 ? 'is-danger' : ''}">${esc(parent.dueDate ? J.displayDate(parent.dueDate) : text.NoDue)}</span></span>`
            + `<span class="td-parent-title">${esc(parent.summary)}</span>`
            + `<span class="td-parent-meta">${esc([fmt(text['Parents.Meta'], number(open), hours(need)), unestimated ? fmt(text['Parents.NoEstimate'], number(unestimated)) : ''].filter(Boolean).join(' · '))}</span></button></li>`).join('')}</ul>`
            + (list.length > SHOWN ? `<button type="button" class="td-more" data-td-more="parents" aria-expanded="${all}">${esc(all ? text.Less : fmt(text.More, number(list.length - SHOWN)))}</button>` : '')
            : `<p class="td-quiet">${esc(text['Parents.Empty'])}</p>`;
    }

    function render() {
        // A row keeps the focus when it is drawn again.
        const active = document.activeElement?.closest?.('[data-td-row]')?.dataset.tdRow;
        els.day.textContent = fullDay(state.today);
        renderSync();
        renderNotes();
        els.empty.hidden = Boolean(state.kept) || Boolean(state.step);
        els.body.hidden = !state.kept;
        if (!state.kept) {
            els.logAll.disabled = true;
            return;
        }
        renderKpis();
        renderFocus();
        renderAsk();
        renderWeek();
        renderParents();
        if (active) rowOf(active)?.focus({ preventScroll: true });
    }

    // ------------------------------------------------------------------ events

    els.syncs.forEach((button) => button.addEventListener('click', sync));
    els.notes.addEventListener('click', (event) => { if (event.target.closest('[data-td-again]')) sync(); });

    function logStarted() {
        const groups = rules.focus(state.tasks, state.today);
        const list = groups.doing.concat(groups.today).filter((task) => !task.virtual);
        if (list.length) startLog(list);
        else notify(text.NothingToLog);
    }
    els.logAll.addEventListener('click', logStarted);

    root.addEventListener('click', (event) => {
        const more = event.target.closest('[data-td-more]');
        if (more) {
            const id = more.dataset.tdMore;
            if (!state.open.delete(id)) state.open.add(id);
            if (id === 'parents') renderParents();
            else renderFocus();
            root.querySelector(`[data-td-more="${id}"]`)?.focus({ preventScroll: true });
            return;
        }
        const open = event.target.closest('[data-td-open]');
        if (open) return void select(open.dataset.tdOpen);
        const parent = event.target.closest('[data-td-parent]');
        if (parent) {
            const found = rules.parents(state.tasks).find((x) => x.parent.key === parent.dataset.tdParent);
            if (found) {
                mark(null);
                drawer.open({ id: 'issue:' + found.parent.key, issue: found.parent, parent: null, origin: parent });
            }
            return;
        }
        const row = event.target.closest('[data-td-row]');
        if (!row || J.onKeyLink(event)) return;
        const task = taskById(row.dataset.tdRow);
        if (!task) return;
        if (event.target.closest('[data-td-log]')) startLog([task]);
        else if (event.target.closest('[data-td-accept]')) accept(task);
        else if (event.target.closest('[data-td-menu]')) {
            const button = event.target.closest('[data-td-menu]');
            const box = button.getBoundingClientRect();
            openMenu(task, box.left, box.bottom + 4, button);
        } else select(task.id);
    });
    root.addEventListener('contextmenu', (event) => {
        const row = event.target.closest('[data-td-row]');
        const task = row && taskById(row.dataset.tdRow);
        if (!task || event.target.closest('a')) return;
        event.preventDefault();
        const box = row.getBoundingClientRect();
        // The keyboard opens it without a place on the screen.
        openMenu(task, event.clientX || box.left + 24, event.clientY || box.bottom - 8, row);
    });
    els.focus.addEventListener('keydown', (event) => {
        if (event.key !== 'Enter' || event.target !== event.target.closest('[data-td-row]')) return;
        event.preventDefault();
        select(event.target.dataset.tdRow);
    });

    const rowsShown = () => Array.from(els.focus.querySelectorAll('[data-td-row]'));
    const current = () => taskById(document.activeElement?.closest?.('[data-td-row]')?.dataset.tdRow || state.selected);

    function step(delta) {
        const rows = rowsShown();
        const at = rows.findIndex((row) => row.dataset.tdRow === current()?.id);
        const next = rows[at < 0 ? 0 : Math.min(rows.length - 1, Math.max(0, at + delta))];
        next?.focus();
        if (next && drawer.isOpen()) select(next.dataset.tdRow);
    }

    const keys = window.Toolbox?.keys;
    if (keys) {
        const idle = () => !mover.menuOpen() && Boolean(state.kept);
        keys.add({ keys: 'j', display: ['J', 'K'], label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && idle(), run: () => step(1) });
        keys.add({ keys: 'k', hidden: true, label: text['Keys.NextPrev'], when: (e) => !e.shiftKey && idle(), run: () => step(-1) });
        keys.add({ keys: 'enter', label: text['Keys.Open'], when: () => false, run() { } });
        keys.add({ keys: 'l', label: text['Keys.Log'], when: () => idle() && Boolean(current()) && !current().virtual, run: () => startLog([current()]) });
        keys.add({
            keys: 't', label: text['Keys.Menu'], when: () => idle() && Boolean(current()),
            run() {
                const row = rowOf(current().id);
                const box = (row || els.focus).getBoundingClientRect();
                openMenu(current(), box.left + 24, Math.min(box.bottom - 4, window.innerHeight - 48), row);
            }
        });
        keys.add({ keys: 'escape', hidden: true, label: '', when: () => drawer.isOpen() && !mover.menuOpen(), run: () => drawer.close() });
    }

    const palette = window.Toolbox?.palette;
    if (palette) {
        palette.add({ id: 'td-sync', label: text['Cmd.sync'], icon: 'refresh-cw', keywords: 'dong bo cong viec jira sync refresh', run: sync });
        palette.add({ id: 'td-log', label: text['Cmd.log'], icon: 'clock', keywords: 'log gio worklog thoi gian', run: logStarted });
        palette.add({ id: 'td-search', label: text['Cmd.search'], icon: 'search', keywords: 'tim kiem issue jql search', run: () => window.Toolbox.go(config.searchUrl) });
    }

    // Another window or screen of this browser synced, or wrote to Jira.
    window.addEventListener('storage', (event) => {
        if (event.key === config.storageKey) load();
        else if (event.key !== config.scheduleKey && event.key !== 'toolbox.jira.written.v1') return;
        rebuild();
        render();
    });
    // Shown again after a while, maybe on another day: "today" and "2 hours ago" move on, Jira is not asked.
    const again = () => {
        if (document.visibilityState !== 'visible' || state.step) return;
        if (isoToday() !== state.today) rebuild();
        render();
    };
    document.addEventListener('visibilitychange', again);
    window.addEventListener('resize', () => { if (isoToday() !== state.today) again(); else renderSync(); });
    window.addEventListener('toolbox:jira-catalog', () => {
        rebuild();
        render();
    });

    load();
    rebuild();
    render();
    // The catalogs kept on this side tell better where a parent stands; load() never reads Jira.
    catalog.load().catch(() => null);
})(window, document);
