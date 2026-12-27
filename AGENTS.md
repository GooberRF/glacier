# AGENTS.md: working on the Glacier codebase

These are the instructions for AI coding agents (and the humans steering them) that change **Glacier's own code**.

- Glacier (GED, short for Glacier EDitor) is a level editor for Red Faction (2001).
- If you are an agent **using** Glacier to build levels through Lua or MCP, read [docs/ai/AGENT-GUIDE.md](docs/ai/AGENT-GUIDE.md) instead.
- Code style is in [STYLE.md](STYLE.md), and the contribution process is in [CONTRIBUTING.md](CONTRIBUTING.md).

## What Glacier is
- **Stack:** C# / .NET 8 with an Avalonia UI. Rendering uses Silk.NET, with Direct3D 11 by default and an OpenGL 3.3 backend. Scripting uses MoonSharp Lua, and a CLI and an MCP server are included.
- **RFL files:** it reads stock RFL versions 180–200 and Alpine versions 300–306, and always saves 306 (Alpine).
- **What it builds:** it compiles geometry and lighting the way the original RED.exe editor does, and builds VPP packfiles.
- **Platforms:** Windows is the reference platform. Linux ships as a tar.gz and an AppImage.

## Repository map
| Path | What it holds |
|---|---|
| `src/Ged.Core` | No UI dependencies. `Model/` (the level document: brushes, faces, rooms, every object type, links, UIDs), `IO/` (RFL reader/writer with raw-section preservation, RFG, VPP, mesh and texture decoders, Assimp import), `Compiler/` (CSG pipeline: `CsgSolver`, `RoomBuilder`, `WorldBsp`, face merge and cleanup, `TJointFixer`, movers, surfaces), `Lighting/`, `Editing/`, `Tables/`, `Assets/`, `Scripting/` (the Lua API surface), `Analysis/` and `Spatial/` (level readings), `Linting/` (linter and craft audit), `Playtest/`, `Input/` |
| `src/Ged.Rendering` | `Rhi/` (render device with D3D11 and GL 3.3 backends), `Scene/` (`SceneBuilder`, `OverlayBuilder`), picking, render modes |
| `src/Ged.App` | The Avalonia shell: `MainWindow.*.cs` partials, `Panels/`, `Dialogs/`, `Viewport/`, `Camera/`, `Services/` |
| `src/Ged.Scripting` | The MoonSharp engine, sandbox, script library loader |
| `src/Ged.Automation` | Headless automation host, offscreen level renderer, the tool catalog shared by the CLI and MCP |
| `src/Ged.Cli` | `glacier-cli` and the MCP server (`Mcp/`) |
| `scripts/lib` | The Lua kit (`kit*.lua`) |
| `scripts/api/ged.lua` | Generated Lua API stubs: never hand-edit |
| `tests/` | `Ged.Core.Tests`, `Ged.Rendering.Tests` (pixel-parity gates), `Ged.App.Tests`, `Ged.Automation.Tests`; `tests/fixtures` is data |
| `tools/` | `package.ps1`, AppImage script, MCP smoke test |
| `docs/` | `help.html` (the shipped user help), `changelog.md`, `building.md`, `ai/` (guide for agents using Glacier); maintainers also keep `internal/` (specs, feature list, testing protocol) and `research/` (parity ledger), which are not in the public repository |

## Build, test, package
- **Build:** `dotnet build Glacier.sln -warnaserror`. Zero warnings is the bar, because warnings are errors.
- **Day-to-day test pass (Core fast tier, under 30 s):**
  `dotnet test tests/Ged.Core.Tests --filter "Category!=Perf&Category!=DeepGate"`
- **Full Core pass** (fast tier plus the corpus gates), required for any change to `src/Ged.Core`, the compiler or serialization:
  `dotnet test tests/Ged.Core.Tests --filter "Category!=Perf"`
