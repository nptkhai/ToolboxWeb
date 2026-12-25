// Rules of the Task management screen. Run: node --test tests/js/jira-today-rules.test.js
const test = require('node:test');
const assert = require('node:assert/strict');
const requests = require('../../src/ToolboxWeb.Web/Content/js/jira-request-rules.js');
const schedule = require('../../src/ToolboxWeb.Web/Content/js/jira-schedule-rules.js');
const api = require('../../src/ToolboxWeb.Web/Content/js/jira-today-rules.js');
const rules = api.create(requests, schedule);

const TODAY = '2026-12-23';   // a Wednesday
const settings = schedule.normalise({ off: [] }, TODAY);
const issue = (key, over) => Object.assign({
    key, summary: 'Work ' + key, project: key.split('-')[0], status: 'To Do', statusId: '1', statusCategory: 'new', isWaiting: false, subtask: true, priority: 'Medium',
    dueDate: null, daysLate: 0, estimateSeconds: 14400, estimateHours: 4, spentSeconds: 0, loggedHours: 0, parent: 'P-1', created: '2026-12-01T08:00:00'
}, over);
const parent = (key, over) => issue(key, Object.assign({ subtask: false, parent: '', status: 'In Developing', statusCategory: 'indeterminate', issueType: 'Story', estimateHours: null, estimateSeconds: null }, over));
const doing = { status: 'In Progress', statusCategory: 'indeterminate' };
const done = { status: 'Done', statusCategory: 'done' };

function screen(subtasks, over) {
    const o = Object.assign({ parents: [parent('P-1')], unclaimed: [], finished: [], past: null, today: TODAY }, over);
    const data = rules.onDay({ subtasks, parents: o.parents, unclaimed: o.unclaimed, finished: o.finished, today: '2026-12-22' }, o.today);
    const context = { settings, today: o.today, past: o.past && schedule.pastOf(o.past) };
    const items = requests.build(data, () => null, new Map());
    return { data, items, context, tasks: items.map((item) => rules.taskOf(item, context)) };
}
const ids = (list) => list.map((task) => task.id);

test('days late follow today, not the day of the sync', () => {
    const work = [issue('A-1', { dueDate: '2026-12-22' }), issue('A-2', { dueDate: '2026-12-22', isWaiting: true, statusCategory: 'indeterminate' }), issue('A-3', Object.assign({ dueDate: '2026-12-20', daysLate: 9 }, done))];
    assert.deepEqual(screen(work).data.subtasks.map((x) => x.daysLate), [1, 0, 0]);
    assert.deepEqual(screen(work, { today: '2026-12-25' }).data.subtasks.map((x) => x.daysLate), [3, 0, 0]);
});

test('every task stands in one group only', () => {
    const { tasks } = screen([
        issue('A-1', Object.assign({ dueDate: '2026-12-21' }, doing)), issue('A-2', { dueDate: '2026-12-21' }), issue('A-3', { dueDate: TODAY }),
        issue('A-4', { dueDate: '2026-12-30' }), issue('A-5', Object.assign({ dueDate: TODAY }, done)), issue('A-6', Object.assign({}, doing)),
        issue('A-7', Object.assign({ dueDate: TODAY }, doing, { isWaiting: true })), issue('A-8')
    ], { parents: [parent('P-1'), parent('P-2', { dueDate: '2026-12-22' })], unclaimed: ['P-2'] });
    const groups = rules.focus(tasks, TODAY);
    assert.deepEqual([ids(groups.doing), ids(groups.late), ids(groups.today), ids(groups.waiting)], [['A-1', 'A-6'], ['A-2', 'parent:P-2'], ['A-3'], ['A-7']]);
});

test('late first by date, then by priority', () => {
    const { tasks } = screen([issue('A-1', { dueDate: '2026-12-22', priority: 'Low' }), issue('A-10', { dueDate: '2026-12-22', priority: 'Highest' }), issue('A-2', { dueDate: '2026-12-18' })]);
    assert.deepEqual(ids(rules.focus(tasks, TODAY).late), ['A-2', 'A-10', 'A-1']);
});

test('the numbers are those of Requests', () => {
    const { tasks, items, context } = screen([
        issue('A-1', Object.assign({ dueDate: '2026-12-21' }, doing)), issue('A-2', { dueDate: '2026-12-16' }), issue('A-3', { dueDate: TODAY, loggedHours: 1 }), issue('A-4', Object.assign({ dueDate: '2026-12-01' }, done))
    ], { parents: [parent('P-1'), parent('P-2'), parent('P-3', { dueDate: '2026-12-20' })], unclaimed: ['P-2', 'P-3'], past: { from: '2026-11-30', logs: [{ date: TODAY, key: 'A-1', seconds: 9000 }], daysBack: { A: 1 } } });
    const numbers = rules.numbers(tasks, context);
    assert.deepEqual(numbers, { logged: 2.5, target: 8, late: 3, lateDoing: 1, lateMost: 7, today: 1, todayHours: 3, waiting: 2, open: 3 });
    const listed = items.filter((x) => !requests.isSettled(x) && requests.inTab(x, 'all'));
    assert.equal(numbers.late, listed.filter(requests.CHIPS.overdue).length);
    assert.equal(numbers.waiting, items.filter((x) => requests.inTab(x, 'waiting')).length);
});

