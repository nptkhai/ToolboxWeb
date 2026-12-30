// Rules of the AI work screen. Run: node --test tests/js/agent-work-rules.test.js (Node 18 or newer; nothing to install).
const test = require('node:test');
const assert = require('node:assert/strict');
const rules = require('../../src/ToolboxWeb.Web/Content/js/agent-work-rules.js');

const P = 'pending', D = 'done';
const row = (more = {}) => ({
  key: 'ABC-1', title: 'Title', sources: ['edu'], changedAt: '2026-12-20T02:00:00Z', steps: [D, D, D, 'ready', P, P],
  decisions: 2, waiting: 0, unsettled: 0, mine: 3, minePassed: 0, mineFailed: 0, criteria: 2, scope: 1, locked: true, lastFailed: false, problems: [], ...more
});
const DOING = { status: 'In Developing', statusCategory: 'indeterminate' };
const TESTING = { status: 'In Testing', statusCategory: 'indeterminate' };
const CLOSED = { status: 'Done', statusCategory: 'done' };

test('proposed subtasks against what Jira has', () => {
  const there = [{ key: 'ABC-2', summary: 'Sửa màn hình', estimateHours: 3, mine: true }, { key: 'ABC-3', summary: 'Viết script', estimateHours: null, mine: true, dueDate: '2027-01-05' }, { key: 'ABC-4', summary: 'Khác', estimateHours: 0, mine: false }];
  const rows = rules.proposedRows([
    { title: ' sửa MÀN hình ', hours: 3 }, { title: 'ABC-3 Viết script', hours: 2, work: 'Chỉ đọc' }, { title: '[ABC-4]: Khác', hours: 1 }, { title: 'ABC-9 lạ', hours: 1 }, { title: 'Kiểm thử', hours: null }, { title: 'ABC-2', hours: 5 }
  ], there);
  assert.deepEqual(rows.map((x) => [x.kind, x.key, x.title, x.done, x.on]), [
    ['new', '', 'sửa MÀN hình', 'ABC-2', false], ['estimate', 'ABC-3', 'Viết script', '', true], ['estimate', 'ABC-4', 'Khác', '', false], ['new', '', 'ABC-9 lạ', '', true], ['new', '', 'Kiểm thử', '', true], ['estimate', 'ABC-2', 'Sửa màn hình', 'ABC-2', false]
  ]);
  assert.deepEqual([rows[1].due, rows[1].isDated, rows[4].hours, rows[4].isDated], ['2027-01-05', true, '', false]);
  assert.deepEqual(rules.proposedRows(undefined, []), []);
  // One that got another title is known by the key it was made as, while Jira has it.
  const made = { 'Kiểm thử': 'ABC-4' };
  assert.equal(rules.proposedRows([{ title: 'Kiểm thử', hours: 1 }], there, made)[0].done, 'ABC-4');
  assert.equal(rules.proposedRows([{ title: 'Kiểm thử', hours: 1 }], [], made)[0].done, '');
});

test('a long subtask is split into parts that fit a day and add up', () => {
  const split = (hours) => rules.splitRow({ title: 'Việc ', on: true, due: '2027-01-05' }, hours, '(phần {0})');
  assert.deepEqual(split(12).map((x) => [x.title, x.hours, x.due]), [['Việc (phần 1)', 6, ''], ['Việc (phần 2)', 6, '']]);
  for (const hours of [8.25, 9.1, 16, 17, 25, 40]) {
    const parts = split(hours).map((x) => x.hours);
    assert.ok(parts.every((x) => x > 0 && x <= 8), `${hours}: ${parts}`);
    assert.ok(Math.abs(parts.reduce((a, b) => a + b, 0) - hours) < 0.011, `${hours}: ${parts}`);
  }
});

test('an issue is done only when nothing asked for was left behind', () => {
  const own = [{ key: 'A-2', parent: 'A-1' }, { key: 'A-3', parent: 'A-1' }, { key: 'B-2', parent: 'B-1' }, { key: 'C-2', parent: 'C-1' }];
  const row = (key, written, left) => ({ key, written, left });
  assert.deepEqual(rules.settledIssues([row('A-2', true, false), row('A-3', true, true), row('B-2', true, false), row('C-2', false, false)], own), { done: ['B-1'], left: ['A-1'] });
  assert.deepEqual(rules.settledIssues([row('A-2', false, false)], own), { done: [], left: [] });
});

