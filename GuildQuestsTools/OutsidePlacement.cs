using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using GuildQuests;

namespace GuildQuestsTools;

/// <summary>
/// Where the outside decoration of a guild house goes (2026-11-07): two banners on the wall either side of the main door, and the GUILD sign. All are
/// free-standing level buildings in the house's zone file (a building of the current level data shows in old saves too) and have no collision, so they
/// can never block a door or a path. Base game only (the house's own base-game record: its doors, its walls).
/// <list type="bullet">
/// <item>Main door: of the doors whose sill is within a step of the ground (else the one with the lowest step: Squin), the one facing the town's centre.</item>
/// <item>Sign: where the base game hangs a sign with the same bracket on this house shape (an exterior layout), nearest the main door (all 20 sites have
/// one); else on the wall beside the door like a banner.</item>
/// <item>Banners: a line cast from outside, beside the door, onto the house's collision (every part, door and interior part laid out for the placement)
/// finds the wall; the banner hangs flat on it, facing the way that wall faces (a Swamp Shack's walls turn back 66 deg beside its door), its origin on the
/// wall as the base game's are; at another height or nearer the door when the wall is not there, the cloth would reach the ground, or it would sit
/// across the sign.</item>
/// <item>Heights: the house and every object stand on the building ground, the game's way (<see cref="OriginOf"/>).</item>
/// </list>
/// </summary>
sealed class OutsidePlacement(GameData vanilla)
{
    /// <summary>An object to place: record, world position (absolute height), yaw (degrees), and how its spot was found.</summary>
    public sealed record Thing(string Record, Vector3 At, double Yaw, string How);

    /// <summary>
    /// World units (10 = 1 m). Banners: centre this high above the door's sill, this far past the door's edge; sign (when the house shape has no base-game
    /// sign spot): this high, this far past the edge. Origins go ON the wall: measured 2026-11-08 (inspect-outside --backs) over every base-game sign and
    /// banner on the guild house shapes, the wall is 10 units behind to 10 in front of the origin, median about 1 in front (the bracket's back half sits in
    /// the wall; the banner cloth hangs 2.1 out). A banner keeps <see cref="ClearOfSign"/> from the sign's root (cloth half width 8.5 + margin) unless
    /// their heights overlap by at most <see cref="HeightTouch"/>: laid out (inspect-outside --bounds) a banner spans <see cref="BannerDown"/>..<see cref="BannerUp"/>
    /// round its origin and a base-game sign <see cref="SignDown"/>..<see cref="SignUp"/>; a sign's panel hangs 0.9 m or more out from the wall and a banner
    /// lies flat on it, so a banner just under a sign is no clash (Fish Isle: 0.8 overlap).
    /// </summary>
    const float BannerHeight = 34, BannerBeside = 14, SignHeight = 70, SignBeside = 38, ClearOfSign = 12;
    const float BannerDown = -15.4f, BannerUp = 15.4f, SignDown = -25.4f, SignUp = 9.1f, HeightTouch = 3;
    const string SignSupport = "3421-otto.mod";
    internal const string BannerSupport = "43317-changes_otto.mod";
    readonly Doors doors = new(vanilla);
    readonly CollisionCache collisions = new(vanilla.Install);

    /// <summary>When set (inspect-outside), why each refused wall spot was refused.</summary>
    public List<string>? Log { get; set; }

