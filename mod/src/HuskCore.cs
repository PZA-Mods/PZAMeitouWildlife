// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The dried husk of a dead Hiver and the patchy rust of a dead Skeleton, as pure maths (System.Numerics only).
//   Husk: the skin is drawn in towards the bone it hangs on (a group of vertices on one bone is a limb or a trunk segment, its axis the longest
//   direction of the group): most at the belly, waist, neck and limbs, little at the skull and chest shell, and less towards the ends of a group
//   (the joints), so the hard parts stand out. A ripple along the axis makes creases. Height, pose, skeleton, weights and UVs stay.
//   Rust: a copy of the body texture where rust gathers in patches, in the dark creases first, the more the later the step.
using System.Numerics;

namespace PZA.Wildlife.Meitou;

public static class HuskPreset
{
    /// <summary>How hard the skin is drawn in at husk shape 1, 2 and 3 (0 = as modelled, 1 = down to the bone).</summary>
    public static readonly float[] Strength = [0.60f, 0.88f, 1.0f];
    /// <summary>The most a vertex moves in, as a share of its distance from the bone line, at strength 1.</summary>
    public const float MaxPull = 0.90f;
    /// <summary>Height fraction (0 feet, 1 top of head) and how much of the pull is kept there: skull and chest stay, neck and belly sink.</summary>
    public static readonly (float H, float W)[] Region =
        [(0f, 0.8f), (0.30f, 0.85f), (0.48f, 1.0f), (0.60f, 1.0f), (0.70f, 0.70f), (0.78f, 0.55f), (0.82f, 1.0f), (0.88f, 0.9f), (0.92f, 0.15f), (1f, 0.10f)];
    public const float CreaseDepth = 0.22f, CreaseWaves = 7.5f;
}

public static class HuskCore
{
    /// <summary>Husk shape (1 to 3) of a decay step (0 to 4): none before step 2.</summary>
    public static int ShapeOf(int stage) => stage <= 1 ? 0 : Math.Min(stage - 1, 3);

    static float Region(float h)
    {
        var t = HuskPreset.Region;
        if (!float.IsFinite(h) || h <= t[0].H) return t[0].W;
        for (int i = 1; i < t.Length; i++)
            if (h <= t[i].H) return t[i - 1].W + (t[i].W - t[i - 1].W) * (h - t[i - 1].H) / (t[i].H - t[i - 1].H);
        return t[^1].W;
    }

    /// <summary>The positions of the husk at <paramref name="shape"/> (0 = unchanged, else 1 to 3); <paramref name="group"/> is each vertex's bone.</summary>
    public static Vector3[] Shape(IReadOnlyList<Vector3> pos, IReadOnlyList<int> group, int shape)
    {
        int n = pos.Count;
        var result = new Vector3[n];
        for (int i = 0; i < n; i++) result[i] = pos[i];
        if (shape <= 0 || n == 0 || group.Count != n) return result;
        float strength = HuskPreset.Strength[Math.Clamp(shape, 1, 3) - 1];
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var p in pos)
            if (float.IsFinite(p.Y)) { lo = Math.Min(lo, p.Y); hi = Math.Max(hi, p.Y); }
        float height = hi - lo;
        if (!(height > 1e-4f)) return result;

