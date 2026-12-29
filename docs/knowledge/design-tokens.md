---
title: "Design tokens"
read_when: "writing or changing a stylesheet, a colour, a size, an icon, the logo or the app shell"
paths:
  - "src/ToolboxWeb.Web/Content/css/**"
  - "src/ToolboxWeb.Web/Content/brand/**"
  - "docs/brand/**"
  - "tools/lucide/**"
  - "src/ToolboxWeb.Web/Content/js/split-pane.js"
  - "src/ToolboxWeb.Web/Views/Shared/_Layout.cshtml"
  - "src/ToolboxWeb.Web/Views/Shared/_Splitter.cshtml"
---

# Design tokens

Approved by the owner on 2026-10-21 (`docs/DESIGN_DECISIONS.md`). They live in `Content/css/tokens.css`, the only stylesheet that declares raw color values for the app. How to use them:

- Read the variables (`var(--accent)`, `var(--space-3)`, …). Older page variables (`--ui-*`, `--nv-*`, `--sc-*`) are aliases onto them; do not add new aliases.
- Note format colours are tokens too: `--format-text`, `--format-js`, `--format-css`, `--format-json`, `--format-xml`, `--format-link`, `--format-server`, `--format-checklist`, `--format-mixed`, plus `--state-review` and `--state-high` for checklist rows (light and dark values in `tokens.css`).
- `--preview-canvas` (white in both themes): the code playground's result frame, like a real browser page.
- Code colours for highlighted code (text compare, code playground editor): `--syntax-keyword`, `--syntax-string`, `--syntax-comment`, `--syntax-number`, `--syntax-type`, `--syntax-attr`, `--syntax-title` (light and dark).
- Derived tokens in the same file: `--accent-tint`, `--success-tint`, `--warning-tint`, `--danger-tint`, `--line-strong`, `--hover`, `--focus-ring`, `--shadow`, `--shadow-popup`, `--on-danger`.

## Shared building blocks and icons

- Shared building blocks are in `Content/css/components.css` (`.tbx-panel`, `.tbx-toolbar`, `.tbx-list`/`.tbx-row`, `.tbx-pill`, `.tbx-chip`, `.tbx-field`, `.tbx-search`, `.tbx-segmented` for every choice between two to four views or states, `.tbx-tabs` for open documents or lists on top of a block, `.tbx-splitter` between two columns, `.tbx-steps`/`.tbx-step` for 1-2-3 flows, `.tbx-sidepanel`, `.tbx-empty`, `.tbx-error-state`, `.tbx-skeleton`). A splitter is `<partial name="_Splitter" />` in a grid of three columns plus one call of `Toolbox.splitPane` (`Content/js/split-pane.js`), which remembers the width per screen (`toolbox.split.<screen>`). What the tables of Jira issues share is in `Content/css/jira-shared.css`, loaded by the pages that have one; `site.css` holds the app shell, sign-in and account pages only. Empty states use `Views/Shared/_EmptyState.cshtml` with `EmptyStateViewModel`.
- Icons: `<tbx-icon name="search" />` (add `label="…"` when the icon stands alone). Markup built in the browser uses `Toolbox.icon(name, size)` from `site.js`. The sprite only holds the names in `tools/lucide/icons.txt`; to add one, add the name and rebuild with `tools/lucide/build-sprite.py`.

## Values