    public List<Thing> For(int site, string house, double x, double z, double yaw, Vector2 townCentre)
    {
        var origin = OriginOf(x, z);
        var turn = Fcs.Yaw(yaw);
        var all = doors.At(house, origin, turn);
        if (all.Count == 0) return [];
        // Doors within a step of the ground; when none is (Squin's only door: step 16 > 15, though the house passed the walk-in test), the lowest step.
        var usable = all.Where(d => d.Step <= Doors.MaxStep).ToList();
        if (usable.Count == 0) usable = [all.MinBy(d => d.Step)!];
        var door = usable.MinBy(d => Vector2.Distance(d.Outer, townCentre))!;
        var walls = Walls(house, origin, turn);
        var things = new List<Thing>();
        if (VanillaSignSpot(house, origin, turn, door) is { } spot) things.Add(new Thing(Ids.GuildSign, spot.At, spot.Yaw, $"base-game sign spot ({spot.From})"));
        else if (OnWall(door, 1, SignBeside, SignHeight, walls, []) is { } hit)
            things.Add(new Thing(Ids.GuildSign, hit.At, Facing(hit.Face), $"wall beside door {door.Index} ({hit.Part}, {Out(door, hit.At):0} out)"));
        var keepClear = things.Select(t => t.At).ToList();
        foreach (int side in new[] { -1, 1 })
            if (OnWall(door, side, BannerBeside, BannerHeight, walls, keepClear) is { } hit)
                things.Add(new Thing(Ids.SiteBanners[site], hit.At, Facing(hit.Face), $"wall beside door {door.Index} ({hit.Part}, {Out(door, hit.At):0} out, "
                    + $"{Vector2.Dot(hit.Face, door.Away) switch { >= 0.97f => "flat", var c => $"turned {MathF.Acos(c) * 180 / MathF.PI:0} deg" }})"));
        return things;
    }

    /// <summary>
    /// Where the game stands a level building at (x, z) with instance Y 0, as our house is placed: on the building ground (TerrainHeightmap.BuildingGroundAt,
    /// PlacementHeights.cs), a coarser grid up to 1.6 m off the terrain on steep ground. Every outside object is placed relative to it; the generator writes
    /// each object's instance Y over the building ground at its own spot (<see cref="InstanceY"/>).
    /// </summary>
    public Vector3 OriginOf(double x, double z) => new((float)x, vanilla.Terrain.BuildingGroundAt(x, z), (float)z);

    /// <summary>The instance Y that makes the game stand a level building with no state at height <paramref name="at"/>.Y: above the building ground there.</summary>
    public float InstanceY(Vector3 at) => at.Y - vanilla.Terrain.BuildingGroundAt(at.X, at.Z);

    /// <summary>The ground height under a point (the terrain as drawn).</summary>
    float Ground(Vector3 p) => vanilla.Terrain.HeightAt(p.X, p.Z);

    /// <summary>How far a point lies out of the door's centre along its way out (world units).</summary>
    internal static float Out(Doors.Door door, Vector3 p) => (p.X - door.Centre.X) * door.Away.X + (p.Z - door.Centre.Z) * door.Away.Y;

    /// <summary>The yaw that turns a model's +X (where banners and sign brackets face) along <paramref name="away"/>.</summary>
    internal static double Facing(Vector2 away) => Math.Atan2(-away.Y, away.X) * 180 / Math.PI;

    /// <summary>
    /// The house's collision triangles in the world (base-game record): every part the game lays out for this placement, its doors' parts and its
    /// interior parts (inner walls; the Snailhouse's ground-floor walls are only there), each part's own collision file under the part's transform.
    /// Passable parts are left out (a ray would stop on a curtain), as the engine's walking mesh leaves them out.
    /// </summary>
    List<(Vector3 A, Vector3 B, Vector3 C, string Part)> Walls(string house, Vector3 origin, Quaternion turn)
    {
        var list = new List<(Vector3, Vector3, Vector3, string)>();
        if (vanilla.Db.Find(house) is not { } record) return list;
        foreach (var mesh in WorldObjectLayout.Building(vanilla.Db, record, "outside", origin, turn, new BuildingState { WithInterior = true }))
        {
            if (mesh.Source.GetBool("passable") || mesh.CollisionPath(false) is not { Length: > 0 } path || collisions.Get(path) is not { } prepared) continue;
            foreach (var shape in prepared.Shapes)
            {
                var w = shape.Vertices.Select(v => Vector3.Transform(v, mesh.Transform)).ToArray();
                for (int i = 0; i + 2 < shape.Indices.Length; i += 3) list.Add((w[shape.Indices[i]], w[shape.Indices[i + 1]], w[shape.Indices[i + 2]], mesh.Source.Name + (mesh.Interior ? " (interior)" : mesh.DoorIndex >= 0 ? " (door)" : "")));
            }
        }
        return list;
    }

