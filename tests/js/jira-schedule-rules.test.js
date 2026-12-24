// Rules of the Schedule screen. Run: node --test tests/js/jira-schedule-rules.test.js
const test = require('node:test');
const assert = require('node:assert/strict');
const rules = require('../../src/ToolboxWeb.Web/Content/js/jira-schedule-rules.js');

const TODAY = '2026-12-23';   // a Wednesday
const settings = (over) => Object.assign(rules.normalise({ off: ['2027-01-01'] }, TODAY), over);
let sequence = 0;
const task = (over) => {
    const need = over.need ?? 2;
    const id = over.id || 'T-' + (++sequence);
    return Object.assign({
        id, key: id, project: 'T', date: null, need, load: need, estimated: true, open: true, doing: false, todo: true, waiting: false, locked: false, virtual: false,
        priority: 'Medium', parentKey: 'P-1', parentDue: null, parentCreated: '2026-12-20T08:00:00', parentStage: 'before'
    }, over);
};
const auto = (tasks, over) => rules.autoPlan(tasks, Object.assign({ settings: settings(), today: TODAY, minute: 480, order: rules.normaliseOrder(), start: TODAY, weeks: 1 }, over));
const compact = (tasks, over) => rules.compactPlan(tasks, Object.assign({ settings: settings(), today: TODAY, minute: 480, mode: 'all', withLate: true }, over));
const plain = (moves) => Object.fromEntries(moves);

test('days, weeks and holidays', () => {
    assert.equal(rules.weekday(TODAY), 3);
    assert.equal(rules.monday('2026-12-27'), '2026-12-21');
    assert.equal(rules.weekNumber(TODAY), 52);
    assert.equal(rules.weekNumber('2027-01-01'), 53);
    assert.equal(rules.weekNumber('2027-01-04'), 1);
    assert.equal(rules.addDays('2026-12-31', 1), '2027-01-01');
    assert.equal(rules.isDate('2026-02-30'), false);
    assert.equal(rules.isWorkday('2027-01-01', settings()), false);
    assert.equal(rules.isWorkday('2026-12-26', settings()), false);
    assert.deepEqual(rules.columns('2026-12-21', settings(), new Set(['2026-12-27'])), ['2026-12-21', '2026-12-22', '2026-12-23', '2026-12-24', '2026-12-25', '2026-12-27']);
});

test('settings are completed and repaired', () => {
    const fresh = rules.normalise(null, TODAY);
    assert.equal(rules.hoursPerDay(fresh), 8);
    assert.ok(fresh.off.includes('2027-01-01'));
    const odd = rules.normalise({ morning: [600, 500], afternoon: [700, 900], days: [9], off: ['x', '2026-12-24', '2026-12-24'], weekHours: -1, weeks: 9, estimate: 0 }, TODAY);
    assert.deepEqual([odd.morning, odd.afternoon], [[480, 720], [720, 900]]);
    assert.deepEqual([odd.days, odd.off, odd.weekHours, odd.weeks, odd.estimate], [[1, 2, 3, 4, 5], ['2026-12-24'], 40, 1, 2]);
    assert.equal(rules.hoursPerDay(rules.normalise({ morning: [480, 480], afternoon: [810, 810] }, TODAY)), 8);
});

test('working hours left in the day skip the lunch break', () => {
    const s = settings();
    assert.deepEqual([0, 600, 750, 960, 1200].map((m) => rules.hoursAfter(m, s)), [8, 6, 4, 1.5, 0]);
});

test('how full a day is', () => {
    assert.deepEqual(rules.dayState(10, 8), { state: 'over', diff: 2 });
    assert.deepEqual(rules.dayState(8, 8), { state: 'full', diff: 0 });
    assert.deepEqual(rules.dayState(0.1 + 0.2, 8), { state: 'free', diff: -7.7 });
    assert.deepEqual(rules.dayState(0, 0), { state: 'off', diff: 0 });
    assert.equal(rules.dayState(1, 0).state, 'over');
});

