using Meitou.Data.Gameplay;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// What the world map shows of the charter (map thread copy, 0.4; 0.5 trial floors): per guild site 0 not yet visited, 1 visited, 2 won (trials off: a
/// job done), 3 fallen (counted as won), 4 its trial floor open to you now, 5 a job done but the floor not open yet (reputation, or the wait after a
/// loss). <see cref="Count"/>: what the charter counts (wins, or with trials off guilds served).
/// </summary>
internal sealed record CharterMap(byte[] States, int Count, bool Trials)
{
    public static readonly CharterMap Empty = new(new byte[CharterRules.Guilds], 0, true);
    public const byte Unvisited = 0, Visited = 1, Won = 2, Fallen = 3, Open = 4, JobDone = 5;
    public byte StateOf(int site) => site >= 0 && site < States.Length ? States[site] : Unvisited;
}

/// <summary>
/// The Guild Charter in the running game (0.4; 0.5 "trial floors"): a job handed in marks its guilds "job done" (their stairs open), a seal is a trial
/// fight won (FloorTrialPart), the guilds your people reach, fallen guilds counted as won, milestones and their perks (counted in wins, or with trials
/// off in guilds served), older saves brought onto the trial floors, and the map's copy. Serial steps only.
/// </summary>
public sealed partial class GuildSystem
{
    internal static volatile CharterMap PublishedCharter = CharterMap.Empty;
    List<CharterGuild> charterGuilds = [];

    /// <summary>All 20 guilds as the charter lists them (index = site; NaN position: not in the world).</summary>
    internal IReadOnlyList<CharterGuild> CharterGuilds => charterGuilds;
    /// <summary>Whether rank trials were on at the last step (null before the first): turning them on credits wins from the rank (Conversion).</summary>
    bool? trialsWere;

    /// <summary>The settings a board rolls with: the charter's perks applied (reach from 10, cats from 15: wins, or guilds served with trials off).</summary>
    internal Tuning BoardTuning => CharterRules.Board(t, state.PerkCount(t));

    /// <summary>What a re-roll costs with the charter's perks (half from 5, free with all 20).</summary>
    internal int RerollCostNow => CharterRules.RerollCost(t, state.PerkCount(t));

    /// <summary>A guild's town: the world's name, or the generator's label for a guild the world does not have.</summary>
    internal string TownOf(int site) => SiteOf(site)?.TownName ?? (site is >= 0 and < CharterRules.Guilds ? CharterRules.Labels[site] : $"guild {site + 1}");

    void StartCharter(World world)
    {
        charterGuilds = [.. Enumerable.Range(0, CharterRules.Guilds).Select(i => SiteOf(i) is { } s
            ? new CharterGuild(i, s.TownName, s.Position.X, s.Position.Z) : new CharterGuild(i, CharterRules.Labels[i], float.NaN, float.NaN))];
        // 0.5: a save without the floors section came from 0.4 or older: its seals were quest seals (now "job done") and its rank becomes wins. Read()
        // converts a loaded save at once; this covers a game the guild data was never read into.
        if (!state.FloorsLoaded) ConvertOlderSave();
        if (t.Trials) Conversion.TrialsTurnedOn(state);
        trialsWere = t.Trials;
        int before = state.PerkCount(t);
        UpdateFallen(world, announce: false);
        if (state.Fallen.Count > 0) GuildQuestsMod.Log($"charter: guilds gone from this world, counted as won: {string.Join(", ", state.Fallen.Order().Select(TownOf))}");
        // What counts may have changed while the mod was off (a town fell): milestones and the rank catch up once, here.
        AfterSeals(world, Math.Min(before, state.PerkCount(t)), quiet: before == state.PerkCount(t));
        PublishCharter(world.GameHours);
    }

    /// <summary>Trials turned on during the game (each step's Inputs): the rank reached becomes wins (Conversion), once.</summary>
    void StepTrialsSetting(World world)
    {
        if (trialsWere is not { } were) return;
        if (!were && t.Trials)
        {
            Conversion.TrialsTurnedOn(state);
            world.Post(Words.TrialsOn(state.Wins));
            GuildQuestsMod.Log($"trial floors: trials turned on, {state.Wins} wins ({state.Seals.Count} guilds, {state.Credited} credited)");
            Republish(world);
        }
        else if (were && !t.Trials) Republish(world);
        trialsWere = t.Trials;
    }

