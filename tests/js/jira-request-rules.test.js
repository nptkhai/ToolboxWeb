// Rules of the Requests screen. Run: node --test tests/js/jira-request-rules.test.js (Node 18 or newer; nothing to install).
// The workflows below copy the shape of real ones (statuses, categories, steps), with made-up ids.
const test = require('node:test');
const assert = require('node:assert/strict');
const rules = require('../../src/ToolboxWeb.Web/Content/js/jira-request-rules.js');

const workflow = (statuses, steps) => {
  const id = (name) => String(statuses.findIndex(([n]) => n === name) + 1);
  return {
    statuses: statuses.map(([name, category]) => ({ id: id(name), name, category })),
    transitions: steps.map(([from, to]) => ({ from: id(from), to: id(to) }))
  };
};
// "In Progress" is first on purpose: Jira does not list the start first.
const BUG = workflow(
  [['In Progress', 'indeterminate'], ['Open', 'new'], ['Reopened', 'new'], ['Review Code', 'indeterminate'], ['Ready To Test', 'indeterminate'],
    ['In Testing', 'indeterminate'], ['Ready to Release', 'indeterminate'], ['Closed', 'done'], ['Rejected', 'done']],
  [['Open', 'In Progress'], ['Open', 'Rejected'], ['In Progress', 'Review Code'], ['Review Code', 'Ready To Test'], ['Ready To Test', 'In Testing'],
    ['In Testing', 'Ready to Release'], ['In Testing', 'Reopened'], ['In Testing', 'Review Code'], ['Reopened', 'In Progress'], ['Ready to Release', 'Closed'], ['Closed', 'Reopened']]);
const EPIC = workflow([['To Do', 'new'], ['In Progress', 'indeterminate'], ['Done', 'done']], [['To Do', 'In Progress'], ['In Progress', 'Done']]);

const idOf = (flow, name) => flow.statuses.find((s) => s.name === name).id;
const namesOf = (flow, ids) => flow.statuses.filter((s) => ids.has(s.id)).map((s) => s.name);
const move = (at, from, to) => ({ at, from, to, fromId: idOf(BUG, from), toId: idOf(BUG, to) });
const parent = (key, status, more = {}) => {
  const flow = more.flow || BUG;
  return { key, status, statusId: idOf(flow, status), statusCategory: flow.statuses.find((s) => s.name === status).category, issueType: 'Bug', ...more };
};
const CATEGORY = { 'To Do': 'new', 'In Progress': 'indeterminate', Done: 'done', Rejected: 'done' };
const sub = (key, parentKey, status, more = {}) => ({ key, parent: parentKey, status, statusId: 's-' + status, statusCategory: CATEGORY[status], created: '2026-12-01T08:00:00', ...more });
const build = (subtasks, parents, histories) => rules.build({ subtasks, parents, unclaimed: parents.filter((p) => p.unclaimed).map((p) => p.key), today: '2026-12-22' }, (p) => (p.flow === undefined ? BUG : p.flow), histories);
const tabOf = (items, id) => items.find((i) => i.id === id)?.tab;

test('milestone: what comes before Ready To Test, with the start not listed first and loops', () => {
  const m = rules.milestoneOf(BUG);
  assert.deepEqual(namesOf(BUG, m.before), ['In Progress', 'Open', 'Reopened', 'Review Code']);
  assert.deepEqual(namesOf(BUG, m.after), ['Ready To Test', 'In Testing', 'Ready to Release']);
  assert.equal(rules.milestoneOf(EPIC), null);
  assert.equal(rules.milestoneOf(null), null);
});

test('open subtasks follow their status, whatever the parent does', () => {
  const items = build([sub('S-1', 'P-1', 'To Do'), sub('S-2', 'P-1', 'In Progress'), sub('S-3', 'gone', 'To Do')], [parent('P-1', 'Closed')]);
  assert.equal(tabOf(items, 'S-1'), 'accepted');
  assert.equal(tabOf(items, 'S-2'), 'doing');
  assert.equal(tabOf(items, 'S-3'), 'accepted');
});