        var members = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            if (!Finite(pos[i])) continue;
            if (!members.TryGetValue(group[i], out var list)) members[group[i]] = list = [];
            list.Add(i);
        }
        foreach (var (bone, list) in members)
        {
            if (list.Count < 12) continue;
            var c = Vector3.Zero;
            foreach (int i in list) c += pos[i];
            c /= list.Count;
            var axis = Axis(pos, list, c);
            float tMin = float.MaxValue, tMax = float.MinValue;
            foreach (int i in list)
            {
                float t = Vector3.Dot(pos[i] - c, axis);
                tMin = Math.Min(tMin, t);
                tMax = Math.Max(tMax, t);
            }
            float len = tMax - tMin;
            if (!(len > 1e-4f)) continue;
            foreach (int i in list)
            {
                var d = pos[i] - c;
                float along = Vector3.Dot(d, axis);
                var radial = d - axis * along;
                float u = Math.Clamp((along - tMin) / len, 0f, 1f);
                float middle = MathF.Pow(Math.Max(0f, MathF.Sin(MathF.PI * u)), 0.6f);   // the joints at the ends keep their shape
                float h = (pos[i].Y - lo) / height;
                float w = Region(h) * (0.45f + 0.55f * middle);
                float crease = 1f - HuskPreset.CreaseDepth * strength * (0.5f + 0.5f * MathF.Sin(u * MathF.PI * 2f * HuskPreset.CreaseWaves + bone * 1.7f));
                float pull = Math.Clamp(strength * w * HuskPreset.MaxPull, 0f, 0.92f);
                result[i] = c + axis * along + radial * (1f - pull) * crease;
            }
        }
        return result;
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>The longest direction of the group (power iteration on its covariance); up when it is round.</summary>
    static Vector3 Axis(IReadOnlyList<Vector3> pos, List<int> list, Vector3 c)
    {
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (int i in list)
        {
            var d = pos[i] - c;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z; yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        var v = Vector3.UnitY;
        for (int k = 0; k < 24; k++)
        {
            var m = new Vector3(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z);
            float l = m.Length();
            if (!(l > 1e-12f) || !float.IsFinite(l)) return Vector3.UnitY;
            v = m / l;
        }
        return v;
    }

    /// <summary>Smooth normals from the triangles, welded by position (the mesh's UV seams share a position).</summary>
    public static Vector3[] Normals(IReadOnlyList<Vector3> pos, IReadOnlyList<int> tris)
    {
        var sum = new Dictionary<(int, int, int), Vector3>();
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 2000f), (int)MathF.Round(p.Y * 2000f), (int)MathF.Round(p.Z * 2000f));
        for (int k = 0; k + 2 < tris.Count; k += 3)
        {
            int a = tris[k], b = tris[k + 1], c = tris[k + 2];
            if ((uint)a >= (uint)pos.Count || (uint)b >= (uint)pos.Count || (uint)c >= (uint)pos.Count) continue;
            var f = Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]);
            if (!Finite(f)) continue;
            foreach (int i in new[] { a, b, c })
            {
                var key = Key(pos[i]);
                sum[key] = sum.GetValueOrDefault(key) + f;
            }
        }
        var normals = new Vector3[pos.Count];
        for (int i = 0; i < pos.Count; i++)
        {
            var s = sum.GetValueOrDefault(Key(pos[i]));
            float l = s.Length();
            normals[i] = l > 1e-12f && float.IsFinite(l) ? s / l : Vector3.UnitY;
        }
        return normals;
    }
}

public static class RustCore
{
    /// <summary>How much of the body texture is rusted at rust level 1 and 2 (the share of the surface with rust on it).</summary>
    public static readonly float[] Cover = [0.30f, 0.58f];
    public static readonly Vector3 Bright = new(0.56f, 0.28f, 0.10f), Dark = new(0.28f, 0.13f, 0.06f);

    public static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393) + (uint)(y * 668265263) + (uint)(seed * 2246822519u);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
        }
    }

    /// <summary>Value noise at (x, y) in cells, 0..1.</summary>
    public static float Noise(float x, float y, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        float a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
    }

    /// <summary>Rusts an RGBA image in place at <paramref name="level"/> 1 or 2 (0 leaves it); alpha is kept. Patches by noise, the dark crevices first.</summary>
    public static void Apply(byte[] rgba, int width, int height, int level)
    {
        if (level <= 0 || width <= 0 || height <= 0 || rgba.Length < width * height * 4) return;
        float cover = Cover[Math.Clamp(level, 1, 2) - 1];
        float cell = Math.Max(width, height) / 9f;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int o = (y * width + x) * 4;
            float r = rgba[o] / 255f, g = rgba[o + 1] / 255f, b = rgba[o + 2] / 255f;
            float lum = 0.30f * r + 0.59f * g + 0.11f * b;
            float n = 0.55f * Noise(x / cell, y / cell, 11) + 0.30f * Noise(x / (cell * 0.35f), y / (cell * 0.35f), 23) + 0.15f * Noise(x / (cell * 0.1f), y / (cell * 0.1f), 37);
            float crevice = 1f - Math.Clamp(lum * 2.2f, 0f, 1f);   // dark places collect rust first
            float score = n * 0.78f + crevice * 0.34f;
            float edge = 1f - cover;
            float a = Math.Clamp((score - edge * 0.78f) / 0.12f, 0f, 1f);
            if (a <= 0f) continue;
            float tone = Noise(x / (cell * 0.22f), y / (cell * 0.22f), 51);
            var rust = Vector3.Lerp(Dark, Bright, tone) * (0.55f + 0.7f * Math.Clamp(lum * 1.6f + 0.15f, 0f, 1f));   // the metal's own marks still show
            float k = a * 0.92f;
            rgba[o] = (byte)Math.Clamp((r + (rust.X - r) * k) * 255f + 0.5f, 0f, 255f);
            rgba[o + 1] = (byte)Math.Clamp((g + (rust.Y - g) * k) * 255f + 0.5f, 0f, 255f);
            rgba[o + 2] = (byte)Math.Clamp((b + (rust.Z - b) * k) * 255f + 0.5f, 0f, 255f);
        }
    }
}
