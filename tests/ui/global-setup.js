// Signs in once and stores the browser state for the checks:
// - a local ToolboxWeb account (registered on first run), with a little sample data;
// - optionally a Jira session, which needs the app to run with Jira__UseFakeData=true.
const fs = require('fs');
const http = require('http');
const os = require('os');
const path = require('path');
const { chromium } = require('@playwright/test');
const { OUT, LOCAL_STATE, JIRA_STATE, EMAIL, PASSWORD, INCLUDE_JIRA, WEB_MODE, DESKTOP_MODE, FILES_ROOT, AGENT_WORK } = require('./settings');
const writeAgentWorkSample = require('./agent-work-sample');

// Reports of made-up AI sessions, as Claude Code's hooks send them. Only for a copy that was started
// with a Claude folder of its own (Desktop__ClaudeFolder in the temp folder): a check never connects
// the settings of the person who runs it. Without it the pages show "not connected".
async function sendAgentSessions(page, root) {
  const post = (url, body) => page.evaluate(async ({ url, body }) => {
    const config = JSON.parse(document.getElementById('agent-work-config').textContent);
    const options = body ? { method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: config.token }, body: JSON.stringify(body) } : {};
    return (await (await fetch(url, options)).json()).data;
  }, { url, body });
  let hook = await post('/AgentWork/Hook');
  if (!hook.status.settingsPath.toLowerCase().startsWith(fs.realpathSync.native(os.tmpdir()).toLowerCase())) {
    console.log('AI sessions are not checked: start the copy with Desktop__ClaudeFolder in the temp folder.');
    return;
  }
  if (hook.status.state !== 'on') hook = await post('/AgentWork/Hook', { connect: true, version: hook.status.version });
  const sender = fs.readFileSync(JSON.parse(hook.status.snippet).hooks.Stop[0].hooks[0].args[2], 'utf8');
  const target = new URL(/^url = "(.+)"$/m.exec(sender)[1]);
  const token = /X-Toolkit-Token: (\w+)/.exec(sender)[1];
  const send = (session, name, more) => new Promise((resolve, reject) => {
    const body = JSON.stringify({ session_id: `${session}-${run}`, cwd: root, hook_event_name: name, ...more });
    const request = http.request(target, { method: 'POST', headers: { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(body), 'X-Toolkit-Token': token } }, (answer) => {
      answer.resume();
      answer.on('end', () => (answer.statusCode === 200 ? resolve() : reject(new Error(`The report was refused: ${answer.statusCode}`))));
    });
    request.on('error', reject);
    request.end(body);
  });
  // Ids of their own for each run: the same data folder may be checked again.
  const run = Date.now().toString(36);
  let id = 0;
  const tool = (session, name, input, happened = 'PostToolUse', ms = 40) => send(session, happened, { tool_name: name, tool_input: input, tool_use_id: `${run}-${++id}`, duration_ms: ms, error: 'Exit code 1' });
  const at = (file) => path.join(root, file);

  await send('run', 'UserPromptSubmit', { prompt: 'app DNTUM-112 Bước 5' });
  for (const file of ['01-requirement.md', '02-analysis-and-plan.md', '03-execution-log.md']) await tool('run', 'Read', { file_path: at(`TASK/issues/DNTUM/DNTUM-112/${file}`) });
  await tool('run', 'Grep', { pattern: 'ExportOwn', path: at('app') });
  await tool('run', 'Bash', { command: 'dotnet build app.sln' }, 'PostToolUseFailure', 42000);
  await tool('run', 'Edit', { file_path: at('app/Forms/ExportForm.cs') });
  await tool('run', 'Bash', { command: 'dotnet build app.sln' }, 'PostToolUse', 38000);
  await send('run', 'Stop', { background_tasks: [] });
  await send('run', 'UserPromptSubmit', { prompt: 'kiểm lại trường khác giúp tôi' });
  await tool('run', 'PowerShell', { command: 'dotnet test app.sln --filter Export' }, 'PreToolUse');
  await send('ask', 'UserPromptSubmit', { prompt: 'web VLUM-103 Bước 2' });
  await tool('ask', 'AskUserQuestion', { questions: [{ question: 'Có câu hỏi bổ sung nào cho bước phân tích không?' }] }, 'PreToolUse');
  await send('other', 'UserPromptSubmit', { prompt: 'giải thích giúp đoạn này' });
  await send('other', 'Stop', { background_tasks: [] });
}

