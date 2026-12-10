using GuildQuests;

namespace GuildQuests.Tests;

/// <summary>Guild halls (2026-11-07): one house, one quest board and one banner per guild, a GUILD sign; the rules that run without the game.</summary>
public class HallIdsTests
{
    [Fact]
    public void Every_guild_has_its_own_house_board_and_banner()
    {
        foreach (var list in new[] { Ids.SiteHouses, Ids.SiteBoards, Ids.SiteBoardParts, Ids.SiteBoardMaterials, Ids.SiteBanners, Ids.SiteBannerParts, Ids.SiteBannerMaterials })
        {
            Assert.Equal(20, list.Length);
            Assert.Equal(20, list.Distinct().Count());
        }
    }

    [Fact]
    public void New_and_old_houses_are_guild_houses()
    {
        Assert.All(Ids.SiteHouses, h => Assert.True(Ids.IsHouse(h)));
        Assert.All(Ids.Houses, h => Assert.True(Ids.IsHouse(h)));        // a save made with 0.2 may still name the shared ones
        Assert.False(Ids.IsHouse(Ids.SiteBoards[0]));
        Assert.False(Ids.IsHouse("4030-TwoStorey.mod"));                 // the vanilla Snailhouse is not ours
    }

    [Fact]
    public void Only_quest_boards_are_quest_boards()
    {
        Assert.All(Ids.SiteBoards, b => Assert.True(Ids.IsQuestBoard(b)));
        Assert.True(Ids.IsQuestBoard(Ids.QuestBoard));
        Assert.False(Ids.IsQuestBoard(Ids.SiteHouses[0]));
        Assert.False(Ids.IsQuestBoard(Ids.SiteBanners[0]));
        Assert.False(Ids.IsQuestBoard("3470-otto.mod"));                 // the vanilla shelf the old board copied
        Assert.False(Ids.IsQuestBoard(null));
    }

    [Fact]
    public void New_record_numbers_are_not_used_twice_or_by_older_records()
    {
        var older = new[] { Ids.QuestBoard, Ids.QuestBoardPart, Ids.Receptionist, Ids.SquadStaff, Ids.Licence }
            .Concat(Ids.GuildFactions).Concat(Ids.Houses).Concat(Ids.GuildStaff).Concat(Ids.ShopRanks).Concat(Ids.SquadExaminersByRank).Concat(Ids.ExaminersByRank);
        var added = Ids.SiteHouses.Concat(Ids.SiteBoards).Concat(Ids.SiteBoardParts).Concat(Ids.SiteBoardMaterials).Concat(Ids.SiteBanners)
            .Concat(Ids.SiteBannerParts).Concat(Ids.SiteBannerMaterials).Concat([Ids.GuildSign, Ids.GuildSignPart, Ids.GuildSignMaterial, Ids.GuildStatue]).ToList();
        Assert.Equal(added.Count, added.Distinct().Count());
        Assert.Empty(added.Intersect(older));
    }
}

public class HallThemeTests
{
    [Theory]
    [InlineData("11624-Dialogue (10).mod", GuildQuests.Core.HallTheme.Trophy)]    // Shek Kingdom
    [InlineData("1083-gamedata.base", GuildQuests.Core.HallTheme.Orderly)]        // The Holy Nation
    [InlineData("defaultEmpireFactionSID", GuildQuests.Core.HallTheme.Rich)]      // United Cities
    [InlineData("1088-gamedata.base", GuildQuests.Core.HallTheme.Rich)]           // Traders Guild
    [InlineData("41162-Dialogue.mod", GuildQuests.Core.HallTheme.Hideout)]        // Swampers
    [InlineData("42022-rebirth.mod", GuildQuests.Core.HallTheme.Frontier)]        // Holy Nation Outlaws: not the Holy Nation
    [InlineData("1233-gamedata.base", GuildQuests.Core.HallTheme.Frontier)]       // Tech Hunters
    [InlineData("12345-SomeTownMod.mod", GuildQuests.Core.HallTheme.Frontier)]    // a faction only a mod adds
    [InlineData(null, GuildQuests.Core.HallTheme.Frontier)]                       // no town at all
    public void A_hall_takes_the_theme_of_the_faction_ruling_its_town(string? faction, GuildQuests.Core.HallTheme theme) =>
        Assert.Equal(theme, GuildQuests.Core.HallPlans.ThemeOf(faction));
}

