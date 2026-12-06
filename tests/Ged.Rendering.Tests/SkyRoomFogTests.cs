using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Ged.Core.IO.Rfl;
using Ged.Core.IO.Rfl.Sections;
using Ged.Core.IO.Tex;
using Ged.Core.Model;
using Ged.Rendering.Graphics;
using Ged.Rendering.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Ged.Rendering.Tests;

/// <summary>
/// The sky room draws unfogged, as the game draws it: RF's sky-room pass sets its render mode with fog not allowed
/// (RF.exe FUN_005536c0: gr_mode(WRAP, TEXTURE, TEXTURE, ALPHA, FULL|READ, FOG_NOT_ALLOWED)), so with the level's distance
/// fog on, a sky box far beyond the fog's far plane still shows at full strength while the playable level fades. Rendered
/// on Direct3D 11 and OpenGL (each skips when unavailable); artifacts: sky_fog_{backend}_{off,before,after}.png.
/// </summary>
[Collection(GpuTestCollection.Name)]
public sealed class SkyRoomFogTests
{
    private const int W = 320;
    private const int H = 240;

    private readonly ITestOutputHelper _out;

    public SkyRoomFogTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// The camera at the origin looking +Z: the playable room's wall fills the left half at 20 m, and through a portal
    /// (not drawn, as in the default view) the sky room's wall fills the right half at 60 m — past the 40 m fog end.
    /// </summary>
    private static RflFile Level()
    {
        var geo = new Geometry();
        geo.Textures.Add("wall.tga");
        geo.Textures.Add("sky.tga");
        for (int r = 0; r < 2; r++)
        {
            geo.Rooms.Add(new Room { Id = 0x70000001 + r, IsSkyroom = (byte)(r == 1 ? 1 : 0) });
            geo.SubroomLists.Add(new SubroomList { RoomIndex = r });
        }

        void Quad(int room, int texture, float x0, float x1, float y0, float y1, float z, int portal = 0)
        {
            int v = geo.Vertices.Count;
            geo.Vertices.Add(new Vec3(x0, y0, z));
            geo.Vertices.Add(new Vec3(x0, y1, z));
            geo.Vertices.Add(new Vec3(x1, y1, z));
            geo.Vertices.Add(new Vec3(x1, y0, z));
            var face = new Face
            {
                Texture = texture,
                SurfaceIndex = -1,
                RoomIndex = room,
                FaceId = geo.Faces.Count,
                PortalIndexPlus2 = portal,
                Plane = new RfPlane(new Vec3(0, 0, -1), z),
            };
            for (int i = 0; i < 4; i++)
            {
                face.Vertices.Add(new FaceVertex { Index = v + i, TextureCoords = new Uv(i is 2 or 3 ? 1 : 0, i is 1 or 2 ? 1 : 0) });
            }

            geo.Faces.Add(face);
        }

        Quad(room: 0, texture: 0, -60f, -0.5f, -60f, 60f, 20f);              // the playable room's wall
        Quad(room: 0, texture: -1, 0.5f, 30f, -30f, 30f, 10f, portal: 2);     // the portal toward the sky
        Quad(room: 1, texture: 1, 0.5f, 400f, -300f, 300f, 60f);             // the sky room's wall

        var rfl = new RflFile();
        rfl.Header.Version = 0xC8;
        rfl.Header.LevelName = "skyfog";
        rfl.Sections.Add(new RflSection((uint)SectionType.StaticGeometry, Array.Empty<byte>())
        {
            Content = new GeometrySection { Geometry = geo },
            Dirty = true,
        });
        rfl.Sections.Add(new RflSection((uint)SectionType.End, Array.Empty<byte>()));
        return rfl;
    }

    [Fact]
    public void Sky_Room_Batches_Are_Marked_Unfogged_And_Level_Batches_Are_Not()
    {
        RenderScene scene = SceneBuilder.Build(Level(), new SceneBuildOptions { IncludeMovers = false, IncludeObjects = false });
        Assert.True(Assert.Single(scene.Batches, b => b.TextureName == "sky.tga").NoFog);
        Assert.False(Assert.Single(scene.Batches, b => b.TextureName == "wall.tga").NoFog);
    }