test('done subtasks: done, pending, rejected; a parent without the milestone counts as done', () => {
  const items = build(
    [sub('S-1', 'P-1', 'Done'), sub('S-2', 'P-2', 'Done'), sub('S-3', 'P-3', 'Done'), sub('S-4', 'P-4', 'Done'), sub('S-5', 'P-1', 'Rejected'), sub('S-6', 'unreadable', 'Done')],
    [parent('P-1', 'Review Code'), parent('P-2', 'Ready To Test'), parent('P-3', 'Closed'), parent('P-4', 'In Progress', { flow: EPIC })]);
  assert.equal(tabOf(items, 'S-1'), 'pending');
  assert.equal(tabOf(items, 'S-2'), 'done');
  assert.equal(tabOf(items, 'S-3'), 'done');
  assert.equal(tabOf(items, 'S-4'), 'done');
  assert.equal(tabOf(items, 'S-5'), null);
  assert.equal(items.find((i) => i.id === 'S-5').rejected, true);
  assert.equal(tabOf(items, 'S-6'), 'done');
});

test('waiting: my open parents before the milestone (or without one) and no subtask of mine', () => {
  const none = { unclaimed: true };
  const items = build([], [
    parent('P-1', 'Open', none), parent('P-2', 'In Progress', { ...none, flow: EPIC }), parent('P-3', 'In Testing', none), parent('P-4', 'Closed', none),
    parent('P-5', 'Open')]);
  assert.deepEqual(items.filter((i) => i.tab === 'waiting').map((i) => i.id), ['parent:P-1', 'parent:P-2']);
  // In testing already: nothing to pick up, so it is listed as missing its subtask.
  assert.equal(tabOf(items, 'parent:P-3'), 'missing');
  assert.equal(items.length, 3);
  assert.ok(items.every((i) => i.virtual));
});

const BACK = [move('2026-12-10T09:00:00', 'Review Code', 'Ready To Test'), move('2026-12-11T09:00:00', 'Ready To Test', 'In Testing'), move('2026-12-12T09:00:00', 'In Testing', 'Reopened'), move('2026-12-13T09:00:00', 'Reopened', 'In Progress')];
const finished = (at) => [{ at, from: 'In Progress', to: 'Done', fromId: 's-In Progress', toId: 's-Done' }];

test('reopened: the parent came back after the subtask was finished', () => {
  const back = rules.reopenOf(BACK, rules.milestoneOf(BUG));
  assert.equal(back.at, '2026-12-12T09:00:00');
  const subtasks = [sub('S-1', 'P-1', 'Done')];
  const parents = [parent('P-1', 'In Progress')];
  assert.equal(tabOf(build(subtasks, parents, new Map()), 'S-1'), 'pending', 'history not read yet');
  assert.equal(tabOf(build(subtasks, parents, new Map([['P-1', BACK]])), 'S-1'), 'pending', 'subtask history not read yet');
  assert.equal(tabOf(build(subtasks, parents, new Map([['P-1', BACK], ['S-1', finished('2026-12-09T17:00:00')]])), 'S-1'), 'reopened');
  assert.equal(tabOf(build(subtasks, parents, new Map([['P-1', BACK], ['S-1', finished('2026-12-14T17:00:00')]])), 'S-1'), 'pending', 'finished after the parent came back');
});

test('reopened: a subtask made for it afterwards clears the red', () => {
  const histories = new Map([['P-1', BACK], ['S-1', finished('2026-12-09T17:00:00')]]);
  const again = sub('S-2', 'P-1', 'To Do', { created: '2026-12-12T15:00:00' });
  const items = build([sub('S-1', 'P-1', 'Done'), again], [parent('P-1', 'In Progress')], histories);
  assert.equal(tabOf(items, 'S-1'), 'pending');
  assert.equal(tabOf(items, 'S-2'), 'accepted');
});

test('reopened: a parent that passed the milestone again is not', () => {
  const m = rules.milestoneOf(BUG);
  assert.equal(rules.reopenOf(BACK.concat(move('2026-12-15T09:00:00', 'Review Code', 'Ready To Test')), m), null);
  assert.equal(rules.reopenOf([move('2026-12-10T09:00:00', 'Open', 'In Progress')], m), null);
  assert.equal(rules.reopenOf([], m), null);
});

