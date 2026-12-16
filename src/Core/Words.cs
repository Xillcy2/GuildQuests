namespace GuildQuests.Core;

/// <summary>Every text the board and the messages show (pure, tested). Plain words; ASCII only (the game's fonts lack most symbols).</summary>
public static class Words
{
    static string Plural(int n, string one) => n == 1 ? one : one.EndsWith('s') ? one : one + "s";

    /// <summary>The quest's line on the board, e.g. "Kill 5 Dust Bandits", "Hunt 3 Goats", "Bring 12 Hemp", "Defeat Bugmaster".</summary>
    public static string Title(Offer o) => o.Kind switch
    {
        QuestKind.KillFaction => $"Kill {o.Count} {o.TargetName}",
        QuestKind.HuntAnimal => $"Hunt {o.Count} {Plural(o.Count, o.TargetName)}",
        QuestKind.BringItems => $"Bring {o.Count} {o.TargetName}",
        QuestKind.Boss => $"Defeat {o.TargetName}",
        QuestKind.RivalCamp => $"Clear the rival adventurers' camp ({o.Count})",
        QuestKind.Escort => $"Escort the caravan to {o.TargetName}",
        QuestKind.Courier => $"Carry a letter to the guild of {o.TargetName}",
        _ => o.TargetName,
    };

    /// <summary>A direction and distance from (fromX, fromZ) to (x, z): "1.2 km north-east", "here". +X is east, +Z is south; 10 units = 1 m.</summary>
    public static string Direction(float fromX, float fromZ, float x, float z)
    {
        float dx = x - fromX, dz = z - fromZ;
        double metres = Math.Sqrt(dx * dx + dz * dz) / 10;
        if (metres < 100) return "here";
        string[] names = ["east", "south-east", "south", "south-west", "west", "north-west", "north", "north-east"];
        double angle = Math.Atan2(dz, dx) * 180 / Math.PI;          // 0 = east, 90 = south
        int i = (int)Math.Round(((angle % 360) + 360) % 360 / 45) % 8;
        string far = metres < 1000 ? $"{Math.Round(metres / 50) * 50:0} m" : $"{metres / 1000:0.0} km";
        return $"{far} {names[i]}";
    }

    /// <summary>
    /// Hours left as the board says it: "4 days", "1 day 6 h", "5 h", "under an hour". From 3 days on, whole days rounded to the nearest (0.6: they were
    /// cut down, so a 5-day quest read "4 days left" the moment it was taken).
    /// </summary>
    public static string TimeLeft(double hours)
    {
        if (hours < 1) return "under an hour";
        if (hours >= 72) { int days = (int)Math.Round(hours / 24, MidpointRounding.AwayFromZero); return $"{days} {Plural(days, "day")}"; }
        int h = (int)hours, d = h / 24, rest = h % 24;
        return d == 0 ? $"{h} h" : rest == 0 ? $"{d} {Plural(d, "day")}" : $"{d} {Plural(d, "day")} {rest} h";
    }

    public static string Progress(Quest q) => q.Offer.Kind switch
    {
        QuestKind.KillFaction or QuestKind.HuntAnimal or QuestKind.RivalCamp => $"{q.Progress}/{q.Offer.Count}",
        QuestKind.BringItems => $"{q.Progress}/{q.Offer.Count} delivered",
        QuestKind.Courier => q.Done ? "delivered" : "to deliver",
        _ => q.Done ? "done" : "not yet",
    };

    public static string Reward(int cats, int rep) => $"{cats:N0} cats, {rep} reputation";

    /// <summary>A reward as a row's short line says it: "9,800 cats, 112 rep" (from <see cref="Reward"/>'s text).</summary>
    public static string RewardShort(string reward) => reward.EndsWith(" reputation", StringComparison.Ordinal) ? reward[..^" reputation".Length] + " rep" : reward;

    public static string Refusal(BoardRefusal r, int licencePrice) => r switch
    {
        BoardRefusal.NoLicence => $"One of your people at this board must carry an Adventurer Licence (the receptionist sells one for {licencePrice} cats).",
        BoardRefusal.Full => "You already have as many quests as the guild allows. Finish or drop one first.",
        BoardRefusal.Taken => "That quest is already taken.",
        BoardRefusal.NotDone => "That quest is not done yet.",
        BoardRefusal.NothingToGive => "None of your people carries what that quest asks for.",
        BoardRefusal.NoMoney => "You don't have enough cats.",
        BoardRefusal.WrongRank => "Your rank is too low for that quest.",
        BoardRefusal.Unknown => "That quest is no longer on the board.",
        BoardRefusal.AlreadyHeld => "You already hold that job: you took it at another guild's board.",
        _ => "",
    };

    /// <summary>A quest just done, and where to hand it in: "Kill 5 Dust Bandits: done. Hand it in at any guild board (nearest: Squin, 1.2 km south-west)."</summary>
    public static string Done(Offer o, string nearestTown, string direction) =>
        $"{Title(o)}: done. Hand it in at any guild board" + (nearestTown.Length > 0 ? $" (nearest: {nearestTown}, {direction})." : ".");