    /// <summary>The boards roll again and every open board, the charter and the map are published again.</summary>
    internal void Republish(World world)
    {
        ForgetOffers();
        PublishCharter(world.GameHours);
        foreach (var site in sites) if (Boards.ContainsKey(site.Index)) Publish(world, site.Index);
    }

    /// <summary>
    /// Guilds gone from the world: their house is not in it (another mod removed it), or their town is now ruins (a world state replaced it). A guild
    /// first found gone counts as won (trials on: put into <see cref="GuildState.Seals"/>, so wins never shrink, even if it comes back) and as served
    /// (its job done), so the charter can always be finished. <see cref="GuildState.Fallen"/> is only the map's colour.
    /// </summary>
    void UpdateFallen(World world, bool announce)
    {
        // No guild found at all means the mod's data is not loaded (GuildQuests.mod off or out of date), not that 20 guilds fell: count nothing then,
        // or the charter would fill itself and pay the Grand Charter's purse.
        bool dataLoaded = sites.Count > 0;
        for (int i = 0; i < CharterRules.Guilds; i++)
        {
            bool gone = SiteOf(i) is not { } s ? dataLoaded : s.Town >= 0 && s.Town < data.Sites.Count && data.Sites[s.Town].Town.Type == TownType.Ruins;
            if (!gone) { state.Fallen.Remove(i); continue; }
            if (!state.Fallen.Add(i) || !state.FloorsLoaded) continue;
            var standingBefore = state.Standing;
            int perksBefore = state.PerkCount(t);
            bool counted = state.QuestDone.TryAdd(i, world.GameHours) | (t.Trials && state.Seals.TryAdd(i, world.GameHours));
            if (!counted) continue;
            if (t.Trials) FloorRules.Promote(state);
            if (!announce) continue;
            world.Post(Words.Fallen(TownOf(i), state.PerkCount(t), t.Trials));
            AfterWin(world, standingBefore, perksBefore);
        }
    }

    /// <summary>Every 60 ticks: fallen guilds and the map's copy.</summary>
    void StepCharter(World world)
    {
        UpdateFallen(world, announce: true);
        PublishCharter(world.GameHours);
    }

    /// <summary>A character of yours stands at <paramref name="site"/> (the slow step found it near): the first time, it is visited.</summary>
    void Arrived(World world, GuildSite site)
    {
        if (!state.Visited.Add(site.Index)) return;
        world.Post(Words.Arrived(site.TownName, state.HasSeal(site.Index), state.QuestDone.ContainsKey(site.Index), state.Wins, t.Trials));
        PublishCharter(world.GameHours);
    }

    /// <summary>
    /// 0.5: the quest handed in marks its guilds "job done" (that opens their stairs; a letter or caravan its destination too). One message per guild
    /// marked; with trials off the rank catches up (0.4's seal rule, now quests). <paramref name="standingBefore"/> is the standing before the pay, so the
    /// rank messages come once, after the marks.
    /// </summary>
    void QuestDoneFrom(World world, Quest done, Standing standingBefore, int fromSite = -1)
    {
        int perksBefore = state.PerkCount(t);
        var marked = FloorRules.MarkQuestDone(state, done.Offer, world.GameHours);
        foreach (int s in marked) world.Post(Words.StairsOpen(TownOf(s), t.Trials));
        if (marked.Count > 0) GuildQuestsMod.Log($"charter: a job done for {string.Join(", ", marked.Select(TownOf))} ({state.QuestDone.Count}/{CharterRules.Guilds})");
        if (state.PerkCount(t) > perksBefore) AfterSeals(world, perksBefore, standingBefore);
        else AfterStanding(world, standingBefore, fromSite);
        if (marked.Count > 0) PublishCharter(world.GameHours);
    }