test('history is read only where it can change a tab', () => {
  const subtasks = [sub('S-1', 'P-1', 'Done'), sub('S-2', 'P-2', 'Done'), sub('S-3', 'P-3', 'Done'), sub('S-4', 'P-1', 'To Do')];
  const parents = [parent('P-1', 'In Progress'), parent('P-2', 'Ready To Test'), parent('P-3', 'Open')];
  const items = build(subtasks, parents);
  assert.deepEqual(rules.parentsToCheck(items), ['P-1', 'P-3']);
  assert.deepEqual(rules.subtasksToCheck(items, new Map([['P-1', BACK], ['P-3', []]])), ['S-1']);
});

test('no catalog: statuses are told by name and marked as guessed', () => {
  const items = build([sub('S-1', 'P-1', 'Done'), sub('S-2', 'P-2', 'Done'), sub('S-3', 'P-3', 'Done')], [
    { key: 'P-1', status: 'In Developing', statusCategory: 'indeterminate', issueType: 'Story', flow: null },
    { key: 'P-2', status: 'In Testing', statusCategory: 'indeterminate', issueType: 'Story', flow: null },
    { key: 'P-3', status: 'In Progress', statusCategory: 'indeterminate', issueType: 'Epic', flow: null }]);
  assert.deepEqual(items.map((i) => i.tab), ['pending', 'done', 'done']);
  assert.ok(items.every((i) => i.guessed));
  // A status that is not part of the workflow found means the workflow is the wrong one.
  assert.equal(rules.stageOf({ status: 'In Developing', statusId: 'x', statusCategory: 'indeterminate', issueType: 'Story' }, EPIC).guessed, true);
});

test('missing: finished without a subtask of mine, or without an hour logged', () => {
  const open = { unclaimed: true };
  const parents = [parent('P-1', 'Closed'), parent('P-2', 'Rejected'), parent('P-3', 'In Testing', open), parent('P-4', 'Open', open), parent('P-5', 'Closed'), parent('P-6', 'Ready To Test')];
  const subtasks = [
    sub('S-1', 'P-5', 'Done'), sub('S-2', 'P-5', 'Done', { loggedHours: 2 }), sub('S-3', 'P-5', 'To Do'), sub('S-4', 'P-6', 'To Do'), sub('S-5', 'P-5', 'Rejected'),
    sub('S-6', 'P-2', 'To Do'), sub('S-7', 'gone', 'Done')];
  const items = rules.build({ subtasks, parents, unclaimed: ['P-3', 'P-4'], finished: ['P-1', 'P-2', 'unread'], today: '2026-12-22' }, () => BUG);
  const missing = Object.fromEntries(items.filter((i) => rules.inTab(i, 'missing')).map((i) => [i.id, i.missing]));
  assert.deepEqual(missing, { 'S-1': 'log', 'S-3': 'log', 'S-7': 'log', 'parent:P-3': 'subtask', 'parent:P-1': 'subtask' });
  // A row of a parent is nowhere else; a subtask keeps its own tab too.
  assert.equal(items.filter((i) => rules.inTab(i, 'all')).some((i) => i.id === 'parent:P-1'), false);
  assert.equal(tabOf(items, 'S-1'), 'done');
  assert.equal(tabOf(items, 'parent:P-4'), 'waiting');
});

test('counts: All = the six life-cycle tabs + rejected; Today overlaps', () => {
  const items = build([
    sub('S-1', 'P-1', 'To Do', { dueDate: '2026-12-22' }), sub('S-2', 'P-1', 'In Progress', { dueDate: '2026-12-20', daysLate: 2 }),
    sub('S-3', 'P-1', 'In Progress', { dueDate: '2026-12-20', isWaiting: true }), sub('S-4', 'P-1', 'To Do', { dueDate: '2026-12-23' }),
    sub('S-5', 'P-1', 'Done', { dueDate: '2026-12-01' }), sub('S-6', 'P-1', 'Rejected'), sub('S-7', 'P-1', 'To Do')
  ], [parent('P-1', 'Open'), parent('P-2', 'Open', { unclaimed: true, dueDate: '2026-12-21' })]);
  const counts = rules.counts(items);
  assert.equal(counts.all, 8);
  assert.equal(rules.LIFECYCLE.reduce((sum, tab) => sum + counts[tab], 0) + counts.rejected, counts.all);
  assert.equal(counts.today, 3);
  assert.equal(counts.rejected, 1);
});