test('what comes next, step by step', () => {
  const cases = [
    ['next', { steps: [D, P, P, P, P, P] }],
    ['next', { steps: [D, D, P, P, P, P] }],
    ['decide', { steps: [D, D, D, 'blocked', P, P], waiting: 1, unsettled: 2 }],
    ['confirm', { steps: [D, D, D, 'blocked', P, P], unsettled: 2 }],
    ['blocked', { steps: [D, D, D, 'blocked', P, P] }],
    ['blocked', { steps: [D, D, 'blocked', P, P, P] }],
    ['approve', {}],
    ['approve', { steps: [D, D, D, D, P, P] }],
    ['verify', { steps: [D, D, D, 'ready', D, P] }],
    ['error', { steps: [D, D, D, 'ready', D, P], lastFailed: true }],
    ['test', { steps: [D, D, D, 'ready', D, D], minePassed: 1 }],
    ['testfail', { steps: [D, D, D, 'ready', D, D], minePassed: 1, mineFailed: 1 }],
    ['handover', { steps: [D, D, D, 'ready', D, D], minePassed: 3 }],
    ['handover', { steps: [D, D, D, 'ready', D, D], mine: 0 }],
    ['verify', { steps: [D, D, D, 'ready', 'skipped', P] }],
    ['unread', { problems: ['noSteps'], steps: Array(6).fill('unknown') }],
    ['unread', { steps: [D, D, D, 'ready', 'unknown', P] }]
  ];
  cases.forEach(([reason, more]) => assert.equal(rules.reasonOf(row(more), DOING), reason, JSON.stringify(more)));
});

test('Jira closes an issue and shows where the files fell behind', () => {
  assert.equal(rules.reasonOf(row({ waiting: 2, unsettled: 2 }), CLOSED), 'closed');
  assert.equal(rules.groupOf(row({ waiting: 2, unsettled: 2 }), TESTING), 'drift');
  // Written, and in Jira with the testers: a check that never ran or failed long ago holds nobody up.
  const coded = { steps: [D, D, D, 'ready', D, P] };
  assert.equal(rules.reasonOf(row(coded), DOING), 'verify');
  assert.equal(rules.reasonOf(row(coded), TESTING), 'test');
  assert.equal(rules.reasonOf(row({ ...coded, lastFailed: true, mineFailed: 1 }), TESTING), 'test');
  assert.equal(rules.reasonOf(row({ ...coded, mine: 0 }), TESTING), 'handover');
  assert.equal(rules.stageAt(row(coded), TESTING), 5);
  assert.equal(rules.reasonOf(row(), null), 'approve');
});

test('a failed command before the code was written is part of the analysis', () => {
  assert.equal(rules.reasonOf(row({ lastFailed: true }), DOING), 'approve');
});

test('every issue is in exactly one group and in one stage', () => {
  const states = [D, 'ready', 'blocked', P, 'skipped', 'unknown'];
  let count = 0;
  states.forEach((a) => states.forEach((b) => states.forEach((c) => states.forEach((d) => [0, 2].forEach((waiting) => [0, 1].forEach((failed) => [null, DOING, TESTING, CLOSED].forEach((jira) => {
    const x = row({ steps: [D, a, b, c, d, failed ? D : P], waiting, unsettled: waiting, mineFailed: failed });
    assert.ok(rules.GROUPS.includes(rules.groupOf(x, jira)));
    const stages = rules.stagesOf(x, jira);
    const now = stages.filter((s) => s.now).length;
    assert.equal(now, rules.stageAt(x, jira) === 7 ? 0 : 1);
    assert.equal(stages.findIndex((s) => s.state !== 'done'), now ? stages.findIndex((s) => s.now) : -1);
    count += 1;
  })))))));
  assert.equal(count, 6 ** 4 * 2 * 2 * 4);
});

test('a log without the table: a step that is not clear is behind when a later one is done', () => {
  const read = (steps) => row({ steps, problems: ['stepLines', 'stepWords'] });
  assert.equal(rules.reasonOf(read([D, 'unknown', D, 'ready', P, P]), DOING), 'approve');
  assert.deepEqual(rules.nextSteps(read([D, 'unknown', D, P, P, P])), [3]);
  assert.deepEqual(rules.nextSteps(read([D, 'unknown', P, P, P, P])), [1, 2, 3]);
  assert.equal(rules.reasonOf(read([D, 'unknown', D, 'ready', 'unknown', P]), DOING), 'unread');
});

