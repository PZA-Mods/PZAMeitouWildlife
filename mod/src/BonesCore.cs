// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Skeletons (prototype, idea by Cosmosyn on Discord, user 2026-12-05 "Yes, prototype it"): a corpse still lying in the loaded world turns to bare
// bones some game hours after death. Pure rules, no game types (System.Numerics only), so the fuzz harness and the check run them as they are:
//   - which bodies turn: the human and Shek bodies (human_male / human_female / bone_male / bone_female, all on the game's male or female skeleton);
//     Hive (an exoskeleton), Fishmen, Skeleton robots ("is robot") and animals keep their own body.
//   - when: the corpse's own clock (the game's time of death, kept in the save), from 1 to 11 game hours; the game itself takes away a corpse
//     lying free 12 game hours after death (BodySystem.CorpseHours, Verified in MeitouClient), so the bones cannot wait days.
//   - the bones body: the game's own scattered skeleton props (newland Human_Skeleton_Part01-07, texture BoneLoop_DIF_WHITE) laid along the bones
//     of the corpse's own skeleton at its bind pose, each vertex weighted to the nearest bone segment, so the bones lie in the ragdoll's pose.
//     The recipe (which prop, which points on it, which bones) is below; the props are read from the player's install each run, never shipped.
//   - the writer: a plain Ogre mesh file (MeshSerializer_v1.8) Meitou's own reader takes as a body mesh.
using System.Numerics;
using System.Text;

namespace PZA.Wildlife.Meitou;

/// <summary>Joined game: the tick at which this player first saw each corpse dead. The world's own time of death
/// (CharacterCold.DiedTick) is only on the server, so a corpse's age there counts from this.</summary>
public sealed class SeenDead
{
    /// <summary>Corpses remembered; past it the memory starts again (their clocks with it).</summary>
    public const int Max = 4096;
    readonly Dictionary<long, long> _first = [];

    public int Count => _first.Count;

    public void Reset() => _first.Clear();

    /// <summary>The tick <paramref name="key"/> was first seen dead (now, if this is the first time). Never later than <paramref name="tick"/>:
    /// a clock that went back starts the corpse again from there.</summary>
    public long First(long key, long tick)
    {
        if (_first.TryGetValue(key, out long at))
        {
            if (tick < at) _first[key] = at = tick;
            return at;
        }
        if (_first.Count >= Max) _first.Clear();
        _first[key] = tick;
        return tick;
    }
}

public static class BonesPreset
{
    /// <summary>Game hours from death to bones by default (flies come at 4, the game takes the corpse away at 12).</summary>
    public const float DefaultHours = 8;
    public const float MinHours = 1, MaxHours = 11;
    /// <summary>The game takes away a corpse lying free this many game hours after death.</summary>
    public const float CorpseHours = 12;
    /// <summary>Simulated seconds in a game hour (MeitouClient World.SecondsPerGameHour = 1200 / 11, Verified there; the corpse clock uses it).</summary>
    public const double SecondsPerGameHour = 1200.0 / 11;
    /// <summary>The recipe's version, in the cached file's name: a new recipe never reuses an old file.</summary>
    public const int Recipe = 1;
    /// <summary>The bone texture (the game's own, in the props' records) and the rig height the offsets below were measured on (Bip01 Head, male).</summary>
    public const string Texture = @".\data\newland\Assets\Textures\BoneLoop_DIF_WHITE.dds";
    public const float HeadHeight = 17.42f;
}

public enum BonesBody { None, Male, Female }

public static class BonesCore
{
    /// <summary>The bones body for a character's body mesh: human and Shek bodies only; robots and animals never.</summary>
    public static BonesBody Body(string? bodyMesh, bool robot, bool animal)
    {
        if (robot || animal || string.IsNullOrWhiteSpace(bodyMesh)) return BonesBody.None;
        string bare = Path.GetFileNameWithoutExtension(bodyMesh.Replace('\\', '/').Split('/')[^1]).ToLowerInvariant();
        return bare switch
        {
            "human_male" or "bone_male" => BonesBody.Male,
            "human_female" or "bone_female" => BonesBody.Female,
            _ => BonesBody.None,
        };
    }

    /// <summary>The setting held in its range (NaN and junk give the default).</summary>
    public static float ClampHours(float hours) =>
        float.IsFinite(hours) ? Math.Clamp(hours, BonesPreset.MinHours, BonesPreset.MaxHours) : BonesPreset.DefaultHours;

