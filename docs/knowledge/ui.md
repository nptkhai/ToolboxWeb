---
title: "User interface"
read_when: "any change of what people see: a view, a page script, a stylesheet, a control, a shortcut"
paths:
  - "src/ToolboxWeb.Web/Views/**"
  - "src/ToolboxWeb.Web/Areas/Identity/Pages/**/*.cshtml"
  - "src/ToolboxWeb.Web/Content/js/**"
  - "src/ToolboxWeb.Web/Content/css/**"
  - "src/ToolboxWeb.Web/Infrastructure/TagHelpers/**"
  - "src/ToolboxWeb.Web/ViewModels/AppNavigation.cs"
---

# User interface

Also read: [design-tokens](design-tokens.md), [kept-screens](kept-screens.md).

## UI Standard

- Review findings and the agreed roadmap live in `docs/UI_UX_REVIEW.md` (section 10 is the official order of work). Follow that order unless the owner says otherwise.
- Design direction: inspired by Linear's principles, not a copy of it.
  - Neutral surfaces with one accent color; color is reserved for status, priority, and feedback.
  - Dense lists, roomy forms.
  - Calm empty states and subtle motion.
  - Keyboard-friendly.
  - Concrete values were approved on 2026-10-21 and are listed in [design-tokens](design-tokens.md). The reasons are in `docs/DESIGN_DECISIONS.md`.
- Reference screen: `Views/Notes/Index.cshtml` (toolbar + search + primary action + empty state + modal confirm). New or reworked list screens follow its structure. The reusable form of that structure is the list page template in `docs/LIST_PAGE_TEMPLATE.md` (`_ListToolbar`, `_FilterChips`, `.tbx-list` rows, `_EmptyState`, a `data-list-modal` form, `Content/js/list-page.js`); the to-do list is its first user.
- Rules that apply now:
  - **Colors:** do not add new hex, rgb, or hsl color literals in CSS or inline styles. Reuse the CSS variables in `:root`. If a needed color does not exist, add one variable to `:root` (light and dark) instead of a literal.
  - **One primary button style** across the app. Destructive actions use the danger style.
  - **One page title per screen,** rendered by the layout topbar. Do not repeat it as an `<h1>` inside the content.
  - **Forms:** every input, select, and textarea has a visible `<label>`. Placeholders are examples only, never the label. Reserve space for validation messages so the layout does not jump.
  - **Confirmation:** every delete, and every write to an external system (Jira, SQL Server), asks for confirmation in a Bootstrap modal that names the item. Buttons must not say "Save" when nothing is persisted; say "Apply" and show an unsaved-changes state instead.
  - **States:** every list or data area has an empty state (icon + one sentence + primary action when relevant), a loading state, and an error state.
  - **Readability:** text never sits directly on the decorative background; it sits on a surface. Minimum font size is 12px. Body text contrast is at least 4.5:1 in light and dark themes.
  - **Navigation:** the current page is marked in the sidebar with an active class and `aria-current="page"`.
  - **Language:** user-facing text comes from localization keys in both `vi-VN.json` and `en-US.json`. Do not mix Vietnamese and English inside one label. Keep developer jargon (source, bundle, input file, grid) out of user-facing text.
  - **Numbers and dates** follow the current UI culture (`17,5` in `vi-VN`). Use one date format per culture across the app: `DisplayFormatExtensions` (`ToDisplayDate`, `ToDisplayAppDateTime`, `ToDisplayNumber`, `ToDisplayHours`) on the server and `Toolbox.format` (`Content/js/format.js`) in the browser. "Today" and stored UTC times go through `AppClock` (`App:TimeZone`), never `DateTime.Today`/`DateTime.Now` for anything the user sees.
  - **Terms:** Jira and DB vocabulary follows `docs/GLOSSARY.md` (which Jira words stay as they are, which are translated).
  - **Third-party widgets:** Kendo and Tabulator widgets must look like native app controls. Style them through `Content/css/vendor-sync.css` using the shared variables, not per page.
  - **Responsive:** every changed screen works at 1440px and 390px wide, with no horizontal page scroll, in light and dark themes.

## Libraries

- Bootstrap is the default base UI layer.
- Kendo UI Core is the widget layer used when richer client behavior is needed.
- Tabulator is the editable grid solution currently in use.
- Asset-present libraries such as `FullCalendar` and `Quill` should be treated as available assets, not automatically as wired, supported live integrations. SheetJS is used for Excel export and to show attached Excel files, and is loaded only then.
- For Kendo UI Core, only live-use widgets that are confirmed usable in the current local bundle.
- If a Kendo widget is missing from the current bundle, use a catalog note or fallback pattern instead of initializing it blindly.
- Shared frontend controls must be instance-scoped. Do not rely on global IDs or one-off selectors when the same control can appear multiple times on one screen.
- For reusable upload-like controls, keep JavaScript queries relative to the control root and require unique `InputName` and removed-state field names per instance so add, update, and delete flows do not leak across controls.

## Charts

