// The stylesheets keep to the design tokens (AGENTS.md, "UI"). Run: node --test tests/js/css-rules.test.js
// EXCEPTIONS holds what broke a rule before this test was written: it may shrink, never grow. When you
// remove one, lower its number here (0: delete the entry); the test says so.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const FOLDER = path.join(__dirname, '../../src/ToolboxWeb.Web/Content/css');
const EXCEPTIONS = {
    // The sky behind the pages, which has its own colours for each hour and weather.
    color: { 'adaptive-background.css': 15 },
    // Sizes that follow the window or the text around them: the timer's clock, the sign-in title, code in
    // Markdown. And the name beside the logo, the only text of weight 700.
    text: { 'files.css': 1, 'focus-timer.css': 1, 'site.css': 2 },
    breakpoint: {},
    // Two splitters that share a window in halves: the code playground (also top and bottom), editor and preview.
    pattern: { 'code-playground.css': 2, 'files.css': 1 }
};

/** Declarations and @media lines of every stylesheet, without comments, each with its line. */
const sheets = fs.readdirSync(FOLDER).filter((name) => name.endsWith('.css')).sort().map((name) => {
    const css = fs.readFileSync(path.join(FOLDER, name), 'utf8').replace(/\/\*[\s\S]*?\*\//g, (comment) => comment.replace(/[^\n]/g, ' '));
    const line = (index) => css.slice(0, index).split('\n').length;
    const declarations = Array.from(css.matchAll(/([\w-]+)\s*:\s*([^;{}]+)(?=[;}])/g), (m) => ({ property: m[1].toLowerCase(), value: m[2].trim(), line: line(m.index) }));
    const media = Array.from(css.matchAll(/@media\s*([^{]+)/g), (m) => ({ query: m[1].trim(), line: line(m.index) }));
    return { name, declarations, media };
});

/** Fails when a stylesheet breaks the rule more often than its exceptions, or less often than they say. */
function check(kind, advice, broken) {
    const said = [];
    sheets.forEach((sheet) => {
        const found = broken(sheet);
        const known = EXCEPTIONS[kind][sheet.name] || 0;
        if (found.length > known) said.push(`${sheet.name}: ${found.length} (${known} known). ${advice}\n    ${found.join('\n    ')}`);
        else if (found.length < known) said.push(`${sheet.name}: only ${found.length} left, lower its number in EXCEPTIONS.${kind} from ${known}.`);
    });
    Object.keys(EXCEPTIONS[kind]).filter((name) => !sheets.some((sheet) => sheet.name === name)).forEach((name) => said.push(`${name} is gone, delete it from EXCEPTIONS.${kind}.`));
    assert.equal(said.length, 0, '\n' + said.join('\n'));
}

const show = (d) => `line ${d.line}: ${d.property}: ${d.value.replace(/\s+/g, ' ').slice(0, 100)}`;

test('colours come from tokens.css', () => {
    const raw = /#[0-9a-f]{3,8}\b|\b(rgb|hsl|hwb|lab|lch|oklab|oklch)a?\(|\b(white|black|red|green|blue|gr[ae]y|orange|yellow|purple)\b/i;
    const paints = /color|background|border|shadow|fill|stroke|outline|^--/;
    check('color', 'Use a token of tokens.css, or add one there for light and dark.', (sheet) => (sheet.name === 'tokens.css' ? []
        : sheet.declarations.filter((d) => paints.test(d.property) && raw.test(d.value.replace(/url\([^)]*\)|var\(--[\w-]+/g, ''))).map(show)));
});

test('text sizes and weights come from tokens.css', () => {
    const fine = /^(var\(|calc\(\s*var\(|inherit$|0$)/;
    check('text', 'Use --text-xs to --text-2xl and --weight-*.', (sheet) => (sheet.name === 'tokens.css' ? []
        : sheet.declarations.filter((d) => (d.property === 'font-size' || d.property === 'font-weight') && !fine.test(d.value.replace(/\s*!important$/, ''))).map(show)));
});

test('the focus ring is a box-shadow', () => {
    sheets.forEach((sheet) => {
        const wrong = sheet.declarations.filter((d) => /^(outline|border)/.test(d.property) && d.value.includes('--focus-ring'));
        assert.deepEqual(wrong.map(show), [], `${sheet.name}: --focus-ring holds a shadow and shows nothing here; write "box-shadow: var(--focus-ring); outline: none".`);
    });
});

test('windows change at 600, 900 and 1200px (and 1600px on the widest screens)', () => {
    const allowed = new Set(['max:599.98', 'max:899.98', 'max:1199.98', 'max:1599.98', 'min:600', 'min:900', 'min:1200', 'min:1600']);
    check('breakpoint', 'Use max-width 599.98 / 899.98 / 1199.98px or min-width 600 / 900 / 1200px.', (sheet) => sheet.media
        .filter((m) => Array.from(m.query.matchAll(/(min|max)-width:\s*([\d.]+)px/g)).some((x) => !allowed.has(`${x[1]}:${x[2]}`)))
        .map((m) => `line ${m.line}: ${m.query}`));
});

test('shared building blocks are not drawn again', () => {
    // A bar between two columns is Views/Shared/_Splitter.cshtml with Content/js/split-pane.js.
    check('pattern', 'Use .tbx-splitter (Views/Shared/_Splitter.cshtml).', (sheet) => (sheet.name === 'components.css' ? []
        : sheet.declarations.filter((d) => d.property === 'cursor' && /^(col|row|ew|ns)-resize$/.test(d.value)).map(show)));
});

test('every variable that is read is set somewhere', () => {
    const outside = /^--(bs|kendo|k)-/;
    const set = new Set(sheets.flatMap((sheet) => sheet.declarations.map((d) => d.property)).filter((name) => name.startsWith('--')));
    // Set by a script or a view: "--name" in it is enough.
    const written = new Set();
    const read = (folder) => fs.readdirSync(folder, { withFileTypes: true }).forEach((entry) => {
        const full = path.join(folder, entry.name);
        if (entry.isDirectory()) return ['vendor', 'lib', 'bin', 'obj'].includes(entry.name) ? null : read(full);
        if (/\.(js|cshtml|cs)$/.test(entry.name)) (fs.readFileSync(full, 'utf8').match(/--[a-z][\w-]*/g) || []).forEach((name) => written.add(name));
        return null;
    });
    ['Content/js', 'Views', 'Areas', 'TagHelpers'].map((x) => path.join(FOLDER, '../..', x)).filter(fs.existsSync).forEach(read);
    const missing = sheets.flatMap((sheet) => sheet.declarations.flatMap((d) => Array.from(d.value.matchAll(/var\((--[\w-]+)\s*(,?)/g))
        .filter((m) => !m[2] && !outside.test(m[1]) && !set.has(m[1]) && !written.has(m[1])).map((m) => `${sheet.name} line ${d.line}: ${m[1]}`)));
    assert.deepEqual(missing, []);
});