test('late: the subtask not started, or its parent before testing', () => {
    assert.deepEqual(rules.lateKinds(task({ date: '2026-12-21' }), TODAY, 14), ['subtask']);
    assert.deepEqual(rules.lateKinds(task({ date: '2026-12-21', todo: false, doing: true }), TODAY, 14), []);
    assert.deepEqual(rules.lateKinds(task({ parentDue: '2026-12-22' }), TODAY, 14), ['issue']);
    assert.deepEqual(rules.lateKinds(task({ parentCreated: '2026-12-08T10:00:00' }), TODAY, 14), ['issue']);
    assert.deepEqual(rules.lateKinds(task({ parentCreated: '2026-12-09T10:00:00' }), TODAY, 14), []);
    assert.deepEqual(rules.lateKinds(task({ parentDue: '2026-12-01', parentStage: 'after' }), TODAY, 14), []);
});

test('priority groups: own order, on and off, codes in the order they were picked', () => {
    const list = [task({ id: 'A-1', project: 'A' }), task({ id: 'B-1', project: 'B', date: '2026-12-01' }), task({ id: 'C-1', project: 'C', priority: 'Highest' }), task({ id: 'A-2', project: 'A' })];
    const order = (groups) => rules.prioritise(list, rules.normaliseOrder(groups), TODAY, 14).map((x) => x.task.id);
    assert.deepEqual(order([]), ['B-1', 'C-1', 'A-1', 'A-2']);
    assert.deepEqual(order([{ id: 'codes', keys: ['A-2', 'C-1'] }]), ['A-2', 'C-1', 'B-1', 'A-1']);
    assert.deepEqual(order([{ id: 'projects', keys: ['A'] }]), ['A-1', 'A-2', 'B-1', 'C-1']);
    assert.deepEqual(order([{ id: 'late' }, { id: 'projects', keys: ['A'] }]), ['B-1', 'A-1', 'A-2', 'C-1']);
    assert.deepEqual(order([{ id: 'late', on: false }]), ['C-1', 'B-1', 'A-1', 'A-2']);
    assert.deepEqual(rules.normaliseOrder([{ id: 'late' }, { id: 'rest' }, { id: 'x' }]).map((x) => x.id), ['late', 'codes', 'projects', 'rest']);
});

test('within a group started work first, then the parent due, the priority, the old date and the key', () => {
    const list = [task({ id: 'T-10' }), task({ id: 'T-9' }), task({ id: 'H', priority: 'High' }), task({ id: 'P', parentDue: '2026-12-30' }), task({ id: 'D', doing: true, todo: false })];
    assert.deepEqual(rules.prioritise(list, rules.normaliseOrder(), TODAY, 14).map((x) => x.task.id), ['D', 'P', 'H', 'T-9', 'T-10']);
});

test('auto: fills days up to the limit and goes on with the next working day', () => {
    const list = [5, 4, 3, 8].map((need, i) => task({ id: 'T-' + (i + 1), need }));
    assert.deepEqual(plain(auto(list).moves), { 'T-1': '2026-12-23', 'T-2': '2026-12-24', 'T-3': '2026-12-23', 'T-4': '2026-12-25' });
});

test('auto: today has only the hours that are left; finished work does not take them twice', () => {
    const list = [task({ id: 'big', need: 3, priority: 'High' }), task({ id: 'small', need: 1.5 })];
    assert.deepEqual(plain(auto(list, { minute: 960 }).moves), { big: '2026-12-24', small: '2026-12-23' });
    const done = task({ id: 'done', date: TODAY, open: false, load: 6, need: 0, todo: false });
    assert.equal(auto([done, list[1]], { minute: 960 }).moves.get('small'), '2026-12-23');
});

test('auto: what finds no room is told, never dropped', () => {
    const list = Array.from({ length: 4 }, (_, i) => task({ id: 'T-' + (i + 1), need: 8 }));
    const plan = auto(list);
    assert.equal(plan.moves.size, 3);
    assert.deepEqual(plan.left, [{ id: 'T-4', reason: 'full' }]);
    assert.equal(auto(list, { weeks: 2 }).moves.get('T-4'), '2026-12-28');
});