test('filter and sort: every word must match; rows without a due date come last', () => {
  const items = build([
    sub('S-10', 'P-1', 'To Do', { summary: 'Sửa màn học phí', priority: 'Low' }),
    sub('S-2', 'P-1', 'To Do', { summary: 'Khác', dueDate: '2026-12-25', priority: 'Highest', estimateSeconds: 3600 }),
    sub('S-3', 'P-1', 'To Do', { summary: 'Khác', dueDate: '2026-12-23', priority: 'Low' })], [parent('P-1', 'Open', { summary: 'Cổng thanh toán' })]);
  assert.deepEqual(rules.sort(items, 'due').map((i) => i.id), ['S-3', 'S-2', 'S-10']);
  assert.deepEqual(rules.sort(items, 'priority').map((i) => i.id), ['S-2', 'S-3', 'S-10']);
  assert.deepEqual(items.filter((i) => rules.matches(i, 'học s-10')).map((i) => i.id), ['S-10']);
  assert.equal(items.filter((i) => rules.matches(i, 'cổng THANH')).length, 3);
  assert.deepEqual(items.filter((i) => rules.matches(i, '', new Set(['nodue']))).map((i) => i.id), ['S-10']);
  assert.equal(items.filter((i) => rules.matches(i, '', new Set(['noestimate']))).length, 2);
});

test('range: the shown rows between two rows, in either direction', () => {
  const ids = ['a', 'b', 'c', 'd'];
  assert.deepEqual(rules.range(ids, 'b', 'd'), ['b', 'c', 'd']);
  assert.deepEqual(rules.range(ids, 'c', 'a'), ['a', 'b', 'c']);
  assert.deepEqual(rules.range(ids, 'hidden', 'c'), ['c']);
});

const route = (...names) => ({ to: { name: names[names.length - 1], category: CATEGORY[names[names.length - 1]] || 'indeterminate' }, steps: names.map((status) => ({ status })) });
const SUBTASK_ROUTES = {
  'To Do': [route('In Progress'), route('In Progress', 'Done'), route('Rejected')],
  'In Progress': [route('To Do'), route('Done'), route('Rejected')],
  Done: []
};

test('several at once: each issue keeps its own steps; the others are named with the reason', () => {
  const issues = [sub('S-1', 'P-1', 'To Do'), sub('S-2', 'P-1', 'In Progress'), sub('S-3', 'P-1', 'Done')];
  const choices = rules.moveChoices(issues, (issue) => SUBTASK_ROUTES[issue.status]);
  assert.deepEqual(choices.map((c) => c.name), ['To Do', 'In Progress', 'Done', 'Rejected']);
  const done = choices.find((c) => c.name === 'Done');
  assert.deepEqual(done.rows.map((r) => [r.issue.key, r.route.steps.length]), [['S-1', 2], ['S-2', 1]]);
  assert.deepEqual(done.skipped.map((s) => [s.issue.key, s.reason]), [['S-3', 'there']]);
  assert.deepEqual(choices.find((c) => c.name === 'In Progress').skipped.map((s) => [s.issue.key, s.reason]), [['S-2', 'there'], ['S-3', 'noroute']]);
  assert.deepEqual(rules.moveChoices([issues[2]], () => []), []);
  assert.equal(rules.moveChoices(issues, (issue) => (issue.key === 'S-2' ? null : SUBTASK_ROUTES[issue.status])), null);
});

test('moving the parent on: what to warn about', () => {
  const [item] = build([sub('S-1', 'P-1', 'Done', { assigneeName: 'me' })], [parent('P-1', 'In Progress', { assigneeName: 'other' })]);
  const long = [route('Review Code'), route('Review Code', 'Ready To Test')];
  const all = { mine: [item.issue], others: 2, othersDone: 1 };
  const push = rules.parentPush(item, long, all);
  assert.deepEqual([push.review, push.foreign, push.done, push.total, push.ready], [true, true, 2, 3, false]);
  assert.equal(rules.parentPush(item, long, { ...all, othersDone: 2 }).ready, true);
  assert.equal(rules.parentPush(item, [route('Ready To Test')], all).review, false);
  assert.deepEqual([rules.parentPush(item, long, null).total, rules.parentPush(item, long, null).ready], [null, false]);
  assert.equal(rules.parentPush(item, [route('Review Code')], all), null);
});