    /// <summary>
    /// A wall hit counts only this far behind / in front of the door's centre plane (world units), on a wall turned at most <see cref="MaxTurn"/> from the
    /// door's wall: the walls beside the 20 doors are 0 to 1.6 m out of it (frames, alcoves); a Swamp Shack's walls turn back ~66 deg right beside its door.
    /// </summary>
    const float WallBehind = 30, WallInFront = 25, MaxTurn = 75;

    /// <summary>Heights tried, added to the asked height: as asked, 1 m lower (a wall lower than the banner: Swamp Shack), 1 m higher (ground rising beside
    /// the door: Fish Isle). The cloth (half height <see cref="ClothHalfHeight"/>, banner.mesh at scale 1.1) keeps <see cref="ClothAboveGround"/> clear of the ground under it.</summary>
    static readonly float[] Heights = [0, -10, 10];
    const float ClothHalfHeight = 13.7f, ClothAboveGround = 3;   // banner.mesh Y +-12.5 at scale 1.1

    /// <summary>Beside the door's edge, nearer to it: tried when the wall at the first distance is not there (a door near the house's corner).</summary>
    const float NearEdge = 6;

    /// <summary>
    /// The wall beside a door, on <paramref name="side"/> (-1/+1) of it: a line from 6 m out, <paramref name="height"/> above its sill (then the other
    /// <see cref="Heights"/>), <paramref name="beside"/> past the door's edge (then <see cref="NearEdge"/>), straight in;
    /// the nearest hit and the way that wall faces (horizontal, towards the line), kept only within <see cref="WallBehind"/>..<see cref="WallInFront"/> of
    /// the door's plane, on a wall turned at most <see cref="MaxTurn"/> from the door's, and at least <see cref="ClearOfSign"/> from each point of
    /// <paramref name="keepClear"/> (horizontally). Null when no line meets such a wall.
    /// </summary>
    (Vector3 At, string Part, Vector2 Face)? OnWall(Doors.Door door, int side, float beside, float height, List<(Vector3 A, Vector3 B, Vector3 C, string Part)> walls,
        List<Vector3> keepClear)
    {
        var away = new Vector3(door.Away.X, 0, door.Away.Y);
        var along = new Vector3(-door.Away.Y, 0, door.Away.X);
        float minFacing = MathF.Cos(MaxTurn * MathF.PI / 180);
        foreach (float up in Heights)
            foreach (float past in new[] { beside, NearEdge })
            {
                var start = new Vector3(door.Centre.X, door.Sill + height + up, door.Centre.Z) + along * (side * (door.HalfWidth + past)) + away * 60;
                string where = $"side {side} past {past} height {height + up}";
                if (Cast(start, -away, 120, walls) is not { } hit) { Log?.Add($"{where}: no wall"); continue; }
                var at = start - away * hit.T;
                var face = hit.Face ?? door.Away;
                float o = Out(door, at);
                if (o < -WallBehind || o > WallInFront || Vector2.Dot(face, door.Away) < minFacing) { Log?.Add($"{where}: {o:0} out, facing {Vector2.Dot(face, door.Away):0.00}"); continue; }
                if (at.Y - ClothHalfHeight < Ground(at) + ClothAboveGround) { Log?.Add($"{where}: cloth {at.Y - ClothHalfHeight - Ground(at):0} above ground"); continue; }
                if (keepClear.Any(q => Vector2.Distance(new(q.X, q.Z), new(at.X, at.Z)) < ClearOfSign
                    && MathF.Min(at.Y + BannerUp, q.Y + SignUp) - MathF.Max(at.Y + BannerDown, q.Y + SignDown) > HeightTouch)) { Log?.Add($"{where}: under the sign"); continue; }
                string part = hit.Part;
                return (at, part, face);
            }
        return null;
    }

