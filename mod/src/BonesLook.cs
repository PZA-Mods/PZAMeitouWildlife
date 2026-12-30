// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Skeletons, the game link (rules in BonesCore.cs). One optional patch, a postfix on the game's HiddenHatLooks.WorldLook(CharacterSnapshot, out
// CharacterAppearance?): the look each character is drawn with in the world (host thread, every draw list; MeitouClient 0.20.1 and later). For a
// corpse whose time of death (CharacterCold.DiedTick, kept in the save) is the setting's hours ago, the look becomes a copy of its own with the
// bones body: the body mesh is the bones file in the mod's cache folder (made once a run from the install's props, on a worker thread), the
// texture the props' bone texture, no head, hair or beard; worn gear stays drawn on the bones (user 2026-12-05), carried lights off. Drawing only: the corpse, its inventory (still lootable) and
// its ragdoll are the game's as before; switching the setting off draws the flesh again.
// In a joined game (Joined.cs) there is no time of death here: the age counts from the tick this player first saw the corpse dead (SeenDead).
// Remains (RemainsCore.cs): a second optional patch, a postfix on GameHost.FillDrawList (the frame's character list, render thread). Each frame it
// keeps a copy of the draw-list entry (with a copy of its ragdoll pose) of every corpse drawn as bones; when the game removes such a body by its
// 12-hour rule the last entry is added to the list again for RemainsHours more game hours, so the bones stay where the body lay. Drawing only.
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using Meitou.Data.World;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Host;
using Meitou.Simulation;

namespace PZA.Wildlife.Meitou;

public static class BonesLook
{
    /// <summary>The mod's folder (the cache folder goes under it).</summary>
    public static string Folder = "";
    public static volatile bool On;
    public static volatile float Hours = BonesPreset.DefaultHours;

    static MethodInfo? s_worldLook;
    static FieldInfo? s_host, s_session, s_assets;
    static readonly ConcurrentDictionary<BonesBody, Task<string?>> s_builds = new();
    static readonly ConditionalWeakTable<CharacterAppearance, CharacterAppearance> s_looks = new();
    static readonly HashSet<long> s_logged = [];
    public static volatile float RemainsHours = RemainsPreset.DefaultHours;
    static MethodInfo? s_fillDrawList;
    static readonly ConditionalWeakTable<CharacterAppearance, BoneInfo> s_info = new();
    static readonly RemainsBook<Remain> s_book = new();
    static readonly HashSet<long> s_seenNow = [];
    static readonly HashSet<CharacterId> s_present = [];
    public static int RemainsCount => s_book.RemainsCount;
    static object? s_bookWorld;
    sealed class BoneInfo { public CharacterId Id; public double Age; }
    sealed record Remain(CharacterInstance Inst, CharacterId Id, Vector3 At);

    /// <summary>The members the patch needs; null when all are there, else what is missing.</summary>
    public static string? Resolve()
    {
        var hats = typeof(global::Meitou.Game.Effects.BirdFlocks).Assembly.GetType("Meitou.Game.Host.HiddenHatLooks");
        if (hats is null) return "type HiddenHatLooks";
        s_worldLook = AccessTools.Method(hats, "WorldLook");
        if (s_worldLook is null || s_worldLook.ReturnType != typeof(CharacterAppearance)) return "HiddenHatLooks.WorldLook";
        s_host = AccessTools.GetDeclaredFields(hats).FirstOrDefault(f => f.FieldType.FullName == "Meitou.Game.GameHost");
        if (s_host is null) return "HiddenHatLooks' GameHost field";
        s_session = AccessTools.Field(s_host.FieldType, "Session");
        // a WorldSession field to Meitou 0.27.1-nightly.20261211.2, a ClientSession field (WorldSession's base) after; read `is WorldSession`
        if (s_session is null || !s_session.FieldType.IsAssignableFrom(typeof(WorldSession))) return "field GameHost.Session";
        s_assets = AccessTools.Field(s_host.FieldType, "Assets");
        if (s_assets is null || s_assets.FieldType != typeof(AssetLocator)) return "field GameHost.Assets";
        return null;
    }

