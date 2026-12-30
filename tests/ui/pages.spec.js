// Checks every main screen against the measurable parts of the UI Standard in AGENTS.md:
// browser console errors, horizontal overflow, form controls without a label, text smaller
// than 12px, and a full-page screenshot compared with the baseline.
//
// Ratchet: "npm run baseline" records the current finding counts per page and viewport next
// to the screenshots. A normal run fails only when a count goes UP compared with that record,
// so known problems do not hide new ones. Without a recorded baseline, any finding fails.
// Failures are soft, so one run reports every finding instead of stopping at the first one.
const fs = require('fs');
const path = require('path');
const { test, expect } = require('@playwright/test');
const { OUT, LOCAL_STATE, JIRA_STATE, INCLUDE_JIRA, WEB_MODE, DESKTOP_MODE, FILES_ROOT } = require('./settings');

const ANONYMOUS_PAGES = [
  { name: 'login', path: '/Identity/Account/Login' },
  { name: 'register', path: '/Identity/Account/Register' }
];

const LOCAL_PAGES = [
  { name: 'dashboard', path: '/dashboard.html' },
  { name: 'activity', path: '/activity.html' },
  { name: 'notes', path: '/notes.html' },
  { name: 'checklist', path: '/checklist.html' },
  { name: 'focus-timer', path: '/focus-timer.html' },
  { name: 'quick-links', path: '/quick-links.html' },
  { name: 'prompt-templates', path: '/prompt-templates.html' },
  { name: 'text-compare', path: '/text-compare.html' },
  { name: 'code-playground', path: '/code-playground.html' },
  { name: 'schema-compare', path: '/schema-compare.html' },
  { name: 'sql-profiler', path: '/sql-profiler.html' },
  { name: 'component', path: '/component.html' },
  { name: 'demo-kendo', path: '/demo-kendo.html' },
  { name: 'tabulator-demo', path: '/tabulator-demo.html' },
  { name: 'privacy', path: '/privacy.html' },
  { name: 'backup-sync', path: '/backup-sync.html' },
  { name: 'account-profile', path: '/Identity/Account/Manage' },
  { name: 'account-email', path: '/Identity/Account/Manage/Email' },
  { name: 'account-password', path: '/Identity/Account/Manage/ChangePassword' },
  { name: 'access-denied', path: '/statistics.html' },
  // The kept-screens shell (sidebar, header, strip of open screens) around Notes.
  { name: 'screens', path: '/notes.html', screens: true }
];

// "Files & folders" needs an allowed account and a root (TBX_UI_FILES_ROOT); global-setup.js
// adds the root and opens its first Markdown file, which the page then shows again.
const FILES_PAGES = [
  { name: 'files', path: '/files.html' }
];

// The web copy (TBX_UI_MODE=web): Jira screens plus the focus timer, which only counts there,
// and Compare text and the Code playground, which run in the browser.
const WEB_EXTRA_PAGES = [
  { name: 'focus-timer', path: '/focus-timer.html' },
  { name: 'text-compare', path: '/text-compare.html' },
  { name: 'code-playground', path: '/code-playground.html' }
];