test('issues without files stand beside those that have some', () => {
  const files = [row({ key: 'ABC-1' }), row({ key: 'ABC-2' })];
  const choices = { 'ABC-2': { closedAt: '2026-12-30T01:00:00Z' }, 'ABC-3': { workflow: 'three', sources: ['web'] } };
  const all = rules.mergeRows(files, ['ABC-2', 'ABC-3', 'ABC-4'], { 'ABC-3': 'Ba' }, choices, 'docs', false);
  assert.deepEqual(all.map((x) => [x.key, x.isNew]), [['ABC-1', false], ['ABC-2', false], ['ABC-3', true], ['ABC-4', true]]);
  assert.deepEqual([all[2].title, all[2].workflow, all[2].sources, all[2].steps.length, all[3].workflow], ['Ba', 'three', ['web'], 5, 'docs']);
  assert.deepEqual(rules.mergeRows(files, ['ABC-2', 'ABC-3'], {}, choices, 'docs', true).map((x) => x.key), ['ABC-2', 'ABC-3']);

  assert.deepEqual([null, DOING, TESTING, CLOSED, { gone: true }].map((jira) => rules.reasonOf(all[2], jira)), ['start', 'start', 'passed', 'closed', 'gone']);
  assert.equal(rules.groupOf(all[2], DOING), 'new');
  assert.equal(rules.reasonOf(all[1], DOING), 'settled');
  assert.equal(rules.groupOf(row({ waiting: 9, unsettled: 9 }), { gone: true }), 'closed');
  assert.equal(rules.stageAt(all[2], DOING), 0);
});

test('the bar offers one step, or as many as there are to the end', () => {
  assert.deepEqual(rules.barOf(rules.newRow('ABC-1', '', null, 'six'), DOING, null, null), { order: '1', step: 1, max: 6, left: 0 });
  assert.deepEqual(rules.barOf(rules.newRow('ABC-1', '', null, 'eight'), DOING, null, 3), { order: '1', step: 1, max: 6, left: 3 }, 'a workflow that is gone');
  assert.deepEqual(rules.barOf(row({ steps: [D, D, P, P, P, P] }), DOING, null, 5), { order: '2', step: 2, max: 4, left: 4 });
  assert.deepEqual(rules.barOf(row({ steps: [D, D, D, 'blocked', P, P], unsettled: 1 }), DOING, null, 2), { order: '3 confirm', step: 3, max: 3, left: 0 });
  // The approval has its own dialog; answers come first; the log of Docs-as-State says what to do.
  assert.equal(rules.barOf(row(), DOING, null, 5), null);
  assert.equal(rules.barOf(row({ steps: [D, D, D, 'blocked', P, P], waiting: 1, unsettled: 1 }), DOING), null);
  assert.equal(rules.barOf(row({ steps: [D, D, D, 'blocked', P, P] }), DOING), null);
});

test('what was worked on in the last days is on top of its group', () => {
  const now = new Date('2026-12-20T09:00:00Z');
  const item = (key, changedAt, more, jira = DOING) => ({ row: row({ key, changedAt, ...more }), jira, live: null });
  const items = [
    item('ABC-1', '2026-11-01T02:00:00Z', { steps: [D, D, D, 'ready', D, P], lastFailed: true }), item('ABC-2', '2026-11-05T02:00:00Z'), item('ABC-3', '2026-12-18T02:00:00Z'), item('ABC-4', '2026-12-20T02:00:00Z'), item('ABC-5', '2026-10-01T02:00:00Z')
  ];
  assert.deepEqual(items.sort((a, b) => rules.compare(a, b, now)).map((x) => x.row.key), ['ABC-4', 'ABC-3', 'ABC-1', 'ABC-5', 'ABC-2']);
  const fresh = [['ABC-1', null], ['ABC-2', '2026-12-28'], ['ABC-3', '2026-12-21']].map(([key, dueDate]) => ({ row: rules.newRow(key, '', null, 'docs'), jira: { ...DOING, dueDate }, live: null }));
  assert.deepEqual(fresh.sort((a, b) => rules.compare(a, b, now)).map((x) => x.row.key), ['ABC-3', 'ABC-2', 'ABC-1']);
});