    /// <summary>
    /// How far the house's wall lies behind an object at <paramref name="at"/> facing <paramref name="yaw"/> (positive: behind its origin), by a line from
    /// 4 m in front of it straight back (the outside check; the base game's own: 10 behind to 10 in front). Null when no wall is behind it.
    /// </summary>
    public float? WallDistance(string house, Vector3 origin, Quaternion turn, Vector3 at, double yaw)
    {
        double r = yaw * Math.PI / 180;
        var face = new Vector3((float)Math.Cos(r), 0, (float)-Math.Sin(r));
        return Cast(at + face * 40, -face, 200, Walls(house, origin, turn)) is { } h ? h.T - 40 : null;
    }

    /// <summary>Whether any part the game lays out for <paramref name="record"/> has a collision file (an outside object must not: it could block a door).</summary>
    public static bool HasCollision(GameDatabase db, GameRecord record) =>
        WorldObjectLayout.Building(db, record, "collision", Vector3.Zero, Quaternion.Identity).Any(m => m.CollisionPath(false).Length > 0);

    /// <summary>A base-game building laid out at the origin, unturned: the box round its parts' meshes (model space; +X is where it faces). Null when no part has a mesh.</summary>
    public (Vector3 Min, Vector3 Max)? Bounds(string record)
    {
        if (vanilla.Db.Find(record) is not { } r) return null;
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var mesh in WorldObjectLayout.Building(vanilla.Db, r, "bounds", Vector3.Zero, Quaternion.Identity))
            if (vanilla.Footprints.PartBounds(mesh.MeshPath) is { } b)
                for (int c = 0; c < 8; c++)
                {
                    var p = Vector3.Transform(new Vector3((c & 1) == 0 ? b.Min.X : b.Max.X, (c & 2) == 0 ? b.Min.Y : b.Max.Y, (c & 4) == 0 ? b.Min.Z : b.Max.Z), mesh.Transform);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
        return min.X <= max.X ? (min, max) : null;
    }

    /// <summary>
    /// Dev view (inspect-outside --backs): for each base-game object with <paramref name="part"/> on this house shape, how far behind its origin the house's
    /// wall is, along the way it faces (a line from 4 m in front of it, straight back): where the base game puts a bracket's back against the wall.
    /// </summary>
    public IEnumerable<string> Backs(string house, double x, double z, double yaw, string part)
    {
        var origin = OriginOf(x, z);
        var turn = Fcs.Yaw(yaw);
        var walls = Walls(house, origin, turn);
        foreach (var s in VanillaSpots(house, origin, turn, part).DistinctBy(s => (MathF.Round(s.At.X), MathF.Round(s.At.Y), MathF.Round(s.At.Z))))
        {
            double r = s.Yaw * Math.PI / 180;
            var face = new Vector3((float)Math.Cos(r), 0, (float)-Math.Sin(r));
            var start = s.At + face * 40;
            yield return $"  {s.From} at ({s.At.X - x:0}, {s.At.Y - origin.Y:0}, {s.At.Z - z:0}): "
                + (Cast(start, -face, 200, walls) is { } h ? $"wall {h.T - 40:0.0} behind origin ({h.Part})" : "no wall behind");
        }
    }

    /// <summary>Dev view (inspect-outside --sweep): the nearest hit of a straight-in line every 4 units past the door's edge on each side, at the banner heights OnWall tries.</summary>
    public IEnumerable<string> Sweep(string house, double x, double z, double yaw)
    {
        var origin = OriginOf(x, z);
        var turn = Fcs.Yaw(yaw);
        var walls = Walls(house, origin, turn);
        foreach (var door in doors.At(house, origin, turn))
            foreach (int side in new[] { -1, 1 })
                for (int k = 0; k < 4; k++)
                    for (float past = 0; past <= 60; past += 4)
                    {
                        var away = new Vector3(door.Away.X, 0, door.Away.Y);
                        var along = new Vector3(-door.Away.Y, 0, door.Away.X);
                        var start = new Vector3(door.Centre.X, door.Sill + BannerHeight - 10 * k, door.Centre.Z) + along * (side * (door.HalfWidth + past)) + away * 60;
                        var hit = Cast(start, -away, 120, walls);
                        yield return $"door {door.Index} side {side,2} height {BannerHeight - 10 * k} past {past,2}: " + (hit is { } h
                            ? $"{Out(door, start - away * h.T),4:0} out  {(h.Face is { } f ? $"turned {MathF.Acos(Math.Clamp(Vector2.Dot(f, door.Away), -1, 1)) * 180 / MathF.PI,3:0}" : "level")}  {h.Part}" : "no hit");
                    }
    }

