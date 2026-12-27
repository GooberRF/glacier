using System;
using System.Linq;
using Ged.Core.Editor;
using Ged.Core.Scripting;
using Ged.Core.Tests.Spatial;
using Xunit;
using Xunit.Abstractions;

namespace Ged.Core.Tests.Scripting;

/// <summary>
/// Small Lua conveniences: <c>level.brush(uid)</c> looks a brush up (as <c>level.object(uid)</c>) while
/// <c>level.brush{…}</c> still creates one; <c>ged.clock()</c> is a monotonic timer in seconds (the sandbox has no
/// <c>os</c>); a vec reads as <c>v[1..3]</c> as well as <c>v.x/y/z</c> (an audit finding's <c>pos</c> reads the same as its
/// JSON array); level property bags have <c>props()</c> like brushes and objects.
/// </summary>
public sealed class ScriptLookupClockVecTests
{
    private readonly ITestOutputHelper _out;

    public ScriptLookupClockVecTests(ITestOutputHelper output) => _out = output;

    private string Run(EditorDocument doc, string script)
    {
        (ScriptRunResult r, ScriptLog log) = ScriptTestFixture.Run(doc, script);
        Assert.True(r.Success, r.Error?.ToDisplayString() + "\n" + string.Join("\n", log.Entries.Select(e => e.Message)));
        _out.WriteLine(r.ReturnValue);
        return r.ReturnValue ?? string.Empty;
    }

    [Fact]
    public void Level_Brush_With_A_Number_Looks_The_Brush_Up_And_Creates_Nothing()
    {
        string got = Run(ScriptTestFixture.NewDoc(entities: 0), """
            local b = level.brush{ shape = "box", pos = {0, 1, 0}, size = {2, 2, 2} }
            local before = level.brush_count
            local same = level.brush(b.uid)
            local missing = level.brush(b.uid + 1000)
            local after = level.brush_count
            local made = level.brush{ shape = "box", pos = {5, 1, 0}, size = {1, 1, 1} }
            return string.format("%s %s %s %d %d %d", tostring(same ~= nil), tostring(same and same.uid == b.uid),
              tostring(missing == nil), before, after, level.brush_count)
            """);
        Assert.Equal("true true true 1 1 2", got);
    }

    [Fact]
    public void Ged_Clock_Is_A_Monotonic_Timer_In_Seconds()
    {
        string got = Run(ScriptTestFixture.NewDoc(entities: 0), """
            local t0 = ged.clock()
            local x = 0
            for i = 1, 200000 do x = x + i % 7 end
            local t1 = ged.clock()
            local t2 = ged.clock()
            return string.format("%s %s %s %s", type(t0), tostring(t0 >= 0), tostring(t1 > t0), tostring(t2 >= t1))
            """);
        Assert.Equal("number true true true", got);
    }

    [Fact]
    public void A_Vec_Reads_As_A_List_As_Well_As_By_Name()
    {
        string got = Run(ScriptTestFixture.NewDoc(entities: 0), """
            local v = ged.vec(1.5, -2, 3.25)
            local b = level.brush{ shape = "box", pos = {4, 1, -6}, size = {2, 2, 2} }
            local p = b.pos
            return string.format("%g %g %g %d %s %g %s", v[1], v[2], v[3], #v, tostring(v[4]), v.x,
              tostring(p[1] == p.x and p[2] == p.y and p[3] == p.z))
            """);
        Assert.Equal("1.5 -2 3.25 3 nil 1.5 true", got);
    }

    [Fact]
    public void An_Audit_Finding_Pos_Reads_By_Index_Like_Its_Json_Array()
    {
        string got = Run(SpatialFixtures.Get("flights").Doc, """
            local a = level.audit{ checks = { "stairs", "purpose" } }
            local f = a.findings[1]
            assert(f ~= nil, "the flights fixture has a finding")
            return string.format("%s %s %s %d", tostring(f.pos[1] == f.pos.x), tostring(f.pos[2] == f.pos.y), tostring(f.pos[3] == f.pos.z), #f.pos)
            """);
        Assert.Equal("true true true 3", got);
    }

    [Fact]
    public void Level_Property_Bags_Have_Props_Like_Brushes_And_Objects()
    {
        string got = Run(LevelTemplates.CreateNew(KitTestHarness.FixedDate), """
            level.props:set("level_name", "Props Test")
            local p, a = level.props:props(), level.props:all()
            local n, same = 0, true
            for k, v in pairs(a) do
              n = n + 1
              if type(p[k]) ~= type(v) or (type(v) ~= "table" and tostring(p[k]) ~= tostring(v)) then same = false end
            end
            for _ in pairs(p) do n = n - 1 end
            local alp = level.alpine:props()
            return string.format("%s %s %d %s", p.level_name, tostring(same), n, type(alp))
            """);
        Assert.Equal("Props Test true 0 table", got);
    }

    [Fact]
    public void Clock_And_Lookup_Are_Documented()
    {
        string surface = ScriptApiReference.GenerateSurfaceSnapshot();
        Assert.Contains("level.brush(number):brush", surface, StringComparison.Ordinal);
        Assert.Contains("ged.clock():number", surface, StringComparison.Ordinal);
        Assert.Contains("props.props():table", surface, StringComparison.Ordinal);
        Assert.Contains("level.brush(table):brush", surface, StringComparison.Ordinal);
    }
}
