// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The part's start (WildlifeMod.Initialize calls it first, whatever becomes of the birds): the world system (WearSystem) and the frame that draws its result with Meitou's
// surface hook (dirt.glsl), or its per-slot tint where there is none (ModContext.Tint). One Harmony patch, on shader text only (DirtShape.cs);
// no game file touched or shipped.
using System.Numerics;
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;

using Strings = PZA.Wildlife.Meitou.Strings;

namespace PZA.Weathered.Meitou;

public sealed class WeatheredMod
{
    public static WeatheredSettings Settings { get; } = new();

    /// <summary>Whether the net shim registered the tints' snapshot extra (Meitou 0.27.1+): only then does WearSystem publish its view.</summary>
    public static volatile bool NetRegistered;

    /// <summary>The mod's version (from the assembly), for the log and `weathered status`.</summary>
    public static string Version { get; private set; } = "?";

    /// <summary>Whether the newest frame plays a joined server's game (set by the frame; read by the console command).</summary>
    public static volatile bool JoinedNow;

    /// <summary>The newest tints a joined game got from its server (for `weathered status`), and how many this game draws.</summary>
    public static volatile TintView? LastRemote;
    public static volatile int Drawn;

    /// <summary>How long a replica keeps drawing the last tints it was sent when a snapshot comes without them (real time).</summary>
    const long RemoteGraceMs = 2000;

    /// <summary>A tint lives up to 30 s on the game clock (ModGlows.MaxSeconds); we send 30 and renew every 10 s (300 ticks).</summary>
    const float TintSeconds = 30f;
    const long RenewTicks = 300;

    ModContext? _context;
    Action<CharacterId, global::Meitou.Data.Characters.AttachSlot, Vector4>? _setValue;
    HashSet<(CharacterId, Slot)> _patched = new();
    WearSystem.Published? _patchesFrom;
    readonly Dictionary<(CharacterId, Slot), (Vector3 Colour, float Share, long Tick)> _sent = new();
    long _generation = -1;
    bool _joinNoted;
    TintView? _remote;
    long _remoteAt;