test('stages follow the steps', () => {
  const at = (more, jira) => rules.stageAt(row(more), jira || DOING);
  assert.equal(at({ steps: [P, P, P, P, P, P] }), 0);
  assert.equal(at({ steps: [D, D, P, P, P, P] }), 1);
  assert.equal(at({ steps: [D, D, D, 'blocked', P, P], unsettled: 1 }), 2);
  assert.equal(at({ unsettled: 1 }), 2);
  assert.equal(at({}), 3);
  assert.equal(at({ steps: [D, D, D, 'ready', D, P] }), 4);
  assert.equal(at({ steps: [D, D, D, 'ready', D, D] }), 5);
  assert.equal(at({ steps: [D, D, D, 'ready', D, D], minePassed: 3 }), 6);
  assert.equal(at({ steps: [D, D, D, 'ready', D, P] }, CLOSED), 7);
  assert.deepEqual(rules.stagesOf(row(), DOING).map((s) => s.state), ['done', 'done', 'done', 'you', 'todo', 'todo', 'todo']);
});

test('the command is the one the workflow knows', () => {
  const command = (more) => rules.commandOf(row(more), DOING);
  assert.equal(command({ steps: [D, P, P, P, P, P] }), 'edu ABC-1 Bước 1,2,3');
  assert.equal(command({ steps: [D, D, P, P, P, P], sources: ['edu', 'web'] }), 'edu,web ABC-1 Bước 2,3');
  assert.equal(command({ unsettled: 1 }), 'edu ABC-1 Bước 3 confirm');
  assert.equal(command({}), 'edu ABC-1 Bước 4 approve');
  assert.equal(command({ steps: [D, D, D, 'ready', D, P] }), 'edu ABC-1 Bước 5');
  assert.equal(command({ sources: [], steps: [D, D, D, 'ready', D, P] }), 'ABC-1 Bước 5');
  assert.equal(command({ steps: [D, D, D, 'ready', D, D] }), '');
});

test('the list starts with what needs the person, the longest wait first', () => {
  const item = (key, more, jira) => ({ row: row({ key, ...more }), jira: { ...DOING, ...jira } });
  const list = [
    item('A-1', { steps: [D, P, P, P, P, P] }),
    item('A-2', {}, { priority: 'Low' }),
    item('A-3', { waiting: 1, unsettled: 1, changedAt: '2026-12-22T02:00:00Z' }),
    item('A-4', { waiting: 1, unsettled: 1 }),
    item('A-5', {}, { priority: 'High' })
  ];
  assert.deepEqual(list.sort(rules.compare).map((x) => x.row.key), ['A-4', 'A-3', 'A-5', 'A-2', 'A-1']);
});

test('days are counted by the calendar', () => {
  assert.equal(rules.daysSince(new Date(2026, 11, 27, 23, 50), new Date(2026, 11, 28, 0, 10)), 1);
  assert.equal(rules.daysSince(new Date(2026, 11, 28, 1, 0), new Date(2026, 11, 28, 23, 0)), 0);
  assert.equal(rules.daysSince(new Date(2026, 11, 29), new Date(2026, 11, 28)), 0);
});

test('checks before the approval', () => {
  const ids = (checks) => checks.filter((c) => !c.ok).map((c) => c.id);
  assert.deepEqual(ids(rules.approvalChecks(row(), { open: [] })), []);
  assert.deepEqual(ids(rules.approvalChecks(row({ unsettled: 1, locked: false }), { shared: ['ABC-2'], open: ['a.cs'], scripts: ['08.sql'] })), ['decisions', 'locked', 'open', 'shared', 'script']);
  // git not read yet: nothing is said about open files.
  assert.ok(!rules.approvalChecks(row()).some((c) => c.id === 'open'));
});

// ------------------------------------------------------------------ answers

const decision = (more = {}) => ({ id: 'DEC-01', topic: 'Topic', question: 'Which?', proposal: 'This.', more: [], status: 'Open', ticked: false, note: '', line: 9, ...more });

test('the row of a decision says which of the four answers was given', () => {
  const cases = [
    [{}, '', ''],
    [{ ticked: true }, 'yes', ''],
    [{ ticked: true, note: 'and more' }, 'add', 'and more'],
    [{ note: 'the other column' }, 'other', 'the other column'],
    [{ note: 'Không áp dụng: một nhóm' }, 'na', 'một nhóm'],
    [{ note: 'Không áp dụng – chỉ một nhóm' }, 'na', 'chỉ một nhóm'],
    [{ note: 'Not applicable' }, 'na', ''],
    [{ status: 'Rejected', note: 'Missing replacement answer' }, '', ''],
    [{ status: 'Rejected', note: 'the other column' }, 'other', 'the other column']
  ];
  cases.forEach(([more, choice, note]) => assert.deepEqual(rules.answerOf(decision(more)), { choice, note }, JSON.stringify(more)));
});