    /// <summary>Patches WorldLook on its own: a miss leaves everything else working, skeletons off.</summary>
    public static string Apply(Harmony h)
    {
        string? missing;
        try { missing = Resolve(); }
        catch (Exception e) { missing = e.GetType().Name + ": " + e.Message; }
        if (missing is not null) return "skeletons OFF: the game lacks " + missing;
        try
        {
            h.Patch(s_worldLook!, postfix: new HarmonyMethod(AccessTools.Method(typeof(BonesLook), nameof(WorldLookPostfix))));
            string line = $"patched HiddenHatLooks.WorldLook (skeletons: {(On ? "ON" : "off")}, bones {BonesCore.ClampHours(Hours):0} game hours after death)";
            return line + "; " + ApplyRemains(h);
        }
        catch (Exception e)
        {
            h.Unpatch(s_worldLook!, HarmonyPatchType.All, h.Id);
            return "skeletons OFF: patching failed (" + e.GetType().Name + ": " + e.Message + ")";
        }
    }

    /// <summary>The remains patch on its own: a miss leaves the bones going with the body.</summary>
    static string ApplyRemains(Harmony h)
    {
        try
        {
            // GameHost's own up to Meitou 0.26.3-nightly.20261205; the nightly .2 moved it to the CharacterFeed in host.Characters (found by shape)
            s_fillDrawList = HostShape.Find(s_host!.FieldType, "FillDrawList", [typeof(CharacterDrawList)], out _);
            if (s_fillDrawList is null) return "remains OFF: the game lacks GameHost.FillDrawList(CharacterDrawList) (or the character feed's)";
            h.Patch(s_fillDrawList, postfix: new HarmonyMethod(AccessTools.Method(typeof(BonesLook), nameof(ListPostfix))));
            return $"patched GameHost.FillDrawList (bones stay {RemainsRules.ClampHours(RemainsHours):0} game hours after the body is gone)";
        }
        catch (Exception e)
        {
            if (s_fillDrawList is not null) h.Unpatch(s_fillDrawList, HarmonyPatchType.All, h.Id);
            s_fillDrawList = null;
            return "remains OFF: patching failed (" + e.GetType().Name + ": " + e.Message + ")";
        }
    }

    static void WorldLookPostfix(object __instance, object[] __args, ref CharacterAppearance __result)
    {
        if (!On && !DecayLook.On) return;
        try
        {
            if (__args.Length == 0 || __args[0] is not CharacterSnapshot c || c.Body is not { Dead: true } || __result is not { } look) return;
            bool robot = look.Race?.GetBool("is robot") ?? false;
            var body = On ? BonesCore.Body(look.BodyMesh, robot, look.Animal is not null) : BonesBody.None;
            var kind = DecayLook.On ? DecayCore.Kind(look.BodyMesh, robot, look.Animal is not null) : DecayKind.None;
            if (body == BonesBody.None && kind == DecayKind.None) return;
            var host = s_host!.GetValue(__instance);
            if (host is null) return;
            var raw = s_session!.GetValue(host);
            double age;
            if (raw is WorldSession session)
            {
                if (session.World is not { } world || world.Characters.Cold(c.Id.Slot) is not { } cold) return;
                age = BonesCore.AgeHours(world.Tick, cold.DiedTick, world.TickSeconds);
            }
            else
            {
                if (JoinedGame.View(raw) is not { } view) return;
                age = BonesCore.AgeHours(view.Snapshot.Tick, FirstSeen(view, c.Id), view.TickSeconds);
            }
            if (kind != DecayKind.None)
            {
                __result = DecayLook.Look(c.Id, look, kind, age, (AssetLocator)s_assets!.GetValue(host)!);   // Hive and robot bodies dry or rust; they never turn to bones
                return;
            }
            if (!BonesCore.Turned(age, Hours)) return;
            if (Path(body, (AssetLocator)s_assets!.GetValue(host)!) is not { } path) return;
            var bones = Bones(look, path);
            __result = bones;
            var info = s_info.GetValue(bones, _ => new BoneInfo());
            info.Id = c.Id;
            info.Age = age;
            Counters.Add("bones.drawn");
            Note(c, body, age);
        }
        catch (Exception e) { Log.Exception("bones.look", e); }
    }

    static long Key(CharacterId id) => ((long)id.Slot << 32) ^ id.Generation;

    static readonly SeenDead s_seenDead = new();
    static object? s_seenKey;

