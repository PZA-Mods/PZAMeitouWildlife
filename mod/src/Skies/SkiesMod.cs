// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// The code mod's entry (meitou.json "entry"). 0.1.0 = lightning in storms: lightning.glsl on Meitou's lighting hooks (meitou.json "lighting",
// Meitou 0.24.1+), the weather read by reflection (WeatherReader), the strike clock (Flash) stepped once a frame (ModContext.AddFrame).
// Display only: nothing is queued into the simulation, saved or hashed. Without the hook (an older game, or Meitou refused the file) the mod
// logs one line and does nothing else.
using System.Diagnostics;
using System.Reflection;
using global::Meitou.Simulation;
using System.Runtime.CompilerServices;
using Meitou.Localisation;
using Meitou.Modding;

namespace PZA.Skies.Meitou;

public static class SkiesMod
{
    static Action<string> s_log = _ => { };

    /// <summary>The hour of the day, as the game's own sky has it.</summary>
    static readonly MemberPath s_hour = new("_host", "Session", "Clock", "HourOfDay");

    sealed class NoTick : ITickSystem;

    public static void Log(string line) => s_log(line);

    /// <summary>Starts the storms with the mod's one settings object, its saved values already in it.</summary>
    public static void Begin(ModContext context, SkiesSettings settings)
    {
        s_log = line => context.Log("skies: " + line);
        string version = typeof(SkiesMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];

        Driver.Settings = settings;
        foreach (var line in Strings.Text.Init(context.Folder, Loc.Language?.Code ?? "en", "auto", "lang/meitou.{code}.txt"))
            Log(line);

        if (context.Lighting is not { } hook)
        {
            Log($"{version} by PZA stays OFF: no lighting hook for the mod (Meitou 0.24.1+ installs lightning.glsl at the start; "
                + "an older game ignores it, and a refused file has its own log line above)");
            return;
        }
        var missing = new[] { "flash", "dir_x", "dir_y", "dir_z" }.Where(p => !hook.Params.Contains(p)).ToList();
        if (missing.Count > 0)
        {
            Log($"{version} by PZA stays OFF: the lighting hook lacks the parameters {string.Join(", ", missing)}");
            return;
        }
        Driver.Use(new Driver.Door(on => hook.Enabled = on, hook.Set,
            (file, at, volume) => context.PostSound(file, EffectAnchor.At(at), volume)));

        if (HasPostPasses()) RegisterPass(context);
        else Log("no post passes in this Meitou: the sky and the fog will not light up (the land still does)");

        var sky = new global::Meitou.Data.World.SkyClock(54, 5, 23);   // the game's; read from its records where a world is made
        context.AddSystem("sky clock", b => { sky = global::Meitou.Data.World.SkyClock.FromDatabase(b.Data.Db); return new NoTick(); }, SystemAnchor.End);
        var clock = Stopwatch.StartNew();
        double last = 0, nextLog = 5;
        context.AddFrame(f =>
        {
            double now = clock.Elapsed.TotalSeconds;
            float dt = (float)(now - last);
            last = now;
            var weather = Driver.Settings.Lightning || Driver.Settings.Atmosphere != AtmoLook.Off ? WeatherReader.Read(f, Log) : WeatherSample.None;
            if (weather.Name != Driver.Weather.Name && weather.Name.Length > 0)
                Log($"weather '{weather.Name}': strength {weather.Strength:0.00}, rain {weather.Rain:0}, clouds {weather.CloudDensity:0.00}, "
                    + $"lightning effect {(weather.Lightning ? "yes" : "no")} -> storm level {Storm.Level(weather, Presets.For(Driver.Settings.Look)):0.00}");
            Driver.Sun = Driver.Settings.Atmosphere != AtmoLook.Off && s_hour.Read(f) is double hour ? sky.SunDirection((float)hour) : null;
            bool inside = Driver.Settings.Lightning && Indoors.At(f, f.CameraTarget, Log);
            Driver.Frame(weather, dt, f.Paused, inside, f.CameraEye);
            TestHold.Poll(now, f);
            if (now >= nextLog)
            {
                nextLog = now + 5;
                if (Driver.Changes() is { } changed) Log("rules: " + changed);
            }
        });

        context.AddDebugCommand(Strings.T("debug.strike"), _ => Driver.Strike() ? "strike" : "refused: within 4 s of the last strike");
        context.AddDebugCommand(Strings.T("debug.atmo"), _ => $"atmosphere: {Driver.CycleAtmosphere()}");

        var p = Presets.For(Driver.Settings.Look);
        Log($"{version} for Meitou, by PZA: lightning {(Driver.Settings.Lightning ? "ON" : "off")}, look {Driver.Settings.Look} "
            + $"(gaps {p.MinGap:0}-{p.MaxGap:0} s, peak {p.Peak:0.00}, up to {p.Flickers} flickers, heavy rain from {p.RainFrom:0}); lighting hook "
            + $"with {hook.Params.Count} parameters; air pass for the sky and the fog; indoors the land gets {Driver.IndoorShare:0%} of the flash"
            + (TestHold.Active ? $"; TEST HOLD from {TestHold.Variable} (headless look)" : ""));
    }

    /// <summary>Whether this Meitou has the post-pass API (0.24.1 does), asked by reflection.</summary>
    public static bool HasPostPasses() =>
        typeof(ModContext).GetMethod("AddPostPass", BindingFlags.Public | BindingFlags.Instance) is not null
        && typeof(ModContext).Assembly.GetType("Meitou.Modding.PostPass") is not null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RegisterPass(ModContext context)
    {
        context.AddPostPass(MakeAtmoPass());
        context.AddPostPass(MakePass());
    }

    /// <summary>The atmospheric sky prototype pass, not yet registered (public for the offline check).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakeAtmoPass() => new("pza skies atmo", AtmoShader.Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 40,
        Prepare = PrepareAtmo,
    };

    static void PrepareAtmo(PostPassFrame f)
    {
        var u = AtmoMath.For(Driver.Atmo, f.View, f.FieldOfView, f.Aspect, f.TopDown, f.HasScene);
        if (u.Skip) { f.Skip = true; return; }
        f.Set("uRight", u.Right);
        f.Set("uUp", u.Up);
        f.Set("uForward", u.Forward);
        f.Set("uSun", u.Sun);
        f.Set("uMoon", u.Moon);
        f.Set("uParams", u.Params);
    }

    /// <summary>The air pass, not yet registered (public for the offline check).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza skies air", AirShader.Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 50,
        Prepare = Prepare,
    };

    static void Prepare(PostPassFrame f)
    {
        var u = AirMath.For(Driver.Air, f.View, f.FieldOfView, f.Aspect, f.TopDown, f.HasScene);
        if (u.Skip) { f.Skip = true; return; }
        f.Set("uFlash", u.Flash);
        f.Set("uDir", u.Dir);
        f.Set("uFog", u.Fog);
        f.Set("uUp", u.Up);
        f.Set("uBolt", u.Bolt);
        f.Set("uColour", new System.Numerics.Vector3(0.82f, 0.88f, 1f));
    }
}