test('an answer that needs a text is not complete without one', () => {
  assert.deepEqual(rules.CHOICES.map((choice) => rules.isComplete({ choice, note: '  ' })), [true, false, false, false]);
  assert.ok(rules.CHOICES.every((choice) => rules.isComplete({ choice, note: 'x' })));
  assert.ok(rules.isComplete({ choice: '', note: '' }), 'taking an answer back needs no text');
});

test('only a different answer counts as a change', () => {
  assert.ok(rules.isSameAnswer({ choice: 'yes', note: 'typed, then not used' }, { choice: 'yes', note: '' }));
  assert.ok(rules.isSameAnswer({ choice: 'other', note: ' b ' }, { choice: 'other', note: 'b' }));
  assert.ok(!rules.isSameAnswer({ choice: 'other', note: 'b' }, { choice: 'add', note: 'b' }));
  assert.ok(!rules.isSameAnswer({ choice: '', note: '' }, { choice: 'yes', note: '' }));
});

test('an answer belongs to the question that was read', () => {
  const mark = rules.questionMark(decision());
  assert.equal(rules.questionMark(decision({ status: 'Proposed', ticked: true, note: 'x', line: 40, evidence: 'more' })), mark);
  ['topic', 'question', 'proposal'].forEach((name) => assert.notEqual(rules.questionMark(decision({ [name]: 'new' })), mark, name));
  assert.notEqual(rules.questionMark(decision({ more: [{ name: 'Proposed target', value: 'B' }] })), mark);
});

// ------------------------------------------------------------------ sessions of the AI

const NOW = new Date('2026-12-28T10:00:00Z');
const ago = (minutes) => new Date(NOW - minutes * 60000).toISOString();
const session = (state, minutes = 0, more = {}) => ({ id: 1, key: 'ABC-1', state, steps: '1,2,3', lastAt: ago(minutes), last: null, ...more });

test('a session is shown as long as its silence can mean work', () => {
  const cases = [
    ['ask', session('asking', 300)], ['permission', session('permission', 5)], ['stopped', session('failed', 60)],
    ['run', session('running', 14)], [null, session('running', 16)],
    ['run', session('running', 90, { last: { kind: 'run', ok: null } })], [null, session('running', 90, { last: { kind: 'run', ok: true } })],
    [null, session('running', 121, { last: { kind: 'run', ok: null } })], ['run', session('background', 90)],
    [null, session('asking', 13 * 60)], [null, session('idle')], [null, session('ended')], [null, session('stopped')]
  ];
  cases.forEach(([expected, x]) => assert.equal(rules.liveReason(x, NOW), expected, JSON.stringify(x)));
});

test('of several sessions the one that needs the person counts', () => {
  const list = [session('running', 0, { id: 1 }), session('asking', 9, { id: 2 }), session('failed', 1, { id: 3 }), session('asking', 0, { id: 4, key: 'ABC-2' })];
  assert.equal(rules.liveOf(list, 'ABC-1', NOW).id, 2);
  assert.equal(rules.liveOf([session('failed', 1, { id: 3 }), session('running', 5, { id: 5 }), session('running', 2, { id: 6 })], 'ABC-1', NOW).id, 6);
  assert.equal(rules.liveOf(list, 'ABC-3', NOW), null);
  assert.equal(rules.liveOf([session('idle')], 'ABC-1', NOW), null);
});

test('what a session does goes before what the files say', () => {
  const waiting = row({ steps: [D, D, D, 'blocked', P, P], waiting: 1, unsettled: 1 });
  assert.equal(rules.groupOf(waiting, DOING, session('running'), NOW), 'ai');
  assert.equal(rules.reasonOf(waiting, DOING, session('asking'), NOW), 'ask');
  assert.equal(rules.reasonOf(waiting, DOING, session('failed'), NOW), 'stopped');
  assert.equal(rules.reasonOf(waiting, DOING, session('idle'), NOW), 'decide');
  assert.equal(rules.reasonOf(waiting, DOING, null, NOW), 'decide');
  assert.equal(rules.commandOf(waiting, DOING, { ...session('running'), lastAt: new Date().toISOString() }), '', 'no command while the AI works on it');
  const ask = { row: row(), jira: DOING, live: { ...session('asking'), lastAt: new Date().toISOString() } };
  assert.ok(rules.compare(ask, { row: row({ key: 'ABC-2', mineFailed: 1, steps: [D, D, D, D, D, D] }), jira: DOING, live: null }) < 0);
});