public class HallRoomTests
{
    static readonly IReadOnlyDictionary<int, IReadOnlyList<string>> Rooms = new Dictionary<int, IReadOnlyList<string>>
    {
        [0] = ["Faction HQ", "Bar", "General Shop"],     // richest first
        [1] = ["Bar"],
    };

    [Fact]
    public void Halls_of_one_shape_and_theme_never_share_a_room_while_rooms_last()
    {
        var sites = new[] { (0, 0, HallThemeAlias.Trophy), (3, 0, HallThemeAlias.Trophy), (6, 0, HallThemeAlias.Frontier), (12, 0, HallThemeAlias.Frontier),
            (14, 0, HallThemeAlias.Rich), (17, 0, HallThemeAlias.Rich) };
        var got = GuildQuests.Core.HallPlans.AssignRooms(sites, Rooms);
        Assert.NotEqual(got[0], got[3]);
        Assert.NotEqual(got[6], got[12]);
        Assert.NotEqual(got[14], got[17]);
        Assert.All(Rooms[0], room => Assert.Equal(2, got.Values.Count(v => v == room)));   // six halls over three rooms: two each
    }

    [Fact]
    public void Rooms_go_in_site_order_richest_first_and_the_same_every_time()
    {
        var sites = new[] { (5, 0, HallThemeAlias.Rich), (2, 0, HallThemeAlias.Rich) };
        var a = GuildQuests.Core.HallPlans.AssignRooms(sites, Rooms);
        var b = GuildQuests.Core.HallPlans.AssignRooms(sites.Reverse(), Rooms);
        Assert.Equal("Faction HQ", a[2]);       // site 2 comes first
        Assert.Equal("Bar", a[5]);
        Assert.Equal(a, b);
    }

    [Fact]
    public void A_shape_with_one_room_gives_it_to_every_hall()
    {
        var got = GuildQuests.Core.HallPlans.AssignRooms([(7, 1, HallThemeAlias.Hideout), (19, 1, HallThemeAlias.Rich)], Rooms);
        Assert.Equal("Bar", got[7]);
        Assert.Equal("Bar", got[19]);
    }

    [Fact]
    public void A_shape_without_rooms_is_an_error() =>
        Assert.Throws<ArgumentException>(() => GuildQuests.Core.HallPlans.AssignRooms([(1, 9, HallThemeAlias.Rich)], Rooms));
}

static class HallThemeAlias
{
    public const GuildQuests.Core.HallTheme Trophy = GuildQuests.Core.HallTheme.Trophy, Frontier = GuildQuests.Core.HallTheme.Frontier,
        Rich = GuildQuests.Core.HallTheme.Rich, Hideout = GuildQuests.Core.HallTheme.Hideout;
}

public class HallGeometryTests
{
    // A shelf-like spot: 26 long (x), 8 deep (z), standing at the wall (its back at z = 0, front at z = 8).
    static readonly GuildQuests.Core.Box2 Shelf = new(-13, 13, 0, 8, 0, 22);

    [Fact]
    public void A_smaller_piece_fits_a_spot_turned_to_match_its_long_side_and_moved_off_the_wall()
    {
        var rack = new GuildQuests.Core.Box2(-4, 4, -12, 12, 0, 16);          // long on z, centred: turn a quarter, then move it 4 out from the wall
        var fit = GuildQuests.Core.HallGeometry.Fit(rack, Shelf, spotYaw: 30, slack: 2);
        Assert.NotNull(fit);
        Assert.Equal(0, ((fit!.Value.Yaw - 30) % 180 + 180) % 180 - 90, 3);    // spot yaw +/- 90
        Assert.Equal(new System.Numerics.Vector2(0, 4), fit.Value.Shift);       // its back on the shelf's back (z = 0), centred along the wall
    }

