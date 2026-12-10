using GuildQuests.Core;

namespace GuildQuests.Tests;

/// <summary>0.6.1: Kenshi RPG Classes beside us. The order rule and the player's message (the data side is checked by GuildQuestsTools compat-rpg).</summary>
public class RpgClassesCompatTests
{
    static readonly string[] Core = ["gamedata.base", "Newwworld.mod", "Dialogue.mod", "rebirth.mod"];

    [Fact]
    public void Without_that_mod_nothing_is_said()
    {
        string[] files = [.. Core, "Universal Wasteland Expansion.mod", "GuildQuests.mod"];
        Assert.Equal(RpgClassesCompat.Order.Absent, RpgClassesCompat.OrderOf(files, "GuildQuests.mod"));
        Assert.Null(RpgClassesCompat.Notice(RpgClassesCompat.Order.Absent, 0));
        Assert.Null(RpgClassesCompat.LogLine(RpgClassesCompat.Order.Absent, 0));
    }

    [Fact]
    public void Loaded_before_us_its_guild_is_taken_out_and_the_player_is_not_told()
    {
        string[] files = [.. Core, "KenshiRPGClasses.mod", "Other.mod", "GuildQuests.mod"];
        var order = RpgClassesCompat.OrderOf(files, "GuildQuests.mod");
        Assert.Equal(RpgClassesCompat.Order.Before, order);
        Assert.Null(RpgClassesCompat.Notice(order, 0));
        Assert.Contains("taken out", RpgClassesCompat.LogLine(order, 0));
    }

    [Fact]
    public void Loaded_after_us_the_player_is_told_to_move_us_below_it()
    {
        string[] files = [.. Core, "guildquests.mod", "KenshiRPGClasses.mod"];    // file names compare without case, as the game finds them
        var order = RpgClassesCompat.OrderOf(files, "GuildQuests.mod");
        Assert.Equal(RpgClassesCompat.Order.After, order);
        string? say = RpgClassesCompat.Notice(order, 40);
        Assert.NotNull(say);
        Assert.Contains("Move Guild & Quests below Kenshi RPG Classes", say);
        Assert.Contains("turn Kenshi RPG Classes off", say);
    }

    [Fact]
    public void Before_us_but_with_staff_left_it_changed_since_this_version()
    {
        string? say = RpgClassesCompat.Notice(RpgClassesCompat.Order.Before, 3);
        Assert.NotNull(say);
        Assert.Contains("has changed since this version", say);
        Assert.DoesNotContain("below", say);
    }

    [Fact]
    public void After_us_with_nothing_left_is_not_a_problem()
    {
        // e.g. a version of that mod without town staff: nothing of its guild is in the towns, so nothing to say
        Assert.Null(RpgClassesCompat.Notice(RpgClassesCompat.Order.After, 0));
    }

    [Fact]
    public void Our_file_missing_from_the_order_counts_as_it_loading_first()
    {
        // our data is always in the order when the mod runs; if it were not, our clears could not act, and the count says so
        string[] files = [.. Core, "KenshiRPGClasses.mod"];
        Assert.Equal(RpgClassesCompat.Order.Before, RpgClassesCompat.OrderOf(files, "GuildQuests.mod"));
        Assert.NotNull(RpgClassesCompat.Notice(RpgClassesCompat.Order.Before, 40));
    }
}
