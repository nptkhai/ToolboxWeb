// Desktop linked with the IIS site (Views/Shared/_Layout.cshtml): asks once a minute whether a sync
// in the background changed data, waits for a look, or the site sent a backup, and says so in a bar.
// A screen offers to reload itself; the window around the screens points to the page.
(function () {
    'use strict';

    const meta = document.querySelector('meta[name="toolkit-sync"]');
    if (!meta) {
        return;
    }

    const root = document.documentElement;
    const isScreen = root.hasAttribute('data-embedded');
    const isShell = root.hasAttribute('data-screen-shell');
    const onPage = Boolean(document.querySelector('[data-backup-sync]'));
    const told = new Set();

    function bar(key, message, action, run) {
        if (told.has(key)) {
            return;
        }
        told.add(key);
        document.querySelectorAll('[data-sync-bar]').forEach(function (old) { old.remove(); });
        const node = document.createElement('div');
        node.className = 'tbx-update-bar';
        node.setAttribute('role', 'status');
        node.setAttribute('data-sync-bar', '');
        const label = document.createElement('span');
        label.className = 'tbx-update-bar-text';
        label.textContent = message;
        const go = document.createElement('button');
        go.type = 'button';
        go.className = 'btn btn-primary btn-sm';
        go.textContent = action;
        go.addEventListener('click', function () { node.remove(); run(); });
        const close = document.createElement('button');
        close.type = 'button';
        close.className = 'btn btn-sm tbx-icon-button';
        close.setAttribute('aria-label', meta.dataset.textClose);
        close.innerHTML = window.Toolbox.icon('x', 16);
        close.addEventListener('click', function () { node.remove(); });
        node.append(label, go, close);
        document.body.appendChild(node);
    }

    function open() {
        window.Toolbox.go(meta.dataset.page);
    }

    async function check() {
        if (document.visibilityState === 'hidden' || (window.Toolbox.isScreenVisible && !window.Toolbox.isScreenVisible())) {
            return;
        }
        let state;
        try {
            const response = await fetch(meta.dataset.state, { cache: 'no-store', headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            state = response.ok ? await response.json() : null;
        } catch (error) {
            // Quitting or restarting: the next time tries again.
        }
        if (!state) {
            return;
        }
        if (!isShell && String(state.revision) !== meta.content) {
            bar('revision-' + state.revision, meta.dataset.textChanged, meta.dataset.textReload, function () { window.location.reload(); });
        } else if (!isScreen && !onPage && state.offer) {
            bar('offer-' + state.offer, meta.dataset.textOffer, meta.dataset.textOpen, open);
        } else if (!isScreen && !onPage && state.review) {
            bar('review', meta.dataset.textReview, meta.dataset.textOpen, open);
        }
    }

    window.setInterval(check, 60 * 1000);
    window.setTimeout(check, 5 * 1000);
})();
