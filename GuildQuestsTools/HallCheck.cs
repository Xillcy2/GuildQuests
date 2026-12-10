using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// The 20 guild halls (2026-11-07), over the base game and our files (the halls are ours alone): each guild has its own house record with its own
/// interior, named as the game will look it up, holding exactly one quest board, its own; each guild's staff live only in that house; each hall keeps a
/// counter spot, posts and at least one shop stock container; no two halls look the same; nothing the generator placed (a piece not where its
/// starting room had it: added, swapped in, the board) overlaps another piece; and the walk test passes: from the door people reach the counter, every
/// post and the board, except what the generator reported cut off in the base-game room itself (a hall with nothing added). Outside: sign and banners
/// (<see cref="Outside"/>).
/// </summary>
static class HallCheck
{
    /// <summary>Banner centre above the door's sill (world units): the generator asks 34, then 24 or 44.</summary>
    const float BannerLow = 20, BannerHigh = 50, BannerClearOfDoor = 4, BannerOnWall = 10;

    /// <summary>
    /// The outside of a guild house (2026-11-07), as written to its zone file and placed the game's way (on the building ground): the GUILD sign and two
    /// banners in this guild's colours; no part of either has collision, so they can never block the door or a path; each banner hangs on the house's wall
    /// (the wall within <see cref="BannerOnWall"/> of its origin, the base game's own range), beside the main door and not across its opening, its centre
    /// <see cref="BannerLow"/>..<see cref="BannerHigh"/> above the sill, its cloth above the ground.
    /// </summary>
    static void Outside(GameData b, OutsidePlacement outside, Dictionary<string, Meitou.Data.World.BuildingPlacement> placed, SiteTable.Site s, string where, Action<bool, string> pass)
    {
        // Placed the game's way (PlacementHeights.cs): a level building with no parent stands on the building ground plus its instance Y (the house: 0).
        (GameRecord Record, Vector3 Position, Quaternion Rotation, string Id)? Placed(string id) => placed.TryGetValue(id, out var p) && b.Db.Find(p.BuildingId) is { } r
            ? (r, new Vector3(p.Position.X, b.Terrain.BuildingGroundAt(p.Position.X, p.Position.Z) + p.Position.Y, p.Position.Z), p.Rotation, id) : null;
        var sign = Placed(Sites.OutsideInstanceOf(s.Number, 0));
        var banners = new[] { 1, 2 }.Select(k => Placed(Sites.OutsideInstanceOf(s.Number, k))).Where(x => x is not null).Select(x => x!.Value).ToList();
        pass(sign?.Record.StringId == Ids.GuildSign && banners.Count == 2 && banners.All(x => x.Record.StringId == Ids.SiteBanners[s.Number]),
            $"{where} outside: the GUILD sign and {banners.Count} of 2 banners in its colours are placed");
        var records = new[] { b.Db.Find(Ids.GuildSign), b.Db.Find(Ids.SiteBanners[s.Number]) };
        pass(records.All(r => r is not null && !OutsidePlacement.HasCollision(b.Db, r)), $"{where} outside: sign and banner have no collision (they never block a door)");
        if (Placed(Sites.InstanceOf(s.Number)) is not { } house) return;
        string shape = SiteTable.Houses[s.House].Vanilla;
        var doors = new Doors(b).At(shape, house.Position, house.Rotation);
        foreach (var banner in banners)
        {
            double yaw = Fcs.YawOf(banner.Rotation);
            var door = doors.MinBy(d => Vector2.Distance(new(d.Centre.X, d.Centre.Z), new(banner.Position.X, banner.Position.Z)))!;
            float above = banner.Position.Y - door.Sill;
            float along = MathF.Abs((banner.Position.X - door.Centre.X) * -door.Away.Y + (banner.Position.Z - door.Centre.Z) * door.Away.X);
            float clothAboveGround = banner.Position.Y - 13.7f - b.Terrain.HeightAt(banner.Position.X, banner.Position.Z);
            float? wall = outside.WallDistance(shape, house.Position, house.Rotation, banner.Position, yaw);
            pass(above >= BannerLow && above <= BannerHigh && along >= door.HalfWidth + BannerClearOfDoor && clothAboveGround > 0 && wall is { } w && MathF.Abs(w) <= BannerOnWall,
                $"{where} outside: banner {banner.Id[..4]} hangs on the wall ({(wall is { } ww ? $"{ww:0.0} behind" : "NO WALL")}), {above:0} above the sill, "
                + $"{along - door.HalfWidth:0} past the door's edge, cloth {clothAboveGround:0} above the ground");
        }
    }

