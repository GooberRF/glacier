# Glacier style guide

This guide covers C# in `src/` and `tests/`, the Lua kit in `scripts/lib`, user-facing text, file formats, tests and the changelog. Where no rule applies, match the code around you and follow the intent of the closest rule. The repository's map and hard rules are in [AGENTS.md](AGENTS.md); the contribution process is in [CONTRIBUTING.md](CONTRIBUTING.md).

## C#
- **Language and build:**
  - C# 12 on .NET 8, with nullable reference types and implicit usings enabled.
  - Warnings are errors (`TreatWarningsAsErrors`, `AnalysisLevel` latest), so the build must stay at zero warnings.
  - Don't silence an analyzer to get there; fix the code, or justify a narrow suppression in a comment.
- **Formatting:** [.editorconfig](.editorconfig) is authoritative.
  - 4 spaces, CRLF, UTF-8, a final newline.
  - Braces on their own line (Allman), and always braced bodies.
  - File-scoped namespaces, with `using` directives outside the namespace and `System` first.
  - Format only the lines you change; don't reformat whole files.
- **Naming:**
  - `PascalCase` for types, members, constants and public fields.
  - `camelCase` for locals and parameters, `_camelCase` for private fields.
  - No `this.` qualification.
- **Types:**
  - Prefer `sealed` classes and `record`s for data.
  - Keep `src/Ged.Core` free of UI dependencies.
  - Keep engine and file-format structures in `Model/` and `IO/`. Name their flag bits with enums (`FaceFlags`, `BrushFlags`), not literals.
- **Culture:** format and parse numbers with `CultureInfo.InvariantCulture` (or `string.Create(CultureInfo.InvariantCulture, ...)`). Levels, logs and JSON must not depend on the machine's locale.
- **Determinism:**
  - Compiler, lighting and kit output must be identical run to run.
  - Sort before iterating dictionaries or sets whose order reaches the output, and seed any randomness explicitly.

## Comments and citations
- **Comment the why:** the engine behaviour being matched, the reason for an odd ordering, the case a branch exists for. Don't narrate what the next line does.
- **Cite where engine behaviour came from:**
  - RED.exe or RF.exe as the function (`FUN_004aa610`) or address;
  - Alpine Faction as `file:line` (e.g. `editor_patch/terrain_build.cpp:710-717`);
  - corpus measurements as what was measured ("verified across 12 corpus levels").
- **Alpine's code is MPL-licensed:** describe the behaviour and cite it, never paste it.
- **Public members** get `/// <summary>` docs when their meaning isn't obvious from the name. Lua-facing members carry `[ScriptDoc(...)]`, which feeds the generated API reference.
- **No development-history wording:** no "phase 2", "new in this batch", "TODO from round 3", or names of internal campaigns. Say what the code does and why.

## Lua kit (`scripts/lib`)
- **File headers:** every module starts with a header comment saying what it provides and how it is loaded (`ged.import("kit")`).
- **Public functions** are documented with annotations, which the API reference and `kit.help()` are generated from:
  - `---@kit name{args} → result — summary`
  - one `---@opt key: type = default — meaning` per option
  - Keep them exact: a default in an `@opt` line must be the default the code uses.
- **Option tables are checked:** unknown keys fail with a message that lists the valid ones (`check_keys`), and errors name the call (`kit.dress_trace: ...`) and say how to fix it.
- **Locals:**
  - Initialize them explicitly when the value matters (`local found = nil`).
  - Avoid globals except where a documented contract requires one.
- **Output stays sealed and hand-editable:**
  - Detail dressing is detail brushes and objects, never structure.
  - Everything a kit call makes is tagged so later calls (and the audit) can find it.
  - A whole call is one undo step.
- **Generated stubs are never edited by hand:** `scripts/api/ged.lua` and `docs/internal/SCRIPTING-API.md` are regenerated with `GED_REGEN_SCRIPT_DOCS=1`.

## User-facing text
This covers UI strings, dialogs, CLI output and help, `docs/help.html`, error messages and the changelog.
- **The product is "Glacier".** "Glacier (GED)" is fine where the abbreviation helps.
- **Messages:**
  - Plain, specific and actionable: say what happened, where, and what to do.
  - Numbers carry units (m, px, %).
  - Locations are given as coordinates a user can jump to.
- **No development history and no promises:** no "coming soon" or "will be added later".
- **Never characterize the license.** Use only the copyright line and "See LICENSE and licensing-info.txt".
- **Keep `docs/help.html` true to the build it ships with.** Update it in the same change as the behaviour.

## File formats
- **RFL round trips are byte-exact.** A file Glacier opens and saves unchanged must come back byte-identical. Unknown sections are preserved raw.
- **GED-only chunks** use the `0x6EDxxxxx` id space, which RED, RF and Alpine skip.
  - Each new chunk gets the next id, a version field, and a layout comment on its section class.
  - It is written only when it has content, so levels that don't use it stay byte-identical.
- **Ids and wire layouts are append-only.** Never renumber a chunk id, enum value or field. A reader may accept more than it did; a writer never changes the width or meaning of an existing field.
- **Engine data must not depend on GED chunks.** A level must load and play correctly in RF/Alpine with every GED chunk stripped.

## Tests
- **xUnit, named as sentences** that state the behaviour: `Past_The_Cap_Enclosed_Faces_Give_Up_Their_Surfaces_First`.
- **Traits:**
  - Heavy corpus gates take `[Trait("Category","DeepGate")]`.
  - Timing gates take `[Trait("Category","Perf")]`.
  - Everything else must run in the fast tier.
- **Retail data:**
  - Tests that need the Red Faction install or retail-derived fixtures (`research/`, gitignored) skip cleanly when those are absent.
  - Synthetic fixtures that Glacier generates live in `tests/fixtures`, with a regeneration switch (e.g. `GED_REGEN_ALPINE306_FIXTURES=1`). Commit them when the generator changes.
- **Rendering changes** add or update a pixel-gated test, which writes its artifact PNG under `tests/artifacts/` (gitignored) for eyeballing.
- **Assert outcomes, not implementation details,** and keep tests deterministic: no wall-clock budgets outside `Perf`.

## Changelog
[docs/changelog.md](docs/changelog.md) is maintained per release in Alpine Faction's changelog style.
- **Headings:** `Version X.Y.Z-<git short sha> (Beta N): Released DD-MM-YYYY` once released (e.g. `Version 1.2.0-57a2d35 (Beta 3): Released 27-07-2026`), and `Version X.Y.Z (Beta N): Not yet released` until then. Under it come `###` groups (Major features, Minor features, Bug fixes, …), each with the author's handle line.
- **One bullet per user-visible change, written as the outcome:**
  - what the user can now do, or what now works;
  - not how it was implemented, and not which internal task produced it;
  - commands, options and Lua names in backticks.
- **Unreleased features** that users can't reach yet get no bullet.
- **The changelog is never packaged.** It lives in the repo only.