test('a new subtask: why, and the title it starts with', () => {
  const [item] = build([sub('S-1', 'P-1', 'In Progress')], [parent('P-1', 'In Progress')]);
  assert.equal(rules.subtaskKind(item), 'add');
  assert.equal(rules.subtaskKind({ ...item, tab: 'reopened' }), 'redo');
  assert.equal(rules.subtaskKind({ ...item, virtual: true }), 'accept');

  const same = [{ key: 'S-1', summary: 'Sửa  LỖI điểm' }];
  assert.equal(rules.titleFor('accept', 'Sửa lỗi điểm', same, '[Xử lý lại]', 255), 'Sửa lỗi điểm');
  assert.equal(rules.titleFor('add', 'Sửa lỗi điểm', same, '[Xử lý lại]', 255), '');
  assert.equal(rules.titleFor('add', 'Sửa lỗi điểm', [], '[Xử lý lại]', 255), 'Sửa lỗi điểm');
  assert.equal(rules.titleFor('redo', 'Sửa lỗi điểm', same, '[Xử lý lại]', 255), '[Xử lý lại] Sửa lỗi điểm');
  assert.equal(rules.titleFor('redo', 'Sửa lỗi điểm', [{ summary: '[Xử lý lại] Sửa lỗi điểm' }], '[Xử lý lại]', 255), '[Xử lý lại 2] Sửa lỗi điểm');
  assert.equal(rules.titleFor('redo', 'x'.repeat(255), [], '[Xử lý lại]', 255).length, 255);
});

test('titles: one per line, blanks dropped, repeats and long ones named', () => {
  assert.deepEqual(rules.titlesOf('  Một  việc \r\n\n Hai\nmột việc', 5), { titles: ['Một việc', 'Hai', 'một việc'], twice: ['một việc'], long: ['Một việc', 'một việc'] });
  assert.deepEqual(rules.titlesOf(' \n ', 5).titles, []);
});

test('estimates are written as Jira takes them; anything unclear is refused', () => {
  const cases = { '': '', ' 4H ': '4h', '2h30m': '2h 30m', '1,5h': '1h 30m', '0.5h': '30m', '30m 1d': '1d 30m', '1w2d': '1w 2d', 90: null, '4': null, '0h': null, '0.5d': null, '2h 2h': null, '4 giờ': null, '-1h': null, '1h x': null };
  Object.entries(cases).forEach(([typed, wanted]) => assert.equal(rules.estimateOf(typed), wanted, typed));
});

test('starting the parent: only one that was not started, never backwards', () => {
  const routes = [route('Ready to Develop'), route('Ready to Develop', 'In Developing'), route('In Progress')];
  assert.equal(rules.parentStart({ status: 'In Analysis', statusCategory: 'indeterminate' }, routes), routes[1]);
  assert.equal(rules.parentStart({ status: 'Open', statusCategory: 'new' }, [routes[2]]), routes[2]);
  assert.equal(rules.parentStart({ status: 'Review Code', statusCategory: 'indeterminate' }, routes), null);
  assert.equal(rules.parentStart({ status: 'Open', statusCategory: 'new' }, [routes[0]]), null);
  assert.equal(rules.parentStart({ status: 'Open', statusCategory: 'new' }, null), null);
});

test('time spent: units are needed, a day is Jira\'s hours per day', () => {
  const cases = { '': 0, '2h': 7200, '1,5h': 5400, '1h30m': 5400, '90m': 5400, '1d': 28800, '1d 1h': 32400, '2': null, 'abc': null, '0h': null, '1w': null, '4d': null, '25h': null };
  Object.entries(cases).forEach(([value, seconds]) => assert.equal(rules.secondsOf(value, 8), seconds, value));
  assert.equal(rules.secondsOf('1d', 7.5), 27000);
  assert.equal(rules.writtenTime(9000), '2h 30m');
  assert.equal(rules.writtenTime(1800), '30m');
});

test('a new log starts with the estimate, or what is left of it', () => {
  const at = (estimate, spent, remaining) => rules.suggestedTime({ estimateSeconds: estimate * 3600, spentSeconds: spent * 3600, remainingSeconds: remaining * 3600 });
  assert.equal(at(2.5, 0, 2.5), '2h 30m');
  // Nothing logged: the estimate, whatever was made of the remaining one.
  assert.equal(at(4, 0, 0), '4h');
  assert.equal(at(4, 1, 3), '3h');
  assert.equal(at(4, 4, 0), '');
  assert.equal(at(0, 0, 0), '');
  // More than a day cannot be one log.
  assert.equal(at(24, 0, 24), '24h');
  assert.equal(at(40, 0, 40), '');
});

