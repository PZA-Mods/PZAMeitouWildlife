// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// How stormy the weather at the camera is, 0 (no lightning) .. 1 (a full lightning storm). Pure (fuzzed: weather.storm).
// The data (kmod dumps of the game's records, 2026-11-29):
//   - rebirth.mod "lightning storm" (51367-rebirth.mod): clouds density 1, its effect list holds EFFECT "weather_lightning1"
//     (40543-weather_otto1.mod) with type 7 = EffectType.PointLighting (particle system kenshi_lightning_beam2). rebirth.mod also makes
//     EFFECT "Lightning_Bolt" (44949-Newwworld.mod) type 7, which "Heavy_Rain sonorous" (62814) and "Heavy_Rain sonorous acid" (97895)
//     list, both with weather fog (30000). So a weather that lists a PointLighting effect is a lightning storm, at the weather's strength.
//   - The heavy rains (Heavy_Rain 47951-Newwworld.mod, Heavy_Rain ACID 55635-rebirth.mod: rain intensity 100, clouds density 1) have no
//     lightning of their own; the Kenshi and Tempest presets add some there, by the rain level (WeatherState.Rain = rain intensity x strength).
namespace PZA.Skies.Meitou;

/// <summary>
/// What the reader took from <c>WeatherState</c> this frame. <see cref="Rain"/> is 0..100, <see cref="FogDistance"/> world units (the distance
/// where the weather fog is complete), the rest 0..1 (<see cref="Fog"/>: the blended weather fog's weight, <c>WeatherState.FogEnabled</c>).
/// </summary>
public readonly record struct WeatherSample(string Name, float Strength, float Rain, float CloudDensity, bool Lightning, float Fog = 0f, float FogDistance = 0f)
{
    public static readonly WeatherSample None = new("", 0f, 0f, 0f, false);
}

public static class Storm
{
    /// <summary>The storm level for <paramref name="w"/> under <paramref name="p"/>: 0..1, finite, 0 for anything that is not a number.</summary>
    public static float Level(in WeatherSample w, in Preset p)
    {
        float level = 0f;
        if (w.Lightning) level = Clamp01(w.Strength);
        if (p.RainShare > 0f && float.IsFinite(w.Rain) && w.Rain >= p.RainFrom && p.RainFrom < 100f)
        {
            float cloud = float.IsFinite(w.CloudDensity) ? Clamp01(w.CloudDensity) : 0f;
            if (cloud >= p.CloudFrom)
            {
                float rain = Clamp01((Math.Min(w.Rain, 100f) - p.RainFrom) / (100f - p.RainFrom));
                level = Math.Max(level, Clamp01(p.RainShare) * (0.35f + 0.65f * rain));
            }
        }
        return Clamp01(level);
    }

    public static float Clamp01(float x) => float.IsFinite(x) ? Math.Clamp(x, 0f, 1f) : 0f;
}
