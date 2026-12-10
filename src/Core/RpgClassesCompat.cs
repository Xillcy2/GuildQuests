namespace GuildQuests.Core;

/// <summary>
/// Kenshi RPG Classes beside Guild &amp; Quests (0.6.1). Its guild needs its RE_Kenshi plugin, which Meitou does not run, but its data loads: a guild house
/// of its own in each of our 20 towns and its staff in those towns. Our data takes both out (GuildQuestsTools/RpgClassesCompat.cs) when Guild &amp; Quests
/// loads AFTER it; when it loads after us, its layer puts them back. At load the mod counts that mod's squads still in the towns' residents and, when
/// there are any, says why and what to do (log line and one message in game). Pure: the file order and the count come from the merged data.
/// </summary>
public static class RpgClassesCompat
{
    public const string File = "KenshiRPGClasses.mod";

    public enum Order { Absent, Before, After }

    /// <summary>Where that mod's file stands in the merged data's file order, relative to ours.</summary>
    public static Order OrderOf(IReadOnlyList<string> files, string ours)
    {
        int them = IndexOf(files, File), us = IndexOf(files, ours);
        if (them < 0) return Order.Absent;
        return us >= 0 && us < them ? Order.After : Order.Before;
    }

    static int IndexOf(IReadOnlyList<string> files, string name)
    {
        for (int i = 0; i < files.Count; i++)
            if (string.Equals(files[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>
    /// The message for the player, or null when nothing is wrong. <paramref name="leftover"/>: residents entries of that mod's squads still in a town
    /// (its guild staff and Guild Elite; 0 when our data took them out).
    /// </summary>
    public static string? Notice(Order order, int leftover)
    {
        if (order == Order.Absent || leftover == 0) return null;
        if (order == Order.After)
            return "Guild & Quests: Kenshi RPG Classes loads after Guild & Quests in your mod list, so its own guild houses and staff are still in the 20 guild "
                + "towns, next to ours. They do nothing in Meitou (that mod needs RE_Kenshi). Move Guild & Quests below Kenshi RPG Classes in the launcher, or "
                + "turn Kenshi RPG Classes off.";
        return "Guild & Quests: Kenshi RPG Classes has changed since this version of Guild & Quests, and some of its guild staff are still in the guild towns. "
            + "They do nothing in Meitou (that mod needs RE_Kenshi). Turn Kenshi RPG Classes off, or wait for a Guild & Quests update.";
    }

    /// <summary>The log line (always written when that mod is loaded).</summary>
    public static string? LogLine(Order order, int leftover) => order switch
    {
        Order.Absent => null,
        _ when leftover == 0 => "Kenshi RPG Classes is loaded before us: its 20 guild houses and their staff are taken out (Guild & Quests is the guild in Meitou)",
        Order.After => $"Kenshi RPG Classes loads after us: its guild houses and staff stay ({leftover} residents entries in towns); the player is told to "
            + "move Guild & Quests below it or turn it off",
        _ => $"Kenshi RPG Classes is loaded before us, but {leftover} residents entries of its squads are still in towns: it changed since this version",
    };
}
