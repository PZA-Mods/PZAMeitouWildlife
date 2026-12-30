// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Water sounds (0.14.0, user: the second plop of the soft-plop file for the frogs and froxlotls going in, the water splash for the Mire Stilt's
// strike): two short 16-bit WAVs under assets/sounds, played where the splash is through Meitou's loose-sound call (ModContext.PostSound(file,
// EffectAnchor, volume), docs/modding.md "Sounds": the SFX slider and the pause ducking take it, fading to nothing at 100 m). That call arrived
// after the releases this mod is built against (Meitou 0.23.0 has it), so it is found by reflection once: a game without it keeps the splashes
// silent (one log line says so). Sound only; nothing is simulated or saved. The sounds are Pixabay Content License downloads (Freesound
// uploads by nilbul and headwalker), trimmed and levelled: assets/sounds/CREDITS.md.
using System.Numerics;
using System.Reflection;
using Meitou.Modding;

namespace PZA.Wildlife.Meitou;

/// <summary>What plays for a splash, and how loud (pure; the fuzz harness checks it).</summary>
public static class SoundPlan
{
    public const string Plop = "assets/sounds/plop.wav", Splash = "assets/sounds/splash.wav";
    /// <summary>The most sounds one creature kind starts in one frame (a few frogs leaping in together is still a few plops).</summary>
    public const int PerFrame = 3;
    /// <summary>The loudness for each kind, varied a little by place so two plops side by side don't sound stamped out (Meitou takes 0 to 4).</summary>
    /// <summary>0.15.0, user: "the plop sound is too loud and its pitch could probably be raised +100 cents": the plop at half (-6 dB, was 0.9;
    /// the WAV itself one semitone up, 1.0595x faster).</summary>
    public const float PlopVolume = 0.45f, SplashVolume = 1.0f, Spread = 0.15f;

    public enum Kind { Frog, Frox, Stilt }

    public static string File(Kind kind) => kind == Kind.Stilt ? Splash : Plop;

    /// <summary>The sounds for this frame's splashes: at most PerFrame, finite places only, each with its loudness.</summary>
    public static List<(string File, Vector3 At, float Volume)> Plan(IReadOnlyList<Vector3> splashes, Kind kind)
    {
        var plan = new List<(string, Vector3, float)>();
        float baseVolume = kind == Kind.Stilt ? SplashVolume : PlopVolume;
        foreach (var p in splashes)
        {
            if (plan.Count >= PerFrame) break;
            if (!WildCore.Finite(p)) continue;
            // a fixed jitter from the place: -Spread..+Spread of the base
            uint h = unchecked((uint)BitConverter.SingleToInt32Bits(p.X) * 73856093u ^ (uint)BitConverter.SingleToInt32Bits(p.Z) * 19349663u);
            float jitter = (h % 1000) / 999f * 2 - 1;
            plan.Add((File(kind), p, Math.Clamp(baseVolume * (1 + Spread * jitter), 0, 4)));
        }
        return plan;
    }
}

/// <summary>How often frogs and froxlotls are heard going in (0.16.7, a player: "in Shark there's alot of *plopping* noises"). In a town on the
/// water someone always walks past the shore, so the animals leap in over and over. The first ones startled are heard as before (up to Burst
/// within BurstSeconds); after that one plop at a time, each wait twice the last, FirstGap to LongestGap. Calm seconds without anyone going in
/// make the shore fresh again. Sound only: every animal still leaps and splashes. Pure; the clock is passed in (real seconds).</summary>
public sealed class PlopGate
{
    public const int Burst = 3;
    public const double BurstSeconds = 1.5, FirstGap = 8, LongestGap = 45, Calm = 60;
    double _start = double.NegativeInfinity, _lastSplash = double.NegativeInfinity, _next = double.NegativeInfinity, _gap;
    int _burst;

    /// <summary>One animal went in at <paramref name="now"/>: true when it is heard.</summary>
    public bool Hear(double now)
    {
        if (!double.IsFinite(now)) return false;
        if (now < _lastSplash) { _lastSplash = _start = _next = double.NegativeInfinity; }   // a clock that went back starts fresh
        bool fresh = now - _lastSplash >= Calm;
        _lastSplash = now;
        if (fresh) { _start = now; _burst = 1; _gap = FirstGap; _next = now + _gap; return true; }
        if (now - _start < BurstSeconds && _burst < Burst) { _burst++; return true; }
        if (now < _next) return false;
        _gap = Math.Min(_gap * 2, LongestGap);
        _next = now + _gap;
        return true;
    }
}

public static class SwampSounds
{
    static readonly PlopGate s_gate = new();
    static ModContext? s_context;
    static MethodInfo? s_post, s_at;
    public static string? Missing { get; private set; } = "not set up";

    /// <summary>Finds ModContext.PostSound(string, EffectAnchor, float) and EffectAnchor.At(Vector3, Quaternion?); returns the log line.</summary>
    public static string Setup(ModContext context)
    {
        s_context = context;
        var anchor = typeof(ModContext).Assembly.GetType("Meitou.Modding.EffectAnchor");
        s_post = anchor is null ? null : typeof(ModContext).GetMethod("PostSound", [typeof(string), anchor, typeof(float)]);
        s_at = anchor?.GetMethod("At", BindingFlags.Public | BindingFlags.Static, [typeof(Vector3), typeof(Quaternion?)]);
        Missing = s_post is null || s_at is null ? "ModContext.PostSound(string, EffectAnchor, float) (Meitou 0.23.0 or newer has it)" : null;
        return Missing is null ? $"water sounds: {SoundPlan.Plop} for frogs and froxlotls, {SoundPlan.Splash} for the Mire Stilt's strike"
                               : "water sounds OFF: the game lacks " + Missing;
    }

    /// <summary>Host thread: the sounds for this frame's splashes of one kind (SoundPlan), each where its splash is.</summary>
    public static void Play(IReadOnlyList<Vector3> splashes, SoundPlan.Kind kind)
    {
        if (splashes.Count == 0) return;
        if (Missing is not null || s_context is null)
        {
            Counters.Add("sound.silent");
            return;
        }
        foreach (var (file, at, volume) in SoundPlan.Plan(splashes, kind))
        {
            if (kind != SoundPlan.Kind.Stilt && !s_gate.Hear(Environment.TickCount64 / 1000.0)) { Counters.Add("sound.rested"); continue; }
            try
            {
                bool ok = (bool)s_post!.Invoke(s_context, [file, s_at!.Invoke(null, [at, null]), volume])!;
                Counters.Add(ok ? "sound.played" : "sound.refused");
            }
            catch (Exception e) { Log.Exception("sound", e); }
        }
    }
}