// The desktop (TBX_UI_MODE=desktop): its Settings page, Backup and sync (not linked), the AI connections tab of Catalogs and an AI preview on two Jira screens.
const DESKTOP_EXTRA_PAGES = [
  { name: 'settings', path: '/settings.html' },
  { name: 'backup-sync', path: '/backup-sync.html' },
  { name: 'jira-catalogs-ai', path: '/catalogs.html', click: '#jc-tab-ai' },
  { name: 'jira-catalogs-ai-dialog', path: '/catalogs.html', click: ['#jc-tab-ai', '[data-ai-add]:not([disabled])'] },
  { name: 'jira-catalogs-ai-mcp-dialog', path: '/catalogs.html', click: ['#jc-tab-ai', '[data-ai-mcp-add]:not([disabled])'] },
  { name: 'jira-assistant', path: '/assistant.html' },
  { name: 'jira-assistant-step', path: '/assistant.html', click: ['[data-as-example]', '[data-as-open] .ai-preview-title'] },
  { name: 'jira-assistant-answer', path: '/assistant.html', click: ['[data-as-example]', '[data-as-open] button', '.as-answer'] },
  // AI work, on the made-up workspace of agent-work-sample.js.
  { name: 'ai-work', path: '/ai-work.html' },
  { name: 'ai-work-decisions', path: '/ai-work.html?key=VLUM-118' },
  { name: 'ai-work-answer', path: '/ai-work.html?key=VLUM-118', click: ['#aw-answer-DEC-02-yes', '#aw-answer-DEC-01-other'] },
  { name: 'ai-work-result', path: '/ai-work.html?key=HUFI-109', click: '[data-aw-act^="fail:"]' },
  { name: 'ai-work-scope', path: '/ai-work.html?key=GDUM-115' },
  { name: 'ai-work-changes', path: '/ai-work.html?key=DNTUM-112', click: '[data-aw-tab="changes"]' },
  { name: 'ai-work-files', path: '/ai-work.html?key=VLUM-103', click: '[data-aw-tab="docs"]' },
  { name: 'ai-work-make', path: '/ai-work.html?key=VLUM-157', click: '[data-aw-act="make"]' },
  { name: 'ai-work-settle', path: '/ai-work.html?key=VLUM-187', click: '[data-aw-act="settle"]' },
  { name: 'ai-work-ai', path: '/ai-work.html?key=DNTUM-112', click: '[data-aw-tab="ai"]' },
  { name: 'ai-work-run-asks', path: '/ai-work.html?key=VLUM-106' },
  { name: 'ai-work-run-outside', path: '/ai-work.html?key=HUFI-121' },
  { name: 'ai-work-from', path: '/ai-work.html', click: ['[data-aw-from]', '#aw-from-modal input[value="jql"]'] },
  { name: 'ai-work-new', path: '/ai-work.html', click: ['[data-aw-filter="new"]', '[data-aw-list] [data-aw-pick]'] },
  { name: 'ai-work-subtasks', path: '/ai-work.html?key=VLUM-118', click: '[data-aw-tab="subtasks"]' },
  { name: 'ai-work-approve', path: '/ai-work.html?key=GDUM-115', click: '[data-aw-act="approve"]' },
  { name: 'ai-work-connect', path: '/ai-work.html', click: ['[data-aw-hook]', '[data-aw-hook-body] summary'] },
  { name: 'ai-work-board', path: '/ai-work.html', click: '[data-aw-view="board"]' },
  { name: 'ai-work-setup', path: '/ai-work.html', click: ['[data-aw-folder]', '.aw-setup-result > details > summary'] },
  { name: 'ai-work-six-approve', path: '/ai-work.html?key=VLUM-127', click: '[data-aw-act="approve"]' },
  { name: 'ai-work-six-mismatch', path: '/ai-work.html?key=GDUM-136' },
  { name: 'ai-work-three-result', path: '/ai-work.html?key=VLUM-157' },
  { name: 'ai-work-proposed', path: '/ai-work.html?key=VLUM-157', click: '[data-aw-tab="subtasks"]' },
  { name: 'ai-work-compare', path: '/ai-work.html', click: ['[data-aw-view="compare"]', '[data-aw-compare] summary'] },
  { name: 'jira-requests-ai', path: '/requests.html', click: ['[data-rq-id]', '[data-ai-summary-slot] .ai-only'] },
  { name: 'jira-workflow-ai', path: '/workflow.html', click: ['[data-wf-list] [data-wf-key]', '[data-ai-summary-slot] .ai-only'] }
];

