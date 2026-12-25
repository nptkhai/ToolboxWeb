// The detail of an issue, the same on every Jira screen (window.ToolboxJiraIssueView; owner decision
// 2026-12-25): what it says, its files and its comments, in tabs. A subtask has the tabs Subtask and
// Parent issue, an issue without a parent only its own; the workflow is always the last tab. Comments
// have no tab of their own: they stand under the text they belong to, with a box to answer in.
//   const view = ToolboxJiraIssueView.create({ config, mover, siblings, extra, readers, onRead, onSeen, onWritten })
//     config     the page's: browseBase;   mover: ToolboxJiraMove.create(…), for the workflow tab
//     siblings   { here(key), open(key), action(target) }: rows of this page, and a button beside them
//     extra      { id: { label, needs(target) → [[kind, key]], html(target) } }: tabs only this page has
//     readers    { kind: async (key) → value }: what those tabs read
//   view.show(host, target)      target: { key, parent, subtask, issue }; parent '' without one, issue its row
//   view.showParts(box, hosts, key)   hosts: { files, comments } inside box: the two blocks alone, for a
//                                page with its own layout; its texts go through ToolboxJiraIssueView.clean
//   view.hold()                  before the page draws its detail again: returns what puts the cursor back
//   view.want(pairs), readOf(kind, key), set(kind, key, value), forget(kind, key), renew(kind, key), clear()
//   ToolboxJiraIssueView.seen    which comments were seen in this browser (jira-issue-rules.js)
// The page draws its detail as often as it likes: what is shown here moves along as it is, so a
// comment being written, a picture and the place in the text stay. Rules: jira-issue-rules.js; the
// files open in jira-attachments.js. Writing goes to POST /JiraIssue/Comment and /Attach, always
// after the dialog #iv-write-modal, and is never sent again by itself.
(function (window, document) {
    'use strict';

    const config = JSON.parse(document.getElementById('jira-issue-view-config')?.textContent || 'null');
    const J = window.ToolboxJira;
    const catalog = window.ToolboxJiraCatalog;
    const rules = window.ToolboxJiraIssueRules;
    const files = window.ToolboxJiraFiles;
    if (!config || !J || !catalog || !rules || !files) {
        return;
    }

    const { text } = config;
    const esc = J.escapeHtml;
    const fmt = J.template;
    const icon = (name, size) => window.Toolbox.icon(name, size || 16);
    const number = (value) => window.Toolbox.format.number(value, 0);
    const notify = (message, type) => window.Toolbox.notify(message, type);
    const request = (url, body) => J.request(url, body, config);
    const withKey = (url, key) => url + '?key=' + encodeURIComponent(key);
    const label = (words) => `<h3 class="wf-label">${esc(words)}</h3>`;
    const muted = (words) => `<p class="wf-muted">${esc(words)}</p>`;
    const skeleton = (lines) => `<div class="wf-loading" role="status" aria-label="${esc(text.Loading)}">${'<span class="tbx-skeleton"></span>'.repeat(lines)}</div>`;
    const errorBlock = (message) => `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<div><p class="mb-2">${esc(message)}</p>`
        + `<button type="button" class="btn btn-outline-secondary btn-sm" data-iv-retry>${icon('refresh-cw')}${esc(text.Retry)}</button></div></div>`;

    // ------------------------------------------------------------------ comments already seen

    const MAX_SEEN = 1000;

    const seen = (() => {
        let known = null;
        const load = () => {
            let saved = null;
            try {
                saved = JSON.parse(window.localStorage.getItem(config.seenKey) || 'null');
            } catch (error) {
                // Without storage, new comments are told apart while the page stays open.
                saved = known;
            }
            known = rules.readSeen(saved || known, config.now);
            return known;
        };
        const save = () => {
            try {
                window.localStorage.setItem(config.seenKey, JSON.stringify(known));
            } catch (error) {
                // Only a convenience.
            }
        };
        load();
        save();
        return {
            get now() { return known; },
            /** True when something was new until now. Read again first: another window may have written. */
            mark(key, comments) {
                const before = load();
                known = rules.markSeen(before, key, comments, MAX_SEEN);
                if (known === before) return false;
                save();
                return true;
            }
        };
    })();

    // ------------------------------------------------------------------ the dialog before anything is sent

    const dialog = (() => {
        const modal = document.getElementById('iv-write-modal');
        const find = (name) => modal.querySelector(`[data-iv-write-${name}]`);
        const els = { title: find('title'), into: find('into'), body: find('body'), files: find('files'), state: find('state'), send: find('send'), cancel: find('cancel') };
        let job = null;
        const api = () => window.bootstrap.Modal.getOrCreateInstance(modal);

        function draw(rows) {
            els.files.innerHTML = rows.length
                ? label(fmt(text['Write.Files'], number(rows.length))) + '<ul class="iv-write-list">'
                    + rows.map((x) => `<li>${icon(files.icon(x), 14)}<span class="iv-write-name">${esc(x.name)}</span><span class="wf-muted">${esc(x.note || files.sizeText(x.size))}</span></li>`).join('') + '</ul>'
                : '';
        }

        function busy(on) {
            els.send.disabled = els.cancel.disabled = on;
            modal.querySelector('.btn-close').disabled = on;
        }

        els.send.addEventListener('click', async () => {
            if (!job) return;
            busy(true);
            els.state.innerHTML = muted(text['Write.Sending']);
            const problem = await job.send(draw);
            busy(false);
            if (problem) {
                els.state.innerHTML = `<div class="tbx-error-state" role="alert">${icon('triangle-alert')}<p class="mb-0">${esc(problem.message)}</p></div>`;
                els.send.hidden = true;
                els.cancel.textContent = text['Write.Close'];
                els.cancel.focus();
            } else {
                api().hide();
            }
        });
        // Nothing can be closed over a request on its way: its outcome has to be told.
        modal.addEventListener('hide.bs.modal', (event) => { if (els.cancel.disabled) event.preventDefault(); });
        modal.addEventListener('hidden.bs.modal', () => {
            const done = job?.closed;
            job = null;
            done?.();
        });
        modal.addEventListener('shown.bs.modal', () => els.send.focus());

        return {
            /** next: { key, title, body, files, send(draw) → null or { message }, closed() } */
            open(next) {
                job = next;
                els.title.textContent = fmt(text['Write.Title'], next.key);
                els.into.textContent = next.title || '';
                els.body.innerHTML = next.body ? label(text['Write.Comment']) + '<p class="iv-write-text"></p>' : '';
                if (next.body) els.body.querySelector('p').textContent = next.body;
                els.state.innerHTML = '';
                els.send.hidden = false;
                els.cancel.textContent = text['Write.Cancel'];
                draw(next.files);
                api().show();
            }
        };
    })();

    // ------------------------------------------------------------------ writing: one box per issue, kept while the page is open

    const composers = new Map();
    let ids = 0;

    function composer(key, hooks) {
        if (composers.has(key)) return composers.get(key);
        const id = 'iv-write-' + (++ids);
        const el = document.createElement('div');
        el.className = 'iv-write';
        el.innerHTML = `<label class="tbx-field-label" for="${id}">${esc(fmt(text['Write.Label'], key))}</label>`
            + `<textarea class="form-control" id="${id}" rows="3" maxlength="${config.maxComment}" aria-describedby="${id}-hint"></textarea>`
            + '<ul class="iv-pending"></ul><p class="iv-write-error" role="alert"></p>'
            + `<div class="iv-write-actions"><button type="button" class="btn btn-outline-secondary btn-sm" data-iv-pick>${icon('paperclip', 14)}${esc(text['Write.AddFile'])}</button>`
            + `<input type="file" multiple hidden tabindex="-1" aria-hidden="true" />`
            + `<span class="wf-muted iv-write-hint" id="${id}-hint"></span>`
            + `<button type="button" class="btn btn-primary btn-sm" data-iv-send disabled>${icon('send', 14)}${esc(text['Write.Send'])}</button></div>`;
        const find = (selector) => el.querySelector(selector);
        const box = find('textarea');
        const input = find('input[type="file"]');
        const sendButton = find('[data-iv-send]');
        const list = find('.iv-pending');
        const error = find('.iv-write-error');
        const own = { el, key, pending: [], rights: null, title: '' };

        function draw() {
            const { rights } = own;
            box.hidden = !rights?.comment;
            find('label').hidden = !rights?.comment;
            find('[data-iv-pick]').hidden = !rights?.attach;
            find('.iv-write-hint').textContent = !rights ? '' : rights.attach ? fmt(text[rights.comment ? 'Write.Hint' : 'Write.HintFiles'], files.sizeText(rights.maxFileBytes)) : text['Write.HintNoFiles'];
            list.innerHTML = own.pending.map((x, i) => `<li>${x.preview ? `<img src="${esc(x.preview)}" alt="" />` : icon(files.icon(x), 16)}<span class="iv-write-name" title="${esc(x.name)}">${esc(x.name)}</span>`
                + `<span class="wf-muted">${esc(files.sizeText(x.size))}</span><button type="button" class="wf-icon-link" data-iv-drop="${i}" aria-label="${esc(fmt(text['Write.Remove'], x.name))}" title="${esc(fmt(text['Write.Remove'], x.name))}">${icon('x', 14)}</button></li>`).join('');
            sendButton.disabled = !box.value.trim() && !own.pending.length;
        }

        function add(given, pasted) {
            const { rights } = own;
            if (!rights?.attach) return [];
            const wrong = [];
            const added = given.map((file) => {
                const name = pasted ? rules.pastedName(text['Write.PastedName'], new Date(), file.type, own.pending.map((x) => x.name)) : file.name;
                if (!file.size) wrong.push(fmt(text['Write.EmptyFile'], name));
                else if (file.size > rights.maxFileBytes) wrong.push(fmt(text['Write.TooLarge'], name, files.sizeText(rights.maxFileBytes)));
                else return { name, size: file.size, mimeType: file.type, file, pasted, preview: file.type.startsWith('image/') ? URL.createObjectURL(file) : '' };
                return null;
            }).filter(Boolean);
            own.pending.push(...added);
            error.textContent = wrong.join(' ');
            draw();
            return added;
        }

        function drop(entry) {
            own.pending = own.pending.filter((x) => x !== entry);
            if (entry.preview) URL.revokeObjectURL(entry.preview);
        }

        async function sendAll(drawRows) {
            const rows = own.pending.map((x) => ({ entry: x, name: x.name, mimeType: x.mimeType, size: x.size, note: text['Write.Row.wait'] }));
            const say = (row, note) => { row.note = note; drawRows(rows); };
            const problem = (result, what) => ({ message: `${what}: ${result.message || text['Write.Failed']}` });
            // What was sent leaves the box at once: after a problem only the rest is still there.
            const attempt = async (work) => {
                try {
                    return await work();
                } catch (failure) {
                    // Without an answer from Toolkit nobody knows whether Jira has it.
                    return { outcome: failure.answered ? 'failed' : 'unknown', message: failure.answered ? failure.message : text['Write.NoAnswer'] };
                }
            };
            for (const row of rows) {
                say(row, text['Write.Row.running']);
                const form = new FormData();
                form.append('key', key);
                form.append('file', row.entry.file, row.name);
                const result = await attempt(() => request(config.urls.attach, form));
                if (result.outcome !== 'created') {
                    say(row, text['Write.Row.' + result.outcome]);
                    return problem(result, row.name);
                }
                own.written = true;
                if (result.name && result.name !== row.name) box.value = box.value.split(rules.pictureText(row.name)).join(rules.pictureText(result.name));
                drop(row.entry);
                say(row, text['Write.Row.created']);
            }
            if (box.value.trim()) {
                const result = await attempt(() => request(config.urls.comment, { key, body: box.value.trim() }));
                if (result.outcome !== 'created') {
                    own.written = own.written || result.outcome === 'unknown';
                    return problem(result, text['Write.Comment']);
                }
                own.written = true;
                box.value = '';
            }
            return null;
        }

        function send() {
            if (sendButton.disabled) return;
            own.written = false;
            let ended = false;
            dialog.open({
                key,
                title: own.title,
                body: box.value.trim(),
                files: own.pending,
                async send(drawRows) {
                    const problem = await sendAll(drawRows);
                    ended = !problem;
                    draw();
                    if (own.written) hooks.written(key);
                    return problem;
                },
                closed() {
                    if (ended) notify(fmt(text['Write.Sent'], key), 'success');
                    box.focus({ preventScroll: true });
                }
            });
        }

        box.addEventListener('input', () => { sendButton.disabled = !box.value.trim() && !own.pending.length; });
        box.addEventListener('paste', (event) => {
            const pictures = Array.from(event.clipboardData?.files || []).filter((x) => x.type.startsWith('image/'));
            // Copied cells of a sheet come as a picture and as text: the text is what was meant.
            if (!pictures.length || event.clipboardData.getData('text/plain')) return;
            event.preventDefault();
            add(pictures, true).forEach((x) => box.setRangeText(rules.pictureText(x.name), box.selectionStart, box.selectionEnd, 'end'));
            draw();
        });
        find('[data-iv-pick]').addEventListener('click', () => input.click());
        input.addEventListener('change', () => {
            add(Array.from(input.files));
            input.value = '';
        });
        el.addEventListener('dragover', (event) => {
            if (!own.rights?.attach || !Array.from(event.dataTransfer?.types || []).includes('Files')) return;
            event.preventDefault();
            el.classList.add('is-over');
        });
        el.addEventListener('dragleave', (event) => { if (!el.contains(event.relatedTarget)) el.classList.remove('is-over'); });
        el.addEventListener('drop', (event) => {
            el.classList.remove('is-over');
            if (!own.rights?.attach || !event.dataTransfer?.files.length) return;
            event.preventDefault();
            add(Array.from(event.dataTransfer.files));
        });
        list.addEventListener('click', (event) => {
            const button = event.target.closest('[data-iv-drop]');
            const entry = button && own.pending[Number(button.dataset.ivDrop)];
            if (!entry) return;
            drop(entry);
            if (entry.pasted) box.value = rules.withoutPicture(box.value, entry.name);
            draw();
            find('[data-iv-pick]').focus();
        });
        sendButton.addEventListener('click', send);

        own.setRights = (rights) => {
            own.rights = rights;
            draw();
        };
        own.pick = () => input.click();
        own.isDirty = () => Boolean(box.value.trim() || own.pending.length);
        composers.set(key, own);
        return own;
    }

    window.Toolbox.pendingChanges?.add(() => Array.from(composers.values()).filter((x) => x.isDirty()).length);

    // ------------------------------------------------------------------ one view per page

    function create(options) {
        const { browseBase } = options.config;
        const { mover, siblings, extra = {} } = options;
        const keyLink = (key) => J.keyLink(key, browseBase, text.OpenInJira);
        const clean = (html) => J.cleanHtml(html, browseBase, config.urls);
        const root = document.createElement('div');
        root.className = 'iv';
        const reads = new Map();        // "kind:key" → { status: loading | ready | error, value, error }
        const shownAt = new Map();      // issue key → { read, at }: what had been seen when this read was first drawn
        const listened = new WeakSet();
        let turn = 0;                   // answers from before clear() are dropped
        let picked = 'own';             // stays from one issue to the next
        let target = null;
        let parts = null;               // { hosts, key } on a page with its own layout

        const READERS = Object.assign({
            issue: (key) => request(withKey(config.urls.detail, key)),
            siblings: (key) => request(withKey(config.urls.siblings, key)),
            rights: (key) => request(withKey(config.urls.rights, key))
        }, options.readers);

        const readOf = (kind, key) => reads.get(kind + ':' + key) || { status: 'loading' };

        // -------------------------------------------------------------- reading

        async function read(kind, key) {
            const id = kind + ':' + key;
            const now = turn;
            const entry = reads.get(id);
            // Read again after something was written: the old content stays until the new one is here.
            if (entry?.status !== 'ready') reads.set(id, { status: 'loading' });
            let next;
            try {
                next = { status: 'ready', value: await READERS[kind](key) };
            } catch (error) {
                next = { status: 'error', error: error?.message || text.LoadFailed };
            }
            if (now !== turn) return;
            if (next.status === 'ready' || reads.get(id)?.status !== 'ready') reads.set(id, next);
            redraw(kind, key);
            options.onRead?.(kind, key);
        }

        /** Reads what is missing; again: also what failed. */
        function want(pairs, again) {
            pairs.forEach(([kind, key]) => {
                const known = reads.get(kind + ':' + key);
                if (!known || (again && known.status === 'error')) read(kind, key);
            });
        }

        /** The issue whose text a tab shows, or ''. */
        const keyOf = (tab) => (tab === 'own' ? target.key : tab === 'parent' ? target.parent : '');
        /** The issue whose subtasks a tab lists: a subtask has none of its own. */
        const familyOf = (tab) => (tab === 'parent' ? target.parent : tab === 'own' && !target.subtask ? target.key : '');

        function needs() {
            const tab = current();
            const list = [['issue', target.key]].concat(target.parent ? [['issue', target.parent]] : []);
            if (keyOf(tab)) list.push(['rights', keyOf(tab)]);
            if (familyOf(tab)) list.push(['siblings', familyOf(tab)]);
            return list.concat(extra[tab]?.needs(target) || []);
        }

        // -------------------------------------------------------------- blocks of an issue

        const isImage = (file) => rules.kindOf(file) === 'image';

        function filesHtml(key, list) {
            const pictures = list.filter((x) => isImage(x) && (x.hasThumbnail || x.size < 512 * 1024));
            const others = list.filter((x) => !pictures.includes(x));
            const about = (x) => [files.sizeText(x.size), x.author, x.created ? J.wallDateTime(x.created) : ''].filter(Boolean).join(' · ');
            return `<section class="iv-part" data-iv-of="${esc(key)}">${label(fmt(text.Files, number(list.length)))}`
                + (list.length ? '' : muted(text.NoFiles))
                + (pictures.length ? '<ul class="iv-thumbs">' + pictures.map((x) => `<li><a class="iv-thumb" href="${esc(files.url(x.id))}" target="_blank" rel="noopener" data-iv-file="${esc(x.id)}" title="${esc(x.name + ' · ' + about(x))}">`
                    + `<span class="iv-thumb-box"><img src="${esc(x.hasThumbnail ? files.thumbnailUrl(x.id) : files.url(x.id))}" alt="" loading="lazy" /></span><span class="iv-thumb-name">${esc(x.name)}</span></a></li>`).join('') + '</ul>' : '')
                + (others.length ? '<ul class="iv-files">' + others.map((x) => `<li><a class="iv-file" href="${esc(files.url(x.id, true))}" data-iv-file="${esc(x.id)}">${icon(files.icon(x), 16)}`
                    + `<span class="iv-file-name">${esc(x.name)}</span></a><span class="wf-muted">${esc(about(x))}</span></li>`).join('') + '</ul>' : '')
                + '</section>';
        }

        function commentsHtml(key, detail) {
            const list = detail.comments || [];
            const at = shownAt.get(key)?.at || rules.seenAt(seen.now, key);
            const total = detail.commentTotal || list.length;
            return `<section class="iv-part" data-iv-of="${esc(key)}">${label(fmt(text.Comments, number(total)))}`
                + (list.length ? '<ul class="wf-comments">' + list.map((c) => {
                    const fresh = rules.isNew(c, at);
                    return `<li${fresh ? ' class="is-new"' : ''}><div class="wf-comment-head"><strong>${esc(c.author)}</strong><span class="wf-muted">${esc(c.created ? J.wallDateTime(c.created) : '')}</span>`
                        + `${fresh ? `<span class="tbx-pill is-accent">${esc(text.New)}</span>` : ''}</div><div class="wf-rich">${clean(c.bodyHtml)}</div></li>`;
                }).join('') + '</ul>' : muted(text.NoComments))
                + (total > list.length ? `<p class="wf-muted"><a href="${esc(J.browseUrl(browseBase, key))}" target="_blank" rel="noopener noreferrer">${esc(fmt(text.CommentsAll, number(total)))}</a></p>` : '')
                + `<div data-iv-write="${esc(key)}"></div></section>`;
        }

        function descriptionHtml(key, detail) {
            const html = clean(detail.descriptionHtml);
            return `<section class="iv-part" data-iv-of="${esc(key)}">${label(text.Description)}${html.trim() ? `<div class="wf-rich">${html}</div>` : muted(text.NoDescription)}</section>`;
        }

        const field = (name, value) => `<div class="wf-field"><dt>${esc(text['Field.' + name])}</dt><dd>${value}</dd></div>`;

        /** What the detail's own head says of a subtask, for its parent. */
        function headHtml(issue) {
            const due = issue.dueDate ? `<span class="${issue.daysLate > 0 ? 'wf-late' : ''}">${esc(J.displayDate(issue.dueDate))}${issue.daysLate > 0 ? ` (${esc(fmt(text.Late, number(issue.daysLate)))})` : ''}</span>` : esc(text.NoDue);
            return `<div class="iv-head"><div class="iv-head-top">${keyLink(issue.key)}${J.statusPill(issue.status, issue.statusTone)}`
                + (issue.isWaiting ? `<span class="wf-muted">${icon('pause', 12)}${esc(text.Waiting)}</span>` : '') + `</div><h3 class="iv-head-title">${esc(issue.summary)}</h3><dl class="wf-fields">`
                + field('TypePriority', `${esc(issue.issueType)} · <span class="wf-prio ${J.priorityTone(issue.priority)}">${esc(issue.priority || '–')}</span>`)
                + field('Assignee', esc(issue.assignee || text.Unassigned)) + field('Reporter', esc(issue.reporter || '–')) + field('Due', due)
                + field('Estimate', esc(issue.estimateHours ? J.displayHours(issue.estimateHours) : text.NoEstimate)) + field('Updated', esc(J.wallDateTime(issue.updated)))
                + '</dl></div>';
        }

        // Other people's subtasks are counted, never listed (owner decision 2026-12-22).
        function siblingsHtml(family) {
            const entry = readOf('siblings', family);
            const title = label(text[target.parent ? 'Siblings.Title' : 'Siblings.TitleOwn']);
            const block = (html) => `<section class="iv-part">${title}${html}</section>`;
            if (entry.status === 'loading') return block(skeleton(2));
            if (entry.status === 'error') return block(errorBlock(entry.error));
            const { mine, others, othersDone } = entry.value;
            const action = siblings?.action?.(target) || '';
            if (!mine.length && !others && !action) return target.parent ? '' : block(muted(text['Siblings.Nobody']));
            const done = mine.filter((x) => x.statusCategory === 'done').length;
            const rows = mine.map((x) => {
                const isCurrent = x.key === target.key;
                // The key opens Jira, the title the row on this page.
                const name = !isCurrent && siblings?.here?.(x.key)
                    ? `<button type="button" class="rq-sibling-key rq-sibling-title" data-iv-open="${esc(x.key)}" title="${esc(x.summary)}">${esc(x.summary)}</button>`
                    : `<span class="rq-sibling-title" title="${esc(x.summary)}">${esc(x.summary)}</span>`;
                return `<li${isCurrent ? ' class="is-current" aria-current="true"' : ''}>${keyLink(x.key)}${J.statusPill(x.status, x.statusTone)}${name}<span class="wf-muted">${esc(x.estimateHours ? J.displayHours(x.estimateHours) : text.NoEstimate)}</span></li>`;
            }).join('');
            return block(`<div class="rq-siblings-head"><p class="wf-muted">${esc(mine.length ? fmt(text['Siblings.Done'], number(done), number(mine.length)) : text['Siblings.None'])}</p>${action}</div>`
                + (rows ? `<ul class="rq-siblings">${rows}</ul>` : '')
                + (others > 0 ? `<p class="wf-muted mt-2">${esc(fmt(text['Siblings.Others'], number(others), number(othersDone)))}</p>` : ''));
        }

        function issueHtml(tab) {
            const key = keyOf(tab);
            const entry = readOf('issue', key);
            if (entry.status === 'loading') return skeleton(4);
            if (entry.status === 'error') return `<p>${keyLink(key)}</p>${errorBlock(entry.error)}`;
            const detail = entry.value;
            return (tab === 'parent' && detail.issue ? headHtml(detail.issue) : '')
                + descriptionHtml(key, detail) + filesHtml(key, detail.attachments || [])
                + (familyOf(tab) ? siblingsHtml(familyOf(tab)) : '') + commentsHtml(key, detail);
        }

        /** Where the issue stands in its workflow, from the Workflow catalog. */
        function flowHtml() {
            const { issue } = target;
            const match = mover.workflowOf(issue);
            if (!match.workflow) return muted(text['Flow.Unknown']);
            const statuses = catalog.statusesOf(match.workflow);
            const tone = (s) => ({ new: 'is-neutral', indeterminate: 'is-accent', done: 'is-success' }[s.category] || 'is-neutral');
            const pill = (s, now) => `<span class="tbx-pill ${tone(s)}${now ? ' is-current' : ''}"${now ? ` aria-current="step" title="${esc(text.Current)}"` : ''}>${esc(s.name)}</span>`;
            const step = (words) => `<span class="wf-step-name">${esc(words)}</span>`;
            const now = mover.wfStatus(issue);
            const next = catalog.stepsFrom(match.workflow, now);
            const from = match.workflow.transitions.filter((t) => t.to === now)
                .map((t) => ({ name: t.name, from: statuses.find((s) => s.id === t.from) || { id: t.from, name: t.from, category: 'undefined' } }));
            const source = { default: text['Flow.ByDefault'], inferred: text['Flow.Inferred'] }[match.source] || text['Flow.Mapped'];
            const column = (title, rows, none) => `<div>${label(title)}${rows.length ? `<ul class="wf-steps">${rows.map((x) => `<li>${x}</li>`).join('')}</ul>` : muted(none)}</div>`;
            return muted(`${match.workflow.displayName || match.workflow.name} · ${source}`)
                + label(text['Flow.Statuses']) + `<div class="wf-flow-statuses">${statuses.map((s) => pill(s, s.id === now)).join('')}</div>`
                + '<div class="wf-flow-cols">'
                + column(text['Flow.Next'], next.map((s) => step(s.name) + icon('chevron-right', 14) + pill(s.to)), text['Flow.NoNext'])
                + column(text['Flow.From'], from.map((s) => pill(s.from) + icon('chevron-right', 14) + step(s.name)), text['Flow.NoFrom'])
                + '</div>';
        }

        // -------------------------------------------------------------- drawing

        const shownTabs = () => rules.tabs(target, Object.keys(extra));
        const current = () => rules.tabFor(picked, shownTabs());
        const tabLabel = (tab) => extra[tab]?.label || text[{ own: target.subtask ? 'Tab.Subtask' : 'Tab.Issue', parent: 'Tab.Parent', flow: 'Tab.Flow' }[tab]];

        function tabsHtml() {
            const active = current();
            return `<div class="wf-detail-tabs iv-tabs" role="tablist" aria-label="${esc(text.Tabs)}">` + shownTabs().map((tab) => {
                const key = keyOf(tab);
                const entry = key && tab !== active ? readOf('issue', key) : null;
                const fresh = entry?.status === 'ready' && entry.value.comments.some((c) => rules.isNew(c, rules.seenAt(seen.now, key)));
                return `<button type="button" role="tab" class="wf-detail-tab" aria-selected="${tab === active}" tabindex="${tab === active ? 0 : -1}" data-iv-tab="${tab}"${key ? ` title="${esc(key)}"` : ''}>`
                    + `${esc(tabLabel(tab))}${fresh ? `<span class="iv-dot" title="${esc(text.NewComments)}"></span><span class="visually-hidden">${esc(text.NewComments)}</span>` : ''}</button>`;
            }).join('') + '</div>';
        }

        /** Comments that are drawn now are seen from now on; those new until now keep their mark while this read stays. */
        function noteSeen(key) {
            const entry = readOf('issue', key);
            if (entry.status !== 'ready') return;
            if (shownAt.get(key)?.read !== entry) shownAt.set(key, { read: entry, at: rules.seenAt(seen.now, key) });
            if (seen.mark(key, entry.value.comments)) options.onSeen?.(key);
        }

        /** Puts the box to write in where the comments end, as it was: text, files, focus. */
        function mountWrite(box) {
            box.querySelectorAll('[data-iv-write]').forEach((slot) => {
                const key = slot.dataset.ivWrite;
                const rights = readOf('rights', key);
                if (rights.status !== 'ready' || (!rights.value.comment && !rights.value.attach)) return;
                const own = composer(key, { written });
                own.title = readOf('issue', key).value?.issue?.summary || '';
                own.setRights(rights.value);
                slot.replaceChildren(own.el);
            });
        }

        /** Taking a box out of the page takes the cursor out of it: remembers where it was. */
        function hold() {
            const el = document.activeElement;
            if (!el?.closest?.('.iv-write')) return () => {};
            const [from, to] = [el.selectionStart, el.selectionEnd];
            return () => {
                if (!el.isConnected || document.activeElement === el) return;
                el.focus({ preventScroll: true });
                if (el.matches('textarea')) el.setSelectionRange(from, to);
            };
        }

        function fill(box, html) {
            const back = hold();
            box.innerHTML = html;
            mountWrite(box);
            back();
        }

        function draw() {
            const tab = current();
            const key = keyOf(tab);
            if (key) noteSeen(key);
            const onTab = root.contains(document.activeElement) && document.activeElement.matches('[data-iv-tab]');
            const pane = root.querySelector('.iv-pane') || document.createElement('div');
            pane.className = 'wf-detail-body iv-pane';
            pane.setAttribute('role', 'tabpanel');
            pane.setAttribute('aria-label', tabLabel(tab));
            const head = document.createElement('div');
            head.innerHTML = tabsHtml();
            const strip = root.querySelector('.iv-tabs');
            if (strip) strip.replaceWith(head.firstChild);
            else root.replaceChildren(head.firstChild, pane);
            fill(pane, key ? issueHtml(tab) : tab === 'flow' ? flowHtml() : extra[tab].html(target));
            if (onTab) root.querySelector('[data-iv-tab][tabindex="0"]')?.focus();
        }

        function drawParts() {
            const { hosts, key } = parts;
            const entry = readOf('issue', key);
            if (entry.status === 'ready') noteSeen(key);
            const state = entry.status === 'loading' ? skeleton(2) : entry.status === 'error' ? errorBlock(entry.error) : '';
            fill(hosts.files, state || filesHtml(key, entry.value.attachments || []));
            fill(hosts.comments, state ? '' : commentsHtml(key, entry.value));
        }

        function redraw(kind, key) {
            if (parts && parts.key === key && parts.hosts.files.isConnected) drawParts();
            else if (target && needs().some(([k, v]) => k === kind && v === key)) draw();
        }

        function written(key) {
            read('issue', key);
            options.onWritten?.(key);
        }

        function pick(tab, focus) {
            picked = tab;
            want(needs(), true);
            draw();
            if (focus) root.querySelector(`[data-iv-tab="${tab}"]`)?.focus();
        }

        // -------------------------------------------------------------- events

        function listen(box) {
            if (listened.has(box)) return;
            listened.add(box);
            box.addEventListener('click', (event) => {
                const at = (name) => event.target.closest(`[data-iv-${name}]`);
                if (at('tab')) {
                    pick(at('tab').dataset.ivTab, true);
                } else if (at('retry')) {
                    if (parts) want([['issue', parts.key], ['rights', parts.key]], true);
                    else pick(current());
                    if (parts) drawParts();
                } else if (at('open')) {
                    siblings.open(at('open').dataset.ivOpen);
                } else if (at('file')) {
                    // Ctrl or a middle click opens it in a tab of its own, as any link.
                    if (event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0) return;
                    const key = at('of')?.dataset.ivOf;
                    const list = readOf('issue', key).value?.attachments || [];
                    // A picture that belongs to another issue is not in the list: the link opens it.
                    if (files.open(list, at('file').dataset.ivFile)) event.preventDefault();
                }
            });
            box.addEventListener('keydown', (event) => {
                const tab = event.target.closest('[data-iv-tab]');
                if (!tab) return;
                const all = shownTabs();
                const i = all.indexOf(tab.dataset.ivTab);
                const next = { ArrowRight: (i + 1) % all.length, ArrowLeft: (i + all.length - 1) % all.length, Home: 0, End: all.length - 1 }[event.key];
                if (next === undefined) return;
                event.preventDefault();
                pick(all[next], true);
            });
        }

        return {
            show(host, next) {
                const same = target && target.key === next.key && target.parent === next.parent;
                target = next;
                listen(root);
                want(needs(), !same);
                if (!same || !root.firstChild || !keyOf(current()) || familyOf(current())) draw();
                if (root.parentNode !== host) host.replaceChildren(root);
            },
            showParts(box, hosts, key) {
                parts = { hosts, key };
                listen(box);
                want([['issue', key], ['rights', key]]);
                drawParts();
            },
            hold,
            want,
            readOf,
            /** What was read is old: read when it is needed again. Without a key, everything of that kind. */
            forget(kind, key) {
                if (key) reads.delete(kind + ':' + key);
                else Array.from(reads.keys()).filter((id) => id.startsWith(kind + ':')).forEach((id) => reads.delete(id));
            },
            /** The same for what may be on show: it stays until the new one is here. */
            renew(kind, key) {
                if (reads.has(kind + ':' + key)) read(kind, key);
            },
            set(kind, key, value) {
                reads.set(kind + ':' + key, { status: 'ready', value });
            },
            clear() {
                turn++;
                reads.clear();
            }
        };
    }

    window.ToolboxJiraIssueView = { create, seen, skeleton, errorBlock, clean: (html, browseBase) => J.cleanHtml(html, browseBase, config.urls) };
})(window, document);
