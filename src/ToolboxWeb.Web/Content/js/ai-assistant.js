// Jira assistant (/assistant.html, Views/AiAssistant/Index.cshtml, Services/Ai/AiAssistantService.cs).
// Pressing "Ask" sends the question. When the AI wants something from Jira, Toolkit reads it and
// shows it; it goes out with the next step when the person presses "Send", or at once while "Let
// the steps run" is on. The server keeps the conversation and sends only what it showed. Everything
// from the server is written as text; only issue keys it knows become links.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-as]');
    const config = JSON.parse(document.getElementById('ai-assistant-config')?.textContent || 'null');
    const ai = window.ToolboxAi;
    if (!root || !config || !ai) {
        return;
    }

    const text = config.text;
    const { fmt, make, request } = ai;
    const el = (name) => root.querySelector(`[data-as-${name}]`);
    const number = (value, decimals) => window.Toolbox.format.number(value, decimals || 0);
    const question = el('question');
    const auto = el('auto');
    let conversation = null;    // its id on the server
    let turn = null;            // the question being answered: { el, status }
    let running = null;

    function button(className, icon, label, onClick) {
        const node = make('button', 'btn btn-sm ' + className);
        node.type = 'button';
        if (icon) node.innerHTML = window.Toolbox.icon(icon, 14);
        node.appendChild(document.createTextNode(label));
        node.addEventListener('click', onClick);
        return node;
    }

    function row(...nodes) {
        const line = make('div', 'ai-actions');
        line.append(...nodes.filter(Boolean));
        return line;
    }

    function details(label, open, ...nodes) {
        const box = make('details', 'ai-details');
        box.open = open;
        box.append(make('summary', '', label), ...nodes);
        return box;
    }

    // ------------------------------------------------------------------ what is going on

    function busy(message) {
        el('ask').disabled = Boolean(message);
        root.querySelectorAll('[data-as-example]').forEach((x) => { x.disabled = Boolean(message); });
        el('new').disabled = Boolean(message) || !conversation;
        turn?.status.remove();
        if (!message || !turn) return;
        const state = make('span', 'ai-muted', message);
        state.setAttribute('role', 'status');
        turn.status = row(state, button('btn-outline-secondary', 'x', text.Stop, () => running?.abort()));
        turn.el.appendChild(turn.status);
    }

    function step(...nodes) {
        const box = make('div', 'as-step');
        box.append(...nodes.filter(Boolean));
        turn.el.appendChild(box);
        return box;
    }

    // ------------------------------------------------------------------ a question

    async function ask() {
        const value = question.value.trim();
        if (!value || running) return;
        el('problem').textContent = '';
        running = new AbortController();
        busy(text.Asking);
        try {
            const first = await request(config.askUrl, { conversationId: conversation, question: value }, running.signal);
            conversation = first.conversationId;
            question.value = '';
            el('start').hidden = true;
            // One that was left half way stays to be read, without its buttons.
            el('log').querySelectorAll('.as-step [data-as-open]').forEach((x) => x.remove());
            turn = { el: make('section', 'as-turn'), status: make('div') };
            turn.el.setAttribute('aria-label', fmt(text.You, first.question));
            const asked = make('p', 'as-question');
            ai.marked(asked, first.question);
            turn.el.appendChild(asked);
            el('log').appendChild(turn.el);
            const masked = Object.keys(first.next.masked).length ? ai.maskPills(first.next.masked) : null;
            if (masked) step(masked);
            await send(first.next);
        } catch (error) {
            running = null;
            busy('');
            if (error.name !== 'AbortError') el('problem').textContent = error.message;
        }
    }

    async function send(preview, before) {
        before?.remove();
        // Seen and sent: folded, so the answer is not pages further down.
        turn.el.querySelectorAll('details').forEach((x) => { x.open = false; });
        running = new AbortController();
        busy(fmt(text.Reading, preview.connectionName));
        let next = null;
        try {
            next = await request(config.sendUrl, { conversationId: conversation, previewId: preview.id, connectionId: preview.connectionId }, running.signal);
        } catch (error) {
            running = null;
            busy('');
            failed(preview, error.name === 'AbortError' ? text.Stopped : error.message, null);
            return;
        }
        running = null;
        busy('');
        if (next.kind === 'failed') {
            failed(preview, next.run.message, next.run.next);
        } else if (next.kind === 'answer') {
            answered(next);
        } else {
            await read(next);
        }
    }

    /** What Toolkit read from Jira, and the button that sends it. */
    async function read(next) {
        const shown = next.reads.map((x) => details(
            (x.isError ? text.ReadFailed + ' ' : '') + fmt(text.ReadTitle, [text['Tool.' + x.tool], readable(x.arguments)].filter(Boolean).join(' · ')),
            !auto.checked,
            ai.textBox(x.result, text['Tool.' + x.tool])));
        const box = step(...shown);
        if (auto.checked) {
            await send(next.next);
            return;
        }
        const target = make('p', 'ai-preview-title', fmt(text.NextTitle, next.next.connectionName, next.next.model));
        const line = row(
            button('btn-outline-primary', 'wand-sparkles', fmt(text.Send, next.next.connectionName), () => send(next.next, open)),
            make('span', 'ai-muted', fmt(text.Answered, number(next.callsLeft))));
        const open = make('div', 'as-step');
        open.dataset.asOpen = '';
        open.append(target,
            ...(next.next.adds ? [make('p', 'ai-muted', next.next.adds)] : []),
            details(text.WholeText, false, ai.maskPills(next.next.masked), ai.textBox(next.next.content, text.WholeLabel), ai.instructions(next.next.instructions)),
            line);
        box.appendChild(open);
        line.querySelector('button').focus({ preventScroll: true });
        open.scrollIntoView({ block: 'nearest' });
    }

    /** {"jql":"…","limit":3} as "…, limit 3": the first argument speaks for itself. */
    function readable(json) {
        try {
            return Object.entries(JSON.parse(json)).map(([name, value], i) => (i === 0 && typeof value === 'string' ? value : name + ' ' + value)).join(', ');
        } catch (error) {
            return json;
        }
    }

    function answered(next) {
        const box = make('p', 'as-answer');
        box.tabIndex = -1;
        const known = new Set(next.keys);
        // Text nodes, and links only for keys that were in the question or came from Jira.
        next.text.split(/([A-Z][A-Z0-9_]+-\d+)/).forEach((part, i) => {
            if (i % 2 && known.has(part)) box.insertAdjacentHTML('beforeend', window.ToolboxJira.keyLink(part, config.browseBase, ''));
            else box.appendChild(document.createTextNode(part));
        });
        const run = next.run;
        step(box,
            next.unknownKeys.length ? make('p', 'ai-muted as-problem', fmt(text.Unknown, next.unknownKeys.join(', '))) : null,
            make('p', 'ai-muted', fmt(ai.config.text['Preview.Meta'], run.model, number(run.inputTokens), number(run.outputTokens), number(run.durationMs / 1000, 1))));
        turn = null;
        busy('');
        box.focus({ preventScroll: true });
        box.scrollIntoView({ block: 'nearest' });
    }

    function failed(preview, message, other) {
        const problem = make('div', 'tbx-error-state');
        problem.setAttribute('role', 'alert');
        problem.innerHTML = window.Toolbox.icon('circle-alert', 16);
        problem.appendChild(make('span', '', message));
        const box = step(problem, other?.adds ? make('p', 'ai-muted', other.adds) : null, row(
            button('btn-outline-secondary', 'refresh-cw', text.Again, () => send(preview, box)),
            // Another service gets the same text only when the person says so.
            other && button('btn-outline-secondary', '', fmt(ai.config.text['Preview.Next'], other.name, other.model),
                () => send(Object.assign({}, preview, { connectionId: other.id, connectionName: other.name, model: other.model }), box))));
        box.querySelector('.ai-actions').dataset.asOpen = '';
    }

    // ------------------------------------------------------------------ the page

    async function restart() {
        if (running || !conversation) return;
        if (!await window.Toolbox.confirm({ title: text['New.Title'], message: text['New.Text'], okText: text['New.Ok'] })) return;
        const old = conversation;
        conversation = turn = null;
        el('log').replaceChildren();
        el('start').hidden = false;
        el('new').disabled = true;
        question.focus();
        // Forgotten on the server too; when that fails it ends by itself.
        request(config.endUrl, { conversationId: old }).catch(() => {});
    }

    el('form').addEventListener('submit', (event) => { event.preventDefault(); ask(); });
    question.addEventListener('keydown', (event) => {
        // Not while an input method is still putting a letter together.
        if (event.key !== 'Enter' || event.shiftKey || event.isComposing) return;
        event.preventDefault();
        ask();
    });
    root.querySelectorAll('[data-as-example]').forEach((x) => x.addEventListener('click', () => { question.value = x.textContent; ask(); }));
    el('new').addEventListener('click', restart);
    auto.addEventListener('change', async () => {
        try {
            await request(config.autoUrl, { enabled: auto.checked });
            window.Toolbox.notify(text['AutoSaved.' + (auto.checked ? 'on' : 'off')], 'success');
        } catch (error) {
            auto.checked = !auto.checked;
            window.Toolbox.notify(error.message, 'error');
        }
    });

    // The AI connections tab, open elsewhere, may turn AI on or off.
    function showReady(ready) {
        el('off').hidden = ready;
        el('main').hidden = !ready;
    }
    if (window.BroadcastChannel) new window.BroadcastChannel('toolbox.ai').addEventListener('message', (event) => showReady(event.data.ready));

    window.Toolbox.palette?.add({ id: 'assistant-new', label: text['Cmd.New'], icon: 'plus', run: restart });
    if (!el('main').hidden) question.focus({ preventScroll: true });
})(window, document);
