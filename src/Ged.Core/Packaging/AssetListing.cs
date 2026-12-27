using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ged.Core.Assets;
using Ged.Core.IO.Rfl;

namespace Ged.Core.Packaging;

/// <summary>Who has an asset the level references.</summary>
public enum AssetStatus
{
    /// <summary>In a retail Red Faction packfile or <c>alpinefaction.vpp</c>: every player has it.</summary>
    Stock,

    /// <summary>A loose file or a file of another packfile: players need it with the level.</summary>
    Custom,

    /// <summary>No mounted folder or packfile has it.</summary>
    Missing,

    /// <summary>Not looked up: no asset library is mounted.</summary>
    Unknown,
}

/// <summary>One asset the level references.</summary>
/// <param name="Name">The file that is used (the reference as written when nothing resolves).</param>
/// <param name="Kind">What the level uses it as (the first use found).</param>
/// <param name="Status">Who has the file.</param>
/// <param name="Source">The loose file's full path, or the packfile's file name; null when it does not resolve.</param>
/// <param name="References">How many places reference it (objects, brushes, or files that pull it in).</param>
public sealed record AssetRow(string Name, DependencyKind Kind, AssetStatus Status, string? Source, int References);

/// <summary>
/// The level's assets as one flat list: <see cref="DependencyScanner.Scan"/> with the origin of each file. Shared by
/// the <c>dependencies</c> command and the Lua <c>assets.dependencies()</c>.
/// </summary>
public static class AssetListing
{
    /// <summary>The broad kind names <see cref="KindFilter"/> accepts besides the exact kinds.</summary>
    public static readonly IReadOnlyList<string> KindGroups = new[] { "texture", "mesh", "sound", "animation" };

    /// <summary>
    /// Every asset <paramref name="rfl"/> references, sorted by name. Without a <paramref name="vfs"/> the references
    /// are listed as the level writes them, with <see cref="AssetStatus.Unknown"/>.
    /// </summary>
    public static IReadOnlyList<AssetRow> List(RflFile rfl, AssetVfs? vfs, DependencyScanOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rfl);
        IDependencyResolver resolver = vfs is null ? NoLibrary.Instance : new VfsDependencyResolver(vfs);
        return DependencyScanner.Scan(rfl, resolver, options).All
            .Select(d => new AssetRow(d.FileName, d.Kind, vfs is null ? AssetStatus.Unknown : StatusOf(d), SourceOf(d), d.Referers.Count))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Who has the file of <paramref name="dependency"/>.</summary>
    public static AssetStatus StatusOf(PackDependency dependency)
    {
        ArgumentNullException.ThrowIfNull(dependency);
        return dependency.Status switch
        {
            DependencyStatus.Missing => AssetStatus.Missing,
            DependencyStatus.BaseGameSkipped when IsGamePackfile(dependency.SourceDescription) => AssetStatus.Stock,
            _ => AssetStatus.Custom,
        };
    }

    /// <summary>The loose file's path, or the packfile's file name; null for a missing file.</summary>
    public static string? SourceOf(PackDependency dependency)
    {
        ArgumentNullException.ThrowIfNull(dependency);
        return dependency.LoosePath ?? (dependency.SourceDescription is { } s ? Path.GetFileName(s) : null);
    }

    /// <summary>
    /// The filter for a kind name, or null when the name is unknown: an exact <see cref="DependencyKind"/> in any
    /// case (<c>faceTexture</c>), or one of <see cref="KindGroups"/>.
    /// </summary>
    public static Func<DependencyKind, bool>? KindFilter(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        switch (name.Trim().ToLowerInvariant())
        {
            case "texture":
                return k => VfsDependencyResolver.ClassOf(k) == VfsDependencyResolver.RefClass.Texture;
            case "mesh":
                return k => VfsDependencyResolver.ClassOf(k) == VfsDependencyResolver.RefClass.Mesh;
            case "sound":
                return k => VfsDependencyResolver.ClassOf(k) == VfsDependencyResolver.RefClass.Sound;
            case "animation":
                return k => VfsDependencyResolver.ClassOf(k) == VfsDependencyResolver.RefClass.Animation;
        }

        foreach (DependencyKind kind in Enum.GetValues<DependencyKind>())
        {
            if (string.Equals(kind.ToString(), name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return k => k == kind;
            }
        }

        return null;
    }

    private static bool IsGamePackfile(string? source) =>
        source is not null && (StockContent.IsStockPackfile(source)
            || string.Equals(Path.GetFileName(source), StockContent.AlpinePackfile, StringComparison.OrdinalIgnoreCase));

    private sealed class NoLibrary : IDependencyResolver
    {
        public static readonly NoLibrary Instance = new();

        public DependencyResolution? Resolve(DependencyKind kind, string fileName) => null;
    }
}
