// The panel at the side with one issue (window.ToolboxJiraDrawer, markup in Views/Shared/_JiraDrawer.cshtml):
// its status, dates and hours, the buttons to log time and change the status, and the texts, files and
// comments of jira-issue-view.js. Used by Task management and Search; the list stays usable beside it.
//
// const drawer = ToolboxJiraDrawer.create({
//   config, mover,        // the page's config and its ToolboxJiraMove
//   mine(issue),          // whether time can be logged and the status changed from here
//   onLog(issue),
//   onPick(choice),       // { name, category, rows: [{ issue, route }], skipped }
//   siblings,             // { here(key), open(key) }: rows of this page, for the list of subtasks
//   onSeen(key), onClose(id)
// });
// drawer.open({ id, issue, parent, origin }), drawer.update({ issue, parent }) after a change,
// drawer.redraw(), drawer.close(), drawer.id (what is open, or null), drawer.view
(function (window, document) {
    'use strict';

    function create({ config, mover, mine, onLog, onPick, siblings, onSeen, onClose }) {
        const J = window.ToolboxJira;
        const text = (J.parseJsonScript('jira-drawer-config') || {}).text || {};
        const esc = J.escapeHtml;
        const icon = (name, size) => (window.Toolbox?.icon ? window.Toolbox.icon(name, size || 14) : '');
        const el = document.getElementById('jira-drawer');
        const title = document.getElementById('jira-drawer-title');
        const body = el.querySelector('[data-jira-drawer-body]');

        // Side panels paint under the backdrop inside .app-shell: this one lives in <body>.
        const host = document.createElement('div');
        host.className = 'content-area tbx-modal-host';
        host.appendChild(el);
        document.body.appendChild(host);

        let shown = null;   // { id, issue, parent, origin }

        const panel = () => (window.bootstrap?.Offcanvas ? window.bootstrap.Offcanvas.getOrCreateInstance(el) : null);
        const isOpen = () => el.classList.contains('show') || el.classList.contains('showing');
        const view = window.ToolboxJiraIssueView.create({ config, mover, siblings, onSeen });
        const field = (label, value) => `<div class="wf-field"><dt>${esc(label)}</dt><dd>${value}</dd></div>`;

        function draw() {
            const back = view.hold();
            mover.unwidget(body);
            if (!shown) {
                body.innerHTML = '';
                return;
            }
            const { issue, parent } = shown;
            const own = Boolean(mine?.(issue));
            const muted = (value) => `<span class="wf-muted">${esc(value)}</span>`;
            const parentKey = parent?.key || issue.parent;
            title.innerHTML = J.keyLink(issue.key, config.browseBase, text.OpenInJira);
            body.innerHTML = '<div class="wf-detail">'
                + `<h2 class="wf-detail-title">${esc(issue.summary)}</h2>`
                + `<div class="wf-detail-status">${J.statusPill(issue.status, issue.statusTone)}`
                + (issue.daysLate > 0 ? `<span class="tbx-pill is-danger">${esc(J.template(text.Late, issue.daysLate))}</span>` : '')
                + `<a class="wf-open-jira iv-open" href="${esc(J.browseUrl(config.browseBase, issue.key))}" target="_blank" rel="noopener noreferrer">${esc(text.OpenInJira)}${icon('external-link')}</a></div>`
                + '<div class="iv-actions">'
                + (own && issue.subtask ? `<button type="button" class="btn btn-primary btn-sm" data-jira-drawer-log>${icon('clock')}${esc(text.Log)}</button>` : '')
                + (config.treeUrl ? `<button type="button" class="btn btn-outline-secondary btn-sm" data-jira-drawer-tree>${icon('list-tree')}${esc(text.Tree)}</button>` : '') + '</div>'
                + (own ? mover.block(issue) : '')
                + '<dl class="wf-fields">'
                + field(text.TypePriority, `${esc(issue.issueType || '–')} · <span class="wf-prio ${J.priorityTone(issue.priority)}">${esc(issue.priority || '–')}</span>`)
                + field(text.Assignee, issue.assignee ? esc(issue.assignee) : muted(text.Unassigned))
                + field(text.Due, issue.dueDate ? esc(J.displayDate(issue.dueDate)) : muted(text.NoDue))
                + field(text.Estimate, issue.estimateHours ? esc(J.displayHours(issue.estimateHours)) : muted(text.NoEstimate))
                + field(text.Logged, esc(J.displayHours(issue.loggedHours || 0))) + '</dl>'
                + (parentKey ? `<p class="iv-parent">${esc(text.Parent)}: ${J.keyLink(parentKey, config.browseBase, text.OpenInJira)} ${esc(parent?.summary || issue.parentSummary || '')}</p>` : '')
                + '<div data-jira-drawer-view></div></div>';
            view.show(body.querySelector('[data-jira-drawer-view]'), { key: issue.key, parent: parentKey || '', subtask: Boolean(issue.subtask), issue });
            back();
            if (own) mover.bindBlock(body, issue, (route) => onPick({ name: route.to.name, category: route.to.category, rows: [{ issue, route }], skipped: [] }));
        }

        body.addEventListener('click', (event) => {
            if (!shown) return;
            if (event.target.closest('[data-jira-drawer-log]')) onLog(shown.issue);
            else if (event.target.closest('[data-jira-drawer-tree]')) {
                const project = window.ToolboxJiraCatalog.projectOf(shown.issue.key);
                window.Toolbox.go(`${config.treeUrl}?project=${encodeURIComponent(project)}&key=${encodeURIComponent(shown.issue.key)}`);
            }
        });
        el.querySelector('[data-jira-drawer-close]').addEventListener('click', () => panel()?.hide());
        el.addEventListener('hidden.bs.offcanvas', () => {
            const last = shown;
            shown = null;
            draw();
            onClose?.(last?.id);
            if (!document.activeElement || document.activeElement === document.body) last?.origin?.focus?.({ preventScroll: true });
        });

        return {
            view,
            get id() { return shown ? shown.id : null; },
            get issue() { return shown ? shown.issue : null; },
            isOpen,
            open(target) {
                shown = target;
                draw();
                body.scrollTop = 0;
                if (!isOpen()) panel()?.show();
            },
            update(target) {
                if (!shown) return;
                shown = Object.assign({}, shown, target);
                draw();
            },
            redraw: draw,
            close: () => panel()?.hide()
        };
    }

    window.ToolboxJiraDrawer = { create };
})(window, document);