    /// <summary>The nearest of <paramref name="walls"/> along a line within <paramref name="reach"/>: distance, part, and the horizontal unit way the hit face
    /// looks back along the line (whatever the triangle's winding; null for a level face).</summary>
    static (float T, string Part, Vector2? Face)? Cast(Vector3 start, Vector3 dir, float reach, List<(Vector3 A, Vector3 B, Vector3 C, string Part)> walls)
    {
        float best = reach; string part = ""; Vector3 normal = default;
        foreach (var (a, b, c, p) in walls)
            if (Hit(start, dir, a, b, c) is { } t && t < best) (best, part, normal) = (t, p, Vector3.Cross(b - a, c - a));
        if (best >= reach) return null;
        var n = new Vector2(normal.X, normal.Z);
        if (n.LengthSquared() < 1e-6f * normal.LengthSquared() || n.LengthSquared() == 0) return (best, part, null);
        n = Vector2.Normalize(n);
        return (best, part, Vector2.Dot(n, new Vector2(dir.X, dir.Z)) > 0 ? -n : n);
    }

    /// <summary>Möller–Trumbore: the distance along the ray to the triangle, or null.</summary>
    static float? Hit(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a; var e2 = c - a; var p = Vector3.Cross(d, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-6f) return null;
        float inv = 1 / det; var s = o - a;
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0 || u > 1) return null;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(d, q) * inv;
        if (v < 0 || u + v > 1) return null;
        float t = Vector3.Dot(e2, q) * inv;
        return t > 0 ? t : null;
    }

    /// <summary>A sign with our sign's bracket in one of the house shape's base-game exterior layouts, nearest the main door (world pose); null when none.</summary>
    (Vector3 At, double Yaw, string From)? VanillaSignSpot(string house, Vector3 origin, Quaternion turn, Doors.Door door) =>
        VanillaSpots(house, origin, turn, SignSupport).Select(s => ((Vector3, double, string)?)s)
            .MinBy(s => Vector2.Distance(new(s!.Value.Item1.X, s.Value.Item1.Z), new(door.Centre.X, door.Centre.Z)));

    /// <summary>
    /// Every object whose record has the part <paramref name="part"/> (a bracket) in the house shape's base-game exterior layouts, as placed in the world:
    /// position, yaw, and the layout and record it came from.
    /// </summary>
    public List<(Vector3 At, double Yaw, string From)> VanillaSpots(string house, Vector3 origin, Quaternion turn, string part)
    {
        var spots = new List<(Vector3 At, double Yaw, string From)>();
        if (vanilla.Db.Find(house) is not { } shape) return spots;
        foreach (string name in vanilla.Layouts.Names(shape, exterior: true).Distinct(StringComparer.Ordinal))
            if (vanilla.Layouts.Find(shape, name, exterior: true) is { } layout)
                foreach (var i in layout.Instances.Values.Where(i => !i.IsCleared))
                    if (vanilla.Db.Find(i.Target) is { } r && r.GetReferences("parts").Any(p => p.TargetStringId == part))
                        spots.Add((origin + Vector3.Transform(i.Position, turn), Fcs.YawOf(Quaternion.Concatenate(i.Rotation, turn)), $"layout '{name}', {r.Name} {r.StringId}"));
        return spots;
    }
}