test('two issues do not write code in one repository at once', () => {
  const rows = [row(), row({ key: 'ABC-2', sources: ['web', 'edu'] }), row({ key: 'ABC-3', sources: ['web'] })];
  const coding = (key, more) => session('running', 0, { key, steps: '4 approve', ...more });
  assert.deepEqual(rules.busyWith(rows[0], rows, [coding('ABC-2'), coding('ABC-3')], NOW), ['ABC-2']);
  assert.deepEqual(rules.busyWith(rows[0], rows, [coding('ABC-1'), coding('ABC-2', { steps: '1,2,3' }), coding('ABC-2', { state: 'idle' })], NOW), []);
  const checks = (busy) => rules.approvalChecks(row(), { busy }).find((x) => x.id === 'busy');
  assert.equal(checks(null), undefined);
  assert.deepEqual([checks([]).ok, checks(['ABC-2']).ok, checks(['ABC-2']).keys], [true, false, ['ABC-2']]);
});

test('events become turns, the newest first, and looking around is one line', () => {
  let id = 0;
  const event = (kind, text = '', at = 1) => ({ id: ++id, session: at, at: ago(100 - id), kind, text, ok: null, durationMs: null });
  const turns = rules.turnsOf([
    event('read', 'before.md'), event('prompt', '1,2,3'), event('read', 'a'), event('search', 'b'), event('read', 'c'), event('edit', 'd'), event('read', 'e'), event('stop'), event('end'),
    event('prompt', '', 2), event('prompt', '3 confirm'), event('run', 'x'), event('failed', 'rate_limit')
  ]);
  assert.deepEqual(turns.map((x) => [x.session, x.steps, x.asked, x.end?.kind ?? null, x.items.map((y) => y.events.length)]), [
    [1, '3 confirm', true, 'failed', [1]], [2, '', true, null, []], [1, '1,2,3', true, 'stop', [3, 1, 1]], [1, '', false, null, [1]]
  ]);
  assert.deepEqual(rules.turnsOf([]), []);
});

// ------------------------------------------------------------------ runs that were started here

const run = (state, more = {}) => ({ id: 1, key: 'ABC-1', steps: '5', state, reason: null, queuedAt: ago(5), startedAt: ago(4), request: null, report: null, ...more });
const stray = (place) => ({ changes: [{ repo: 'edu', path: 'a.cs', place, change: 'changed' }], denied: [], unread: [] });

test('a run of Toolkit says how an issue stands until the person saw how it ended', () => {
  const reason = (x, seen = false) => { const live = rules.liveOf([], 'ABC-1', NOW, [x], () => seen); return live ? rules.reasonOf(row(), DOING, live, NOW) : null; };
  const cases = [
    ['queued', run('queued')], ['run', run('preparing')], ['run', run('running')], ['run', run('checking')],
    ['ask', run('running', { request: { id: 'q', questions: [{}] } })], ['permission', run('running', { request: { id: 'p', questions: [] } })],
    ['stopped', run('failed')], [null, run('stopped')], [null, run('done')], [null, run('done', { report: stray('scope') })], [null, run('done', { report: stray('other') })],
    ['outside', run('done', { report: stray('outside') })], ['outside', run('stopped', { report: stray('rules') })], ['outside', run('failed', { report: stray('outside') })]
  ];
  cases.forEach(([expected, x]) => assert.equal(reason(x), expected, JSON.stringify(x)));
  assert.equal(reason(run('done', { report: stray('outside') }), true), null, 'seen');
  assert.equal(reason(run('running'), true), 'run', 'a run that goes on is not hidden');
  assert.deepEqual(['queued', 'run', 'outside'].map((x) => rules.groupOf(row(), DOING, rules.liveOf([], 'ABC-1', NOW, [{ queued: run('queued'), run: run('running'), outside: run('done', { report: stray('outside') }) }[x]]), NOW)), ['ai', 'ai', 'you']);
});