test('auto: days off are skipped, the week budget holds', () => {
    const list = Array.from({ length: 8 }, (_, i) => task({ id: 'T-' + (i + 1), need: 8 }));
    const plan = auto(list, { weeks: 2 });
    assert.equal(plan.moves.size, 7);
    assert.ok(!Array.from(plan.moves.values()).includes('2027-01-01'));
    assert.equal(auto(list, { weekHours: 10 }).moves.size, 1);
});

test('auto: locked and kept tasks stay and use their room; waiting and unestimated ones are told', () => {
    const list = [
        task({ id: 'lock', need: 8, date: '2026-12-23', locked: true }), task({ id: 'kept', need: 8, date: '2026-12-24' }), task({ id: 'new', need: 4 }),
        task({ id: 'wait', waiting: true }), task({ id: 'bare', estimated: false, need: 0 }), task({ id: 'parent', virtual: true, estimated: false, need: 0 })
    ];
    const plan = auto(list, { keepDated: true });
    assert.deepEqual(plain(plan.moves), { new: '2026-12-25' });
    assert.deepEqual(plan.left.map((x) => x.id + ':' + x.reason), ['wait:waiting', 'bare:noestimate', 'parent:nosubtask']);
});

test('auto: work longer than a day gets a day of its own', () => {
    const plan = auto([task({ id: 'long', need: 12, priority: 'High' }), task({ id: 'x', need: 1 })]);
    assert.deepEqual(plain(plan.moves), { long: '2026-12-23', x: '2026-12-24' });
    assert.deepEqual(plan.big, ['long']);
});

test('auto: a later start leaves the days before it alone', () => {
    const plan = auto([task({ id: 'a', date: TODAY }), task({ id: 'b' })], { start: '2026-12-28' });
    assert.deepEqual(plain(plan.moves), { b: '2026-12-28' });
});

test('auto: a locked task never moves, whatever puts it first', () => {
    const list = [
        task({ id: 'lock', need: 3, date: '2026-12-25', locked: true, priority: 'Blocker', parentDue: '2026-12-01' }), task({ id: 'oldlock', need: 2, date: '2026-12-15', locked: true }),
        task({ id: 'a', need: 8 }), task({ id: 'b', need: 8 }), task({ id: 'c', need: 5 })
    ];
    const order = rules.normaliseOrder([{ id: 'codes', on: true, keys: ['lock', 'oldlock'] }, { id: 'projects', on: true, keys: ['T'] }]);
    [{}, { keepDated: true }, { skipEarlier: true }].forEach((over) => {
        // Its hours stay taken too: only the five hours left on its day are used.
        assert.deepEqual(plain(auto(list, { order, ...over }).moves), { a: '2026-12-23', b: '2026-12-24', c: '2026-12-25' });
    });
    assert.deepEqual(plain(compact(list).moves), {});
});

test('auto: work of earlier weeks can be left out', () => {
    const list = [
        task({ id: 'lastweek', date: '2026-12-18' }), task({ id: 'bare', date: '2026-12-17', estimated: false, need: 0 }), task({ id: 'monday', date: '2026-12-21' }), task({ id: 'new' })
    ];
    assert.deepEqual(Object.keys(plain(auto(list).moves)).sort(), ['lastweek', 'monday', 'new']);
    const plan = auto(list, { skipEarlier: true });
    assert.deepEqual(Object.keys(plain(plan.moves)).sort(), ['monday', 'new']);
    assert.deepEqual([plan.skipped, plan.left], [['lastweek', 'bare'], []]);
    // Counted from the week the plan starts in.
    assert.deepEqual(Object.keys(plain(auto(list, { skipEarlier: true, start: '2026-12-28' }).moves)), ['new']);
});

test('compact all: later only, in the order of the calendar, into the next week', () => {
    const list = [
        task({ id: 'a', need: 6, date: '2026-12-23', doing: true, todo: false }), task({ id: 'b', need: 4, date: '2026-12-23' }),
        task({ id: 'c', need: 6, date: '2026-12-24' }), task({ id: 'd', need: 3, date: '2026-12-25' }), task({ id: 'e', need: 8, date: '2026-12-30' })
    ];
    assert.deepEqual(plain(compact(list).moves), { b: '2026-12-24', c: '2026-12-25', d: '2026-12-28' });
});

