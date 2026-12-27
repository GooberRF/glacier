namespace Ged.Core.Assets;

/// <summary>Options controlling how <see cref="GameMount"/> assembles a game install's VFS.</summary>
public sealed class GameMountOptions
{
    /// <summary>Mount <c>alpinefaction.vpp</c> (above base VPPs) when present. Default true.</summary>
    public bool MountAlpineVpp { get; set; } = true;

    /// <summary>The user-maps directory name under the install root. Default "user_maps".</summary>
    public string UserMapsDirName { get; set; } = "user_maps";

    /// <summary>Extra directories to mount at the very top (highest priority), in order.</summary>
    public IReadOnlyList<string> ExtraDirectories { get; set; } = Array.Empty<string>();

    /// <summary>Extra VPP files to mount just above the base VPPs, in order.</summary>
    public IReadOnlyList<string> ExtraVpps { get; set; } = Array.Empty<string>();
}

/// <summary>
/// Assembles an <see cref="AssetVfs"/> for a real Red Faction install, mirroring the
/// game + Alpine editor mount order (highest priority first):
/// <list type="number">
/// <item>caller-supplied extra directories,</item>
/// <item><c>user_maps/textures/&lt;subdir&gt;</c> as "Custom - &lt;subdir&gt;" categories (sorted),</item>
/// <item><c>user_maps/textures</c> ("Custom" root),</item>
/// <item><c>user_maps</c> loose files (meshes/levels),</item>
/// <item>install-root loose files,</item>
/// <item>caller-supplied extra VPPs, then <c>alpinefaction.vpp</c>,</item>
/// <item>base-game VPPs (alphabetical).</item>
/// </list>
/// Loose content overriding packfiles matches RF's <c>file_add_path</c> search paths;
/// the "Custom - &lt;dir&gt;" categories match Alpine's editor_patch/textures.cpp.
/// </summary>
public static class GameMount
{
    private static readonly string[] LooseAssetExtensions =
    {
        ".tga", ".vbm", ".dds", ".atx", ".png", ".jpg", ".jpeg",
        ".v3m", ".v3c", ".vcm", ".v3d", ".rfa", ".vfx",
        ".wav", ".ogg", ".tbl", ".rfl",
        ".txt", // texture-list files (maps*.txt / maps_af.txt) may be overridden loose
    };

    private const string AlpineVppName = "alpinefaction.vpp";

    /// <summary>Builds the standard VFS for the install rooted at <paramref name="installDir"/>.</summary>
    public static AssetVfs Mount(string installDir, GameMountOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(installDir);
        if (!Directory.Exists(installDir))
        {
            throw new DirectoryNotFoundException($"RF install directory not found: {installDir}");
        }

        options ??= new GameMountOptions();
        var sources = new List<IAssetSource>();

        // 1. Caller-supplied top-priority directories.
        foreach (string dir in options.ExtraDirectories)
        {
            if (Directory.Exists(dir))
            {
                sources.Add(new DirectoryAssetSource(dir, recursive: false, extensions: LooseAssetExtensions));
            }
        }

        // 2-5. The install's own loose folders.
        foreach ((string dir, string? category, string[] extensions) in LooseFolders(installDir, options))
        {
            sources.Add(new DirectoryAssetSource(dir, category, recursive: false, extensions: extensions));
        }

        // 6a. Caller-supplied extra VPPs.
        foreach (string vpp in options.ExtraVpps)
        {
            if (File.Exists(vpp))
            {
                sources.Add(VppAssetSource.Open(vpp));
            }
        }

        // 6b. alpinefaction.vpp, if present and enabled.
        string alpineVpp = Path.Combine(installDir, AlpineVppName);
        if (options.MountAlpineVpp && File.Exists(alpineVpp))
        {
            sources.Add(VppAssetSource.Open(alpineVpp));
        }

        // 7. Base-game VPPs (alphabetical), excluding the Alpine VPP already mounted.
        foreach (string vpp in Directory.EnumerateFiles(installDir, "*.vpp")
                     .OrderBy(v => Path.GetFileName(v), StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetFileName(vpp).Equals(AlpineVppName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            sources.Add(VppAssetSource.Open(vpp));
        }

        return new AssetVfs(sources);
    }

    /// <summary>
    /// Brings a mounted install up to date with its loose folders (<see cref="AssetVfs.Rescan"/>). Folders created
    /// after the mount (<c>user_maps</c>, <c>user_maps/textures</c> or a texture sub-folder) are mounted at their
    /// standard place first, so their files count as added.
    /// </summary>
    public static AssetRescanResult Rescan(AssetVfs vfs, string installDir, GameMountOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(vfs);
        ArgumentNullException.ThrowIfNull(installDir);
        options ??= new GameMountOptions();
        AssetRescanResult result = vfs.Rescan();
        int added = result.Added;

        // Lowest priority first: each new folder goes directly above the standard folder that follows it.
        IAssetSource? below = null;
        foreach ((string dir, string? category, string[] extensions) in LooseFolders(installDir, options).AsEnumerable().Reverse())
        {
            IAssetSource? mounted = vfs.Sources.FirstOrDefault(s => s is DirectoryAssetSource d && SamePath(d.DirectoryPath, dir));
            if (mounted is null)
            {
                mounted = new DirectoryAssetSource(dir, category, recursive: false, extensions: extensions);
                int at = below is null ? 0 : vfs.Sources.ToList().IndexOf(below);
                vfs.InsertSource(at, mounted);
                added += mounted.EnumerateFiles().Count();
            }

            below = mounted;
        }

        return new AssetRescanResult(added, result.Removed);
    }

    /// <summary>The loose folders of an install that exist now, in mount order, with their category and file types.</summary>
    private static List<(string Dir, string? Category, string[] Extensions)> LooseFolders(string installDir, GameMountOptions options)
    {
        var folders = new List<(string, string?, string[])>();
        string userMaps = Path.Combine(installDir, options.UserMapsDirName);
        string userTextures = Path.Combine(userMaps, "textures");

        // user_maps/textures/<subdir> as "Custom - <subdir>" categories, then the textures folder itself ("Custom").
        if (Directory.Exists(userTextures))
        {
            foreach (string sub in Directory.EnumerateDirectories(userTextures)
                         .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                folders.Add((sub, "Custom - " + Path.GetFileName(sub), TextureExtensions));
            }

            folders.Add((userTextures, "Custom", TextureExtensions));
        }

        // user_maps loose files (meshes/levels/etc.).
        if (Directory.Exists(userMaps))
        {
            folders.Add((userMaps, null, LooseAssetExtensions));
        }

        // Install-root loose files (mod overrides dropped next to the exe).
        folders.Add((installDir, null, LooseAssetExtensions));
        return folders;
    }

    private static bool SamePath(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static readonly string[] TextureExtensions =
    {
        ".tga", ".vbm", ".dds", ".atx", ".png", ".jpg", ".jpeg",
    };
}
