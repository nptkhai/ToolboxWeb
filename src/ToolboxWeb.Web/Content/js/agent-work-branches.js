// AI work (/ai-work.html): the copies of repositories an issue has of its own while the AI writes its
// code (Services/Agents/AgentBranchService.cs), and how many issues are worked on at once.
//   const branches = ToolboxAgentWorkBranches.create({ config, request, runner, isBusy, onChange, onRunner })
//   branches.html(row, stamp)   where the code is and what the person can do with it; '' without a copy.
//                               stamp: another one reads the copies again
//   branches.act(verb, row, value), branches.openSettings()
// Bringing the changes back is tried first; the dialog says what would happen or what is in the way.
// Nothing here commits: the changes stand staged in the person's own copy.
(function (window, document) {
    'use strict';

    function create({ config, request, runner, isBusy, onChange, onRunner }) {
        const J = window.ToolboxJira;
        const Toolbox = window.Toolbox;
        const { text } = config;
        const esc = J.escapeHtml;
        const fmt = (template, ...args) => String(template).replace(/\{(\d)\}/g, (_, n) => args[Number(n)] ?? '');
        const t = (key, ...args) => esc(fmt(text[key], ...args));
        const icon = (name, size) => Toolbox.icon(name, size || 16);
        const warn = (html) => `<p class="aw-warn">${icon('triangle-alert')}<span>${html}</span></p>`;
        const known = new Map();   // issue key → { stamp, list, error }
        const reading = new Set();

        const dialog = document.getElementById('aw-branch-modal');
        document.body.appendChild(dialog);
        const modal = () => window.bootstrap.Modal.getOrCreateInstance(dialog);
        const body = dialog.querySelector('[data-aw-branch-body]');
        const foot = dialog.querySelector('[data-aw-branch-foot]');
        let now = null;   // { kind: 'return' | 'settings', … }

        // -------------------------------------------------------------- where the code is

        async function read(key, stamp) {
            if (reading.has(key)) return;
            reading.add(key);
            let entry;
            try {
                entry = { stamp, list: await request('Branches?' + new URLSearchParams({ key })) };
            } catch (error) {
                entry = { stamp, list: known.get(key)?.list || [], error: error.message || text.LoadFailed };
            }
            reading.delete(key);
            known.set(key, entry);
            onChange();
        }

        const isDone = (x) => !x.files.length || (x.returnedTo !== null && !x.isNewer && !x.notCommitted.length);
        const isWaiting = (x) => x.files.length > 0 && (x.returnedTo === null || x.isNewer);

        function stateHtml(x) {
            if (!x.files.length) return t('Branch.Empty');
            if (x.returnedTo === null) return t('Branch.Files', x.files.length);
            const back = t('Branch.Back', x.returnedTo || '–', Toolbox.format.dateTime(x.returnedAt));
            return `${back} ${x.isNewer ? t('Branch.Newer') : x.notCommitted.length ? t('Branch.Wait', x.notCommitted.length) : t('Branch.Committed')}`;
        }

        function html(row, stamp) {
            const entry = known.get(row.key);
            if (!row.isNew && entry?.stamp !== stamp) read(row.key, stamp);
            if (!entry) return '';
            if (!entry.list.length) return entry.error ? `<div class="aw-branch">${warn(esc(entry.error))}</div>` : '';
            const off = isBusy(row) ? ' disabled' : '';
            const button = (act, label, name, kind) => `<button type="button" class="btn btn-${kind || 'outline-secondary'} btn-sm" data-aw-act="${esc(act)}"${off}>${icon(name)}${label}</button>`;
            const waits = entry.list.some(isWaiting);
            return `<section class="aw-branch" aria-label="${t('Branch.Title')}"><h3 class="aw-h">${icon('git-compare')}${t('Branch.Title')}</h3>
                <ul>${entry.list.map((x) => `<li><span><strong>${esc(x.repo)}</strong> ${stateHtml(x)}</span><button type="button" class="btn btn-link btn-sm p-0" data-aw-act="${esc('branchshow:' + x.repo)}" title="${esc(x.folder)}">${t('Branch.Open')}</button></li>`).join('')}</ul>
                <div class="aw-answers">${waits ? button('branchreturn', t('Branch.Return'), 'arrow-down', 'primary') : ''}${button('branchremove', t('Branch.Remove'), 'trash-2')}</div></section>`;
        }

        // -------------------------------------------------------------- bringing it back

        async function plan(files, apply) {
            const current = now;
            now.busy = true;
            render();
            try {
                const answer = await request('Return', { key: now.key, files, apply });
                if (now !== current) return;
                if (answer.done) {
                    now.busy = false;
                    modal().hide();
                    Toolbox.notify(fmt(text['Branch.Done'], current.key), 'success');
                    known.delete(current.key);
                    onChange(true);
                    return;
                }
                Object.assign(now, { repos: answer.repos, error: '', tried: apply });
                now.picks = Object.fromEntries(answer.repos.map((x) => [x.repo, new Set(x.picked)]));
            } catch (error) {
                now.error = error.message || text.LoadFailed;
            }
            if (now !== current) return;
            now.busy = false;
            render();
        }

        const picksOf = () => Object.fromEntries(Object.entries(now.picks).map(([repo, files]) => [repo, [...files]]));

        function repoHtml(x) {
            const stray = x.changes.filter((c) => !c.inScope).length;
            const names = (list) => `<ul class="aw-stray">${list.slice(0, 30).map((f) => `<li><span class="aw-file">${esc(f)}</span></li>`).join('')}</ul>${list.length > 30 ? `<p class="aw-muted m-0">${t('Branch.More', list.length - 30)}</p>` : ''}`;
            return `<section class="aw-branch-repo"><h3 class="aw-h">${esc(x.repo)}</h3>
                <p class="m-0">${x.into ? t('Branch.Into', x.into) : t('Branch.IntoNone')}</p>
                ${x.into !== x.from ? warn(t('Branch.Other', x.from || '–')) : ''}
                ${x.problem && x.problem !== 'none' ? `<div class="aw-branch-problem" role="alert">${warn(t('Branch.Problem.' + x.problem))}${names(x.files)}</div>` : x.problem === 'none' ? `<p class="aw-muted m-0">${t('Branch.Problem.none')}</p>` : ''}
                ${stray ? warn(t('Branch.Stray', stray)) : ''}
                <ul class="aw-stray">${x.changes.map((c) => `<li><label><input class="form-check-input" type="checkbox" value="${esc(c.path)}" data-aw-branch-file="${esc(x.repo)}"${now.picks[x.repo].has(c.path) ? ' checked' : ''}${now.busy ? ' disabled' : ''}><span class="aw-file">${esc(c.path)}</span></label>${c.inScope ? '' : `<span class="tbx-pill is-warning">${t('Branch.OutOfScope')}</span>`}</li>`).join('')}</ul></section>`;
        }

        function renderReturn() {
            const blocked = now.repos.some((x) => x.problem && x.problem !== 'none');
            const ready = now.repos.length > 0;
            body.innerHTML = `<p class="m-0">${t('Branch.Hint')}</p>${now.error ? `<p class="tbx-field-error" role="alert">${esc(now.error)}</p>` : ''}
                ${ready ? now.repos.map(repoHtml).join('') : now.busy ? `<p class="aw-muted" role="status">${t('Branch.Trying')}</p>` : ''}`;
            foot.innerHTML = `<button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">${t('Setup.Cancel')}</button>
                <button type="button" class="btn btn-primary" data-aw-branch="${blocked || !ready ? 'again' : 'apply'}"${now.busy ? ' disabled' : ''}>${t(now.busy ? 'Branch.Trying' : blocked || !ready ? 'Branch.Again' : 'Branch.Go')}</button>`;
        }

        function openReturn(row) {
            now = { kind: 'return', key: row.key, repos: [], picks: {}, error: '', busy: false };
            dialog.querySelector('[data-aw-branch-title]').textContent = fmt(text['Branch.ReturnTitle'], row.key);
            modal().show();
            plan(null, false);
        }

        async function remove(row) {
            const list = known.get(row.key)?.list || [];
            const open = list.filter((x) => !isDone(x));
            const ok = await Toolbox.confirm({
                title: fmt(text['Branch.RemoveTitle'], row.key), okText: text['Branch.Remove'], tone: 'danger',
                message: open.length ? fmt(text['Branch.RemoveLost'], open.map((x) => x.repo).join(', ')) : fmt(text['Branch.RemoveText'], list.map((x) => x.repo).join(', '))
            });
            if (!ok) return;
            try {
                await request('RemoveBranches', { key: row.key, anyway: open.length > 0 });
                Toolbox.notify(fmt(text['Branch.Removed'], row.key), 'success');
            } catch (error) {
                Toolbox.notify(error.message || text.LoadFailed, 'error');
            }
            known.delete(row.key);
            onChange(true);
        }

        async function act(verb, row, value) {
            if (verb === 'branchreturn') openReturn(row);
            else if (verb === 'branchremove') await remove(row);
            else if (verb === 'branchshow') await request('ShowBranch', { key: row.key, repo: value }).catch((error) => Toolbox.notify(error.message || text.LoadFailed, 'error'));
        }

        // -------------------------------------------------------------- how many at once, and which repositories are split

        function openSettings() {
            const have = runner();
            if (!have) return;
            now = { kind: 'settings', parallel: have.parallel, splits: have.splits, busy: false, error: '' };
            dialog.querySelector('[data-aw-branch-title]').textContent = text['Settings.Title'];
            render();
            modal().show();
        }

        function renderSettings() {
            const off = now.busy ? ' disabled' : '';
            body.innerHTML = `<div class="tbx-field"><label class="tbx-field-label" for="aw-parallel">${t('Settings.Parallel')}</label><select class="form-select" id="aw-parallel" data-aw-parallel${off}>${[1, 2, 3, 4].map((n) => `<option value="${n}"${n === now.parallel ? ' selected' : ''}>${n}</option>`).join('')}</select><p class="tbx-field-hint">${t('Settings.ParallelHint')}</p></div>
                <fieldset class="aw-splits"><legend class="aw-h">${t('Settings.Split')}</legend><p class="aw-muted m-0">${t('Settings.SplitHint')}</p>
                <div>${now.splits.map((x) => `<label><input class="form-check-input" type="checkbox" value="${esc(x.repo)}" data-aw-split${x.split ? ' checked' : ''}${off}><span>${esc(x.repo)}${x.isHuge ? ` <span class="aw-muted">${t('Settings.Huge')}</span>` : ''}</span></label>`).join('')}</div></fieldset>
                ${now.error ? `<p class="tbx-field-error" role="alert">${esc(now.error)}</p>` : ''}`;
            foot.innerHTML = `<button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">${t('Setup.Cancel')}</button><button type="button" class="btn btn-primary" data-aw-branch="save"${off}>${t('Settings.Save')}</button>`;
        }

        async function save() {
            const current = now;
            Object.assign(now, { busy: true, error: '' });
            render();
            try {
                onRunner(await request('Settings', { parallel: now.parallel, split: now.splits.filter((x) => x.split).map((x) => x.repo) }));
                if (now === current) modal().hide();
            } catch (error) {
                Object.assign(current, { busy: false, error: error.message || text.LoadFailed });
                if (now === current) render();
            }
        }

        function render() {
            if (now.kind === 'return') renderReturn();
            else renderSettings();
        }

        dialog.addEventListener('change', (event) => {
            const { target } = event;
            if (target.matches('[data-aw-branch-file]')) now.picks[target.dataset.awBranchFile][target.checked ? 'add' : 'delete'](target.value);
            else if (target.matches('[data-aw-parallel]')) now.parallel = Number(target.value);
            else if (target.matches('[data-aw-split]')) now.splits = now.splits.map((x) => (x.repo === target.value ? { ...x, split: target.checked } : x));
        });
        dialog.addEventListener('click', (event) => {
            const action = event.target.closest('[data-aw-branch]')?.dataset.awBranch;
            if (action === 'apply') plan(picksOf(), true);
            else if (action === 'again') plan(now.repos.length ? picksOf() : null, false);
            else if (action === 'save') save();
        });
        dialog.addEventListener('hide.bs.modal', (event) => { if (now?.busy) event.preventDefault(); });
        dialog.addEventListener('hidden.bs.modal', () => { now = null; body.innerHTML = ''; });

        // Commits are made in another program: what the copies wait for is asked again on the way back.
        window.addEventListener('focus', () => {
            if (![...known.values()].some((x) => x.list.length)) return;
            known.forEach((x) => { x.stamp = null; });
            onChange();
        });

        return { html, act, openSettings };
    }

    window.ToolboxAgentWorkBranches = { create };
})(window, document);