const JIRA_PAGES = [
  // Statistics has figures only after a sync, so the first entry presses the button.
  { name: 'jira-dashboard', path: '/statistics.html', click: '[data-jd-sync]' },
  { name: 'jira-dashboard-year', path: '/statistics.html?periodType=year' },
  { name: 'jira-dashboard-list', path: '/statistics.html?periodType=year', click: '[data-jd-kpis] [data-metric="open"]' },
  // Task management shows nothing until the first sync.
  { name: 'jira-today-empty', path: '/tasks.html' },
  { name: 'jira-today', path: '/tasks.html', click: '[data-td-sync]' },
  { name: 'jira-search', path: '/search.html' },
  { name: 'jira-search-results', path: '/search.html?q=HUFI-271' },
  { name: 'jira-catalogs', path: '/catalogs.html' },
  { name: 'jira-catalogs-settings', path: '/catalogs.html', click: '#jc-tab-settings' },
  { name: 'jira-requests', path: '/requests.html' },
  // The detail of an issue, shared by these screens: a subtask with its parent's files and comments.
  { name: 'jira-requests-detail', path: '/requests.html', click: ['.rq-row.is-pending', '[data-iv-tab="parent"]'] },
  { name: 'jira-requests-picture', path: '/requests.html', click: ['.rq-row.is-pending', '[data-iv-tab="parent"]', '.iv-thumb'] },
  { name: 'jira-requests-sheet', path: '/requests.html', click: ['.rq-row.is-doing:has-text("HUFI-271")', '[data-iv-tab="parent"]', '.iv-file:has-text(".xlsx")'] },
  { name: 'jira-schedule', path: '/schedule.html' },
  { name: 'jira-schedule-detail', path: '/schedule.html', click: ['[data-sch-card]:not([data-sch-card^="parent:"]):visible', '[data-iv-tab="parent"]'] },
  { name: 'jira-tree', path: '/project-tree.html?project=NTTM' },
  { name: 'jira-tree-branch', path: '/project-tree.html?project=NTTM', click: '.jt-table tbody tr [data-jt-open]' },
  { name: 'jira-workflow', path: '/workflow.html' }
];

// Elements whose content changes with the clock or the weather service.
const VOLATILE = '[data-current-time], [data-current-date], [data-current-weather]';

function writeJson(file, value) {
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, JSON.stringify(value, null, 2));
}

function fixedLocalMorning() {
  // Keep today's date (the Jira sample data is relative to today) but pin the hour, so the
  // time-of-day background is the same on every run.
  const now = new Date();
  now.setHours(10, 0, 0, 0);
  return now;
}

async function collectFindings(page) {
  return page.evaluate(() => {
    const isVisible = (el) => {
      const style = getComputedStyle(el);
      return style.visibility !== 'hidden' && style.display !== 'none' && el.getClientRects().length > 0;
    };
    const describe = (el) => {
      const id = el.id ? `#${el.id}` : '';
      const cls = el.classList.length ? `.${[...el.classList].slice(0, 2).join('.')}` : '';
      const name = el.getAttribute('name') ? `[name="${el.getAttribute('name')}"]` : '';
      return `${el.tagName.toLowerCase()}${id}${cls}${name}`;
    };

    const doc = document.documentElement;
    const overflowX = Math.max(0, doc.scrollWidth - doc.clientWidth);

    const skipTypes = new Set(['hidden', 'submit', 'button', 'reset', 'image']);
    const unlabeled = [...document.querySelectorAll('input, select, textarea')]
      .filter((el) => !skipTypes.has((el.getAttribute('type') || '').toLowerCase()))
      .filter(isVisible)
      .filter((el) => !(el.labels && el.labels.length)
        && !el.getAttribute('aria-label')
        && !el.getAttribute('aria-labelledby')
        && !el.getAttribute('title'))
      .map(describe);

    const smallText = [];
    for (const el of document.body.querySelectorAll('*')) {
      const ownText = [...el.childNodes]
        .filter((n) => n.nodeType === Node.TEXT_NODE)
        .map((n) => n.textContent.trim())
        .join(' ')
        .trim();
      if (!ownText || !isVisible(el)) continue;
      const size = parseFloat(getComputedStyle(el).fontSize);
      if (size < 12) smallText.push(`${describe(el)} ${size}px "${ownText.slice(0, 40)}"`);
    }

    return { overflowX, unlabeled, smallText };
  });
}

