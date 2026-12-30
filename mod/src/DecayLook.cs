// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The game link of DecayCore. BonesLook's WorldLook postfix calls Look for every drawn corpse with a Hive or robot body: it keeps the step of
// each (by character, for the tint) and returns the look to draw (the husk mesh or the rusted texture, once made; the game's own until then).
// A frame callback renews each tint (ModContext.Tint lasts 30 s of game time). Nothing is saved; a joined player counts from their own clock.
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.Wildlife.Meitou;

public static class DecayLook
{
    public static volatile bool On;
    public static ModContext? Context;

    sealed class Entry { public DecayKind Kind; public int Stage; public bool Flat; public long Seen; }

    static readonly ConcurrentDictionary<CharacterId, Entry> s_entries = new();
    static readonly Dictionary<CharacterId, (int Stage, bool Flat, long Tick)> s_sent = [];
    static readonly ConcurrentDictionary<(string, int, DecayKind), Task<string?>> s_files = new();
    static readonly ConditionalWeakTable<CharacterAppearance, ConcurrentDictionary<(int, DecayKind), CharacterAppearance>> s_looks = new();
    const long RenewTicks = 300, StaleMs = 5000;

    /// <summary>A corpse of this kind was drawn this frame, this many game hours dead: its step is kept, the look to draw returned.</summary>
    public static CharacterAppearance Look(CharacterId id, CharacterAppearance look, DecayKind kind, double ageHours, AssetLocator assets)
    {
        int stage = DecayCore.Stage(ageHours);
        var e = s_entries.GetOrAdd(id, _ => new Entry());
        e.Kind = kind;
        e.Seen = Environment.TickCount64;
        var (_, _, level) = DecayCore.Look(kind, stage);
        var drawn = level > 0 ? Swapped(look, kind, level, assets) : look;
        e.Flat = kind == DecayKind.Robot && level > 0 && ReferenceEquals(drawn, look);   // a rust texture that can not be made: the colour blend does it all
        if (e.Stage != stage)
        {
            e.Stage = stage;
            Counters.Add(kind == DecayKind.Hive ? "decay.hive.stage" : "decay.robot.stage");
            Log.Line($"decay: corpse {id.Slot} ({kind.ToString().ToLowerInvariant()}) is at step {stage} of {DecayPreset.Stages}");
        }
        if (!ReferenceEquals(drawn, look)) Counters.Add("decay.model.drawn");
        return drawn;
    }

    static CharacterAppearance Swapped(CharacterAppearance look, DecayKind kind, int level, AssetLocator assets)
    {
        string? source = kind == DecayKind.Hive ? look.BodyMesh : look.BodyTexture;
        if (string.IsNullOrEmpty(source)) return look;
        var copies = s_looks.GetValue(look, _ => new());
        if (copies.TryGetValue((level, kind), out var done)) return done;
        string? path = kind == DecayKind.Hive ? assets.FindMesh(source) : assets.Find(System.IO.Path.GetFileName(source.Replace('\\', '/')));
        if (path is null) return look;
        var task = s_files.GetOrAdd((path, level, kind), k => Task.Run(() => MakeFile(k.Item1, k.Item2, k.Item3)));
        if (!task.IsCompletedSuccessfully) return look;
        if (task.Result is not { } made) return look;
        var copy = BonesLook.CloneLook(look);
        BonesLook.SetMember(copy, kind == DecayKind.Hive ? nameof(CharacterAppearance.BodyMesh) : nameof(CharacterAppearance.BodyTexture), made);
        copies[(level, kind)] = copy;
        return copy;
    }

    static string? MakeFile(string source, int level, DecayKind kind)
    {
        try
        {
            string dir = System.IO.Path.Combine(BonesLook.Folder, "cache");
            Directory.CreateDirectory(dir);
            string name = System.IO.Path.GetFileNameWithoutExtension(source);
            string target = System.IO.Path.Combine(dir, kind == DecayKind.Hive ? $"pza_husk{level}_{name}.mesh" : $"pza_rust{level}_{name}.dds");
            if (!File.Exists(target))
            {
                var bytes = File.ReadAllBytes(source);
                var made = kind == DecayKind.Hive ? HuskMesh.Make(bytes, level) : RustTexture.Make(bytes, level);
                if (kind == DecayKind.Hive) OgreMeshReader.Read(made);   // Meitou's own reader must take it before the game is handed it
                File.WriteAllBytes(target + ".tmp", made);
                File.Move(target + ".tmp", target, overwrite: true);
                Log.Line($"decay: {(kind == DecayKind.Hive ? "husk shape" : "rust level")} {level} of {name} made in {target}");
            }
            return System.IO.Path.GetFullPath(target);
        }
        catch (Exception e)
        {
            Log.Exception("decay.file", e);
            return null;
        }
    }

    /// <summary>Frame callback: the tints, each renewed every 10 game seconds and stopped when the corpse is no longer drawn.</summary>
    public static void OnFrame(ModFrame frame)
    {
        var ctx = Context;
        if (ctx is null) return;
        long now = Environment.TickCount64, tick = frame.Tick;
        foreach (var (id, e) in s_entries)
        {
            if (!On || now - e.Seen > StaleMs)
            {
                s_entries.TryRemove(id, out _);
                if (s_sent.Remove(id)) ctx.StopGlow(GlowTarget.Character(id));
                continue;
            }
            var (colour, share, _) = DecayCore.Look(e.Kind, e.Stage, e.Flat);
            if (share <= 0f) continue;
            if (s_sent.TryGetValue(id, out var was) && was.Stage == e.Stage && was.Flat == e.Flat && tick >= was.Tick && tick - was.Tick < RenewTicks) continue;
            if (ctx.Tint(GlowTarget.Character(id), colour, 30f, share)) { s_sent[id] = (e.Stage, e.Flat, tick); Counters.Add("decay.tint.sent"); }
            else Counters.Add("decay.tint.refused");
        }
        if (!On && s_sent.Count > 0) s_sent.Clear();
    }
}
