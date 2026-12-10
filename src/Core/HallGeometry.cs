using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace GuildQuests.Core;

/// <summary>A piece's box in its own frame (world units, 10 = 1 m): x across, z deep, y height; its origin is wherever the model has it.</summary>
public readonly record struct Box2(float MinX, float MaxX, float MinZ, float MaxZ, float MinY, float MaxY)
{
    public float Width => MaxX - MinX;
    public float Depth => MaxZ - MinZ;
    public Vector2 Centre => new((MinX + MaxX) / 2, (MinZ + MaxZ) / 2);
}

/// <summary>
/// The geometry of decorating a guild hall (2026-11-07), pure: whether a piece fits a spot another piece held, which way it turns, how it moves so it
/// sits where that piece sat, whether two pieces collide, and a hall's signature (two halls with the same one would look the same).
/// </summary>
public static class HallGeometry
{
    /// <summary>A piece in a hall: where its origin is (house space), its yaw (degrees about +Y, as the editor writes it) and its box.</summary>
    public readonly record struct Placed(Vector3 At, double Yaw, Box2 Box);

    /// <summary>How a piece takes a spot: its yaw, and the shift of its origin from the spot's origin, in the spot's own frame (x, z).</summary>
    public readonly record struct Fitting(double Yaw, Vector2 Shift);

    /// <summary>
    /// How <paramref name="piece"/> takes the place of a piece with box <paramref name="spot"/> standing at <paramref name="spotYaw"/>: turned by a
    /// quarter turn or none so it lies along the spot's long side, no longer or deeper than the spot (plus <paramref name="slack"/>), and moved so it
    /// covers the same ground. A spot that stands against a wall (its origin at one face of its thin side) puts the piece's back on that face; a piece
    /// that has a back of its own must turn its back the same way (else it would face the wall). Null when it does not fit.
    /// </summary>
    public static Fitting? Fit(Box2 piece, Box2 spot, double spotYaw, float slack)
    {
        var spotBack = BackOf(spot);
        Fitting? best = null;
        int bestRank = int.MaxValue;
        for (int k = 0; k < 4; k++)
        {
            var r = Turned(piece, k * 90);
            if (r.Width > spot.Width + slack || r.Depth > spot.Depth + slack) continue;
            var pieceBack = BackOf(r);
            if (pieceBack is { } pb && spotBack is { } sb && Vector2.Dot(pb, sb) < 0.5f) continue;    // it would face the wall
            int rank = (pieceBack is not null && spotBack is not null ? 0 : 1) * 10 + k;
            if (rank >= bestRank) continue;
            float sx = Align(spot.MinX, spot.MaxX, r.MinX, r.MaxX, spotBack?.X ?? 0);
            float sz = Align(spot.MinZ, spot.MaxZ, r.MinZ, r.MaxZ, spotBack?.Y ?? 0);
            best = new Fitting((spotYaw + k * 90) % 360, new Vector2(sx, sz));
            bestRank = rank;
        }
        return best;
    }

    /// <summary>The shift along one axis: back face on back face when the spot's back is on this axis (-1: its min side, +1: its max side), else centred.</summary>
    static float Align(float spotMin, float spotMax, float min, float max, float back) =>
        back < -0.5f ? spotMin - min : back > 0.5f ? spotMax - max : (spotMin + spotMax) / 2 - (min + max) / 2;

    /// <summary>
    /// The way a box's back faces, as a unit vector in its frame (x, z), or null when it has none: its thin side, when its origin sits at one face of it
    /// (the box's middle is more than 15 % of its thickness away from the origin; a centred box has no back).
    /// </summary>
    public static Vector2? BackOf(Box2 b)
    {
        bool thinZ = b.Depth <= b.Width;
        float thick = thinZ ? b.Depth : b.Width, middle = thinZ ? b.Centre.Y : b.Centre.X;
        if (thick <= 0 || Math.Abs(middle) <= 0.15f * thick) return null;
        float sign = -Math.Sign(middle);
        return thinZ ? new Vector2(0, sign) : new Vector2(sign, 0);
    }

    /// <summary>The box of <paramref name="b"/> turned by <paramref name="degrees"/> about +Y (quarter turns only), as the box of its corners.</summary>
    static Box2 Turned(Box2 b, double degrees)
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(degrees * Math.PI / 180));
        var corners = new[] { new Vector3(b.MinX, 0, b.MinZ), new Vector3(b.MaxX, 0, b.MinZ), new Vector3(b.MinX, 0, b.MaxZ), new Vector3(b.MaxX, 0, b.MaxZ) }
            .Select(c => Vector3.Transform(c, q)).ToList();
        static float R(float v) => MathF.Round(v, 3);
        return new Box2(R(corners.Min(c => c.X)), R(corners.Max(c => c.X)), R(corners.Min(c => c.Z)), R(corners.Max(c => c.Z)), b.MinY, b.MaxY);
    }

    /// <summary>The four corners of a placed piece's box on the floor (house space x, z), grown by <paramref name="grow"/> on every side.</summary>
    public static Vector2[] Corners(Placed p, float grow = 0)
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(p.Yaw * Math.PI / 180));
        var b = p.Box;
        return [.. new[] { (b.MinX - grow, b.MinZ - grow), (b.MaxX + grow, b.MinZ - grow), (b.MaxX + grow, b.MaxZ + grow), (b.MinX - grow, b.MaxZ + grow) }
            .Select(c => Vector3.Transform(new Vector3(c.Item1, 0, c.Item2), q) + p.At).Select(v => new Vector2(v.X, v.Z))];
    }

    /// <summary>Whether two pieces collide: their heights overlap and their floor boxes come closer than <paramref name="gap"/>.</summary>
    public static bool Overlap(Placed a, Placed b, float gap)
    {
        float a0 = a.At.Y + a.Box.MinY, a1 = a.At.Y + a.Box.MaxY, b0 = b.At.Y + b.Box.MinY, b1 = b.At.Y + b.Box.MaxY;
        if (a1 <= b0 || b1 <= a0) return false;
        return Convex(Corners(a, gap), Corners(b));
    }

    /// <summary>Two convex polygons overlap (separating axis test).</summary>
    public static bool Convex(Vector2[] a, Vector2[] b)
    {
        foreach (var poly in new[] { a, b })
            for (int i = 0; i < poly.Length; i++)
            {
                var e = poly[(i + 1) % poly.Length] - poly[i];
                var axis = new Vector2(-e.Y, e.X);
                if (axis.LengthSquared() < 1e-6f) continue;
                (float, float) Project(Vector2[] p) { float lo = float.MaxValue, hi = float.MinValue; foreach (var v in p) { float d = Vector2.Dot(v, axis); lo = Math.Min(lo, d); hi = Math.Max(hi, d); } return (lo, hi); }
                var (amin, amax) = Project(a);
                var (bmin, bmax) = Project(b);
                if (amax <= bmin || bmax <= amin) return false;
            }
        return true;
    }

    /// <summary>
    /// A hall's signature: its pieces' records and positions (to 2 units), in any order. Two halls with the same signature look the same; the check
    /// requires 20 different ones.
    /// </summary>
    public static string Signature(IEnumerable<(string Record, Vector3 At)> pieces)
    {
        static long R(float v) => (long)MathF.Round(v / 2);
        var lines = pieces.Select(p => $"{p.Record}@{R(p.At.X)},{R(p.At.Y)},{R(p.At.Z)}").Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))))[..16];
    }
}
