using Meitou.Data.Ui;
#if MEITOU_CLASSIC
using Meitou.Ui;
#endif
using GuildQuests.Core;

namespace GuildQuests.Ui;

/// <summary>
/// Fills the board window's bindings from a snapshot (design §8), and says which row a button belongs to. Pure apart from the binding types, so it
/// is tested offline. A button is enabled by removing it from <see cref="UiBindings.Disabled"/> and naming its action (the game disables every
/// layout button first, PlayerInterface.BindFaithfulScreen).
/// </summary>
public static class BoardBinder
{
    public const string Screen = "guildquests.board";
    public const int OfferRows = 5, QuestRows = 3;

    static void Enable(UiBindings b, string name, string caption)
    {
        b.Disabled.Remove(name);
        b.Actions[name] = name;
        b.Text[name] = caption;
    }

    static void Tip(UiBindings b, string name, string text) => b.Properties[name] = UiTooltips.TextProperties(text);

    /// <summary>
    /// Writes <paramref name="s"/> into <paramref name="b"/>. <paramref name="pending"/>: row ids clicked and not yet seen applied (paused game, or the
    /// tick has not run): their buttons stay disabled and say so.
    /// </summary>
    public static void Fill(UiBindings b, BoardSnapshot s, IReadOnlySet<string> pending, string status)
    {
        b.Text["GqRoot"] = s.Header;
        b.Text["GqRank"] = s.RankLine;
        b.Progress["GqRepBar"] = (float)s.Progress;
        b.Text["GqRepText"] = s.RepText;
        b.Text["GqOffersHead"] = s.Chart.OffersHead;
        var c = s.Chart;
        string here = !c.Trials ? (c.HereDone ? "You have done a job for this guild." : "No job done for this guild yet: the first quest you finish here pays half again.")
            : c.HereWon ? "You won this guild's trial fight."
            : c.HereDone ? "You have done a job for this guild: its stair warden lets you up to the trial floor once your reputation allows."
            : "No job done for this guild yet: finish any of these quests to open its trial floor upstairs (the first pays half again).";
        Tip(b, "GqOffersHead", here + $"\nEach quest has {s.Offers.FirstOrDefault()?.Limit ?? "a few days"} once accepted.");
        b.Text["GqNext"] = s.NextLine;
        for (int i = 0; i < OfferRows; i++)
        {
            string row = $"GqOffer{i}";
            if (i >= s.Offers.Count) { b.Hidden.Add(row); continue; }
            var o = s.Offers[i];
            b.Text[row + "Title"] = o.Title;
            b.Text[row + "Info"] = o.Info;
            Tip(b, row + "Title", o.Tooltip);
            Tip(b, row + "Info", o.Tooltip);
            if (o.Taken) b.Text[$"GqAccept{i}"] = "TAKEN";
            else if (pending.Contains(o.Id)) b.Text[$"GqAccept{i}"] = "...";
            else if (!s.Licence) { b.Text[$"GqAccept{i}"] = "ACCEPT"; Tip(b, $"GqAccept{i}", "One of your people at this board must carry an Adventurer Licence (the receptionist sells them)."); }
            else Enable(b, $"GqAccept{i}", "ACCEPT");
        }
        for (int j = 0; j < QuestRows; j++)
        {
            string row = $"GqQuest{j}";
            if (j >= s.Quests.Count)
            {
                b.Text[row + "Title"] = "(free slot)";
                b.Text[row + "Info"] = "";
                foreach (var n in new[] { "GqDeliver", "GqComplete", "GqDrop" }) b.Hidden.Add(n + j);
                continue;
            }
            var q = s.Quests[j];
            b.Text[row + "Title"] = q.Title;
            b.Text[row + "Info"] = q.Info;
            Tip(b, row + "Title", q.Tooltip);
            Tip(b, row + "Info", q.Tooltip);
            bool busy = pending.Contains(q.Id);
            if (q.CanDeliver > 0 && !busy) Enable(b, $"GqDeliver{j}", $"DELIVER {q.CanDeliver}"); else b.Text[$"GqDeliver{j}"] = "DELIVER";
            if (q.Done && !busy) Enable(b, $"GqComplete{j}", "COMPLETE"); else b.Text[$"GqComplete{j}"] = "COMPLETE";
            if (!busy) Enable(b, $"GqDrop{j}", "DROP"); else b.Text[$"GqDrop{j}"] = "...";
        }
        string reroll = s.RerollCost > 0 ? $"RE-ROLL ({s.RerollCost})" : "RE-ROLL (FREE)";
        if (s.Cats >= s.RerollCost && !pending.Contains("reroll")) Enable(b, "GqReroll", reroll); else b.Text["GqReroll"] = reroll;
        Tip(b, "GqReroll", s.RerollCost > 0 ? $"New quests for today for {s.RerollCost} cats." : "New quests for today, free for the Guildmaster.");
        b.Text["GqRefresh"] = s.Refresh;
        // 0.5: where 0.4's trial button was, this hall's trial floor in a few words; the tooltip has the whole status line.
        if (s.FloorHere.Length > 0)
        {
            b.Text["GqFloor"] = s.FloorHere;
            Tip(b, "GqFloor", s.FloorStatus + "\nThe stair warden at the foot of the stairs lets three of yours up to the trial floor once you have done a job for "
                + "this guild and your reputation reaches the next fight's bar. Win, and the guild sets its seal on your charter.");
        }
        else b.Hidden.Add("GqFloor");
        b.Text["GqCharterHead"] = c.Head;
        b.Text["GqCharterNext"] = c.NextLine;
        b.Text["GqCharterNames"] = c.Names;
        foreach (var n in new[] { "GqCharterHead", "GqCharterNext", "GqCharterNames" }) if (c.Tip.Length > 0) Tip(b, n, c.Tip);
        b.Text["GqStatus"] = status.Length > 0 ? status
            : !s.Licence ? "To take quests, one of your people at this board must carry an Adventurer Licence (the receptionist sells them)."
            : s.FloorStatus;
    }

    /// <summary>The action a button stands for, with the row's id from the snapshot it was drawn from; null for a button that is not ours.</summary>
    public static (string Action, string Id)? Decode(string widget, BoardSnapshot s)
    {
        static bool Row(string w, string prefix, out int i) { i = -1; return w.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(w.AsSpan(prefix.Length), out i); }
        if (widget == "GqReroll") return ("reroll", "reroll");
        if (Row(widget, "GqAccept", out int a) && a < s.Offers.Count) return ("accept", s.Offers[a].Id);
        if (Row(widget, "GqDeliver", out int d) && d < s.Quests.Count) return ("deliver", s.Quests[d].Id);
        if (Row(widget, "GqComplete", out int c) && c < s.Quests.Count) return ("complete", s.Quests[c].Id);
        if (Row(widget, "GqDrop", out int x) && x < s.Quests.Count) return ("drop", s.Quests[x].Id);
        return null;
    }
}