    public void Initialize(ModContext context)
    {
        _context = context;
        Log.Sink = context.Log;
        string version = typeof(WeatheredMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        Version = version;
        Admin.Folder = context.Folder;
        var p = Preset.Named(Settings.Look);
        Log.Line($"{version} for Meitou, by PZA: {(Settings.On ? "ON" : "off")}, look {p.Name} (dust {p.DustCap:0.00} / grime {p.GrimeCap:0.00} / "
                 + $"fade {p.FadeCap:0.00}, speed x{p.Speed:0.0}), NPCs {(Settings.Npcs ? "on" : "off")}, at most {Planner.MaxTargets} tints");
        if (float.TryParse(Environment.GetEnvironmentVariable("PZA_WEATHERED_TIMESCALE"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float scale) && float.IsFinite(scale))
        {
            WearSystem.TimeScale = Math.Clamp(scale, 1f, 500f);
            Log.Line($"TEST RUN: wear runs {WearSystem.TimeScale:0.#}x faster than the game clock (PZA_WEATHERED_TIMESCALE)");
        }
        Log.Line("multiplayer: joined-game test binds GameHost.Session as " + Joined.Shape);
        NetHook.Load(context);
        context.AddConsoleCommand(Admin.Key, Admin.Usage, Strings.T("weathered.cmd.summary"), c => Admin.Console(c, JoinedNow));
        Log.Line("admin: console command `weathered` (help, status, on|off, reset [--yes], reload, show <character>); a joined player's admin "
                 + (NetHook.Available(context.GetType()) ? "subcommands are taken only from identities on the server's pza-admins.txt" : "subcommands need Meitou 0.27.1+"));
        context.AddSystem("pza.weathered.wear", b => new WearSystem(b.Options.GroundTypes), SystemAnchor.End);
        BindPatches(context);
        context.AddFrame(Frame);
    }

    /// <summary>
    /// The patchy look (mod/dirt.glsl) needs a Meitou whose surface hooks take a value per character (CharacterSurface.SetValue). Without
    /// one the game refuses the hook (the shader's value is unknown to it) or has no SetValue, and the even tint is drawn as before.
    /// </summary>
    void BindPatches(ModContext context)
    {
        try
        {
            if (context.CharacterSurface is not { } surface)
            {
                Log.Line("look: this Meitou takes no per-character surface value; items are tinted evenly");
                return;
            }
            _setValue = surface.SetValue;
            surface.Mark(a => a.Part.Slot is not null
                && a.Part.Record.Type is global::Meitou.Data.Fcs.FcsRecordType.Armour or global::Meitou.Data.Fcs.FcsRecordType.Container);
            Log.Line("look: patchy dirt and water lines (character surface hook)");
            Log.Line(DirtShape.Apply());
        }
        catch (Exception e)
        {
            _setValue = null;
            Log.Exception("surface", e);
        }
    }

    void DrawPatches(WearSystem.Published pub)
    {
        if (ReferenceEquals(pub, _patchesFrom)) return;   // a new wear step only
        _patchesFrom = pub;
        var now = new HashSet<(CharacterId, Slot)>();
        foreach (var p in pub.Patches)
        {
            if (p.Person < 1 || p.Person > pub.Ids.Count || p.Value == default) continue;
            var id = pub.Ids[p.Person - 1];
            now.Add((id, p.Slot));
            _setValue!(id, WearSystem.AttachOf(p.Slot), p.Value);
        }
        foreach (var key in _patched)
            if (!now.Contains(key)) _setValue!(key.Item1, WearSystem.AttachOf(key.Item2), default);
        _patched = now;
        Drawn = now.Count;
    }

    void ClearPatches()
    {
        if (_setValue is null) return;
        foreach (var key in _patched) _setValue(key.Item1, WearSystem.AttachOf(key.Item2), default);
        _patched.Clear();
        _patchesFrom = null;
    }

    bool _shapeNoted;

    void Frame(ModFrame frame)
    {
        WearSystem.Focus = frame.CameraTarget;
        if (!_shapeNoted && _patched.Count > 0)
        {
            _shapeNoted = true;
            if (_setValue is not null) Log.Line($"shape: {Volatile.Read(ref DirtShape.Asked)} character programs built with it so far (0: made before the mod started)");
        }
        Volatile.Write(ref WearSystem.FocusSetAt, Math.Max(1, Environment.TickCount64));
        bool joined = Joined.Of(frame);
        JoinedNow = joined;
        if (joined)
        {
            if (!_joinNoted) Log.Line(Joined.Note);   // once per joined game
            _joinNoted = true;
        }
        else _joinNoted = false;                      // a local world again: the next join says it again
        var ctx = _context!;
        IReadOnlyList<Planner.Person> people;
        IReadOnlyList<CharacterId> ids;
        long generation;
        if (!Settings.On)
        {
            StopAll(ctx);
            Log.Tick(0);
            return;
        }
        if (!joined && WearSystem.Latest is { } pub)
        {
            // a world of our own (single player): today's path. Joined, Latest is ignored: it can only be a single-player world's left over
            (people, ids, generation) = (pub.People, pub.Ids, pub.Generation);
            _remote = null;
        }
        else if (Remote(frame) is { } view)
        {
            // a joined game: what the server sent (Meitou 0.27.1+, the net shim on both sides); a negative generation never meets a local one
            (people, ids, generation) = (view.People, view.Ids, -1000 - view.Generation);
        }
        else
        {
            StopAll(ctx);
            Log.Tick(0);
            return;
        }
        if (generation != _generation)
        {
            _sent.Clear();   // a new world: the engine cleared every tint already
            _patched.Clear();
            _patchesFrom = null;
            _generation = generation;
        }
        long tick = frame.Tick;
        if (_setValue is not null && !joined && WearSystem.Latest is { } own)
        {
            StopTints(ctx);
            DrawPatches(own);
            Log.Tick(_patched.Count);
            return;
        }
        ClearPatches();
        // the same Planner either way: at most Planner.MaxTargets of Meitou's 256 shared tints, this player's camera first
        var plan = Planner.Plan(people, frame.CameraTarget, WearSystem.NpcReach);
        var keep = new HashSet<(CharacterId, Slot)>();
        foreach (var t in plan)
        {
            var id = ids[t.Character - 1];
            var key = (id, t.Slot);
            keep.Add(key);
            if (_sent.TryGetValue(key, out var was) && tick - was.Tick < RenewTicks && tick >= was.Tick
                && MathF.Abs(was.Share - t.Share) < Planner.MinShare && Vector3.Distance(was.Colour, t.Colour) < 1.5f / 254f)
                continue;
            if (ctx.Tint(GlowTarget.Worn(id, WearSystem.AttachOf(t.Slot)), Linear(t.Colour), TintSeconds, t.Share))
            {
                _sent[key] = (t.Colour, t.Share, tick);
                Counters.Add("tint.sent");
            }
            else Counters.Add("tint.refused");
        }
        foreach (var key in _sent.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            ctx.StopGlow(GlowTarget.Worn(key.Item1, WearSystem.AttachOf(key.Item2)));
            _sent.Remove(key);
            Counters.Add("tint.stopped");
        }
        Drawn = _sent.Count;
        Log.Tick(_sent.Count);
    }

    /// <summary>The server's tints in this frame's snapshot (WorldSnapshot.Extra), else the last ones for a short grace; null for none.</summary>
    TintView? Remote(ModFrame frame)
    {
        long now = Environment.TickCount64;
        TintView? view = null;
        try { view = frame.Snapshot?.Extra<TintView>(); }
        catch (Exception e) { Log.Exception("snapshot", e); }
        if (view is not null)
        {
            if (!ReferenceEquals(view, _remote)) Counters.Add("extra.received");
            LastRemote = view;
            (_remote, _remoteAt) = (view, now);
            return view;
        }
        if (_remote is not null && now - _remoteAt < RemoteGraceMs) return _remote;
        _remote = null;
        return null;
    }

    /// <summary>
    /// Our colours are written as they look on screen (sRGB); the engine blends the item's linear albedo towards the tint's colour (headless
    /// 2026-12-04: sRGB beige sent as it is drew the coat nearly white). Gamma 2.2.
    /// </summary>
    public static Vector3 Linear(Vector3 c) => new(MathF.Pow(WearCore.Unit(c.X), 2.2f), MathF.Pow(WearCore.Unit(c.Y), 2.2f), MathF.Pow(WearCore.Unit(c.Z), 2.2f));

    void StopAll(ModContext ctx)
    {
        ClearPatches();
        StopTints(ctx);
    }

    void StopTints(ModContext ctx)
    {
        foreach (var key in _sent.Keys) ctx.StopGlow(GlowTarget.Worn(key.Item1, WearSystem.AttachOf(key.Item2)));
        _sent.Clear();
    }
}

/// <summary>
/// Loads the net shim PZAWildlife.Net.dll (built against the 0.27.1 nightlies, at the mod folder's root so mod parity hashes it, not listed in
/// meitou.json) only when this Meitou has the networked mod API: on 0.27.0 and older the shim is never touched. It is loaded by name through the
/// mod's own load context (Meitou's resolves any dll in the mod folder), by reflection, so this assembly holds no reference to it.
/// </summary>
public static class NetHook
{
    public const string Assembly = "PZAWildlife.Net";
    public const string HookType = "PZA.Weathered.Net.Hook";

    /// <summary>Whether <paramref name="context"/>'s Meitou has RegisterSnapshotExtra (code-mod API 9, the 0.27.1 nightlies).</summary>
    public static bool Available(Type contextType) => contextType.GetMethod("RegisterSnapshotExtra") is not null;

    public const string NoApiLine = "multiplayer: this Meitou has no networked mod API (RegisterSnapshotExtra, 0.27.1+); the net shim " + Assembly
                                    + ".dll is not loaded, tints show in single player only";

    public static void Load(ModContext context)
    {
        if (!Available(context.GetType()))
        {
            Log.Line(NoApiLine);
            return;
        }
        try
        {
            var hook = Shim()?.GetType(HookType, throwOnError: true)!.GetMethod("Register", [typeof(ModContext)])
                       ?? throw new MissingMethodException(HookType, "Register");
            hook.Invoke(null, [context]);
            WeatheredMod.NetRegistered = true;
            Log.Line($"multiplayer: net shim {Assembly}.dll registered the snapshot extra '{context.Id}:{TintView.Name}' (a server sends its "
                     + $"players at most {Planner.MaxTargets} tints) and the admin command '{context.Id}:admin' (taken from pza-admins.txt identities only)");
        }
        catch (Exception e)
        {
            var root = e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e;
            Log.Line($"multiplayer: the net shim {Assembly}.dll did not load ({root.GetType().Name}: {root.Message}); tints show in single player only");
        }
    }

    /// <summary>The shim, through the mod's own load context (the default one in the offline check).</summary>
    public static System.Reflection.Assembly? Shim()
    {
        var own = typeof(NetHook).Assembly;
        var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(own) ?? System.Runtime.Loader.AssemblyLoadContext.Default;
        return alc.LoadFromAssemblyName(new System.Reflection.AssemblyName(Assembly));
    }
}
