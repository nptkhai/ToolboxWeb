// Rules of an issue's detail. Run: node --test tests/js/jira-issue-rules.test.js (Node 18 or newer; nothing to install).
const test = require('node:test');
const assert = require('node:assert/strict');
const rules = require('../../src/ToolboxWeb.Web/Content/js/jira-issue-rules.js');

const JIRA = 'https://jira.test';
const kind = (name, mimeType, size = 10) => rules.kindOf({ name, mimeType, size });

test('a subtask has its own text first, its parent second and the workflow last', () => {
  assert.deepEqual(rules.tabs({ key: 'A-2', parent: 'A-1' }), ['own', 'parent', 'flow']);
  assert.deepEqual(rules.tabs({ key: 'A-2', parent: 'A-1' }, ['history']), ['own', 'parent', 'history', 'flow']);
});

test('an issue without a parent has no parent tab', () => {
  assert.deepEqual(rules.tabs({ key: 'A-1', parent: '' }, ['history']), ['own', 'history', 'flow']);
});

test('the picked tab stays while the next issue has it, else the first one shows', () => {
  assert.equal(rules.tabFor('parent', ['own', 'parent', 'flow']), 'parent');
  assert.equal(rules.tabFor('parent', ['own', 'flow']), 'own');
});

test('files are told by the type Jira names, then by their ending', () => {
  assert.equal(kind('a.png', 'image/png'), 'image');
  assert.equal(kind('phim.MP4', 'application/octet-stream'), 'video');
  assert.equal(kind('a.pdf', ''), 'pdf');
  assert.equal(kind('a.xls', 'application/vnd.ms-excel'), 'sheet');
  assert.equal(kind('a.docx', 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'), 'word');
  assert.equal(kind('a.sql', 'application/octet-stream'), 'text');
  assert.equal(kind('a.json', 'application/json'), 'json');
  assert.equal(kind('a.csv', 'application/vnd.ms-excel'), 'csv');
  assert.equal(kind('README', 'text/plain'), 'text');
});

test('what cannot be viewed is a download: old Word, RTF, archives, pictures of a type the server does not send', () => {
  ['a.doc:application/msword', 'a.rtf:text/rtf', 'a.rtf:text/plain', 'a.zip:application/zip', 'a.tiff:image/tiff', 'a.png:text/html', 'setup:application/octet-stream']
    .forEach((x) => assert.equal(kind(...x.split(':')), 'other', x));
});

test('a saved page is shown as its source, never as a page', () => assert.equal(kind('trang.html', 'text/html'), 'text'));

test('a file too large to draw is not drawn; pictures and videos have no limit', () => {
  assert.equal(rules.tooLarge({ name: 'a.log', mimeType: 'text/plain', size: 3 * 1024 * 1024 }), true);
  assert.equal(rules.tooLarge({ name: 'a.mp4', mimeType: 'video/mp4', size: 300 * 1024 * 1024 }), false);
});

test("Jira's own file addresses are recognised, nobody else's", () => {
  assert.deepEqual(rules.fileAt(JIRA + '/secure/attachment/123/a%20b.png', JIRA), { id: '123', thumbnail: false });
  assert.deepEqual(rules.fileAt('/secure/thumbnail/9/_thumb_9.png', JIRA + '/'), { id: '9', thumbnail: true });
  assert.equal(rules.fileAt('https://other.test/secure/attachment/123/a.png', JIRA), null);
  assert.equal(rules.fileAt(JIRA + '.evil.test/secure/attachment/123/a.png', JIRA), null);
  assert.equal(rules.fileAt(JIRA + '/secure/attachment/12x/a.png', JIRA), null);
  assert.equal(rules.fileAt(JIRA + '/browse/A-1', JIRA), null);
});

const SINCE = '2026-12-20T08:00:00';
const comment = (created, mine = false) => ({ created, mine });

test('only comments of other people after what was seen are new', () => {
  const seen = { since: SINCE, keys: { 'A-1': '2026-12-22T09:00:00' } };
  assert.equal(rules.isNew(comment('2026-12-22T09:00:01'), rules.seenAt(seen, 'A-1')), true);
  assert.equal(rules.isNew(comment('2026-12-22T09:00:00.123'), rules.seenAt(seen, 'A-1')), false);
  assert.equal(rules.isNew(comment('2026-12-23T09:00:00', true), rules.seenAt(seen, 'A-1')), false);
});

test('nothing older than the first use is new', () => {
  const seen = { since: SINCE, keys: {} };
  assert.equal(rules.hasNew({ key: 'A-9', lastOther: '2026-12-19T10:00:00' }, seen), false);
  assert.equal(rules.hasNew({ key: 'A-9', lastOther: '2026-12-21T10:00:00' }, seen), true);
  assert.equal(rules.hasNew({ key: 'A-9', lastOther: null }, seen), false);
  assert.equal(rules.hasNew(undefined, seen), false);
});

test('showing the comments marks them seen and drops the oldest entries over the limit', () => {
  const seen = { since: SINCE, keys: { 'A-1': '2026-12-21T00:00:00', 'A-2': '2026-12-22T00:00:00' } };
  const next = rules.markSeen(seen, 'A-3', [comment('2026-12-23T00:00:00'), comment('2026-12-22T00:00:00')], 2);
  assert.deepEqual(next.keys, { 'A-2': '2026-12-22T00:00:00', 'A-3': '2026-12-23T00:00:00' });
  assert.equal(rules.markSeen(next, 'A-3', [comment('2026-12-23T00:00:00')], 2), next);
  assert.equal(rules.markSeen(seen, 'A-5', [], 2), seen);
});

test('damaged storage starts over from now', () => {
  assert.deepEqual(rules.readSeen(null, '2026-12-25T01:02:03.4567'), { since: '2026-12-25T01:02:03', keys: {} });
  assert.deepEqual(rules.readSeen({ since: SINCE, keys: { A: 5, B: SINCE } }, 'x').keys, { B: SINCE });
});

test('a row adds its parent up and is empty until something was read', () => {
  const seen = { since: SINCE, keys: {} };
  assert.equal(rules.rowMarks(undefined, undefined, seen), null);
  assert.deepEqual(
    rules.rowMarks({ key: 'A-2', comments: 1, files: 0, lastOther: null }, { key: 'A-1', comments: 2, files: 3, lastOther: '2026-12-21T00:00:00' }, seen),
    { comments: 3, files: 3, isNew: true });
});

test('pasted pictures get names of their own', () => {
  const at = new Date(2026, 11, 5, 9, 8, 7);
  assert.equal(rules.pastedName('anh', at, 'image/png', []), 'anh-20261205-090807.png');
  assert.equal(rules.pastedName('anh', at, 'image/jpeg', ['anh-20261205-090807.jpg']), 'anh-20261205-090807-2.jpg');
});

test('taking a pasted picture back takes its text back', () => {
  const body = 'Xem ảnh\n' + rules.pictureText('a.png') + '\nCảm ơn';
  assert.equal(rules.withoutPicture(body, 'a.png'), 'Xem ảnh\n\nCảm ơn');
});
