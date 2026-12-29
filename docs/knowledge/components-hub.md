---
title: "Components hub"
read_when: "changing the Component, Kendo Demo or Tabulator Demo pages, or the status of a component"
paths:
  - "src/ToolboxWeb.Web/Views/Components/**"
  - "src/ToolboxWeb.Web/Views/DemoKendo/**"
  - "src/ToolboxWeb.Web/Views/TabulatorDemo/**"
  - "src/ToolboxWeb.Web/Views/Shared/_DemoCardHead.cshtml"
  - "src/ToolboxWeb.Web/ViewModels/ComponentCatalog.cs"
  - "src/ToolboxWeb.Web/Infrastructure/Security/DevToolsAccess.cs"
  - "src/ToolboxWeb.Web/Content/js/component-hub.js"
  - "src/ToolboxWeb.Web/Content/js/kendo-demo.js"
  - "src/ToolboxWeb.Web/Content/js/tabulator-demo.js"
  - "src/ToolboxWeb.Web/Content/css/component-hub.css"
  - "src/ToolboxWeb.Web/Content/css/dev-demo.css"
---

# Components hub

Also read: [ui](ui.md).

- Files: `src/ToolboxWeb.Web/Views/Components/Index.cshtml`, `_Foundations.cshtml`, `_Catalog.cshtml`; styles in `Content/css/component-hub.css`, catalog filter in `Content/js/component-hub.js`.
- The hub is the style guide for developers. It, `DemoKendo` and `TabulatorDemo` carry `[DevToolsOnly]`: open in Development or to the `Developer` role, 404 elsewhere. The sidebar DEV group uses the same check (`Infrastructure/Security/DevToolsAccess.cs`).
- `ViewModels/ComponentCatalog.cs` is the single source for component status and license. The catalog tab and every demo card pill (`<tbx-component-status key="…" />`) read it. When you add a demo or change a component's status, update the catalog, not the markup. Statuses: Usable (preferred control set), Available (shipped but not adopted), CommercialDependency, NotInKendoCore.
- The `Component` page is grouped by component family, not by library.
- The Kendo Demo and Tabulator Demo pages reuse the hub layout (`component-hub.css` plus `Content/css/dev-demo.css`); their scripts are `Content/js/kendo-demo.js` and `Content/js/tabulator-demo.js`. Every demo card starts with `Views/Shared/_DemoCardHead.cshtml` (`(key, title, description)`), which reads the status pill and note from `ComponentCatalog`.
- Add live demos only to the matching family tab. Do not place a demo in a nearby tab just because it reuses the same library.
- Family mapping:
  - `Foundations` (default tab): tokens, type, buttons, form field, pills, chips, list rows, empty/error/loading states, confirm, side panel, icons.
  - `Text Input`: text input, textarea, textbox-like inputs, autocomplete, combo box.
  - `Selection`: checkbox, select, dropdown list, multiselect, listbox, pick-list selection.
  - `Date, Time, Numeric`: date/time pickers, numeric input, slider, masked numeric/date-like input.
  - `Grid & Data List`: Tabulator grid, Kendo DataSource/ListView/Pager, list-data demos.
  - `Feedback & Popup`: alert, notification, validator, modal/window, tooltip, popup CRUD flows.
  - `Navigation & Layout`: menu, panelbar, splitter, layout and navigation demos.
  - `Catalog`: inventory, license and status only, not live demos.
- The Bootstrap CRUD popup demo belongs under `Feedback & Popup`.
- Its data target is the Tabulator demo inside `Grid & Data List`.
- Keep visible trigger IDs unique so JavaScript does not bind to hidden or duplicate nodes.

## Checks

- Kendo, Tabulator, or Components changes:
  - verify the widget really exists in the local bundle before marking it usable. A widget that is in the bundle but missing at runtime usually means the bundle stopped loading early; check the browser console first,
  - keep runtime behavior aligned with any "usable now" or bundle status labels,
  - confirm the demo sits in the correct component family tab,
  - confirm JavaScript bindings are not targeting duplicate IDs.
