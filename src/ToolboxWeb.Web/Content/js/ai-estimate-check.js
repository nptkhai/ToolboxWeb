// The estimate check in the "AI connections" tab (Views/JiraCatalog/_AiConnections.cshtml): asks the
// AI for the hours of the person's last finished subtasks, knowing only what was known when each was
// made, and compares its hours and the person's own estimates with what was logged. Passing it opens
// "suggest hours for all" on the Requests screen, for the model it was done with
// (Services/Ai/AiJiraService.cs). All texts are shown before the one button that sends them.
(function (window, document) {
    'use strict';

    const root = document.querySelector('[data-ai-check]');
    const ai = window.ToolboxAi;
    const config = JSON.parse(document.getElementById('ai-connections-config')?.textContent || 'null');
    if (!root || !ai || !config) {
        return;
    }

    const text = config.text;
    const { fmt, make } = ai;
    const el = (name) => root.querySelector(`[data-ai-check-${name}]`);
    const hours = (value) => window.Toolbox.format.number(value, 2) + 'h';
    const number = (value) => window.Toolbox.format.number(value, 0);
    let items = [];      // [{ key, summary, estimateHours, loggedHours, preview, answer, error, runId }]
    let running = null;
    let state = null;

    /** The last outcome, from the saved rules (ai-connections.js hands the state over). */
    function render(next) {
        state = next;
        const trial = state.rules.estimateTrial;
        const on = state.ready.ready;
        el('start').disabled = !on || Boolean(running);
        el('result').hidden = !trial;
        if (!trial) return;
        const open = state.ready.bulk;
        const tone = open ? 'is-success' : trial.passed ? 'is-neutral' : 'is-warning';
        el('verdict').className = 'tbx-pill ' + tone;
        el('verdict').textContent = text[open ? 'Check20.Passed' : trial.passed ? 'Check20.OtherModel' : 'Check20.Failed'];
        el('numbers').textContent = fmt(text['Check20.Numbers'], number(trial.count), trial.model, hours(trial.mineError), hours(trial.aiError), window.Toolbox.format.dateTime(trial.at));
        el('weak').hidden = trial.same * 2 < trial.count;
        el('weak').textContent = fmt(text['Check20.Weak'], number(trial.same), number(trial.count));
    }

    function renderItems() {
        el('rows').replaceChildren(...items.map((x) => {
            const tr = make('tr');
            const name = make('td');
            if (!x.details) {
                // Kept from one drawing to the next, so an open text stays open.
                x.details = make('details', 'ai-details');
                x.details.append(make('summary', '', x.key + ' · ' + x.summary), ai.maskPills(x.preview.masked), ai.textBox(x.preview.content, text['Check20.Content']));
            }
            name.appendChild(x.details);
            const cell = (value, tone) => make('td', 'is-number' + (tone ? ' ' + tone : ''), value);
            const answer = x.answer ? cell(hours(x.answer.hours)) : cell(x.error || '–', x.error ? 'is-error' : '');
            tr.append(name, cell(hours(x.estimateHours)), answer, cell(hours(x.loggedHours)));
            return tr;
        }));
        el('list').hidden = !items.length;
        const target = items[0]?.preview;
        const left = items.filter((x) => !x.answer).length;
        el('send').hidden = !left;
        el('send').textContent = target ? fmt(text['Check20.Send'], number(left), target.connectionName, target.model) : '';
        if (target) el('instructions').replaceChildren(...(target.adds ? [ai.make('p', 'ai-muted', target.adds)] : []), ai.instructions(target.instructions));
    }

    function busy(on) {
        el('start').disabled = on || !state?.ready.ready;
        el('send').disabled = on;
        el('cancel').hidden = !on;
    }

    el('start').addEventListener('click', async () => {
        running = new AbortController();
        busy(true);
        items = [];
        renderItems();
        el('state').textContent = text['Check20.Preparing'];
        try {
            items = await ai.request(ai.config.urls.check, {}, running.signal);
            el('state').textContent = fmt(text['Check20.Ready'], number(items.length));
        } catch (error) {
            el('state').textContent = error.name === 'AbortError' ? text['Check20.Cancelled'] : error.message;
        }
        running = null;
        busy(false);
        renderItems();
        if (items.length) el('send').focus();
    });

    el('send').addEventListener('click', async () => {
        const mine = running = new AbortController();
        busy(true);
        const left = items.filter((x) => !x.answer);
        let done = 0;
        const say = () => { el('state').textContent = fmt(text['Check20.Sending'], number(done), number(left.length)); };
        say();
        await ai.pool(left, state.rules.maxParallel, async (x) => {
            if (mine.signal.aborted) return;
            x.error = '';
            try {
                const answer = await ai.request(ai.config.urls.run, { previewId: x.preview.id, connectionId: x.preview.connectionId }, mine.signal);
                if (answer.ok) Object.assign(x, { answer: answer.answer, runId: answer.runId });
                else x.error = answer.message;
            } catch (error) {
                x.error = error.name === 'AbortError' ? '' : error.message;
            }
            done += 1;
            say();
            renderItems();
        });
        running = null;
        busy(false);
        renderItems();
        const answered = items.filter((x) => x.answer);
        if (mine.signal.aborted) {
            el('state').textContent = text['Check20.Cancelled'];
        } else if (answered.length < config.minCheck) {
            // The reason is in the rows; the button sends what is left again.
            el('state').textContent = fmt(text['Check20.TooFewAnswers'], number(answered.length), number(config.minCheck));
        } else {
            try {
                await ai.request(ai.config.urls.checkResult, { ids: answered.map((x) => x.runId) });
                el('state').textContent = '';
            } catch (error) {
                el('state').textContent = error.message;
            }
        }
        root.dispatchEvent(new CustomEvent('ai:reload', { bubbles: true }));
    });

    el('cancel').addEventListener('click', () => running?.abort());

    window.ToolboxAiCheck = { render };
})(window, document);