test('only the last run of an issue counts, with what its session did last', () => {
  const runs = [run('done', { id: 2 }), run('failed', { id: 1 })];
  assert.equal(rules.liveOf([], 'ABC-1', NOW, runs), null);
  const live = rules.liveOf([session('running', 0, { id: 7, last: { kind: 'read', text: 'a.cs', ok: true } })], 'ABC-1', NOW, [run('running', { id: 3, steps: '3 confirm' })]);
  assert.deepEqual([live.id, live.run.id, live.steps, live.last.text], [7, 3, '3 confirm', 'a.cs']);
  const older = rules.liveOf([session('running', 0, { id: 7, startedAt: ago(30), last: { kind: 'read', text: 'a.cs', ok: true } })], 'ABC-1', NOW, [run('running', { id: 3 })]);
  assert.deepEqual([older.id, older.last], [null, null], 'the session of an earlier run');
  assert.equal(rules.liveOf([session('asking')], 'ABC-1', NOW, runs).run, undefined, 'a session in Claude Code after the run');
});

test('Toolkit runs what the command says', () => {
  const steps = (more) => rules.runSteps(row(more), DOING);
  assert.equal(steps({ steps: [D, P, P, P, P, P] }), '1');
  assert.equal(steps({ steps: [D, D, D, 'blocked', P, P], unsettled: 1 }), '3 confirm');
  assert.equal(steps({}), '4 approve');
  assert.equal(steps({ steps: [D, D, D, 'ready', D, P] }), '5');
  assert.equal(steps({ steps: [D, D, D, 'ready', D, D], minePassed: 3 }), '');
  assert.deepEqual(rules.busyWith(row(), [row(), row({ key: 'ABC-2' })], [], NOW, [run('queued', { key: 'ABC-2', steps: '4 approve' })]), ['ABC-2']);
});

// ------------------------------------------------------------------ the six and the three steps

const flow = (workflow, last) => (steps, more = {}) => row({ workflow, steps: [P, ...steps, ...Array(last - steps.length).fill(P)], ...more });
const six = flow('six', 6);
const three = flow('three', 4);

const lead = (cases) => cases.forEach(([reason, stage, x, order]) => {
  assert.deepEqual([rules.reasonOf(x, DOING), rules.stageAt(x, DOING), rules.runSteps(x, DOING)], [reason, stage, order], JSON.stringify([x.workflow, x.steps]));
  assert.ok(rules.GROUPS.includes(rules.groupOf(x, DOING)));
  assert.equal(rules.shownOf(x, DOING).filter((s) => s.now).length, 1);
});

test('the six steps lead through the same groups and stages', () => {
  lead([
    ['next', 0, six([]), '1'], ['next', 1, six([D]), '2'], ['next', 2, six([D, D]), '3'],
    ['decide', 1, six([D, 'blocked'], { waiting: 1, unsettled: 1 }), '3'], ['confirm', 1, six([D, 'blocked'], { unsettled: 1 }), '3'],
    ['blocked', 0, six(['blocked']), '1'], ['approve', 3, six([D, D, 'ready']), '4 approve'],
    ['error', 3, six([D, D, 'ready', 'blocked'], { lastFailed: true }), ''], ['verify', 4, six([D, D, 'ready', D]), '5'],
    ['error', 4, six([D, D, 'ready', D], { lastFailed: true }), ''], ['mismatch', 4, six([D, D, 'ready', D, 'blocked']), ''],
    ['test', 5, six([D, D, 'ready', D, D]), ''], ['testfail', 5, six([D, D, 'ready', D, D], { mineFailed: 1 }), ''],
    ['prepare', 6, six([D, D, 'ready', D, D], { minePassed: 3 }), '6'], ['handover', 6, six([D, D, 'ready', D, D, D], { minePassed: 3 }), ''],
    ['unread', 1, six([D, 'unknown']), '']
  ]);
  assert.equal(rules.groupOf(six([D, D]), TESTING), 'drift');
  assert.deepEqual(rules.shownOf(six([D, D, 'ready', D, D]), DOING).map((s) => [s.label, s.state]), [['1', 'done'], ['2', 'done'], ['3', 'done'], ['4', 'done'], ['5', 'you'], ['6', 'todo']]);
  assert.equal(rules.shownOf(row(), DOING), null);
});

