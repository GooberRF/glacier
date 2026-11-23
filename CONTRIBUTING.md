# Contributing to Glacier

Thanks for helping. Glacier is a level editor for Red Faction (2001). Bug reports, fixes, features, documentation and test levels are all welcome.

## Before you start
- **Bugs and ideas** go in a GitHub issue. A good bug report includes:
  - the Glacier version (Help ▸ About);
  - the steps to reproduce;
  - the level (or a small one that shows the problem) when you can share it.
- **Discuss anything bigger than a small, self-contained fix in an issue first.** That covers new features, changes to file formats, the compiler or lighting, and changes to the Lua or MCP API. Large pull requests that arrive unannounced may be closed.
- **Read [AGENTS.md](AGENTS.md)** for the repository map, build and test commands, and the project's hard rules. Read [STYLE.md](STYLE.md) for code and text conventions.

## Setting up
- **Install the .NET 8 SDK** and follow [docs/building.md](docs/building.md). Build with `dotnet build Glacier.sln -warnaserror`; the build must have zero warnings.
- **A Red Faction install is optional.** Point `GED_RF_DIR` at it to run the tests that need game data. Without it, those tests skip.
- **Retail-derived test data** lives in a local, gitignored `research/` folder. Its tests skip when it is absent, which is the normal state for contributors. Never commit retail game data, and never junction or symlink `research/`.

## Making a change
- **Scope:** one feature or fix per pull request. Keep unrelated cleanups, renames and reformatting out of it.
- **No level-specific special-casing.** A fix must work by a general mechanism, not by recognizing a particular map.
- **Engine behaviour follows Alpine RED,** then RED.exe where Alpine inherits it (see "Ground truth" in AGENTS.md).
  - Alpine Faction's source is MPL-licensed: derive the behaviour, cite the file and line, and never copy code.
- **Byte-identity and parity gates are ratchets.** Opening and saving an RFL must stay byte-exact, stock lightmap bakes must stay identical, and hole counts and render-parity diffs must never get worse.
- **Lua and MCP parity:** a new document-editing feature comes with its Lua API, and its MCP tool where one applies. Otherwise, say in the pull request why it is UI-only.

## Testing
Run the tier that matches your change, as set out in [docs/internal/TESTING-PROTOCOL.md](docs/internal/TESTING-PROTOCOL.md).
- **Every change:** the build, plus the Core fast tier: `dotnet test tests/Ged.Core.Tests --filter "Category!=Perf&Category!=DeepGate"`.
- **`src/Ged.Core`, compiler, lighting or serialization changes:** the full Core pass, `--filter "Category!=Perf"`.
- **Rendering, UI, CLI or MCP changes:** the matching test project (`Ged.Rendering.Tests`, `Ged.App.Tests`, `Ged.Automation.Tests`) with `--filter "Category!=Perf"`.
  - Rendering changes add or update a pixel-gated artifact test.
- **Check it in the editor:** for editor-visible changes, try the change on both renderers (Direct3D 11 and OpenGL) and on a real level, including save and reopen.

## Documentation
Update these in the same pull request as the change.
- **[docs/changelog.md](docs/changelog.md):** one outcome-style bullet under the unreleased version for anything a user can see (format in STYLE.md).
- **[docs/help.html](docs/help.html):** whenever behaviour it describes changes.
- **[docs/ai/AGENT-GUIDE.md](docs/ai/AGENT-GUIDE.md):** when the Lua kit, CLI or MCP tools behave differently.
- **Generated script docs:** regenerate them with `GED_REGEN_SCRIPT_DOCS=1` when the Lua API changes; never hand-edit them.

## Pull requests
- **The description:** a few sentences on what changed, why, and how it was tested. No file-by-file list, and no claims you haven't checked.
- **Review:** expect review comments. Several rounds are normal and say nothing about the quality of your work.

## AI-assisted contributions
Use of AI tools is welcome, and [AGENTS.md](AGENTS.md) is written for them. You are responsible for what you submit:
- understand the change and be able to explain it;
- keep the diff tight;
- run the tests yourself;
- back every claim about RED or RF behaviour with evidence: the binary, Alpine's source, or RED's own output.

## Licensing
- **By submitting a contribution,** you agree that it is provided under the same terms as the rest of Glacier (see [LICENSE](LICENSE)), and that you have the right to submit it.
- **Third-party code or assets** need a compatible license and an entry in `licensing-info.txt`. Raise them in an issue first.
- **The "Glacier" name** is not covered by the license (see "Trademarks" in the [README](README.md)). A modified version you distribute needs a different name.
