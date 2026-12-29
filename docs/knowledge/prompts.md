---
title: "Built-in prompts"
read_when: "changing a built-in prompt, the prompt page, or a convention the prompts describe"
paths:
  - "docs/FEATURE_PROMPTS.md"
  - "docs/MAINTENANCE_PROMPTS.md"
  - "src/ToolboxWeb.Web/Data/SeedData.cs"
  - "src/ToolboxWeb.Web/Services/PromptTemplateService.cs"
  - "src/ToolboxWeb.Web/Views/PromptTemplates/**"
  - "src/ToolboxWeb.Web/Content/js/prompts.js"
---

# Built-in prompts

- Built-in prompt templates exist in three places that must stay in sync:
  - `docs/FEATURE_PROMPTS.md` and `docs/MAINTENANCE_PROMPTS.md` (source of truth, English);
  - `SeedPrompt.*` keys in `Localization/en-US.json`;
  - `SeedPrompt.*` keys in `Localization/vi-VN.json`.
- When changing one, update the others in the same change.
- Prompt variables use the `{{variable_name}}` form, in English snake_case in every language. List the same names in `InputVariables`.
- A seeded prompt's `Content` must be self-contained: include the stack context and the expected output format. The copy button copies only `Content`.
- On the prompt page, copying counts one use (`MarkUsed`, called in the background), and "Fill in and copy" asks for each `{{variable}}` in `Content`, using the `{{name}}: description` lines of `InputVariables` as hints. The page flags a prompt whose two lists differ. Export/import uses the JSON format `toolboxweb.prompts`.
- The seeded prompts are listed in `SeedData.PromptSeeds`. Every prompt starts with the shared context block in `docs/FEATURE_PROMPTS.md`; when a convention in `AGENTS.md` or in `docs/knowledge/` changes (design tokens, shared helpers, navigation, shortcuts, verification), update that block and the checks inside the prompts in the same change, so a new or reworked screen built from a prompt still matches the agreed design. The `NewScreen` prompt is the checklist for a new screen.
- `Data/SeedData.cs` only inserts a seeded prompt when the user has no prompt in that category. Changing seed text therefore does not update existing users. They get it with "Restore built-in prompts" on the prompt page (`IPromptTemplateService.RestoreSeedsAsync`: adds the missing ones; replaces changed ones only when ticked, matched by name, keeping the pin and use count). Mention this in the change summary.