- **Accent** (owner's choice). Use each token only for its listed purpose; the brand shades are too light for text in light mode.

  | Token | Light | Dark | Use |
  |---|---|---|---|
  | `--accent-brand` | `#4B87BB` | `#8ED3F2` | decoration only: charts, progress bars, logo, accent borders |
  | `--accent` | `#417BAD` | `#8ED3F2` | primary buttons, links, focus outline |
  | `--accent-strong` | `#3A6E9B` | `#9FDAF4` | text on accent tints (status pills, active nav, selected chips); primary button hover |
  | `--on-accent` | `#FFFFFF` | `#0E1014` | text on accent-filled buttons |

- **Neutrals and status:**

  | Token | Light | Dark |
  |---|---|---|
  | `--bg` | `#F7F8FA` | `#0E1014` |
  | `--surface` | `#FFFFFF` | `#15181E` |
  | `--surface-2` | `#F2F4F7` | `#1C2028` |
  | `--line` | `#E3E6EB` | `#2A2F39` |
  | `--text` | `#16181D` | `#E8EAEE` |
  | `--muted` | `#5B6270` | `#A2A9B6` |
  | `--success` | `#15803D` | `#4ADE80` |
  | `--warning` | `#B45309` | `#FBBF24` |
  | `--danger` | `#C62828` | `#F87171` |

  Status tints are the status color mixed 12–14% into the surface with `color-mix()`, never a new literal.
- **Type:** Inter, self-hosted from `@fontsource/inter` (SIL OFL 1.1), weights 400/500/600 (700 for the logo only).
  - Sizes in rem: `--text-xs` 12px, `--text-sm` 13px, `--text-md` 14px, `--text-lg` 16px, `--text-xl` 20px, `--text-2xl` 24px.
  - Nothing smaller than 12px.
- **Spacing:** `--space-1…6` = 4/8/12/16/24/32px.
- **Radius:** 4px (`--radius-pill`: status pills, count badges, and any block inside a control, such as the picked items of a MultiSelect), 6px (`--radius-control`, `--radius-chip`: buttons, inputs, filter chips), 8px (panels). No block that holds text is fully round (owner decision 2026-12-24); `--radius-round` (999px) is for progress bars and dots only.
- **Sizes:** list row 36px by default, 44px when the person picks roomy rows (account page or Ctrl+K, `data-density` on `<html>`, kept in `toolbox.density`): a row takes `--row-height`, a row of more lines `--row-pad` above and below, a tree `--row-height-tree`, never a number; a script that places rows itself listens to `toolbox:density-changed`. Others: form input 38px, button 34px, header 48px, sidebar 232px. `--header-height` is 0 inside a kept screen's frame, so use it only to subtract the app's top bar; a panel or side panel header uses `--panel-header-height` (48px).
- **Breakpoints:** 600 / 900 / 1200px, written `max-width: 599.98px` / `899.98px` / `1199.98px` or `min-width: 600px` / `900px` / `1200px` (1600px only where the widest screens need it). List beside detail starts at 900px on every screen.
- **Icons:** Lucide (ISC), only the icons actually used, as an SVG sprite under `Content/vendor/lucide/`. Kendo font icons only inside Kendo widgets.
- **Controls:** Bootstrap, Tabulator, and Kendo UI Core limited to DatePicker, ComboBox, MultiSelect, AutoComplete, NumericTextBox, Notification. Charts use ECharts (first used on the Jira Dashboard). Excel export uses SheetJS, loaded on demand. FullCalendar and Quill are wired only when a screen needs them.

## App shell, time and formats

- **App shell:**
  - Sidebar icons stand on a tile in the colour of their group (`--nav-jira`, `--nav-personal`, `--nav-tools`), the one place where a colour names a group; the group's name folds it, and the Jira group has the sections Daily / Follow / Support (`AppNavItem.Section`; owner decision 2026-12-25).
  - Sidebar groups JIRA / CÁ NHÂN / CÔNG CỤ / DEV (CÔNG CỤ, "Tools", was "CÔNG CỤ DB" until 2026-11-19). DEV shows only in Development or for an authorized role.
  - 48px header with breadcrumb and page actions. Theme, language and sign-out live in the avatar menu.
  - Pages before sign-in (sign-in, register): no sidebar; the header shows the brand, clock, weather, language and theme; the animated weather background is always on (owner decision 2026-10-21, `DESIGN_DECISIONS.md` 2.H).
  - Inside the app: the header also shows the clock and weather (`_EnvironmentSummary`); the animated background is an opt-in setting on the account page, off by default. The browser asks for location once, for the weather.
  - The avatar menu trigger shows the profile photo plus the user's initials; without a photo, the initials sit in the circle.
  - First visit follows the OS light/dark preference; after that the user's choice is remembered.
- **Time and formats:** one `App:TimeZone` setting (default `Asia/Ho_Chi_Minh`), used by the server and the client clock. Formats follow the UI culture (`vi-VN`: `dd/MM/yyyy`, `HH:mm`, `17,5`).

## Logo

- Logo: `docs/brand/README.md`. In the app use `Content/brand/toolkit-mark.svg` (sidebar, sign-in header, SVG favicon) and `Content/favicon.ico`; do not draw the mark in CSS or change its colors.

## Checks

- Stylesheet change: `node --test tests/js/css-rules.test.js` passes (colours, text sizes, breakpoints, focus rings, splitters). Its exceptions may shrink, never grow.
