using System.Numerics;
using Meitou.Data.Ui;
#if MEITOU_CLASSIC
using Meitou.Ui;
#endif
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuests.Ui;

/// <summary>
/// The native overlay part (design §8): every frame it lets <see cref="BoardScreen.Frame"/> open a board the receptionist asked for; and when the
/// Kenshi window could not be added, it draws the same board as a plain panel (Panel / Label / Button, like QuestLog's fallback) with a button per
/// row. The overlay draws only while the HUD shows (not during a conversation), under the game's windows.
/// </summary>
sealed class FallbackPanel : IUiExtension
{
    internal static volatile bool Open;
    public string Id => "GuildQuests";
    public void Register(UiRegistration r) => new View(r).Register();

    sealed class View(UiRegistration r)
    {
        static readonly Vector4 WindowBg = new(0.075f, 0.066f, 0.058f, 0.96f), ButtonBg = new(0.27f, 0.19f, 0.12f, 1),
            ButtonHover = new(0.42f, 0.29f, 0.17f, 1), Ink = new(0.93f, 0.89f, 0.80f, 1), Muted = new(0.70f, 0.66f, 0.58f, 1), Gold = new(0.86f, 0.70f, 0.38f, 1);
        readonly Dictionary<string, string> styles = new(StringComparer.Ordinal);
        string? actClose, actRow;
        int ids;

        public void Register()
        {
            actClose = r.RegisterAction("close", _ => Open = false);
            actRow = r.RegisterAction("row", a =>
            {
                var parts = a.Argument.Split('|', 2);
                if (parts.Length == 2 && GuildSystem.Boards.GetValueOrDefault(BoardScreen.OpenSite) is { } s) BoardScreen.Click(s, parts[0], parts[1]);
            });
            r.Contribute(UiSlots.Overlay, Build);
            // 0.7.9: guild and quest pins on Meitou's own world map (Meitou HUD on); the faithful map keeps its own (QuestMapPins.AfterMapContent).
            r.AddMapMarkers(QuestMapPins.NativeMarkers);
        }

        string Style(string role, float s)
        {
            string name = $"{role}-{(int)MathF.Round(s * 20)}";
            if (styles.TryGetValue(name, out var key)) return key;
            var pad = new UiInsets(8 * s, 0, 6 * s, 0);
            UiStyle style = role switch
            {
                "window" => new() { Skin = ModWindowStyling.MeitouWindowTheme.Plate, Background = WindowBg },
                "text" => new() { Text = Ink, TextScale = 0.9f * s, TextPadding = pad },
                "muted" => new() { Text = Muted, TextScale = 0.85f * s, TextPadding = pad },
                "title" => new() { Skin = ModWindowStyling.MeitouWindowTheme.PaperTitle, Text = Gold, TextScale = 1.1f * s, TextPadding = pad },
                _ => new() { Skin = ModWindowStyling.MeitouWindowTheme.Button, Background = ButtonBg, Hover = ButtonHover, Active = ButtonBg, Text = Ink, TextScale = 0.9f * s, TextAlign = "Center VCenter" },
            };
            return styles[name] = r.RegisterStyle(name, style);
        }

        UiNode Node(float x, float y, float w, float h, string style, UiNodeKind kind = UiNodeKind.Panel, string text = "", string? action = null,
            string arg = "", bool pick = false) =>
            new(r.Key($"n{ids++}"), kind)
            {
                Placement = new UiPlacement(Math.Max(0, w), Math.Max(0, h), x, y), Style = style, Text = text, Action = action ?? "", Argument = arg,
                Pickable = pick || kind == UiNodeKind.Button,
            };

