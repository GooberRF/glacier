using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Ged.Core.Assets;
using Ged.Core.Compiler;
using Ged.Core.Editing;
using Ged.Core.Editor;
using Ged.Core.Model;
using Ged.Core.Packaging;

namespace Ged.Automation;

/// <summary>The asset hand-off commands: what the level needs, re-reading the asset folders, and packing the level.</summary>
public sealed partial class AutomationCommands
{
    /// <summary>The default <c>dependencies</c> page.</summary>
    public const int DependenciesDefaultLimit = 200;

    /// <summary>The largest <c>dependencies</c> page.</summary>
    public const int DependenciesMaxLimit = 5000;

    /// <summary>
    /// <c>dependencies</c> — args: <c>kind?</c> (an exact <see cref="DependencyKind"/>, or texture / mesh / sound /
    /// animation), <c>status?</c> (stock | custom | missing), <c>limit?</c> (default 200, max 5000), <c>level?</c>.
    /// Every asset the level references: missing first, then custom, then stock, by name. Without a mounted install the
    /// references are listed with status "unknown".
    /// </summary>
    private async Task<AutomationResponse> DependenciesAsync(AutomationRequest r, CancellationToken ct)
    {
        int limit = Int(r, "limit") ?? DependenciesDefaultLimit;
        if (limit is < 1 or > DependenciesMaxLimit)
        {
            throw new AutomationException(AutomationErrorCodes.Usage, $"'limit' must be 1 to {DependenciesMaxLimit}.");
        }

        Func<DependencyKind, bool>? kind = null;
        if (Str(r, "kind") is { } kindName)
        {
            kind = AssetListing.KindFilter(kindName)
                ?? throw new AutomationException(AutomationErrorCodes.Usage,
                    $"Unknown asset kind '{kindName}'. Use {string.Join(", ", AssetListing.KindGroups)}, or one of {string.Join(", ", Enum.GetNames<DependencyKind>().Select(Dto.Camel))}.");
        }

        AssetStatus? status = Str(r, "status")?.Trim().ToLowerInvariant() switch
        {
            null => null,
            "stock" => AssetStatus.Stock,
            "custom" => AssetStatus.Custom,
            "missing" => AssetStatus.Missing,
            string other => throw new AutomationException(AutomationErrorCodes.Usage, $"Unknown status '{other}' (use stock, custom or missing)."),
        };

        await EnsureLevelAsync(r, ct);
        EditorDocument doc = RequireDocument();
        IReadOnlyList<AssetRow> all = AssetListing.List(doc.Rfl, _host.Assets, _host.CreateScanOptions());
        List<AssetRow> matching = all
            .Where(a => (kind is null || kind(a.Kind)) && (status is null || a.Status == status))
            .OrderBy(a => a.Status switch { AssetStatus.Missing => 0, AssetStatus.Custom => 1, _ => 2 })
            .ToList(); // a stable sort: the rows stay in name order within a status
        _host.ReportActivity($"{Prefix(r)} dependencies — {all.Count} asset(s), {all.Count(a => a.Status == AssetStatus.Missing)} missing");
        return Ok(r.Command, new DependenciesResult
        {
            Available = _host.Assets is not null,
            Total = matching.Count,
            Returned = Math.Min(limit, matching.Count),
            Truncated = matching.Count > limit,
            Counts = new AssetCountsDto
            {
                Stock = all.Count(a => a.Status == AssetStatus.Stock),
                Custom = all.Count(a => a.Status == AssetStatus.Custom),
                Missing = all.Count(a => a.Status == AssetStatus.Missing),
            },
            Assets = matching.Take(limit).Select(a => new AssetRowDto
            {
                Name = a.Name,
                Kind = Dto.Camel(a.Kind.ToString()),
                Status = Dto.Camel(a.Status.ToString()),
                Source = a.Source,
                References = a.References,
            }).ToList(),
            Note = _host.Assets is null ? "No Red Faction install is mounted, so the files were not looked up (status unknown)." : null,
        });
    }

    /// <summary>
    /// <c>refresh-assets</c> — no args. Re-reads the mounted install's loose folders (<see cref="IAutomationHost.RefreshAssets"/>)
    /// and answers how many files appeared and disappeared since they were last read. Changes no level data.
    /// </summary>
    private AutomationResponse RefreshAssets(AutomationRequest r)
    {
        AssetRescanResult? result = _host.RefreshAssets();
        if (result is { } found)
        {
            _host.ReportActivity($"{Prefix(r)} refreshed assets — {found.Added} added, {found.Removed} removed");
        }

        return Ok(r.Command, new RefreshAssetsResult
        {
            Available = result is not null,
            Added = result?.Added ?? 0,
            Removed = result?.Removed ?? 0,
            Note = result is null ? "No Red Faction install is mounted, so there are no asset folders to read." : null,
        });
    }