    /// <summary>Game hours since death; NaN when the character is not dead (no time of death) or the clock is bad.</summary>
    public static double AgeHours(long tick, long diedTick, double tickSeconds)
    {
        if (diedTick < 0 || !double.IsFinite(tickSeconds) || tickSeconds <= 0) return double.NaN;
        return Math.Max(0, tick - diedTick) * tickSeconds / BonesPreset.SecondsPerGameHour;
    }

    /// <summary>A corpse of this age is drawn as bones under this setting.</summary>
    public static bool Turned(double ageHours, float hours) => double.IsFinite(ageHours) && ageHours >= ClampHours(hours);

    /// <summary>The bones mesh file's name for a body (in the mod's cache folder).</summary>
    public static string FileName(BonesBody body) => body switch
    {
        BonesBody.Male => $"pza_bones_male_r{BonesPreset.Recipe}.mesh",
        BonesBody.Female => $"pza_bones_female_r{BonesPreset.Recipe}.mesh",
        _ => throw new ArgumentOutOfRangeException(nameof(body)),
    };
}

/// <summary>One prop mesh as read: corners, normals, texture coordinates and triangles (three indices each).</summary>
public sealed record BonesPart(Vector3[] P, Vector3[] N, Vector2[] Uv, int[] Tris);

/// <summary>The assembled bones body: one bone name per vertex (weight 1).</summary>
public sealed class BonesMeshData
{
    public readonly List<Vector3> P = [], N = [];
    public readonly List<Vector2> Uv = [];
    public readonly List<int> Tris = [];
    public readonly List<string> Bone = [];
    public int VertexCount => P.Count;
}

/// <summary>Lays the game's skeleton props along a skeleton's bind pose (the recipe measured by PZA on the male skeleton, 2026-12-05).</summary>
public static class BonesBuild
{
    /// <summary>The props the recipe uses (newland/Assets/Things).</summary>
    public static readonly string[] Parts = ["01", "02", "03", "04", "05", "06", "07"];
    public static string PartFile(string n) => $"Human_Skeleton_Part{n}.mesh";

    /// <summary>The bones the recipe places on; a skeleton without one of them gets no bones body.</summary>
    public static readonly string[] Needed =
    [
        "Bip01 Pelvis", "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2", "Bip01 Neck", "Bip01 Head",
        "Bip01 L UpperArm", "Bip01 L Forearm", "Bip01 L Hand", "Bip01 R UpperArm", "Bip01 R Forearm", "Bip01 R Hand",
        "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 L Toe0", "Bip01 L Toe0Nub",
        "Bip01 R Thigh", "Bip01 R Calf", "Bip01 R Foot", "Bip01 R Toe0", "Bip01 R Toe0Nub",
    ];

    /// <summary>Bones used when the skeleton has them (the female skeleton has no jaw: the jaw rides on the head).</summary>
    public static readonly string[] Optional = ["Bip01 Jaw"];

    static readonly Vector3 Up = Vector3.UnitY, Front = Vector3.UnitZ;