    /// <summary>
    /// 0.5: the hall's trial floor (out/trialfloors.json) as the mod will use it: every spot, turned to world with the house's position and yaw exactly as
    /// the mod turns it (<see cref="TrialFloorSpots.ToWorld"/>), lies on a kept polygon of the hall's walking mesh at its height (kept = reached from the
    /// door); the stair foot on the ground floor, the officiant and the examiners on the trial floor; at least 60 m2 open; three examiner spots; and the
    /// file's yaw convention is the engine's (the game's own placement of the hall's nodes, against ToWorld of their layout positions).
    /// </summary>
    static void Floor(GameData b, TrialFloors floors, Dictionary<int, TrialFloor> spots, SiteTable.Site s, string where, Action<bool, string> pass)
    {
        if (!spots.TryGetValue(s.Number, out var f))
        {
            pass(false, $"{where} has a trial floor in {TrialFloorSpots.File}");
            return;
        }
        if (floors.MeshOf(s.Number, out string? problem) is not { } m) { pass(false, $"{where} trial floor: {problem}"); return; }
        var (mesh, house, yaw, _, _) = m;
        string? Off(Vector3 local, string what)
        {
            var w = TrialFloorSpots.ToWorld(local, house, yaw);
            int p = mesh.Nearest(w.X, w.Y, w.Z, 8, out _);
            return p >= 0 && mesh.Kept[p] && MathF.Abs(mesh.Centre(p).Y - w.Y) <= 15 ? null : $"{what} ({local.X:0}, {local.Y:0}, {local.Z:0})";
        }
        var off = new[] { Off(f.StairFoot, "stair foot"), Off(f.Officiant, "officiant") }
            .Concat(f.Arena.Select((a, i) => Off(a, $"arena {i + 1}"))).Concat(f.ExaminerSpots.Select((a, i) => Off(a, $"examiner {i + 1}"))).OfType<string>().ToList();
        pass(off.Count == 0, $"{where} trial floor spots lie on the hall's walking mesh, reached from the door"
            + (off.Count > 0 ? $"; off it: {string.Join(", ", off)}" : $" ({2 + f.Arena.Count + f.ExaminerSpots.Count} spots)"));
        bool levels = f.StairFoot.Y < TrialFloor.Margin && MathF.Abs(f.Officiant.Y - f.FloorY) <= TrialFloor.Margin
            && f.ExaminerSpots.All(x => MathF.Abs(x.Y - f.FloorY) <= TrialFloor.Margin) && f.FloorY > 2 * TrialFloor.Margin;
        pass(levels && f.ExaminerSpots.Count >= 3, $"{where} trial floor {f.FloorY / 10:0.0} m up: stair foot on the ground floor ({f.StairFoot.Y / 10:0.0} m), "
            + $"officiant and {f.ExaminerSpots.Count} examiner spots on the trial floor");
        float? convention = floors.ConventionError(s.Number);
        pass(convention is < 1, $"{where} trial floor spots turn to world as the game turns the hall's nodes (largest difference {convention:0.00} units)");
        // The warden turns back whoever is not a fighter at the trial floor's height: the counter spots and the board must be below it (the shop's stock
        // may be upstairs: the receptionist sells from it, nobody walks to it).
        var layout = b.Db.Find(Ids.SiteHouses[s.Number]) is { } houseRecord ? b.Layouts.Find(houseRecord, SiteTable.LayoutName, exterior: false) : null;
        var upstairs = layout?.Instances.Values.Where(i => !i.IsCleared && i.Position.Y >= f.FloorY - TrialFloor.Margin && b.Db.Find(i.Target) is { } r
            && (Ids.IsQuestBoard(r.StringId) || r.GetBool("is node") && r.GetInt("node type") == 0))
            .Select(i => b.Db.Find(i.Target)!.Name).ToList() ?? [];
        pass(upstairs.Count == 0, $"{where} the counter spots and the board are below the trial floor" + (upstairs.Count > 0 ? $"; upstairs: {string.Join(", ", upstairs)}" : ""));
    }