test('compact all: late work comes first only when asked', () => {
    const list = [task({ id: 'late', need: 4, date: '2026-12-21' }), task({ id: 'a', need: 6, date: TODAY })];
    assert.deepEqual(plain(compact(list).moves), { late: TODAY, a: '2026-12-24' });
    assert.deepEqual(plain(compact(list, { withLate: false }).moves), {});
});

test('compact over: only the overflow moves, the least urgent and not started', () => {
    const list = [
        task({ id: 'doing', need: 4, date: '2026-12-24', doing: true, todo: false }), task({ id: 'high', need: 3, date: '2026-12-24', priority: 'High' }),
        task({ id: 'low', need: 3, date: '2026-12-24', priority: 'Low' }), task({ id: 'fine', need: 6, date: '2026-12-25' })
    ];
    assert.deepEqual(plain(compact(list, { mode: 'over' }).moves), { low: '2026-12-28' });
});

test('compact over: what does not have to move goes back', () => {
    const list = [task({ id: 'one', need: 1, date: '2026-12-24', priority: 'Low' }), task({ id: 'two', need: 5, date: '2026-12-24' }), task({ id: 'three', need: 4, date: '2026-12-24', priority: 'High' })];
    assert.deepEqual(plain(compact(list, { mode: 'over' }).moves), { two: '2026-12-25' });
});

test('compact over: work left on a day off moves; a day full of locks stays as it is', () => {
    const list = [task({ id: 'holiday', date: '2027-01-01' }), task({ id: 'l1', need: 6, date: '2026-12-24', locked: true }), task({ id: 'l2', need: 6, date: '2026-12-24', locked: true })];
    const plan = compact(list, { mode: 'over' });
    assert.deepEqual(plain(plan.moves), { holiday: '2027-01-04' });
    assert.deepEqual(plan.left, []);
});

test('parents: filled in or moved later, never pulled back; other people\'s subtasks count', () => {
    const parents = new Map([
        ['P-1', { key: 'P-1', dueDate: null, statusCategory: 'new' }], ['P-2', { key: 'P-2', dueDate: '2026-12-24', statusCategory: 'new' }],
        ['P-3', { key: 'P-3', dueDate: '2027-01-20', statusCategory: 'new' }], ['P-4', { key: 'P-4', dueDate: null, statusCategory: 'done' }], ['P-5', { key: 'P-5', dueDate: null, statusCategory: 'new' }]
    ]);
    const list = ['P-1', 'P-2', 'P-3', 'P-4', 'P-5'].map((parentKey, i) => task({ id: 'S-' + (i + 1), parentKey, date: '2026-12-28' }));
    list.push(task({ id: 'S-9', parentKey: 'P-1', date: '2026-12-29', open: false }));
    const dues = rules.parentDues(list, new Set(['S-1', 'S-2', 'S-3', 'S-4']), parents, { 'P-2': '2026-12-30' });
    assert.deepEqual(dues.map((x) => [x.parent.key, x.from, x.to]), [['P-1', null, '2026-12-28'], ['P-2', '2026-12-24', '2026-12-30']]);
});

test('hours as Jira writes them', () => {
    assert.deepEqual([2, 2.5, 0.25].map(rules.writtenHours), ['2h', '2h 30m', '15m']);
});

// ---------------------------------------------------------------- what must hold for any week

function random(seed) {
    let state = seed;
    return (max) => {
        state = (state * 1103515245 + 12345) % 2147483648;
        return Math.floor((state / 2147483648) * max);
    };
}

