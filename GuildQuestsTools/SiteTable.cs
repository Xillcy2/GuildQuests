namespace GuildQuestsTools;

/// <summary>
/// The 20 guild sites (design §3): the positions are the reference mod's guild-house placements (zone files, the one thing used from it, credited),
/// exact to the unit and the 7.5 degree; the house is the vanilla building whose shape it copies (each guild's own room inside is chosen by the
/// generator, HallRooms). The town is only a label here: the generator works out which TOWN the house belongs to with Meitou's own town membership.
/// </summary>
static class SiteTable
{
    /// <summary>A guild house type of 0.2 (its shared record, kept, placed nowhere) and the vanilla BUILDING whose shape it copies.</summary>
    public sealed record House(string Id, string Vanilla, string VanillaName);

    /// <summary>Index = position in <see cref="GuildQuests.Ids.Houses"/>.</summary>
    public static readonly House[] Houses =
    [
        new(GuildQuests.Ids.Houses[0], "3384-TwoStorey.mod", "Storm House (01)"),
        new(GuildQuests.Ids.Houses[1], "3809-TwoStorey.mod", "Y-House (03)"),
        new(GuildQuests.Ids.Houses[2], "4028-TwoStorey.mod", "Longhouse (05)"),
        new(GuildQuests.Ids.Houses[3], "4030-TwoStorey.mod", "Snailhouse (06)"),
        new(GuildQuests.Ids.Houses[4], "4063-TwoStorey.mod", "Stephouse (07)"),
        new(GuildQuests.Ids.Houses[5], "4104-D-TwoStorey.mod", "Watchtower (09)"),
        new(GuildQuests.Ids.Houses[6], "5183-TwoStorey.mod", "Swamp Shack (rebel house)"),
        new(GuildQuests.Ids.Houses[7], "5183-TwoStorey.mod", "Swamp Shack (rebel house)"),
        new(GuildQuests.Ids.Houses[8], "727-gamedata.base", "Outpost s-III (HPG tower)"),
    ];

    /// <summary>A site: number 0..19, the town it is meant for (label), X/Z (world units), yaw (degrees), house index.</summary>
    public sealed record Site(int Number, string Town, double X, double Z, double Yaw, int House);

    public static readonly Site[] Sites =
    [
        new(0, "Admag", -88070.500, 17846.816, -67.5, 3),
        new(1, "Mongrel", -83068.727, -37220.418, -110, 0),
        new(2, "Drifter's Last", -80089.461, 115684.289, -90, 0),
        new(3, "Squin", -63855.887, 17557.051, -142.5, 3),
        new(4, "Clownsteady", -59215.496, 95504.359, -60, 4),   // the reference mod's HPG tower (8) can't be walked into from the town: a Stephouse (Bar)
        new(5, "Stack", -52872.027, -13041.567, -7.5, 1),
        new(6, "The Hub", -51025.051, 3325.060, -270, 3),
        new(7, "Shark", -46804.820, 49722.988, -75, 0),         // 0.5: a Storm House (the base game has no two-storey swamp building)
        new(8, "Blister Hill", -35926.938, -42273.203, -52.5, 4),
        new(9, "Bad Teeth", -32596.752, -18753.012, -75, 4),
        new(10, "Tiny Settlement", -26560.908, 6340.239, -187.5, 2),
        new(11, "Catun", -5283.781, 82706.469, -30, 0),
        new(12, "Fish Isle", -8061.822, 118140.594, -277.5, 3),
        new(13, "Mourn", 12593.169, 66486.555, -90, 5),
        new(14, "Stoat", 33818.152, -72547.977, -225, 3),
        new(15, "Heng", 47205.512, -45069.711, -217.5, 0),
        new(16, "Sho-Battai", 51395.258, -96408.938, -217.5, 0),
        new(17, "Heft", 66950.930, -73495.422, -232.5, 3),
        new(18, "Black Scratch", 86114.258, 7037.188, -67.5, 0),
        new(19, "Bark", 88220.383, -111128.750, 15, 0),         // 0.5: a Storm House (Bark has one of its own in the base game), door toward the town
                                                                // (its shack faced -277.5; with a Storm House no spot there let people walk in)
    ];

    /// <summary>The name every guild layout has: the staff squad's <c>layout interior</c>, so the game houses the staff only in a guild house.</summary>
    public const string LayoutName = "Adventurers Guild";
}
