using System.Text.Json;
using Meitou.Data.Ui;
using GuildQuests.Core;
using GuildQuests.Ui;

namespace GuildQuestsTools;

/// <summary>
/// The board window laid out offline (0.4): QuestBoard.layout expanded with the game's own MyGUI resources, filled by the mod's BoardBinder from a
/// sample board (0.5: 6 wins, four trial floors open, one waiting, a letter), arranged by the game's own MyGuiPresentation at a screen size, and
/// written as JSON (name, type, skin, bounds, caption, text colour, align, wrap, font) for tools/draw_board.py to paint. The game's painter is not run:
/// fonts are drawn by PIL, so text widths are close, not exact.
/// </summary>
static class BoardPreview
{
    public static int Run(string root, string kenshi, string outFile, int width, int height)
    {
        string gui = Path.Combine(kenshi, "data", "gui");
        var files = Directory.EnumerateFiles(gui, "*", SearchOption.AllDirectories)
            .GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        string? Resolve(string name) => files.GetValueOrDefault(Path.GetFileName(name));
        if (Resolve("kenshi_colours.xml") is { } colours) MyGuiColours.LoadPalette(colours);
        var res = MyGuiResources.Load("kenshi_init.xml", Resolve, "kenshi_fonts.xml");
        var layout = MyGuiTemplates.Expand(MyGuiReader.ReadLayout(Path.Combine(root, "QuestBoard.layout")), res);

        var b = new UiBindings();
        foreach (var w in layout.Widgets.Where(w => w.Type == "Button")) b.Disabled.Add(w.Name);      // as the game does before a bind
        BoardBinder.Fill(b, Sample(), new HashSet<string>(), "");
        var controls = MyGuiPresentation.Arrange(layout, width, height, b, res.Layers);

        var fonts = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? FontOf(string skin)
        {
            if (fonts.TryGetValue(skin, out var f)) return f;
            return fonts[skin] = res.Templates.TryGetValue(skin, out var t)
                ? t.Descendants("Property").FirstOrDefault(p => (string?)p.Attribute("key") == "FontName")?.Attribute("value")?.Value : null;
        }
        var list = controls.Select(c => new
        {
            c.Name, c.Type, c.Skin, X = c.Bounds.X, Y = c.Bounds.Y, W = c.Bounds.Width, H = c.Bounds.Height, c.Caption, c.Enabled,
            Text = MyGuiColours.Text(res, c, "normal", MyGuiColours.Ink) is var tc ? new[] { tc.X, tc.Y, tc.Z, tc.W } : null,
            Align = c.Properties.GetValueOrDefault("TextAlign") ?? "", Wrap = c.Properties.GetValueOrDefault("WordWrap") == "true",
            Font = c.Properties.GetValueOrDefault("FontName") ?? FontOf(c.Skin) ?? "",
            Background = new[] { c.Background.X, c.Background.Y, c.Background.Z, c.Background.W },
        }).ToList();
        File.WriteAllText(outFile, JsonSerializer.Serialize(new { width, height, controls = list }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{list.Count} controls at {width}x{height} -> {outFile}");
        foreach (var name in new[] { "GqRoot", "GqStatus", "GqCharterHead", "GqCharterNext", "GqCharterBox", "GqCharterNames", "GqFloor" })
            if (list.FirstOrDefault(c => c.Name == name) is { } c) Console.WriteLine($"  {name,-15} {c.X,7:0} {c.Y,7:0} {c.W,7:0} {c.H,7:0}  {c.Caption}");
        return 0;
    }

    /// <summary>
    /// A rank C adventurer at The Hub (0.5): 6 wins (2 fought, 4 credited from an older save), jobs done at seven guilds, the floors of The Hub, Stack,
    /// Heng and Sho-Battai open (the status line's longest: three names "and 1 more"), Tiny Settlement waiting after a loss, a letter for Shark.
    /// </summary>
    static BoardSnapshot Sample()
    {
        var t = new Tuning();
        const double hour = 300;
        var s = new GuildState { Standing = new Standing(1040, Rank.C), QuestsDone = 23, Credited = 4 };
        foreach (int site in new[] { 3, 9 }) s.Award([site], 24 * site);
        foreach (int site in new[] { 3, 5, 6, 9, 10, 15, 16 }) s.QuestDone[site] = 20 * site;
        s.LastLoss[10] = hour - 10;
        s.Visited.UnionWith([3, 5, 6, 7, 9, 10, 15, 16, 0]);
        var guilds = Enumerable.Range(0, CharterRules.Guilds).Select(i => new CharterGuild(i, CharterRules.Labels[i], -60000 + i * 7600f, (i % 5 - 2) * 9000f)).ToList();
        var charter = CharterRows.Build(s, guilds, 6, t, hour);
        var here = guilds[6];
        var offers = new List<Offer>
        {
            new("12.6.0.0", 6, QuestKind.KillFaction, "f", "Dust Bandits", 8, here.X + 3000, here.Z - 2000, 9800, 112, Rank.C),
            new("12.6.0.1", 6, QuestKind.Courier, "letter.7", "Shark", 1, guilds[7].X, guilds[7].Z, 6230, 86, Rank.C, "", 7),
            new("12.6.0.2", 6, QuestKind.HuntAnimal, "r", "Beak Thing", 6, here.X - 9000, here.Z, 7350, 96, Rank.C),
            new("12.6.0.3", 6, QuestKind.BringItems, "i", "Hemp", 9, here.X, here.Z, 4720, 78, Rank.F),
            new("12.6.0.4", 6, QuestKind.Boss, "u", "Bugmaster", 1, here.X + 12000, here.Z + 6000, 30240, 168, Rank.C),
        };
        var rows = offers.Select(o => BoardRows.Offer(o, here.X, here.Z, t, o.Id == "12.6.0.3", CharterRows.SealNote(s, o, i => CharterRules.Labels[i]),
            CharterRules.SealsOf(o).Any(x => x != 6 && !s.QuestDone.ContainsKey(x)))).ToList();
        var letter = new Quest { Offer = new Offer("11.0.0.2", 0, QuestKind.Courier, "letter.6", "The Hub", 1, here.X, here.Z, 3120, 40, Rank.C, "", 6), AcceptedHour = 270, Days = 5 };
        var bring = new Quest { Offer = offers[3], AcceptedHour = 290, Days = 5 };
        bring.Progress = 3;
        // 0.6: a done quest not handed in (its line says "hand in within ..."), with the widest count.
        var done = new Quest { Offer = new Offer("11.6.0.0", 6, QuestKind.KillFaction, "f2", "Starving Bandits", 12, here.X, here.Z, 9200, 104, Rank.C),
            AcceptedHour = 216, Days = 5, Progress = 12 };
        var quests = new List<QuestRow>
        {
            BoardRows.Quest(letter, 300, 0, t, here.X, here.Z, "Admag", deliverHere: true, CharterRows.SealNote(s, letter.Offer, i => CharterRules.Labels[i])),
            BoardRows.Quest(bring, 300, 4, t, here.X, here.Z, "The Hub"),
            BoardRows.Quest(done, 300, 0, t, here.X, here.Z, "The Hub"),
        };
        var board = new BoardSnapshot(6, "The Hub", s.Standing, Ranks.CapOf(s.Standing.Rank), "B", true, 12400, CharterRules.RerollCost(t, s.PerkCount(t)),
            BoardRows.Refresh(hour), rows, quests, 1, charter);
        return FloorRows.WithFloors(board, s, guilds, 6, hour, t);
    }
}
