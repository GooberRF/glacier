# The module library

The module library is the set of recurring building blocks harvested from existing levels: pilasters, trims, door and window frames, beams, trusses, columns, railings, catwalks, stairs, pipes, machinery, consoles and rock formations.

- **Storage:** each module is a `.rfg` group in its own local frame. It comes with a description of how it attaches (to a wall, a corner, a floor, a span, an opening, …), which axes may stretch or repeat, its styles and role, and the level and position it came from.
- **Who uses it:** the design kit's detailing (`kit.wall_detail`, `kit.frame_opening`, `kit.ceiling_detail`, `kit.detail`, the layout and trace dressers), the Lua `modules` API, and the `module_library` / `harvest_modules` MCP tools.
- **Without a library,** those still work: they build simpler parts of their own and say so in their result.

This page is for people working from the source repository. Users of a packaged Glacier build should follow *The module library* in [help.html](help.html), which gives the same steps for an installed copy.

## Why it isn't in the repository
`library/` is gitignored, and `tools/package.ps1` never ships it. Modules are geometry taken from levels, and the levels belong to whoever owns them. So every user builds their own library from levels they have: the stock levels of their own Red Faction install, and their own work.

## Building it from your Red Faction install
One command harvests the stock level packfiles (`levels1.vpp`, `levels2.vpp`, `levels3.vpp`, `levelsm.vpp`) into the group `stock`:

```
glacier-cli modules harvest --stock --rf-dir "C:\Games\RedFaction"
```

- `--rf-dir` can be left out when `GED_RF_DIR` (or `research/rf-dirs.txt`) names the install.
- The output is `--out`, else the `GED_MODULE_LIBRARY` folder, else `library/modules` beside `glacier-cli`. An output folder inside the Red Faction folder is refused.
- The stock packfiles give about 2,700 modules in about a minute. Check them with `glacier-cli modules stats`.

### With a manifest
A manifest gives more control: several groups, your own levels, companion packfiles.

1. **Write a sources manifest.** Save it anywhere; `library/sources.json` is the default place.
   ```json
   {
     "schema": "glacier.module-sources/1",
     "sources": [
       { "group": "stock", "include": ["levels1.vpp", "levels2.vpp", "levels3.vpp", "levelsm.vpp"] }
     ]
   }
   ```
2. **Harvest.**
   - `--root` is the folder the `include` patterns are relative to.
   - `--rf-dir` lets the harvest tell stock textures from custom ones.
   - `--out` is the library folder.

   ```
   glacier-cli modules harvest --sources library/sources.json --root "C:\Games\RedFaction" --rf-dir "C:\Games\RedFaction" --out library/modules
   ```

   The stock packfiles give about 2,700 modules in about a minute.
3. **Check it** with `glacier-cli modules stats`, then browse with `modules list` and `modules show <id>`.

The harvest reads its sources and never writes inside a source folder: an output folder that is, contains or lies inside one is refused. The same inputs always produce byte-identical files.

## The manifest
Each entry under `sources` feeds one **group**, a folder under the library such as `stock/` or `mine/`.

| Key | Meaning |
|---|---|
| `group` | The group name: letters, digits, `-` and `_`. Earlier groups own modules found in several. |
| `include` | One glob or a list of globs, relative to `--root` (`*`, `?` and `[a-z]` classes in the file name). They match `.rfl` levels and `.vpp` packfiles; every level inside a packfile is read. |
| `exclude` | Globs to leave out. |
| `mount_with` | Packfiles mounted alongside each matched level, for levels whose custom textures live in a separate packfile. |
| `style_hint` | A style family every module from these sources leans to. |

`--group <name>` harvests a single group of the manifest.

A single level or packfile can be harvested without a manifest:

```
glacier-cli modules harvest mylevel.rfl --group mine --out library/modules
```

This writes only that group's folder. Use a manifest when a group spans several files.

## Where Glacier looks for it
1. `--modules <dir>` (on the `modules` commands), or the `GED_MODULE_LIBRARY` environment variable (every command, scripts and the editor);
2. `library/modules` beside the program;
3. `library/modules` in the source checkout (the folder holding `Glacier.sln`).

## Curating it
The harvest sorts modules by rule, so some land in the wrong category or aren't worth keeping.

1. **Render the contact sheet:**
   ```
   glacier-cli modules sheet --out modulesheet --rf-dir "C:\Games\RedFaction"
   ```
   This renders each module and writes `modulesheet/index.html`.
2. **Curate in the browser:**
   - keep (`K`), reject (`R`) or undecide (`U`) each card;
   - fix the category, role or styles where needed;
   - click **Download curation.json**.
3. **Save the file** as `library/modules/curation.json`.

Glacier applies the curation whenever the library loads:
- rejected modules are no longer offered;
- relabels replace the harvested values;
- kept modules rank higher.

A harvest never changes `curation.json`; it reports entries that name modules the new harvest no longer produced.

## For maintainers
- Repository maintainers keep a `library/sources.json` that harvests the approved sources from their local `research/` corpus.
  - **Stock:** the single-player levels, `dm01`–`dm20` and `ctf01`–`ctf07`.
  - **The maintainer's own work.**
  - Nothing else: other community levels are used for metrics only, never harvested.
- Library provenance is recorded relative to the harvest root, never as an absolute or personal path.