    public static void Run(string outDir, Action<bool, string> pass)
    {
        ArtCheck.Run(outDir, pass);
        var b = GameData.Load(Path.Combine(outDir, Ids.File), baseGame: true);
        var builder = new HallBuilder(b, new HallRooms(b));
        var signatures = new Dictionary<string, int>();
        // Each hall's starting room, from the generator's report.
        var rows = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "sites.generated.json"))).RootElement.EnumerateArray().ToList();
        var roomOf = rows.Where(e => e.TryGetProperty("hall", out _) && e.TryGetProperty("room", out _))
            .ToDictionary(e => e.GetProperty("hall").GetInt32() - 1, e => e.GetProperty("room").GetString() ?? "");
        // What the generator proved cut off in the base-game room itself (still cut with nothing added): the only cut-offs allowed.
        var accepted = rows.Where(e => e.TryGetProperty("walk", out _) && e.GetProperty("cut_in_room").GetBoolean()).ToDictionary(e => e.GetProperty("walk").GetInt32() - 1,
            e => e.GetProperty("cut").EnumerateArray().Select(c => c.GetString() ?? "").ToList());
        var walker = new HallWalk(b);
        var outside = new OutsidePlacement(b);
        var placedOutside = b.World.Buildings().Where(x => x.InstanceId.EndsWith(Sites.InstanceSuffix, StringComparison.Ordinal)).ToDictionary(x => x.InstanceId);
        var floors = new TrialFloors(b);
        string floorFile = Path.Combine(outDir, TrialFloorSpots.File);
        List<string> floorProblems = [];
        var floorSpots = File.Exists(floorFile) ? TrialFloorSpots.Parse(File.ReadAllText(floorFile), out floorProblems) : null;
        pass(floorSpots is not null && floorProblems.Count == 0, $"{TrialFloorSpots.File} reads: {floorSpots?.Count ?? 0} trial floors"
            + (floorProblems.Count > 0 ? $" ({string.Join("; ", floorProblems)})" : ""));
        foreach (var s in SiteTable.Sites)
        {
            string where = $"site {s.Number + 1} ({s.Town})";
            var house = b.Db.Find(Ids.SiteHouses[s.Number]);
            var layout = house is null ? null : b.Layouts.Find(house, SiteTable.LayoutName, exterior: false);
            int boards = layout?.Instances.Values.Count(i => Ids.IsQuestBoard(i.Target)) ?? 0;
            bool own = layout?.Instances.Values.Any(i => i.Target == Ids.SiteBoards[s.Number]) == true;
            pass(layout is not null && boards == 1 && own, $"{where} has its own interior: {layout?.Instances.Count ?? 0} objects, {boards} quest board{(own ? " (its own)" : "")}");
            var board = b.Db.Find(Ids.SiteBoards[s.Number]);
            pass(board is not null && board.GetBool("has inventory") && !board.GetBool("has lock") && !board.GetReferences("functionality").Any() && !builder.HoldsStock(board.StringId)
                && board.GetReferences("parts").Select(r => b.Db.Find(r.TargetStringId)).Any(part => part?.GetPath("xml collision").Length > 0),
                $"{where} quest board is a plain board the click can find: a container with collision, no lock, not the shop's stock");
            string Texture(string? part) => part is null ? "" : b.Db.Find(part)?.GetReferences("material").Select(m => b.Db.Find(m.TargetStringId)?.GetPath("texture map") ?? "").FirstOrDefault() ?? "";
            string boardTexture = Texture(board?.GetReferences("parts").Select(r => r.TargetStringId).FirstOrDefault());
            var banner = b.Db.Find(Ids.SiteBanners[s.Number]);
            string bannerTexture = Texture(banner?.GetReferences("parts").Select(r => r.TargetStringId).FirstOrDefault(id => id == Ids.SiteBannerParts[s.Number]));
            pass(boardTexture.EndsWith($"gq_quest_board_{s.Number + 1:00}.dds", StringComparison.Ordinal) && bannerTexture.EndsWith($"gq_guild_banner_{s.Number + 1:00}.dds", StringComparison.Ordinal),
                $"{where} board and banner wear its own colours ({Path.GetFileName(boardTexture.Replace('\\', '/'))}, {Path.GetFileName(bannerTexture.Replace('\\', '/'))})");
            var staff = b.Db.Find(Ids.GuildStaff[s.Number]);
            var homes = staff?.GetReferences("building").Select(r => r.TargetStringId).ToList() ?? [];
            pass(homes.SequenceEqual([Ids.SiteHouses[s.Number]]) && staff!.GetString("layout interior") == SiteTable.LayoutName,
                $"{where} staff live only in their own house ({string.Join(", ", homes)})");
            Outside(b, outside, placedOutside, s, where, pass);
            if (floorSpots is not null) Floor(b, floors, floorSpots, s, where, pass);
            if (layout is null) continue;

            var pieces = layout.Instances.Values.Where(i => !i.IsCleared).Select(i => (i, r: b.Db.Find(i.Target))).Where(x => x.r?.Type == RecordTypes.BUILDING).ToList();
            int counters = pieces.Count(x => x.r!.GetBool("is node") && x.r.GetInt("node type") == 0);
            int posts = pieces.Count(x => x.r!.GetBool("is node") && x.r.GetInt("node type") is 1 or 2);
            int stock = pieces.Count(x => builder.HoldsStock(x.i.Target));
            pass(counters >= 1 && posts >= 2 && stock >= 1, $"{where} hall keeps a counter spot ({counters}), posts ({posts}) and shop stock containers ({stock})");
            string signature = HallGeometry.Signature(pieces.Select(x => (x.i.Target, x.i.Position)));
            if (signatures.TryGetValue(signature, out int twin)) pass(false, $"{where} hall looks the same as site {twin + 1}'s");
            signatures[signature] = s.Number;

            // What the generator placed: a piece not where its starting room had it (2-unit tolerance).
            var shape = b.Db.Find(SiteTable.Houses[s.House].Vanilla)!;
            var start = roomOf.TryGetValue(s.Number, out var room) ? b.Layouts.Find(shape, room, false) : null;
            pass(start is not null, $"{where} hall's starting room '{room}' is a base-game room of {shape.Name}");
            var vanillaSpots = start?.Instances.Values.Select(i => (i.Target, i.Position)).ToList() ?? [];
            bool Vanilla(GameInstance i) => vanillaSpots.Any(v => v.Target == i.Target && Vector3.Distance(v.Position, i.Position) < 2);
            var placed = pieces.Where(x => !x.r!.GetBool("is node") && builder.BoxOf(x.i.Target) is not null)
                .Select(x => (x.i, p: new HallGeometry.Placed(x.i.Position, Fcs.YawOf(x.i.Rotation), builder.BoxOf(x.i.Target)!.Value), ours: !Vanilla(x.i))).ToList();
            var clashes = placed.Where(a => a.ours).SelectMany(a => placed.Where(o => !ReferenceEquals(o.i, a.i) && HallGeometry.Overlap(a.p, o.p, 0)
                && !(Ids.IsQuestBoard(a.i.Target) && !o.ours))      // the board covers the shelf's ground and may touch what stood beside it
                .Select(o => $"{b.Db.Find(a.i.Target)?.Name ?? a.i.Target} / {b.Db.Find(o.i.Target)?.Name}")).Distinct().ToList();
            pass(clashes.Count == 0, $"{where} hall: the {placed.Count(x => x.ours)} pieces the generator placed overlap nothing"
                + (clashes.Count > 0 ? $" ({string.Join("; ", clashes.Take(4))})" : ""));

            var walk = walker.Test(s.Number);
            var allowed = accepted.TryGetValue(s.Number, out var a) ? a : [];
            var unexpected = walk.Cut.Where(c => !allowed.Contains(c)).ToList();
            pass(walk.Spots > 0 && unexpected.Count == 0, $"{where} hall walk test: {walk.Spots - walk.Cut.Count} of {walk.Spots} spots (counter, posts, board) reached from the door"
                + (walk.Cut.Count > 0 ? $"; cut off{(unexpected.Count == 0 ? " in the base-game room too" : "")}: {string.Join("; ", walk.Cut.Distinct())}" : ""));
        }
    }
}
