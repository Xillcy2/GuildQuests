using Meitou.Data.Ui;
using GuildQuests.Core;
using GuildQuests.Ui;

namespace GuildQuests.Tests;

public class BoardBinderTests
{
    static BoardSnapshot Snap(bool licence = true, int cats = 1000) => new(6, "The Hub", new Standing(40, Rank.F), 100, "E", licence, cats, 300,
        "New quests in 7 h",
        [new OfferRow("3.6.0.0", "Kill 4 Dust Bandits", "1.2 km north-east", "400 cats, 16 reputation", "5 days", "tip", false),
         new OfferRow("3.6.0.1", "Hunt 3 Goats", "here", "300 cats, 14 reputation", "5 days", "tip", true)],
        [new QuestRow("2.6.0.3", "Bring 12 Hemp", "4/12 delivered", "3 days", 5, false, "tip")], 1200);

    static UiBindings Bind(BoardSnapshot s, IReadOnlySet<string>? pending = null)
    {
        var b = new UiBindings();
        foreach (var n in new[] { "GqAccept0", "GqAccept1", "GqDeliver0", "GqComplete0", "GqDrop0", "GqReroll" }) b.Disabled.Add(n);   // as the game does
        BoardBinder.Fill(b, s, pending ?? new HashSet<string>(), "");
        return b;
    }

    [Fact]
    public void Rows_are_filled_and_only_what_can_be_done_is_enabled()
    {
        var b = Bind(Snap());
        Assert.Equal("Quest Board - Adventurers Guild of The Hub", b.Text["GqRoot"]);
        Assert.Equal("Kill 4 Dust Bandits", b.Text["GqOffer0Title"]);
        Assert.DoesNotContain("GqAccept0", b.Disabled);
        Assert.Equal("TAKEN", b.Text["GqAccept1"]);
        Assert.Contains("GqAccept1", b.Disabled);
        Assert.Contains("GqOffer2", b.Hidden);
        Assert.Equal("DELIVER 5", b.Text["GqDeliver0"]);
        Assert.Contains("GqComplete0", b.Disabled);
        Assert.Contains("GqDeliver1", b.Hidden);
        Assert.Equal(0.4f, b.Progress["GqRepBar"], 3);
        Assert.Equal("0", b.Properties["GqOffer0Title"]["tooltip_type"]);
    }

    [Fact]
    public void Without_a_licence_nothing_can_be_accepted_and_pending_rows_wait()
    {
        var b = Bind(Snap(licence: false));
        Assert.Contains("GqAccept0", b.Disabled);
        Assert.Contains("Licence", b.Text["GqStatus"]);           // 0.4: someone at this board must carry it
        var p = Bind(Snap(), new HashSet<string> { "3.6.0.0" });
        Assert.Equal("...", p.Text["GqAccept0"]);
        Assert.Contains("GqAccept0", p.Disabled);
    }

    [Fact]
    public void Buttons_decode_to_the_row_they_were_drawn_for()
    {
        var s = Snap();
        Assert.Equal(("accept", "3.6.0.1"), BoardBinder.Decode("GqAccept1", s));
        Assert.Equal(("drop", "2.6.0.3"), BoardBinder.Decode("GqDrop0", s));
        Assert.Null(BoardBinder.Decode("GqDrop2", s));
        Assert.Null(BoardBinder.Decode("SomethingElse", s));
    }

    [Fact]
    public void The_floor_line_takes_the_trial_buttons_place_and_the_status_line_says_where_you_stand()
    {
        var off = Bind(Snap());                                                  // trials off: no floor line, no floor status
        Assert.Contains("GqFloor", off.Hidden);
        Assert.Equal("", off.Text["GqStatus"]);
        Assert.Null(BoardBinder.Decode("GqFloor", Snap()));                       // a text line: nothing to click
        var on = Snap() with { Trials = true, Bar = 100, FromBar = 0, FloorHere = "Trial floor: open (fight 1)",
            FloorStatus = "Wins 0 of 20  -  next fight needs 100 reputation (you have 40)" };
        var b = Bind(on);
        Assert.DoesNotContain("GqFloor", b.Hidden);
        Assert.Equal("Trial floor: open (fight 1)", b.Text["GqFloor"]);
        Assert.Contains("you have 40", b.Properties["GqFloor"].Values.First(v => v.Contains("Wins")));
        Assert.Equal(on.FloorStatus, b.Text["GqStatus"]);
        Assert.Contains("Licence", Bind(on with { Licence = false }).Text["GqStatus"]);          // what stops you taking quests comes first
        var said = new UiBindings();
        BoardBinder.Fill(said, on, new HashSet<string>(), "Quest accepted: Kill 4 Dust Bandits.");
        Assert.Equal("Quest accepted: Kill 4 Dust Bandits.", said.Text["GqStatus"]);             // and a message from the last click before both
        Assert.Equal(0.4f, b.Progress["GqRepBar"], 3);                                          // toward the next fight's bar: 40 of 100
    }
}