- Charts use Apache ECharts through `Content/js/charts.js` (`ToolboxCharts.create(el, build)`): `build(tokens)` returns the ECharts option with colors read from `tokens.css`, and the chart redraws itself on a theme change and resizes with its box.
- `ToolboxCharts.toPng(chart)` paints a chart onto a canvas for a PNG download (the font family is written with single quotes, so the SVG stays valid).
- A chart's own `tooltip` is laid over the shared one, so it keeps the token colors.
- Do not call `echarts.init` directly or put color literals in a chart option.

## Select boxes

- A `<select>` written in a view becomes a Kendo ComboBox with `data-select-box` (`Content/js/select-box.js`, loaded by `_KendoScripts`; the page also links the Kendo theme stylesheet).
- The `<select>` stays in the form: posting, reading `select.value`, its `change` event and CSS on `option:checked` work as before.
- From script, set it with `ToolboxSelect.set(select, value)` (never `select.value = …`, the box would not follow) and read `data-*` of the picked option with `ToolboxSelect.data(select)`.
- Pickers the Jira screens draw in the browser keep using `mover.list` / `mover.combo`.
- A ComboBox that must always hold a value never puts it back inside Kendo's `change` while the person is still in the emptied box (Kendo fires it 200 ms after the last key): check `ToolboxSelect.emptied(box)` there and restore in `ToolboxSelect.whenLeft(box, restore)`.
- Left as plain selects on purpose (owner decision 2026-12-24): the status of each row in a checklist note (one widget per row) and the two-option due box of the quick-add lines (overview, to-do list).

## Preferred Controls

- This is the current preferred control set for ToolboxWeb. Extend this list later if the control strategy changes.
- `Native Bootstrap Text Input` - `Bootstrap + HTML`
- `Native Textarea` - `Bootstrap + HTML`
- `Kendo AutoComplete` - `Kendo UI Core`
- `Native Checkbox` - `Bootstrap + HTML`
- `Kendo ComboBox` - `Kendo UI Core`
- `Kendo MultiSelect` - `Kendo UI Core`
- `Kendo DatePicker` - `Kendo UI Core`
- `Kendo NumericTextBox` - `Kendo UI Core`
- `Tabulator Grid Demo` - `Tabulator`
- `Chart` - `Apache ECharts` through `Content/js/charts.js`
- `Popup` - `Bootstrap Modal`
- `Bootstrap Tabs` - `Bootstrap`
- `Bootstrap Alerts` - `Bootstrap`
- `Accent color` - `Native color input` with `Bootstrap + HTML` wrapper
- Treat this as the main control set for new work. Do not assume bundle-missing widgets are part of the preferred set.

## Grid Convention Rules

- Center all header labels.
- Left-align text columns in the body.
- Right-align decimal or money columns in the body.
- Center-align the remaining body columns.
- Preserve these conventions in Tabulator demos and in any new table or grid-like UI unless the screen has an explicit exception.

## Keyboard shortcuts

- Keyboard shortcuts: `Content/js/shortcuts.js` (`Toolbox.keys`) is the only shortcut listener.
- Page scripts register with `Toolbox.keys.add({ keys, label, run, when, button, inInputs, inModal })` and use `Toolbox.keys.label(name)` for the shared words; do not add a `document` keydown listener for shortcuts.
- Registered shortcuts show in the `?` help dialog and in the page line (`<p class="tbx-shortcuts" data-shortcuts-line>`), and `button:` puts the key hint on that button.
- Reserved app-wide: Ctrl/⌘+K (palette), `?` (help), G then a letter (go to a page); list pages use `/` (search) and `N` (new) from `list-page.js`.

## Command palette

- Command palette (`Views/Shared/_CommandPalette.cshtml`, `Content/js/command-palette.js`): pages come from `AppNavigation`, commands are listed in the partial.
- A page adds its own commands while it is open with `Toolbox.palette.add({ id, label, icon, keywords, run })` (not kept among the recent picks); `Toolbox.palette.open()` opens it.
- A list page opens its create form on `?new=1`; the to-do list highlights `?focus=<id>` and the prompt page opens `?open=<id>`.
- Searching the user's own data goes through `IQuickSearchService` (`GET /Search/Mine`, filtered by `UserId`); a new kind of user data that people look for is added there.

## Static files

- Static files: link every local script and stylesheet with `asp-append-version="true"`; versioned URLs are cached for a year, unversioned files under `/vendor` and `/lib` for seven days (`Infrastructure/Web/StaticAssetDelivery.cs`).
- Only CSS, JS and SVG are compressed; do not add HTML or JSON responses to the compressed types.
- `Content/lib` keeps only the files the pages load plus their LICENSE files.

## Checks

- UI change: run the UI check in `tests/ui/` (see `tests/ui/README.md`) against a locally running app, and compare the screenshots with the previous baseline.
- New page: it is in `AppNavigation` (sidebar, palette, G letter), in `tests/ui/pages.spec.js`, and its shortcuts appear in the `?` help.
