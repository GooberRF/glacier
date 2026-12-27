using System;
using System.IO;
using System.Linq;
using Ged.Core.Editor;
using Ged.Core.IO.Tex;
using Ged.Core.IO.Vpp;
using Ged.Core.Model;

namespace Ged.Automation.Tests;

/// <summary>
/// A tiny Red Faction install in a temp folder: maps1.vpp (stock), mod.vpp (another packfile), and one loose texture in
/// user_maps/textures. Its level uses one texture of each, plus one nothing has.
/// </summary>
internal sealed class AssetInstall : IDisposable
{
    public const string Stock = "tst_stock.png";
    public const string Mod = "tst_mod.png";
    public const string Custom = "tst_custom.png";
    public const string Missing = "tst_gone.tga";

    private readonly TempDir _dir = new();

    public AssetInstall()
    {
        Directory.CreateDirectory(Textures);
        Vpp("maps1.vpp", Stock);
        Vpp("mod.vpp", Mod);
        File.WriteAllBytes(Path.Combine(Textures, Custom), Png(0));
        Levels = Directory.CreateDirectory(Path.Combine(_dir.Path, "levels")).FullName;
    }

    /// <summary>The install folder.</summary>
    public string Root => Path.Combine(_dir.Path, "rf");

    public string UserMaps => Path.Combine(Root, "user_maps");

    public string Textures => Path.Combine(UserMaps, "textures");

    /// <summary>A folder outside the install for level files.</summary>
    public string Levels { get; }

    /// <summary>An 8 x 8 texture of one colour.</summary>
    public static byte[] Png(byte red)
    {
        var px = new byte[8 * 8 * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = red;
            px[i + 1] = 200;
            px[i + 3] = 255;
        }

        return PngWriter.Encode(8, 8, px);
    }

    /// <summary>
    /// Writes the two-room level (no compiled geometry) with <paramref name="first"/> on its first brush and
    /// <paramref name="second"/> added to the second one's texture list.
    /// </summary>
    public string WriteLevel(string name, string[] first, string[] second)
    {
        EditorDocument doc = TestLevels.RoomDocument();
        Brush[] brushes = LevelOperations.Brushes(doc).ToArray();
        foreach ((Brush brush, string[] textures) in new[] { (brushes[0], first), (brushes[1], second) })
        {
            // One texture per face, going round the list, so a build keeps every one of them.
            brush.Geometry.Textures.Clear();
            brush.Geometry.Textures.AddRange(textures);
            for (int i = 0; i < brush.Geometry.Faces.Count; i++)
            {
                brush.Geometry.Faces[i].Texture = i % textures.Length;
            }
        }

        string path = Path.Combine(Levels, name);
        doc.Save(path, updateTimestamp: false);
        return path;
    }

    /// <summary>The level using one texture of each origin.</summary>
    public string WriteMixedLevel(string name = "mix.rfl") =>
        WriteLevel(name, new[] { Stock, Mod, Custom, Missing }, new[] { Custom });

    public void Dispose() => _dir.Dispose();

    private void Vpp(string name, string file)
    {
        var vpp = new VppBuilder();
        vpp.Add(file, Png(100));
        vpp.Write(Path.Combine(Root, name));
    }
}
