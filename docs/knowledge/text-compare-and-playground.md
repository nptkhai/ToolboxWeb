---
title: "Compare text and Code playground"
read_when: "changing Compare text or the Code playground"
paths:
  - "src/ToolboxWeb.Web/Views/TextCompare/**"
  - "src/ToolboxWeb.Web/Controllers/TextCompareController.cs"
  - "src/ToolboxWeb.Web/Views/CodePlayground/**"
  - "src/ToolboxWeb.Web/Controllers/CodePlaygroundController.cs"
  - "src/ToolboxWeb.Web/Content/js/text-compare*.js"
  - "src/ToolboxWeb.Web/Content/js/code-playground*.js"
  - "src/ToolboxWeb.Web/Content/css/text-compare.css"
  - "src/ToolboxWeb.Web/Content/css/code-playground.css"
---

# Compare text and Code playground

Also read: [ui](ui.md).

## Compare text

- Compare text (`/text-compare.html`, `TextCompareController`, `Views/TextCompare/Index.cshtml`, group CÔNG CỤ, G then X, all three run modes): the comparison runs in the browser only (`Content/js/text-compare.js`: jsdiff for lines and changed words, highlight.js for code colours; `Content/js/text-compare-report.js` builds the exported standalone HTML report from the light `:root` tokens).
- Nothing is posted, so it needs no `[NotInWebMode]` or `[AllowWhenUnlicensed]`.
- The last 10 comparisons stay in `localStorage` (`toolbox.textCompare.recent.v1:<hash of the user id>`; sides over 300,000 characters are not kept) and are not part of `toolkit.export`.
- Code colours use the `--syntax-*` tokens; do not load a highlight.js theme stylesheet.
- The language box is a Kendo ComboBox (a plain select when Kendo is missing); "Copy" copies one side's text (buttons in each input box and each result column head), never the +/- result; every line shows by default and "Collapse unchanged lines" (off by default, remembered in `toolbox.textCompare.prefs.v1`) folds long equal runs, in the page and in the exported report.

## Code playground

- Code playground (`/code-playground.html`, `CodePlaygroundController`, `Views/CodePlayground/Index.cshtml`, group CÔNG CỤ, G then H, all three run modes): HTML/CSS/JS with a live result.
- The user's code runs only in an `iframe` with `srcdoc` and `sandbox="allow-scripts allow-modals allow-forms allow-popups"`; never add `allow-same-origin`, and never show the code through a blob URL or `document.write` in a Toolkit window (both run it with Toolkit's origin).
- `Content/js/code-playground-sandbox.js` builds the page (also for Download and for `/code-playground/run.html`, the "Open in a new tab" page that receives it by `postMessage` from the same origin) and its bridge sends console output back by `postMessage` with a per-run token, which `code-playground.js` checks together with the frame.
- The editor is CodeMirror 5 with the theme `cm-s-toolkit` from the `--syntax-*` tokens (no CodeMirror theme files); Format loads js-beautify on demand; the frame background is `--preview-canvas`.
- The draft and up to 20 named pieces of work stay in `localStorage` (`toolbox.playground.v1:<hash of the user id>`, `Infrastructure/Web/BrowserStorageKey`), view choices in `toolbox.playground.prefs.v1`; they are not part of `toolkit.export`.
- Share puts the work, compressed, in the `#code=` fragment.
- The app sets no Content-Security-Policy today; one added later must still allow inline scripts in that frame.
