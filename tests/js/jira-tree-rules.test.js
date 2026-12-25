// Rules of the Project tree screen. Run: node --test tests/js/jira-tree-rules.test.js (Node 18 or newer; nothing to install).
const test = require('node:test');
const assert = require('node:assert/strict');
const rules = require('../../src/ToolboxWeb.Web/Content/js/jira-tree-rules.js');

const issue = (key, type, more = {}) => ({ key, summary: 'Title of ' + key, type, subtask: type === 'Sub-task', category: 'new', parent: '', epic: '', ...more });
const keysOf = (nodes) => nodes.map((x) => x.key);
const under = (tree, key) => keysOf(tree.byKey.get(key).children);
const pathOf = (tree, key) => keysOf(rules.pathTo(tree, key));
const shown = (tree, options) => rules.rows(tree, { expanded: new Set(), query: '', hideDone: false, ...options }).map((r) => r.node.key);

const SAMPLE = [
  issue('P-1', 'Epic', { summary: 'Hợp đồng 04/2024' }),
  issue('P-4', 'Epic', { summary: 'Vận hành' }),
  issue('P-12', 'Story', { epic: 'P-4', summary: 'Đăng ký học phần' }),
  issue('P-3', 'Task', { epic: 'P-1', category: 'done' }),
  issue('P-32', 'Build Release', {}),
  issue('P-50', 'Task', { epic: 'OTHER-6' }),
  issue('P-51', 'Bug', {}),
  issue('P-21', 'Sub-task', { parent: 'P-12', category: 'done' }),
  issue('P-13', 'Sub-task', { parent: 'P-12' }),
  issue('P-40', 'Sub-task', { parent: 'P-4' }),
  issue('P-60', 'Sub-task', { parent: 'GONE-1' })
];
const LINKS = [{ parent: 'P-1', child: 'P-4' }, { parent: 'P-1', child: 'P-32' }, { parent: 'P-4', child: 'P-3' }];
const tree = rules.build('P', SAMPLE, LINKS);

test('parents: subtask, then Epic Link, then "is child of", else the project', () => {
  assert.deepEqual(under(tree, ''), ['P-1', 'P-50', 'P-51', 'P-60']);
  assert.deepEqual(under(tree, 'P-1'), ['P-4', 'P-3', 'P-32']);
  assert.deepEqual(under(tree, 'P-4'), ['P-12', 'P-40']);
  assert.deepEqual(pathOf(tree, 'P-13'), ['', 'P-1', 'P-4', 'P-12', 'P-13']);
});

test('subtasks follow the issues, by number; an unread parent or epic is told', () => {
  assert.deepEqual(under(tree, 'P-12'), ['P-13', 'P-21']);
  assert.equal(tree.byKey.get('P-50').foreignEpic, 'OTHER-6');
  assert.equal(tree.byKey.get('P-60').lost, true);
  assert.equal(tree.byKey.get('P-3').foreignEpic, '');
});

test('several parents by link: the first one, once', () => {
  const t = rules.build('P', [issue('P-1', 'Epic'), issue('P-2', 'Epic'), issue('P-3', 'Task')], [{ parent: 'P-2', child: 'P-3' }, { parent: 'P-1', child: 'P-3' }]);
  assert.deepEqual(under(t, 'P-2'), ['P-3']);
  assert.deepEqual(under(t, 'P-1'), []);
});

test('loops are cut and nothing in them is lost', () => {
  const t = rules.build('P', [issue('P-1', 'Epic'), issue('P-2', 'Epic'), issue('P-3', 'Epic')], [{ parent: 'P-1', child: 'P-2' }, { parent: 'P-2', child: 'P-3' }, { parent: 'P-3', child: 'P-1' }]);
  assert.deepEqual(under(t, ''), ['P-1']);
  assert.deepEqual(pathOf(t, 'P-3'), ['', 'P-1', 'P-2', 'P-3']);
});

test('rows: only open branches; the picked branch survives "hide finished"', () => {
  assert.deepEqual(shown(tree), ['']);
  assert.deepEqual(shown(tree, { expanded: new Set(['', 'P-1']) }), ['', 'P-1', 'P-4', 'P-3', 'P-32', 'P-50', 'P-51', 'P-60']);
  assert.deepEqual(shown(tree, { expanded: new Set(['', 'P-1']), hideDone: true }), ['', 'P-1', 'P-4', 'P-32', 'P-50', 'P-51', 'P-60']);
  assert.ok(shown(tree, { expanded: new Set(['', 'P-1']), hideDone: true, keep: new Set(['P-3']) }).includes('P-3'));
});

test('a finished branch stays while something open is under it', () => {
  const t = rules.build('P', [issue('P-1', 'Epic', { category: 'done' }), issue('P-2', 'Task', { epic: 'P-1' }), issue('P-3', 'Epic', { category: 'done' })], []);
  assert.deepEqual(shown(t, { expanded: new Set(['', 'P-1']), hideDone: true }), ['', 'P-1', 'P-2']);
});

test('filter: by key or title, without marks, with the way down only', () => {
  assert.deepEqual(shown(tree, { query: 'dang ky' }), ['', 'P-1', 'P-4', 'P-12']);
  assert.deepEqual(shown(tree, { query: 'p-13' }), ['', 'P-1', 'P-4', 'P-12', 'P-13']);
  assert.deepEqual(shown(tree, { query: 'học  đăng' }), ['', 'P-1', 'P-4', 'P-12']);
  assert.deepEqual(shown(tree, { query: 'nothing like it' }), ['']);
});