    /// <summary>The bones body, or null with a reason (a missing prop or bone, an empty prop).</summary>
    public static BonesMeshData? Build(Func<string, BonesPart?> part, IReadOnlyDictionary<string, Vector3> bind, out string why)
    {
        why = "";
        foreach (var b in Needed)
            if (!bind.TryGetValue(b, out var at) || !Finite(at)) { why = "the skeleton lacks " + b; return null; }
        var parts = new Dictionary<string, BonesPart>();
        foreach (var n in Parts)
        {
            var p = part(n);
            if (p is null || p.P.Length == 0 || p.Tris.Length < 3) { why = "no " + PartFile(n); return null; }
            if (p.N.Length != p.P.Length || p.Uv.Length != p.P.Length) { why = PartFile(n) + " has uneven vertex data"; return null; }
            parts[n] = p;
        }
        Vector3 B(string n) => bind[n];
        float k = B("Bip01 Head").Y / BonesPreset.HeadHeight;   // offsets were measured on the male rig
        if (!float.IsFinite(k) || k <= 0.1f || k > 10f) { why = "the skeleton's head is not above its feet"; return null; }
        var o = new BonesMeshData();
        float mid = (B("Bip01 L UpperArm").X + B("Bip01 R UpperArm").X) / 2;

        // Skull and jaw: upright and facing +z as the props stand, one scale.
        var skull = parts["01"];
        var (lo, hi) = Bounds(skull.P);
        var origin = new Vector3((lo.X + hi.X) / 2, lo.Y, (lo.Z + hi.Z) / 2);
        var head = B("Bip01 Head");
        var target = new Vector3(head.X, head.Y - 0.97f * k, head.Z + 0.35f * k);
        Rigid(o, skull, 1.85f * k, origin, target, "Bip01 Head");
        Rigid(o, parts["02"], 1.85f * k, origin, target, bind.TryGetValue("Bip01 Jaw", out var jaw) && Finite(jaw) ? "Bip01 Jaw" : "Bip01 Head");

        // Spine and ribs: the prop lies on its back (+y = its front).
        Chain(o, parts["03"], [new(-1.12f, 0.64f, 1.62f), new(0.95f, 0.49f, -1.72f)],
            [B("Bip01 Spine") + new Vector3(0, 0, -0.4f) * k, B("Bip01 Neck") + new Vector3(0, 0.3f, -0.4f) * k], null, Up, Front, 1.7f * k, null,
            ["Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2", "Bip01 Neck"],
            [B("Bip01 Spine"), B("Bip01 Spine1"), B("Bip01 Spine2"), B("Bip01 Neck"), B("Bip01 Head")]);

        // Pelvis: lies face up; its width along x.
        var pelvis = parts["06"];
        (lo, hi) = Bounds(pelvis.P);
        var cc = (lo + hi) / 2;
        Chain(o, pelvis, [cc - Vector3.UnitX, cc + Vector3.UnitX],
            [B("Bip01 Pelvis") + new Vector3(-1.4f, -0.4f, 0) * k, B("Bip01 Pelvis") + new Vector3(1.4f, -0.4f, 0) * k], ["Bip01 Pelvis"],
            Front, Up, 1.4f * k, null, null, null);

        foreach (bool right in new[] { false, true })
        {
            string s = right ? "R" : "L";
            Vector3 L(string n) => B("Bip01 L " + n);
            // Arm with hand: shoulder, elbow, wrist, finger tips on the prop.
            Chain(o, parts["04"], [new(-0.72f, 0.09f, 2.3f), new(-0.39f, 0.37f, 0.25f), new(0.22f, 0.14f, -1.1f), new(0.7f, -0.02f, -2.31f)],
                [L("UpperArm"), L("Forearm"), L("Hand"), L("Hand") + new Vector3(0, -1.9f, 0.2f) * k],
                [$"Bip01 {s} UpperArm", $"Bip01 {s} Forearm", $"Bip01 {s} Hand"], Up, Vector3.UnitX, 1.5f * k, right ? mid : null, null, null);
            // Leg (femur and shin): hip, knee, ankle on the prop.
            Chain(o, parts["05"], [new(0.25f, 0.25f, -1.81f), new(-0.30f, 0.17f, 0.17f), new(-0.1f, 0.22f, 1.84f)],
                [L("Thigh") + new Vector3(0, 0.2f, 0) * k, L("Calf"), L("Foot")], [$"Bip01 {s} Thigh", $"Bip01 {s} Calf"],
                Up, Front, 1.8f * k, right ? mid : null, null, null);
            // Foot: cut from the bent leg prop (07, everything past its ankle).
            var foot = Cut(parts["07"], p => p.X < -0.95f);
            Chain(o, foot, [new(-0.95f, 0.3f, 0.25f), new(-1.9f, 0.31f, 0.9f), new(-2.58f, 0.33f, 1.73f)],
                [L("Foot"), L("Toe0"), L("Toe0Nub") + new Vector3(0, 0, 0.4f) * k], [$"Bip01 {s} Foot", $"Bip01 {s} Toe0"],
                Up, Up, 1.4f * k, right ? mid : null, null, null);
        }
        if (o.VertexCount == 0 || o.Tris.Count < 3) { why = "nothing was placed"; return null; }
        return o;
    }

    /// <summary>A prop scaled and moved as it stands (skull, jaw).</summary>
    static void Rigid(BonesMeshData o, BonesPart part, float scale, Vector3 origin, Vector3 target, string bone)
    {
        int at = o.VertexCount;
        for (int i = 0; i < part.P.Length; i++)
            Add(o, target + (part.P[i] - origin) * scale, part.N[i], part.Uv[i], bone);
        AddTris(o, part, at, false);
        Squeeze(o, at);
    }

