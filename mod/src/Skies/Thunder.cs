// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later (the sounds themselves: mod/sounds/CREDITS.txt).
// The thunder after a strike (pure and seeded; fuzzed: thunder.plan). A strike's peak brightness stands for its distance: a bright one is
// near (a crack within about a second, loud), a faint one far (a roll several seconds later, quieter), as sound lags light by 3 s a km.
// The sound plays once, at a point beside the camera towards the strike (ModContext.PostSound with a .wav: the SFX bus, so the player's SFX
// volume and the pause ducking apply). Rules: one thunder per strike; at most MaxPending waiting; the wait only runs while the game is not
// paused; a thunder whose strike was more than MaxLate seconds ago is dropped instead of played late.
namespace PZA.Skies.Meitou;

public enum ThunderKind { Near, Mid, Far }

public readonly record struct ThunderPlan(ThunderKind Kind, string File, float Delay, float Volume)
{
    /// <summary>How far off the strike is (world units): sound takes 3 s a kilometre, so the bolt stands where its thunder says.</summary>
    public float Distance => Math.Clamp(float.IsFinite(Delay) ? Delay / 3f * 10000f : 10000f, 4000f, 30000f);
}

public sealed class Thunder
{
    public const int MaxPending = 4;
    public const float MaxLate = 20f;
    public const float MaxVolume = 1.2f;

    /// <summary>The files by kind, relative to the mod's folder (mod/sounds).</summary>
    public static readonly string[] Near = ["sounds/thunder_near_1.wav", "sounds/thunder_near_2.wav"];
    public static readonly string[] Mid = ["sounds/thunder_mid_1.wav"];
    public static readonly string[] Far = ["sounds/thunder_far_1.wav", "sounds/thunder_far_2.wav"];

    sealed class Waiting { public ThunderPlan Plan; public float Left; public float Age; public System.Numerics.Vector3 Direction; }

    readonly List<Waiting> _waiting = [];
    ulong _rng;

    public Thunder(ulong seed) => _rng = seed == 0 ? 0xD1B54A32D192ED03UL : seed;

    public int Pending => _waiting.Count;

    float Next()
    {
        _rng ^= _rng << 13; _rng ^= _rng >> 7; _rng ^= _rng << 17;
        return (_rng >> 40) * (1f / (1 << 24));
    }

    /// <summary>The plan for a strike whose first flicker is <paramref name="peak"/> (0..Flash.MaxFlash), at <paramref name="loudness"/> (0..1).</summary>
    public ThunderPlan Plan(float peak, float loudness)
    {
        float p = float.IsFinite(peak) ? Math.Clamp(peak / 0.7f, 0f, 1.5f) : 0f;   // 1 = a Kenshi-look strike at full storm
        float l = float.IsFinite(loudness) ? Math.Clamp(loudness, 0f, 1f) : 0f;
        float roll = Next();
        // brighter strikes are more often near; never certain either way
        ThunderKind kind = roll < 0.15f + 0.35f * Math.Min(p, 1f) ? ThunderKind.Near : roll < 0.75f ? ThunderKind.Mid : ThunderKind.Far;
        var (files, lo, hi, vol) = kind switch
        {
            ThunderKind.Near => (Near, 0.25f, 1.2f, 1.0f),
            ThunderKind.Mid => (Mid, 1.5f, 3.5f, 0.75f),
            _ => (Far, 4f, 8f, 0.5f),
        };
        string file = files[Math.Min((int)(Next() * files.Length), files.Length - 1)];
        float delay = lo + (hi - lo) * Next();
        float volume = Math.Clamp(vol * l * (0.85f + 0.3f * Next()), 0f, MaxVolume);
        return new ThunderPlan(kind, file, delay, volume);
    }

    /// <summary>Queue the thunder of a strike that just happened; false when the queue is full (the strike stays silent).</summary>
    public bool Add(in ThunderPlan plan, System.Numerics.Vector3 direction)
    {
        if (_waiting.Count >= MaxPending || !(plan.Volume > 0f)) return false;
        _waiting.Add(new Waiting { Plan = plan, Left = plan.Delay, Direction = direction });
        return true;
    }

    /// <summary>Advance <paramref name="dt"/> real seconds; each thunder that is due goes to <paramref name="play"/> once. Paused: the waits
    /// stand still (only their age runs, so one held over a long pause is dropped, not played late).</summary>
    public int Step(float dt, bool paused, Action<ThunderPlan, System.Numerics.Vector3> play)
    {
        if (!float.IsFinite(dt) || dt < 0f) dt = 0f;
        dt = Math.Min(dt, Flash.MaxStep);
        int played = 0;
        for (int i = _waiting.Count - 1; i >= 0; i--)
        {
            var w = _waiting[i];
            w.Age += dt;
            if (w.Age > MaxLate) { _waiting.RemoveAt(i); continue; }
            if (paused) continue;
            w.Left -= dt;
            if (w.Left > 0f) continue;
            _waiting.RemoveAt(i);
            play(w.Plan, w.Direction);
            played++;
        }
        return played;
    }

    public void Clear() => _waiting.Clear();
}
