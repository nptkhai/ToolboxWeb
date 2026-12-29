---
title: "Kept screens"
read_when: "changing the shell, the layout, moving between pages, unsaved work, dialogs over the shell or the service worker"
paths:
  - "src/ToolboxWeb.Web/Infrastructure/Web/ScreenFrames.cs"
  - "src/ToolboxWeb.Web/Views/Shared/ScreenShell.cshtml"
  - "src/ToolboxWeb.Web/Views/Shared/_Layout.cshtml"
  - "src/ToolboxWeb.Web/Content/js/screens.js"
  - "src/ToolboxWeb.Web/Content/js/screen-frame.js"
  - "src/ToolboxWeb.Web/Content/js/site.js"
  - "src/ToolboxWeb.Web/Content/css/screens.css"
  - "src/ToolboxWeb.Web/Content/sw.js"
---

# Kept screens

## How a screen is shown

- Kept screens (owner decision 2026-11-27; `Infrastructure/Web/ScreenFrames.cs`, `Views/Shared/ScreenShell.cshtml`, `Content/js/screens.js`, `Content/js/screen-frame.js`, `Content/css/screens.css`): on a wide window every screen runs in its own frame inside a shell (sidebar, header, a strip of open screens), so switching screens does not reload them.
- A page opened as the browser's own document (`Sec-Fetch-Dest: document`) is answered with the shell by the global `ScreenShellFilter` (the action runs, its view is not drawn) unless `App:KeepScreens` is false, the browser turned it off (cookie `toolbox.keepAlive=off`: account page > Display, or the Ctrl+K command), the window is phone-narrow (cookie `toolbox.narrow`, set by the layout) or the action carries `[NoScreenShell]` (activation, update, desktop exit, offline, code playground run, error).
- A page asked for by a shell frame (`Sec-Fetch-Dest: iframe`, same origin) is drawn by `_Layout` without sidebar, header, background, palette dialog or focus timer (`html[data-embedded]`, `--header-height: 0`).
- The service worker uses navigation preload so those headers reach the server.
- Browsers send `Sec-Fetch-*` headers only to https and localhost addresses, so a site opened over plain http by IP or computer name keeps plain pages.

## Inside a screen

- In a screen, `screen-frame.js` sends links to other `.html` pages and `/Identity/Account/Manage` through the shell, opens the shell's Ctrl+K (page commands added with `Toolbox.palette.add` show only while their screen shows) and shares the shell's `window.ToolboxFocus`; sign-in, activation and update pages take the whole window.
- Pages move with `Toolbox.go(href)` (never `location.href` for app pages), let polling wait while `Toolbox.isScreenVisible()` is false (a hidden screen is paused and gets a `resize` when shown again) and report unsaved work with `Toolbox.pendingChanges.add(fn)` (Files, the Jira due dates, a running SQL capture and Compare text with text not yet compared do; `screen-frame.js` also counts any POST form, or form marked `data-unsaved` that a script sends, someone typed in until it is sent, reset or its dialog closes — mark a form `data-no-unsaved` to leave it out), which the shell asks about before closing a screen.
- A page that must take the whole window (sign-in after a session ended) goes there with `Toolbox.goTop(href)`.
- Hidden `returnUrl` fields of the shell (the language switch) follow the shown screen, and remembered tabs of app pages take their name from `AppNavigation` in the current language.

## Dialogs and keys

- A dialog opened in a screen dims and locks the shell around it (`Toolbox.screens.setDialog`, `.tbx-screen-backdrop`); a click on the dimmed part closes it unless the dialog is `data-bs-backdrop="static"`.
- Screen keys, in the shell and in every screen: Alt+PageDown / Alt+PageUp next and previous, Alt+1…9 (9 is the last), Alt+Shift+W closes the shown screen; `?` in the shell shows the shown screen's help (`Toolbox.helpFor`).

## The strip of open screens

- The strip: × or a middle click closes, a double click reloads that screen (one with unsaved work asks first, like the reload in the menu and in Ctrl+K), right click (or Shift+F10) offers reload, close others and close all; the address bar and Back follow the shown screen; the list is remembered in `localStorage` (`toolbox.screens.v1:<hash of the user id>`) and a remembered screen loads only when shown.
- A maximum (`toolbox.screens.max`, account page, empty = none) never closes a screen by itself: opening one more asks which to close.

## Settings and checks

- The theme and background setting are copied into every screen.
- `tests/ui` checks pages with kept screens off (cookie) plus a `screens` entry for the shell.