test('filter: a match can be opened to see what is in it', () => {
  assert.deepEqual(shown(tree, { query: 'dang ky', expanded: new Set(['P-12']) }), ['', 'P-1', 'P-4', 'P-12', 'P-13', 'P-21']);
});

test('levels and places for screen readers', () => {
  const list = rules.rows(tree, { expanded: new Set(['', 'P-1']), query: '', hideDone: false });
  assert.deepEqual(list.filter((r) => r.level === 3).map((r) => [r.node.key, r.position, r.size]), [['P-4', 1, 3], ['P-3', 2, 3], ['P-32', 3, 3]]);
});

test('marks keep the text and find it without its accents', () => {
  const parts = rules.marks('Đăng ký Học phần', 'dang hoc');
  assert.equal(parts.map((p) => p.text).join(''), 'Đăng ký Học phần');
  assert.deepEqual(parts.filter((p) => p.mark).map((p) => p.text), ['Đăng', 'Học']);
  assert.deepEqual(rules.marks('a<b', ''), [{ text: 'a<b', mark: false }]);
});

test('creation: what each level takes, and why not', () => {
  const rights = { issueTypes: 3, canLinkEpic: true, subtask: true };
  const at = (key, r = rights) => rules.creation(tree.byKey.get(key), r);
  assert.deepEqual(at(''), { issue: '', subtask: 'pickIssue' });
  assert.deepEqual(at('P-1'), { issue: '', subtask: '' });
  assert.deepEqual(at('P-12'), { issue: 'pickEpic', subtask: '' });
  assert.deepEqual(at('P-32'), { issue: 'pickEpic', subtask: '' });
  assert.deepEqual(at('P-13'), { issue: 'lastLevel', subtask: 'lastLevel' });
  assert.equal(at('P-1', { ...rights, canLinkEpic: false }).issue, 'noEpicField');
  assert.equal(at('', { ...rights, canLinkEpic: false }).issue, '');
  assert.equal(at('', { ...rights, issueTypes: 0 }).issue, 'noRight');
  assert.equal(at('P-12', { ...rights, subtask: false }).subtask, 'noRight');
  assert.deepEqual(at('P-1', null), { issue: '', subtask: '' });
});

test('types: Task, Story, Bug, then by name, no Epic', () => {
  const names = ['Support', 'Epic', 'Bug', 'Build Release', 'Story', 'Task'].map((name) => ({ name }));
  assert.deepEqual(rules.issueTypes(names).map((x) => x.name), ['Task', 'Story', 'Bug', 'Build Release', 'Support']);
});

test('progress: issues through nested epics, and subtasks right on an epic', () => {
  assert.deepEqual(rules.progress(tree, 'P-1'), { done: 1, total: 4 });
  assert.deepEqual(rules.progress(tree, 'P-12'), { done: 1, total: 2 });
});

test('start: the address, then the pin, then the project', () => {
  assert.deepEqual(rules.startAt(tree, 'P-12', 'P-1'), { key: 'P-12', missing: '' });
  assert.deepEqual(rules.startAt(tree, '', 'P-1'), { key: 'P-1', missing: '' });
  assert.deepEqual(rules.startAt(tree, 'P-999', 'P-1'), { key: 'P-1', missing: 'wanted' });
  assert.deepEqual(rules.startAt(tree, '', 'P-999'), { key: '', missing: 'pinned' });
  assert.deepEqual(rules.startAt(tree, '', ''), { key: '', missing: '' });
});

test('500 random projects: every issue exactly once, no loop, whatever the links say', () => {
  let seed = 7;
  const random = (n) => { seed = (seed * 1103515245 + 12345) % 2147483648; return Math.floor(seed / 2147483648 * n); };
  for (let round = 0; round < 500; round++) {
    const count = 1 + random(40);
    const any = () => (random(5) ? 'P-' + (1 + random(count)) : random(2) ? 'X-1' : '');
    const issues = Array.from({ length: count }, (_, i) => {
      const type = ['Epic', 'Task', 'Sub-task'][random(3)];
      return issue('P-' + (i + 1), type, { epic: type === 'Task' ? any() : '', parent: type === 'Sub-task' ? any() : '', category: random(2) ? 'done' : 'new' });
    });
    const links = Array.from({ length: random(30) }, () => ({ parent: any(), child: any() }));
    // An issue read twice counts once.
    const t = rules.build('P', issues.concat(issues.slice(0, 3)), links);
    const all = shown(t, { expanded: rules.openable(t) });
    assert.equal(all.length, count + 1);
    assert.equal(new Set(all).size, count + 1);
    all.forEach((key) => assert.equal(rules.pathTo(t, key)[0], t.root));
  }
});

test('12,000 issues open in one go', () => {
  const issues = [issue('P-1', 'Epic')].concat(Array.from({ length: 12000 }, (_, i) => issue('P-' + (i + 2), i % 5 ? 'Sub-task' : 'Task', i % 5 ? { parent: 'P-' + (i - i % 5 + 2) } : { epic: 'P-1' })));
  const started = Date.now();
  const t = rules.build('P', issues, []);
  assert.equal(shown(t, { expanded: rules.openable(t) }).length, 12002);
  assert.ok(Date.now() - started < 1000);
});