test('no goal on a day off, and no number while the logs are missing', () => {
    const saturday = screen([], { today: '2026-12-26' });
    assert.deepEqual([rules.numbers([], saturday.context).target, rules.numbers([], saturday.context).logged], [0, null]);
});

test('what asks for something, and nothing that counts zero', () => {
    const past = { from: '2026-11-30', logs: [{ date: '2026-12-22', key: 'A-1', seconds: 7200 }, { date: TODAY, key: 'A-1', seconds: 28800 }], daysBack: { A: 1 } };
    const { tasks, items, context } = screen([
        issue('A-1', Object.assign({}, doing, { loggedHours: 2 })), issue('A-2', { dueDate: '2026-12-30', estimateHours: 0, estimateSeconds: 0 }),
        issue('A-3', Object.assign({ loggedHours: 0 }, done)), issue('A-4', Object.assign({ loggedHours: 4, spentSeconds: 14400 }, done))
    ], { past });
    const found = rules.attention(tasks, context, (item) => item.id === 'A-1' || item.id === 'A-4');
    const counts = Object.fromEntries(found.map((x) => [x.id, x.count]));
    assert.equal(counts.hours, 1);
    assert.equal(found.find((x) => x.id === 'hours').reminders[0].date, '2026-12-22');
    assert.deepEqual([counts.nolog, counts.noestimate, counts.nodue], [1, 1, 1]);
    assert.equal(counts.pending, items.filter((x) => x.tab === 'pending').length);
    assert.ok(!('reopened' in counts) && !('nosubtask' in counts));
    assert.ok(ids(found.find((x) => x.id === 'comments').items).includes('A-1'));
});

test('the week: logs for past days, logs and due work today, due work after', () => {
    const past = { from: '2026-11-30', logs: [{ date: '2026-12-21', key: 'A-9', seconds: 28800 }, { date: '2026-12-22', key: 'A-9', seconds: 14400 }, { date: TODAY, key: 'A-9', seconds: 7200 }], daysBack: { A: 1 } };
    const { tasks, context } = screen([issue('A-1', { dueDate: '2026-12-22' }), issue('A-2', { dueDate: TODAY }), issue('A-3', { dueDate: '2026-12-24', estimateHours: 10 })], { past });
    const days = rules.week(tasks, context);
    assert.deepEqual(days.map((d) => [d.date.slice(8), d.logged, d.planned, d.state]), [['21', 8, 0, 'full'], ['22', 4, 0, 'free'], ['23', 2, 4, 'free'], ['24', 0, 10, 'over'], ['25', 0, 0, 'free']]);
    assert.deepEqual(days.filter((d) => d.isToday).map((d) => d.date), [TODAY]);
    // A Saturday that holds work shows too.
    const weekend = screen([issue('A-1', { dueDate: '2026-12-26' })]);
    assert.equal(rules.week(weekend.tasks, weekend.context).pop().date, '2026-12-26');
});

test('parents I still have work under', () => {
    const { tasks } = screen([issue('A-1', { loggedHours: 1 }), issue('A-2', { estimateHours: 0 }), issue('A-3', { parent: 'P-2' }), issue('A-4', Object.assign({ parent: 'P-3' }, done)), issue('A-5', { parent: 'P-4' })],
        { parents: [parent('P-1', { dueDate: '2026-12-30' }), parent('P-2', { dueDate: '2026-12-24' }), parent('P-3'), parent('P-4', done)] });
    assert.deepEqual(rules.parents(tasks).map((x) => [x.parent.key, x.open, x.need, x.unestimated]), [['P-2', 1, 4, 0], ['P-1', 2, 3, 1]]);
});

test('a kept sync is only read for its own Jira and form', () => {
    const kept = api.kept('https://jira.a', 5, { data: { subtasks: [], parents: [] } });
    assert.equal(api.readKept(kept, 'https://jira.a'), kept);
    assert.equal(api.readKept(kept, 'https://jira.b'), null);
    assert.equal(api.readKept(Object.assign({}, kept, { v: 0 }), 'https://jira.a'), null);
    assert.equal(api.readKept(null, 'https://jira.a'), null);
    assert.equal(api.readKept({ v: 1, base: 'https://jira.a', syncedAt: 5, data: {} }, 'https://jira.a'), null);
});

test('after a write the rows are those of Jira', () => {
    const data = { subtasks: [issue('A-1'), issue('A-2')], parents: [parent('P-1', { subtaskCount: 3 })], today: TODAY };
    const moved = api.merge(data, [Object.assign(issue('A-1'), done, { created: undefined }), parent('P-1', { status: 'Ready To Test' })]);
    assert.deepEqual([moved.subtasks[0].status, moved.subtasks[0].created, moved.subtasks[1].status, moved.parents[0].status, moved.parents[0].subtaskCount], ['Done', '2026-12-01T08:00:00', 'To Do', 'Ready To Test', 3]);
    const logged = api.withTimes(data, new Map([['A-2', { spentSeconds: 5400 }]]));
    assert.deepEqual(logged.subtasks.map((x) => x.loggedHours), [0, 1.5]);
    assert.equal(data.subtasks[1].loggedHours, 0);
});