// Runs that were started in Toolkit, played by tests/FakeCli: one that changed a file outside its
// scope, and one that waits for an answer. Never with a real Claude Code: a check costs nobody's plan.
async function startAgentRuns(page) {
  const post = (url, body) => page.evaluate(async ({ url, body }) => {
    const config = JSON.parse(document.getElementById('agent-work-config').textContent);
    const options = body ? { method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: config.token }, body: JSON.stringify(body) } : {};
    return (await (await fetch(url, options)).json()).data;
  }, { url, body });
  const program = (await post('/AgentWork/Runner')).program;
  if (!/fakecli\.exe$/i.test(program.path || '') || !program.isReady) {
    console.log('Runs of the AI are not checked: start the copy with Desktop__ClaudeProgram=…\\FakeCli.exe (tests/ui/README.md).');
    return;
  }
  const until = async (id, isThere) => {
    for (let tried = 0; tried < 100; tried++) {
      const run = (await post('/AgentWork/Live')).runs.find((x) => x.id === id);
      if (isThere(run)) return;
      await page.waitForTimeout(300);
    }
    throw new Error('A run of the sample did not get where it should.');
  };
  await until(await post('/AgentWork/Run', { key: 'HUFI-121', steps: '1', sources: ['web'] }), (x) => x.state === 'done');
  await until(await post('/AgentWork/Run', { key: 'VLUM-106', steps: '5' }), (x) => x.request);
}

async function signInLocal(page, baseURL) {
  await page.goto(`${baseURL}/Identity/Account/Login`);
  // The page opens on the Jira panel.
  await page.click('[data-login-switch="local"]');
  await page.fill('#local-email', EMAIL);
  await page.fill('#local-password', PASSWORD);
  await Promise.all([page.waitForLoadState('networkidle'), page.click('[data-login-panel="local"] button[type="submit"]')]);
  return !page.url().includes('/Account/Login');
}

async function register(page, baseURL) {
  await page.goto(`${baseURL}/Identity/Account/Register`);
  await page.fill('#RegisterInput_Email', EMAIL);
  await page.fill('#RegisterInput_Password', PASSWORD);
  await page.fill('#RegisterInput_ConfirmPassword', PASSWORD);
  await Promise.all([page.waitForLoadState('networkidle'), page.click('[data-login-panel="register"] button[type="submit"]')]);
  // Registration signs the new user in and leaves the Identity pages.
  return !page.url().includes('/Identity/Account/');
}

async function seedSampleData(page, baseURL) {
  await page.goto(`${baseURL}/checklist.html`);
  if (await page.locator('.tbx-list .tbx-row').count() === 0) {
    // The to-do form sits in a modal (list page template).
    for (const title of ['Review PR schema compare', 'Chuẩn bị báo cáo tuần', 'Fix bug login Jira']) {
      await page.click('[data-list-new]');
      await page.fill('#todo-title', title);
      await Promise.all([page.waitForNavigation(), page.click('[data-todo-form-submit]')]);
    }
  }
  await page.goto(`${baseURL}/quick-links.html`);
  if (await page.locator('[data-link-row]').count() === 0) {
    // The link form sits in a modal too.
    for (const [title, url, group] of [['Jira', 'https://jira.example.local', 'Work'], ['GitHub', 'https://github.com', 'Dev']]) {
      await page.click('[data-list-new]');
      await page.fill('#link-url', url);
      await page.fill('#link-title', title);
      await page.fill('#link-group', group);
      await Promise.all([page.waitForNavigation(), page.click('[data-link-form-submit]')]);
    }
  }
}

// "Files & folders": adds FILES_ROOT as a root (once) and opens one file so the page has content.
async function addFilesRoot(page, baseURL) {
  await page.goto(`${baseURL}/files.html`, { waitUntil: 'networkidle' });
  const added = await page.evaluate(async (folder) => {
    const config = JSON.parse(document.getElementById('files-config')?.textContent || 'null');
    if (!config) return 'no access';
    const roots = await (await fetch(config.urls.roots)).json();
    if (roots.data.some((r) => r.path === folder)) return 'present';
    const answer = await (await fetch(config.urls.addRoot, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', RequestVerificationToken: config.token },
      body: JSON.stringify({ path: folder })
    })).json();
    return answer.success ? 'added' : answer.message;
  }, FILES_ROOT);
  if (added !== 'added' && added !== 'present') {
    throw new Error(`Could not add ${FILES_ROOT} as a root for the Files page: ${added}`);
  }

  // Open the first Markdown file: the page remembers its tabs in this browser, so every
  // viewport (the phone one too, where the tree is folded away) shows it.
  await page.reload({ waitUntil: 'networkidle' });
  await page.locator('.fx-tree [role="treeitem"] .fx-node-name', { hasText: /\.md$/ }).first().click();
  await page.waitForSelector('.fx-md');
  await page.waitForTimeout(500);
}

async function signInJira(page, baseURL) {
  await page.goto(`${baseURL}/Identity/Account/Login`);
  // The web copy shows the Jira panel only, without the switch.
  if (await page.locator('[data-login-switch="jira"]').count()) {
    await page.click('[data-login-switch="jira"]');
  }
  await page.fill('#jira-base-url', 'https://jira.fake.local');
  await page.fill('#jira-username', 'ui.check');
  await page.fill('#jira-password', 'not-used');
  await Promise.all([page.waitForLoadState('networkidle'), page.click('[data-login-panel="jira"] button[type="submit"]')]);
  if (page.url().includes('/Account/Login')) {
    throw new Error('Jira sign-in failed. Start the app with ASPNETCORE_ENVIRONMENT=Development and Jira__UseFakeData=true, or unset TBX_UI_JIRA.');
  }
}