    /// <summary>
    /// A prop laid along a chain of target points: each vertex goes with its nearest stretch of the prop's own polyline (src) onto the matching
    /// stretch of the target (tgt), stretched along it and scaled by <paramref name="radial"/> across; its bone is that stretch's bone (names),
    /// or the nearest of <paramref name="segBones"/> along <paramref name="segPoints"/> when given. <paramref name="mirrorAt"/>: mirrored across
    /// x = that (the right side, made from the left side's targets).
    /// </summary>
    static void Chain(BonesMeshData o, BonesPart part, Vector3[] src, Vector3[] tgt, string[]? names, Vector3 srcFront, Vector3 tgtFront,
        float radial, float? mirrorAt, string[]? segBones, Vector3[]? segPoints)
    {
        int segs = src.Length - 1;
        var frames = new (Matrix4x4 S, Matrix4x4 T, float Along)[segs];
        for (int k = 0; k < segs; k++)
        {
            float lenS = Vector3.Distance(src[k], src[k + 1]);
            frames[k] = (Frame(src[k + 1] - src[k], srcFront), Frame(tgt[k + 1] - tgt[k], tgtFront), lenS > 1e-6f ? Vector3.Distance(tgt[k], tgt[k + 1]) / lenS : 1f);
        }
        int at = o.VertexCount;
        for (int i = 0; i < part.P.Length; i++)
        {
            var p = part.P[i];
            int seg = Nearest(src, p);
            var (s, t, along) = frames[seg];
            var d = p - src[seg];
            float a = Vector3.Dot(d, Row(s, 0)), b = Vector3.Dot(d, Row(s, 1)), c = Vector3.Dot(d, Row(s, 2));
            var q = tgt[seg] + Row(t, 0) * (a * along) + Row(t, 1) * (b * radial) + Row(t, 2) * (c * radial);
            var n = part.N[i];
            var nn = Unit(Row(t, 0) * (Vector3.Dot(n, Row(s, 0)) / along) + Row(t, 1) * (Vector3.Dot(n, Row(s, 1)) / radial)
                          + Row(t, 2) * (Vector3.Dot(n, Row(s, 2)) / radial), Vector3.UnitY);
            if (mirrorAt is { } m)
            {
                q.X = 2 * m - q.X;
                nn.X = -nn.X;
            }
            string bone = segBones is not null && segPoints is not null ? segBones[Nearest(segPoints, q)] : names![Math.Min(seg, names.Length - 1)];
            Add(o, q, nn, part.Uv[i], bone);
        }
        AddTris(o, part, at, mirrorAt is not null);
        Squeeze(o, at);
    }

    /// <summary>The prop's triangles whose three corners pass, with the unused vertices dropped.</summary>
    public static BonesPart Cut(BonesPart part, Func<Vector3, bool> keep)
    {
        var map = new Dictionary<int, int>();
        var p = new List<Vector3>();
        var n = new List<Vector3>();
        var uv = new List<Vector2>();
        var tris = new List<int>();
        for (int t = 0; t + 2 < part.Tris.Length; t += 3)
        {
            int a = part.Tris[t], b = part.Tris[t + 1], c = part.Tris[t + 2];
            if (!In(part, a) || !In(part, b) || !In(part, c) || !keep(part.P[a]) || !keep(part.P[b]) || !keep(part.P[c])) continue;
            foreach (int v in new[] { a, b, c })
            {
                if (!map.TryGetValue(v, out int to))
                {
                    map[v] = to = p.Count;
                    p.Add(part.P[v]);
                    n.Add(part.N[v]);
                    uv.Add(part.Uv[v]);
                }
                tris.Add(to);
            }
        }
        return new BonesPart([.. p], [.. n], [.. uv], [.. tris]);
    }

    static bool In(BonesPart part, int i) => i >= 0 && i < part.P.Length;

    static void Add(BonesMeshData o, Vector3 p, Vector3 n, Vector2 uv, string bone)
    {
        o.P.Add(p);
        o.N.Add(n);
        o.Uv.Add(uv);
        o.Bone.Add(bone);
    }

