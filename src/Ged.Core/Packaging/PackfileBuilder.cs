using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Ged.Core.IO.Vpp;

namespace Ged.Core.Packaging;

/// <summary>The result of writing a level packfile: what got packed and what was dropped, with reasons.</summary>
public sealed class PackfileBuildResult
{
    public required string OutputPath { get; init; }

    /// <summary>Bare file names written to the VPP, in order (the level .rfl is first).</summary>
    public required IReadOnlyList<string> PackedFiles { get; init; }

    /// <summary>Files that were requested but could not be read (missing on disk at pack time).</summary>
    public required IReadOnlyList<string> SkippedUnreadable { get; init; }

    /// <summary>Files skipped because their name does not fit the VPP 60-byte name field.</summary>
    public required IReadOnlyList<string> SkippedNameTooLong { get; init; }

    /// <summary>Total logical byte size of the packed files (before VPP alignment padding).</summary>
    public long TotalBytes { get; init; }
}

/// <summary>
/// Assembles a Create-Level-Packfile <c>.vpp</c> via <see cref="VppBuilder"/>. The
/// level <c>.rfl</c> is always the first entry — matching RED-produced level packs,
/// where the engine loads the map by its packfile and expects the level record up
/// front — followed by the selected dependency files. Missing files are skipped
/// gracefully (Alpine behaviour); duplicate names and over-long names are dropped
/// with a reason rather than aborting the build.
/// </summary>
public static class PackfileBuilder
{
    /// <summary>
    /// Writes <paramref name="outputPath"/> containing the level record first, then
    /// the readable, selected <paramref name="dependencies"/> (deduplicated by name).
    /// </summary>
    public static PackfileBuildResult Build(
        byte[] levelRflBytes,
        string levelFileName,
        IEnumerable<PackDependency> dependencies,
        string outputPath)
    {
        var builder = new VppBuilder();
        PackfileBuildResult result = Select(levelRflBytes, levelFileName, dependencies, outputPath, (name, data) => builder.Add(name, data));

        // Written beside the target first and then moved over it, so an existing packfile is replaced in place only by
        // a complete one (a failed write leaves the old packfile as it was).
        string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = outputPath + ".tmp";
        try
        {
            builder.Write(temp);
            File.Move(temp, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        return result;
    }

    /// <summary>What <see cref="Build"/> would write for the same arguments; nothing is written.</summary>
    public static PackfileBuildResult Preview(
        byte[] levelRflBytes,
        string levelFileName,
        IEnumerable<PackDependency> dependencies,
        string outputPath) =>
        Select(levelRflBytes, levelFileName, dependencies, outputPath, (_, _) => { });

    /// <summary>The one selection both a build and its preview use: hands every packed file to <paramref name="add"/>, in order.</summary>
    private static PackfileBuildResult Select(
        byte[] levelRflBytes,
        string levelFileName,
        IEnumerable<PackDependency> dependencies,
        string outputPath,
        Action<string, byte[]> add)
    {
        ArgumentNullException.ThrowIfNull(levelRflBytes);
        ArgumentException.ThrowIfNullOrEmpty(levelFileName);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);

        var packed = new List<string>();
        var unreadable = new List<string>();
        var tooLong = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        // Level record first.
        if (!FitsNameField(levelFileName))
        {
            throw new ArgumentException($"Level file name '{levelFileName}' is too long for a VPP entry.", nameof(levelFileName));
        }

        add(levelFileName, levelRflBytes);
        seen.Add(levelFileName);
        packed.Add(levelFileName);
        total += levelRflBytes.Length;

        foreach (PackDependency dep in dependencies)
        {
            string name = dep.FileName;
            if (seen.Contains(name))
            {
                continue; // already packed (dedupe; e.g. shared texture)
            }

            if (!FitsNameField(name))
            {
                tooLong.Add(name);
                continue;
            }

            byte[]? data = dep.Read?.Invoke();
            if (data is null)
            {
                unreadable.Add(name);
                continue;
            }

            add(name, data);
            seen.Add(name);
            packed.Add(name);
            total += data.Length;
        }

        return new PackfileBuildResult
        {
            OutputPath = outputPath,
            PackedFiles = packed,
            SkippedUnreadable = unreadable,
            SkippedNameTooLong = tooLong,
            TotalBytes = total,
        };
    }

    private static bool FitsNameField(string name) =>
        Encoding.Latin1.GetByteCount(name) < VppFormat.NameFieldSize;
}
