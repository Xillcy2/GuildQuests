using Meitou.Data.World;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// Where each guild house stands in a published copy of the mod (0.4.2, <c>--spots-from=&lt;mod folder&gt;</c>): our house instances (9001..9020) read
/// from its leveldata/zone.*.zone files with the game's own reader. A regenerate keeps these spots and searches again only for a site whose spot breaks
/// a placement rule: the walk-in test gives other answers on other Meitou versions (Fish Isle: 50 m from its table spot in 0.4.1, 100 m in a fresh
/// generate on 0.17.2), so a full search would move houses nobody asked to move.
/// </summary>
static class PublishedSpots
{
    public sealed record Spot(double X, double Z, double Yaw, string Target);

    public static Dictionary<int, Spot> Read(string modFolder)
    {
        string dir = Path.Combine(modFolder, "leveldata");
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException($"--spots-from: {dir} not found");
        var spots = new Dictionary<int, Spot>();
        foreach (var file in Directory.GetFiles(dir, "zone.*.zone"))
            foreach (var record in LevelFile.ReadFile(file).Data.Records)
                foreach (var i in record.Instances)
                    if (Sites.NumberOf(i.Id) is var n and >= 0 && n < SiteTable.Sites.Length)
                        spots[n] = new Spot(i.Position.X, i.Position.Z, Fcs.YawOf(i.Rotation), i.Target);
        return spots;
    }
}
