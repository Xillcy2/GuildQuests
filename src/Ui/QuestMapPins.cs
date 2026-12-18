using System.Numerics;
using HarmonyLib;
using Meitou.Data.Ui;
#if MEITOU_CLASSIC
using Meitou.Ui;
#endif
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuests.Ui;

/// <summary>
/// Shows guild locations and immutable active-quest snapshots on the world map. 2026-11-07: the caravan you are escorting has its own marker where it
/// is now (besides its destination), and a running trial fight marks its guild. 0.5: a guild's marker shows its trial floor (gold won, a gold ring
/// when it is open to you now, white a job done or visited, grey not yet visited, red fallen).
/// </summary>
static class QuestMapPins
{
    const float MapExtent = 147456;

    internal static void Install(Harmony harmony) =>
        harmony.Patch(Hooks.AddMapContent, postfix: new HarmonyMethod(typeof(QuestMapPins), nameof(AfterMapContent)));

    static void AfterMapContent(object __instance, string id, List<UiControl> controls)
    {
        if (id != "overview" || !Tuning.Current.MapPins || GuildSystem.Current is null) return;
        try
        {
            int image = controls.FindIndex(c => c.Name == "MapImage");
            if (image < 0) return;
            float uiScale = ReadUiScale(__instance);
            var bounds = controls[image].Bounds;
            var viewport = controls[image].Clip ?? bounds;
            int insertAt = Math.Max(image, controls.FindLastIndex(c => c.Clip is { } clip && clip.Equals(viewport)));
            var charter = GuildSystem.PublishedCharter;
            // Zoomed in as far as the game shows town names (its zoom level 1: 0.4 x the UI scale per pixel of the 4096 map canvas): label each guild.
            bool labels = bounds.Width >= 0.4f * uiScale * 4096;
            var gold = new Vector4(1, 0.78f, 0.22f, 1);
            foreach (var site in GuildSystem.PublishedSites)
            {
                byte state = charter.StateOf(site.Index);
                var tint = state switch
                {
                    CharterMap.Won => gold,
                    CharterMap.Fallen => new Vector4(0.78f, 0.38f, 0.30f, 1),
                    CharterMap.Visited or CharterMap.Open or CharterMap.JobDone => new Vector4(0.92f, 0.92f, 0.88f, 1),
                    _ => new Vector4(0.55f, 0.55f, 0.55f, 1),
                };
                string stateLine = charter.Trials ? state switch
                {
                    CharterMap.Won => "You won its trial fight.",
                    CharterMap.Fallen => "Fallen: counted as won on your charter.",
                    CharterMap.Open => "Its trial floor is open to you now: ask the stair warden.",
                    CharterMap.JobDone => "A job done here: its trial floor opens with the reputation (or after the wait).",
                    CharterMap.Visited => "Visited. Do a job for this guild to open its trial floor.",
                    _ => "Not yet visited. Do a job for this guild to open its trial floor.",
                } : state switch
                {
                    CharterMap.Won => "A job done for this guild.",
                    CharterMap.Fallen => "Fallen: counted as served on your charter.",
                    CharterMap.Visited => "Visited. Finish one of its quests to serve it.",
                    _ => "Not yet visited.",
                };
                string countLine = charter.Trials ? $"Guild charter: {charter.Count} of {CharterRules.Guilds} trial fights won."
                    : $"Guild charter: a job done for {charter.Count} of {CharterRules.Guilds} guilds.";
                float x = site.Position.X, z = site.Position.Z;
                if (Math.Abs(x) > MapExtent || Math.Abs(z) > MapExtent) continue;
                var centre = Screen(bounds, x, z);
                // 0.4: larger than before (26) with a dark outline behind, so a guild stands out from the game's own markers and its seal colour shows.
                float size = 32 * uiScale, edge = 6 * uiScale;
                var rect = new UiRect(centre.X - size / 2, centre.Y - size / 2, size, size);
                var visible = rect.Intersect(viewport);
                if (visible.Width <= 0 || visible.Height <= 0) continue;
                // 0.5: an open trial floor gets a gold ring (the same marker, larger, behind the dark outline).
                if (state == CharterMap.Open)
                {
                    float ring = 14 * uiScale;
                    controls.Insert(++insertAt, new UiControl($"guildhouse-pin-ring-{site.Index}", "ImageBox",
                        new UiRect(rect.X - ring / 2, rect.Y - ring / 2, size + ring, size + ring), "", "", "", true, new Dictionary<string, string>
                        {
                            ["ImageResource"] = "Kenshi_MapMarkers", ["ImageGroup"] = "SmallPlace", ["ImageName"] = "SmallPlace",
                            ["Colour"] = FormattableString.Invariant($"{gold.X} {gold.Y} {gold.Z} {gold.W}"),
                        }, default, gold, Pickable: false, Clip: viewport));
                }
                controls.Insert(++insertAt, new UiControl($"guildhouse-pin-edge-{site.Index}", "ImageBox",
                    new UiRect(rect.X - edge / 2, rect.Y - edge / 2, size + edge, size + edge), "", "", "", true, new Dictionary<string, string>
                    {
                        ["ImageResource"] = "Kenshi_MapMarkers", ["ImageGroup"] = "SmallPlace", ["ImageName"] = "SmallPlace",
                        ["Colour"] = "0 0 0 0.85",
                    }, default, new Vector4(0, 0, 0, 0.85f), Pickable: false, Clip: viewport));
                var properties = new Dictionary<string, string>
                {
                    ["ImageResource"] = "Kenshi_MapMarkers",
                    ["ImageGroup"] = "SmallPlace",
                    ["ImageName"] = "SmallPlace",
                    [UiTooltips.Type] = "4",
                    [UiTooltips.Data] = $"Adventurers Guild of {site.TownName}\n{stateLine}\n{countLine}\nApproach the guild house to use its board.",
                };
                properties["Colour"] = FormattableString.Invariant($"{tint.X} {tint.Y} {tint.Z} {tint.W}");
                controls.Insert(++insertAt, new UiControl($"guildhouse-pin-{site.Index}", "ImageBox", rect, "", "", "", true,
                    properties, default, tint, Pickable: true, Clip: viewport));
                if (labels)
                {
                    // "Guild" under the marker in its colour, with the game's own text shadow (its map labels: the text again in black, 1 px off).
                    string text = state switch
                    {
                        CharterMap.Won => charter.Trials ? "Guild (won)" : "Guild (served)",
                        CharterMap.Open => "Guild (open)",
                        _ => "Guild",
                    };
                    float lw = 200 * uiScale, lh = 22 * uiScale, ly = rect.Y + size + 1 * uiScale;
                    var font = new Dictionary<string, string> { ["FontName"] = "Kenshi_StandardFont_Medium", ["TextAlign"] = "HCenter Top" };
                    controls.Insert(++insertAt, new UiControl($"guildhouse-label-shadow-{site.Index}", "TextBox", new UiRect(centre.X - lw / 2 + 1, ly + 1, lw, lh), text, "", "",
                        true, font, default, new Vector4(0, 0, 0, 1), Pickable: false, TextScale: 0.85f * uiScale, Clip: viewport));
                    controls.Insert(++insertAt, new UiControl($"guildhouse-label-{site.Index}", "TextBox", new UiRect(centre.X - lw / 2, ly, lw, lh), text, "", "",
                        true, font, default, tint, Pickable: false, TextScale: 0.85f * uiScale, Clip: viewport));
                }
            }
            if (GuildSystem.PublishedTrial is { } trial && Math.Abs(trial.X) <= MapExtent && Math.Abs(trial.Z) <= MapExtent)
            {
                var centre = Screen(bounds, trial.X, trial.Z);
                float size = 30 * uiScale;
                var rect = new UiRect(centre.X - size / 2, centre.Y - size / 2, size, size);
                var visible = rect.Intersect(viewport);
                if (visible.Width > 0 && visible.Height > 0)
                    controls.Insert(++insertAt, new UiControl("guildquest-trial-pin", "ImageBox", rect, "", "", "", true, new Dictionary<string, string>
                    {
                        ["ImageResource"] = "Kenshi_MapMarkers", ["ImageGroup"] = "Character", ["ImageName"] = "Character",
                        [UiTooltips.Type] = "4", [UiTooltips.Data] = trial.Title + "\nOn its trial floor: three examiners, blades blunted, nobody dies.",
                    }, default, new Vector4(1, 0.55f, 0.1f, 1), Pickable: true, Clip: viewport));
            }
            var clusters = new List<(Vector2 Centre, List<QuestMapPin> Quests)>();
            foreach (var quest in GuildSystem.PublishedQuestPins)
            {
                float x = quest.X, z = quest.Z;
                if (Math.Abs(x) > MapExtent || Math.Abs(z) > MapExtent) continue;
                var centre = Screen(bounds, x, z);
                var cluster = clusters.FindIndex(c => Vector2.Distance(c.Centre, centre) < 28 * uiScale);
                if (cluster >= 0) { clusters[cluster].Quests.Add(quest); continue; }
                clusters.Add((centre, [quest]));
            }
            foreach (var cluster in clusters)
            {
                var centre = cluster.Centre;
                var quests = cluster.Quests;
                float size = 28 * uiScale;
                var rect = new UiRect(centre.X - size / 2, centre.Y - size / 2, size, size);
                var visible = rect.Intersect(viewport);
                if (visible.Width <= 0 || visible.Height <= 0) continue;
                var primary = quests.OrderBy(q => q.Kind switch
                {
                    QuestKind.Boss => 0,
                    QuestKind.RivalCamp => 1,
                    QuestKind.Escort => 2,
                    QuestKind.Courier => 2,
                    QuestKind.HuntAnimal => 2,
                    _ => 3,
                }).First();
                var tint = primary.Live ? new Vector4(0.95f, 0.95f, 0.95f, 1) : primary.Kind switch
                {
                    QuestKind.Boss => new Vector4(1, 0.24f, 0.18f, 1),
                    QuestKind.RivalCamp => new Vector4(0.8f, 0.32f, 1, 1),
                    QuestKind.Escort => new Vector4(0.22f, 0.78f, 1, 1),
                    QuestKind.Courier => new Vector4(0.95f, 0.88f, 0.62f, 1),
                    QuestKind.HuntAnimal => new Vector4(0.35f, 1, 0.48f, 1),
                    _ => new Vector4(1, 0.76f, 0.2f, 1),
                };
                string tip = string.Join("\n\n", quests.Select(q => $"{(q.Live ? "Your caravan" : KindLabel(q.Kind))}: {q.Title}\nProgress: {q.Progress}"))
                    + "\n\nOpen the guild board to review these quests.";
                var properties = new Dictionary<string, string>
                {
                    ["ImageResource"] = "Kenshi_MapMarkers",
                    ["ImageGroup"] = "Character",
                    ["ImageName"] = "Character",
                    [UiTooltips.Type] = "4",
                    [UiTooltips.Data] = tip,
                };
                controls.Insert(++insertAt, new UiControl("guildquest-pin-" + primary.Id, "ImageBox", rect, "", "", "", true,
                    properties, default, tint, Pickable: true, Clip: viewport));
            }
        }
        catch (Exception e) { GuildQuestsMod.LogError($"guild and quest map pins: {e.Message}"); }
    }