- **Other projects:** `dotnet test <proj> --filter "Category!=Perf"`.
- **Perf gates** are tagged `[Trait("Category","Perf")]`. Run them once, serially, on an idle machine:
  `dotnet test <proj> --filter "Category=Perf" -- xUnit.parallelizeAssembly=false xUnit.parallelizeTestCollections=false`
- **Which tier for which change:** the fast tier for every change; the full Core pass for Core, compiler, lighting or serialization changes; the matching project's `Category!=Perf` pass for rendering, UI, CLI or MCP changes; the Perf gates before a release.
- **The Red Faction install:** tests that need one resolve it from the `GED_RF_DIR` env var or from `research/rf-dirs.txt`.
- **Retail-derived data:** fixtures live in `research/`, which is gitignored. Their tests skip when it is absent.
  - Never commit retail data.
  - Never junction or symlink `research/`: use real copies only.
- **The module library** (`library/`) is gitignored and never packaged: it is harvested from levels you own. Build one with [docs/modules.md](docs/modules.md); without it, the kit's detailing falls back to simpler parts.
- **Package:** `tools/package.ps1 -Runtime win-x64|linux-x64|all`. The AppImage step uses WSL.

## Ground truth for engine behaviour
**Parity with Alpine RED is paramount.**
- **Where stock RED and Alpine Faction's RED differ,** Alpine RED is correct.
- **Alpine's source is MPL-licensed:** derive the behaviour, cite the Alpine `file:line` it came from, and never copy code.
- **Where Alpine inherits stock behaviour,** the original **RED.exe** binary is the source of truth. Maintainers keep the reverse-engineering notes (`research/rf_decomp/`) and the engineering ledger (`docs/research/compiler-parity-notes.md`) outside the public repository.
- **If the binary is inconclusive,** fall back on RED's strictly linear time-order semantics. RED's original compiled levels arbitrate end to end.
- **When output contradicts a documented rule,** re-verify against the binary or the output bytes. Don't invent heuristics that merely fit a few observations.

### Key recovered conventions
- **Coordinates:** left-handed (+X right, +Y up, +Z forward).
  - On disk, RFL Mat3s are stored as rows forward / right / up.
  - In memory the rows are Right, Up, Forward, and `world = pos + x·Right + y·Up + z·Forward`.
  - Shader matrices upload un-transposed.
- **Facing:**
  - A corona aims along its orientation's **Up** row; forward and right only spin the sprite.
  - Events, respawns and the Player Start face along **Forward**.
- **CSG:** strictly linear in time order. Later air carves earlier solid, and later solid fills earlier air. Which coincident face survives comes from the recovered survival table, never from global heuristics.
- **Custom RFL chunks:** GED-only chunks use the `0x6EDxxxxx` id space, which the engine skips: `0x6ED00001` prefab instances, `0x6ED00002` object metadata. Write one only when it has content, so byte-identity holds.

## Hard-won implementation notes
Read these before touching the areas they describe.
- **CSG dispatch:**
  - `CsgSolver` checks `CompileOptions.SharedBsp` first. To force any other path, set `SharedBsp = false`.
  - `BuildReport.SharedBspUsed` is the reliable discriminator in tests (`IncrementalUsed` is also true on shared builds).
- **Preview builds skip t-joint sealing.** Never measure holes on a preview build. Check-for-Holes and Save force sealed builds on purpose.
- **`TJointFixer` never touches detail faces.** RED doesn't, and touching them causes ear-clip stalls in geomod. Duplicate-corner stripping applies to detail faces only, because RED leaves world faces self-touching.
- **Movers are stored twice in the RFL** (the brush section and the mover section).
  - Exclude them from the static geometry fold.
  - Bake their lighting per group: transform to rest pose, bake, then restore. They are receive-only.
- **Face alpha flags (0x40 / 0x80) are gated on the detail bit.** Structural faces are always opaque, whatever the texture.
- **Portals:**
  - Side-room resolution is RED's majority face vote, not point probes.
  - Portal faces can be marked either by flags or by `portal_index_plus_2`, so any face classification must test both.
