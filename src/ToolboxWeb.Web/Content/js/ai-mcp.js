// "AI apps ask Jira" in the "AI connections" tab (Views/JiraCatalog/_AiConnections.cshtml): turns
// Toolkit's MCP server on, chooses what it answers, and adds the AI apps that may ask
// (Services/Ai/Mcp/McpAccessService.cs). The configuration of a new app holds its token: the server
// tells it once, it is shown in the dialog, and it is gone when the dialog closes.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-ai-mcp]');
    const modalElement = document.getElementById('ai-mcp-modal');
    const ai = window.ToolboxAi;
    const config = JSON.parse(document.getElementById('ai-connections-config')?.textContent || 'null');
    if (!root || !modalElement || !ai || !config) {
        return;
    }

    const text = config.text;
    const { fmt, make, request } = ai;
    const notify = (message, type) => window.Toolbox.notify(message, type);
    const el = (name) => root.querySelector(`[data-ai-mcp-${name}]`);
    const part = (name) => modalElement.querySelector(`[data-ai-mcp-${name}]`);
    const number = (value) => window.Toolbox.format.number(value, 0);
    const app = part('app');
    const name = part('name');
    let state = null;
    let aiEnabled = null;

    // As the other dialogs do: painted under the backdrop inside .app-shell, so it moves to <body>.
    const host = document.createElement('div');
    host.className = 'content-area tbx-modal-host';
    host.appendChild(modalElement);
    document.body.appendChild(host);
    const modal = window.bootstrap.Modal.getOrCreateInstance(modalElement);

    function draw(next) {
        state = next;
        const on = state.aiEnabled && state.enabled;
        el('enabled').disabled = false;
        el('enabled').checked = state.enabled;
        el('add').disabled = false;
        el('state').textContent = text[on ? 'Mcp.State.On' : state.enabled ? 'Mcp.State.AiOff' : 'Mcp.State.Off'];
        el('state').className = 'tbx-pill ' + (on ? 'is-success' : state.enabled ? 'is-warning' : 'is-neutral');

        // Only the switches change, so the keyboard stays where it is.
        state.tools.forEach((x) => { root.querySelector(`[data-ai-mcp-tool="${x.name}"]`).checked = x.enabled; });
        el('clients').replaceChildren(...state.clients.map(client));
        el('clients').hidden = !state.clients.length;
        el('none').hidden = state.clients.length > 0;
    }

    function client(x) {
        const item = make('li', 'ai-mcp-client');
        const about = make('div', 'ai-mcp-about');
        about.appendChild(make('span', 'ai-name', x.name));
        const used = x.lastUsedAt
            ? fmt(text[x.lastTool ? 'Mcp.Client.Used' : 'Mcp.Client.Connected'], window.Toolbox.format.relative(x.lastUsedAt), x.lastTool ? text['Mcp.Tool.' + x.lastTool] || x.lastTool : '', number(x.calls))
            : text['Mcp.Client.Never'];
        const line = make('span', 'ai-sub', text['Mcp.App.' + x.app] + ' · ' + used);
        if (x.lastUsedAt) line.title = window.Toolbox.format.dateTime(x.lastUsedAt);
        about.appendChild(line);
        const remove = make('button', 'btn tbx-icon-button is-danger');
        remove.type = 'button';
        remove.title = fmt(text['Mcp.Client.Delete'], x.name);
        remove.setAttribute('aria-label', remove.title);
        remove.innerHTML = window.Toolbox.icon('trash-2');
        remove.addEventListener('click', async () => {
            if (await window.Toolbox.confirm({ title: text['Mcp.Delete.Title'], message: fmt(text['Mcp.Delete.Text'], x.name), okText: text['Delete.Ok'] })
                && await change(config.urls.mcpDelete, { id: x.id })) {
                notify(fmt(text['Mcp.Deleted'], x.name), 'success');
                el('add').focus();
            }
        });
        item.append(about, remove);
        return item;
    }

    async function change(url, body) {
        try {
            draw(await request(url, body));
            return true;
        } catch (error) {
            notify(error.message, 'error');
            if (state) draw(state);
            return false;
        }
    }

    async function load() {
        el('problem').textContent = '';
        try {
            draw(await request(config.urls.mcp, null));
        } catch (error) {
            el('problem').textContent = error.message;
        }
    }

    /** ai-connections.js, whenever it draws: the switch of AI itself also stops this. */
    function render(next) {
        if (aiEnabled === next.rules.enabled) return;
        aiEnabled = next.rules.enabled;
        load();
    }

    // ------------------------------------------------------------------ dialog

    const suggested = () => text['Mcp.App.' + app.value];
    let shown = '';

    function step(setup) {
        part('form').hidden = Boolean(setup);
        part('result').hidden = !setup;
        part('create').hidden = Boolean(setup);
        part('cancel').hidden = Boolean(setup);
        part('done').hidden = !setup;
        part('text').textContent = setup ? setup.text : '';
        part('how').textContent = setup ? text['Mcp.How.' + setup.app] : '';
        part('error').textContent = '';
    }

    el('add').addEventListener('click', () => {
        window.ToolboxSelect.set(app, 'claude-desktop');
        shown = name.value = suggested();
        step(null);
        modal.show();
    });

    app.addEventListener('change', () => {
        // The suggested name follows the app; what was typed stays.
        if (name.value.trim() === shown) name.value = suggested();
        shown = suggested();
    });

    part('form').addEventListener('submit', async (event) => {
        event.preventDefault();
        const create = part('create');
        create.disabled = true;
        part('error').textContent = '';
        try {
            const answer = await request(config.urls.mcpClient, { app: app.value, name: name.value });
            draw(answer.state);
            step(answer.setup);
            part('copy').focus();
        } catch (error) {
            part('error').textContent = error.message;
        } finally {
            create.disabled = false;
        }
    });

    part('copy').addEventListener('click', () => ai.copy(part('text').textContent, part('text'), text['Mcp.Copied']));

    // The token does not stay in the page.
    modalElement.addEventListener('hidden.bs.modal', () => step(null));

    // ------------------------------------------------------------------ start

    el('enabled').addEventListener('change', (event) => change(config.urls.mcpEnabled, { enabled: event.target.checked }));
    root.querySelectorAll('[data-ai-mcp-tool]').forEach((x) => x.addEventListener('change', () => change(config.urls.mcpTool, { name: x.dataset.aiMcpTool, enabled: x.checked })));
    el('refresh').addEventListener('click', load);

    window.ToolboxAiMcp = { render };
})(window, document);
