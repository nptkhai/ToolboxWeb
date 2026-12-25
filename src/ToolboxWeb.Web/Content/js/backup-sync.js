// Backup and sync (Views/BackupSync, /backup-sync.html): makes a link on the site and shows its text
// once, previews and runs a sync on a desktop, and the dialogs that put a backup back or send it to a
// linked desktop. Everything else on the page is a plain form.
(function (document) {
    'use strict';

    const page = document.querySelector('[data-backup-sync]');
    if (!page) {
        return;
    }

    const config = JSON.parse(document.getElementById('backup-sync-config').textContent);
    const text = config.text;
    const TONES = {
        receive: 'is-accent', send: 'is-accent', new: 'is-accent', changed: 'is-accent',
        deleteHere: 'is-danger', deleteThere: 'is-danger', deleted: 'is-danger',
        conflict: 'is-warning', hold: 'is-neutral'
    };

    function make(tag, className, content) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (content !== undefined && content !== null) node.textContent = content;
        return node;
    }

    async function send(url, values) {
        const body = new URLSearchParams();
        Object.entries(values || {}).forEach(function ([name, value]) {
            if (value !== null && value !== undefined) body.append(name, value);
        });
        const response = await fetch(url, {
            method: 'POST',
            body: body,
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'RequestVerificationToken': config.token }
        });
        const data = await response.json().catch(function () { return null; });
        // An ended license or a session that ran out answers with an error and its reason.
        if (!response.ok || !data) {
            throw new Error((data && data.message) || text.failed);
        }
        return data;
    }

    function show(node, message, ok) {
        if (!node) return;
        node.textContent = message || '';
        node.classList.toggle('is-error', ok === false);
        node.classList.toggle('is-success', ok === true);
    }

    // The counts per kind, then the items they are about.
    function drawKinds(host, kinds, lines) {
        host.replaceChildren();
        const list = make('ul', 'backup-sync-kinds');
        kinds.forEach(function (kind) {
            const row = make('li');
            row.appendChild(make('span', 'backup-sync-kind', kind.name));
            kind.parts.forEach(function (part) { row.appendChild(make('span', 'tbx-pill ' + (TONES[part.action] || 'is-neutral'), part.text)); });
            list.appendChild(row);
        });
        host.appendChild(list);
        if (lines && lines.length) {
            const details = make('details');
            details.appendChild(make('summary', '', text.items));
            const items = make('ul', 'backup-sync-lines');
            lines.forEach(function (line) {
                const row = make('li');
                row.appendChild(make('span', 'tbx-pill ' + (TONES[line.action] || 'is-neutral'), line.actionText));
                row.appendChild(make('span', 'backup-sync-line-title', line.kind === line.title ? line.title : line.kind + ': ' + line.title));
                items.appendChild(row);
            });
            details.appendChild(items);
            host.appendChild(details);
        }
    }

    // ------------------------------------------------------------ a desktop: preview and sync
    const sync = page.querySelector('[data-sync]');
    if (sync) {
        const result = page.querySelector('[data-sync-result]');
        const area = page.querySelector('[data-sync-preview-area]');
        const note = area.querySelector('[data-preview-note]');
        const body = area.querySelector('[data-preview-body]');
        const confirm = area.querySelector('[data-sync-confirm]');
        const buttons = Array.from(sync.querySelectorAll('button')).filter(function (button) { return !button.disabled; });
        let shown = null;

        function busy(on) {
            buttons.concat(confirm).forEach(function (button) { button.disabled = on; });
            sync.setAttribute('aria-busy', on ? 'true' : 'false');
        }

        function drawPreview(preview, direction) {
            shown = { direction: direction, deletes: preview.deletes };
            note.textContent = preview.note || '';
            note.hidden = !preview.note;
            drawKinds(body, preview.kinds, preview.lines);
            if (!preview.kinds.length) {
                body.replaceChildren(make('p', 'settings-intro', text.nothing));
            }
            confirm.hidden = !preview.hasWork;
            area.hidden = false;
            area.scrollIntoView({ block: 'nearest' });
        }

        async function run(url, direction, deletes) {
            busy(true);
            area.hidden = true;
            show(result, text.working);
            try {
                const answer = await send(url, { direction: direction, deletes: deletes });
                if (answer.done) {
                    window.location.reload();
                    return;
                }
                show(result, answer.message || '', answer.message ? false : undefined);
                if (answer.preview) {
                    drawPreview(answer.preview, direction);
                }
            } catch (error) {
                show(result, error.message, false);
            }
            busy(false);
        }

        sync.addEventListener('click', function (event) {
            const button = event.target.closest('button');
            if (button && button.dataset.syncRun) {
                run(sync.dataset.runUrl, button.dataset.syncRun);
            } else if (button && button.dataset.syncPreview) {
                run(sync.dataset.previewUrl, button.dataset.syncPreview);
            }
        });
        confirm.addEventListener('click', function () { run(sync.dataset.runUrl, shown.direction, shown.deletes); });
        area.querySelector('[data-sync-cancel]').addEventListener('click', function () {
            area.hidden = true;
            show(result, '');
        });

        const auto = page.querySelector('[data-auto-form]');
        auto.querySelector('select').addEventListener('change', function () { auto.requestSubmit(); });
    }

    // ------------------------------------------------------------ the site: link a desktop
    const add = page.querySelector('[data-device-add]');
    if (add) {
        const result = page.querySelector('[data-device-result]');
        const box = page.querySelector('[data-device-code]');
        const code = box.querySelector('[data-device-code-text]');
        add.addEventListener('click', async function () {
            add.disabled = true;
            show(result, '');
            try {
                const answer = await send(add.dataset.deviceAdd);
                if (answer.ok) {
                    code.value = answer.code;
                    box.hidden = false;
                    code.focus();
                    code.select();
                } else {
                    show(result, answer.message, false);
                }
            } catch (error) {
                show(result, error.message, false);
            }
            add.disabled = false;
        });
        box.querySelector('[data-device-copy]').addEventListener('click', async function () {
            code.select();
            let copied = false;
            try {
                await navigator.clipboard.writeText(code.value);
                copied = true;
            } catch (error) {
                // Plain http from another computer has no clipboard object.
                copied = document.execCommand('copy');
            }
            if (copied) window.Toolbox.notify(text.copied, 'success');
        });
    }

    // ------------------------------------------------------------ put a backup back
    // Dialogs move to <body>: inside the content area they would open under the dimmed backdrop.
    document.querySelectorAll('#restore-dialog, #send-dialog').forEach(function (modal) { document.body.appendChild(modal); });
    const dialog = document.getElementById('restore-dialog');
    const form = dialog.querySelector('[data-restore-form]');
    const preview = form.querySelector('[data-restore-preview]');
    const ok = form.querySelector('[data-restore-ok]');
    const subject = form.querySelector('[data-restore-subject]');
    let backup = null;
    let asked = 0;

    function choice() {
        return form.querySelector('input[name="how"]:checked').value;
    }

    async function refresh() {
        const turn = ++asked;
        ok.disabled = true;
        preview.replaceChildren(make('p', 'settings-intro', text.working));
        try {
            const answer = await send(form.dataset.previewUrl, { id: backup.id, from: backup.from, how: choice() });
            if (turn !== asked) return;
            if (!answer.ok) throw new Error(answer.message);
            if (answer.preview.hasWork) {
                drawKinds(preview, answer.preview.kinds);
            } else {
                preview.replaceChildren(make('p', 'settings-intro', text.restoreNothing));
            }
            ok.disabled = !answer.preview.hasWork;
        } catch (error) {
            if (turn === asked) preview.replaceChildren(make('p', 'settings-result is-error', error.message));
        }
    }

    page.addEventListener('click', function (event) {
        const button = event.target.closest('[data-restore]');
        if (!button) return;
        backup = { id: button.dataset.restore, from: button.dataset.restoreFrom };
        subject.textContent = subject.dataset.text.replace('{0}', button.dataset.restoreName);
        form.reset();
        window.bootstrap.Modal.getOrCreateInstance(dialog).show();
        refresh();
    });
    form.addEventListener('change', refresh);
    form.addEventListener('submit', async function (event) {
        event.preventDefault();
        asked++;
        ok.disabled = true;
        try {
            const answer = await send(form.dataset.restoreUrl, { id: backup.id, from: backup.from, how: choice() });
            if (!answer.ok) throw new Error(answer.message);
            window.location.reload();
        } catch (error) {
            preview.replaceChildren(make('p', 'settings-result is-error', error.message));
        }
    });

    // ------------------------------------------------------------ send a backup to a linked desktop
    const sendDialog = document.getElementById('send-dialog');
    if (sendDialog) {
        const sendForm = sendDialog.querySelector('[data-send-form]');
        const sendSubject = sendForm.querySelector('[data-send-subject]');
        page.addEventListener('click', function (event) {
            const button = event.target.closest('[data-send]');
            if (!button) return;
            sendForm.querySelector('[data-send-id]').value = button.dataset.send;
            sendSubject.textContent = sendSubject.dataset.text.replace('{0}', button.dataset.restoreName);
            window.bootstrap.Modal.getOrCreateInstance(sendDialog).show();
        });
        sendForm.addEventListener('submit', function () {
            sendForm.action = sendForm.dataset.action.replace('/0/', '/' + sendForm.querySelector('[data-send-device]').value + '/');
        });
    }

    // ------------------------------------------------------------ a desktop: the backups on the site
    const siteButton = page.querySelector('[data-site-backups]');
    if (siteButton) {
        const list = page.querySelector('[data-site-list]');
        const result = page.querySelector('[data-site-result]');
        siteButton.addEventListener('click', async function () {
            siteButton.disabled = true;
            show(result, text.working);
            try {
                const response = await fetch(siteButton.dataset.siteBackups, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
                const answer = await response.json();
                if (!answer.ok) throw new Error(answer.message || text.failed);
                show(result, answer.backups.length ? '' : text.noSiteBackups);
                list.replaceChildren();
                answer.backups.forEach(function (item) {
                    const row = make('li', 'tbx-row tbx-row--two-line backup-sync-row');
                    const main = make('div', 'tbx-row-main');
                    main.appendChild(make('span', 'tbx-row-title', item.title));
                    main.appendChild(make('span', 'tbx-row-sub', item.detail));
                    const button = make('button', 'btn btn-sm btn-outline-secondary');
                    button.type = 'button';
                    button.dataset.restore = item.id;
                    button.dataset.restoreFrom = 'Site';
                    button.dataset.restoreName = item.title;
                    button.innerHTML = window.Toolbox.icon('undo-2', 16);
                    button.appendChild(document.createTextNode(text.restore));
                    row.append(main, button);
                    list.appendChild(row);
                });
                list.hidden = !answer.backups.length;
            } catch (error) {
                show(result, error instanceof SyntaxError ? text.failed : error.message, false);
            }
            siteButton.disabled = false;
        });
    }
})(document);