        UiNode Build(UiFrameContext ctx)
        {
            ids = 0;
            var root = new UiNode(r.Key("root")) { Pickable = false };
            try { BoardScreen.Frame(); } catch (Exception e) { GuildQuestsMod.LogError($"board frame: {e.Message}"); }
            if (!Open || BoardScreen.Works || GuildSystem.Boards.GetValueOrDefault(BoardScreen.OpenSite) is not { } snap) return root;
            var screen = ctx.Viewport;
            float s = Math.Clamp(screen.Height / 1080f, 0.75f, 2.5f);
            float ww = 980 * s, wh = 690 * s, x0 = (screen.Width - ww) / 2, y0 = (screen.Height - wh) / 2;
            var win = Node(x0, y0, ww, wh, Style("window", s), pick: true);
            root.Children.Add(win);
            win.Children.Add(Node(0, 0, ww - 40 * s, 36 * s, Style("title", s), UiNodeKind.Label, snap.Header));
            win.Children.Add(Node(ww - 38 * s, 4 * s, 30 * s, 28 * s, Style("button", s), UiNodeKind.Button, "X", actClose));
            win.Children.Add(Node(0, 38 * s, ww, 26 * s, Style("text", s), UiNodeKind.Label,
                $"{snap.RankLine}{(snap.Chart.Bank > 0 ? $" (+{snap.Chart.Bank:N0} kept)" : "")}   {snap.NextLine}   {snap.Chart.OffersHead}"));
            var pending = BoardScreen.Pending(snap);
            float y = 72 * s;
            for (int i = 0; i < snap.Offers.Count && i < BoardBinder.OfferRows; i++, y += 56 * s)
            {
                var o = snap.Offers[i];
                win.Children.Add(Node(10 * s, y, 560 * s, 24 * s, Style("text", s), UiNodeKind.Label, o.Title));
                win.Children.Add(Node(10 * s, y + 24 * s, 560 * s, 22 * s, Style("muted", s), UiNodeKind.Label,
                    o.Info));
                string label = o.Taken ? "TAKEN" : pending.Contains(o.Id) ? "..." : "ACCEPT";
                if (!o.Taken && !pending.Contains(o.Id) && snap.Licence)
                    win.Children.Add(Node(580 * s, y + 8 * s, 110 * s, 30 * s, Style("button", s), UiNodeKind.Button, label, actRow, $"accept|{o.Id}"));
                else win.Children.Add(Node(580 * s, y + 8 * s, 110 * s, 30 * s, Style("muted", s), UiNodeKind.Label, label));
            }
            y = 72 * s;
            for (int j = 0; j < snap.Quests.Count; j++, y += 84 * s)
            {
                var q = snap.Quests[j];
                win.Children.Add(Node(700 * s, y, 270 * s, 24 * s, Style("text", s), UiNodeKind.Label, q.Title));
                win.Children.Add(Node(700 * s, y + 24 * s, 270 * s, 22 * s, Style("muted", s), UiNodeKind.Label, q.Info));
                bool busy = pending.Contains(q.Id);
                float bx = 700 * s;
                if (q.CanDeliver > 0 && !busy) { win.Children.Add(Node(bx, y + 48 * s, 85 * s, 28 * s, Style("button", s), UiNodeKind.Button, "DELIVER", actRow, $"deliver|{q.Id}")); bx += 92 * s; }
                if (q.Done && !busy) { win.Children.Add(Node(bx, y + 48 * s, 85 * s, 28 * s, Style("button", s), UiNodeKind.Button, "COMPLETE", actRow, $"complete|{q.Id}")); bx += 92 * s; }
                if (!busy) win.Children.Add(Node(bx, y + 48 * s, 85 * s, 28 * s, Style("button", s), UiNodeKind.Button, "DROP", actRow, $"drop|{q.Id}"));
            }
            float by = wh - 160 * s;
            // 0.5: this hall's trial floor where 0.4's trial button was (the warden upstairs is talked to, not clicked).
            if (snap.FloorHere.Length > 0)
                win.Children.Add(Node(700 * s, by - 38 * s, 270 * s, 30 * s, Style("text", s), UiNodeKind.Label, snap.FloorHere));
            if (snap.Cats >= snap.RerollCost && !pending.Contains("reroll"))
                win.Children.Add(Node(10 * s, by, 180 * s, 30 * s, Style("button", s), UiNodeKind.Button,
                    snap.RerollCost > 0 ? $"RE-ROLL ({snap.RerollCost})" : "RE-ROLL (FREE)", actRow, "reroll|reroll"));
            win.Children.Add(Node(200 * s, by, 400 * s, 30 * s, Style("muted", s), UiNodeKind.Label, snap.Refresh));
            string line = !snap.Licence ? "To take quests, one of your people here must carry an Adventurer Licence." : snap.FloorStatus;
            if (line.Length > 0) win.Children.Add(Node(10 * s, by + 34 * s, ww - 20 * s, 26 * s, Style("muted", s), UiNodeKind.Label, line));
            // 0.4: the guild charter, the board window's bottom strip: head, what next, and the 20 towns in two lines (0.5, trials on: gold won, dark a job
            // done, "*" open now, pale no job yet, red fallen).
            var chart = snap.Chart;
            float cy = wh - 92 * s;
            win.Children.Add(Node(0, cy, 520 * s, 26 * s, Style("title", s), UiNodeKind.Label, chart.Head));
            win.Children.Add(Node(520 * s, cy, 450 * s, 26 * s, Style("text", s), UiNodeKind.Label, chart.NextLine));
            string sep = CharterRows.OnDark(CharterRows.Separator);
            var towns = CharterRows.OnDark(chart.Names).Split(sep);
            int half = (towns.Length + 1) / 2;
            win.Children.Add(Node(0, cy + 28 * s, ww, 26 * s, Style("text", s), UiNodeKind.Label, string.Join(sep, towns.Take(half))));
            win.Children.Add(Node(0, cy + 54 * s, ww, 26 * s, Style("text", s), UiNodeKind.Label, string.Join(sep, towns.Skip(half))));
            return root;
        }
    }
}
