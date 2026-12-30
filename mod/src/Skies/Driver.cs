// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// Once a frame on the host thread (ModContext.AddFrame): read the weather, work out the storm level, step the strike clock and hand the
// flash to the lighting hook (context.Lighting.Set, drawn from the next frame, no recompile). The hook is reached through a Door so the
// offline check and the fuzzer can stand in for it. Every rule counts when it fires; SkiesMod logs the counts that changed every 5 s.
using System.Numerics;

namespace PZA.Skies.Meitou;

public static class Driver
{
    /// <summary>The lighting hook: its switch and its parameter setter.</summary>
    public sealed record Door(Action<bool> Enable, Func<string, float, bool> Set, Func<string, Vector3, float, bool>? Sound = null);

    /// <summary>The thunder waiting after the strikes (Thunder.cs).</summary>
    public static Thunder Rumble { get; private set; } = new((ulong)Environment.TickCount64 ^ 0x5DEECE66DUL);

    /// <summary>Where the camera was last frame (the thunder plays beside it, towards the strike).</summary>
    public static Vector3 Eye { get; private set; }

    public static SkiesSettings Settings { get; internal set; } = new();
    public static Flash Clock { get; private set; } = new((ulong)Environment.TickCount64);
    static Door? s_door;
    static bool? s_enabled;
    static float s_sentFlash = -1f;
    static Vector3 s_sentDir = new(float.NaN);

    /// <summary>The last frame's storm level and weather (the rule log, the check).</summary>
    public static float Level { get; private set; }
    public static WeatherSample Weather { get; private set; } = WeatherSample.None;

    static readonly Dictionary<string, long> s_counts = new(StringComparer.Ordinal);
    static readonly Dictionary<string, long> s_said = new(StringComparer.Ordinal);

    public static void Count(string what) => s_counts[what] = s_counts.GetValueOrDefault(what) + 1;
    public static long Counted(string what) => s_counts.GetValueOrDefault(what);

