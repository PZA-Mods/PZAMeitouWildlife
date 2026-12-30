// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// The strike clock: when a strike comes and how its flickers rise and fall. Pure and seeded (fuzzed: flash.timer); Driver steps it once a
// frame on the host thread with the real seconds since the last frame.
// Safety rules (photosensitive players; plan doc section 5): never two strikes within HardMinGap seconds, at most MaxFlickers flickers a
// strike, the flash never above MaxFlash, no new strike while paused or with no storm, and a strike is over within StrikeLength seconds.
using System.Numerics;

namespace PZA.Skies.Meitou;

public sealed class Flash
{
    public const float HardMinGap = 4f;
    public const int MaxFlickers = 3;
    public const float MaxFlash = 1.5f;
    public const float StrikeLength = 0.9f;
    public const float MaxStep = 0.25f;

    // one flicker: starts at Start seconds into the strike, rises over Rise, falls with time constant Tau, to Size
    readonly record struct Flicker(float Start, float Size, float Tau);
    const float Rise = 0.025f;

    ulong _rng;
    readonly Flicker[] _flickers = new Flicker[MaxFlickers];
    int _count;
    float _since = float.PositiveInfinity;    // seconds since the last strike started
    float _wait = float.NaN;                   // seconds of storm left until the next strike (NaN: not drawn yet)

    public Flash(ulong seed) => _rng = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;

    /// <summary>The flash now, 0..MaxFlash.</summary>
    public float Value { get; private set; }
    /// <summary>Towards the current strike: a unit vector, y in (0.5, 0.95).</summary>
    public Vector3 Direction { get; private set; } = Vector3.UnitY;
    /// <summary>Strikes so far (for the rule log).</summary>
    public long Strikes { get; private set; }
    /// <summary>The first flicker's size of the last strike (its brightness: Thunder takes it for the distance).</summary>
    public float LastPeak { get; private set; }
    /// <summary>The flickers of the last strike.</summary>
    public int LastFlickers => _count;
    /// <summary>Seconds since the last strike started (infinity before the first).</summary>
    public float SinceStrike => _since;

    float Next()
    {
        _rng ^= _rng << 13; _rng ^= _rng >> 7; _rng ^= _rng << 17;
        return (_rng >> 40) * (1f / (1 << 24));
    }

    /// <summary>
    /// Advance by <paramref name="dt"/> real seconds at storm level <paramref name="level"/> (0..1). Returns true when a strike started
    /// this step. A bad dt counts as 0 and a long one as MaxStep; a bad level as 0.
    /// </summary>
    public bool Step(float dt, float level, bool paused, in Preset p)
    {
        if (!float.IsFinite(dt) || dt < 0f) dt = 0f;
        dt = Math.Min(dt, MaxStep);
        level = Storm.Clamp01(level);
        _since = float.IsPositiveInfinity(_since) ? _since : _since + dt;

        bool struck = false;
        if (level > 0f && !paused)
        {
            if (float.IsNaN(_wait)) _wait = Gap(level, p);
            _wait -= dt;
            if (_wait <= 0f && !(_since < HardMinGap))
            {
                Strike(level, p);
                _wait = Gap(level, p);
                struck = true;
            }
        }
        else if (level <= 0f) _wait = float.NaN;   // a new storm draws a fresh wait

        Value = Shape();
        return struck;
    }

    /// <summary>A strike now at <paramref name="level"/> (the debug row), still never within HardMinGap of the last; true if it struck.</summary>
    public bool Force(float level, in Preset p)
    {
        if (_since < HardMinGap) return false;
        Strike(Math.Max(Storm.Clamp01(level), 0.5f), p);
        _wait = Gap(Math.Max(Storm.Clamp01(level), 0.5f), p);
        Value = Shape();
        return true;
    }

    float Gap(float level, in Preset p)
    {
        float min = Math.Max(Sane(p.MinGap, HardMinGap), HardMinGap);
        float max = Math.Max(Sane(p.MaxGap, min), min);
        float gap = (max + (min - max) * level) * (0.6f + 0.8f * Next());
        return Math.Max(gap, HardMinGap);
    }

    static float Sane(float x, float fallback) => float.IsFinite(x) ? x : fallback;

    void Strike(float level, in Preset p)
    {
        int most = Math.Clamp(p.Flickers, 1, MaxFlickers);
        _count = 1 + (int)(Next() * most);
        if (_count > most) _count = most;
        float peak = Math.Clamp(Sane(p.Peak, 0f), 0f, MaxFlash) * (0.55f + 0.45f * level);
        LastPeak = peak;
        float start = 0f;
        for (int i = 0; i < _count; i++)
        {
            float size = peak * (i == 0 ? 1f : 0.45f + 0.5f * Next());
            _flickers[i] = new Flicker(start, size, 0.05f + 0.05f * Next());
            start += 0.08f + 0.1f * Next();
        }
        float az = Next() * MathF.Tau, el = (35f + 35f * Next()) * (MathF.PI / 180f);
        Direction = Vector3.Normalize(new Vector3(MathF.Cos(el) * MathF.Cos(az), MathF.Sin(el), MathF.Cos(el) * MathF.Sin(az)));
        _since = 0f;
        Strikes++;
    }

    float Shape()
    {
        if (!(_since < StrikeLength)) return 0f;
        float v = 0f;
        for (int i = 0; i < _count; i++)
        {
            var f = _flickers[i];
            float t = _since - f.Start;
            if (t < 0f) continue;
            v += t < Rise ? f.Size * (t / Rise) : f.Size * MathF.Exp(-(t - Rise) / f.Tau);
        }
        // the last tenth of the strike fades to exactly 0, so the hook switches off at StrikeLength
        float tail = Math.Clamp((StrikeLength - _since) / (0.1f * StrikeLength), 0f, 1f);
        return Math.Clamp(v * tail, 0f, MaxFlash);
    }
}