    /// <summary>
    /// A trial fight won or a fallen guild counted (FloorRules already applied): milestones, the rank messages against <paramref name="before"/>, the
    /// boards and the map again. <paramref name="perksBefore"/>: what the perks counted before.
    /// </summary>
    internal void AfterWin(World world, Standing before, int perksBefore)
    {
        if (state.PerkCount(t) > perksBefore) { AfterSeals(world, perksBefore, before); return; }
        AfterStanding(world, before);
        Republish(world);
    }

    /// <summary>
    /// What the perks count went from <paramref name="before"/> up: milestones are announced (the Grand Charter pays its purse once), the rank catches up
    /// without trials, the rank messages are said against <paramref name="standingBefore"/> (null: now), and the boards roll again with the new perks.
    /// <paramref name="quiet"/>: nothing changed.
    /// </summary>
    void AfterSeals(World world, int before, Standing? standingBefore = null, bool quiet = false)
    {
        int now = state.PerkCount(t);
        int reached = CharterRules.Reached(now);
        while (state.MilestonesAnnounced < reached)
        {
            var m = CharterRules.Milestones[state.MilestonesAnnounced++];
            if (m.Count >= CharterRules.Guilds)
            {
                Goods.Pay(world, CharterRules.GrandPurse);
                double start = state.CharterStartHour;
                world.Post(Words.GrandCharter(double.IsFinite(start) ? (world.GameHours - start) / 24 : 0, state.QuestsDone, t.Trials));
                GuildQuestsMod.Log($"charter: GRAND CHARTER after {state.QuestsDone} quests");
            }
            else world.Post(Words.Milestone(m, t.Trials));
        }
        if (quiet || now <= before) return;
        var standing = standingBefore ?? state.Standing;
        state.Settle(t);
        AfterStanding(world, standing);
        Republish(world);
    }

    /// <summary>Trials off: whether reputation is held at the rank's cap (the charter lacks the guilds served for the next rank).</summary>
    bool AtCap(Standing s) => Ranks.CapOf(s.Rank) is { } cap && s.Reputation >= cap;

    /// <summary>The map's copy at <paramref name="hour"/> (the retry waits run out with time: the 60-tick step publishes it again).</summary>
    void PublishCharter(double hour)
    {
        var states = new byte[CharterRules.Guilds];
        for (int i = 0; i < states.Length; i++)
            states[i] = state.Fallen.Contains(i) ? CharterMap.Fallen
                : !t.Trials ? (state.QuestDone.ContainsKey(i) ? CharterMap.Won : state.Visited.Contains(i) ? CharterMap.Visited : CharterMap.Unvisited)
                : FloorRows.StateOf(state, i, hour, t) switch
                {
                    FloorState.Won => CharterMap.Won,
                    FloorState.Open => CharterMap.Open,
                    FloorState.NeedsReputation or FloorState.Waiting => CharterMap.JobDone,
                    _ => state.Visited.Contains(i) ? CharterMap.Visited : CharterMap.Unvisited,
                };
        int count = state.PerkCount(t);
        var old = PublishedCharter;
        if (old.Count != count || old.Trials != t.Trials || !old.States.AsSpan().SequenceEqual(states)) PublishedCharter = new CharterMap(states, count, t.Trials);
    }

    /// <summary>The F10 phrase.</summary>
    string DescribeCharter() =>
        $"charter: {state.Wins}/{CharterRules.Guilds} wins ({state.Seals.Count} guilds won{(state.Credited > 0 ? $", {state.Credited} credited" : "")}), "
        + $"a job done for {state.QuestDone.Count}" + (CharterRules.TitleOf(state.PerkCount(t)) is { Length: > 0 } title ? $" ({title})" : "")
        + $", {state.Visited.Count} visited" + (state.Fallen.Count > 0 ? $", {state.Fallen.Count} fallen" : "")
        + (state.Bank > 0 ? $", {state.Bank} reputation kept" : "") + $", {state.QuestsDone} quests handed in"
        + (t.Trials ? $", next fight {FloorRules.FightNumber(state)} needs {Ladder.BarOf(FloorRules.FightNumber(state))}" : "");
}
