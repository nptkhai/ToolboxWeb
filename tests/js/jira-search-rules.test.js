// Rules of the Issue search page. Run: node --test tests/js/jira-search-rules.test.js
const test = require('node:test');
const assert = require('node:assert/strict');
const rules = require('../../src/ToolboxWeb.Web/Content/js/jira-search-rules.js');

const search = (over) => rules.normalise(over);

test('a search is completed and repaired', () => {
    const odd = search({ mode: 'x', text: ' a ', projects: ['AB', ' AB ', '', 5], due: 'someday', updatedDays: '7', state: 'late', dueFrom: '2026-12-01' });
    assert.deepEqual([odd.mode, odd.text, odd.projects, odd.due, odd.updatedDays, odd.state, odd.dueFrom], ['simple', 'a', ['AB'], '', 7, '', '']);
    assert.equal(search({ due: 'range' }).due, '');
    assert.equal(search({ due: 'range', dueTo: '2026-12-31' }).due, 'range');
    assert.ok(rules.isEmpty(rules.empty()) && rules.isEmpty(search({ mode: 'jql', text: 'left over' })));
});

test('the address holds a search and gives it back', () => {
    const full = search({ text: 'đăng ký & học', projects: ['AB', 'CD'], statuses: ['To Do, later'], assignees: [rules.ME, rules.NOBODY], types: ['Bug'], subTaskTypes: ['Release / Deploy'], state: 'open', due: 'range', dueFrom: '2026-12-01', updatedDays: 30 });
    assert.deepEqual(rules.fromQuery(rules.toQuery(full)), full);
    const jql = search({ mode: 'jql', jql: 'project = AB\nAND status = "x"', projects: ['AB'] });
    assert.deepEqual([rules.fromQuery(rules.toQuery(jql)).mode, rules.fromQuery(rules.toQuery(jql)).jql], ['jql', jql.jql]);
    assert.equal(rules.toQuery(rules.empty()), '');
    assert.ok(rules.isEmpty(rules.fromQuery('?tab=x&due=nonsense')));
});

test('two searches are the same whatever the order and the other mode', () => {
    assert.ok(rules.same(search({ projects: ['A', 'B'], jql: 'x' }), search({ projects: ['B', 'A'] })));
    assert.ok(rules.same(search({ mode: 'jql', jql: 'a  = 1' }), search({ mode: 'jql', jql: 'a = 1', text: 'x' })));
    assert.ok(!rules.same(search({ text: 'a' }), search({ mode: 'jql', jql: 'a' })));
});

test('every preset asks for something, and each for something else', () => {
    rules.PRESETS.forEach((preset) => assert.ok(!rules.isEmpty(preset.search), preset.id));
    assert.equal(new Set(rules.PRESETS.map((preset) => rules.toQuery(preset.search))).size, rules.PRESETS.length);
});

test('recent searches: newest first, each once, ten at most', () => {
    let recent = [];
    for (let i = 0; i < 12; i++) recent = rules.remember(recent, search({ text: 'n' + i }));
    recent = rules.remember(recent, search({ text: 'n5' }));
    assert.equal(recent.length, 10);
    assert.deepEqual(recent.slice(0, 2).map((x) => x.text), ['n5', 'n11']);
});

test('saved searches: a name once, pins stay', () => {
    let saved = rules.save([], ' Mine ', search({ text: 'a' }), '1');
    saved = rules.pin(rules.save(saved, 'Other', search({ text: 'b' }), '2'), '1');
    saved = rules.save(saved, 'mine', search({ text: 'c' }), '3');
    assert.deepEqual(saved.map((x) => [x.id, x.name, x.pinned, x.search.text]), [['2', 'Other', false, 'b'], ['1', 'mine', true, 'c']]);
    assert.deepEqual(rules.remove(saved, '1').map((x) => x.id), ['2']);
});

test('what storage held is only taken when it makes sense', () => {
    const kept = rules.readKept({ saved: [{ id: '1', name: 'A', search: { text: 'x' } }, { id: '2', name: '', search: { text: 'x' } }, { id: '3', name: 'Empty', search: {} }, null], recent: [{}, { text: 'y' }], columns: ['status', 3], group: 7 });
    assert.deepEqual([kept.saved.map((x) => x.id), kept.recent.length, kept.columns, kept.group], [['1'], 1, ['status'], 'parent']);
    assert.deepEqual(rules.readKept('nonsense'), { saved: [], recent: [], columns: null, group: 'parent' });
});

test('the key and the title always show, in a fixed order', () => {
    assert.deepEqual(rules.columnsOf([]), ['key', 'summary']);
    assert.deepEqual(rules.columnsOf(['logged', 'status', 'nonsense']), ['key', 'summary', 'status', 'logged']);
    assert.ok(rules.columnsOf(null).includes('dueDate'));
});

test('chips narrow what was read', () => {
    const issues = [{ key: 1, daysLate: 2, statusCategory: 'new', estimateHours: 1, assigneeName: 'Lan' }, { key: 2, daysLate: 0, statusCategory: 'new', assigneeName: 'minh' }, { key: 3, daysLate: 0, statusCategory: 'done', assigneeName: 'lan' }];
    const keys = (chips) => rules.refine(issues, new Set(chips), 'LAN').map((x) => x.key);
    assert.deepEqual([keys([]), keys(['late']), keys(['noestimate']), keys(['mine']), keys(['late', 'noestimate'])], [[1, 2, 3], [1], [2], [1, 3], []]);
});

test('JQL typed into the box is noticed, words are not', () => {
    ['project = AB', 'assignee in (a, b)', 'text ~ "x"', 'status is EMPTY', 'due <= 2026-01-01'].forEach((x) => assert.ok(rules.looksLikeJql(x), x));
    ['lỗi in bảng điểm', 'project plan', '[HUFI] status báo sai', 'AB-12'].forEach((x) => assert.ok(!rules.looksLikeJql(x), x));
});