    /// <summary>
    /// 0.7.9: the same pins on Meitou's own world map (UiMode Meitou: Overview's Map tab, <c>OverviewMapTab</c>), which never builds the faithful
    /// "overview" screen that <see cref="AfterMapContent"/> draws into, so a player with Meitou's HUD on saw no guild or quest on the map. Given through
    /// the map marker API (UiRegistration.AddMapMarkers, read on the host thread each frame the map shows: published snapshots only). Answers
    /// nothing with the faithful HUD, where AfterMapContent draws the richer pins.
    /// </summary>
    static bool nativeLogged;

    internal static IEnumerable<UiMapMarker> NativeMarkers(UiMapContext context)
    {
        bool native = ModWindowStyling.MeitouWindowTheme.NativeHud(Hooks.Ui);
        if (!nativeLogged)
        {
            nativeLogged = true;
            GuildQuestsMod.Log($"Meitou map pins asked: pins {(Tuning.Current.MapPins ? "on" : "off")}, guilds {(GuildSystem.Current is null ? "not started" : GuildSystem.PublishedSites.Count.ToString())}, "
                + $"interface {(Hooks.Ui is null ? "not seen" : native ? "Meitou HUD" : "faithful HUD")}");
        }
        if (!Tuning.Current.MapPins || GuildSystem.Current is null || !native) return [];
        var list = new List<UiMapMarker>();
        try
        {
            var charter = GuildSystem.PublishedCharter;
            var gold = new Vector4(1, 0.78f, 0.22f, 1);
            // Meitou's map sizes a marker as a place's: the group's image (SmallPlace 26 px) x 0.5 on the whole map, x 0.85 zoomed in, so a pin
            // came out 13 px, a faint cross among the terrain. Scaled to the faithful map's 32 px guild pin and 28 px quest pin at every zoom.
            float guildScale = context.Level == 0 ? 2.45f : 1.45f, questScale = context.Level == 0 ? 2.2f : 1.3f;
            foreach (var site in GuildSystem.PublishedSites)
            {
                float x = site.Position.X, z = site.Position.Z;
                if (Math.Abs(x) > MapExtent || Math.Abs(z) > MapExtent) continue;
                byte state = charter.StateOf(site.Index);
                var tint = state switch
                {
                    CharterMap.Won => gold,
                    CharterMap.Fallen => new Vector4(0.78f, 0.38f, 0.30f, 1),
                    CharterMap.Visited or CharterMap.Open or CharterMap.JobDone => new Vector4(0.92f, 0.92f, 0.88f, 1),
                    _ => new Vector4(0.55f, 0.55f, 0.55f, 1),
                };
                string stateLine = charter.Trials ? state switch
                {
                    CharterMap.Won => "You won its trial fight.",
                    CharterMap.Fallen => "Fallen: counted as won on your charter.",
                    CharterMap.Open => "Its trial floor is open to you now: ask the stair warden.",
                    CharterMap.JobDone => "A job done here: its trial floor opens with the reputation (or after the wait).",
                    CharterMap.Visited => "Visited. Do a job for this guild to open its trial floor.",
                    _ => "Not yet visited. Do a job for this guild to open its trial floor.",
                } : state switch
                {
                    CharterMap.Won => "A job done for this guild.",
                    CharterMap.Fallen => "Fallen: counted as served on your charter.",
                    CharterMap.Visited => "Visited. Finish one of its quests to serve it.",
                    _ => "Not yet visited.",
                };
                string countLine = charter.Trials ? $"Guild charter: {charter.Count} of {CharterRules.Guilds} trial fights won."
                    : $"Guild charter: a job done for {charter.Count} of {CharterRules.Guilds} guilds.";
                string label = state switch
                {
                    CharterMap.Won => charter.Trials ? "Guild (won)" : "Guild (served)",
                    CharterMap.Open => "Guild (open)",
                    _ => "Guild",
                };
                var at = new Vector2(x, z);
                if (state == CharterMap.Open) list.Add(new UiMapMarker(at, "SmallPlace", gold, Scale: guildScale * 1.45f));
                list.Add(new UiMapMarker(at, "SmallPlace", new Vector4(0, 0, 0, 0.85f), Scale: guildScale * 1.2f));
                list.Add(new UiMapMarker(at, "SmallPlace", tint, label,
                    $"Adventurers Guild of {site.TownName}\n{stateLine}\n{countLine}\nApproach the guild house to use its board.", Scale: guildScale));
            }
            if (GuildSystem.PublishedTrial is { } trial && Math.Abs(trial.X) <= MapExtent && Math.Abs(trial.Z) <= MapExtent)
                list.Add(new UiMapMarker(new Vector2(trial.X, trial.Z), "Character", new Vector4(1, 0.55f, 0.1f, 1), null,
                    trial.Title + "\nOn its trial floor: three examiners, blades blunted, nobody dies.", Scale: questScale));
            // Quests that stand close together share one pin (as on the faithful map, there by screen distance; here 400 world units).
            var clusters = new List<(Vector2 At, List<QuestMapPin> Quests)>();
            foreach (var quest in GuildSystem.PublishedQuestPins)
            {
                if (Math.Abs(quest.X) > MapExtent || Math.Abs(quest.Z) > MapExtent) continue;
                var at = new Vector2(quest.X, quest.Z);
                int i = clusters.FindIndex(c => Vector2.Distance(c.At, at) < 400);
                if (i >= 0) clusters[i].Quests.Add(quest); else clusters.Add((at, [quest]));
            }
            foreach (var (at, quests) in clusters)
            {
                var primary = quests.OrderBy(q => q.Kind switch
                {
                    QuestKind.Boss => 0,
                    QuestKind.RivalCamp => 1,
                    QuestKind.Escort or QuestKind.Courier or QuestKind.HuntAnimal => 2,
                    _ => 3,
                }).First();
                var tint = QuestTint(primary);
                string tip = string.Join("\n\n", quests.Select(q => $"{(q.Live ? "Your caravan" : KindLabel(q.Kind))}: {q.Title}\nProgress: {q.Progress}"))
                    + "\n\nOpen the guild board to review these quests.";
                list.Add(new UiMapMarker(at, "Character", new Vector4(0, 0, 0, 0.85f), Scale: questScale * 1.2f));
                list.Add(new UiMapMarker(at, "Character", tint, null, tip, Scale: questScale));
            }
        }
        catch (Exception e) { GuildQuestsMod.LogError($"guild and quest map pins (Meitou map): {e.Message}"); }
        return list;
    }