test('a start is read as people type it', () => {
  const cases = { '8:30': 510, '08h30': 510, '8h': 480, '0830': 510, '13:05': 785, '24:00': null, '8:75': null, '8': 480, '16': 960, '24': null, '': null };
  Object.entries(cases).forEach(([value, minute]) => assert.equal(rules.minuteOf(value), minute, value));
  assert.equal(rules.clockOf(510), '08:30');
});

test('new logs follow each other, skip lunch and what is already logged', () => {
  const row = (hours, start = null) => ({ seconds: hours * 3600, start });
  const at = (rows, existing = [], overtime = false) => rules.placeLogs(rows, existing, overtime).map((m) => (m === null ? null : rules.clockOf(m)));
  assert.deepEqual(at([row(2), row(3), row(3)]), ['08:00', '10:00', '14:30']);
  assert.deepEqual(at([row(4), row(4)]), ['08:00', '13:30']);
  // The afternoon is logged: the morning is free.
  assert.deepEqual(at([row(4)], [{ start: 810, seconds: 14400 }]), ['08:00']);
  // The gap is too short for the first one, not for the second.
  assert.deepEqual(at([row(2), row(1)], [{ start: 540, seconds: 3600 }]), ['10:00', '08:00']);
  // A start somebody typed stays, the others go around it.
  assert.deepEqual(at([row(2), row(1, 480)]), ['09:00', '08:00']);
  assert.deepEqual(at([row(0), row(1)]), [null, '08:00']);
  assert.deepEqual(at([row(2), row(1)], [], true), ['17:30', '19:30']);
  assert.deepEqual(at([row(6), row(1), row(1)], [], true), ['17:30', '23:30', null]);
});

test('logs that share time are told with what they meet and the next free start', () => {
  const told = (rows, existing = [], overtime = false) => rules.clashes(rows, existing, overtime)
    .map((x) => [x.index, x.hits.map((y) => y.log?.key ?? y.index), x.free === null ? null : rules.clockOf(x.free)]);
  // Half an hour at 16:00 meets the log of 15:30–16:30, not the one of the morning.
  const existing = [{ key: 'ABC-1', start: 630, seconds: 5400 }, { key: 'ABC-2', start: 930, seconds: 3600 }];
  assert.deepEqual(told([{ seconds: 1800, start: 960 }], existing), [[0, ['ABC-2'], '16:30']]);
  // One that ends when the next begins shares nothing.
  assert.deepEqual(told([{ seconds: 1800, start: 900 }, { seconds: 1800, start: 990 }], existing), []);
  // Two new ones: told once, by the later row, and the lunch break is no free time.
  assert.deepEqual(told([{ seconds: 7200, start: 600 }, { seconds: 3600, start: 660 }, { seconds: 0, start: 660 }]), [[1, [0], '13:30']]);
  // A row that was only placed gives way: its time counts as free.
  assert.deepEqual(told([{ seconds: 1800, start: 990, placed: true }, { seconds: 1800, start: 960 }], existing), [[1, ['ABC-2'], '16:30']]);
  assert.deepEqual(told([{ seconds: 3600, start: null }], existing), []);
  assert.deepEqual(told([{ seconds: 3600, start: 1380 }, { seconds: 3600, start: 1380 }], [], true), [[1, [0], null]]);
});

test('the list of starts: the working day by half hours, nearly all day for overtime', () => {
  const day = rules.startTimes(false).map(rules.clockOf);
  assert.deepEqual([day[0], day[7], day[8], day[day.length - 1], day.length], ['08:00', '11:30', '13:30', '17:00', 16]);
  const over = rules.startTimes(true).map(rules.clockOf);
  assert.deepEqual([over[0], over[over.length - 1]], ['06:00', '23:30']);
});