    static long FirstSeen(SessionView view, CharacterId id)
    {
        lock (s_seenDead)
        {
            if (!Equals(s_seenKey, view.Key))
            {
                s_seenKey = view.Key;
                s_seenDead.Reset();
            }
            return s_seenDead.First(Key(id), view.Snapshot.Tick);
        }
    }

    /// <summary>Joined game: every dead character in the player's view starts its clock, drawn yet or not.</summary>
    public static void SeeDead(SessionView view)
    {
        if (!On && !DecayLook.On) return;
        foreach (var c in view.Snapshot.Characters)
            if (c.Body is { Dead: true }) FirstSeen(view, c.Id);
    }

    /// <summary>Logs each corpse's turn once (a rule that never logs is a failed test).</summary>
    static void Note(CharacterSnapshot c, BonesBody body, double age)
    {
        long key = Key(c.Id);
        lock (s_logged)
        {
            if (s_logged.Count > 4096) s_logged.Clear();
            if (!s_logged.Add(key)) return;
        }
        Counters.Add("bones.turned");
        Log.Line($"skeletons: corpse {c.Id.Slot} drawn as {body.ToString().ToLowerInvariant()} bones, {age:0.0} game hours after death");
    }

    #region Remains

    /// <summary>The frame's list is made: watch the corpses drawn as bones, and draw the remains of those the game has removed.</summary>
    static void ListPostfix(object __instance, CharacterDrawList list)
    {
        try
        {
            var host = HostShape.HostOf(__instance, s_host!.FieldType);   // the GameHost, or the character feed that holds it
            if (host is null) return;
            var raw = s_session!.GetValue(host);
            World? world = null;
            SessionView? view = null;
            if (raw is WorldSession session) world = session.World;
            else view = JoinedGame.View(raw);
            object? worldKey = (object?)world ?? view?.Key;
            if (worldKey is null) return;
            if (!Equals(s_bookWorld, worldKey))
            {
                s_bookWorld = worldKey;
                s_book.Reset();
                lock (s_logged) s_logged.Clear();
                lock (s_loggedRemains) s_loggedRemains.Clear();
            }
            float hours = RemainsRules.ClampHours(RemainsHours);
            if (!On || hours <= 0)
            {
                s_book.Reset();
                return;
            }
            s_seenNow.Clear();
            var items = list.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var inst = items[i];
                if (!s_info.TryGetValue(inst.Appearance, out var info)) continue;
                s_seenNow.Add(inst.Key);
                s_book.Seen(inst.Key, new Remain(Frozen(inst), info.Id, inst.Position), info.Age);
            }
            if (world is not null)
                s_book.Step(world.Tick, world.TickSeconds, hours, s_seenNow,
                    (_, r) => !world.Characters.IsAlive(r.Id),
                    (_, r) => world.LoadedZones is not { } zones || zones.Contains(WorldLayout.ZoneOf(r.At.X, r.At.Z)));
            else
            {
                // a joined game: gone = out of this player's view; which areas the server has loaded isn't known here, so the hours end them
                s_present.Clear();
                if (s_book.TrackedCount > 0)
                    foreach (var c in view!.Snapshot.Characters) s_present.Add(c.Id);
                s_book.Step(view!.Snapshot.Tick, view.TickSeconds, hours, s_seenNow, (_, r) => !s_present.Contains(r.Id), (_, _) => true);
            }
            foreach (var (key, remain) in s_book.Active())
            {
                if (s_seenNow.Contains(key)) continue;
                items.Add(remain.Inst);
                Counters.Add("bones.remains.drawn");
                NoteRemains(key, remain, hours);
            }
        }
        catch (Exception e) { Log.Exception("bones.remains", e); }
    }

    /// <summary>The entry as it stands, with its own copy of the ragdoll pose (the game reuses the pose's buffers for the next body in the slot).</summary>
    static CharacterInstance Frozen(in CharacterInstance inst)
    {
        BonePose? copy = null;
        if (inst.Bones is { } b)
        {
            copy = new BonePose(b.Set.Length) { Weight = b.Weight };
            Array.Copy(b.Set, copy.Set, b.Set.Length);
            Array.Copy(b.Rotation, copy.Rotation, b.Rotation.Length);
            Array.Copy(b.Position, copy.Position, b.Position.Length);
        }
        return inst with { Bones = copy, BlendFrom = null };
    }

    static readonly HashSet<long> s_loggedRemains = [];

    static void NoteRemains(long key, Remain r, float hours)
    {
        lock (s_loggedRemains)
        {
            if (s_loggedRemains.Count > 4096) s_loggedRemains.Clear();
            if (!s_loggedRemains.Add(key)) return;
        }
        Counters.Add("bones.remains");
        Log.Line($"skeletons: the body of corpse {r.Id.Slot} is gone (the game's 12-hour rule); its bones stay {hours:0} more game hours");
    }

    #endregion

    #region The bones mesh file

    /// <summary>The bones file for a body, or null while it is being made (or could not be).</summary>
    static string? Path(BonesBody body, AssetLocator assets)
    {
        var task = s_builds.GetOrAdd(body, b => Task.Run(() => Make(b, assets)));
        return task.IsCompletedSuccessfully ? task.Result : null;
    }

    static string? Make(BonesBody body, AssetLocator assets)
    {
        try
        {
            string skeletonName = body == BonesBody.Female ? "female_skeleton.skeleton" : "male_skeleton.skeleton";
            var data = Build(skeletonName, n => assets.FindMesh(BonesBuild.PartFile(n)), assets.Find(skeletonName), out var handles, out string why);
            if (data is null)
            {
                Log.Line($"skeletons: no {body.ToString().ToLowerInvariant()} bones body ({why}); those corpses keep their flesh");
                return null;
            }
            string dir = System.IO.Path.Combine(Folder, "cache");
            Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, BonesCore.FileName(body));
            var bytes = BonesMeshWriter.Write(data, "pza_bones", skeletonName, n => handles.TryGetValue(n, out int h) ? h : null);
            OgreMeshReader.Read(bytes);   // Meitou's own reader must take it before the game is handed it
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
            Log.Line($"skeletons: {body.ToString().ToLowerInvariant()} bones body made ({data.VertexCount} vertices, {data.Tris.Count / 3} triangles, "
                     + $"{handles.Count} bones of {skeletonName}) in {path}");
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception e)
        {
            Log.Exception("bones.make", e);
            return null;
        }
    }

    /// <summary>The bones body from the install's props and a skeleton file (public for the offline check).</summary>
    public static BonesMeshData? Build(string skeletonName, Func<string, string?> partPath, string? skeletonPath,
        out Dictionary<string, int> handles, out string why)
    {
        handles = [];
        if (skeletonPath is null) { why = "no " + skeletonName; return null; }
        var skeleton = OgreSkeletonReader.ReadFile(skeletonPath);
        var bones = skeleton.Bones.Select(b => (b.Name, (int)b.Handle, b.Parent is ushort p ? (int)p : -1, b.Position, b.Orientation)).ToList();
        foreach (var b in skeleton.Bones) handles[b.Name] = b.Handle;
        var bind = BonesBuild.Bind(bones);
        return BonesBuild.Build(n => partPath(n) is { } path ? ReadPart(path) : null, bind, out why);
    }

    static BonesPart? ReadPart(string path)
    {
        var mesh = OgreMeshReader.ReadFile(path);
        var p = new List<Vector3>();
        var n = new List<Vector3>();
        var uv = new List<Vector2>();
        var tris = new List<int>();
        foreach (var sub in mesh.SubMeshes)
        {
            var data = sub.UseSharedVertices ? mesh.SharedVertexData : sub.VertexData;
            if (data?.ReadPositions() is not { } pos) continue;
            int at = p.Count;
            var normals = data.Find(OgreVertexSemantic.Normal) is { } ne ? data.ReadFloats(ne) : null;
            var tex = data.Find(OgreVertexSemantic.TextureCoordinates) is { } te ? data.ReadFloats(te) : null;
            int nc = normals is null ? 0 : normals.Length / Math.Max(1, pos.Length), tc = tex is null ? 0 : tex.Length / Math.Max(1, pos.Length);
            for (int i = 0; i < pos.Length; i++)
            {
                p.Add(pos[i]);
                n.Add(nc >= 3 ? new Vector3(normals![i * nc], normals[i * nc + 1], normals[i * nc + 2]) : Vector3.UnitY);
                uv.Add(tc >= 2 ? new Vector2(tex![i * tc], tex[i * tc + 1]) : new Vector2(0.5f));
            }
            if (sub.Operation != OgreOperationType.TriangleList) continue;
            foreach (uint i in sub.Indices.Indices) tris.Add(at + (int)i);
        }
        return p.Count == 0 ? null : new BonesPart([.. p], [.. n], [.. uv], [.. tris]);
    }

    #endregion

    #region The bones look

    /// <summary>The bones copy of a look, made once per look (the renderer builds each look once).</summary>
    static CharacterAppearance Bones(CharacterAppearance look, string path)
    {
        lock (s_looks)
        {
            if (s_looks.TryGetValue(look, out var bones)) return bones;
            bones = Copy(look, path);
            s_looks.Add(look, bones);
            return bones;
        }
    }

    /// <summary>A shallow copy of a look, to change one member of (public for the decay).</summary>
    public static CharacterAppearance CloneLook(CharacterAppearance look) => (CharacterAppearance)s_clone.Invoke(look, null)!;

    public static void SetMember(object o, string name, object? value) => Set(o, name, value);

    static readonly MethodInfo s_clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>The look with the bones body: the same race, sex and record, the bones mesh and texture, worn gear kept (not hair or beards), no head or carried lights.</summary>
    public static CharacterAppearance Copy(CharacterAppearance look, string path)
    {
        var copy = (CharacterAppearance)s_clone.Invoke(look, null)!;
        Set(copy, nameof(CharacterAppearance.BodyMesh), path);
        Set(copy, nameof(CharacterAppearance.BodyTexture), BonesPreset.Texture);
        foreach (var name in new[] { "BodyNormal", "BodyNormalStrong", "BodyNormalSkinny", "BodyMask", "PartMap", "Head", "Hair", "Beard", "Shape" })
            Set(copy, name, null);
        Set(copy, "SkinToneParameter", Vector3.Zero);
        EmptyList(copy, "Tints");   // IReadOnlyList<LookTint> on newer games, absent on 0.20.1
        foreach (var name in new[] { "HiddenLimbs", "HiddenParts" }) Set(copy, name, 0);
        foreach (var name in new[] { "Headless", "HeadOnly", "HideHat" }) Set(copy, name, false);
        // The lists and tables are the original's after the clone: each gets its own (empty, or a copy where the renderer may read it).
        // Worn gear stays drawn on the bones, hanging in the corpse's pose; hair and beards (attachments) would float above the skull.
        Set(copy, "Parts", new List<CharacterPart>(look.Parts.Where(p => p.Record.Type != global::Meitou.Data.Fcs.FcsRecordType.Attachment)));
        Set(copy, "BodyLayers", new List<BodyLayer>());
        Set(copy, "Lights", new List<CarriedLight>());
        Set(copy, "PoseWeights", new Dictionary<string, float>(StringComparer.Ordinal));
        Set(copy, "Notes", new List<string>(look.Notes) { "PZA's Wildlife: bones" });
        Set(copy, "AttachmentPoints", new Dictionary<string, AttachmentPoint>(look.AttachmentPoints, StringComparer.Ordinal));
        return copy;
    }

    /// <summary>An empty array for a read-only list field (its element type from the field), when this game has it.</summary>
    static void EmptyList(object o, string name)
    {
        var field = o.GetType().GetField($"<{name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.FieldType is { IsGenericType: true } t && t.GetGenericArguments() is [var element])
        {
            var empty = Array.CreateInstance(element, 0);
            if (t.IsInstanceOfType(empty)) field.SetValue(o, empty);
        }
    }

    /// <summary>Sets a property's backing field (or the property) when this game has it; a member it lacks is left as cloned.</summary>
    static void Set(object o, string name, object? value)
    {
        var type = o.GetType();
        var field = type.GetField($"<{name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (field is not null)
        {
            if (value is null ? !field.FieldType.IsValueType || Nullable.GetUnderlyingType(field.FieldType) is not null : field.FieldType.IsInstanceOfType(value))
                field.SetValue(o, value);
            return;
        }
        var prop = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop?.SetMethod is { } set && (value is null || prop.PropertyType.IsInstanceOfType(value))) set.Invoke(o, [value]);
    }

    #endregion
}