    /// <summary>"1 day", "5 days" (0.6: the board said "1 days" with the setting at one day).</summary>
    public static string Days(int n) => $"{n} {Plural(n, "day")}";

    /// <summary>The deadline warning: "Quest due in 5 h: Kill 5 Dust Bandits (2/5)."; for a done quest (0.6) "Hand it in within 5 h: Kill 5 Dust
    /// Bandits is done. Any guild board takes it."</summary>
    public static string DueSoon(Quest q, double hoursLeft) => q.Done
        ? $"Hand it in within {TimeLeft(hoursLeft)}: {Title(q.Offer)} is done. Any guild board takes it."
        : $"Quest due in {TimeLeft(hoursLeft)}: {Title(q.Offer)} ({Progress(q)}).";

    /// <summary>A quest that can no longer be done through no fault of yours (0.6), with why: "Quest called off: Defeat Bugmaster (someone else killed
    /// Bugmaster). No reputation lost."</summary>
    public static string Voided(Offer o, string why) => $"Quest called off: {Title(o)} ({why}). No reputation lost.";

    /// <summary>The accepted message (0.6: says where and how long): "Quest accepted: Kill 5 Dust Bandits (350 m north-east, 5 days to finish)."</summary>
    public static string Accepted(Offer o, string where, int days) => $"Quest accepted: {Title(o)} ({where}, {Days(days)} to finish).";

    /// <summary>An escort that failed because the caravan was lost.</summary>
    public static string CaravanLost(Offer o, int penalty) => $"Quest failed: the caravan bound for {o.TargetName} was lost (-{penalty} reputation).";

    /// <summary>Hurting the guild's own people: "The Adventurers Guild heard you knocked out one of its own (-15 reputation)."</summary>
    public static string HurtMember(bool killed, int penalty) =>
        $"The Adventurers Guild heard you {(killed ? "killed" : "knocked out")} one of its own (-{penalty} reputation).";

    /// <summary>0.7.6: the line after an imported game brought the guild progress over.</summary>
    public static string Imported(Rank rank, int dropped) =>
        $"The guilds remember you: your rank ({rank}) and your guild record came with you."
        + (dropped > 0 ? $" {dropped} held quest{(dropped == 1 ? "" : "s")} stayed in the old world." : "");

    public static string Completed(Offer o, int cats, int rep) => $"Quest done: {Title(o)}. The guild pays {cats:N0} cats (+{rep} reputation).";
    public static string Expired(Offer o, int penalty) => $"Quest failed: {Title(o)} ran out of time (-{penalty} reputation).";

    /// <summary>0.6: a done quest that ran out says so: it was not handed in.</summary>
    public static string Expired(Quest q, int penalty) => q.Done
        ? $"Quest failed: {Title(q.Offer)} was done but not handed in in time (-{penalty} reputation)."
        : Expired(q.Offer, penalty);
    public static string Counted(Quest q) => $"{Title(q.Offer)}: {Progress(q)}";
    public static string RankUp(Rank r) => $"The Adventurers Guild raises you to rank {r}.";
    // ---- the charter (0.4; 0.5: a seal is a trial fight won) ----

    /// <summary>Trials off (0.5): the rank waits until you have done a job for enough guilds (0.4's seal steps, now quests).</summary>
    public static string RankHeld(Rank rank, Rank next, int need, int have) =>
        $"Your rank is held at {rank} until you have done a job for {need} {(need == 1 ? "guild" : "guilds")} (you have {have}) for rank {next}. "
        + "Reputation you earn meanwhile is kept.";

    /// <summary>The first job's extra pay, said with the completion.</summary>
    public const string SealBonus = "A guild's first job pays half again.";

    /// <summary>A milestone: counted in trial fights won (trials on) or in guilds you have done a job for (trials off).</summary>
    public static string Milestone(CharterRules.Milestone m, bool trials = true) =>
        $"Charter milestone, {m.Count} {(trials ? "trial fights won" : "guilds served")}: the guild names you {m.Title}. From now on {m.Perk}.";

    /// <summary>All 20: every trial fight won (trials on) or a job done for every guild (trials off).</summary>
    public static string GrandCharter(double days, int quests, bool trials)
    {
        int d = Math.Max(1, (int)Math.Round(days));
        return $"GRAND CHARTER: {(trials ? $"all {CharterRules.Guilds} trial fights won" : $"a job done for all {CharterRules.Guilds} guilds")}, in {d} {(d == 1 ? "day" : "days")} "
            + $"and {quests} {(quests == 1 ? "quest" : "quests")}. The guild pays you {CharterRules.GrandPurse:N0} cats and names you Guildmaster.";
    }