test('the parent follows the day of the log, and never leaves open work behind', () => {
  const at = (current, logged, open = [], moved = true) => rules.parentDueAfter({ current, logged, open, moved });
  // Planned for the 23rd, done on the 24th.
  assert.equal(at('2026-12-23', ['2026-12-24']), '2026-12-24');
  assert.equal(at(null, ['2026-12-24'], [], false), '2026-12-24');
  assert.equal(at('2026-12-24', ['2026-12-24']), null);
  // Another subtask is due later: that day, not the one of the log.
  assert.equal(at('2026-12-23', ['2026-12-24'], ['2026-12-28', null]), '2026-12-28');
  // Earlier only when nothing is left and a date did change.
  assert.equal(at('2026-12-30', ['2026-12-24']), '2026-12-24');
  assert.equal(at('2026-12-30', ['2026-12-24'], [null]), null);
  assert.equal(at('2026-12-30', ['2026-12-24'], [], false), null);
  assert.equal(at('2026-12-23', []), null);
});

test('only finishing asks for hours', () => {
  assert.equal(rules.asksForLog({ name: 'Done', category: 'done' }), true);
  assert.equal(rules.asksForLog({ name: 'Rejected', category: 'done' }), false);
  assert.equal(rules.asksForLog({ name: 'In Progress', category: 'indeterminate' }), false);
});

test('the hours that are missing are shared by estimate, in quarters of an hour', () => {
  const h = (list) => list.map((x) => x / 3600);
  const share = (total, weights) => h(rules.shareTime(total * 3600, weights));
  assert.deepEqual(share(5, [3, 2]), [3, 2]);
  assert.deepEqual(share(8, [1, 1, 1]), [2.75, 2.75, 2.5]);
  // No estimate counts as an average one.
  assert.deepEqual(share(4, [0, 0]), [2, 2]);
  assert.deepEqual(share(6, [4, 0, 2]), [2.75, 2, 1.25]);
  // A small one still gets a quarter, and fewer quarters than rows leave some empty.
  assert.deepEqual(share(8, [100, 1]), [7.75, 0.25]);
  assert.deepEqual(share(0.5, [1, 3, 2]), [0, 0.25, 0.25]);
  // What is not a whole quarter is not lost.
  assert.equal(rules.shareTime(4000, [1, 1]).reduce((a, b) => a + b), 4000);
});

test('time in progress counts working hours only, without what is logged', () => {
  const move = (at, to) => ({ at, to });
  const active = (m) => m.to === 'In Progress';
  const worked = (moves, date, minute, existing = []) => { const x = rules.workedTime(moves, active, { date, minute }, existing); return [x.total / 3600, x.onDay / 3600]; };
  assert.deepEqual(worked([move('2026-12-22T08:00:00', 'In Progress')], '2026-12-22', 660), [3, 3]);
  // Lunch does not count, nor does the evening.
  assert.deepEqual(worked([move('2026-12-22T11:00:00', 'In Progress')], '2026-12-22', 870), [2, 2]);
  assert.deepEqual(worked([move('2026-12-22T17:00:00', 'In Progress')], '2026-12-22', 1200), [0.5, 0.5]);
  // Friday 15:30 to Monday 10:00, over a weekend.
  assert.deepEqual(worked([move('2026-12-18T15:30:12.345', 'In Progress')], '2026-12-21', 600), [4, 2]);
  // Waiting is not work.
  assert.deepEqual(worked([move('2026-12-22T08:00:00', 'In Progress'), move('2026-12-22T09:00:00', 'Pending'), move('2026-12-22T10:00:00', 'In Progress')], '2026-12-22', 660), [2, 2]);
  assert.deepEqual(worked([move('2026-12-22T08:00:00', 'In Progress')], '2026-12-22', 660, [{ start: 480, seconds: 5400 }]), [3, 1.5]);
  assert.deepEqual(worked([move('2026-12-22T14:00:00', 'In Progress')], '2026-12-21', 1440), [0, 0]);
  assert.deepEqual(worked([], '2026-12-22', 660), [0, 0]);
});

test('hiding what is finished keeps rows that still need something', () => {
  const settled = [{ tab: 'done' }, { tab: null, rejected: true }];
  const open = ['waiting', 'accepted', 'doing', 'pending', 'reopened'].map((tab) => ({ tab, rejected: false }));
  assert.ok(settled.every(rules.isSettled));
  assert.ok(!open.some(rules.isSettled));
});