    /// <summary>The counts that changed since the last call ("name +n"), or null.</summary>
    public static string? Changes()
    {
        var parts = new List<string>();
        foreach (var (k, v) in s_counts)
        {
            long before = s_said.GetValueOrDefault(k);
            if (v != before) parts.Add($"{k} +{v - before}");
        }
        foreach (var (k, v) in s_counts) s_said[k] = v;
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>A hook parameter set straight through the door (TestHold "param", headless tuning only).</summary>
    public static bool SetParam(string name, float value) => s_door?.Set(name, value) ?? false;

    public static void Use(Door? door, ulong seed = 0)
    {
        Air = AirState.Off;
        s_door = door;
        s_enabled = null;
        s_sentFlash = -1f;
        s_sentDir = new(float.NaN);
        if (seed != 0) { Clock = new Flash(seed); Rumble = new Thunder(seed * 31 + 7); }
        Rumble.Clear();
    }

    /// <summary>The share of the flash the lighting hook gets while the camera is over a building's inside (light through doors and windows).</summary>
    public const float IndoorShare = 0.25f;

    /// <summary>Whether the camera was over a building's inside last frame.</summary>
    public static bool Inside { get; private set; }

    /// <summary>What the render thread's air pass reads (published once a frame, replaced whole).</summary>
    public static volatile AirState Air = AirState.Off;

    /// <summary>What the render thread's atmosphere prototype pass reads (published once a frame).</summary>
    public static volatile AtmoState Atmo = AtmoState.Off;

    /// <summary>Towards the game's own sun, or null while it is not known.</summary>
    public static Vector3? Sun { get; set; }

    /// <summary>Cycles the atmospheric sky prototype look (debug command).</summary>
    public static AtmoLook CycleAtmosphere()
    {
        var all = Enum.GetValues<AtmoLook>();
        int next = ((int)Settings.Atmosphere + 1) % all.Length;
        Settings.Atmosphere = all[next];
        Atmo = AtmoMath.BuildState(Settings.Atmosphere, Settings.AtmosphereStrength, Weather, Sun);
        Count($"atmo.{Settings.Atmosphere.ToString().ToLowerInvariant()}");
        return Settings.Atmosphere;
    }

    /// <summary>Test overrides of the look's sky and air gains (TestHold "gain"; null: the look's).</summary>
    public static float? SkyGainOverride, AirGainOverride;

    /// <summary>One frame: <paramref name="weather"/> as read, <paramref name="dt"/> real seconds since the last frame, <paramref name="inside"/>
    /// whether the camera is over a building's inside.</summary>
    public static void Frame(in WeatherSample weather, float dt, bool paused, bool inside = false, Vector3? eye = null)
    {
        if (eye is { } e && float.IsFinite(e.X) && float.IsFinite(e.Y) && float.IsFinite(e.Z)) Eye = e;
        if (inside != Inside) Count(inside ? "indoors.enter" : "indoors.leave");
        Inside = inside;
        var preset = Presets.For(Settings.Look);
        bool on = Settings.Lightning && WeatherReader.Missing is null;
        Weather = weather;
        Level = on ? Storm.Level(weather, preset) : 0f;
        if (Level > 0f) Count("storm.frames");
        if (Clock.Step(dt, Level, paused, preset))
        {
            Count("strike");
            Count($"strike.flickers{Clock.LastFlickers}");
            QueueThunder(on);
        }
        PlayThunder(dt, paused, on);
        Send(on);
        Publish(on, weather, preset);
    }

    static void QueueThunder(bool on)
    {
        var plan = Rumble.Plan(Clock.LastPeak, Inside ? 0.7f : 1f);
        BoltDistance = plan.Distance;
        BoltSeed = Clock.Strikes % 97 + 0.5f;
        if (!on || !Settings.Thunder) return;
        Count(Rumble.Add(plan, Clock.Direction) ? $"thunder.queued.{plan.Kind.ToString().ToLowerInvariant()}" : "thunder.dropped.full");
    }

    /// <summary>The last strike's distance (world units) and its shape's seed.</summary>
    public static float BoltDistance { get; private set; }
    public static float BoltSeed { get; private set; }

    /// <summary>A strike's place for a held flash (headless looks only).</summary>
    public static void Place(float distance, float seed) => (BoltDistance, BoltSeed) = (distance, seed);

    static void PlayThunder(float dt, bool paused, bool on)
    {
        if (!on || !Settings.Thunder) { if (Rumble.Pending > 0) { Rumble.Clear(); Count("thunder.cleared"); } return; }
        Rumble.Step(dt, paused, (plan, dir) =>
        {
            // beside the camera, towards the strike and a little up: Meitou's attenuation is full at the object, silent at 1000 units
            var flat = new Vector3(dir.X, 0f, dir.Z);
            flat = flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.UnitX;
            var at = Eye + flat * 150f + new Vector3(0f, 60f, 0f);
            bool ok = s_door?.Sound?.Invoke(plan.File, at, plan.Volume) ?? false;
            Count(ok ? $"thunder.played.{plan.Kind.ToString().ToLowerInvariant()}" : "thunder.refused");
        });
    }

    static void Publish(bool on, in WeatherSample w, in Preset p)
    {
        Atmo = AtmoMath.BuildState(Settings.Atmosphere, Settings.AtmosphereStrength, w, Sun);
        float flash = on ? HeldFlash ?? Clock.Value : 0f;   // the sky and the air outside are not dimmed indoors
        var dir = HeldFlash is null ? Clock.Direction : HeldDirection;
        var now = Air;
        if (flash == 0f && now.Flash == 0f) return;   // nothing to draw, nothing to replace
        Air = new AirState(flash, dir, SkyGainOverride ?? p.Sky, AirGainOverride ?? p.Air, w.Fog, w.FogDistance, w.Rain, w.CloudDensity, BoltDistance, BoltSeed);
    }

    /// <summary>The debug row's strike (keeps the gap rule).</summary>
    public static bool Strike()
    {
        bool ok = Clock.Force(Math.Max(Level, 0.5f), Presets.For(Settings.Look));
        Count(ok ? "strike.debug" : "strike.debug.refused.gap");
        if (ok) QueueThunder(Settings.Lightning);
        Send(Settings.Lightning);
        Publish(Settings.Lightning, Weather, Presets.For(Settings.Look));
        return ok;
    }

    static void Send(bool on)
    {
        if (s_door is not { } door) return;
        float flash = (on ? HeldFlash ?? Clock.Value : 0f) * (Inside ? IndoorShare : 1f);
        var dir = HeldFlash is null ? Clock.Direction : HeldDirection;
        // the hook stays enabled while lightning is on: with PARAM_flash 0 it returns the light as it came
        if (s_enabled != on) { door.Enable(on); s_enabled = on; Count(on ? "hook.on" : "hook.off"); }
        if (flash > 0f && dir != s_sentDir)
        {
            var d = dir;
            bool ok = door.Set("dir_x", d.X) & door.Set("dir_y", d.Y) & door.Set("dir_z", d.Z);
            if (!ok) Count("hook.set.refused");
            s_sentDir = d;
        }
        if (flash != s_sentFlash)
        {
            if (!door.Set("flash", flash)) Count("hook.set.refused");
            s_sentFlash = flash;
        }
    }

    /// <summary>A held flash (TestHold, headless looks only): the value and direction sent instead of the clock's, until released.</summary>
    public static float? HeldFlash { get; private set; }
    public static Vector3 HeldDirection { get; private set; } = Vector3.UnitY;

    public static void Hold(float? flash, Vector3 direction)
    {
        HeldFlash = flash is { } f && float.IsFinite(f) ? Math.Clamp(f, 0f, Flash.MaxFlash) : null;
        float l = direction.Length();
        HeldDirection = float.IsFinite(l) && l > 1e-4f ? direction / l : Vector3.UnitY;
        Count(HeldFlash is null ? "test.hold.off" : "test.hold");
        Send(Settings.Lightning);
        Publish(Settings.Lightning, Weather, Presets.For(Settings.Look));
    }

    /// <summary>The flash value last handed to the hook (-1 before the first).</summary>
    public static float SentFlash => s_sentFlash;
}
