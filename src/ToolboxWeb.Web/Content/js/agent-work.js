// AI work (/ai-work.html, Views/AgentWork/Index.cshtml, docs/AI_WORK_PLAN.md): the person's Jira issues
// and those an AI agent works on, read from the files the workflow keeps in the person's workspace. Which
// issues are listed, their subtasks and the bar that starts a step are in agent-work-issues.js. What comes next
// for an issue is decided in agent-work-rules.js. Two things are written, each when the person presses
// for it: their answers to decisions (a draft until "Save") and the results of tests they ran. The
// server refuses when the file is another one than this page showed, and copies it first. The AI runs
// in Claude Code with the command copied from here; what its sessions do comes from its hooks
// (AgentHookSetup), asked for every few seconds. The next step can also be run from here
// (AgentRunWorker): then the AI's questions are answered here too. While the page is on screen it asks every few seconds whether a file changed. Jira is
// read by the Sync button, and once by itself the first time; its statuses stay in this browser. What is
// written to Jira (subtasks, work logs, a status) is in agent-work-jira.js.
(function (window, document) {
    'use strict';

    const config = JSON.parse(document.getElementById('agent-work-config')?.textContent || 'null');
    const page = document.querySelector('[data-aw-page]');
    if (!config || !page) return;

    const rules = window.ToolboxAgentWorkRules;
    const J = window.ToolboxJira;
    const Toolbox = window.Toolbox;
    const text = config.text;
    const POLL_MS = 5000;
    const LIVE_MS = 3000;
    const DOCS = { plan: '02-analysis-and-plan.md', log: '03-execution-log.md', tests: '04-test-cases.md' };

    const el = (name) => document.querySelector(`[data-aw-${name}]`);
    const all = (selector, root) => Array.from((root || document).querySelectorAll(selector));
    const esc = (value) => String(value ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const fmt = (template, ...args) => String(template).replace(/\{(\d)\}/g, (_, n) => args[Number(n)] ?? '');
    const t = (key, ...args) => esc(fmt(text[key], ...args));
    const icon = (name, size) => Toolbox.icon(name, size || 16);
    // Text of a dossier: written as text, with its `code` marks and line breaks.
    const rich = (value) => esc(value).replace(/`([^`\n]+)`/g, '<code class="aw-inline">$1</code>').replace(/\n/g, '<br>');

    // ------------------------------------------------------------------ kept in this browser

    function read(key, fallback) {
        try {
            return Object.assign(fallback, JSON.parse(window.localStorage.getItem(key) || 'null'));
        } catch (error) {
            return fallback;
        }
    }

    function write(key, value) {
        try {
            window.localStorage.setItem(key, JSON.stringify(value));
        } catch (error) {
            // Private window or full storage: it lasts as long as the page.
        }
    }

    const prefs = read(config.prefsKey, { view: 'list', sources: [], hidden: {}, seenRuns: [], workflow: 'six', period: 'same' });
    // The last sync: every issue it read, the ones to list, the ones it was asked for, and with which query.
    const NO_JIRA = { at: null, issues: {}, listed: [], asked: [], jql: '', truncated: false, warnings: [] };
    let jira = read(config.jiraKey, { ...NO_JIRA });

    const asked = new URLSearchParams(window.location.search).get('key');
    const state = {
        files: null, rows: null, stamp: '', skipped: 0, error: '', filter: null, query: '', closed: false, picked: asked, tab: null, open: Boolean(asked),
        detail: null, detailError: '', changes: new Map(), doc: null, seen: new Map(), syncing: false,
        drafts: new Map(), read: new Set(), lines: null, failing: null, asking: null, sendingFiles: false, saving: false,
        live: { version: '', sessions: [], lastSignalAt: null, runs: [], paused: null }, hook: null, timeline: null, started: false,
        runner: null, reply: new Map(), sending: false, compare: null, compareError: '', ticked: new Set()
    };

    const request = (path, body) => J.request('/AgentWork/' + path, body, { token: config.token });
    const query = (values) => '?' + new URLSearchParams(values);
    const savePrefs = () => write(config.prefsKey, prefs);

    // ------------------------------------------------------------------ issues

    const GONE = { gone: true, status: '', statusCategory: '' };
    const jiraOf = (row) => jira.issues[row.key] || (jira.asked.includes(row.key) ? GONE : null);
    // state.files: the issues that have files, all of them. state.rows: what is listed.
    const merge = () => { if (state.files) state.rows = rules.mergeRows(state.files, jira.listed, Object.fromEntries(jira.listed.map((key) => [key, jira.issues[key]?.summary])), issues.choices, prefs.workflow, Boolean(jira.jql)); };
    const branches = window.ToolboxAgentWorkBranches.create({
        config, request, runner: () => state.runner, isBusy: (row) => Boolean(openRun(row)),
        onChange(moved) { if (moved) state.changes.delete(state.picked); if (state.rows) render(isTyping()); },
        onRunner(answer) { state.runner = answer; Toolbox.notify(text['Settings.Saved'], 'success'); loadLive(); }
    });
    /** The copies are read again after a run and after a change of the files. */
    const branchStamp = (row) => { const last = state.live.runs.find((x) => x.key === row.key); return `${row.changedAt}|${last ? last.id + last.state : ''}`; };
    const jiraPart = config.jiraBase ? window.ToolboxAgentWorkJira.create({ config, jiraOf, titleOf: (row) => titleOf(row), madeOf: (key) => prefs.made?.[key], onMade, markDone, onWritten }) : null;
    const issues = window.ToolboxAgentWorkIssues.create({
        config, prefs, savePrefs, request, jiraOf, mover: () => jiraPart?.mover, runner: () => state.runner, liveOf: (row) => liveOf(row), canRun: (row) => canRun(row), startRun: (body, quiet) => startRun(body, quiet),
        onChange(force) { merge(); render(!force && issues.isBusy()); },
        onFrom() { syncJira(true); }
    });
    function onMade(key, made) {
        prefs.made = { ...prefs.made, [key]: { ...prefs.made?.[key], ...made } };
        savePrefs();
        render();
    }

    async function markDone(keys) {
        const rows = keys.map(rowOf).filter(Boolean);
        rows.forEach((row) => state.ticked.delete(row.key));
        for (const row of rows) await issues.choose(row, { closedAt: new Date().toISOString() });
        if (rows.some((row) => issues.choices[row.key]?.closedAt)) Toolbox.notify(fmt(text['Settle.Done'], rows.map((x) => x.key).join(', ')), 'success');
    }

    /** What was just written is put into the last sync: a search in Jira can be a moment behind. */
    function onWritten(parentKey, list) {
        list.forEach((x) => {
            const subtasks = jira.issues[parentKey]?.subtasks;
            const now = { status: x.status, statusCategory: x.statusCategory, dueDate: x.dueDate, daysLate: x.daysLate || 0, estimateHours: x.estimateHours, loggedHours: x.loggedHours };
            const known = x.key === parentKey ? jira.issues[x.key] : subtasks?.find((s) => s.key === x.key);
            if (known) Object.assign(known, now);
            else if (x.key !== parentKey) subtasks?.push({ key: x.key, summary: x.summary, assignee: x.assignee, mine: true, ...now });
        });
        write(config.jiraKey, jira);
        issues.forget();
        merge();
        render();
    }

    // "Stop following" lasts until one of the issue's files changes.
    const isHidden = (row) => prefs.hidden[row.key] === row.changedAt;
    const liveOf = (row) => rules.liveOf(state.live.sessions, row.key, new Date(), state.live.runs, (id) => prefs.seenRuns.includes(id));
    const openRun = (row) => state.live.runs.find((x) => x.key === row.key && rules.isOpenRun(x)) || null;
    // An issue somebody works on again is followed again.
    const reasonOf = (row) => { const live = liveOf(row); return isHidden(row) && !live ? 'hidden' : rules.reasonOf(row, jiraOf(row), live); };
    const groupOf = (row) => { const live = liveOf(row); return isHidden(row) && !live ? 'closed' : rules.groupOf(row, jiraOf(row), live); };
    const titleOf = (row) => row.title || jiraOf(row)?.summary || row.key;
    const rowOf = (key) => state.rows?.find((x) => x.key === key) || null;
    const openTests = (row) => row.mine - row.minePassed - row.mineFailed;

    const LOOK = {
        ask: ['message-square-text', 'warning'], permission: ['shield-check', 'warning'], stopped: ['circle-alert', 'danger'], run: ['loader-circle', 'accent'], queued: ['clock', 'muted'], outside: ['triangle-alert', 'danger'],
        error: ['circle-alert', 'danger'], mismatch: ['circle-alert', 'danger'], testfail: ['circle-alert', 'danger'], decide: ['list-checks', 'warning'], result: ['terminal', 'warning'], blocked: ['pause', 'warning'], approve: ['shield-check', 'warning'], unread: ['file-warning', 'warning'],
        verify: ['search', 'muted'], test: ['user', 'muted'], prepare: ['play', 'muted'], handover: ['package', 'success'], confirm: ['play', 'muted'], next: ['play', 'muted'], drift: ['git-compare', 'muted'], start: ['plus', 'muted'], passed: ['circle-check', 'muted'], settled: ['circle-check', 'success'], gone: ['file-warning', 'muted'], closed: ['circle-check', 'success'], hidden: ['eye-off', 'muted']
    };

    function needOf(row, reason) {
        switch (reason) {
            case 'decide': return fmt(text['Need.decide'], row.waiting);
            case 'run': return doingOf(liveOf(row));
            case 'stopped': return failureOf(liveOf(row).reason);
            case 'outside': return fmt(text['Need.outside'], rules.strayChanges(liveOf(row).run).length);
            case 'verify': return fmt(text['Need.verify'], rules.flowOf(row).verify);
            case 'test': return fmt(text['Need.test'], row.mine - openTests(row), row.mine);
            case 'next': return fmt(text['Need.next'], rules.runSteps(row, jiraOf(row), null));
            case 'drift': return fmt(text['Need.drift'], text['Stage.' + rules.STAGES[Math.min(rules.stageAt(row, jiraOf(row)), 6)].id].toLowerCase());
            default: return text['Need.' + reason];
        }
    }

    // ------------------------------------------------------------------ what an AI session does

    const baseName = (path) => path.split(/[\\/]/).pop();
    const failureOf = (reason) => text['Fail.' + reason] || text['Fail.unknown'];
    const atTime = (value) => Toolbox.format.time(value);

    /** "đang sửa E0802.cs": short enough for a row. */
    function doingOf(session) {
        const last = session?.last;
        if (session?.run && session.run.state !== 'running') return text['RunState.' + session.run.state];
        if (session?.state === 'background') return text['Doing.background'];
        if (!last || !text['Doing.' + last.kind]) return text['Doing.think'];
        const target = last.kind === 'read' || last.kind === 'edit' ? baseName(last.text) : last.kind === 'run' ? last.text.slice(0, 60) : last.text;
        return target ? fmt(text['Doing.' + last.kind], target) : text['Doing.think'];
    }

    function ageOf(row) {
        if (row.isNew) return jiraOf(row)?.dueDate ? fmt(text['Age.due'], J.displayDate(jiraOf(row).dueDate)) : '';
        const days = rules.daysSince(row.changedAt, new Date());
        return days ? fmt(text['Age.days'], days) : text['Age.today'];
    }

    function shown() {
        const words = state.query.trim().toLowerCase();
        return (state.rows || []).filter((row) => (!prefs.sources.length || row.sources.some((s) => prefs.sources.includes(s)))
            && (!words || `${row.key} ${titleOf(row)}`.toLowerCase().includes(words)));
    }

    const sorted = (rows) => rows.map((row) => ({ row, jira: jiraOf(row), live: liveOf(row) })).sort(rules.compare).map((x) => x.row);

    // ------------------------------------------------------------------ toolbar and counts

    function renderToolbar() {
        // The name says enough here; the whole path is in the hint.
        el('folder-text').textContent = baseName(config.workspace);
        el('folder').title = `${config.workspace}\n${el('folder').dataset.hint ||= el('folder').title}`;
        const names = [...new Set((state.rows || []).flatMap((x) => x.sources))].sort((a, b) => a.localeCompare(b));
        prefs.sources = prefs.sources.filter((x) => !state.rows || names.includes(x));
        const menu = el('sources');
        if (menu.dataset.names !== names.join()) {
            menu.dataset.names = names.join();
            menu.innerHTML = names.length ? names.map((x) => `<label><input class="form-check-input" type="checkbox" value="${esc(x)}" data-aw-source>${esc(x)}</label>`).join('') : `<span class="aw-muted">${t('Sources.None')}</span>`;
        }
        all('[data-aw-source]').forEach((x) => { x.checked = prefs.sources.includes(x.value); });
        el('source-text').textContent = !prefs.sources.length ? text['Sources.All'] : prefs.sources.length < 3 ? prefs.sources.join(', ') : fmt(text['Sources.Many'], prefs.sources.length);
        el('sync').disabled = state.syncing || !config.jiraBase || !state.rows;
        el('sync').classList.toggle('is-busy', state.syncing);
        el('from-text').textContent = issues.fromLabel();
        el('from').disabled = state.syncing || !config.jiraBase;
        el('jira').textContent = state.syncing ? text['Jira.Syncing'] : text.Sync;
        el('sync').title = `${text.SyncHint}\n${jira.at ? fmt(text['Jira.At'], Toolbox.format.relative(jira.at)) : text['Jira.Never']}`;
        all('[data-aw-view]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.awView === prefs.view)));
        const link = el('hook');
        const on = state.hook?.status.state === 'on';
        link.classList.toggle('is-on', on);
        el('hook-text').textContent = !state.hook ? text['Hook.Button'] : text[on ? 'Hook.On' : 'Hook.Off'];
        renderQueue();
        link.title = on && state.live.lastSignalAt ? fmt(text['Hook.LastSignal'], Toolbox.format.dateTime(state.live.lastSignalAt)) : text['Hook.Title'];
    }

    /** What runs and waits, and why nothing goes on. */
    function renderQueue() {
        const open = state.live.runs.filter(rules.isOpenRun);
        const waiting = open.filter((x) => x.state === 'queued').length;
        const box = el('queue');
        box.hidden = !open.length && !state.live.paused;
        box.innerHTML = box.hidden ? '' : `${state.live.paused ? `${icon('triangle-alert')}<span>${t('Queue.Paused.' + state.live.paused)}</span>${button('resumequeue', t('Queue.Resume'), 'play', 'primary')}` : `${icon('loader-circle')}<span>${t('Queue.Now', open.length - waiting, waiting)}</span>`}<span class="tbx-toolbar-spacer"></span>${open.length ? button('stopall', t('Queue.StopAll'), 'x') : ''}`;
        box.classList.toggle('is-paused', Boolean(state.live.paused));
    }

    function renderCounts() {
        const rows = shown();
        el('counts').innerHTML = rules.GROUPS.map((group) => {
            const own = rows.filter((x) => groupOf(x) === group);
            const oldest = Math.max(0, ...own.map((x) => rules.daysSince(x.changedAt, new Date())));
            const sub = !jira.at && (group === 'drift' || group === 'closed') ? text['Sub.noJira'] : group === 'ai' && state.hook && state.hook.status.state !== 'on' ? text['Sub.noHook'] : !own.length ? text['Sub.none'] : fmt(text['Sub.' + group], oldest);
            return `<button type="button" class="aw-count is-${group}${own.length ? '' : ' is-zero'}" data-aw-filter="${group}" aria-pressed="${state.filter === group}"><span class="aw-count-no">${own.length}</span><span class="aw-count-text"><span class="aw-count-name">${t('Group.' + group)}</span><span class="aw-count-sub">${esc(sub)}</span></span></button>`;
        }).join('');
    }

    // ------------------------------------------------------------------ list and board

    // Docs-as-State is the usual one: only the other is named in a list.
    const flowTag = (row) => (row.workflow === 'docs' || row.isNew ? '' : `<span class="aw-flow">${t('Flow.' + row.workflow)}</span>`);
    const flowName = (id) => text[`Flow.${id}Full`] || text['Flow.docs'];
    /** "2 hỏi lại" for the order "2 ask". */
    const orderName = (order) => String(order).replace(/ ask$/, ' ' + text['Step.Ask']);
    const mini = (row) => `<span class="aw-mini" aria-hidden="true">${rules.stagesOf(row, jiraOf(row), liveOf(row)).map((s) => `<i class="is-${s.state}"></i>`).join('')}</span>`;

    function rowHtml(row) {
        const reason = reasonOf(row);
        const [name, tone] = LOOK[reason];
        const old = row.isNew ? jiraOf(row)?.daysLate > 0 : groupOf(row) === 'you' && rules.daysSince(row.changedAt, new Date()) >= 3;
        const picked = row.key === state.picked;
        const at = jiraOf(row);
        const line = (html) => (groupOf(row) === 'closed' ? html : `<div class="aw-line"><label class="aw-tick"><input class="form-check-input" type="checkbox" value="${esc(row.key)}" data-aw-tick aria-label="${t('Tick', row.key)}"${state.ticked.has(row.key) ? ' checked' : ''}></label>${html}</div>`);
        return line(`<button type="button" class="aw-row${picked ? ' is-selected' : ''}" data-aw-pick="${esc(row.key)}"${picked ? ' aria-current="true"' : ''}>
            <span class="aw-row-icon is-${tone}">${icon(name)}</span>
            <span class="aw-row-main">
                <span class="aw-row-top"><span class="aw-key">${esc(row.key)}</span><span class="aw-row-need">${esc(needOf(row, reason))}</span><span class="aw-row-age${old ? ' is-old' : ''}">${esc(ageOf(row))}</span></span>
                <span class="aw-row-title">${esc(titleOf(row))}</span>
                <span class="aw-row-meta">${at?.status ? `<span>${esc(at.status)}</span>` : ''}${issues.rowHtml(row)}${row.sources.length ? `<span>${esc(row.sources.join(', '))}</span>` : ''}${flowTag(row)}${row.isNew ? '' : mini(row)}</span>
            </span></button>`);
    }

    const empty = (name, message, action) => `<div class="tbx-empty"><span class="tbx-empty-icon">${icon(name, 20)}</span><p class="tbx-empty-text">${message}</p>${action || ''}</div>`;
    const failed = (message, action) => `<div class="tbx-error-state" role="alert">${icon('circle-alert')}<div><p class="m-0">${esc(message)}</p><button type="button" class="btn btn-link btn-sm p-0" data-aw-act="${action}">${t('Retry')}</button></div></div>`;
    const skeleton = (count) => `<div class="aw-loading" role="status" aria-label="${t('Loading')}">${'<span class="tbx-skeleton"></span>'.repeat(count)}</div>`;

    function renderList() {
        const box = el('list');
        if (!state.rows) {
            box.innerHTML = state.error ? failed(state.error, 'reload') : skeleton(8);
            el('foot').innerHTML = '';
            return;
        }

        const rows = shown();
        const top = box.scrollTop;
        const focused = document.activeElement?.closest?.('[data-aw-list] [data-aw-pick]')?.dataset.awPick;
        const ticking = document.activeElement?.matches?.('[data-aw-tick]') && document.activeElement.value;
        const filtered = Boolean(state.filter || state.query || prefs.sources.length);
        box.innerHTML = rules.GROUPS.filter((group) => (state.filter ? group === state.filter : group !== 'closed' || state.closed)).map((group) => {
            const own = sorted(rows.filter((x) => groupOf(x) === group));
            return own.length ? `<h2 class="aw-group">${t('Group.' + group)}<span class="tbx-chip-count">${own.length}</span></h2>${own.map(rowHtml).join('')}` : '';
        }).join('') || empty('circle-check', t(filtered ? 'List.NoMatch' : 'List.Empty'), filtered ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-aw-act="clear">${t('ClearFilters')}</button>` : '');
        box.scrollTop = top;
        if (focused) box.querySelector(`[data-aw-pick="${focused}"]`)?.focus({ preventScroll: true });
        if (ticking) box.querySelector(`[data-aw-tick][value="${ticking}"]`)?.focus({ preventScroll: true });
        renderTicked();
        const closed = rows.filter((x) => groupOf(x) === 'closed').length;
        el('foot').innerHTML = (closed && !state.filter ? `<button type="button" class="btn btn-link" data-aw-act="closed">${t(state.closed ? 'List.HideClosed' : 'List.ShowClosed', closed)}</button>` : '')
            + (state.skipped ? `<span>${t('List.Skipped', state.skipped)}</span>` : '') + (jira.truncated ? `<span>${t('From.Truncated')}</span>` : '') + jira.warnings.map((x) => `<span>${esc(x)}</span>`).join('');
    }

    /** The issues ticked in the list, also those a filter hides now. */
    function renderTicked() {
        const open = new Set(state.rows.filter((x) => groupOf(x) !== 'closed').map((x) => x.key));
        state.ticked.forEach((key) => { if (!open.has(key)) state.ticked.delete(key); });
        const count = state.ticked.size;
        const seen = all('[data-aw-tick]:checked').length;
        const box = el('ticked');
        box.hidden = !count;
        box.innerHTML = count ? `<span role="status">${t('Ticked', count)}${seen < count ? ` ${t('Ticked.Hidden', count - seen)}` : ''}</span><span class="tbx-toolbar-spacer"></span>${button('runticked', t('Ticked.Run'), 'play', 'primary')}${button('settleticked', t('Settle'), 'check')}${button('untick', t('Ticked.Clear'), 'x')}` : '';
    }

    function renderBoard() {
        if (!state.rows) {
            el('board').innerHTML = state.error ? failed(state.error, 'reload') : skeleton(8);
            return;
        }

        const rows = shown().filter((x) => (state.filter ? groupOf(x) === state.filter : groupOf(x) !== 'closed'));
        el('board').innerHTML = rules.STAGES.map((stage, index) => {
            const own = sorted(rows.filter((x) => Math.min(rules.stageAt(x, jiraOf(x)), 6) === index));
            const by = stage.id === 'code' ? 'By.codeWork' : stage.by === 'you' ? 'By.youWork' : 'By.aiWork';
            return `<section class="aw-col"><h2 class="aw-col-head">${t('Stage.' + stage.id)}<span class="tbx-chip-count">${own.length}</span><small>${t(by)}</small></h2><div class="aw-cards">${own.map((row) => {
                const reason = reasonOf(row);
                const [name, tone] = LOOK[reason];
                return `<button type="button" class="aw-card${row.key === state.picked ? ' is-selected' : ''}" data-aw-pick="${esc(row.key)}"><span class="aw-row-top"><span class="aw-key">${esc(row.key)}</span>${flowTag(row)}<span class="aw-row-age">${esc(ageOf(row))}</span></span><span class="aw-card-title">${esc(titleOf(row))}</span><span class="aw-card-foot is-${tone}">${icon(name, 12)}<span>${esc(needOf(row, reason))}</span></span></button>`;
            }).join('')}</div></section>`;
        }).join('');
    }

    // ------------------------------------------------------------------ the block "your work now"

    const button = (act, label, name, kind) => `<button type="button" class="btn btn-${kind || 'outline-secondary'} btn-sm" data-aw-act="${esc(act)}">${name ? icon(name) : ''}${label}</button>`;
    /** Steps are run from the bar above; the command is for Claude Code. */
    const copyCommand = (command, kind = '') => (command ? `<code class="aw-command">${esc(command)}</code>${button('copy', t('Copy'), 'copy', kind)}` : '');

    function nowHtml(row, dossier) {
        const reason = reasonOf(row);
        const live = liveOf(row);
        const command = rules.commandOf(row, jiraOf(row), live);
        const tab = currentTab(row);
        const jump = (id, label, name, kind) => (tab === id ? '' : button('tab:' + id, label, name, kind));
        const block = (tone, name, title, body, actions) => `<section class="aw-now is-${tone}" aria-label="${t('Now.Label')}">${icon(name)}<div class="aw-now-main"><h3 class="aw-now-title">${title}</h3><div class="aw-now-text">${body}</div></div>${actions ? `<div class="aw-now-actions">${actions}</div>` : ''}</section>`;
        const will = dossier ? dossier.preview.filter((x) => x.action === 'will').length || dossier.scope.length : row.scope;
        const last = dossier?.commands[dossier.commands.length - 1];
        // The last one: the direction may be stopped by a question of the step before.
        const stopped = dossier?.steps.filter((x) => x.state === 'blocked').pop();
        const step = live?.steps ? t('Session.Step', orderName(live.steps)) : t('Session.NoStep');
        const run = live?.run;
        const stop = run && rules.isOpenRun(run) ? button('stop:' + run.id, t(run.state === 'queued' ? 'Run.Drop' : 'Run.Stop'), 'x') : '';
        const repair = rules.canRepair(row, reason) ? button('repair', t(['error', 'mismatch', 'testfail'].includes(reason) ? 'Run.Fix' : 'Run.Feedback'), 'message-square-text', ['error', 'mismatch', 'testfail'].includes(reason) ? 'primary' : '') : '';
        if (run?.request) return requestHtml(run, block, stop);
        // A script to run and questions can wait at the same time.
        const script = row.workflow === 'three' && rules.stateAt(row, 'plan') === 'blocked' && state.detail?.row.key === row.key && state.detail.checks.length ? `<p class="mt-2 mb-1">${t('Now.resultText')}</p>${scriptsHtml(row)}${attachHtml(row)}` : '';
        switch (reason) {
            case 'queued': return block('muted', 'clock', t('Now.queued', step), state.live.paused ? t('Queue.Paused.' + state.live.paused) : t('Now.queuedText', state.live.runs.filter((x) => rules.isOpenRun(x) && x.id < run.id).length, state.runner?.parallel || 1), stop);
            case 'outside': return block('danger', 'triangle-alert', t('Now.outside', rules.strayChanges(run).length), t('Now.outsideText', run.steps), jump('ai', t('Now.outsideShow'), 'eye', 'primary') + button('seenrun:' + run.id, t('Run.Seen'), 'check'));
            case 'ask': return block('warning', 'message-square-text', t('Now.ask'), `${live.said ? rich(live.said) + '<br>' : ''}<span class="aw-muted">${t('Now.askText')}</span>`, jump('ai', t('Tab.ai'), 'activity'));
            case 'permission': return block('warning', 'shield-check', t('Now.permission', live.reason || ''), `${live.said ? `<code class="aw-inline">${esc(live.said)}</code><br>` : ''}<span class="aw-muted">${t('Now.permissionText')}</span>`, jump('ai', t('Tab.ai'), 'activity'));
            case 'stopped': if (run) return block('danger', 'circle-alert', t('Now.runFailed', step), esc(failureOf(run.reason)), button('rerun:' + run.id, t('Run.Again'), 'play', 'primary') + jump('ai', t('Tab.ai'), 'activity') + button('seenrun:' + run.id, t('Run.Seen'), 'check'));
                return block('danger', 'circle-alert', t('Now.stopped'), `${esc(failureOf(live.reason))}<br><span class="aw-muted">${t('Now.stoppedText')}</span>`, jump('ai', t('Tab.ai'), 'activity'));
            case 'run': return block('accent', 'loader-circle', t('Now.run', step), `${esc(doingOf(live))} <span class="aw-muted">· ${t('Session.Since', atTime(live.last?.at || live.lastAt))}</span>`, jump('ai', t('Tab.ai'), 'activity') + stop);
            case 'error': return block('danger', 'circle-alert', t('Now.error'), last ? `<code class="aw-inline">${esc(last.command.replace(/`/g, ''))}</code>${last.notes ? '<br>' + rich(last.notes) : ''}` : t('Now.errorText'), repair + jump('tests', t('Tab.tests'), 'terminal') + button('open:log', t('Open.Log'), 'file-text'));
            case 'mismatch': return block('danger', 'circle-alert', t('Now.mismatch'), stopped?.result ? rich(stopped.result) : t('Now.mismatchText'), repair + jump('tests', t('Tab.tests'), 'list-checks') + button('open:log', t('Open.Log'), 'file-text'));
            case 'testfail': return block('danger', 'circle-alert', t('Now.testfail', row.mineFailed), t('Now.testfailText'), repair + jump('tests', t('Tab.tests'), 'list-checks'));
            case 'decide': return block('warning', 'list-checks', t('Now.decide', row.waiting), t('Now.decideText') + script, jump('decisions', t('Answer.Go'), 'list-checks', 'primary') + copyCommand(command));
            case 'result': return block('warning', 'terminal', t('Now.result'), `${t('Now.resultText')}${scriptsHtml(row)}${attachHtml(row)}`, copyCommand(command));
            case 'blocked': return block('warning', 'pause', t('Now.blocked'), stopped?.result ? rich(stopped.result) : t('Now.unreadText'), button('open:log', t('Open.Log'), 'file-text'));
            case 'approve': return block('warning', 'shield-check', t('Now.approve'), t('Now.approveText', will), button('approve', t('Run.Approve'), 'shield-check', 'primary') + jump('scope', t('Tab.scope'), 'eye') + copyCommand(command));
            case 'unread': return block('warning', 'file-warning', t('Now.unread'), row.problems.map((x) => t('Problem.' + x)).join('<br>') || t('Now.unreadText'), button('open:log', t('Open.Log'), 'file-text'));
            case 'verify': return block('accent', 'search', t('Now.verify'), t('Now.verifyText', row.criteria, rules.flowOf(row).verify), copyCommand(command));
            case 'test': return block('warning', 'user', t('Now.test', openTests(row)), t('Now.testText'), jump('tests', t('Result.Go'), 'list-checks', 'primary') + repair);
            case 'prepare': return block('accent', 'play', t('Now.prepare'), t('Now.prepareText'), repair + copyCommand(command));
            case 'handover': return block('success', 'package', t('Now.handover'), t('Now.handoverText'), jump('changes', t('Tab.changes'), 'file-diff') + repair);
            case 'confirm': {
                // It was tried and something is still open: running it again without another word would end the same.
                const again = stopped?.result && state.live.runs.some((x) => x.key === row.key && x.state === 'done' && x.steps === rules.flowOf(row).confirm);
                return block(again ? 'warning' : 'accent', again ? 'pause' : 'play', t(again ? 'Now.confirmAgain' : 'Now.confirm', rules.flowOf(row).confirm), (again ? rich(stopped.result) : t('Now.confirmText')) + script, jump('decisions', t('Tab.decisions'), 'list-checks') + copyCommand(command));
            }
            case 'next': return block('accent', 'play', t('Now.next', rules.nextSteps(row).join(', ')), t('Now.nextText'), copyCommand(command));
            // The bar above says it all.
            case 'start': return '';
            case 'passed': return block('muted', 'circle-check', t('Need.passed'), t('Now.passedText', jiraOf(row).status), '');
            case 'settled': return block('success', 'circle-check', t('Need.settled'), t('Now.settledText', Toolbox.format.dateTime(row.closedAt)), button('reopen', t('Reopen'), 'undo-2'));
            case 'gone': return block('muted', 'file-warning', t('Need.gone'), t('Now.goneText'), '');
            case 'drift': return block('muted', 'git-compare', t('Now.drift', jiraOf(row).status), t('Now.driftText'), button('hide', t('Hide'), 'eye-off'));
            case 'hidden': return block('muted', 'eye-off', t('Need.hidden'), t('Hidden'), button('unhide', t('Unhide'), 'eye'));
            default: return block('success', 'circle-check', t('Now.closed'), t('Now.closedText'), '');
        }
    }

    // ------------------------------------------------------------------ what a run waits for

    const replyOf = (request) => { if (!state.reply.has(request.id)) state.reply.set(request.id, { picks: {}, words: {}, note: '' }); return state.reply.get(request.id); };
    const answerTo = (reply, question, index) => (reply.words[index]?.trim() || (reply.picks[index] || []).join(', '));

    /** The questions as the AI put them, or the command it wants to run, with the person's answer. */
    function requestHtml(run, block, stop) {
        const request = run.request;
        const reply = replyOf(request);
        const off = state.sending ? ' disabled' : '';
        if (!request.questions.length) {
            return block('warning', 'shield-check', t('Now.permission', request.tool), `${request.why ? `<p class="m-0">${esc(request.why)}</p>` : ''}<pre class="aw-lines aw-snippet" tabindex="0">${esc(request.text)}</pre>
                <div class="aw-answers"><button type="button" class="btn btn-primary btn-sm" data-aw-act="allow:${run.id}"${off}>${icon('check')}${t('Reply.Allow')}</button><button type="button" class="btn btn-outline-secondary btn-sm" data-aw-act="refuse:${run.id}"${off}>${icon('x')}${t('Reply.Refuse')}</button></div>`, stop);
        }
        const ready = request.questions.every((q, n) => answerTo(reply, q, n));
        return block('warning', 'message-square-text', t('Now.ask'), `${request.questions.map((q, n) => `<fieldset class="aw-ask"><legend>${rich(q.question)}</legend>
                ${q.options.map((o, i) => `<label class="aw-ask-option"><input class="form-check-input" type="${q.many ? 'checkbox' : 'radio'}" name="aw-ask-${n}" id="aw-ask-${n}-${i}" value="${esc(o.label)}" data-aw-pick-answer="${n}"${(reply.picks[n] || []).includes(o.label) ? ' checked' : ''}${off}><span>${rich(o.label)}${o.description ? `<span class="aw-muted">${rich(o.description)}</span>` : ''}</span></label>`).join('')}
                <input class="form-control form-control-sm" id="aw-ask-${n}-words" value="${esc(reply.words[n] || '')}" placeholder="${t('Reply.Words')}" aria-label="${t('Reply.Words')}" autocomplete="off" data-aw-words="${n}"${off}></fieldset>`).join('')}
            <div class="aw-answers"><button type="button" class="btn btn-primary btn-sm" data-aw-act="reply:${run.id}" data-aw-reply${ready ? off : ' disabled'}>${icon('send')}${t('Reply.Send')}</button></div>`, stop);
    }

    async function sendReply(id, allow) {
        const run = state.live.runs.find((x) => x.id === id);
        if (!run?.request || state.sending) return;
        const reply = replyOf(run.request);
        state.sending = true;
        renderDetail();
        try {
            await request('Reply', { run: id, id: run.request.id, allow, note: reply.note, answers: Object.fromEntries(run.request.questions.map((q, n) => [q.question, answerTo(reply, q, n)])) });
            state.reply.delete(run.request.id);
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
        state.sending = false;
        await loadLive();
        renderDetail();
    }

    // ------------------------------------------------------------------ tabs of the detail

    const TABS = ['issue', 'subtasks', 'decisions', 'scope', 'changes', 'tests', 'ai', 'docs'];
    const USUAL = { ask: 'ai', permission: 'ai', stopped: 'ai', outside: 'ai', queued: 'ai', run: 'ai', error: 'tests', mismatch: 'tests', testfail: 'tests', decide: 'decisions', result: 'docs', confirm: 'decisions', approve: 'scope', verify: 'changes', test: 'tests', prepare: 'changes', handover: 'changes' };
    // Without files there is only what Jira says, and the AI at work.
    const tabsOf = (row) => (row.isNew ? ['issue', 'subtasks', 'ai'] : TABS);
    const currentTab = (row) => [state.tab, USUAL[reasonOf(row)], row.isNew ? 'issue' : 'docs'].find((x) => tabsOf(row).includes(x));
    const pill = (tone, label) => `<span class="tbx-pill is-${tone}">${label}</span>`;

    // ------------------------------------------------------------------ answers: a draft until "Save"

    // An issue that Jira closed, one that is not followed and one in two folders are only looked at.
    // While a run works on the files, the AI may be writing them.
    const isWritable = (row) => !rules.isClosed(jiraOf(row)) && !row.closedAt && !isHidden(row) && !openRun(row) && !row.problems.includes('twoFolders');
    const draftsOf = (key) => { if (!state.drafts.has(key)) state.drafts.set(key, new Map()); return state.drafts.get(key); };
    const answerNow = (key, decision) => state.drafts.get(key)?.get(decision.id) || rules.answerOf(decision);
    const dirtyOf = (key, dossier) => dossier.decisions.filter((x) => { const draft = state.drafts.get(key)?.get(x.id); return draft && !rules.isSameAnswer(draft, rules.answerOf(x)); });
    const readMark = (key, decision) => `${key}|${decision.id}|${rules.questionMark(decision)}`;
    const seenOf = (row, dossier) => dossier.decisions.filter((x) => x.line && x.proposal && !rules.isSettled(x) && !answerNow(row.key, x).choice && state.read.has(readMark(row.key, x)));
    let dirtyCount = 0;

    function lookOf(row, x) {
        if (!x.line) return ['danger', 'Dec.Unreadable'];
        if (rules.isSettled(x)) return x.status === 'Confirmed' ? ['success', 'Dec.Confirmed'] : ['neutral', 'Dec.NotApplicable'];
        const saved = rules.answerOf(x);
        const now = answerNow(row.key, x);
        if (!rules.isSameAnswer(now, saved)) return rules.isComplete(now) ? ['accent', 'Dec.Draft'] : ['warning', 'Dec.NeedsNote'];
        return saved.choice ? ['accent', 'Dec.Answered'] : x.status === 'Rejected' ? ['danger', 'Dec.Rejected'] : ['warning', 'Dec.Open'];
    }

    const CHOICE_KEY = { yes: 'Y', add: 'E', other: 'N' };

    function answersHtml(key, x) {
        const now = answerNow(key, x);
        const id = esc(x.id);
        return `<div class="aw-answers" role="group" aria-label="${t('Answer.Label', x.id)}">${rules.CHOICES.map((choice) => `<button type="button" class="tbx-chip" id="aw-answer-${id}-${choice}" data-aw-answer="${choice}" aria-pressed="${now.choice === choice}"${state.saving ? ' disabled' : ''}>${t('Answer.' + choice)}${CHOICE_KEY[choice] ? ` <kbd class="tbx-kbd" aria-hidden="true">${CHOICE_KEY[choice]}</kbd>` : ''}</button>`).join('')}</div>
            ${rules.needsNote(now.choice) ? `<div class="tbx-field"><label class="tbx-field-label" for="aw-note-${id}">${t('Answer.Hint.' + now.choice)}<span class="tbx-required" aria-hidden="true">*</span></label><textarea class="form-control" id="aw-note-${id}" rows="2" maxlength="4000" required data-aw-note="${id}"${state.saving ? ' disabled' : ''}>${esc(now.note)}</textarea></div>` : ''}`;
    }

    function agreeSeenHtml(row, dossier) {
        const count = seenOf(row, dossier).length;
        return `<button type="button" class="btn btn-outline-secondary btn-sm" data-aw-act="agreeseen" title="${t('Dec.AgreeSeenHint')}"${count && !state.saving ? '' : ' disabled'}>${icon('check')}${t('Dec.AgreeSeen', count)}</button>`;
    }

    function savebarHtml(row, dossier) {
        const dirty = dirtyOf(row.key, dossier);
        const off = (when) => (when || state.saving ? ' disabled' : '');
        const complete = dirty.every((x) => rules.isComplete(answerNow(row.key, x)));
        return `<span class="aw-muted" aria-live="polite">${t(!dirty.length ? 'Save.None' : complete ? 'Save.Count' : 'Save.Incomplete', dirty.length)}</span><span class="tbx-toolbar-spacer"></span>
            <button type="button" class="btn btn-link btn-sm" data-aw-act="lines"${off(!dirty.length || !complete)}>${t(state.lines ? 'Save.HideLines' : 'Save.Lines')}</button>
            <button type="button" class="btn btn-outline-secondary btn-sm" data-aw-act="discard"${off(!dirty.length)}>${t('Save.Discard')}</button>
            <button type="button" class="btn btn-${dirty.length ? 'primary' : 'outline-secondary'} btn-sm" data-aw-act="save"${off(!dirty.length || !complete)}>${icon('save')}${t('Save.Ok')}</button>`;
    }

    const linesBox = (row) => (state.lines?.key === row.key ? `<section aria-label="${t('Save.Lines')}"><h3 class="aw-h">${t('Save.LinesTitle', DOCS.plan)}</h3><div class="aw-lines">${state.lines.edits.map((x) => `<div class="is-at">${esc(x.id)} · ${t('Save.Line', x.line)}</div><div class="is-del">- ${esc(x.before)}</div><div class="is-add">+ ${esc(x.after)}</div>`).join('')}</div></section>` : '');

    // Only what depends on the draft, so that nobody's typing is drawn over.
    function refreshDraft(row, dossier, decision) {
        state.lines = null;
        const host = document.getElementById('aw-dec-' + decision.id);
        const [tone, label] = lookOf(row, decision);
        if (host) host.querySelector('[data-aw-pill]').innerHTML = pill(tone, t(label));
        const bar = document.querySelector('[data-aw-savebar]');
        if (bar) bar.innerHTML = savebarHtml(row, dossier);
        dirtyCount = countDirty();
    }

    function setAnswer(id, choice) {
        const row = rowOf(state.picked);
        const decision = state.detail?.dossier.decisions.find((x) => x.id === id);
        if (!row || !decision || state.saving) return;
        const now = answerNow(row.key, decision);
        // The same button again takes the answer back.
        draftsOf(row.key).set(id, { choice: now.choice === choice ? '' : choice, note: now.note, mark: rules.questionMark(decision) });
        state.lines = null;
        renderDetail();
        if (now.choice !== choice && rules.needsNote(choice)) document.getElementById('aw-note-' + id)?.focus();
    }

    // Counted from what was read last; the detail of another issue may not be here any more.
    const kept = new Map();
    function countDirty() {
        if (state.detail) kept.set(state.detail.row.key, dirtyOf(state.detail.row.key, state.detail.dossier).length);
        return [...kept.values()].reduce((sum, x) => sum + x, 0);
    }

    // The file changed: an answer to a question that reads differently now is not an answer any more.
    function dropOldDrafts(detail) {
        const drafts = state.drafts.get(detail.row.key);
        if (!drafts) return;
        const gone = [];
        drafts.forEach((draft, id) => {
            const decision = detail.dossier.decisions.find((x) => x.id === id);
            if (decision && !rules.isSettled(decision) && rules.questionMark(decision) === draft.mark) return;
            drafts.delete(id);
            if (draft.choice) gone.push(id);
        });
        if (gone.length) Toolbox.notify(fmt(text['Save.Dropped'], gone.join(', ')), 'warning');
    }

    const answersRequest = (row) => ({
        key: row.key, version: state.detail.versions[DOCS.plan],
        answers: dirtyOf(row.key, state.detail.dossier).map((x) => { const now = answerNow(row.key, x); return { id: x.id, line: x.line, choice: now.choice, note: rules.needsNote(now.choice) ? now.note : '' }; })
    });

    /** Sends something to be written, then reads the files again: also after a refusal, which often means they changed. */
    async function send(path, body, done) {
        if (state.saving) return false;
        state.saving = true;
        renderDetail();
        let ok = false;
        try {
            const answer = await request(path, body);
            ok = true;
            done?.(answer);
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
        state.saving = false;
        // A question asked before the write may bring the old files.
        await listing;
        await loadList(true);
        renderDetail();
        return ok;
    }

    async function saveAnswers(row) {
        const body = answersRequest(row);
        if (!body.answers.length) return;
        await send('Answers', body, () => {
            body.answers.forEach((x) => draftsOf(row.key).delete(x.id));
            state.lines = null;
            Toolbox.notify(fmt(text['Save.Done'], body.answers.length, DOCS.plan), 'success');
        });
    }

    async function toggleLines(row) {
        if (state.lines) { state.lines = null; renderDetail(); return; }
        try {
            const edits = await request('AnswerLines', answersRequest(row));
            if (state.picked !== row.key) return;
            state.lines = { key: row.key, edits };
            renderDetail();
            document.querySelector('.aw-pane .aw-lines')?.scrollIntoView({ block: 'nearest' });
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
            await loadList(true);
        }
    }

    // A proposal counts as read after a second in sight; one taller than the window when it fills most of it.
    let watcher = null;
    function watchProposals(row, dossier, host) {
        watcher?.disconnect();
        const boxes = all('[data-aw-proposal]', host);
        if (!boxes.length) return;
        const timers = new Map();
        watcher = new IntersectionObserver((entries) => entries.forEach((entry) => {
            const decision = dossier.decisions.find((x) => x.id === entry.target.dataset.awProposal);
            window.clearTimeout(timers.get(decision.id));
            const inSight = entry.intersectionRatio >= 0.8 || (entry.rootBounds && entry.intersectionRect.height >= entry.rootBounds.height * 0.6);
            if (!inSight || state.read.has(readMark(row.key, decision))) return;
            timers.set(decision.id, window.setTimeout(() => {
                state.read.add(readMark(row.key, decision));
                const old = host.querySelector('[data-aw-act="agreeseen"]');
                if (old && state.picked === row.key) old.outerHTML = agreeSeenHtml(row, dossier);
            }, 1000));
        }), { threshold: [0, 0.2, 0.4, 0.6, 0.8, 1] });
        boxes.forEach((x) => watcher.observe(x));
    }

    window.addEventListener('beforeunload', (event) => {
        if (!dirtyCount) return;
        event.preventDefault();
        event.returnValue = '';
    });
    Toolbox.pendingChanges?.add(() => dirtyCount);

    function decisionsPane(row, dossier) {
        if (!dossier.decisions.length) return empty('list-checks', t(rules.stateAt(row, 'questions') === 'pending' ? 'Dec.NotYet' : 'Dec.None'));
        const settled = rules.isSettled;
        const answered = (x) => settled(x) || Boolean(rules.answerOf(x).choice);
        const open = isWritable(row) ? dossier.decisions.filter((x) => x.line && !settled(x)) : [];
        const rest = dossier.decisions.filter(settled);
        // Open questions first, each group in the order of the file: a card stays where it is when it is answered.
        const list = dossier.decisions.filter((x) => !settled(x)).concat(rest);
        const unread = open.filter((x) => x.proposal && !answerNow(row.key, x).choice);
        return `<div class="aw-pane"><div class="aw-pane-head"><h3 class="aw-h">${t('Dec.Count', dossier.decisions.filter(answered).length, dossier.decisions.length)}</h3><span class="tbx-toolbar-spacer"></span>${unread.length > 1 ? agreeSeenHtml(row, dossier) : ''}</div>${list.map((x) => {
            const [tone, label] = lookOf(row, x);
            const canAnswer = open.includes(x);
            const answer = canAnswer ? '' : x.ticked ? (x.note ? t('Dec.AgreedNote') + ' ' + rich(x.note) : t('Dec.Agreed')) : x.note ? t('Dec.Other') + ' ' + rich(x.note) : '';
            return `${x === rest[0] && open.length ? `<p class="aw-muted">${t('Dec.SettledHint')}</p>` : ''}<article class="aw-dec"${canAnswer ? ` id="aw-dec-${esc(x.id)}" tabindex="0" data-aw-dec="${esc(x.id)}" aria-label="${esc(x.id + ' ' + x.topic)}"` : ''}><header class="aw-dec-head"><span class="aw-key">${esc(x.id)}</span><span class="aw-dec-topic">${rich(x.topic)}</span>${x.required ? '' : `<span class="aw-muted">${t('Dec.Optional')}</span>`}<span class="aw-dec-pill" data-aw-pill>${pill(tone, t(label))}</span></header>
                ${x.question ? `<p class="aw-dec-q">${rich(x.question)}</p>` : ''}
                ${x.more.length ? `<dl class="aw-map">${x.more.map((f) => `<dt>${esc(text['Dec.Field.' + f.name] || f.name)}</dt><dd>${rich(f.value)}</dd>`).join('')}</dl>` : ''}
                ${x.proposal ? `<div class="aw-dec-proposal"${canAnswer ? ` data-aw-proposal="${esc(x.id)}"` : ''}><strong>${t('Dec.Proposal')}</strong>${rich(x.proposal)}</div>` : ''}
                ${x.evidence ? `<details class="aw-more"><summary>${t('Dec.Why')}</summary><div>${rich(x.evidence)}</div></details>` : ''}
                ${canAnswer ? answersHtml(row.key, x) + askHtml(row, x) : answer ? `<p class="aw-dec-answer">${answer}</p>` : ''}</article>`;
        }).join('')}${linesBox(row)}</div>${open.length ? `<div class="aw-savebar" data-aw-savebar>${savebarHtml(row, dossier)}</div>` : ''}`;
    }

    /** Asking the AI back about its question; it answers in the file and nothing goes on meanwhile. */
    function askHtml(row, x) {
        if (!rules.flowOf(row).ask) return '';
        const id = esc(x.id);
        if (state.asking?.key !== row.key || state.asking.id !== x.id) return `<div>${button('askback:' + x.id, t('Dec.Ask'), 'message-square-text')}</div>`;
        return `<div class="tbx-field"><label class="tbx-field-label" for="aw-askback-${id}">${t('Dec.AskLabel')}<span class="tbx-required" aria-hidden="true">*</span></label><textarea class="form-control" id="aw-askback-${id}" rows="2" maxlength="4000" data-aw-askback>${esc(state.asking.note)}</textarea></div><div class="aw-answers"><button type="button" class="btn btn-primary btn-sm" data-aw-act="sendask"${state.asking.note.trim() ? '' : ' disabled'}>${icon('send')}${t('Dec.AskSend')}</button>${button('cancelask', t('Result.Cancel'))}</div>`;
    }

    // ------------------------------------------------------------------ files of the person

    /** Scripts of the AI that are only to look: what in them changes something is said before anybody runs them. */
    function scriptsHtml(row) {
        const checks = state.detail?.row.key === row.key ? state.detail.checks : [];
        return checks.map((x) => `<p class="m-0">${button('doc:' + x.name, esc(x.name), 'file-code')} ${x.writes.length ? `<span class="aw-late">${t('Script.Writes', x.writes.join(', '))}</span>` : `<span class="aw-muted">${t('Script.Reads')}</span>`}</p>`).join('');
    }

    const pictureUrl = (row, name) => '/AgentWork/Picture' + query({ key: row.key, name });

    function attachHtml(row) {
        const files = state.detail?.row.key === row.key ? state.detail.attachments : [];
        const off = state.sendingFiles ? ' disabled' : '';
        return `<div class="aw-drop" data-aw-drop tabindex="0" role="group" aria-label="${t('Attach.Label')}"><span class="aw-muted">${t(state.sendingFiles ? 'Attach.Sending' : 'Attach.Hint')}</span><label class="btn btn-outline-secondary btn-sm"${off}>${icon('paperclip')}${t('Attach.Pick')}<input type="file" class="visually-hidden" multiple data-aw-files${off}></label></div>
            ${files.length ? `<ul class="aw-attached">${files.map((x) => `<li>${x.readable ? `<a href="${esc(pictureUrl(row, x.name))}" target="_blank" rel="noopener"><img src="${esc(pictureUrl(row, x.name))}" alt="" loading="lazy"></a>` : icon('file-text')}<button type="button" class="btn btn-link btn-sm p-0" data-aw-act="openfile:attachments\\${esc(x.name)}">${esc(x.name)}</button><span class="aw-muted">${esc(Toolbox.format.dateTime(x.changedAt))}</span></li>`).join('')}</ul>` : ''}`;
    }

    async function sendFiles(files) {
        const row = rowOf(state.picked);
        if (!row || !files.length || state.sendingFiles || !isWritable(row)) return;
        const body = new FormData();
        body.append('key', row.key);
        // A pasted picture has no name of its own.
        files.forEach((x, n) => body.append('files', x, x.name === 'image.png' ? `anh-${Toolbox.format.dateTime(new Date()).replace(/[^0-9]+/g, '-')}${n ? '-' + n : ''}.png` : x.name));
        state.sendingFiles = true;
        renderDetail();
        try {
            const answer = await (await window.fetch('/AgentWork/Attach', { method: 'POST', headers: { RequestVerificationToken: config.token }, body })).json();
            if (!answer.success) throw new Error(answer.message);
            Toolbox.notify(fmt(text['Attach.Done'], answer.data.length), 'success');
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
        state.sendingFiles = false;
        await loadDetail(row.key);
        renderDetail();
    }

    const CHECK_ICON = { ok: 'circle-check', warning: 'triangle-alert', danger: 'circle-alert' };
    const checksHtml = (checks) => `<ul class="aw-checks">${checks.map((c) => `<li class="is-${c.ok ? 'ok' : c.level}">${icon(CHECK_ICON[c.ok ? 'ok' : c.level])}<span>${t(`Check.${c.id}.${c.ok ? 'ok' : 'no'}`, c.count, (c.keys || []).join(', '))}</span></li>`).join('')}</ul>`;
    // Issues that are closed in Jira are no longer in the way.
    const openKeys = (keys) => keys.filter((key) => { const row = state.files?.find((x) => x.key === key); return row && groupOf(row) !== 'closed'; });

    function scopePane(row, detail) {
        const dossier = detail.dossier;
        if (!dossier.preview.length && !dossier.scope.length) return empty('shield-check', t('Scope.None', rules.flowOf(row).plan));
        const table = (rows) => `<div class="aw-table-wrap"><table class="aw-table"><thead><tr><th>${t('Scope.Repo')}</th><th>${t('Scope.File')}</th><th>${t('Scope.Change')}</th><th>${t('Scope.Criteria')}</th></tr></thead><tbody>${rows.map((x) => `<tr><td>${rich(x.repo)}</td><td>${rich(x.target)}${x.block && x.block !== '-' ? `<br><span class="aw-muted">${rich(x.block)}</span>` : ''}</td><td>${rich(x.change)}</td><td class="is-mid">${rich(x.criteria)}</td></tr>`).join('')}</tbody></table></div>`;
        const by = (action) => dossier.preview.filter((x) => x.action === action);
        const rest = dossier.preview.filter((x) => !['will', 'conditional'].includes(x.action));
        const waiting = reasonOf(row) === 'approve';
        const changes = state.changes.get(row.key);
        if (waiting && !changes) loadChanges(row.key);
        const open = changes?.repos ? changes.repos.flatMap((r) => r.files.map((f) => f.file.path)) : null;
        const shared = openKeys([...new Set(detail.shared.flatMap((x) => x.keys))]);
        const scripts = dossier.scope.filter((x) => x.kind === 'script' && /\.sql$/i.test(x.path)).map((x) => x.path);
        return `<div class="aw-pane">
            ${waiting ? `<h3 class="aw-h">${t('Scope.Checks')}</h3>${checksHtml(rules.approvalChecks(row, { shared, open, scripts, busy: state.hook?.status.state === 'on' ? rules.busyWith(row, state.files, state.live.sessions, new Date(), state.live.runs) : null }))}` : ''}
            ${by('will').length ? `<div class="aw-pane-head"><h3 class="aw-h">${t('Scope.Will', by('will').length)}</h3>${pill(row.locked ? 'success' : 'warning', t(row.locked ? 'Scope.Locked' : 'Scope.Draft'))}</div>${table(by('will'))}` : ''}
            ${by('conditional').length ? `<h3 class="aw-h">${t('Scope.Conditional')}</h3>${table(by('conditional'))}` : ''}
            ${rest.length ? `<details class="aw-more"><summary>${t('Scope.Rest', rest.length)}</summary><div>${table(rest)}</div></details>` : ''}
        </div>`;
    }

    const linesHtml = (file) => (file.binary ? `<p class="aw-muted aw-change-note">${t('Changes.Binary')}</p>` : `<div class="aw-lines">${file.lines.map((x) => `<div class="${{ '+': 'is-add', '-': 'is-del', '@': 'is-at' }[x.kind] || ''}">${x.kind === '@' ? '' : esc(x.kind) + ' '}${esc(x.text)}</div>`).join('')}</div>${file.cut ? `<p class="aw-muted aw-change-note">${t('Changes.Cut')}</p>` : ''}`);

    function changeHtml(row, place, change) {
        const file = change.file;
        const id = place + '|' + file.path;
        // A file counts as seen until its change is another one.
        const mark = `${file.added}/${file.removed}/${file.lines.length}`;
        const seen = state.seen.get(row.key + '|' + id) === mark;
        const shared = openKeys(change.shared);
        return `<details class="aw-change" data-aw-file="${esc(id)}" data-mark="${mark}"${seen ? '' : ' open'}><summary>${icon('chevron-right').replace('class="', 'class="aw-turn ')}<span class="aw-file">${esc(file.path)}</span>${file.change === 'changed' ? '' : pill('neutral', t('Changes.' + file.change))}${change.inScope === null ? '' : pill(change.inScope ? 'success' : 'danger', t(change.inScope ? 'Changes.InScope' : 'Changes.OutOfScope'))}<span class="aw-num aw-plus">+${file.added}</span><span class="aw-num aw-minus">−${file.removed}</span><label class="aw-seen"><input class="form-check-input" type="checkbox" data-aw-seen${seen ? ' checked' : ''}>${t('Changes.Seen')}</label></summary>${shared.length ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Changes.Shared', shared.join(', '))}</span></p>` : ''}${linesHtml(file)}</details>`;
    }

    function changesPane(row, detail) {
        const changes = state.changes.get(row.key);
        if (!changes) {
            loadChanges(row.key);
            return skeleton(6);
        }
        if (changes.error) return `<div class="aw-pane">${failed(changes.error, 'changes')}</div>`;
        const scripts = detail.files.filter((x) => /\.sql$/i.test(x.name) && x.readable);
        const files = changes.repos.flatMap((r) => r.files.concat(r.commits.flatMap((c) => c.files)));
        const out = files.filter((x) => x.inScope === false).length;
        if (!files.length && !scripts.length && changes.repos.every((r) => r.branch)) return empty('file-diff', t(rules.stateAt(row, 'code') === 'done' ? 'Changes.Clean' : 'Changes.None'));
        const seen = (r, c) => (c ? c.hash : r.repo + '|open');
        return `<div class="aw-pane">
            <div class="aw-pane-head"><h3 class="aw-h">${t('Changes.Files', new Set(changes.repos.flatMap((r) => r.files.concat(r.commits.flatMap((c) => c.files)).map((x) => r.repo + x.file.path))).size)}</h3><span class="aw-num aw-plus">+${files.reduce((n, x) => n + x.file.added, 0)}</span><span class="aw-num aw-minus">−${files.reduce((n, x) => n + x.file.removed, 0)}</span><span class="tbx-toolbar-spacer"></span>${button('changes', t('Changes.Reload'), 'refresh-cw')}</div>
            ${out ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Changes.OutWarning', out)}</span></p>` : ''}
            ${changes.repos.map((r) => `<div class="aw-repo-head"><span class="aw-repo-name">${icon('folder', 14)}${esc(r.repo)}</span><span class="aw-muted">${r.branch ? t('Changes.Branch', r.branch) : t('Changes.NoRepo')}</span></div>
                ${r.files.length ? `<h4 class="aw-h4">${t('Changes.Open', r.files.length)}</h4>${r.files.slice().sort((a, b) => Number(a.inScope !== false) - Number(b.inScope !== false)).map((x) => changeHtml(row, seen(r), x)).join('')}` : ''}
                ${r.commits.map((c) => `<h4 class="aw-h4"><code class="aw-inline">${esc(c.hash)}</code> ${esc(c.subject)} <span class="aw-muted">${esc(Toolbox.format.dateTime(c.at))}</span></h4>${c.files.map((x) => changeHtml(row, seen(r, c), x)).join('')}`).join('')}
                ${r.branch && !r.files.length && !r.commits.length ? `<p class="aw-muted">${t('Changes.Clean')}</p>` : ''}`).join('')}
            ${scripts.length ? `<div class="aw-repo-head"><span class="aw-repo-name">${icon('database', 14)}${t('Changes.Script')}</span></div>${scripts.map((x) => button('doc:' + x.name, esc(x.name), 'file-code')).join('')}` : ''}
        </div>`;
    }

    async function saveResult(row, line, passed) {
        const test = state.detail?.dossier.tests.find((x) => x.line === line);
        const note = passed ? '' : state.failing?.note.trim() || '';
        if (!test) return;
        if (!passed && !note) { Toolbox.notify(fmt(text['Result.Needed'], test.id), 'warning'); document.getElementById('aw-fail-' + line)?.focus(); return; }
        // Pressed again: it says so already, and the evidence would only grow.
        if (passed && /^\W*passed\W*$/i.test(test.status)) return;
        await send('Result', { key: row.key, version: state.detail.versions[DOCS.tests], id: test.id, line, passed, note }, () => {
            state.failing = null;
            Toolbox.notify(fmt(text[passed ? 'Result.Passed' : 'Result.Failed'], test.id, DOCS.tests), 'success');
        });
    }

    const RESULT = { passed: 'success', failed: 'danger', none: 'neutral', skipped: 'neutral' };

    function testsPane(row, dossier) {
        if (!dossier.criteria.length && !dossier.tests.length && !dossier.commands.length) return empty('list-checks', t('Tests.Empty'));
        const of = (id) => dossier.tests.filter((x) => new RegExp(`(^|[^A-Z0-9])${id}(?![0-9A-Z])`).test(x.criteria));
        const named = new Set(dossier.criteria.flatMap((c) => of(c.id)));
        const other = dossier.tests.filter((x) => !named.has(x));
        // Results are the person's to write once there is code to test.
        const canRecord = isWritable(row) && rules.stageAt(row, jiraOf(row)) >= 4;
        const failing = (x) => state.failing?.key === row.key && state.failing.line === x.line;
        const press = (x, name, on) => `<button type="button" id="aw-result-${x.line}-${name}" data-aw-act="${name}:${x.line}" aria-pressed="${on}"${state.saving ? ' disabled' : ''}>${icon(name === 'pass' ? 'check' : 'x')}${t(name === 'pass' ? 'Tests.passed' : 'Tests.failed')}</button>`;
        const sideHtml = (x) => (x.who === 'user' && canRecord && x.hasStatus && x.state !== 'skipped'
            ? `<div class="tbx-segmented" role="group" aria-label="${t('Result.Label', x.id)}">${press(x, 'pass', x.state === 'passed' && !failing(x))}${press(x, 'fail', x.state === 'failed' || failing(x))}</div>` : pill(RESULT[x.state], t('Tests.' + x.state)));
        const failHtml = (x) => (failing(x) ? `<div class="aw-test-note"><div class="tbx-field"><label class="tbx-field-label" for="aw-fail-${x.line}">${t('Result.Why')}<span class="tbx-required" aria-hidden="true">*</span></label><textarea class="form-control" id="aw-fail-${x.line}" rows="2" maxlength="4000" required data-aw-fail${state.saving ? ' disabled' : ''}>${esc(state.failing.note)}</textarea></div><div class="aw-answers">${button('savefail:' + x.line, t('Result.Save'), null, 'primary')}${button('cancelfail', t('Result.Cancel'))}</div></div>` : '');
        const testHtml = (x) => `<div class="aw-test"><div class="aw-test-main"><span><strong>${esc(x.id)}</strong> · ${t(x.who === 'user' ? 'Tests.ByYou' : 'Tests.ByAi')}</span>${x.preparation && x.preparation !== '-' ? `<span class="aw-muted">${t('Tests.Before')} ${rich(x.preparation)}</span>` : ''}<span>${rich(x.steps)}</span><span class="aw-muted">${t('Tests.Expected')} ${rich(x.expected)}</span>${x.evidence ? `<span class="aw-muted">${t('Tests.Evidence')} ${rich(x.evidence)}</span>` : ''}${x.who === 'user' && canRecord && !x.hasStatus ? `<span class="aw-muted">${t('Result.NoColumn')}</span>` : ''}</div>${sideHtml(x)}${failHtml(x)}</div>`;
        const stateOf = (list) => (!list.length ? ['neutral', t('Tests.NoTest')] : list.some((x) => x.state === 'failed') ? ['danger', t('Tests.failed')] : list.every((x) => x.state === 'passed' || x.state === 'skipped') ? ['success', t('Tests.passed')] : ['neutral', t('Tests.Progress', list.filter((x) => x.state === 'passed').length, list.length)]);
        return `<div class="aw-pane">${canRecord && rules.flowOf(row).folder ? `<h3 class="aw-h">${t('Attach.Title')}</h3><div>${attachHtml(row)}</div>` : ''}<h3 class="aw-h">${t('Tests.Criteria')}</h3>
            ${dossier.criteria.map((c) => `<section class="aw-ac"><header class="aw-ac-head"><span class="aw-key">${esc(c.id)}</span><span class="aw-ac-text">${rich(c.text)}</span>${pill(...stateOf(of(c.id)))}</header>${of(c.id).map(testHtml).join('')}</section>`).join('')}
            ${other.length ? `<section class="aw-ac"><header class="aw-ac-head"><span class="aw-ac-text">${t('Tests.Other')}</span></header>${other.map(testHtml).join('')}</section>` : ''}
            <h3 class="aw-h">${t('Tests.Commands')}</h3>
            ${dossier.commands.length ? `<div class="aw-table-wrap"><table class="aw-table"><thead><tr><th>${t('Tests.Stage')}</th><th>${t('Tests.Command')}</th><th>${t('Tests.Exit')}</th><th>${t('Tests.Result')}</th></tr></thead><tbody>${dossier.commands.slice().reverse().map((x) => `<tr><td class="is-mid">${esc(x.stage)}</td><td>${rich(x.command)}${x.notes ? `<br><span class="aw-muted">${rich(x.notes)}</span>` : ''}</td><td class="is-mid">${esc(x.exitCode)}</td><td class="is-mid">${pill(RESULT[x.state], t('Tests.' + x.state))}</td></tr>`).join('')}</tbody></table></div>` : `<p class="aw-muted">${t('Tests.NoCommands')}</p>`}
        </div>`;
    }

    // ------------------------------------------------------------------ what the AI did

    const KIND_ICON = { read: 'file-text', search: 'search', edit: 'pencil', run: 'terminal', ask: 'message-square-text', permission: 'shield-check', web: 'external-link', agent: 'workflow', tool: 'blocks' };
    const durationOf = (ms) => (ms < 1000 ? '' : ms < 60000 ? fmt(text['Time.seconds'], Math.round(ms / 1000)) : fmt(text['Time.minutes'], Math.floor(ms / 60000), Math.round((ms % 60000) / 1000)));

    function eventHtml(event, running) {
        const target = event.text ? (event.kind === 'run' ? `<code class="aw-inline">${esc(event.text)}</code>` : `<span class="aw-file">${esc(event.text)}</span>`) : '';
        const side = event.ok === false ? pill('danger', t('Event.failed')) : event.ok === null && running && ['run', 'agent', 'ask'].includes(event.kind) ? pill('accent', t('Event.running')) : `<span class="aw-muted">${esc(durationOf(event.durationMs || 0))}</span>`;
        return `<li class="aw-event${event.ok === false ? ' is-failed' : ''}">${icon(KIND_ICON[event.kind] || 'activity', 14)}<span class="aw-event-main"><span class="aw-event-kind">${t('Event.' + event.kind)}</span> ${target}</span>${side}<time class="aw-muted" datetime="${esc(event.at)}">${esc(atTime(event.at))}</time></li>`;
    }

    const LIVE_TONE = { ask: 'warning', permission: 'warning', run: 'accent', stopped: 'danger' };

    /** @param current What the session of this turn does now ('ask', 'permission', 'run'), or '' for a turn that is over. */
    function turnHtml(turn, current) {
        const end = turn.end;
        const state = current ? pill(LIVE_TONE[current], t('Live.' + current)) : !end ? pill('neutral', t('State.unknown')) : end.kind === 'failed' ? pill('danger', failureOf(end.text)) : end.kind === 'interrupt' ? pill('warning', t('State.stopped')) : pill('success', t('State.done'));
        const count = turn.items.reduce((n, x) => n + x.events.length, 0);
        return `<section class="aw-run"><header class="aw-run-head"><h4 class="aw-h4">${turn.steps ? t('Session.Step', orderName(turn.steps)) : t(turn.asked ? 'Session.Message' : 'Session.Before')}</h4>${state}<span class="aw-muted">${esc(Toolbox.format.dateTime(turn.at))}${end ? ` · ${esc(durationOf(Math.max(1000, new Date(end.at) - new Date(turn.at))))}` : ''}</span></header>
            ${count ? `<ol class="aw-events">${turn.items.map((x) => (x.looked ? `<li class="aw-event-group"><details class="aw-more"><summary>${t('Event.Looked', x.events.length)}</summary><ol class="aw-events">${x.events.map((e) => eventHtml(e, false)).join('')}</ol></details></li>` : eventHtml(x.events[0], current === 'run'))).join('')}</ol>` : current ? `<p class="aw-muted">${t('Doing.think')}</p>` : end?.kind === 'stop' ? `<p class="aw-muted">${t('Session.Nothing')}</p>` : ''}</section>`;
    }

    function aiPane(row) {
        const timeline = state.timeline?.key === row.key ? state.timeline : null;
        if (!timeline || timeline.version !== state.live.version) loadTimeline(row.key);
        if (!timeline) return skeleton(6);
        if (timeline.error) return `<div class="aw-pane">${failed(timeline.error, 'timeline')}</div>`;
        const on = state.hook?.status.state === 'on';
        const own = state.live.runs.filter((x) => x.key === row.key);
        if (!timeline.events.length && !own.length) return empty('activity', t(on ? 'Session.None' : 'Session.NotConnected'), on ? '' : button('hook', t('Hook.Connect'), 'plug', 'primary'));
        const live = liveOf(row);
        const turns = rules.turnsOf(timeline.events);
        const newest = turns.find((x) => x.session === live?.id);
        return `<div class="aw-pane">${own.map(runHtml).join('')}${on || own.length ? '' : `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Session.Off')}</span></p>`}${turns.map((x) => turnHtml(x, x === newest && !x.end && reasonOf(row) !== 'stopped' ? rules.liveReason(live, new Date()) : '')).join('')}<p class="aw-muted">${t('Session.Privacy')}</p></div>`;
    }

    const RUN_TONE = { queued: 'neutral', preparing: 'accent', running: 'accent', checking: 'accent', done: 'success', failed: 'danger', stopped: 'warning' };

    /** One run that was started here: how it ended, what the AI said, and what changed meanwhile. */
    function runHtml(run) {
        const open = rules.isOpenRun(run);
        const stray = rules.strayChanges(run);
        const changes = run.report?.changes || [];
        const inScope = changes.filter((x) => x.place === 'scope');
        const others = changes.filter((x) => x.place === 'other');
        const unsure = changes.filter((x) => x.place === 'unsure');
        const list = (items) => `<ul class="aw-stray">${items.map((x) => `<li><span class="aw-file">${esc([x.repo, x.path].filter(Boolean).join('/') || x.repo)}</span>${pill(x.change === 'changed' || x.change === 'added' ? 'neutral' : 'danger', t('Stray.' + x.change))}${x.named ? pill('warning', t('Stray.Named')) : ''}</li>`).join('')}</ul>`;
        const took = run.startedAt && run.endedAt ? ` · ${esc(durationOf(Math.max(1000, new Date(run.endedAt) - new Date(run.startedAt))))}` : '';
        return `<section class="aw-run"><header class="aw-run-head">${icon('play', 14)}<h4 class="aw-h4">${t('Run.Title', orderName(run.steps))}</h4>${run.byItself ? `<span class="aw-flow">${t('Run.ByItself')}</span>` : ''}${pill(RUN_TONE[run.state], t('RunState.' + run.state))}<span class="aw-muted">${esc(Toolbox.format.dateTime(run.startedAt || run.queuedAt))}${took}</span></header>
            <div class="aw-run-body">
                ${run.reason && !open ? `<p class="m-0">${esc(failureOf(run.reason))}</p>` : ''}
                ${stray.length ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Stray.Warning', stray.length)}</span></p>${list(stray)}` : run.report ? `<p class="aw-ok">${icon('circle-check')}<span>${t(inScope.length ? 'Stray.InScope' : 'Stray.None', inScope.length)}</span></p>` : ''}
                ${run.report?.unread.length ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Stray.Unread', run.report.unread.join(', '))}</span></p>` : ''}
                ${inScope.length ? `<details class="aw-more"><summary>${t('Stray.ScopeList', inScope.length)}</summary><div>${list(inScope)}</div></details>` : ''}
                ${others.length ? `<details class="aw-more"><summary>${t('Stray.Others', others.length)}</summary><div>${list(others)}</div></details>` : ''}
                ${unsure.length ? `<details class="aw-more"><summary>${t('Stray.Unsure', unsure.length)}</summary><div><p class="aw-muted">${t('Stray.UnsureText')}</p>${list(unsure)}</div></details>` : ''}
                ${run.report?.denied.length ? `<details class="aw-more"><summary>${t('Run.Denied', run.report.denied.length)}</summary><div><ul class="aw-stray">${run.report.denied.map((x) => `<li><span class="aw-file">${esc(x)}</span></li>`).join('')}</ul></div></details>` : ''}
                ${run.answer ? `<details class="aw-more"${open ? '' : ' open'} data-aw-answer-of="${run.id}"><summary>${t(open ? 'Run.AnswerNow' : 'Run.Answer')}</summary><div class="aw-doc fx-md" data-aw-run-answer="${run.id}"></div></details>` : ''}
                ${open ? '' : `<div class="aw-answers">${stray.length && !prefs.seenRuns.includes(run.id) ? button('seenrun:' + run.id, t('Run.Seen'), 'check') : ''}${run.report?.backup ? button('backup:' + run.id, t('Run.Backup'), 'folder-open') : ''}${button('resume:' + run.id, t('Run.Resume'), 'copy')}</div>`}
            </div></section>`;
    }

    function renderAnswers(host) {
        all('[data-aw-run-answer]', host).forEach((box) => {
            const run = state.live.runs.find((x) => x.id === Number(box.dataset.awRunAnswer));
            if (window.ToolboxFiles?.markdown) window.ToolboxFiles.markdown.render(box, run.answer, { path: 'answer.md', rawUrl: () => '', openPath: () => {}, text: config.markdown });
            else box.textContent = run.answer;
        });
    }

    let timelineFor = '';
    async function loadTimeline(key) {
        const version = state.live.version;
        if (timelineFor === key + version) return;
        timelineFor = key + version;
        let answer;
        try {
            answer = { key, version, events: await request('Timeline' + query({ key })) };
        } catch (error) {
            answer = { key, version, error: error.message || text.LoadFailed };
        }
        if (timelineFor === key + version) timelineFor = '';
        state.timeline = answer;
        if (key === state.picked && currentTab(rowOf(key)) === 'ai') renderDetail();
    }

    function docsPane(row, detail) {
        const files = detail.files;
        if (!files.length) return empty('file-text', t('Docs.Empty'));
        const name = files.some((x) => x.name === state.doc?.name) ? state.doc.name : (files.find((x) => x.readable) || files[0]).name;
        if (state.doc?.name !== name || state.doc.key !== row.key) loadDoc(row.key, name);
        return `<div class="aw-pane"><div class="aw-pane-head"><div class="aw-docs">${files.map((x) => `<button type="button" class="tbx-chip" data-aw-act="doc:${esc(x.name)}" aria-pressed="${x.name === name}">${esc(x.name)}</button>`).join('')}</div></div>
            <div class="aw-pane-head"><span class="aw-muted aw-code">${esc(detail.place + '\\' + name)}</span><span class="tbx-toolbar-spacer"></span>${button('openfile:' + name, t('Open.File'), 'external-link')}</div>
            <div class="aw-doc fx-md" data-aw-doc></div>${copiesHtml(row, detail)}</div>`;
    }

    // With seconds: answers saved one after the other stand in the same minute.
    const momentOf = (at) => `${Toolbox.format.dateTime(at)}:${String(new Date(at).getSeconds()).padStart(2, '0')}`;

    function copiesHtml(row, detail) {
        if (!detail.copies.length) return '';
        return `<details class="aw-more" data-aw-copies><summary>${t('Copies.Title', detail.copies.length)}</summary><div><p class="aw-muted">${t('Copies.Hint')}</p><div class="aw-table-wrap"><table class="aw-table"><thead><tr><th>${t('Copies.At')}</th><th>${t('Copies.File')}</th><th></th></tr></thead><tbody>${detail.copies.map((x) => `<tr><td class="is-mid">${esc(momentOf(x.at))}</td><td>${esc(x.file)}</td><td class="is-mid">${x.isCurrent ? pill('neutral', t('Copies.Same')) : isWritable(row) ? button('restore:' + x.name, t('Copies.Restore'), 'undo-2') : ''}</td></tr>`).join('')}</tbody></table></div></div></details>`;
    }

    async function restore(row, name) {
        const copy = state.detail?.copies.find((x) => x.name === name);
        if (!copy) return;
        const ok = await Toolbox.confirm({ title: fmt(text['Copies.Confirm.Title'], copy.file), message: fmt(text['Copies.Confirm.Message'], momentOf(copy.at)), okText: text['Copies.Restore'], tone: 'danger' });
        if (ok) await send('Restore', { key: row.key, name, version: state.detail.versions[copy.file] }, () => { state.doc = null; Toolbox.notify(fmt(text['Copies.Done'], copy.file), 'success'); });
    }

    function renderDoc() {
        const box = document.querySelector('[data-aw-doc]');
        const doc = state.doc;
        if (!box || !doc) return;
        if (doc.error) box.innerHTML = failed(doc.error, 'doc:' + doc.name);
        else if (doc.text === undefined) box.innerHTML = skeleton(8);
        else if (/\.md$/i.test(doc.name) && window.ToolboxFiles?.markdown) {
            // Links and pictures of a dossier lead to files beside it: Files & folders opens those.
            const folder = state.detail.folder;
            window.ToolboxFiles.markdown.render(box, doc.text, { path: doc.name, rawUrl: () => '', openPath: (path) => openFile(folder + '\\' + path.replace(/\//g, '\\')), text: config.markdown });
        } else {
            const pre = document.createElement('pre');
            pre.textContent = doc.text;
            box.replaceChildren(pre);
        }
    }

    // ------------------------------------------------------------------ the detail

    function renderDetail() {
        const at = document.activeElement;
        const typed = at?.id && at.closest('[data-aw-detail], [data-aw-drawer]') ? { id: at.id, from: at.selectionStart, to: at.selectionEnd } : null;
        const open = Boolean(document.querySelector('[data-aw-copies][open]'));
        drawDetail();
        if (open) document.querySelector('[data-aw-copies]')?.setAttribute('open', '');
        // The same field or button again, with the caret where it was.
        const next = typed && document.getElementById(typed.id);
        if (next && next !== document.activeElement) {
            next.focus({ preventScroll: true });
            if (typeof typed.from === 'number' && next.setSelectionRange) next.setSelectionRange(typed.from, typed.to);
        }
        dirtyCount = countDirty();
    }

    function drawDetail() {
        const back = issues.hold();
        drawDetailNow();
        back();
    }

    function drawDetailNow() {
        const board = prefs.view === 'board';
        const host = el(board ? 'drawer' : 'detail');
        el(board ? 'detail' : 'drawer').innerHTML = '';
        const row = rowOf(state.picked);
        if (!row) {
            host.innerHTML = state.rows ? empty('list-checks', t('Pick')) : '';
            return;
        }

        const detail = state.detail?.row.key === row.key ? state.detail : null;
        const tab = currentTab(row);
        // The tab an issue opened on stays, also when the AI starts or ends while somebody reads.
        if (state.started) state.tab = tab;
        const at = jiraOf(row);
        const place = `${row.key}|${tab}`;
        const top = host.dataset.place === place ? host.scrollTop : 0;
        const closed = new Set(all('.aw-change:not([open])', host).map((x) => x.dataset.awFile));
        const subtasks = at?.subtasks?.length;
        const counts = {
            subtasks: subtasks ? [subtasks, ''] : null, decisions: row.waiting ? [row.waiting, ' is-warning'] : row.decisions ? [row.decisions, ''] : null, scope: row.scope ? [row.scope, ''] : null,
            ai: liveOf(row) ? ['●', reasonOf(row) === 'run' ? ' is-live' : ' is-warning'] : null,
            tests: rules.stageAt(row, at) >= 4 && openTests(row) && groupOf(row) !== 'closed' ? [openTests(row), ' is-warning'] : row.mine ? [row.mine, ''] : null
        };
        const panes = { issue: () => '<div class="aw-pane" data-aw-issue></div>', subtasks: () => `<div class="aw-pane">${issues.subtasksHtml(row, detail?.dossier)}</div>`, decisions: () => decisionsPane(row, detail.dossier), scope: () => scopePane(row, detail), changes: () => changesPane(row, detail), tests: () => testsPane(row, detail.dossier), ai: () => aiPane(row), docs: () => docsPane(row, detail) };
        host.innerHTML = `<header class="aw-head">
                <button type="button" class="btn btn-outline-secondary btn-sm aw-back" data-aw-act="back">${icon('arrow-left')}${t('Back')}</button>
                <div class="aw-head-line">${J.keyLink(row.key, config.jiraBase, '')}${at?.status ? J.statusPill(at.status, { done: 'done', new: 'todo' }[at.statusCategory] || 'doing') : `<span>${t(at ? 'Need.gone' : 'Jira.Unknown')}</span>`}${row.isNew ? '' : `<span>${esc(row.sources.join(', ') || text['Sources.None'])}</span><span>${esc(flowName(row.workflow))}</span>`}${at?.assignee ? `<span>${at.mine ? t('Assigned.Mine') : t('Assigned.Other', at.assignee)}</span>` : ''}${at?.dueDate ? `<span${at.daysLate > 0 ? ' class="aw-late"' : ''}>${t('Age.due', J.displayDate(at.dueDate))}</span>` : ''}${at?.priority ? `<span>${t('Priority', at.priority)}</span>` : ''}
                    ${groupOf(row) === 'closed' ? '' : `<button type="button" class="btn btn-outline-secondary btn-sm aw-settle" data-aw-act="settle">${icon('check')}${t('Settle')}</button>`}</div>
                <h2 class="aw-title">${esc(titleOf(row))}</h2>
            </header>
            <ol class="aw-stepper" aria-label="${t('Stepper')}">${(rules.shownOf(row, at, liveOf(row))?.map((s) => ({ ...s, name: t(`Step.${row.workflow}.${s.label}`) })) || rules.stagesOf(row, at, liveOf(row)).map((s, n) => ({ ...s, label: n + 1, name: t('Stage.' + s.id) }))).map((s) => `<li class="aw-stage is-${s.state}${s.now ? ' is-now' : ''}${s.now || s.state === 'done' ? ' is-reached' : ''}"${s.now ? ' aria-current="step"' : ''}><span class="aw-stage-dot">${s.state === 'done' ? icon('check', 14) : s.state === 'err' ? icon('x', 14) : s.label}</span><span class="aw-stage-name">${s.name}</span><span class="aw-stage-by">${t('By.' + s.by)}</span></li>`).join('')}</ol>
            ${groupOf(row) === 'closed' || openRun(row) ? '' : issues.barHtml(row)}
            ${nowHtml(row, detail?.dossier)}
            ${branches.html(row, branchStamp(row))}
            ${groupOf(row) === 'closed' ? '' : issues.proposalHtml(row, detail?.dossier)}
            ${rules.isLater(at) && !row.isNew && (row.lastFailed || row.mineFailed) ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('OldFail')}</span></p>` : ''}
            ${row.problems.length && reasonOf(row) !== 'unread' ? `<p class="aw-warn aw-problems">${icon('triangle-alert')}<span>${row.problems.map((x) => t('Problem.' + x)).join('<br>')}</span></p>` : ''}
            <div class="aw-tabs" role="tablist" aria-label="${t('Tabs')}">${tabsOf(row).map((id) => `<button type="button" class="aw-tab" role="tab" data-aw-tab="${id}" aria-selected="${id === tab}">${t('Tab.' + id)}${counts[id] ? ` <span class="aw-tab-count${counts[id][1]}">${counts[id][0]}</span>` : ''}</button>`).join('')}</div>
            ${detail || ['issue', 'subtasks', 'ai'].includes(tab) ? panes[tab]() : state.detailError ? `<div class="aw-pane">${failed(state.detailError, 'detail')}</div>` : skeleton(6)}`;
        all('.aw-change', host).forEach((x) => { if (host.dataset.place === place && closed.has(x.dataset.awFile)) x.open = false; });
        host.dataset.place = place;
        host.scrollTop = top;
        if (board) document.querySelector('[data-aw-drawer-title]').textContent = row.key;
        if (tab === 'issue') issues.mount(host.querySelector('[data-aw-issue]'), row);
        if (tab === 'docs' && detail) renderDoc();
        if (tab === 'decisions' && detail) watchProposals(row, detail.dossier, host);
        if (tab === 'ai') renderAnswers(host);
    }

    /** @param keepDetail Someone is typing in the detail and nothing in it changed. */
    function render(keepDetail) {
        renderToolbar();
        renderCounts();
        const comparing = prefs.view === 'compare';
        el('workspace').hidden = comparing;
        el('compare').hidden = !comparing;
        page.classList.toggle('is-compare', comparing);
        el('body').hidden = prefs.view !== 'list';
        el('board').hidden = prefs.view !== 'board';
        page.classList.toggle('has-detail', prefs.view === 'list' && state.open && Boolean(rowOf(state.picked)));
        if (comparing) { renderCompare(); return; }
        if (prefs.view === 'board') renderBoard(); else renderList();
        if (!keepDetail) renderDetail();
        fit();
    }

    // The list and the detail reach down to the end of the window, whatever stands above them.
    function fit() {
        if (prefs.view === 'compare') return;
        const box = el(prefs.view === 'board' ? 'board' : 'body');
        const above = box.getBoundingClientRect().top + window.scrollY;
        const line = page.querySelector('.tbx-shortcuts');
        const below = parseFloat(window.getComputedStyle(page.parentElement).paddingBottom) || 0;
        page.style.setProperty('--aw-above', `${Math.ceil(above + below + (line?.offsetHeight ? line.offsetHeight + 8 : 0) + 2)}px`);
    }

    // ------------------------------------------------------------------ reading

    let listing = null;
    const isTyping = () => Boolean(document.activeElement?.matches?.('[data-aw-note], [data-aw-fail], [data-aw-words], [data-aw-askback]')) || issues.isBusy();

    function loadList(quiet) {
        listing ??= (async () => {
            try {
                const answer = await request('List' + query({ stamp: state.stamp }));
                state.error = '';
                if (!answer.rows) return;
                const before = rowOf(state.picked)?.changedAt;
                Object.assign(state, { files: answer.rows, stamp: answer.stamp, skipped: answer.skipped });
                merge();
                if (!state.picked && window.innerWidth >= 900) state.picked = firstKey();
                const row = rowOf(state.picked);
                const changed = row && row.changedAt !== before;
                if (prefs.view === 'compare') loadCompare();
                if (changed) {
                    state.changes.delete(row.key);
                    state.doc = null;
                    await loadDetail(row.key);
                }
                render(!changed && isTyping());
            } catch (error) {
                // A question asked in the background fails quietly; the next one may work.
                if (quiet && state.rows) return;
                state.error = error.message || text.LoadFailed;
                render();
            } finally {
                listing = null;
            }
        })();
        return listing;
    }

    let asking = false;

    async function loadLive() {
        if (asking) return;
        asking = true;
        try {
            const answer = await request('Live' + query({ version: state.live.version }));
            const heard = answer.version !== state.live.version;
            state.live = { version: answer.version, lastSignalAt: answer.lastSignalAt, sessions: answer.sessions || state.live.sessions, runs: answer.sessions ? answer.runs || [] : state.live.runs, paused: answer.sessions ? answer.paused : state.live.paused };
            if (answer.targets) issues.setTargets(answer.targets);
            if (heard && state.rows) {
                // A new issue has a folder only once the AI made it.
                if (answer.sessions?.some((x) => x.key && !state.files.some((y) => y.key === x.key))) loadList(true);
                prefs.seenRuns = prefs.seenRuns.filter((id) => state.live.runs.some((x) => x.id === id));
                render(isTyping());
                if (hookDialog.classList.contains('show')) renderHook();
            }
        } catch (error) {
            // The next question may work; the page keeps what it has.
        }
        asking = false;
    }

    async function loadDetail(key) {
        state.detailError = '';
        if (rowOf(key)?.isNew) { state.detail = null; return; }
        try {
            const detail = await request('Issue' + query({ key }));
            if (key !== state.picked) return;
            state.detail = detail;
            state.lines = null;
            dropOldDrafts(detail);
        } catch (error) {
            if (key === state.picked) state.detailError = error.message || text.LoadFailed;
        }
    }

    const loadingChanges = new Set();

    async function loadChanges(key) {
        if (loadingChanges.has(key)) return;
        loadingChanges.add(key);
        let answer;
        try {
            answer = { repos: await request('Changes' + query({ key })) };
        } catch (error) {
            answer = { error: error.message || text.LoadFailed };
        }
        loadingChanges.delete(key);
        state.changes.set(key, answer);
        if (key === state.picked) renderDetail();
        // The approval waits for it too, whoever asked first.
        if (runForm.key === key && (runForm.mode === 'approve' || runForm.mode === 'repair')) renderRun();
    }

    async function loadDoc(key, name) {
        const doc = state.doc = { key, name };
        const file = state.detail.files.find((x) => x.name === name);
        try {
            if (!file?.readable) throw new Error(text['Docs.Unreadable']);
            doc.text = (await request('File' + query({ key, name }))).text;
        } catch (error) {
            doc.error = error.message || text.LoadFailed;
        }
        if (state.doc === doc) renderDoc();
    }

    async function syncJira(quiet) {
        if (state.syncing || !config.jiraBase || !state.rows) return;
        state.syncing = true;
        renderToolbar();
        try {
            const { jql, mineOnly } = issues.from();
            const keys = state.files.map((x) => x.key);
            const answer = await request('Jira', { keys, jql, mineOnly });
            jira = { at: new Date().toISOString(), issues: Object.fromEntries(answer.issues.map(({ key, ...rest }) => [key, rest])), listed: answer.listed, asked: keys, jql, truncated: answer.truncated, warnings: answer.warnings };
            write(config.jiraKey, jira);
            issues.forget();
            merge();
            if (!rowOf(state.picked)) Object.assign(state, { picked: window.innerWidth >= 900 ? firstKey() : null, tab: null, detail: null });
            if (!quiet) Toolbox.notify(fmt(text['Jira.Done'], answer.listed.length), 'success');
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
        state.syncing = false;
        if (state.picked && !state.detail) await loadDetail(state.picked);
        render();
    }

    const firstKey = () => sorted(state.rows.filter((x) => groupOf(x) !== 'closed'))[0]?.key || null;

    // ------------------------------------------------------------------ what the person does

    const drawer = window.bootstrap.Offcanvas.getOrCreateInstance('#aw-drawer');

    async function pick(key) {
        const other = state.picked !== key;
        Object.assign(state, { picked: key, open: true });
        if (other) Object.assign(state, { tab: null, detail: null, doc: null, lines: null, failing: null });
        window.history.replaceState(null, '', window.location.pathname + query({ key }));
        Toolbox.screenFrame?.setUrl?.(window.location.pathname + window.location.search);
        render();
        if (prefs.view === 'board') drawer.show();
        else if (window.innerWidth < 900) window.scrollTo(0, 0);
        if (other || !state.detail) {
            await loadDetail(key);
            if (state.picked === key) renderDetail();
        }
    }

    // Files & folders opens files under its own root folders. TASK is added once, after asking, so
    // that not every issue becomes a root of its own.
    async function openFile(path) {
        const files = (name, body) => J.request('/Files/' + name, body, { token: config.token });
        try {
            if (!(await files('OpenPath', { path, addRoot: false })).rootId) {
                const folder = config.workspace + '\\TASK';
                const ok = await Toolbox.confirm({ title: text['Root.Title'], message: fmt(text['Root.Message'], folder), okText: text['Root.Ok'], tone: 'primary' });
                if (!ok) return;
                await files('AddRoot', { path: folder });
            }
            Toolbox.go(config.filesUrl + query({ open: path }));
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
    }

    async function runTicked() {
        const rows = state.rows.filter((x) => state.ticked.has(x.key));
        const list = issues.startable(rows.filter((x) => !openRun(x)));
        const rest = rows.filter((x) => !list.some((y) => y.row === x)).map((x) => x.key);
        if (!list.length) { Toolbox.notify(text['Ticked.RunNone'], 'warning'); return; }
        const steps = list.map(({ row, order, count }) => fmt(text[count > 1 ? 'Ticked.RunSteps' : 'Ticked.RunStep'], row.key, order, count)).join('; ');
        const message = fmt(text['Ticked.RunText'], steps) + (rest.length ? ' ' + fmt(text['Ticked.RunRest'], rest.join(', ')) : '');
        if (!await Toolbox.confirm({ title: fmt(text['Ticked.RunTitle'], list.length), message, okText: text['Ticked.Run'], tone: 'primary' })) return;
        const count = await issues.startAll(list);
        if (count) Toolbox.notify(fmt(text['Ticked.RunDone'], count), 'success');
        list.slice(0, count).forEach(({ row }) => state.ticked.delete(row.key));
        render();
    }

    async function settle(rows) {
        if (jiraPart) jiraPart.openSettle(rows);
        else if (await Toolbox.confirm({ title: rows.length > 1 ? fmt(text['Settle.TitleMany'], rows.length) : fmt(text['Settle.Title'], rows[0].key), message: text['Settle.Message'], okText: text.Settle, tone: 'primary' })) await markDone(rows.map((x) => x.key));
    }

    async function act(name) {
        const cut = name.indexOf(':');
        const verb = cut < 0 ? name : name.slice(0, cut);
        const value = cut < 0 ? '' : name.slice(cut + 1);
        const row = rowOf(state.picked);
        if (verb === 'reload') { state.error = ''; render(); loadList(); }
        else if (verb === 'clear') { Object.assign(state, { filter: null, query: '' }); prefs.sources = []; el('search').value = ''; savePrefs(); render(); }
        else if (verb === 'closed') { state.closed = !state.closed; renderList(); }
        else if (verb === 'back') { state.open = false; render(); }
        else if (verb === 'tab') { state.tab = value; renderDetail(); }
        else if (verb === 'save') await saveAnswers(row);
        else if (verb === 'lines') await toggleLines(row);
        else if (verb === 'discard') { state.drafts.delete(row.key); state.lines = null; renderDetail(); }
        else if (verb === 'agreeseen') { seenOf(row, state.detail.dossier).forEach((x) => draftsOf(row.key).set(x.id, { choice: 'yes', note: '', mark: rules.questionMark(x) })); state.lines = null; renderDetail(); }
        else if (verb === 'pass') { state.failing = null; await saveResult(row, Number(value), true); }
        else if (verb === 'fail') { state.failing = { key: row.key, line: Number(value), note: '' }; renderDetail(); document.getElementById('aw-fail-' + value)?.focus(); }
        else if (verb === 'savefail') await saveResult(row, Number(value), false);
        else if (verb === 'cancelfail') { state.failing = null; renderDetail(); }
        else if (verb === 'restore') await restore(row, value);
        else if (verb === 'timeline') { state.timeline = null; renderDetail(); }
        else if (verb === 'hook') openHook();
        else if (verb === 'askback') { state.asking = { key: row.key, id: value, note: '' }; renderDetail(); document.getElementById('aw-askback-' + value)?.focus(); }
        else if (verb === 'cancelask') { state.asking = null; renderDetail(); }
        else if (verb === 'sendask') { const { id, note } = state.asking; if (canRun(row) && await startRun({ key: row.key, steps: rules.flowOf(row).ask, question: `${id}: ${note.trim()}` })) state.asking = null; document.activeElement?.blur?.(); renderDetail(); }
        else if (verb === 'approve' || verb === 'repair') openOrder(verb, row);
        else if (verb === 'redirect') await submitRun(true);
        else if (verb === 'showissue') { setView('list'); await pick(value); }
        else if (verb === 'compare') { state.compareError = ''; renderCompare(); await loadCompare(); }
        else if (verb === 'rerun') { const run = state.live.runs.find((x) => x.id === Number(value)); if (/approve/.test(run.steps)) openOrder('approve', row); else await startRun({ key: run.key, steps: run.steps, sources: row.sources, workflow: run.workflow }); }
        else if (verb === 'stop') await stopRun(Number(value));
        else if (verb === 'stopall') { if (await Toolbox.confirm({ title: text['Queue.StopAll'], message: text['Queue.StopAllText'], okText: text['Queue.StopAll'], tone: 'danger' })) await stopRun(null); }
        else if (verb === 'resumequeue') { await tell('Resume', {}); }
        else if (verb === 'seenrun') { prefs.seenRuns.push(Number(value)); savePrefs(); render(); }
        else if (verb === 'backup') await tell('Backup', { id: Number(value) });
        else if (verb === 'resume') { const run = state.live.runs.find((x) => x.id === Number(value)); const ok = await J.copyText(claudeCommand(`--resume ${run.sessionId}`)); Toolbox.notify(ok ? text['Run.ResumeCopied'] : text.CopyFailed, ok ? 'success' : 'error'); }
        else if (verb === 'allow' || verb === 'refuse' || verb === 'reply') await sendReply(Number(value), verb !== 'refuse');
        else if (verb === 'startrun') await submitRun();
        else if (verb === 'createflow') { window.bootstrap.Modal.getOrCreateInstance(runDialog).hide(); openSetup(); }
        else if (verb === 'checkprogram') { state.runner = null; renderRun(); await loadRunner(); }
        else if (verb === 'copyupdate') { const ok = await J.copyText(claudeCommand('update')); Toolbox.notify(ok ? text.Copied : text.CopyFailed, ok ? 'success' : 'error'); }
        else if (verb === 'connect' || verb === 'disconnect') await changeHook(verb === 'connect');
        else if (verb === 'copy') { const ok = await J.copyText(rules.commandOf(row, jiraOf(row), liveOf(row))); Toolbox.notify(ok ? text.Copied : text.CopyFailed, ok ? 'success' : 'error'); }
        else if (verb === 'open') openFile(state.detail ? `${state.detail.folder}\\${DOCS[value]}` : '');
        else if (verb === 'openfile') openFile(`${state.detail.folder}\\${value}`);
        else if (verb === 'doc') { state.tab = 'docs'; if (state.doc?.name !== value || state.doc.error) state.doc = { name: value }; renderDetail(); }
        else if (verb === 'changes') { state.changes.delete(row.key); renderDetail(); }
        else if (verb === 'detail') { await loadDetail(row.key); renderDetail(); }
        else if (verb === 'hide') { prefs.hidden[row.key] = row.changedAt; savePrefs(); render(); }
        else if (verb === 'unhide') { delete prefs.hidden[row.key]; savePrefs(); render(); }
        else if (verb === 'settle' || verb === 'settleticked') await settle(verb === 'settle' ? [row] : state.rows.filter((x) => state.ticked.has(x.key)));
        else if (verb === 'runticked') await runTicked();
        else if (verb.startsWith('branch')) await branches.act(verb, row, value);
        else if (verb === 'untick') { state.ticked.clear(); renderList(); }
        else if (verb === 'make') jiraPart?.openSubtasks(row, state.detail.dossier);
        else if (verb === 'reopen') await issues.choose(row, { closedAt: null });
        else if (verb.startsWith('setup')) setupAct(verb);
    }

    function setView(view) {
        if (prefs.view === view) return;
        prefs.view = view;
        savePrefs();
        if (view !== 'board') drawer.hide();
        render();
        if (view === 'compare') loadCompare();
    }

    document.addEventListener('click', (event) => {
        const on = (selector) => event.target.closest(selector);
        let target;
        if ((target = on('[data-aw-filter]'))) { state.filter = state.filter === target.dataset.awFilter ? null : target.dataset.awFilter; render(); all(`[data-aw-filter="${target.dataset.awFilter}"]`)[0]?.focus(); }
        else if ((target = on('[data-aw-view]'))) setView(target.dataset.awView);
        else if ((target = on('[data-aw-period]'))) { prefs.period = target.dataset.awPeriod; savePrefs(); state.compare = null; renderCompare(); loadCompare(); }
        else if ((target = on('[data-aw-pick]'))) pick(target.dataset.awPick);
        else if ((target = on('[data-aw-tab]'))) { state.tab = target.dataset.awTab; renderDetail(); all(`[data-aw-tab="${target.dataset.awTab}"]`)[0]?.focus(); }
        else if ((target = on('[data-aw-answer]'))) setAnswer(target.closest('[data-aw-dec]').dataset.awDec, target.dataset.awAnswer);
        else if (on('[data-aw-sync]')) syncJira();
        else if (on('[data-aw-from]')) issues.openFrom();
        else if (on('[data-aw-folder]')) openSetup();
        else if (on('[data-aw-settings]')) branches.openSettings();
        else if (on('[data-aw-hook]')) openHook();
        else if ((target = on('[data-aw-act]'))) act(target.dataset.awAct);
    });

    document.addEventListener('change', (event) => {
        if (event.target.matches('[data-aw-tick]')) {
            state.ticked[event.target.checked ? 'add' : 'delete'](event.target.value);
            renderTicked();
        }
        if (event.target.matches('[data-aw-pick-answer]')) {
            const run = openRun(rowOf(state.picked));
            const n = event.target.dataset.awPickAnswer;
            replyOf(run.request).picks[n] = all(`[data-aw-pick-answer="${n}"]:checked`).map((x) => x.value);
            refreshReply(run);
        } else if (event.target.matches('[data-aw-files]')) {
            sendFiles(Array.from(event.target.files));
        } else if (event.target.matches('[data-aw-notify]')) {
            setNotify(event.target);
        } else if (event.target.matches('[data-aw-source]')) {
            prefs.sources = all('[data-aw-source]:checked').map((x) => x.value);
            savePrefs();
            render();
        } else if (event.target.matches('[data-aw-seen]')) {
            const box = event.target.closest('[data-aw-file]');
            const key = `${state.picked}|${box.dataset.awFile}`;
            if (event.target.checked) state.seen.set(key, box.dataset.mark); else state.seen.delete(key);
            box.open = !event.target.checked;
        }
    });

    document.addEventListener('input', (event) => {
        if (event.target.matches('[data-aw-fail]') && state.failing) { state.failing.note = event.target.value; return; }
        if (event.target.matches('[data-aw-askback]') && state.asking) { state.asking.note = event.target.value; document.querySelector('[data-aw-act="sendask"]').disabled = !state.asking.note.trim(); return; }
        if (event.target.matches('[data-aw-words]')) {
            const run = openRun(rowOf(state.picked));
            if (run?.request) { replyOf(run.request).words[event.target.dataset.awWords] = event.target.value; refreshReply(run); }
            return;
        }
        if (!event.target.matches('[data-aw-note]')) return;
        const row = rowOf(state.picked);
        const decision = state.detail?.dossier.decisions.find((x) => x.id === event.target.dataset.awNote);
        if (!row || !decision) return;
        draftsOf(row.key).set(decision.id, { choice: answerNow(row.key, decision).choice, note: event.target.value, mark: rules.questionMark(decision) });
        refreshDraft(row, state.detail.dossier, decision);
    });

    issues.bind(() => rowOf(state.picked));

    ['dragover', 'dragleave', 'drop'].forEach((name) => document.addEventListener(name, (event) => {
        const zone = event.target.closest?.('[data-aw-drop]');
        if (!zone) return;
        event.preventDefault();
        zone.classList.toggle('is-over', name === 'dragover');
        if (name === 'drop') sendFiles(Array.from(event.dataTransfer.files));
    }));
    document.addEventListener('paste', (event) => {
        if (!document.activeElement?.closest?.('[data-aw-drop]') || !event.clipboardData.files.length) return;
        event.preventDefault();
        sendFiles(Array.from(event.clipboardData.files));
    });

    el('search').addEventListener('input', (event) => {
        state.query = event.target.value;
        renderCounts();
        if (prefs.view === 'board') renderBoard(); else renderList();
    });

    // ------------------------------------------------------------------ running a step from here

    const runDialog = document.getElementById('aw-run-modal');
    // Out of the page: inside it the dialog would lie under its own backdrop.
    document.body.appendChild(runDialog);
    const runForm = { mode: 'approve', key: '', change: '', count: 1 };

    function refreshReply(run) {
        const send = document.querySelector('[data-aw-reply]');
        if (send && run?.request) send.disabled = state.sending || !run.request.questions.every((q, n) => answerTo(replyOf(run.request), q, n));
    }

    /** A small order without an answer to show; what changed comes with the next question for news. */
    async function tell(path, body) {
        try {
            await request(path, body);
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
        await loadLive();
    }

    const stopRun = (id) => tell('Stop', { id });

    async function loadRunner() {
        try {
            state.runner = await request('Runner');
        } catch (error) {
            state.runner = { program: { isReady: false, needed: '', version: null, path: null }, repos: [], error: error.message || text.LoadFailed };
        }
        if (runDialog.classList.contains('show')) renderRun();
        if (state.rows) render(isTyping());
    }

    // With its whole path: the installer of Claude Code does not always add it to PATH. For PowerShell.
    const claudeCommand = (rest) => (state.runner?.program.path ? `& "${state.runner.program.path}" ${rest}` : `claude ${rest}`);

    async function startRun(body, quiet) {
        if (state.runner && !state.runner.program.isReady) { openOrder('program', null); return false; }
        try {
            await request('Run', body);
            if (!quiet) Toolbox.notify(fmt(text['Run.Started'], body.key, orderName(body.steps)), 'success');
            await loadLive();
            return true;
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
            loadRunner();
            return false;
        }
    }

    /** Answers that were not saved yet would not reach the AI. */
    function canRun(row) {
        if (!state.detail || state.detail.row.key !== row.key || !dirtyOf(row.key, state.detail.dossier).length) return true;
        Toolbox.notify(text['Run.SaveFirst'], 'warning');
        return false;
    }

    /** @param mode "approve", "repair" (again within the approved scope, with the person's words) or "program" */
    function openOrder(mode, row) {
        const ready = !state.runner || state.runner.program.isReady;
        const flow = row ? rules.flowOf(row) : null;
        // The check follows the code unless the person says otherwise.
        const count = row ? Math.max(issues.targetOf(row) - flow.code + 1, flow.verify ? 2 : 1) : 1;
        Object.assign(runForm, { mode: ready ? mode : 'program', key: row?.key || '', change: '', count });
        renderRun();
        window.bootstrap.Modal.getOrCreateInstance(runDialog).show();
        loadRunner();
    }

    function renderRun() {
        const body = runDialog.querySelector('[data-aw-run-body]');
        const foot = runDialog.querySelector('[data-aw-run-foot]');
        const program = state.runner?.program;
        const mode = program && !program.isReady ? 'program' : runForm.mode;
        const close = `<button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">${t(mode === 'program' ? 'Close' : 'Setup.Cancel')}</button>`;
        const off = state.sending || !state.runner ? ' disabled' : '';
        runDialog.querySelector('[data-aw-run-title]').textContent = mode === 'approve' || mode === 'repair' ? fmt(text[mode === 'repair' ? 'Approve.FixTitle' : 'Approve.Title'], runForm.key) : text[mode === 'program' ? 'Program.Title' : 'Order.Title'];
        if (mode === 'program') {
            body.innerHTML = `<p class="m-0">${program?.path ? t('Program.Old', program.version, program.needed) : t('Program.Missing', program?.needed || '')}</p><p class="m-0">${t('Program.How')}</p><p class="m-0"><code class="aw-command">${esc(claudeCommand('update'))}</code> ${button('copyupdate', t('Copy'), 'copy')}</p><p class="aw-muted">${t('Program.Why')}</p>`;
            foot.innerHTML = `${close}<button type="button" class="btn btn-primary" data-aw-act="checkprogram"${state.runner ? '' : ' disabled'}>${t('Program.Again')}</button>`;
            return;
        }
        if (mode === 'approve' || mode === 'repair') {
            const row = rowOf(runForm.key);
            const flow = row && rules.flowOf(row);
            const redirects = mode === 'approve' && Boolean(flow?.folder);
            const wordsHtml = (label, hint) => `<div class="tbx-field"><label class="tbx-field-label" for="aw-run-change">${label}</label><textarea class="form-control" id="aw-run-change" rows="3" maxlength="4000" data-aw-run-change>${esc(runForm.change)}</textarea><p class="tbx-field-hint">${hint}</p></div>`;
            const dossier = state.detail?.row.key === runForm.key ? state.detail.dossier : null;
            if (!row || !dossier) { body.innerHTML = skeleton(4); foot.innerHTML = close; return; }
            const changes = state.changes.get(row.key);
            if (!changes) loadChanges(row.key);
            const files = dossier.scope.filter((x) => x.kind === 'file');
            const lost = files.filter((x) => !x.repo);
            const checks = rules.approvalChecks(row, {
                shared: openKeys([...new Set(state.detail.shared.flatMap((x) => x.keys))]), open: changes?.repos ? changes.repos.flatMap((r) => r.files.map((f) => f.file.path)) : null,
                scripts: dossier.scope.filter((x) => x.kind === 'script' && /\.sql$/i.test(x.path)).map((x) => x.path), busy: rules.busyWith(row, state.files, state.live.sessions, new Date(), state.live.runs)
            });
            const blocked = !changes || !files.some((x) => x.repo) || checks.some((x) => !x.ok && x.level === 'danger');
            body.innerHTML = `<p class="aw-title m-0">${esc(titleOf(row))}</p>${checksHtml(checks)}
                <h3 class="aw-h">${t('Approve.Files', files.length)}</h3><ul class="aw-stray">${files.map((x) => `<li><span class="aw-file">${esc([x.repo, x.path].filter(Boolean).join('\\'))}</span></li>`).join('')}</ul>
                ${lost.length ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Approve.Lost', lost.length)}</span></p>` : ''}
                <p class="aw-promise">${icon('shield-check')}<span>${t('Approve.Promise')}</span></p>
                <div class="tbx-field"><label class="tbx-field-label" for="aw-run-count">${t('Approve.Until')}</label><select class="form-select" id="aw-run-count" data-aw-run-count>${flow.labels.slice(flow.code - 1).map((label, n) => `<option value="${n + 1}"${n + 1 === runForm.count ? ' selected' : ''}>${t('Session.Step', label)}</option>`).join('')}</select><p class="tbx-field-hint">${t('Bar.Stops')}</p></div>
                ${redirects ? wordsHtml(t('Approve.Change'), t('Approve.ChangeHint', flow.labels[flow.plan - 1])) : mode === 'repair' ? wordsHtml(t('Approve.Feedback'), t('Approve.FeedbackHint')) : ''}`;
            foot.innerHTML = `${close}${redirects ? `<button type="button" class="btn btn-outline-secondary" data-aw-act="redirect"${runForm.change.trim() ? off : ' disabled'}>${t('Approve.ChangeGo')}</button>` : ''}<button type="button" class="btn btn-primary" data-aw-act="startrun"${blocked ? ' disabled' : off}>${t(blocked && changes ? 'Approve.Blocked' : mode === 'repair' ? 'Run.Fix' : 'Run.Approve')}</button>`;
            return;
        }
    }

    function readRunForm() {
        const change = runDialog.querySelector('[data-aw-run-change]');
        if (change) runForm.change = change.value.trim();
        const count = runDialog.querySelector('[data-aw-run-count]');
        if (count) runForm.count = Number(count.value);
        const redirect = runDialog.querySelector('[data-aw-act="redirect"]');
        if (redirect) redirect.disabled = !runForm.change || state.sending;
    }

    /** @param redirect Not the approval: the direction is worked out again with the person's words. */
    async function submitRun(redirect) {
        readRunForm();
        const flow = rules.flowOf(rowOf(runForm.key));
        const body = redirect ? { key: runForm.key, steps: flow.confirm, question: runForm.change } : { key: runForm.key, steps: flow.approve, count: runForm.count, question: runForm.mode === 'repair' ? runForm.change : '' };
        if (await startRun(body)) window.bootstrap.Modal.getOrCreateInstance(runDialog).hide();
    }

    runDialog.addEventListener('input', readRunForm);
    runDialog.addEventListener('change', readRunForm);

    // ------------------------------------------------------------------ the workflows side by side

    const numberOf = (value, digits = 0) => value.toLocaleString(document.documentElement.lang || undefined, { maximumFractionDigits: digits });
    const spanOf = (minutes) => (minutes < 1 ? text['Compare.Moment'] : minutes < 60 ? fmt(text['Compare.Minutes'], Math.round(minutes)) : minutes < 48 * 60 ? fmt(text['Compare.Hours'], numberOf(minutes / 60, 1)) : fmt(text['Compare.Days'], numberOf(minutes / 1440, 1)));
    const shareOf = ([part, all]) => (all ? `${part}/${all} (${Math.round(100 * part / all)}%)` : text['Compare.NoData']);
    const FIGURE = {
        coded: ([coded, issues]) => `${coded}/${issues}`, wait: (x) => spanOf(x * 60), work: (x) => spanOf(x), repeats: (x) => fmt(text['Compare.Times'], numberOf(x, 1)),
        stray: (x, side) => (side.stray ? fmt(text['Compare.StrayText'], side.stray, side.strayIssues) : text['Compare.None']), questions: (x) => numberOf(x, 1), agreed: shareOf, verified: shareOf, tests: shareOf, cost: (x) => `${numberOf(x, 2)} USD`
    };

    function renderCompare() {
        const box = el('compare');
        const data = state.compare;
        if (!data) {
            box.innerHTML = state.compareError ? failed(state.compareError, 'compare') : skeleton(8);
            return;
        }

        const open = Boolean(box.querySelector('details[open]'));
        const ready = data.sides.filter((x) => x.verified >= data.enough).length > 1;
        const eachSide = (show) => data.sides.map((x) => `${flowName(x.workflow)} ${show(x)}`).join(', ');
        const cell = (figure, n) => `<td class="is-mid${figure.better === n ? ' is-better' : ''}">${figure.values[n] == null ? `<span class="aw-muted">${t('Compare.NoData')}</span>` : esc(FIGURE[figure.id](figure.values[n], data.sides[n]))}</td>`;
        const known = (value, show) => (value == null ? '–' : esc(show(value)));
        box.innerHTML = `<div class="aw-compare-head">
                <div class="tbx-segmented" role="group" aria-label="${t('Compare.Period')}">${['same', '90', 'all'].map((x) => `<button type="button" data-aw-period="${x}" aria-pressed="${x === prefs.period}">${t('Compare.Period.' + x)}</button>`).join('')}</div>
                <span class="aw-muted">${data.from ? t('Compare.Since', Toolbox.format.date(data.from)) : t('Compare.Whole')}</span></div>
            <p class="${ready ? 'aw-ok' : 'aw-warn'}">${icon(ready ? 'circle-check' : 'triangle-alert')}<span>${t(ready ? 'Compare.Ready' : 'Compare.NotReady', data.enough, eachSide((x) => x.verified))}</span></p>
            <div class="aw-table-wrap"><table class="aw-table aw-figures"><thead><tr><th>${t('Compare.Figure')}</th>${data.sides.map((x) => `<th>${esc(flowName(x.workflow))}</th>`).join('')}</tr></thead><tbody>
                ${rules.figuresOf(data.sides, data.enough).map((x) => `<tr><th scope="row">${t('Compare.' + x.id)}<span class="aw-muted">${t(`Compare.${x.id}.How`)}</span></th>${data.sides.map((_, n) => cell(x, n)).join('')}</tr>`).join('')}</tbody></table></div>
            <p class="aw-muted">${t('Compare.Timed', eachSide((x) => `${x.timed}/${x.issues}`))}</p>
            ${data.issues.length ? `<details class="aw-more"${open ? ' open' : ''}><summary>${t('Compare.Issues', data.issues.length)}</summary><div><div class="aw-table-wrap"><table class="aw-table"><thead><tr><th>${t('Compare.Issue')}</th><th>${t('Order.Flow')}</th><th>${t('Compare.wait')}</th><th>${t('Compare.work')}</th><th>${t('Compare.repeats')}</th><th>${t('Compare.stray')}</th><th>${t('Compare.questions')}</th><th>${t('Compare.verified')}</th><th>${t('Compare.tests')}</th></tr></thead><tbody>
                ${data.issues.map((x) => `<tr><td><button type="button" class="btn btn-link btn-sm p-0 aw-key" title="${esc(x.title)}" data-aw-act="showissue:${esc(x.key)}">${esc(x.key)}</button></td><td class="is-mid">${t('Flow.' + x.workflow)}</td><td class="is-mid">${known(x.waitHours, (v) => spanOf(v * 60))}</td><td class="is-mid">${known(x.workMinutes, spanOf)}</td><td class="is-mid">${x.turns ? x.repeats : '–'}</td><td class="is-mid">${x.turns ? x.stray : '–'}</td><td class="is-mid">${x.questions}</td><td class="is-mid">${x.isCoded ? t(x.isVerified ? 'Compare.Yes' : 'Compare.No') : '–'}</td><td class="is-mid">${x.tests ? `${x.testsDone}/${x.tests}` : '–'}</td></tr>`).join('')}</tbody></table></div></div></details>` : ''}`;
    }

    async function loadCompare() {
        const period = prefs.period;
        try {
            const data = await request('Compare' + query({ period }));
            if (period !== prefs.period) return;
            state.compare = data;
            state.compareError = '';
        } catch (error) {
            state.compareError = error.message || text.LoadFailed;
        }
        if (prefs.view === 'compare') renderCompare();
    }

    // ------------------------------------------------------------------ the connection to Claude Code

    const hookDialog = document.getElementById('aw-hook-modal');
    // Out of the page: inside it the dialog would lie under its own backdrop.
    document.body.appendChild(hookDialog);

    function openHook() {
        renderHook();
        window.bootstrap.Modal.getOrCreateInstance(hookDialog).show();
        loadHook();
    }

    async function loadHook() {
        try {
            state.hook = await request('Hook');
            state.hookError = '';
        } catch (error) {
            state.hookError = error.message || text.LoadFailed;
        }
        renderToolbar();
        renderCounts();
        if (hookDialog.classList.contains('show')) renderHook();
        else if (state.rows && !isTyping()) renderDetail();
    }

    async function changeHook(connect) {
        if (state.saving) return;
        state.saving = true;
        renderHook();
        try {
            state.hook = await request('Hook', { connect, version: state.hook.status.version });
            Toolbox.notify(text[connect ? 'Hook.Connected' : 'Hook.Disconnected'], 'success');
        } catch (error) {
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
        state.saving = false;
        await loadHook();
        render(isTyping());
    }

    async function setNotify(box) {
        try {
            state.hook = await request('Notify', { on: box.checked });
        } catch (error) {
            box.checked = !box.checked;
            Toolbox.notify(error.message || text.LoadFailed, 'error');
        }
    }

    function renderHook() {
        const body = hookDialog.querySelector('[data-aw-hook-body]');
        const foot = hookDialog.querySelector('[data-aw-hook-foot]');
        const hook = state.hook;
        if (!hook) {
            body.innerHTML = state.hookError ? failed(state.hookError, 'hook') : skeleton(4);
            foot.innerHTML = '';
            return;
        }

        const status = hook.status;
        const on = status.state === 'on';
        const open = Boolean(body.querySelector('details[open]'));
        const now = new Date();
        const others = state.live.sessions.filter((x) => !x.key);
        const look = { on: 'success', off: 'neutral', old: 'warning', broken: 'danger' }[status.state];
        const sessionState = (x) => { const live = rules.liveReason(x, now); return pill(LIVE_TONE[live] || 'neutral', t('Live.' + (live || 'idle'))); };
        body.innerHTML = `<p class="aw-hook-state">${pill(look, t('HookState.' + status.state))}<span class="aw-muted">${on ? (state.live.lastSignalAt ? t('Hook.LastSignal', Toolbox.format.dateTime(state.live.lastSignalAt)) : t('Hook.NoSignal')) : ''}</span></p>
            <p class="m-0">${t('Hook.Explain')}</p>
            <ul class="aw-hook-facts"><li>${t('Hook.Fact.Scope')}</li><li>${t('Hook.Fact.Kept')}</li><li>${t('Hook.Fact.Closed')}</li></ul>
            ${status.allOff ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Hook.AllOff')}</span></p>` : ''}
            ${status.state === 'broken' ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Hook.Broken')}</span></p>` : ''}
            ${status.hasSender ? '' : `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Hook.NoCurl')}</span></p>`}
            <details class="aw-more"${open ? ' open' : ''}><summary>${t(on ? 'Hook.SnippetOn' : 'Hook.Snippet')}</summary><div><p class="aw-muted aw-code">${esc(status.settingsPath)}</p><pre class="aw-lines aw-snippet" tabindex="0">${esc(status.snippet)}</pre></div></details>
            <label class="aw-hook-notify"><input class="form-check-input" type="checkbox" data-aw-notify${hook.notify ? ' checked' : ''}>${t('Hook.Notify')}</label>
            ${others.length ? `<h3 class="aw-h">${t('Hook.Others')}</h3><ul class="aw-others">${others.slice(0, 8).map((x) => `<li><span class="aw-file">${esc(x.folder || config.workspace)}</span>${sessionState(x)}<span class="aw-muted">${esc(Toolbox.format.dateTime(x.lastAt))}</span></li>`).join('')}</ul><p class="aw-muted">${t('Hook.OthersHint')}</p>` : ''}`;
        const off = state.saving ? ' disabled' : '';
        foot.innerHTML = `${status.state === 'on' || status.state === 'old' ? `<button type="button" class="btn btn-outline-secondary" data-aw-act="disconnect"${off}>${t('Hook.Disconnect')}</button>` : ''}<button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">${t('Close')}</button>${on || status.state === 'broken' || !status.hasSender ? '' : `<button type="button" class="btn btn-primary" data-aw-act="connect"${off}>${t(status.state === 'old' ? 'Hook.Again' : 'Hook.Connect')}</button>`}`;
    }

    // ------------------------------------------------------------------ the folder

    const setup = { box: el('setup'), check: null, missing: [], pick: { flows: true, docs: true }, error: '', busy: false, path: config.workspace || '' };
    // What is made together: the three steps build on the texts of the six, and both on the roles.
    const PARTS = { flows: ['six', 'three', 'roles'], docs: ['agents', 'prompts', 'template'] };
    const isOptional = (item) => PARTS.flows.includes(item.name);

    function openSetup() {
        Object.assign(setup, { path: config.workspace || prefs.folder || '', error: '', check: null });
        page.hidden = true;
        setup.box.hidden = false;
        renderSetup();
        if (setup.path) checkFolder();
    }

    const UNREAD_SHOWN = 20;

    /** Why a dossier is not read in full; for a status Toolkit does not know, which step and what the log says there. */
    const unreadReason = (problem, steps) => problem === 'stepWords' && steps.length
        ? t('Problem.stepWordsAt', steps.map((x) => (x.text ? fmt(text['Problem.StepText'], x.number, x.text.length > 120 ? x.text.slice(0, 120) + '…' : x.text) : fmt(text['Session.Step'], x.number))).join('; '))
        : t('Problem.' + problem);

    function detailOf(item) {
        const names = item.names.join(', ');
        if (isOptional(item) && item.state === 'missing') return t('Detail.flowNone');
        if (item.name === 'issues' && item.state === 'ok' && !item.count) return t('Detail.issuesNone');
        if (item.state === 'ok' || item.name === 'repos') return item.state === 'missing' ? t('Detail.missing') : t('Detail.' + item.name, item.count, names);
        if (item.name === 'issues' && item.state === 'part') return `${t('Detail.issuesPart', item.count, item.names.length)}<ul class="aw-unread">${item.unread.slice(0, UNREAD_SHOWN).map((x) => `<li><strong>${esc(x.key)}</strong>${x.problems.map((p) => `<span>${unreadReason(p, x.steps)}</span>`).join('')}</li>`).join('')}</ul>${item.unread.length > UNREAD_SHOWN ? `<span class="aw-muted">${t('Detail.issuesMore', item.unread.length - UNREAD_SHOWN)}</span>` : ''}`;
        return names ? `${t('Detail.missing')}: ${esc(names)}` : t('Detail.missing');
    }

    function renderSetup() {
        const tone = { ok: 'success', part: 'warning', missing: 'danger' };
        const items = setup.check?.items || [];
        const usable = items.some((x) => x.name === 'issues' && x.state !== 'missing');
        const whole = items.every((x) => x.state === 'ok' || isOptional(x));
        setup.box.innerHTML = `<section class="tbx-step"><div class="tbx-step-head"><span class="tbx-step-no">1</span><h2 class="tbx-step-title">${t('Setup.Step1')}</h2></div>
                <div class="tbx-field"><label class="tbx-field-label" for="aw-path">${t('Setup.Folder')}</label><div class="aw-path"><input class="form-control" id="aw-path" value="${esc(setup.path)}" placeholder="D:\\Gitlab" spellcheck="false" autocomplete="off" data-aw-path>${config.canPick ? button('setup-pick', t('Setup.PickButton'), 'folder-open') : ''}${button('setup-check', t('Setup.Check'), 'refresh-cw')}</div><p class="${setup.error ? 'tbx-field-error' : 'tbx-field-hint'}" role="${setup.error ? 'alert' : 'note'}">${setup.error ? esc(setup.error) : t('Setup.Hint')}</p></div></section>
            ${setup.busy ? `<section class="tbx-step">${skeleton(5)}</section>` : setup.check ? `<section class="tbx-step"><div class="tbx-step-head"><span class="tbx-step-no">2</span><h2 class="tbx-step-title">${t('Setup.Step2')}</h2><span class="tbx-step-hint">${t('Setup.ReadOnly')}</span></div>
                <div class="aw-setup-result"><div class="aw-table-wrap"><table class="aw-table"><thead><tr><th>${t('Setup.Item')}</th><th>${t('Setup.State')}</th><th>${t('Setup.Detail')}</th></tr></thead><tbody>${items.map((x) => `<tr><td>${t('Check.' + x.name)}</td><td class="is-mid">${pill(isOptional(x) && x.state === 'missing' ? 'neutral' : tone[x.state], t(isOptional(x) && x.state === 'missing' ? 'State.none' : x.name === 'issues' && x.state === 'part' ? 'State.partRead' : 'State.' + x.state))}</td><td>${detailOf(x)}</td></tr>`).join('')}</tbody></table></div>
                <p class="aw-promise">${icon('shield-check')}<span>${t('Setup.Promise')}</span></p>${usable && !whole ? `<p class="aw-warn">${icon('triangle-alert')}<span>${t('Setup.Part')}</span></p>` : ''}</div></section>${createHtml()}` : ''}
            <div class="aw-setup-actions">${usable && !setup.busy ? button('setup-start', t(whole ? 'Setup.Start' : 'Setup.StartAnyway'), null, 'primary') : ''}${config.workspace ? button('setup-cancel', t('Setup.Cancel')) : ''}</div>`;
    }

    const filesOf = (part) => setup.missing.filter((x) => PARTS[part].includes(x.group));

    /** The files that are not there, with their texts: shown before anything is made. */
    function createHtml() {
        if (!setup.missing.length) return '';
        const parts = Object.keys(PARTS).filter((x) => filesOf(x).length);
        const picked = parts.filter((x) => setup.pick[x]).flatMap(filesOf);
        return `<section class="tbx-step"><div class="tbx-step-head"><span class="tbx-step-no">3</span><h2 class="tbx-step-title">${t('Create.Title')}</h2><span class="tbx-step-hint">${t('Create.Optional')}</span></div>
            <div class="aw-setup-result">${parts.map((x) => `<label class="aw-ask-option"><input class="form-check-input" type="checkbox" value="${x}" data-aw-part${setup.pick[x] ? ' checked' : ''}><span>${t(x === 'flows' ? 'Create.Flows' : 'Flow.docs')} · ${t('Create.Files', filesOf(x).length)}<span class="aw-muted">${t(x === 'flows' ? 'Create.flows.About' : 'Create.' + x)}</span></span></label>`).join('')}
            ${picked.length ? `<details class="aw-more"><summary>${t('Create.Preview', picked.length)}</summary><div>${picked.map((x) => `<details class="aw-more"><summary class="aw-file">${esc(x.path)}</summary><div><pre class="aw-lines aw-snippet" tabindex="0">${esc(x.text)}</pre></div></details>`).join('')}</div></details>` : ''}
            <p class="aw-promise">${icon('shield-check')}<span>${t('Create.Promise')}</span></p>
            <div class="aw-setup-actions">${`<button type="button" class="btn btn-outline-secondary btn-sm" data-aw-act="setup-create"${picked.length ? '' : ' disabled'}>${icon('plus')}${t('Create.Go', picked.length)}</button>`}</div></div></section>`;
    }

    async function checkFolder() {
        Object.assign(setup, { busy: true, error: '', check: null, missing: [] });
        renderSetup();
        try {
            setup.check = await request('Check', { path: setup.path });
            setup.path = setup.check.workspace;
            // Only looked at so far: the next visit begins with it, using it still takes the button.
            prefs.folder = setup.path;
            savePrefs();
            setup.missing = await request('Missing', { path: setup.path });
        } catch (error) {
            setup.error = error.message;
        }
        setup.busy = false;
        renderSetup();
    }

    async function setupAct(verb) {
        setup.path = document.querySelector('[data-aw-path]')?.value.trim() ?? setup.path;
        if (verb === 'setup-cancel') { showPage(); return; }
        if (verb === 'setup-check') { await checkFolder(); return; }
        if (verb === 'setup-create') {
            const groups = Object.keys(PARTS).filter((x) => setup.pick[x]).flatMap((x) => PARTS[x]);
            const count = setup.missing.filter((x) => groups.includes(x.group)).length;
            try {
                await request('Create', { path: setup.check.workspace, groups });
                Toolbox.notify(fmt(text['Create.Done'], count), 'success');
            } catch (error) {
                Toolbox.notify(error.message || text.LoadFailed, 'error');
            }
            await checkFolder();
            return;
        }
        try {
            if (verb === 'setup-pick') {
                const { path } = await request('PickFolder', { path: setup.path });
                if (!path) return;
                setup.path = path;
                await checkFolder();
            } else if (verb === 'setup-start') {
                config.workspace = (await request('Folder', { path: setup.check.workspace })).workspace;
                Object.assign(state, { rows: null, stamp: '', picked: null, detail: null, doc: null });
                state.changes.clear();
                showPage();
            }
        } catch (error) {
            setup.error = error.message;
            renderSetup();
        }
    }

    setup.box.addEventListener('change', (event) => {
        if (!event.target.matches('[data-aw-part]')) return;
        const part = event.target.value;
        setup.pick[part] = event.target.checked;
        renderSetup();
        setup.box.querySelector(`[data-aw-part][value="${part}"]`)?.focus();
    });

    setup.box.addEventListener('keydown', (event) => {
        if (event.key === 'Enter' && event.target.matches('[data-aw-path]')) act('setup-check');
    });

    async function showPage() {
        setup.box.hidden = true;
        page.hidden = false;
        render();
        loadHook();
        loadRunner();
        await Promise.all([issues.load().catch((error) => Toolbox.notify(error.message || text.LoadFailed, 'error')).then(() => loadList()), loadLive(), prefs.view === 'compare' ? loadCompare() : null]);
        state.started = true;
        render(isTyping());
        // Without Jira's statuses the finished issues stand among the open ones, so the first time reads them by itself.
        if (!jira.at) syncJira(true);
    }

    // ------------------------------------------------------------------ keys, commands, start

    const cardAt = () => document.activeElement?.closest?.('[data-aw-dec]') || null;

    function step(by) {
        // Inside a decision J and K go from card to card.
        const card = cardAt();
        if (card) {
            const cards = all('[data-aw-dec]');
            const to = cards[Math.min(cards.length - 1, Math.max(0, cards.indexOf(card) + by))];
            to.focus({ preventScroll: true });
            to.scrollIntoView({ block: 'nearest' });
            return;
        }
        const list = all('[data-aw-pick]', el(prefs.view === 'board' ? 'board' : 'list'));
        if (!list.length) return;
        const at = list.findIndex((x) => x.dataset.awPick === state.picked);
        const next = list[Math.min(list.length - 1, Math.max(0, at + by))].dataset.awPick;
        pick(next);
        document.querySelector(`[data-aw-pick="${next}"]`)?.scrollIntoView({ block: 'nearest' });
    }

    const keys = Toolbox.keys;
    const ready = () => !page.hidden;
    if (keys) {
        keys.add({ keys: '/', label: keys.label('search'), when: ready, run: () => { el('search').focus(); el('search').select(); } });
        keys.add({ keys: 'j', display: ['J', 'K'], label: text['Keys.NextPrev'], when: (e) => ready() && !e.shiftKey, run: () => step(1) });
        keys.add({ keys: 'k', hidden: true, label: text['Keys.NextPrev'], when: (e) => ready() && !e.shiftKey, run: () => step(-1) });
        [['y', 'yes'], ['e', 'add'], ['n', 'other']].forEach(([key, choice]) => keys.add({
            keys: key, display: ['Y', 'E', 'N'], hidden: key !== 'y', label: text['Keys.Answer'], when: (e) => ready() && !e.shiftKey && Boolean(cardAt()),
            run: () => setAnswer(cardAt().dataset.awDec, choice)
        }));
        keys.add({ keys: 'shift+l', label: text['Cmd.List'], when: ready, run: () => setView('list') });
        keys.add({ keys: 'shift+k', label: text['Cmd.Board'], when: ready, run: () => setView('board') });
    }

    const palette = Toolbox.palette;
    if (palette) {
        palette.add({ id: 'aw-list', label: text['Cmd.List'], icon: 'list', keywords: 'danh sach list', run: () => setView('list') });
        palette.add({ id: 'aw-board', label: text['Cmd.Board'], icon: 'kanban', keywords: 'bang board kanban', run: () => setView('board') });
        palette.add({ id: 'aw-compare', label: text['Cmd.Compare'], icon: 'git-compare', keywords: 'so sanh hai quy trinh compare', run: () => setView('compare') });
        palette.add({ id: 'aw-sync', label: text['Cmd.Sync'], icon: 'refresh-cw', keywords: 'dong bo jira sync', run: () => syncJira() });
        palette.add({ id: 'aw-hook', label: text['Cmd.Hook'], icon: 'plug', keywords: 'noi claude code hook connect theo doi ai', run: openHook });
        palette.add({ id: 'aw-settings', label: text['Settings.Title'], icon: 'settings', keywords: 'cach chay song song nhanh repo parallel branch', run: () => branches.openSettings() });
        palette.add({ id: 'aw-folder', label: text['Cmd.Folder'], icon: 'folder', keywords: 'thu muc lam viec folder workspace', run: openSetup });
    }

    Toolbox.splitPane({ container: el('body'), variable: '--aw-side', key: 'toolbox.split.ai-work', min: 320, start: 0.36 });
    window.addEventListener('resize', () => { if (ready()) fit(); });
    window.setInterval(() => { if (ready() && state.rows && Toolbox.isScreenVisible()) loadList(true); }, POLL_MS);

    window.setInterval(() => { if (ready() && state.rows && Toolbox.isScreenVisible()) loadLive(); }, LIVE_MS);

    if (config.workspace) showPage(); else openSetup();
})(window, document);