function sample(seed) {
    const next = random(seed);
    const s = settings({ weekHours: [40, 24, 44][next(3)], off: next(2) ? ['2026-12-24', '2027-01-01'] : ['2027-01-01'] });
    const tasks = Array.from({ length: 5 + next(30) }, (_, i) => {
        const need = [0.5, 1, 1.5, 2, 3, 4, 6, 8, 11][next(9)];
        const estimated = next(8) > 0;
        const open = next(8) > 0;
        const doing = open && next(3) === 0;
        return task({
            id: 'R-' + (i + 1), need: open && estimated ? need : 0, load: estimated ? need : 0, estimated, open, doing, todo: open && !doing,
            date: next(3) ? rules.addDays(TODAY, next(14) - 4) : null, locked: next(6) === 0, waiting: open && next(9) === 0,
            priority: ['High', 'Medium', 'Low'][next(3)], parentDue: next(2) ? rules.addDays(TODAY, next(20) - 5) : null
        });
    });
    return { tasks, options: { settings: s, today: TODAY, minute: [0, 600, 960, 1200][next(4)], order: rules.normaliseOrder(), start: next(3) ? TODAY : rules.addDays(TODAY, 2), weeks: 1 + next(4), keepDated: next(2) === 0, mode: next(2) ? 'all' : 'over', withLate: next(2) === 0 } };
}

function checkPlan(name, tasks, options, plan) {
    const { settings: s } = options;
    const limit = rules.hoursPerDay(s);
    const byId = new Map(tasks.map((x) => [x.id, x]));
    const after = tasks.map((x) => Object.assign({}, x, { date: plan.moves.get(x.id) || x.date }));
    const sum = (list) => rules.round(list.reduce((total, x) => total + x.load, 0));
    plan.moves.forEach((date, id) => {
        const x = byId.get(id);
        assert.ok(rules.movable(x), `${name}: ${id} may not move`);
        assert.ok(rules.isWorkday(date, s) && date >= TODAY, `${name}: ${id} on ${date}`);
        assert.ok(!plan.left.some((y) => y.id === id), `${name}: ${id} is both placed and left`);
        const day = after.filter((y) => y.date === date);
        const week = after.filter((y) => y.date && rules.monday(y.date) === rules.monday(date));
        // A day may be over only by work that found no room and kept its date, or by one long task on its own.
        const stuck = new Set(plan.left.map((y) => y.id));
        const counted = day.filter((y) => !stuck.has(y.id));
        assert.ok(sum(counted) <= limit + 0.01 || plan.big.includes(id), `${name}: ${date} holds ${sum(counted)}`);
        assert.ok(sum(week.filter((y) => !stuck.has(y.id))) <= s.weekHours + 0.01, `${name}: week of ${date}`);
    });
    // The only one on its day, apart from work that takes no time.
    plan.big.forEach((id) => {
        const date = plan.moves.get(id) || byId.get(id).date;
        const stuck = new Set(plan.left.map((y) => y.id));
        assert.equal(after.filter((y) => y.date === date && y.load > 0 && !stuck.has(y.id)).length, 1, `${name}: ${id} shares its day`);
    });
    assert.equal(new Set(plan.left.map((x) => x.id)).size, plan.left.length);
}

test('any week: no overload, no day off, nothing lost, locks hold, same answer twice', () => {
    for (let seed = 1; seed <= 1500; seed++) {
        const { tasks, options } = sample(seed);
        const plan = rules.autoPlan(tasks, options);
        checkPlan('auto ' + seed, tasks, options, plan);
        // Every open task ends with a date from today on, is locked, or is told about.
        tasks.filter((x) => x.open && !x.locked).forEach((x) => {
            const date = plan.moves.get(x.id) || x.date;
            assert.ok((date && date >= TODAY) || plan.left.some((y) => y.id === x.id), `auto ${seed}: ${x.id} is lost`);
        });
        assert.deepEqual(rules.autoPlan(tasks, options), plan);

        const squeezed = rules.compactPlan(tasks, options);
        checkPlan(`compact ${options.mode} ${seed}`, tasks, options, squeezed);
        squeezed.moves.forEach((date, id) => assert.ok(date > tasks.find((x) => x.id === id).date, `compact ${seed}: ${id} moved back`));
        assert.deepEqual(rules.compactPlan(tasks, options), squeezed);
    }
});