function definePages(pages, storageState) {
  for (const target of pages) {
    test(target.name, async ({ page, baseURL }, testInfo) => {
      const theme = testInfo.project.metadata.theme || 'light';
      const consoleErrors = [];
      page.on('pageerror', (error) => consoleErrors.push(`pageerror: ${error.message}`));
      page.on('console', (message) => {
        if (message.type() !== 'error') return;
        const source = message.location().url || '';
        // Failures of external services (for example the weather API) are environment noise.
        if (source && baseURL && !source.startsWith(baseURL)) return;
        consoleErrors.push(`console: ${message.text()}`);
      });

      await page.clock.setFixedTime(fixedLocalMorning());
      await page.addInitScript((value) => {
        try {
          localStorage.setItem('toolbox.theme', value);
          localStorage.setItem('toolbox.sidebar', 'expanded');
        } catch { /* storage can be blocked; the page must still render */ }
      }, theme);

      // Each page is checked as a plain page; the "screens" entry checks the kept-screens shell
      // around one (Infrastructure/Web/ScreenFrames.cs), whose screens run in frames.
      await page.context().addCookies([{ name: 'toolbox.keepAlive', value: target.screens ? 'on' : 'off', url: baseURL }]);
      await page.goto(target.path, { waitUntil: 'networkidle' });
      if (target.click) {
        for (const selector of [].concat(target.click)) {
          await page.click(selector);
          await page.waitForLoadState('networkidle');
        }
      }
      await page.waitForTimeout(800);

      const findings = await collectFindings(page);
      const result = { page: target.name, url: page.url(), project: testInfo.project.name, consoleErrors, ...findings };
      const counts = {
        consoleErrors: consoleErrors.length,
        overflowX: findings.overflowX > 1 ? findings.overflowX : 0,
        unlabeled: findings.unlabeled.length,
        smallText: findings.smallText.length
      };
      writeJson(path.join(OUT, 'findings', testInfo.project.name, `${target.name}.json`), { ...result, counts });
      await testInfo.attach('findings', { body: JSON.stringify(result, null, 2), contentType: 'application/json' });

      const baselineFile = path.join(OUT, 'baseline', testInfo.project.name, `${target.name}.findings.json`);
      const updating = ['all', 'changed'].includes(testInfo.config.updateSnapshots);
      if (updating) {
        writeJson(baselineFile, counts);
      }
      const allowed = fs.existsSync(baselineFile)
        ? JSON.parse(fs.readFileSync(baselineFile, 'utf8'))
        : { consoleErrors: 0, overflowX: 0, unlabeled: 0, smallText: 0 };

      expect.soft(counts.consoleErrors, `browser console errors (baseline ${allowed.consoleErrors}): ${consoleErrors.slice(0, 3).join(' | ')}`).toBeLessThanOrEqual(allowed.consoleErrors);
      expect.soft(counts.overflowX, `horizontal overflow px (baseline ${allowed.overflowX})`).toBeLessThanOrEqual(allowed.overflowX);
      expect.soft(counts.unlabeled, `form controls without a label (baseline ${allowed.unlabeled}): ${findings.unlabeled.slice(0, 5).join(' | ')}`).toBeLessThanOrEqual(allowed.unlabeled);
      expect.soft(counts.smallText, `text smaller than 12px (baseline ${allowed.smallText}): ${findings.smallText.slice(0, 5).join(' | ')}`).toBeLessThanOrEqual(allowed.smallText);
      await expect.soft(page).toHaveScreenshot(`${target.name}.png`, { fullPage: true, mask: [page.locator(VOLATILE)] });
    });
  }
}

test.describe('anonymous', () => {
  test.skip(DESKTOP_MODE, 'A desktop has no sign-in pages.');
  test.use({ storageState: { cookies: [], origins: [] } });
  // The web copy has no registration page.
  definePages(WEB_MODE ? ANONYMOUS_PAGES.filter((x) => x.name !== 'register') : ANONYMOUS_PAGES);
});

test.describe('local account', () => {
  test.skip(WEB_MODE || DESKTOP_MODE, 'The web copy and a desktop have no local accounts.');
  test.use({ storageState: WEB_MODE || DESKTOP_MODE ? { cookies: [], origins: [] } : LOCAL_STATE });
  definePages(FILES_ROOT ? [...LOCAL_PAGES, ...FILES_PAGES] : LOCAL_PAGES);
});

test.describe('jira account (fake data)', () => {
  test.skip(!INCLUDE_JIRA, 'Set TBX_UI_JIRA=1 and run the app with Jira__UseFakeData=true to include Jira screens.');
  test.use({ storageState: INCLUDE_JIRA ? JIRA_STATE : { cookies: [], origins: [] } });
  definePages([...JIRA_PAGES, ...(WEB_MODE ? WEB_EXTRA_PAGES : []), ...(DESKTOP_MODE ? DESKTOP_EXTRA_PAGES : [])]);
});