    /// <summary>
    /// <c>package</c> — args: <c>out?</c> (default: <c>&lt;level&gt;.vpp</c> beside the level), <c>exclude?</c> (file
    /// names, an array or a comma list), <c>dryRun?</c>, <c>level?</c>, <c>allowDestructive?</c>. Packs the saved level
    /// and the custom files it references. Unsaved changes, and missing or stale compiled geometry, are saved first
    /// (the <c>save</c> command's rules). <c>dryRun</c> writes nothing and packs the same selection in memory, from a
    /// private copy of the level when a real run would save. The output is refused inside the RF install except under
    /// <c>user_maps</c>, and replacing a file other than the level's own packfile needs <c>allowDestructive</c>.
    /// </summary>
    private async Task<AutomationResponse> PackageAsync(AutomationRequest r, CancellationToken ct)
    {
        bool dryRun = Bool(r, "dryRun");
        IReadOnlyList<string> exclude = NameList(r, "exclude");
        await EnsureLevelAsync(r, ct);
        EditorDocument doc = RequireDocument();
        AssetVfs vfs = _host.Assets
            ?? throw new AutomationException(AutomationErrorCodes.Usage, "Packaging needs a mounted Red Faction install, to tell the level's custom files from the game's.");
        string levelPath = doc.Path is { Length: > 0 } p
            ? PathAllowList.Normalize(p)
            : throw new AutomationException(AutomationErrorCodes.Usage, "The level has never been saved: save it first, the packfile is built from the level file.");
        string levelFile = Path.GetFileName(levelPath);
        string ownPackfile = PackfileBuildPlan.LevelFolderOutputPath(levelPath);
        string target = RequirePackfileTarget(Str(r, "out") ?? ownPackfile, ownPackfile, AllowDestructive(r));
        bool isOwn = PathAllowList.SameFile(target, ownPackfile);
        if (exclude.Contains(levelFile, StringComparer.OrdinalIgnoreCase))
        {
            throw new AutomationException(AutomationErrorCodes.Usage, $"'{levelFile}' is the level itself: a level packfile always holds it.");
        }

        LevelBuildState state = _host.BuildState;
        bool needsBuild = CompiledGeometryState.IsMissing(doc.Rfl)
            || (CompiledGeometryState.HasBrushes(doc.Rfl) && (state.GeometryDirty || state.GeometryIsPreview));
        bool needsSave = doc.IsDirty || needsBuild;
        if (needsSave)
        {
            RequireSavable(doc);
        }

        var notes = new List<string>();
        SaveResult? saved = null;
        EditorDocument source = doc;
        try
        {
            byte[] levelBytes;
            if (needsSave && dryRun)
            {
                source = await SavedCopyAsync(doc, needsBuild, ct);
                levelBytes = source.SaveToBytes();
                notes.Add($"The level has unsaved changes or no current build: a real run first saves {levelFile}{(needsBuild ? " with a sealed, unlit build" : string.Empty)}. totalBytes is an estimate.");
            }
            else
            {
                if (needsSave)
                {
                    saved = await SaveCoreAsync(levelPath, Prefix(r), ct, rebuildsPackfile: true);
                }

                levelBytes = await File.ReadAllBytesAsync(levelPath, ct);
            }

            DependencyScanResult scan = DependencyScanner.Scan(source.Rfl, new VfsDependencyResolver(vfs), _host.CreateScanOptions());
            var plan = new PackfileBuildPlan(scan, levelFile, target) { BlockOnMissing = false };
            var dropped = new List<DroppedFileDto>();
            void Drop(PackDependency d, string reason) => dropped.Add(new DroppedFileDto
            {
                Name = d.FileName,
                Kind = Dto.Camel(d.Kind.ToString()),
                Reason = reason,
            });

            int stock = 0;
            foreach (PackfileBuildItem item in plan.AllItems)
            {
                if (item.WillPack)
                {
                    if (exclude.Contains(item.FileName, StringComparer.OrdinalIgnoreCase))
                    {
                        item.Include = false;
                        Drop(item.Dependency, "excluded");
                    }
                }
                else if (AssetListing.StatusOf(item.Dependency) == AssetStatus.Stock)
                {
                    stock++;
                }
                else
                {
                    Drop(item.Dependency, item.Status == DependencyStatus.Missing
                        ? "missing: no mounted folder or packfile has it"
                        : $"in {AssetListing.SourceOf(item.Dependency)}: files of other packfiles are not copied, so players need that packfile");
                }
            }

            foreach (string name in exclude.Where(n => !dropped.Any(d => string.Equals(d.Name, n, StringComparison.OrdinalIgnoreCase))))
            {
                notes.Add($"exclude: the level would not pack a file named '{name}'.");
            }

            ct.ThrowIfCancellationRequested();
            PackfileBuildResult result = dryRun ? plan.Preview(levelBytes) : plan.Build(levelBytes);
            foreach ((IReadOnlyList<string> names, string reason) in new[]
            {
                (result.SkippedUnreadable, "unreadable: the file could not be read"),
                (result.SkippedNameTooLong, "name too long for a packfile entry"),
            })
            {
                foreach (string name in names)
                {
                    Drop(plan.AllItems.First(i => i.WillPack && i.FileName == name).Dependency, reason);
                }
            }

            if (!isOwn)
            {
                if (dryRun && needsSave && File.Exists(ownPackfile))
                {
                    notes.Add($"{Path.GetFileName(ownPackfile)} beside the level would hold an older copy of it, and Red Faction loads a level from a packfile before the loose file: package without out to rebuild it, or delete it.");
                }
                else if (StalePackfileCheck.NoteFor(levelPath) is { } stale)
                {
                    notes.Add(stale);
                }
            }

            _host.ReportActivity($"{Prefix(r)} {(dryRun ? "package (dry run)" : "packaged")} {Path.GetFileName(target)} — {result.PackedFiles.Count} file(s)");
            return Ok(r.Command, new PackageResult
            {
                Path = target,
                DryRun = dryRun,
                Files = result.PackedFiles.ToList(),
                TotalBytes = result.TotalBytes,
                Dropped = dropped.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Name, StringComparer.Ordinal).ToList(),
                StockSkipped = stock,
                Saved = saved,
                Notes = notes,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AutomationException(AutomationErrorCodes.Io, $"Could not package {levelFile}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Checks where a packfile may go: a .vpp inside the allowed folders, never inside the RF install except under its
    /// <c>user_maps</c>, and not over an existing file unless that is the level's own packfile or overwriting is allowed.
    /// </summary>
    private string RequirePackfileTarget(string path, string ownPackfile, bool allowDestructive)
    {
        if (!path.Trim().EndsWith(".vpp", StringComparison.OrdinalIgnoreCase))
        {
            throw new AutomationException(AutomationErrorCodes.Usage, $"A packfile must end in .vpp: {path}");
        }

        string full = _host.PathPolicy.Require(path, "write the packfile");
        if (_host.RfInstallDir is { Length: > 0 } install
            && (PathAllowList.ResolveLinks(full) is null
                || (PathAllowList.IsUnder(full, install) && !PathAllowList.IsUnder(full, Path.Combine(install, "user_maps")))))
        {
            throw new AutomationException(AutomationErrorCodes.PathNotAllowed,
                $"Refusing to write the packfile '{full}': inside the Red Faction install, packfiles may only go under user_maps.");
        }

        if (File.Exists(full) && !PathAllowList.SameFile(full, ownPackfile) && !allowDestructive)
        {
            throw new AutomationException(AutomationErrorCodes.DestructiveNotAllowed, Policy is null
                ? $"'{full}' already exists and is not the level's own packfile. Pass --allow-destructive to replace it."
                : $"'{full}' already exists and is not the level's own packfile; replacing it needs a session started with destructive actions allowed.");
        }

        return full;
    }

    /// <summary>
    /// A private copy of the level as a save would leave it: mover copies refreshed and, when
    /// <paramref name="build"/>, a sealed build applied. The open document is not touched.
    /// </summary>
    private async Task<EditorDocument> SavedCopyAsync(EditorDocument doc, bool build, CancellationToken ct)
    {
        EditorDocument copy = EditorDocument.OpenBytes(doc.Rfl.Save(updateTimestamp: false), doc.Path);
        var movers = new MoverService(doc);
        var copyMovers = new MoverService(copy);
        List<Group> original = movers.Movers.ToList();
        foreach ((Group mover, _) in movers.StaleMovers())
        {
            copyMovers.SyncMemberCopies(copyMovers.Movers[original.IndexOf(mover)]);
        }

        if (build)
        {
            AssetVfs? vfs = _host.Assets;
            BuildSettings settings = _host.BuildSettings;
            CompiledLevel compiled = await Task.Run(
                () => LevelOperations.Compile(copy, vfs, settings, sealedBuild: true, bakeLighting: false, shadows: false, traits: null, ct), ct);
            LevelOperations.Apply(copy, compiled);
        }

        copy.Rfl.UpgradeToAlpine();
        return copy;
    }

    /// <summary>A list-of-names argument: a JSON array of strings, or one comma-separated string.</summary>
    private static IReadOnlyList<string> NameList(AutomationRequest r, string name)
    {
        if (r.Args[name] is not JsonArray list)
        {
            return (Str(r, name) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        return list
            .Select(n => n is JsonValue v && v.TryGetValue(out string? s)
                ? s.Trim()
                : throw new AutomationException(AutomationErrorCodes.Usage, $"Argument '{name}' must be a list of names."))
            .Where(s => s.Length > 0)
            .ToList();
    }
}