    static void AddTris(BonesMeshData o, BonesPart part, int at, bool flip)
    {
        for (int t = 0; t + 2 < part.Tris.Length; t += 3)
        {
            int a = part.Tris[t], b = part.Tris[t + 1], c = part.Tris[t + 2];
            if (!In(part, a) || !In(part, b) || !In(part, c)) continue;
            o.Tris.Add(at + a);
            o.Tris.Add(at + (flip ? c : b));
            o.Tris.Add(at + (flip ? b : c));
        }
    }

    /// <summary>
    /// The props' bone texture repeats along v (down to v -34); Meitou samples a body texture with a transparent border, so each prop's v is
    /// squeezed into 0.01..0.99 (the grain runs along the bone, so the stretch reads as grain). u is already inside 0..1.
    /// </summary>
    static void Squeeze(BonesMeshData o, int at)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int i = at; i < o.VertexCount; i++)
        {
            float v = o.Uv[i].Y;
            if (!float.IsFinite(v)) continue;
            lo = Math.Min(lo, v);
            hi = Math.Max(hi, v);
        }
        float span = hi > lo ? hi - lo : 1f;
        for (int i = at; i < o.VertexCount; i++)
        {
            var uv = o.Uv[i];
            float u = float.IsFinite(uv.X) ? uv.X - MathF.Floor(uv.X) : 0.5f;
            float v = float.IsFinite(uv.Y) && hi >= lo ? 0.01f + 0.98f * Math.Clamp((uv.Y - lo) / span, 0f, 1f) : 0.5f;
            o.Uv[i] = new Vector2(Math.Clamp(u, 0.01f, 0.99f), v);
        }
    }

    static int Nearest(Vector3[] chain, Vector3 p)
    {
        int best = 0;
        float bestD = float.MaxValue;
        for (int k = 0; k + 1 < chain.Length; k++)
        {
            var ab = chain[k + 1] - chain[k];
            float len2 = ab.LengthSquared();
            float t = len2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - chain[k], ab) / len2, 0f, 1f) : 0f;
            float d = Vector3.DistanceSquared(p, chain[k] + ab * t);
            if (d < bestD - 1e-9f) { bestD = d; best = k; }
        }
        return best;
    }

    /// <summary>Rows 0..2: along, front (orthogonalised), side.</summary>
    static Matrix4x4 Frame(Vector3 axis, Vector3 front)
    {
        var e1 = Unit(axis, Vector3.UnitY);
        var f = front - e1 * Vector3.Dot(front, e1);
        var e2 = Unit(f, MathF.Abs(e1.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ);
        if (MathF.Abs(Vector3.Dot(e2, e1)) > 0.5f) e2 = Unit(Vector3.Cross(e1, Vector3.UnitX), Vector3.UnitZ);
        var e3 = Vector3.Cross(e1, e2);
        return new Matrix4x4(e1.X, e1.Y, e1.Z, 0, e2.X, e2.Y, e2.Z, 0, e3.X, e3.Y, e3.Z, 0, 0, 0, 0, 1);
    }

    static Vector3 Row(Matrix4x4 m, int r) => r switch { 0 => new(m.M11, m.M12, m.M13), 1 => new(m.M21, m.M22, m.M23), _ => new(m.M31, m.M32, m.M33) };

    static Vector3 Unit(Vector3 v, Vector3 fallback)
    {
        float l = v.Length();
        return float.IsFinite(l) && l > 1e-9f ? v / l : fallback;
    }

    public static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    static (Vector3, Vector3) Bounds(Vector3[] p)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var v in p)
        {
            if (!Finite(v)) continue;
            lo = Vector3.Min(lo, v);
            hi = Vector3.Max(hi, v);
        }
        return lo.X <= hi.X ? (lo, hi) : (Vector3.Zero, Vector3.Zero);
    }

    /// <summary>
    /// World bind positions from a skeleton's bones (name, handle, parent handle, local position, local orientation): Ogre's own rule, a child at
    /// its parent's place plus the parent's turn of its local position. Cycles and unknown parents end the walk (the bone stays at its local place).
    /// </summary>
    public static Dictionary<string, Vector3> Bind(IReadOnlyList<(string Name, int Handle, int Parent, Vector3 Pos, Quaternion Rot)> bones)
    {
        var byHandle = new Dictionary<int, (string Name, int Handle, int Parent, Vector3 Pos, Quaternion Rot)>();
        foreach (var b in bones) byHandle[b.Handle] = b;
        var world = new Dictionary<int, (Vector3 P, Quaternion Q)>();
        (Vector3, Quaternion) World(int h, int depth)
        {
            if (world.TryGetValue(h, out var w)) return w;
            var b = byHandle[h];
            var q = Quaternion.Normalize(float.IsFinite(b.Rot.W) && b.Rot.LengthSquared() > 1e-12f ? b.Rot : Quaternion.Identity);
            (Vector3 P, Quaternion Q) r = (b.Pos, q);
            if (b.Parent >= 0 && b.Parent != h && depth < 256 && byHandle.ContainsKey(b.Parent))
            {
                var (pp, pq) = World(b.Parent, depth + 1);
                r = (pp + Vector3.Transform(b.Pos, pq), Quaternion.Normalize(pq * q));
            }
            world[h] = r;
            return r;
        }
        var result = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        foreach (var b in bones) result[b.Name] = World(b.Handle, 0).Item1;
        return result;
    }
}

