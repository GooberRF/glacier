using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Ged.Automation.Tools;
using Ged.Cli;
using Ged.Cli.Mcp;
using Ged.Core.IO.Vpp;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using Xunit;
using Xunit.Abstractions;

namespace Ged.Automation.Tests.Mcp;

/// <summary>
/// Handing a level and its assets over: dependencies, refresh_assets, package_level, the lint keys, a level opened at
/// start-up and the tool profiles.
/// </summary>
[Collection(GpuRenderCollection.Name)]
public sealed class McpAssetToolTests
{
    private readonly ITestOutputHelper _output;

    public McpAssetToolTests(ITestOutputHelper output) => _output = output;

    private static Task<McpTestSession> Start(AssetInstall install, bool destructive = false) =>
        McpTestSession.StartAsync(new McpLaunchOptions { RfDir = install.Root, AllowDestructive = destructive });

    private static string[] Names(JsonNode? list) => list!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    private static string[] EntriesOf(string vpp)
    {
        using VppArchive archive = VppArchive.Open(vpp);
        return archive.Entries.Select(e => e.Name).ToArray();
    }

    // ---- dependencies ---------------------------------------------------------------------------

    [Fact]
    public async Task Dependencies_Tell_Stock_Custom_And_Missing_Files_Apart()
    {
        using var install = new AssetInstall();
        await using McpTestSession s = await Start(install);
        await s.OkAsync("open_level", new { path = install.WriteMixedLevel() });

        JsonObject all = await s.OkAsync("dependencies", new { kind = "texture" });
        JsonObject Row(string name) => all["assets"]!.AsArray().Single(a => a!["name"]!.GetValue<string>() == name)!.AsObject();
        Assert.Equal("stock", Row(AssetInstall.Stock)["status"]!.GetValue<string>());
        Assert.Equal("maps1.vpp", Row(AssetInstall.Stock)["source"]!.GetValue<string>());
        Assert.Equal("custom", Row(AssetInstall.Mod)["status"]!.GetValue<string>());
        Assert.Equal("mod.vpp", Row(AssetInstall.Mod)["source"]!.GetValue<string>());
        Assert.Equal("custom", Row(AssetInstall.Custom)["status"]!.GetValue<string>());
        Assert.Equal(Path.Combine(install.Textures, AssetInstall.Custom), Row(AssetInstall.Custom)["source"]!.GetValue<string>());
        Assert.Equal("faceTexture", Row(AssetInstall.Custom)["kind"]!.GetValue<string>());
        Assert.Equal(2, Row(AssetInstall.Custom)["references"]!.GetValue<int>()); // both brushes
        Assert.Equal("missing", Row(AssetInstall.Missing)["status"]!.GetValue<string>());
        Assert.Null(Row(AssetInstall.Missing)["source"]);

        // Missing files lead, filters narrow, a limit cuts and says so.
        Assert.Equal("missing", all["assets"]![0]!["status"]!.GetValue<string>());
        JsonObject custom = await s.OkAsync("dependencies", new { status = "custom", limit = 1 });
        Assert.Equal(2, custom["total"]!.GetValue<int>());
        Assert.Single(custom["assets"]!.AsArray());
        Assert.True(custom["truncated"]!.GetValue<bool>());
        Assert.Equal(2, custom["counts"]!["custom"]!.GetValue<int>());
        JsonObject bad = await s.FailAsync("dependencies", AutomationErrorCodes.Usage, new { kind = "sprite" });
        Assert.Contains("faceTexture", bad["message"]!.GetValue<string>());

        // The Lua member returns the same rows.
        JsonObject lua = await s.OkAsync("run_lua", new
        {
            code = "local t = {} for _, d in ipairs(assets.dependencies()) do t[#t + 1] = d.name .. '|' .. d.status .. '|' .. tostring(d.source) .. '|' .. d.references end return table.concat(t, '\\n')",
            dry_run = true,
        });
        JsonObject every = await s.OkAsync("dependencies");
        Assert.Equal(
            every["assets"]!.AsArray().Select(a => $"{a!["name"]}|{a["status"]}|{a["source"]?.GetValue<string>() ?? "nil"}|{a["references"]}").OrderBy(x => x, StringComparer.Ordinal),
            lua["returnValue"]!.GetValue<string>().Split('\n').OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Dependencies_Without_An_Install_Say_They_Were_Not_Looked_Up()
    {
        await using McpTestSession s = await McpTestSession.StartAsync();
        await s.OkAsync("open_level", new { path = s.WriteRoomLevel() });
        JsonObject d = await s.OkAsync("dependencies");
        Assert.False(d["available"]!.GetValue<bool>());
        Assert.NotEmpty(d["assets"]!.AsArray());
        Assert.All(d["assets"]!.AsArray(), a => Assert.Equal("unknown", a!["status"]!.GetValue<string>()));
        await s.FailAsync("package_level", AutomationErrorCodes.Usage);
    }

    // ---- refresh_assets -------------------------------------------------------------------------

    [Fact]
    public async Task A_Texture_Added_After_Start_Is_Listed_And_Rendered_After_A_Refresh()
    {
        using var install = new AssetInstall();
        await using McpTestSession s = await Start(install);
        await s.OkAsync("open_level", new { path = install.WriteLevel("late.rfl", new[] { "tst_late.png" }, new[] { "tst_late.png" }) });

        async Task<int> Listed(string filter) => (await s.OkAsync("list_textures", new { filter }))["returned"]!.GetValue<int>();
        async Task<byte[]?> Render()
        {
            if (!McpServerTests.HasGpu())
            {
                return null;
            }

            (bool isError, JsonObject json, var result) = await s.CallAsync("render_view", new { view = "iso", mode = "textured", size = "96x96" });
            Assert.False(isError, json.ToJsonString());
            return ((ModelContextProtocol.Protocol.ImageContentBlock)result.Content[1]).Data.ToArray();
        }

        Assert.Equal(0, await Listed("tst_late*"));
        byte[]? before = await Render();

        string late = Path.Combine(install.Textures, "tst_late.png");
        File.WriteAllBytes(late, AssetInstall.Png(0));
        JsonObject refreshed = await s.OkAsync("refresh_assets");
        Assert.Equal((1, 0), (refreshed["added"]!.GetValue<int>(), refreshed["removed"]!.GetValue<int>()));
        Assert.Equal(1, await Listed("tst_late*"));
        byte[]? after = await Render();

        // Overwritten in place: no file came or went, and the render still changes.
        File.WriteAllBytes(late, AssetInstall.Png(255));
        Assert.Equal(0, (await s.OkAsync("refresh_assets"))["added"]!.GetValue<int>());
        byte[]? repainted = await Render();
        if (before is not null)
        {
            Assert.NotEqual(before, after);
            Assert.NotEqual(after, repainted);
        }

        // A folder created after the session started counts too; a deleted file is reported once.
        string folder = Directory.CreateDirectory(Path.Combine(install.Textures, "set")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "tst_later.png"), AssetInstall.Png(9));
        File.Delete(late);
        JsonObject lua = await s.OkAsync("run_lua", new { code = "local r = assets.refresh() return r.added .. ' ' .. r.removed", dry_run = true });
        Assert.Equal("1 1", lua["returnValue"]!.GetValue<string>());
        Assert.Equal(1, await Listed("tst_later*"));
        refreshed = await s.OkAsync("refresh_assets");
        Assert.Equal((0, 0), (refreshed["added"]!.GetValue<int>(), refreshed["removed"]!.GetValue<int>()));
    }

    // ---- package_level --------------------------------------------------------------------------

    [Fact]
    public async Task A_Dry_Run_Writes_Nothing_And_Lists_Exactly_What_The_Real_Run_Packs()
    {
        using var install = new AssetInstall();
        await using McpTestSession s = await Start(install);
        string level = install.WriteMixedLevel();
        byte[] levelBefore = File.ReadAllBytes(level);
        string pack = Path.ChangeExtension(level, ".vpp");
        await s.OkAsync("open_level", new { path = level });

        JsonObject dry = await s.OkAsync("package_level", new { dry_run = true });
        Assert.True(dry["dryRun"]!.GetValue<bool>());
        Assert.Equal(pack, dry["path"]!.GetValue<string>());
        Assert.Null(dry["saved"]);
        Assert.Equal(new[] { level }, Directory.GetFiles(install.Levels));
        Assert.Equal(levelBefore, File.ReadAllBytes(level));

        JsonObject real = await s.OkAsync("package_level");
        Assert.Equal(new[] { "mix.rfl", AssetInstall.Custom }, Names(real["files"]));
        Assert.Equal(Names(real["files"]), Names(dry["files"]));
        Assert.Equal(real["dropped"]!.ToJsonString(), dry["dropped"]!.ToJsonString());
        Assert.Equal(real["stockSkipped"]!.GetValue<int>(), dry["stockSkipped"]!.GetValue<int>());
        Assert.Equal(Names(real["files"]), EntriesOf(pack));
        Assert.True(real["saved"]!["built"]!.GetValue<bool>()); // it had no compiled geometry

        string Reason(string name) => real["dropped"]!.AsArray().Single(d => d!["name"]!.GetValue<string>() == name)!["reason"]!.GetValue<string>();
        Assert.StartsWith("missing", Reason(AssetInstall.Missing), StringComparison.Ordinal);
        Assert.Contains("mod.vpp", Reason(AssetInstall.Mod), StringComparison.Ordinal);
        using VppArchive archive = VppArchive.Open(pack);
        Assert.Equal(File.ReadAllBytes(level), archive.Read(archive.Find("mix.rfl")!));

        // Excluded files are dropped with that reason; a name the level does not use is pointed out.
        JsonObject excluded = await s.OkAsync("package_level", new { dry_run = true, exclude = new[] { AssetInstall.Custom, "typo.tga" } });
        Assert.Equal(new[] { "mix.rfl" }, Names(excluded["files"]));
        Assert.Contains(excluded["dropped"]!.AsArray(), d => d!["name"]!.GetValue<string>() == AssetInstall.Custom && d["reason"]!.GetValue<string>() == "excluded");
        Assert.Contains(Names(excluded["notes"]), n => n.Contains("typo.tga", StringComparison.Ordinal));
        await s.FailAsync("package_level", AutomationErrorCodes.Usage, new { exclude = new[] { "MIX.rfl" } });
        await s.FailAsync("package_level", AutomationErrorCodes.Usage, new { exclude = new[] { 1 } });
    }

    [Fact]
    public async Task A_Dry_Run_Of_An_Edited_Level_Sees_The_Geometry_The_Save_Would_Build()
    {
        using var install = new AssetInstall();
        File.WriteAllBytes(Path.Combine(install.Textures, "tst_new.png"), AssetInstall.Png(50));
        await using McpTestSession s = await Start(install);
        string level = install.WriteLevel("edit.rfl", new[] { AssetInstall.Custom }, new[] { AssetInstall.Custom });
        await s.OkAsync("open_level", new { path = level });
        await s.OkAsync("build");
        await s.OkAsync("save_level");

        // The compiled geometry still names the old texture until the next build.
        await s.OkAsync("run_lua", new { code = "return assets.replace_texture('tst_custom.png', 'tst_new.png')" });
        int depth = s.Document!.Undo.Position;
        JsonObject dry = await s.OkAsync("package_level", new { dry_run = true });
        Assert.True(s.Document.IsDirty);
        Assert.Equal(depth, s.Document.Undo.Position);
        JsonObject real = await s.OkAsync("package_level");
        Assert.Contains("tst_new.png", Names(real["files"]));
        Assert.Equal(Names(real["files"]), Names(dry["files"]));
        Assert.False(s.Document.IsDirty);
    }

    [Fact]
    public async Task A_Packfile_Goes_Only_Where_It_May_And_Replaces_Only_The_Levels_Own()
    {
        using var install = new AssetInstall();
        string level = install.WriteMixedLevel();
        string other = Path.Combine(install.UserMaps, "multi", "other.vpp");
        await using (McpTestSession s = await Start(install))
        {
            await s.OkAsync("new_level");
            JsonObject unsaved = await s.FailAsync("package_level", AutomationErrorCodes.Usage);
            Assert.Contains("never been saved", unsaved["message"]!.GetValue<string>());

            await s.OkAsync("open_level", new { path = level });
            await s.FailAsync("package_level", AutomationErrorCodes.Usage, new { @out = Path.Combine(install.Levels, "a.zip") });
            using var elsewhere = new TempDir();
            await s.FailAsync("package_level", AutomationErrorCodes.PathNotAllowed, new { @out = elsewhere.File("a.vpp") });
            await s.FailAsync("package_level", AutomationErrorCodes.PathNotAllowed, new { @out = Path.Combine(install.Root, "a.vpp") });

            await s.OkAsync("package_level");
            await s.OkAsync("package_level"); // its own packfile is rewritten
            await s.OkAsync("package_level", new { @out = other });
            byte[] before = File.ReadAllBytes(other);
            await s.OkAsync("run_lua", new { code = "level.place('Light', 1, 2, 3)" });
            await s.FailAsync("package_level", AutomationErrorCodes.DestructiveNotAllowed, new { @out = other });
            Assert.True(s.Document!.IsDirty); // refused before the save
            Assert.Equal(before, File.ReadAllBytes(other));

            // Packed elsewhere after a change: the packfile beside the level is out of date.
            File.SetLastWriteTimeUtc(Path.ChangeExtension(level, ".vpp"), DateTime.UtcNow.AddHours(-1));
            JsonObject stale = await s.OkAsync("package_level", new { @out = Path.Combine(install.UserMaps, "fresh.vpp") });
            Assert.Contains(Names(stale["notes"]), n => n.Contains("mix.vpp", StringComparison.Ordinal) && n.Contains("older copy", StringComparison.Ordinal));
        }

        await using McpTestSession allowed = await Start(install, destructive: true);
        await allowed.OkAsync("open_level", new { path = level });
        await allowed.OkAsync("package_level", new { @out = other });
        await allowed.FailAsync("package_level", AutomationErrorCodes.PathNotAllowed, new { @out = Path.Combine(install.Root, "a.vpp") });
    }

    [Fact]
    public async Task A_Level_Inside_The_Install_But_Outside_User_Maps_Is_Not_Packaged_There()
    {
        using var install = new AssetInstall();
        string level = Path.Combine(install.Root, "inroot.rfl");
        File.Copy(install.WriteMixedLevel(), level);
        await using McpTestSession s = await Start(install, destructive: true);
        await s.OkAsync("open_level", new { path = level });
        await s.FailAsync("package_level", AutomationErrorCodes.PathNotAllowed);
        Assert.False(File.Exists(Path.ChangeExtension(level, ".vpp")));
    }

    [Fact]
    public async Task The_Command_Line_Packs_And_Lists_Like_The_Tools()
    {
        using var install = new AssetInstall();
        string level = install.WriteMixedLevel();
        (int code, string o, string e) = await CliTests.Cli(McpTestSession.Env(), "dependencies", level, "--status", "missing", "--rf-dir", install.Root);
        Assert.True(code == 0, e);
        Assert.Contains(AssetInstall.Missing, o);
        Assert.DoesNotContain(AssetInstall.Stock, o);

        (code, o, e) = await CliTests.Cli(McpTestSession.Env(), "package", level, "--dry-run", "--exclude", AssetInstall.Custom, "--rf-dir", install.Root);
        Assert.True(code == 0, e);
        Assert.Contains("Would pack 1 file(s)", o);
        Assert.Contains($"left out: {AssetInstall.Custom} (excluded)", o);
        Assert.False(File.Exists(Path.ChangeExtension(level, ".vpp")));

        string named = Path.Combine(install.Levels, "named.vpp");
        (code, o, e) = await CliTests.Cli(McpTestSession.Env(), "package", level, "--out", named, "--rf-dir", install.Root);
        Assert.True(code == 0, e);
        Assert.Equal(new[] { "mix.rfl", AssetInstall.Custom }, EntriesOf(named));

        // Naming an existing packfile is not permission to replace it.
        (code, _, e) = await CliTests.Cli(McpTestSession.Env(), "package", level, "--out", named, "--rf-dir", install.Root);
        Assert.NotEqual(0, code);
        Assert.Contains("--allow-destructive", e);
        (code, _, e) = await CliTests.Cli(McpTestSession.Env(), "package", level, "--out", named, "--allow-destructive", "--rf-dir", install.Root);
        Assert.True(code == 0, e);

        (code, _, _) = await CliTests.Cli(McpTestSession.Env(), "refresh-assets");
        Assert.Equal(ExitCodes.Usage, code); // only an editor has anything to refresh
    }

    // ---- lint keys ------------------------------------------------------------------------------

    [Fact]
    public async Task Lint_Findings_Carry_A_Code_An_Id_And_A_Location_Beside_The_Existing_Fields()
    {
        using var install = new AssetInstall();
        await using McpTestSession s = await Start(install);
        await s.OkAsync("open_level", new { path = install.WriteMixedLevel() });
        JsonArray findings = (await s.OkAsync("lint"))["findings"]!.AsArray();
        Assert.NotEmpty(findings);
        foreach (JsonNode? f in findings)
        {
            string code = f!["code"]!.GetValue<string>();
            string id = f["id"]!.GetValue<string>();
            Assert.StartsWith("level.", code, StringComparison.Ordinal);
            Assert.StartsWith(code, id, StringComparison.Ordinal);
            Assert.NotNull(f["severity"]);
            Assert.NotNull(f["category"]);
            Assert.NotNull(f["message"]);
            Assert.NotNull(f["blocksSave"]);
            Assert.Equal(f["uid"]?.ToJsonString(), f["location"]!["uid"]?.ToJsonString());
            Assert.Equal(f["secondaryUid"]?.ToJsonString(), f["location"]!["secondaryUid"]?.ToJsonString());
            Assert.Equal(f["pos"]?.ToJsonString(), f["location"]!["position"]?.ToJsonString());
            if (f["uid"] is { } uid)
            {
                Assert.Equal($"{code}:{uid.ToJsonString()}", id);
            }
        }

        Assert.Contains(findings, f => f!["code"]!.GetValue<string>() == "level.missing_asset");
        JsonObject lua = await s.OkAsync("run_lua", new
        {
            code = "lint.add('info', 'x', 5) local ids = {} for _, f in ipairs(lint.run().findings) do ids[#ids + 1] = f.id end return table.concat(ids, ' ')",
            dry_run = true,
        });
        Assert.Contains("level.script:5", lua["returnValue"]!.GetValue<string>());
        Assert.Contains("level.missing_asset", lua["returnValue"]!.GetValue<string>());
    }

    // ---- --open ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_Read_Only_Server_Can_Look_At_The_Level_It_Was_Started_With()
    {
        using var dir = new TempDir();
        string level = TestLevels.WriteRoomLevel(dir.File("start.rfl"));
        McpLaunchOptions options = McpLaunchOptions.From(CliArguments.Parse(new[] { "mcp", "--read-only", "--headless", "--open", level }));
        await using McpTestSession s = await McpTestSession.StartAsync(options);
        Assert.DoesNotContain("none at start", s.Client.ServerInstructions, StringComparison.Ordinal);
        Assert.InRange(s.Client.ServerInstructions!.Length, 200, 1200);
        Assert.Equal(level, (await s.OkAsync("session_info"))["document"]!["path"]!.GetValue<string>());
        await s.OkAsync("level_summary");
        await s.OkAsync("lint");
        if (McpServerTests.HasGpu())
        {
            await s.OkAsync("render_plan", new { size = "64x64" });
        }

        await s.FailAsync("run_lua", AutomationErrorCodes.ToolNotAllowed, new { code = "return 1" });
        await s.FailAsync("open_level", AutomationErrorCodes.ToolNotAllowed, new { path = level });
    }

    [Fact]
    public void A_Level_That_Cannot_Open_Stops_The_Server_With_The_Reason()
    {
        using var dir = new TempDir();
        string gone = dir.File("gone.rfl");
        AutomationException ex = Assert.Throws<AutomationException>(() =>
            McpCommand.CreateService(new McpLaunchOptions { OpenLevel = gone }, dir.Path, TextWriter.Null, McpTestSession.Env()));
        Assert.Contains("--open", ex.Message);
        Assert.Contains("gone.rfl", ex.Message);

        Assert.Throws<UsageException>(() => McpLaunchOptions.From(CliArguments.Parse(new[] { "mcp", "--attach", "--open", gone })));
        Assert.Equal(McpMode.Headless, McpLaunchOptions.From(CliArguments.Parse(new[] { "mcp", "--open", gone })).Mode);
    }

    // ---- profiles -------------------------------------------------------------------------------

    [Fact]
    public async Task Profiles_Offer_Tools_By_Their_Tag_And_Shorten_The_List()
    {
        var sizes = new Dictionary<string, int>();
        foreach (string profile in ToolProfiles.Names)
        {
            await using McpTestSession s = await McpTestSession.StartAsync(new McpLaunchOptions { Profile = profile });
            IList<McpClientTool> tools = await s.Client.ListToolsAsync();
            sizes[profile] = System.Text.Json.JsonSerializer.Serialize(
                tools.Select(t => t.ProtocolTool), McpJsonUtilities.DefaultOptions).Length;
            _output.WriteLine($"{profile}: {tools.Count} tools, {sizes[profile]} characters");
            string[] names = tools.Select(t => t.Name).ToArray();
            Assert.Equal(ToolCatalog.All.Where(t => ToolProfiles.Includes(profile, t)).Select(t => t.Name), names);
            JsonObject info = await s.OkAsync("session_info");
            Assert.Equal(profile, info["profile"]!.GetValue<string>());
            Assert.Equal(profile != ToolProfiles.Inspect, info["safety"]!["mutate"]!.GetValue<bool>());
            switch (profile)
            {
                case ToolProfiles.Full:
                    Assert.Equal(ToolCatalog.All.Count, names.Length);
                    break;
                case ToolProfiles.Build:
                    Assert.Contains("run_lua", names);
                    Assert.Contains("package_level", names);
                    Assert.Empty(names.Intersect(new[]
                    {
                        "reference_view", "reference_edit", "reference_compare", "norms", "compare_to_norms", "module_library", "harvest_modules",
                    }));
                    JsonObject refused = await s.FailAsync("norms", AutomationErrorCodes.ToolNotAllowed);
                    Assert.Contains("--profile", refused["message"]!.GetValue<string>());
                    break;
                default:
                    Assert.All(names, n => Assert.Equal(ToolSafety.Read, ToolCatalog.Find(n)!.Safety));
                    break;
            }
        }

        Assert.True(sizes[ToolProfiles.Build] < sizes[ToolProfiles.Full]);
        Assert.True(sizes[ToolProfiles.Inspect] < sizes[ToolProfiles.Full]);
    }

    [Fact]
    public async Task Allow_And_Deny_Lists_Narrow_A_Profile()
    {
        McpLaunchOptions options = McpLaunchOptions.From(CliArguments.Parse(new[]
        {
            "mcp", "--headless", "--profile", "inspect", "--tools", "lint,run_lua,query", "--deny-tools", "query",
        }));
        await using McpTestSession s = await McpTestSession.StartAsync(options);
        Assert.Equal(new[] { "lint" }, (await s.Client.ListToolsAsync()).Select(t => t.Name));

        UsageException ex = Assert.Throws<UsageException>(() => McpLaunchOptions.From(CliArguments.Parse(new[] { "mcp", "--profile", "tiny" })));
        Assert.Contains("full, build, inspect", ex.Message);
    }
}