    [Fact]
    public void A_bigger_piece_does_not_fit()
    {
        var table = new GuildQuests.Core.Box2(-18, 18, -7, 7, 0, 10);         // 36 long: longer than the shelf
        Assert.Null(GuildQuests.Core.HallGeometry.Fit(table, Shelf, 0, 2));
    }

    [Fact]
    public void A_piece_hung_on_a_wall_keeps_its_back_to_the_wall()
    {
        var trophy = new GuildQuests.Core.Box2(-9, 9, 0, 5, 0, 27);           // back at z = 0 like the shelf
        var flipped = new GuildQuests.Core.Box2(-9, 9, -5, 0, 0, 27);         // back at z = 0, but it hangs towards -z
        Assert.Equal(0, GuildQuests.Core.HallGeometry.Fit(trophy, Shelf, 0, 2)!.Value.Yaw, 3);
        Assert.Equal(180, (GuildQuests.Core.HallGeometry.Fit(flipped, Shelf, 0, 2)!.Value.Yaw % 360 + 360) % 360, 3);
    }

    [Fact]
    public void Pieces_overlap_only_when_they_share_floor_and_height()
    {
        var a = new GuildQuests.Core.HallGeometry.Placed(new(0, 0, 0), 0, new(-5, 5, -5, 5, 0, 10));
        var near = a with { At = new(12, 0, 0) };
        var above = a with { At = new(0, 40, 0) };                              // the floor above
        Assert.True(GuildQuests.Core.HallGeometry.Overlap(a, near, gap: 3));    // 2 apart, 3 wanted
        Assert.False(GuildQuests.Core.HallGeometry.Overlap(a, near, gap: 1));
        Assert.False(GuildQuests.Core.HallGeometry.Overlap(a, above, gap: 3));
        var turned = a with { At = new(13, 0, 0), Yaw = 45 };                   // a turned box reaches further: 7.07 from its centre
        Assert.True(GuildQuests.Core.HallGeometry.Overlap(a, turned, gap: 2));
    }

    [Fact]
    public void A_hall_signature_ignores_order_and_tiny_moves_but_not_a_different_piece()
    {
        var hall = new[] { ("3472-otto.mod", new System.Numerics.Vector3(10, 0, 20)), ("3461-otto.mod", new System.Numerics.Vector3(-30, 0, 5)) };
        string s = GuildQuests.Core.HallGeometry.Signature(hall);
        Assert.Equal(s, GuildQuests.Core.HallGeometry.Signature(hall.Reverse()));
        Assert.Equal(s, GuildQuests.Core.HallGeometry.Signature([("3472-otto.mod", new(10.3f, 0, 20.2f)), ("3461-otto.mod", new(-30, 0, 5))]));
        Assert.NotEqual(s, GuildQuests.Core.HallGeometry.Signature([("3472-otto.mod", new(10, 0, 20)), ("3468-otto.mod", new(-30, 0, 5))]));
    }
}

public class OutsideIdTests
{
    [Fact]
    public void Sign_and_banner_ids_are_never_read_as_a_guild_house()
    {
        for (int site = 0; site < GuildQuests.Game.Sites.Count; site++)
        {
            Assert.Equal(site, GuildQuests.Game.Sites.NumberOf(GuildQuests.Game.Sites.InstanceOf(site)));
            var ids = Enumerable.Range(0, 3).Select(k => GuildQuests.Game.Sites.OutsideInstanceOf(site, k)).ToList();
            Assert.All(ids, id => Assert.Equal(-1, GuildQuests.Game.Sites.NumberOf(id)));
            Assert.Equal(3, ids.Distinct().Count());
        }
        Assert.Equal("9101-GuildQuests-INGAME", GuildQuests.Game.Sites.OutsideInstanceOf(0, 0));
        Assert.Equal("9320-GuildQuests-INGAME", GuildQuests.Game.Sites.OutsideInstanceOf(19, 2));
    }
}