    [Theory]
    [InlineData(GraphicsBackend.Direct3D11)]
    [InlineData(GraphicsBackend.OpenGl)]
    public void With_Fog_On_The_Sky_Room_Keeps_Its_Unfogged_Colour_And_The_Level_Fades(GraphicsBackend backend)
    {
        using GraphicsDevice? gd = RenderTestSupport.TryCreateDevice(backend, out string reason);
        if (gd is null)
        {
            _out.WriteLine($"Skipping {backend}: {reason}");
            return;
        }

        RenderScene scene = SceneBuilder.Build(Level(), new SceneBuildOptions { IncludeMovers = false, IncludeObjects = false });
        var camera = new Camera { Position = Vector3.Zero };
        camera.LookAt(Vector3.Zero, new Vector3(0, 0, 1));
        var fog = FogSettings.FromLevel(new Vector3(0.55f, 0.6f, 0.7f), 40f);
        var black = new Vector4(0, 0, 0, 1);

        byte[] Render(FogSettings? f) =>
            OffscreenRenderer.Render(gd, scene, null, camera, RenderMode.RoomColors, W, H, f, disableBackfaceCulling: true, clearColor: black);

        byte[] off = Render(null);
        byte[] after = Render(fog);

        // What the viewport drew before the sky room was exempt: every batch fogged.
        foreach (GeometryBatch b in scene.Batches)
        {
            b.NoFog = false;
        }

        byte[] before = Render(fog);
        string name = backend == GraphicsBackend.Direct3D11 ? "d3d11" : "gl";
        File.WriteAllBytes(Path.Combine(RenderTestSupport.ArtifactsDir, $"sky_fog_{name}_off.png"), PngWriter.Encode(W, H, off));
        File.WriteAllBytes(Path.Combine(RenderTestSupport.ArtifactsDir, $"sky_fog_{name}_before.png"), PngWriter.Encode(W, H, before));
        File.WriteAllBytes(Path.Combine(RenderTestSupport.ArtifactsDir, $"sky_fog_{name}_after.png"), PngWriter.Encode(W, H, after));

        (int x, int y) level = (W / 4, H / 2), sky = (3 * W / 4, H / 2);
        byte[] skyColour = Pixel(off, sky), levelColour = Pixel(off, level);
        byte[] fogColour = { 140, 153, 179 };
        _out.WriteLine($"{backend}: sky off {Show(skyColour)} after {Show(Pixel(after, sky))} before {Show(Pixel(before, sky))}; level off {Show(levelColour)} after {Show(Pixel(after, level))}");

        Assert.True(Distance(skyColour, levelColour) > 30, "the two rooms should draw in different room colours");
        Assert.True(Distance(skyColour, fogColour) > 30, "the sky room's colour should differ from the fog colour");

        // The sky room: the unfogged colour, over its whole half (a 1-step tolerance for rounding).
        Assert.True(Distance(Pixel(after, sky), skyColour) <= 1, $"sky pixel {Show(Pixel(after, sky))} should equal the unfogged {Show(skyColour)}");
        int skyDiffer = 0;
        for (int yy = H / 4; yy < 3 * H / 4; yy++)
        {
            for (int xx = W / 2 + 8; xx < W - 8; xx++)
            {
                if (Distance(Pixel(after, (xx, yy)), Pixel(off, (xx, yy))) > 1)
                {
                    skyDiffer++;
                }
            }
        }

        Assert.Equal(0, skyDiffer);

        // The playable room is still fogged: moved toward the fog colour, not to it (20 m of a 4-40 m ramp).
        byte[] fogged = Pixel(after, level);
        Assert.True(Distance(fogged, levelColour) > 12, $"level pixel {Show(fogged)} should be fogged away from {Show(levelColour)}");
        Assert.True(Distance(fogged, fogColour) < Distance(levelColour, fogColour), "the fogged level pixel should lie nearer the fog colour");

        // Before: the sky beyond the fog end drew as the fog colour.
        Assert.True(Distance(Pixel(before, sky), fogColour) <= 2, $"the old fogged sky pixel {Show(Pixel(before, sky))} should be the fog colour");
    }

    private static byte[] Pixel(byte[] rgba, (int X, int Y) p)
    {
        int i = ((p.Y * W) + p.X) * 4;
        return new[] { rgba[i], rgba[i + 1], rgba[i + 2] };
    }

    private static int Distance(byte[] a, byte[] b) => Enumerable.Range(0, 3).Max(i => Math.Abs(a[i] - b[i]));

    private static string Show(byte[] c) => $"({c[0]}, {c[1]}, {c[2]})";
}