/// <summary>Writes a skinned Ogre mesh (MeshSerializer_v1.8, one submesh, 32-bit indices) that Meitou's OgreMeshReader reads as a body.</summary>
public static class BonesMeshWriter
{
    const ushort Header = 0x1000, Mesh = 0x3000, SubMesh = 0x4000, SubMeshOperation = 0x4010, SubMeshBoneAssignment = 0x4100, Geometry = 0x5000,
        Declaration = 0x5100, Element = 0x5110, Buffer = 0x5200, BufferData = 0x5210, SkeletonLink = 0x6000, Bounds = 0x9000;
    const ushort Float2 = 1, Float3 = 2, Float4 = 3;
    const ushort SemPosition = 1, SemNormal = 4, SemUv = 7, SemBinormal = 8, SemTangent = 9;

    /// <summary>The file's bytes; <paramref name="boneIndex"/> gives each bone name's handle (a name it lacks: null, and the write refuses).</summary>
    public static byte[] Write(BonesMeshData m, string material, string skeleton, Func<string, int?> boneIndex)
    {
        if (m.VertexCount == 0 || m.Tris.Count % 3 != 0) throw new InvalidDataException("no vertices or a broken triangle list");
        foreach (int i in m.Tris)
            if (i < 0 || i >= m.VertexCount) throw new InvalidDataException("a triangle index past the vertices");
        var handles = new ushort[m.VertexCount];
        for (int i = 0; i < m.VertexCount; i++)
            handles[i] = boneIndex(m.Bone[i]) is int h && h >= 0 && h <= ushort.MaxValue ? (ushort)h : throw new InvalidDataException("no bone " + m.Bone[i]);
        var (tangents, binormals) = TangentFrame(m);

        var ms = new MemoryStream();
        var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write(Header);
        Str(w, "[MeshSerializer_v1.8]");
        Chunk(w, Mesh, () =>
        {
            w.Write(true);   // skeletally animated
            Chunk(w, SubMesh, () =>
            {
                Str(w, material);
                w.Write(false);   // own vertices
                w.Write((uint)m.Tris.Count);
                w.Write(true);    // 32-bit indices
                foreach (int i in m.Tris) w.Write((uint)i);
                Chunk(w, Geometry, () => WriteGeometry(w, m, tangents, binormals));
                Chunk(w, SubMeshOperation, () => w.Write((ushort)4));   // triangle list
                for (int i = 0; i < m.VertexCount; i++)
                    Chunk(w, SubMeshBoneAssignment, () =>
                    {
                        w.Write((uint)i);
                        w.Write(handles[i]);
                        w.Write(1f);
                    });
            });
            Chunk(w, SkeletonLink, () => Str(w, skeleton));
            Chunk(w, Bounds, () =>
            {
                var lo = new Vector3(float.MaxValue);
                var hi = new Vector3(float.MinValue);
                foreach (var p in m.P)
                {
                    lo = Vector3.Min(lo, p);
                    hi = Vector3.Max(hi, p);
                }
                V3(w, lo);
                V3(w, hi);
                w.Write(Math.Max(lo.Length(), hi.Length()));
            });
        });
        w.Flush();
        return ms.ToArray();
    }

