---
title: "License server"
read_when: "changing the separate license server app"
paths:
  - "src/ToolkitLicense.Web/**"
---

# License server

Also read: [desktop](desktop.md).

- License server (`src/ToolkitLicense.Web`, `docs/LICENSE_SERVER.md`): a separate MVC app for the owner only, with its own SQLite database, Identity with **required** authenticator two-factor sign-in (`RequireTwoFactorMiddleware`), and a one-time setup code for the first admin.
- It links `tokens.css`, `components.css`, `vendor-sync.css`, Bootstrap, Inter, the Lucide sprite, the logo, the JSON localizer and `IconTagHelper` from `ToolboxWeb.Web` through the csproj; do not copy them, and remember that a change to those shared files shows in both apps.
- It never stores work, Jira or note data.
- Licenses, activation tokens and heartbeats use the `PREFIX.payload.signature` format in `Infrastructure/WireFormat.cs` (ECDSA P-256, IEEE P1363); keep it in step with the desktop side (M4) and the doc.
- Licenses are never deleted (revoke or replace), every admin change writes an `AuditEntry` in the same save, and every delete, reject, revoke, approve and re-issue asks in the confirm modal (`form[data-confirm]`, `Content/js/license.js`).