    static Vector4 QuestTint(QuestMapPin q) => q.Live ? new Vector4(0.95f, 0.95f, 0.95f, 1) : q.Kind switch
    {
        QuestKind.Boss => new Vector4(1, 0.24f, 0.18f, 1),
        QuestKind.RivalCamp => new Vector4(0.8f, 0.32f, 1, 1),
        QuestKind.Escort => new Vector4(0.22f, 0.78f, 1, 1),
        QuestKind.Courier => new Vector4(0.95f, 0.88f, 0.62f, 1),
        QuestKind.HuntAnimal => new Vector4(0.35f, 1, 0.48f, 1),
        _ => new Vector4(1, 0.76f, 0.2f, 1),
    };

    static Vector2 Screen(UiRect bounds, float x, float z) =>
        new(bounds.X + (x + MapExtent) / (2 * MapExtent) * bounds.Width,
            bounds.Y + (z + MapExtent) / (2 * MapExtent) * bounds.Height);

    static float ReadUiScale(object ui)
    {
        try { return Hooks.UiScale?.GetValue(ui) is float scale && float.IsFinite(scale) && scale > 0 ? scale : 1; }
        catch { return 1; }
    }

    static string KindLabel(QuestKind kind) => kind switch
    {
        QuestKind.Boss => "Boss target",
        QuestKind.RivalCamp => "Rival camp",
        QuestKind.Escort => "Caravan destination",
        QuestKind.Courier => "Letter",
        QuestKind.HuntAnimal => "Hunt area",
        _ => "Target area",
    };
}
