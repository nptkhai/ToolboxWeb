---
title: "Sign-in and account pages"
read_when: "changing sign-in, two-factor pages, or anything under Account/Manage"
paths:
  - "src/ToolboxWeb.Web/Areas/Identity/**"
  - "src/ToolboxWeb.Web/Services/AccountService.cs"
  - "src/ToolboxWeb.Web/Services/UserProfileService.cs"
  - "src/ToolboxWeb.Web/Content/js/login-page.js"
---

# Sign-in and account pages

Also read: [ui](ui.md), [jira-common](jira-common.md).

- `Areas/Identity/Pages/Account/Manage/` is a shared surface that mixes local pages and package-provided pages. Do not customize only one page and assume the rest of the folder will visually match.
- Before changing any page inside `Account/Manage`, inspect the folder-level `_Layout.cshtml`, `_ViewStart.cshtml`, nav behavior, and whether package pages in the same folder will inherit the same wrapper.
- If you introduce a custom manage page layout, make it folder-wide so tab switches do not jump between different wrappers or duplicate navigation blocks.
- When you add profile or account UI that reads user data, make sure it degrades safely if the current runtime database has not yet picked up the newest schema.
- Every Identity page the app shows is a local page under `Areas/Identity/Pages/Account/` (sign-in, two-factor sign-in, recovery code, lockout, and all `Manage/` pages), written in localization keys. The sign-in card opens on Jira and holds the register form too; `/Identity/Account/Register` only redirects to it (owner decision 2026-12-25). Do not fall back to the package's English pages. Manage pages derive from `Manage/ManagePageModel` and render inside `Manage/_Layout.cshtml`.
- Jira accounts have no ToolboxWeb password: the password and two-factor tabs are hidden for them.
- No email sender is configured, so there is no "forgot password" and the email cannot be changed. Do not add flows that depend on sending email until a sender exists.

## Checks

- Identity or profile changes:
  - confirm only one manage navigation shell renders,
  - confirm tab switches inside `Account/Manage` do not fall back to a different embedded layout,
  - confirm schema-backed fields used by account pages exist in the actual runtime SQLite file.