    static void WriteGeometry(BinaryWriter w, BonesMeshData m, Vector4[] tangents, Vector3[] binormals)
    {
        w.Write((uint)m.VertexCount);
        Chunk(w, Declaration, () =>
        {
            Elem(w, 0, Float3, SemPosition, 0);
            Elem(w, 0, Float3, SemNormal, 12);
            Elem(w, 1, Float2, SemUv, 0);
            Elem(w, 1, Float3, SemBinormal, 8);
            Elem(w, 1, Float4, SemTangent, 20);
        });
        Chunk(w, Buffer, () =>
        {
            w.Write((ushort)0);
            w.Write((ushort)24);
            Chunk(w, BufferData, () =>
            {
                for (int i = 0; i < m.VertexCount; i++)
                {
                    V3(w, m.P[i]);
                    V3(w, m.N[i]);
                }
            });
        });
        Chunk(w, Buffer, () =>
        {
            w.Write((ushort)1);
            w.Write((ushort)36);
            Chunk(w, BufferData, () =>
            {
                for (int i = 0; i < m.VertexCount; i++)
                {
                    w.Write(m.Uv[i].X);
                    w.Write(m.Uv[i].Y);
                    V3(w, binormals[i]);
                    w.Write(tangents[i].X);
                    w.Write(tangents[i].Y);
                    w.Write(tangents[i].Z);
                    w.Write(tangents[i].W);
                }
            });
        });
    }

    /// <summary>Per-vertex tangent (w = handedness) and binormal from the triangles' texture directions; a degenerate one gets any frame.</summary>
    public static (Vector4[], Vector3[]) TangentFrame(BonesMeshData m)
    {
        var t = new Vector3[m.VertexCount];
        var b = new Vector3[m.VertexCount];
        for (int k = 0; k + 2 < m.Tris.Count; k += 3)
        {
            int i0 = m.Tris[k], i1 = m.Tris[k + 1], i2 = m.Tris[k + 2];
            var e1 = m.P[i1] - m.P[i0];
            var e2 = m.P[i2] - m.P[i0];
            var d1 = m.Uv[i1] - m.Uv[i0];
            var d2 = m.Uv[i2] - m.Uv[i0];
            float r = d1.X * d2.Y - d2.X * d1.Y;
            if (!float.IsFinite(r) || MathF.Abs(r) < 1e-12f) continue;
            var tt = (e1 * d2.Y - e2 * d1.Y) / r;
            var bb = (e2 * d1.X - e1 * d2.X) / r;
            if (!BonesBuild.Finite(tt) || !BonesBuild.Finite(bb)) continue;
            foreach (int i in new[] { i0, i1, i2 })
            {
                t[i] += tt;
                b[i] += bb;
            }
        }
        var tangents = new Vector4[m.VertexCount];
        var binormals = new Vector3[m.VertexCount];
        for (int i = 0; i < m.VertexCount; i++)
        {
            var n = m.N[i];
            var tan = t[i] - n * Vector3.Dot(n, t[i]);
            float l = tan.Length();
            tan = float.IsFinite(l) && l > 1e-9f ? tan / l : Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            if (!BonesBuild.Finite(tan)) tan = Vector3.UnitX;
            float hand = Vector3.Dot(Vector3.Cross(n, tan), b[i]) < 0 ? -1f : 1f;
            tangents[i] = new Vector4(tan, hand);
            var bn = Vector3.Cross(n, tan) * hand;
            binormals[i] = BonesBuild.Finite(bn) ? bn : Vector3.UnitZ;
        }
        return (tangents, binormals);
    }

    static void Elem(BinaryWriter w, ushort source, ushort type, ushort semantic, ushort offset) => Chunk(w, Element, () =>
    {
        w.Write(source);
        w.Write(type);
        w.Write(semantic);
        w.Write(offset);
        w.Write((ushort)0);
    });

    /// <summary>A chunk: id, then its length counting its own 6-byte header, then its body.</summary>
    static void Chunk(BinaryWriter w, ushort id, Action body)
    {
        w.Flush();
        var s = w.BaseStream;
        long start = s.Position;
        w.Write(id);
        w.Write(0u);
        body();
        w.Flush();
        long end = s.Position;
        s.Position = start + 2;
        w.Write((uint)(end - start));
        w.Flush();
        s.Position = end;
    }

    static void Str(BinaryWriter w, string s)
    {
        w.Write(Encoding.UTF8.GetBytes(s.Replace('\n', ' ')));
        w.Write((byte)'\n');
    }

    static void V3(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }
}