    /// <summary>A character of yours reaches a guild for the first time (0.5: its trial fight, or the job that opens its stairs).</summary>
    public static string Arrived(string town, bool won, bool questDone, int wins, bool trials) =>
        !trials ? $"Your people reach the Adventurers Guild of {town}." + (questDone ? "" : " Its first job pays half again.")
        : won ? $"Your people reach the Adventurers Guild of {town}. You have won its trial fight ({wins} of {CharterRules.Guilds})."
        : questDone ? $"Your people reach the Adventurers Guild of {town}. Its stair warden knows your work: ask about the trial floor."
        : $"Your people reach the Adventurers Guild of {town}. Do a job for it and its stair warden will let you up for a trial fight (the first job pays half again).";

    /// <summary>A guild gone from the world: counted as won (trials on) or served (trials off) for the rest of the game.</summary>
    public static string Fallen(string town, int count, bool trials) =>
        $"The Adventurers Guild of {town} is gone. The other guilds count it as {(trials ? "won" : "served")} on your charter ({count} of {CharterRules.Guilds}).";

    // ---- the trial floors (0.5) ----

    public static string StairsOpen(string town, bool trials) => trials
        ? $"The guild of {town} knows your work now: its stair warden will let you up for a trial fight once your reputation allows."
        : $"The guild of {town} knows your work now.";
    public static string TrialsOn(int wins) => $"Rank trials are on: your rank counts as {wins} {(wins == 1 ? "win" : "wins")} on the trial floors.";
    /// <summary>Reputation just reached the next fight's bar.</summary>
    public static string FightOpen(int n, int bar) =>
        $"Your reputation ({bar:N0}) now opens trial fight {n}: ask the stair warden at a guild where you have done a job.";

    /// <summary>
    /// The same, naming where (0.6): the nearest guild whose stair warden lets you up now (<paramref name="town"/> empty: none yet, a job opens one;
    /// <paramref name="direction"/> "here" at the board you stand at).
    /// </summary>
    public static string FightOpen(int n, int bar, string town, string direction) => town.Length == 0
        ? $"Your reputation ({bar:N0}) now opens trial fight {n}. Do a job for a guild and its stair warden will let you up."
        : direction == "here" ? $"Your reputation ({bar:N0}) now opens trial fight {n}: this guild's stair warden will let you up."
        : $"Your reputation ({bar:N0}) now opens trial fight {n}: the nearest guild that will let you up is {town}, {direction}.";

    /// <summary>What the warden adds when he cannot let you up (0.6): the nearest guild whose trial floor is open to you now.</summary>
    public static string OpenElsewhere(string town, string direction) => $"The nearest trial floor open to you: {town}, {direction}.";
    /// <summary>The warden's answer; <paramref name="runningAt"/>: the town of a fight running now (0.6: the warden says where).</summary>
    public static string Floor(FloorRefusal r, int need, int have, double waitHours, string town, string runningAt = "") => r switch
    {
        FloorRefusal.TrialsOff => "Rank trials are turned off in mod settings.",
        FloorRefusal.AlreadyWon => $"You've already won the trial fight here in {town}. Try another guild.",
        FloorRefusal.NoQuestHere => $"Finish a job for the guild of {town} first. Then I'll let you up.",
        FloorRefusal.ReputationShort => $"Your next fight needs {need:N0} reputation. You have {have:N0}.",
        FloorRefusal.Waiting => $"You lost here not long ago. Come back in {TimeLeft(waitHours)}.",
        FloorRefusal.FightRunning => runningAt.Length > 0 ? $"There's a trial fight going on already, at the guild of {runningAt}." : "There's a trial fight going on already.",
        _ => "Up you go. Three of yours, no more. The rest wait down here.",
    };
    /// <summary>0.7.7: every trial floor of the guild is under water where its house stands (the world's one water level; a hall moved in the editor).</summary>
    public static string FloorFlooded(string town) =>
        $"The trial floor of the {town} guild is under water: no trial fight can be held there. Take your trial to another guild.";

    public static string TurnedBack(string town) => $"The stair warden of {town}: \"Not you. Only the three I let up go to the trial floor.\"";
    public static string FightStarts(int n, string style, string town) =>
        $"Trial fight {n} in {town}: three {style} examiners are on their way up. Blades count as blunted; nobody dies here.";
    public static string FightWon(string town, int wins, Rank? newRank) => $"Victory! The guild of {town} sets its seal on your charter ({wins} of {CharterRules.Guilds})."
        + (newRank is { } r ? $" You are now rank {r}." : "");
    public static string FightLost(string town, double hours) => $"Defeat. Everyone is patched up. The warden of {town} will let you up again in {TimeLeft(hours)}.";
    public static string FightCalledOff(string why) => $"The trial fight is called off ({why}). No loss, no wait.";

    public static string LetterDelivered(string town) => $"Letter delivered to the Adventurers Guild of {town}. Hand the quest in for your pay.";
    public static string LetterNotHere(string town) => $"This letter is for the Adventurers Guild of {town}: deliver it at that guild's board.";

    public const string TooFar = "Bring a character closer to the guild.";
}
