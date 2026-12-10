using System.Runtime.CompilerServices;
using Meitou.Modding;
using GuildQuests.Core;

namespace GuildQuests;

/// <summary>
/// Guild &amp; Quests' group on Settings &gt; Mod settings (ModContext.AddSettings, design §9). The property names are the saved keys: renaming one loses
/// the player's value. Later milestones add their settings here.
/// </summary>
public sealed class SettingsPage
{
    [Setting("Quests on each board per day", Min = 1, Max = 5, Step = 1)]
    public int OffersPerDay { get; set; } = 5;

    [Setting("Quests you can hold at once", Min = 1, Max = 3, Step = 1, Hint = "The board shows three slots.")]
    public int MaxAccepted { get; set; } = 3;

    [Setting("Days to finish a quest", Min = 1, Max = 20, Step = 1, Hint = "A quest not handed in by then fails and costs reputation.")]
    public int DaysPerQuest { get; set; } = 5;

    [Setting("Re-roll cost (cats)", Min = 0, Max = 5000, Step = 50)]
    public int RerollCost { get; set; } = 300;

    [Setting("Licence price (cats)", Min = 0, Max = 10000, Step = 50)]
    public int LicencePrice { get; set; } = 800;

    [Setting("Reward in cats (x)", Min = 0.25, Max = 4, Step = 0.25)]
    public double CatsMultiplier { get; set; } = 1;

    [Setting("Reputation gained (x)", Min = 0.25, Max = 4, Step = 0.25)]
    public double RepMultiplier { get; set; } = 1;

    [Setting("Quest reach (x)", Min = 0.5, Max = 4, Step = 0.5,
        Hint = "How far from its guild a board looks for targets. 1 = the guild's zone and its neighbours at rank F (about 1.4 km across), more at higher ranks.")]
    public double ReachScale { get; set; } = 1;

    [Setting("Show guild and quest markers on map", Hint = "Show guild-house locations and colored target pins for unfinished field quests, including caravan destinations.")]
    public bool MapPins { get; set; } = true;

    [Setting("Rank trials", Hint = "One trial fight upstairs in each guild: win 1, 2, 4, 7, 12 and 20 of them for ranks E to S. Off: ranks follow reputation.")]
    public bool Trials { get; set; } = true;

    // 0.5: "Guild seals needed for rank S" (SealsForS) is gone: rank S is always the 20th trial fight won. A settings file that still holds the key
    // is read without error (the game logs "saved setting 'SealsForS' is not a value of a setting; ignored", ModContext.AddSettings).
    [Setting("Stair warden turns people back", Hint = "On: only the three of yours the warden lets up may stay on a guild's trial floor. "
        + "Off: anyone may go up; only the officiant starts a fight.")]
    public bool StairGuard { get; set; } = true;

    [Setting("Hours to wait after a lost trial fight", Min = 1, Max = 168, Step = 1, Hint = "Game hours before that guild's warden lets you up again.")]
    public double RetryHours { get; set; } = 24;

    [Setting("Adventurer robbers", Hint = "Neutral robber squads that demand money on the roads. Off: they are taken out of the world while out of sight.")]
    public bool Robbers { get; set; } = true;

    public Tuning ToTuning() => new()
    {
        OffersPerDay = OffersPerDay, MaxAccepted = MaxAccepted, DaysPerQuest = DaysPerQuest, RerollCost = RerollCost, LicencePrice = LicencePrice,
        CatsMultiplier = CatsMultiplier, RepMultiplier = RepMultiplier, MapPins = MapPins, Trials = Trials, Robbers = Robbers, StairGuard = StairGuard, RetryHours = RetryHours,
        Reach = [.. new Tuning().Reach.Select(r => Math.Max(1, (int)Math.Round(r * ReachScale)))],
    };

    /// <summary>Registers the page (saved values are set before AddSettings returns) and keeps <see cref="Tuning.Current"/> in step. Null on a game without it.</summary>
    public static Tuning? Register(ModContext c)
    {
        try { return RegisterNative(c); }
        catch (Exception e) when (e is MissingMethodException or TypeLoadException or MissingFieldException or ArgumentException or InvalidOperationException)
        {
            c.LogError($"settings page unavailable ({e.GetType().Name}: {e.Message}): using the defaults");
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Tuning RegisterNative(ModContext c)
    {
        var page = new SettingsPage();
        var group = c.AddSettings(page);
        group.Changed += _ =>
        {
            Tuning.Current = page.ToTuning();
            GuildQuestsMod.Log($"settings changed: {Tuning.Current.Describe()}");
        };
        return page.ToTuning();
    }
}