test('the three steps wait for the results of a script and leave the check to the person', () => {
  lead([
    ['next', 0, three([]), '1'], ['next', 1, three([D]), '2a'], ['result', 1, three([D, 'blocked']), '2a'],
    ['decide', 1, three([D, 'blocked'], { waiting: 1, unsettled: 1 }), '2a'], ['confirm', 1, three([D, 'blocked'], { unsettled: 1 }), '2a'],
    ['approve', 3, three([D, 'ready']), '2b approve'], ['error', 3, three([D, 'ready', 'blocked'], { lastFailed: true }), ''],
    ['test', 5, three([D, 'ready', D]), ''], ['testfail', 5, three([D, 'ready', D], { mineFailed: 1 }), ''],
    // Only data had to be repaired: there is no code.
    ['test', 5, three([D, D, 'skipped']), ''],
    ['prepare', 6, three([D, 'ready', D], { minePassed: 3 }), '3'], ['handover', 6, three([D, 'ready', D, D], { minePassed: 3 }), '']
  ]);
  assert.equal(rules.groupOf(three([D, 'blocked']), DOING), 'you');
});

test('each workflow has a command of its own', () => {
  assert.equal(rules.commandOf(six([D], { sources: ['edu', 'web'] }), DOING), 'Làm theo TASK\\prompts-6-buoc: ABC-1, repo edu,web, bước 2');
  assert.equal(rules.commandOf(three([D, 'ready'], { sources: [] }), DOING), 'Làm theo TASK\\prompts-3-buoc: ABC-1, bước 2b approve');
  assert.equal(rules.commandOf(six([D, D, 'ready', D, D]), DOING), '');
});

test('a repair stays within an approved scope', () => {
  assert.ok(rules.canRepair(six([]), 'mismatch') && rules.canRepair(three([]), 'testfail') && rules.canRepair(six([]), 'test'));
  assert.ok(!rules.canRepair(six([], { locked: false }), 'mismatch') && !rules.canRepair(six([]), 'verify') && !rules.canRepair(row(), 'error'));
});

test('code of every workflow keeps the repository busy', () => {
  const rows = [row(), three([], { key: 'ABC-2' })];
  assert.deepEqual(rules.busyWith(rows[0], rows, [], NOW, [run('running', { key: 'ABC-2', steps: '2b approve' })]), ['ABC-2']);
  assert.deepEqual(rules.busyWith(rows[0], rows, [], NOW, [run('running', { key: 'ABC-2', steps: '2a' })]), []);
});

test('a subtask fits into a day', () => {
  assert.deepEqual([8, 0.5, 8.5, 0, null].map((hours) => rules.isTooLong({ hours })), [false, false, true, true, true]);
});

// ------------------------------------------------------------------ the comparison

const side = (more = {}) => ({ issues: 12, timed: 10, waitHours: 4, workMinutes: 30, cost: 0.5, repeats: 0.5, stray: 2, strayIssues: 1, questions: 7, settled: 70, agreed: 63, coded: 11, verified: 10, tests: 40, testsDone: 20, ...more });

test('a side is called better only when both have been tried enough', () => {
  const better = (a, b, enough = 10) => Object.fromEntries(rules.figuresOf([a, b], enough).map((x) => [x.id, x.better]));
  const other = side({ waitHours: 2, workMinutes: 40, questions: 7, verified: 11, stray: 0, tests: 30, testsDone: 30, cost: null, coded: 11 });
  assert.deepEqual(better(side(), other), { coded: null, wait: 1, work: 0, repeats: null, stray: 1, questions: null, agreed: null, verified: 1, tests: 1, cost: null });
  assert.ok(Object.values(better(side(), side({ waitHours: 1, verified: 9 }))).every((x) => x === null), 'one side is still too small');
  const of = (...sides) => rules.figuresOf(sides, 10).find((x) => x.id === 'wait').better;
  assert.deepEqual([of(side(), side({ waitHours: 3 }), side({ waitHours: 1 })), of(side(), side({ waitHours: 3 }), side({ waitHours: 1, verified: 2 }))], [2, 1], 'the best of those that count');
  const none = rules.figuresOf([side(), side({ issues: 0, timed: 0, waitHours: null, coded: 0, verified: 0, tests: 0, testsDone: 0, stray: 0 })], 0);
  assert.deepEqual(['wait', 'verified', 'stray'].map((id) => none.find((x) => x.id === id).better), [null, null, null], 'nothing measured is not a zero');
});