// A desktop signs its owner in by itself: only its Jira connection is saved (Settings), and one AI
// connection added so the tab has content. Both need the fake data flags of README.md.
async function prepareDesktop(page, baseURL) {
  await page.goto(`${baseURL}/settings.html`, { waitUntil: 'networkidle' });
  await page.fill('#jira-base-url', 'https://jira.fake.local');
  await page.fill('#jira-username', 'ui.check');
  await page.fill('#jira-secret', 'not-used');
  await Promise.all([page.waitForNavigation(), page.click('[data-settings-jira] button[type="submit"]')]);
  await page.goto(`${baseURL}/catalogs.html`, { waitUntil: 'networkidle' });
  const added = await page.evaluate(async () => {
    const config = JSON.parse(document.getElementById('ai-connections-config')?.textContent || 'null');
    if (!config) return 'no AI tab';
    const post = async (url, body) => (await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', RequestVerificationToken: config.token },
      body: JSON.stringify(body)
    })).json();
    const state = await (await fetch(config.urls.state)).json();
    if (!state.data.connections.length) {
      const answer = await post(config.urls.connection, { name: 'Claude', kind: 'anthropic', model: 'claude-opus-5-6', effort: 'medium', secret: 'made-up-key' });
      if (!answer.success) return answer.message;
    }
    // The assistant shows each step first: the state its page is checked in.
    await post('/Ai/Assistant/Auto', { enabled: false });
    // On, so the Jira screens show their AI buttons.
    const on = await post(config.urls.enabled, { enabled: true });
    return on.success ? '' : on.message;
  });
  if (added) {
    throw new Error(`Desktop preparation failed: ${added}. Start the app with --desktop, Jira__UseFakeData=true and Ai__UseFakeData=true.`);
  }
  // A new data folder knows no workflow yet, and without one the Workflow page lists nothing.
  await page.goto(`${baseURL}/workflow.html`, { waitUntil: 'networkidle' });
  if (await page.locator('[data-wf-sync-now]').count()) {
    await page.click('[data-wf-sync-now]');
    await page.waitForSelector('[data-wf-list] [data-wf-key]', { timeout: 60_000 });
  }
  // AI work: a made-up workspace. The first visit reads the statuses from the sample Jira by itself.
  writeAgentWorkSample(AGENT_WORK);
  await page.goto(`${baseURL}/ai-work.html`, { waitUntil: 'networkidle' });
  const refused = await page.evaluate(async (folder) => {
    const config = JSON.parse(document.getElementById('agent-work-config')?.textContent || 'null');
    if (!config) return 'no AI work page';
    const answer = await (await fetch('/AgentWork/Folder', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', RequestVerificationToken: config.token },
      body: JSON.stringify({ path: folder })
    })).json();
    return answer.success ? '' : answer.message;
  }, AGENT_WORK);
  if (refused) {
    throw new Error(`The sample workspace of the AI work page was refused: ${refused}`);
  }
  await page.goto(`${baseURL}/ai-work.html`, { waitUntil: 'networkidle' });
  await page.waitForSelector('[data-aw-filter="closed"]:not(.is-zero)');
  await sendAgentSessions(page, AGENT_WORK);
  await startAgentRuns(page);
}

module.exports = async (config) => {
  const baseURL = config.projects[0].use.baseURL;
  fs.mkdirSync(OUT, { recursive: true });
  const browser = await chromium.launch();
  try {
    // The web copy has no local accounts (App__Mode=Web): only the Jira sign-in is prepared.
    if (!WEB_MODE && !DESKTOP_MODE) {
      const local = await browser.newContext({ locale: 'vi-VN' });
      // Sample data is entered on plain pages, not inside the kept-screens shell.
      await local.addCookies([{ name: 'toolbox.keepAlive', value: 'off', url: baseURL }]);
      const page = await local.newPage();
      if (!(await signInLocal(page, baseURL)) && !(await register(page, baseURL))) {
        throw new Error(`Could not sign in or register ${EMAIL} at ${baseURL}. Is the app running?`);
      }
      await seedSampleData(page, baseURL);
      if (FILES_ROOT) {
        await addFilesRoot(page, baseURL);
      }
      await local.storageState({ path: LOCAL_STATE });
    }

    if (INCLUDE_JIRA) {
      const jira = await browser.newContext({ locale: 'vi-VN' });
      await jira.addCookies([{ name: 'toolbox.keepAlive', value: 'off', url: baseURL }]);
      await (DESKTOP_MODE ? prepareDesktop : signInJira)(await jira.newPage(), baseURL);
      await jira.storageState({ path: JIRA_STATE });
    }
  } finally {
    await browser.close();
  }
};