- **Geoable / breakable state** is not a disk flag on the brush. The UI state is membership in the `alpine_level_properties` tables. Those room-UID tables must be recomputed on every rebuild, or geomod dies silently.
- **Lightmap surface cap:** a level holds at most 32,767 surfaces (Alpine RED's limit).
  - Past the cap, hidden detail faces give theirs up first and are written full-bright, which draws the same as an unbound face.
  - Levels under the cap, every stock level included, must build exactly as RED builds them.
- **Avalonia:**
  - Menus cannot stay open on item click. Multi-toggle menus use the stay-open Flyout panel pattern (see `LightmapMethodPanel`).
  - `OpenGlControlBase` is pointer-transparent, so GL panes need `ICustomHitTest` with a real bounds test.
  - On Windows, Avalonia GL must use WGL, not ANGLE: GLES can't compile GLSL 330.

## Rules for every change
- **No level-specific special-casing in production code.** A fix must be a general mechanism. A fix that works by recognizing a particular map is wrong.
- **Byte-identity is a ratchet.**
  - RFL round-trip tests assert byte-exact re-serialization.
  - Stock lightmap bakes must stay byte-identical when the quality options are off.
  - Any parser or writer change must keep these green.
- **Parity gates never regress.** Per-level hole-count floors, `CompiledParity` render diffs and bake-quality floors are ratchets, not targets.
- **Lua / MCP parity.** A new document-editing feature lands with its Lua API, and its MCP tool where one applies, in the same change. Otherwise, mark it UI-only and give the reason. Automation builds use the same compile options as GUI builds.
- **Generated docs are generated.**
  - `docs/internal/SCRIPTING-API.md` and `scripts/api/ged.lua` come from `ScriptApiReference` and the kit's `---@kit` / `---@opt` annotations.
  - Regenerate them by running the API surface tests with `GED_REGEN_SCRIPT_DOCS=1`. Never hand-edit them.
- **Visual changes need evidence.** Rendering changes add or update a pixel-gated artifact test, and someone looks at the artifact.
- **Report honestly.**
  - Failing tests are reported with their output.
  - Approximations are listed in the pull request; maintainers record them in the feature list (`docs/internal/FEATURES.md`, maintainer-only).
  - A claim that a parity gap is irreducible needs artifact-level evidence against RED's own output bytes.
- **No personal paths, emails or machine names** in code or shipped files; author credits are the exception. `Directory.Build.props` path-maps the repo root to `/_/` for packaged builds.

## Review before merge
Every change is reviewed rigorously before a merge is considered. A change should be:
- **As surgical as possible** for its goal, with no unrelated cleanups, renames or reformatting.
- **Effective, necessary, safe and robustly written:**
  - It handles the edge cases it can meet: empty and degenerate geometry, levels from every supported RFL version, a missing RF install, cancelled long operations.
  - It is deterministic.
- **Consolidated where reasonable.**
  - Document logic lives in `src/Ged.Core`, so the editor, the CLI, MCP and Lua share one implementation; `Ged.App`, `Ged.Cli` and `Ged.Automation` stay thin.
  - A CLI command and its MCP tool come from one entry in the shared tool catalog (`Ged.Automation/Tools`).
- **Built on existing shared logic.** Examples:
  - the level readings in `Analysis/` and `Spatial/` (walkable floor, flights, purpose, the walk graph) rather than a new reading of the same thing;
  - `CompileOptionsFactory` for compile options, so automation builds match GUI builds;
  - the kit's own helpers and builders in `scripts/lib` (option checking, errors, colours, rooms, organic builders) rather than a parallel copy.
- **Consistent with the codebase style** and [STYLE.md](STYLE.md).
- **Free of regressions to existing behaviour.**
  - Byte-identity, parity gates and stock bakes are unchanged unless the change sets out to move them, with evidence.
  - Existing scripts and levels behave as before. A changed Lua default or behaviour is called out in the changelog and the AGENT-GUIDE.
- **Tested at the right tier,** with new behaviour covered by a test that fails without the change.

## Documentation duties
- **[docs/changelog.md](docs/changelog.md):** one outcome-style bullet per user-visible change, under the unreleased version (format in STYLE.md). It is never packaged.
- **[docs/help.html](docs/help.html):** the shipped user help. Keep it accurate whenever behaviour it describes changes.
- **[docs/ai/AGENT-GUIDE.md](docs/ai/AGENT-GUIDE.md):** update it when the Lua kit, the CLI or MCP tools behave differently.
- **`src/Ged.Cli/CliHelp.cs`:** update it when CLI commands or options change.
- **Approximations:** name every new approximation in the pull request; maintainers record it in `docs/internal/FEATURES.md` (maintainer-only).

## Product, naming and licensing text
- **Product name:** "Glacier" on every user-facing surface. "Glacier (GED)" is fine where the abbreviation helps; GED is not a leftover codename.
- **Internal identifiers stay `Ged` / `GED`:** namespaces, csproj names, chunk names. The solution file is `Glacier.sln`, and tests find the repo root by it. Don't "fix" one name into the other.
- **The two geometry build methods** are "RED-authentic Shared BSP" (the default) and "Incremental". Never call Incremental "legacy".
- **No development-history wording** in user-facing strings, comments or shipped docs: no phase labels, no "coming soon", no internal codenames.
- **License text:**
  - User-facing surfaces never characterize the license (not "free", "open source", "proprietary", nor an "MIT" claim). Use only the copyright line plus "See LICENSE and licensing-info.txt".
  - `LICENSE` stays the pristine standard text.
  - The third-party notices in `licensing-info.txt` are legally required and stay verbatim.
- **Copyright and metadata:**
  - The copyright line is exactly `Copyright (c) 2026 Chris "Goober" Parsons`.
  - `Company` = `FactionFiles` and `Copyright` = that line, both set in `Directory.Build.props`.
  - `Product` = `Glacier`, set in `Ged.App.csproj`.
- **The trademark notice** for the "Glacier" name lives only in the README's Trademarks section and one line of the `licensing-info.txt` preamble. Never put it in `LICENSE`, About, `help.html` or the first-run wizard.
- **Versioning:** semver.
  - `<Version>` in `src/Ged.App/Ged.App.csproj` is the single source. `tools/package.ps1` reads it for the `Glacier-<version>-<rid>` artifact names.
  - The informational version carries `+<git short sha>` (the `SetGitShaInformationalVersion` target); keep that mechanism.
- **Release docs:**
  - `docs/changelog.md` is the version record.
  - `docs/RELEASE-NOTES.md` is retired; don't reintroduce it.
- **Settings folder name:** no released build used `%APPDATA%\GoobersEditor`, and that folder name must not appear anywhere in `src`, `tests` or `tools`.

## Where knowledge lives
In the public repository:
- [docs/help.html](docs/help.html): what every feature does, from the user's side.
- [docs/ai/AGENT-GUIDE.md](docs/ai/AGENT-GUIDE.md): the Lua kit, CLI and MCP tools in depth.
- [docs/building.md](docs/building.md): building and packaging on each platform.
- The tests: the clearest statement of intended behaviour, area by area.

Maintainer-only references, kept outside the public repository; ask in an issue if you need something from them:
- `docs/internal/` holds:
  - the architecture plan and which spec answers which format question (`ARCHITECTURE.md`);
  - the testing protocol (`TESTING-PROTOCOL.md`);
  - the Lua API, CLI and MCP design (`AI-SUITE-PLAN.md`, `MCP-SERVER-SPEC.md`);
  - the feature list and approximations (`FEATURES.md`);
  - the generated `SCRIPTING-API.md`.
- `docs/research/compiler-parity-notes.md`: the CSG and lighting parity ledger, recording what was tried and measured, and why.
- `research/rf_decomp/`: file-format specs and decompilation notes.
