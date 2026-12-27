using System;
using System.Linq;
using Ged.Core.Linting;
using Ged.Core.Model;
using Xunit;

namespace Ged.Core.Tests;

/// <summary>The stable lint keys other tools match on.</summary>
public sealed class LintKeyTests
{
    [Fact]
    public void Every_Category_Has_Its_Pinned_Code()
    {
        // Published keys: add a line for a new category, never change or remove one.
        string[] pinned =
        {
            "level.broken_link",
            "level.missing_asset",
            "level.duplicate_uid",
            "level.limit_budget",
            "level.geometry_leak",
            "level.nav_point",
            "level.trigger_without_links",
            "level.event_orphan",
            "level.texture_size",
            "level.missing_player_start",
            "level.solid_portal",
            "level.missing_geometry",
            "level.lightmap_surface_cap",
            "level.out_of_norm",
            "level.alpine_prerequisite",
            "level.placeholder_texture",
            "level.portal_opens_nothing",
            "level.decal_on_complex_face",
            "level.air_brush_inside_out",
            "level.alpine_object",
            "level.spawn_height",
            "level.craft_prop",
            "level.craft_stairs",
            "level.craft_perch",
            "level.craft_opening",
            "level.craft_purpose",
            "level.craft_flat_rock",
            "level.craft_sparse",
        };
        Assert.Equal(pinned, Enum.GetValues<LintCategory>().Select(LintKeys.Code));
    }

    [Fact]
    public void An_Id_Is_The_Code_Plus_The_Uid_Else_The_Position()
    {
        var at = new Vec3(1.5f, -0.0001f, -2);
        Assert.Equal("level.broken_link:42", new LintFinding(LintSeverity.Error, LintCategory.BrokenLink, "m", 42, 7, Location: at).Id);
        Assert.Equal("level.geometry_leak@1.5,0,-2", new LintFinding(LintSeverity.Warning, LintCategory.GeometryLeak, "m", Location: at).Id);
        Assert.Equal("level.missing_player_start", new LintFinding(LintSeverity.Error, LintCategory.MissingPlayerStart, "m").Id);
    }
}
