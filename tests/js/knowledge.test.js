// What AI assistants read about this repository stays small, findable and true (AGENTS.md, "Keeping This Knowledge").
// Run: node --test tests/js/knowledge.test.js
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const ROOT = path.join(__dirname, '../..');
const APP = 'src/ToolboxWeb.Web/';
const MAX_GUIDE_BYTES = 28000;  // Codex loads at most 32 KiB of AGENTS.md by itself.
const MAX_LINE = 1000;
// Screens without rules of their own: what holds for them is in AGENTS.md and ui.md.
const NO_RULES = ['App', 'Home', 'Shared'];

const read = (name) => fs.readFileSync(path.join(ROOT, name), 'utf8').replace(/\r\n/g, '\n');
const exists = (name) => fs.existsSync(path.join(ROOT, name));
const list = (folder) => fs.readdirSync(path.join(ROOT, folder), { withFileTypes: true });
const report = (said) => assert.equal(said.length, 0, '\n' + said.join('\n'));

/** The lines under "paths:" at the top of a file. */
function pathsOf(text) {
    const head = (text.match(/^---\n([\s\S]*?)\n---\n/) || [])[1] || '';
    return Array.from(head.matchAll(/^ {2}- "(.+)"$/gm), (m) => m[1]);
}

function globToRegExp(glob) {
    const body = glob.replace(/[.+^${}()|[\]\\]/g, '\\$&')
        .replace(/\*\*\/|\*\*|\*/g, (stars) => ({ '**/': '(?:.*/)?', '**': '.*', '*': '[^/]*' })[stars]);
    return new RegExp(`^${body}$`);
}

/** Every file under a folder, as paths from the repository root. */
function walk(folder) {
    if (!exists(folder)) return [];
    return list(folder).flatMap((entry) => {
        const name = path.posix.join(folder, entry.name);
        if (!entry.isDirectory()) return [name];
        return ['bin', 'obj', 'node_modules'].includes(entry.name) ? [] : walk(name);
    });
}

const files = [...walk('src'), ...walk('docs'), ...walk('tests'), ...walk('tools')];
const guide = read('AGENTS.md');
const knowledge = list('docs/knowledge').filter((entry) => entry.name.endsWith('.md')).map((entry) => {
    const text = read(`docs/knowledge/${entry.name}`);
    return { name: entry.name.slice(0, -3), text, paths: pathsOf(text) };
});

test('AGENTS.md stays small enough to be loaded whole', () => {
    const size = fs.statSync(path.join(ROOT, 'AGENTS.md')).size;
    assert.ok(size <= MAX_GUIDE_BYTES, `AGENTS.md has ${size} bytes, at most ${MAX_GUIDE_BYTES}: move the rules of an area to docs/knowledge/.`);
});

test('the map in AGENTS.md names every knowledge file, and only those', () => {
    const linked = new Set(Array.from(guide.matchAll(/\]\(docs\/knowledge\/([\w-]+)\.md\)/g), (m) => m[1]));
    assert.deepEqual([...linked].sort(), knowledge.map((doc) => doc.name).sort());
});

test('CLAUDE.md loads AGENTS.md', () => assert.match(read('CLAUDE.md'), /^@AGENTS\.md$/m));

test('every knowledge file says when to read it and names code that exists', () => {
    const said = [];
    knowledge.forEach((doc) => {
        if (!/^read_when: ".+"$/m.test(doc.text)) said.push(`${doc.name}: no read_when at the top.`);
        if (!doc.paths.length) said.push(`${doc.name}: no paths at the top.`);
        doc.paths.filter((glob) => !files.some((file) => globToRegExp(glob).test(file))).forEach((glob) => said.push(`${doc.name}: nothing matches ${glob}`));
    });
    report(said);
});

test('.claude/rules reminds of each knowledge file for the same paths', () => {
    const said = [];
    knowledge.forEach((doc) => {
        const rule = `.claude/rules/${doc.name}.md`;
        if (!exists(rule)) { said.push(`${rule} is missing.`); return; }
        const text = read(rule);
        if (!text.includes(`docs/knowledge/${doc.name}.md`)) said.push(`${rule} does not name its knowledge file.`);
        if (pathsOf(text).join('\n') !== doc.paths.join('\n')) said.push(`${rule}: copy the paths from docs/knowledge/${doc.name}.md.`);
    });
    walk('.claude/rules').forEach((rule) => Array.from(read(rule).matchAll(/docs\/knowledge\/[\w-]+\.md/g), (m) => m[0])
        .filter((name) => !exists(name)).forEach((name) => said.push(`${rule} names ${name}, which is gone.`)));
    report(said);
});

test('every screen belongs to an area', () => {
    const areas = knowledge.filter((doc) => doc.name !== 'ui').flatMap((doc) => doc.paths.map(globToRegExp));
    const screens = list(`${APP}Views`).filter((entry) => entry.isDirectory() && !NO_RULES.includes(entry.name)).map((entry) => `${APP}Views/${entry.name}`);
    report(screens.filter((folder) => !walk(folder).some((file) => areas.some((area) => area.test(file))))
        .map((folder) => `${folder}: add it to the paths of a file in docs/knowledge/ and of its rule.`));
});

test('files named in the text exist', () => {
    const said = [];
    // Said from the root, from one of the two apps or from the web root; a class may go without its ".cs".
    const known = (name) => ['', APP, `${APP}Content/`, 'src/ToolkitLicense.Web/'].some((base) => {
        const pattern = globToRegExp(base + name);
        return exists(base + name) || exists(`${base}${name}.cs`) || files.some((file) => pattern.test(file));
    });
    [{ name: 'AGENTS.md', folder: '', text: guide }, ...knowledge.map((doc) => ({ name: `${doc.name}.md`, folder: 'docs/knowledge', text: doc.text }))].forEach((doc) => {
        Array.from(doc.text.matchAll(/`((?:src|docs|tests|tools|Content|Controllers|Data|Domain|Infrastructure|Services|ViewModels|Views)\/[\w./*-]*)`/g), (m) => m[1])
            .filter((name) => !known(name.replace(/\/$/, ''))).forEach((name) => said.push(`${doc.name}: ${name} does not exist.`));
        Array.from(doc.text.matchAll(/\]\((?!https?:)([^)#]+)\)/g), (m) => m[1])
            .filter((link) => !exists(path.posix.join(doc.folder, link))).forEach((link) => said.push(`${doc.name}: the link ${link} leads nowhere.`));
    });
    report(said);
});

test('one idea per line', () => {
    report([{ name: 'AGENTS', text: guide }, ...knowledge].flatMap((doc) => doc.text.split('\n')
        .map((line, index) => ({ line, index })).filter(({ line }) => line.length > MAX_LINE)
        .map(({ line, index }) => `${doc.name}.md:${index + 1} has ${line.length} characters, at most ${MAX_LINE}: split it.`)));
});
