// AI on the Jira screens (window.ToolboxAi, config from Views/Shared/_AiAssist.cshtml). Loaded only
// where AI is allowed, so page scripts ask `window.ToolboxAi` before drawing anything of it.
//
// Everything goes one way: prepare (the server reads Jira, masks the text and keeps it), show
// exactly that text and who gets it, send it by its id when the person presses the button, show the
// answer, and put it in a field only when the person presses "Use". Nothing here writes to Jira.
//
//   ToolboxAi.estimate({ request(), browseBase, onUse(written) })   a panel suggesting hours
//   ToolboxAi.worklog({ request(), onUse(text) })                    a panel writing a log's text
//   ToolboxAi.mountSummary(slot, key, browseBase)                    the summary of an issue; kept while the page is open
//   ToolboxAi.all(button, state, panels)                             one button for several estimate panels
//   ToolboxAi.used(runId, estimate)                                  the hours the subtask was created with
// A panel is { el, runId, phase, open(), prepare(), send(), use(), close() }; el holds its button too.
// onUse gives back a function that undoes it.
//
// Buttons carry .ai-only and show while <html data-ai-ready>; the AI connections tab tells the
// other open screens about a change through a BroadcastChannel.
(function (window, document) {
    'use strict';

    const config = JSON.parse(document.getElementById('ai-assist-config')?.textContent || 'null');
    if (!config) {
        return;
    }

    const text = config.text;
    const summaries = new Map();
    let ready = config.ready;

    const fmt = (template, ...args) => String(template || '').replace(/\{(\d+)\}/g, (m, i) => (args[i] === undefined ? m : args[i]));
    const number = (value, decimals) => window.Toolbox.format.number(value, decimals || 0);

    function make(tag, className, content) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (content !== undefined) node.textContent = content;
        return node;
    }

    function button(className, icon, label, onClick) {
        const node = make('button', 'btn ' + className);
        node.type = 'button';
        if (icon) node.innerHTML = window.Toolbox.icon(icon, 14);
        node.appendChild(document.createTextNode(label));
        node.addEventListener('click', onClick);
        return node;
    }

    /** POST (GET when the body is null) answering JiraApiResponse.data; throws with the server's message. */
    async function request(url, body, signal) {
        let response;
        try {
            response = await fetch(url, {
                method: body === null ? 'GET' : 'POST',
                headers: { 'X-Requested-With': 'XMLHttpRequest', 'Content-Type': 'application/json', RequestVerificationToken: config.token },
                body: body === null ? undefined : JSON.stringify(body || {}),
                signal
            });
        } catch (error) {
            if (error.name === 'AbortError') throw error;
            throw new Error(text.RequestFailed);
        }
        const result = await response.json().catch(() => null);
        if (result?.requiresLogin) window.Toolbox.goTop(config.loginUrl);
        if (!response.ok || !result || result.success === false) throw new Error(result?.message || text.RequestFailed);
        return result.data;
    }

    /** Copies a text shown in node, or selects it there when the browser does not allow copying: Ctrl+C does the rest. */
    async function copy(value, node, done) {
        try {
            await navigator.clipboard.writeText(value);
            window.Toolbox.notify(done, 'success');
        } catch (error) {
            window.getSelection().selectAllChildren(node);
        }
    }

    // ------------------------------------------------------------------ whether AI is on

    function setReady(value) {
        ready = value;
        document.documentElement.toggleAttribute('data-ai-ready', ready.ready);
        document.documentElement.toggleAttribute('data-ai-bulk', ready.bulk);
    }

    setReady(ready);
    if (window.BroadcastChannel) {
        new window.BroadcastChannel('toolbox.ai').addEventListener('message', (event) => setReady(event.data));
    }

    // ------------------------------------------------------------------ the preview

    /** Text with every [SECRET], [EMAIL]… marked, from text nodes only. */
    function marked(target, content) {
        target.replaceChildren(...content.split(/(\[(?:CONNECTION|SECRET|EMAIL|PHONE)\])/).map((part, i) => (i % 2 ? make('mark', '', part) : document.createTextNode(part))));
        return target;
    }

    function maskPills(masked) {
        const box = make('p', 'ai-masks');
        const kinds = Object.keys(masked);
        box.append(...(kinds.length
            ? kinds.map((kind) => make('span', 'tbx-pill is-warning', text['Mask.' + kind] + ' × ' + number(masked[kind])))
            : [make('span', '', text['Preview.Nothing'])]));
        return box;
    }

    function textBox(content, label) {
        const box = marked(make('pre', 'ai-text'), content);
        box.tabIndex = 0;
        box.setAttribute('aria-label', label);
        return box;
    }

    function instructions(content) {
        const box = make('details', 'ai-details');
        box.append(make('summary', '', text['Preview.Instructions']), make('pre', 'ai-text', content));
        return box;
    }

    function meta(answer) {
        return fmt(text['Preview.Meta'], answer.model, number(answer.inputTokens), number(answer.outputTokens), number(answer.durationMs / 1000, 1))
            + (answer.costUsd === null ? '' : ' · ' + fmt(text['Preview.MetaCost'], number(answer.costUsd, 4)));
    }

    // ------------------------------------------------------------------ a panel

    /**
     * options: { label, url, request(), draw(answer) → nodes, use: { label(answer), run(answer) → undo } | null, changed() }
     */
    function panel(options) {
        const el = make('div', 'ai-assist');
        const box = make('div', 'ai-preview');
        box.hidden = true;
        const opener = button('btn-link btn-sm ai-only', 'wand-sparkles', options.label, () => self.open());
        el.append(opener, box);
        let preview = null;
        let reply = null;
        let error = '';
        let next = null;
        let undo = null;
        let running = null;

        const self = {
            el,
            // idle | preparing | preview | sending | done | failed
            phase: 'idle',
            runId: 0,
            get target() { return preview?.connectionName || ''; },

            async open() {
                await self.prepare();
                if (self.phase !== 'idle') box.querySelector('[data-ai-head]')?.focus({ preventScroll: true });
                box.scrollIntoView({ block: 'nearest' });
            },

            async prepare() {
                if (self.phase === 'preparing' || self.phase === 'sending') return;
                const mine = running = new AbortController();
                preview = reply = next = undo = null;
                error = '';
                go('preparing');
                try {
                    const got = await request(options.url, options.request(), mine.signal);
                    if (running !== mine) return;
                    preview = got;
                    go('preview');
                } catch (problem) {
                    if (running !== mine) return;
                    error = problem.message;
                    go('failed');
                }
            },

            async send() {
                if (!preview || self.phase === 'sending') return;
                const mine = running = new AbortController();
                error = '';
                next = undo = null;
                go('sending');
                try {
                    const answer = await request(config.urls.run, { previewId: preview.id, connectionId: preview.connectionId }, mine.signal);
                    if (running !== mine) return;
                    if (answer.ok) {
                        reply = answer;
                        self.runId = answer.runId;
                        go('done');
                    } else {
                        error = answer.message;
                        next = answer.next;
                        go('failed');
                    }
                } catch (problem) {
                    if (running !== mine) return;
                    error = problem.name === 'AbortError' ? text['Preview.Cancelled'] : problem.message;
                    go('failed');
                }
            },

            use() {
                if (self.phase !== 'done' || !options.use) return;
                undo = options.use.run(reply.answer) || null;
                go('done');
            },

            /** Folds the panel and stops what is running. */
            close() {
                const old = running;
                running = null;
                old?.abort();
                go('idle');
            }
        };

        function go(phase) {
            self.phase = phase;
            // The keyboard stays in the panel when the button that was pressed goes away.
            const inside = box.contains(document.activeElement);
            draw();
            if (inside && phase !== 'idle') box.querySelector('[data-ai-head]')?.focus({ preventScroll: true });
            if (inside && phase === 'idle') opener.focus();
            options.changed?.();
        }

        const row = (...nodes) => {
            const line = make('div', 'ai-actions');
            line.append(...nodes.filter(Boolean));
            return line;
        };
        const closer = () => button('btn-link btn-sm', '', text['Preview.Close'], () => self.close());
        const again = () => button('btn-link btn-sm', '', text['Preview.Again'], () => self.prepare());

        function head(content) {
            const title = make('p', 'ai-preview-title', content);
            title.dataset.aiHead = '';
            title.tabIndex = -1;
            return title;
        }

        function draw() {
            const { phase } = self;
            opener.hidden = phase !== 'idle';
            box.hidden = phase === 'idle';
            if (phase === 'idle') {
                box.replaceChildren();
            } else if (phase === 'preparing') {
                const line = head(text['Preview.Preparing']);
                line.setAttribute('role', 'status');
                box.replaceChildren(line, make('span', 'tbx-skeleton'));
            } else if (phase === 'preview' || phase === 'sending') {
                const busy = phase === 'sending';
                const send = button('btn-outline-primary btn-sm', 'wand-sparkles', fmt(text['Preview.Send'], preview.connectionName), () => self.send());
                send.disabled = busy;
                const state = make('span', 'ai-muted', busy ? text['Preview.Sending'] : '');
                state.setAttribute('role', 'status');
                box.replaceChildren(
                    head(fmt(text['Preview.Title'], preview.connectionName, preview.model)),
                    maskPills(preview.masked),
                    ...(preview.adds ? [make('p', 'ai-muted', preview.adds)] : []),
                    ...preview.notes.map((note) => make('p', 'ai-muted', note)),
                    textBox(preview.content, text['Preview.Content']),
                    instructions(preview.instructions),
                    row(send, busy ? button('btn-outline-secondary btn-sm', 'x', text['Preview.Cancel'], () => running?.abort()) : closer(), state));
            } else if (phase === 'done') {
                const { use } = options;
                box.replaceChildren(
                    ...options.draw(reply.answer, head),
                    row(use && !undo ? button('btn-outline-primary btn-sm', 'check', use.label(reply.answer), () => self.use()) : null,
                        undo ? make('span', 'ai-muted', text['Preview.Used']) : null,
                        undo ? button('btn-link btn-sm', '', text['Preview.Undo'], () => { undo(); undo = null; go('done'); }) : null,
                        again(), closer()),
                    make('p', 'ai-muted', meta(reply)));
            } else {
                const problem = make('div', 'tbx-error-state');
                problem.setAttribute('role', 'alert');
                problem.innerHTML = window.Toolbox.icon('circle-alert', 16);
                problem.appendChild(make('span', '', error));
                problem.dataset.aiHead = '';
                problem.tabIndex = -1;
                box.replaceChildren(problem, ...(next?.adds ? [make('p', 'ai-muted', next.adds)] : []), row(
                    // Another service gets the same text only when the person says so.
                    next && button('btn-outline-secondary btn-sm', '', fmt(text['Preview.Next'], next.name, next.model), () => {
                        preview = Object.assign({}, preview, { connectionId: next.id, connectionName: next.name, model: next.model, adds: next.adds });
                        self.send();
                    }),
                    again(), closer()));
            }
        }

        return self;
    }

    // ------------------------------------------------------------------ the features

    const written = (hours) => window.ToolboxJiraRequestRules.writtenTime(hours * 3600);

    function estimate({ request: body, browseBase, onUse, changed }) {
        return panel({
            label: text['Estimate.Open'],
            url: config.urls.estimate,
            request: body,
            changed,
            draw(answer, head) {
                const title = head(fmt(text['Estimate.Range'], written(answer.hours), written(answer.low), written(answer.high)));
                title.append(' ', make('span', 'tbx-pill ' + { low: 'is-warning', medium: 'is-neutral', high: 'is-success' }[answer.confidence], text['Estimate.Confidence.' + answer.confidence]));
                const list = make('ul', 'ai-points');
                list.append(...answer.reasons.map((reason) => make('li', '', reason)));
                const nodes = [title, list];
                if (answer.similar.length) {
                    const line = make('p', 'ai-muted', text['Estimate.Similar'] + ' ');
                    // Keys Jira gave us (the server lets no other through), as links to Jira.
                    line.insertAdjacentHTML('beforeend', answer.similar.map((key) => window.ToolboxJira.keyLink(key, browseBase, '')).join(', '));
                    nodes.push(line);
                }
                return nodes;
            },
            use: { label: (answer) => fmt(text['Estimate.Use'], written(answer.hours)), run: (answer) => onUse(written(answer.hours)) }
        });
    }

    function worklog({ request: body, onUse }) {
        return panel({
            label: text['Worklog.Open'],
            url: config.urls.worklog,
            request: body,
            draw: (answer, head) => [head(text['Worklog.Open']), make('pre', 'ai-text', answer.text)],
            use: { label: () => text['Worklog.Use'], run: (answer) => onUse(answer.text) }
        });
    }

    function points(label, list) {
        const block = make('div', 'ai-block');
        block.appendChild(make('p', 'ai-block-title', label));
        if (!list.length) {
            block.appendChild(make('p', 'ai-muted', text['Summary.None']));
            return block;
        }
        const ul = make('ul', 'ai-points');
        ul.append(...list.map((x) => {
            const li = make('li', '', x.text);
            if (x.source) li.append(' ', make('span', 'ai-muted', '(' + x.source + ')'));
            return li;
        }));
        block.appendChild(ul);
        return block;
    }

    /** Puts the issue's summary panel into a place that was just drawn; the panel itself lives on. */
    function mountSummary(slot, key) {
        if (!slot) return;
        if (!summaries.has(key)) {
            summaries.set(key, panel({
                label: text['Summary.Open'],
                url: config.urls.summary,
                request: () => ({ key }),
                draw: (answer, head) => [head(answer.request), points(text['Summary.Decided'], answer.decided), points(text['Summary.OpenPoints'], answer.open), points(text['Summary.Next'], answer.next)],
                use: null
            }));
        }
        slot.replaceChildren(summaries.get(key).el);
    }

    // ------------------------------------------------------------------ several estimates at once

    /** Runs work over the list, a few at a time. */
    async function pool(list, size, work) {
        const waiting = list.slice();
        await Promise.all(Array.from({ length: Math.max(1, size) }, async () => {
            while (waiting.length) await work(waiting.shift());
        }));
    }

    /**
     * One button for the panels of several parents: preview all, send all, use all. Every text is
     * still shown in its own panel before the second press sends it.
     */
    function all(target, state, panels) {
        let busy = false;

        function update() {
            const list = panels();
            const count = (phase) => list.filter((x) => x.phase === phase).length;
            const previews = count('preview');
            target.disabled = busy || !list.length;
            target.textContent = previews ? fmt(text['Estimate.AllSend'], number(previews), list.find((x) => x.phase === 'preview').target)
                : count('done') ? fmt(text['Estimate.AllUse'], number(count('done'))) : text['Estimate.All'];
        }

        async function step(message, list, size, work) {
            busy = true;
            let done = 0;
            const say = () => { state.textContent = fmt(message, number(done), number(list.length)); };
            say();
            update();
            await pool(list, size, async (x) => { await work(x); done += 1; say(); });
            busy = false;
            state.textContent = '';
            update();
        }

        target.addEventListener('click', async () => {
            const list = panels();
            const previews = list.filter((x) => x.phase === 'preview');
            const answered = list.filter((x) => x.phase === 'done');
            if (previews.length) await step(text['Estimate.AllSending'], previews, ready.maxParallel, (x) => x.send());
            else if (answered.length) answered.forEach((x) => x.use());
            else await step(text['Estimate.AllPreparing'], list, 2, (x) => x.prepare());
        });
        update();
        return { update };
    }

    /** Only a number for later comparison: a failure is nobody's problem. */
    function used(runId, estimateText) {
        if (runId && estimateText) request(config.urls.used, { runId, estimate: estimateText }).catch(() => { });
    }

    window.ToolboxAi = { config, request, copy, fmt, make, marked, maskPills, textBox, instructions, pool, setReady, estimate, worklog, mountSummary, all, used, get ready() { return ready; } };
})(window, document);
