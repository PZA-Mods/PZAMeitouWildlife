// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// Prototype #1: physically-based atmospheric scattering (Rayleigh + Mie + Ozone), planetary/moon shell with atmospheric limb scatter,
// eclipse corona, and distance aerial perspective (inspired by Maxime Heckel's "On Rendering the Sky, Sunsets, and Planets").
// Pure math + uniform packing for the Scene post pass (AtmoShader.cs); never emits NaN or Inf, skipped when Off or no scene.
using System.Numerics;

namespace PZA.Skies.Meitou;

public enum AtmoLook
{
    Off,
    KenshiSunset,
    TwinMoon,
    Eclipse,
}

public readonly record struct AtmoPreset(
    float Strength,
    float Aerial,
    float DustBoost,
    float MoonRadius,
    float Eclipse,
    float Exposure,
    float SunElevationDeg);

public sealed record AtmoState(
    float Strength,
    float Aerial,
    float Dust,
    Vector3 SunDir,
    Vector3 MoonDir,
    float MoonRadius,
    float Eclipse,
    float Exposure)
{
    public static readonly AtmoState Off = new(0f, 0f, 0f, Vector3.UnitY, Vector3.UnitY, 0f, 0f, 1f);
}

public readonly record struct AtmoUniforms(
    bool Skip,
    Vector4 Right,      // xyz world camera right * tan(fov/2) * aspect, w topDown (1 when vUv.y 0 is top)
    Vector4 Up,         // xyz world camera up * tan(fov/2), w 0
    Vector4 Forward,    // xyz world camera forward (unit), w dust 0..1
    Vector4 Sun,        // xyz world sun direction (unit), w exposure
    Vector4 Moon,       // xyz world moon direction (unit), w angular sin-radius (0 = no moon)
    Vector4 Params)     // x sky strength 0..1, y aerial strength 0..1, z ozone boost, w eclipse 0..1
{
    public static readonly AtmoUniforms Skipped = new(true, default, default, default, default, default, default);
}

public static class AtmoMath
{
    public static AtmoPreset PresetFor(AtmoLook look) => look switch
    {
        AtmoLook.KenshiSunset => new(Strength: 0.72f, Aerial: 0.45f, DustBoost: 0.35f, MoonRadius: 0.0f, Eclipse: 0.0f, Exposure: 1.15f, SunElevationDeg: 7.5f),
        AtmoLook.TwinMoon => new(Strength: 0.78f, Aerial: 0.38f, DustBoost: 0.25f, MoonRadius: 0.12f, Eclipse: 0.0f, Exposure: 1.10f, SunElevationDeg: 14.0f),
        AtmoLook.Eclipse => new(Strength: 0.88f, Aerial: 0.50f, DustBoost: 0.20f, MoonRadius: 0.0f, Eclipse: 0.92f, Exposure: 0.85f, SunElevationDeg: 14.0f),
        _ => new(0f, 0f, 0f, 0f, 0f, 1f, 35f),
    };

    /// <summary>Builds the frame's AtmoState from settings and weather (pure).</summary>
    public static AtmoState BuildState(AtmoLook look, float strengthScale, in WeatherSample weather, Vector3? gameSun)
    {
        if (look == AtmoLook.Off || !(strengthScale > 0f) || !float.IsFinite(strengthScale)) return AtmoState.Off;
        var p = PresetFor(look);
        float s = Math.Clamp(p.Strength * strengthScale, 0f, 1f);
        if (s <= 0f) return AtmoState.Off;
        float dust = Math.Clamp(p.DustBoost + Storm.Clamp01(weather.Fog) * 0.45f + Storm.Clamp01(weather.CloudDensity) * 0.15f, 0f, 1f);
        // the game's own sun, so that the glow stands where its sun does; the look's fixed one where the game's is not known
        Vector3 sun = gameSun is { } now && IsFinite(now)
            ? SafeUnit(now)
            : DirectionFromAngles(azimuthDeg: 245f, elevationDeg: p.SunElevationDeg);
        // Place the giant Kenshi moon above the horizon and off-axis from the sun so it shows a dramatic lit crescent + atmospheric limb
        Vector3 moon = DirectionFromAngles(azimuthDeg: 208f, elevationDeg: 16f);
        return new AtmoState(s, Math.Clamp(p.Aerial * strengthScale, 0f, 1f), dust, sun, moon, p.MoonRadius, p.Eclipse, p.Exposure);
    }

    public static Vector3 DirectionFromAngles(float azimuthDeg, float elevationDeg)
    {
        float az = azimuthDeg * (MathF.PI / 180f);
        float el = elevationDeg * (MathF.PI / 180f);
        float ce = MathF.Cos(el);
        return SafeUnit(new Vector3(MathF.Cos(az) * ce, MathF.Sin(el), MathF.Sin(az) * ce));
    }

    /// <summary>Analytical ray-sphere intersection (matches GLSL raySphere).</summary>
    public static (bool Hit, float T0, float T1) RaySphere(Vector3 ro, Vector3 rd, Vector3 center, float radius)
    {
        if (!(radius > 0f) || !float.IsFinite(radius)) return (false, 0f, 0f);
        var oc = ro - center;
        float b = Vector3.Dot(oc, rd);
        float c = Vector3.Dot(oc, oc) - radius * radius;
        float disc = b * b - c;
        if (!float.IsFinite(disc) || disc < 0f) return (false, 0f, 0f);
        float s = MathF.Sqrt(disc);
        return (true, -b - s, -b + s);
    }

    public static AtmoUniforms For(AtmoState? s, Matrix4x4 view, float fov, float aspect, bool topDown, bool hasScene)
    {
        if (s is null || !hasScene || !(s.Strength > 0f) || !float.IsFinite(s.Strength)) return AtmoUniforms.Skipped;
        if (!float.IsFinite(fov) || fov < 0.01f || fov > 3.1f || !float.IsFinite(aspect) || aspect < 1e-3f || aspect > 1e3f)
            return AtmoUniforms.Skipped;

        // World camera basis from the orthonormal upper-left 3x3 of view (columns of System.Numerics row-vector view matrix)
        var right = SafeUnit(new Vector3(view.M11, view.M21, view.M31));
        var up = SafeUnit(new Vector3(view.M12, view.M22, view.M32));
        var forward = SafeUnit(new Vector3(-view.M13, -view.M23, -view.M33));
        if (!IsFinite(right) || !IsFinite(up) || !IsFinite(forward)) return AtmoUniforms.Skipped;

        float halfH = MathF.Tan(fov * 0.5f);
        float halfW = halfH * aspect;
        var sun = SafeUnit(s.SunDir);
        var moon = SafeUnit(s.MoonDir);
        float dust = Storm.Clamp01(s.Dust);
        float eclipse = Storm.Clamp01(s.Eclipse);
        float exposure = float.IsFinite(s.Exposure) ? Math.Clamp(s.Exposure, 0.1f, 4f) : 1f;
        float moonRad = float.IsFinite(s.MoonRadius) ? Math.Clamp(s.MoonRadius, 0f, 0.45f) : 0f;
        float ozoneBoost = 1f + eclipse * 1.4f;

        return new AtmoUniforms(
            false,
            new Vector4(right * halfW, topDown ? 1f : 0f),
            new Vector4(up * halfH, 0f),
            new Vector4(forward, dust),
            new Vector4(sun, exposure),
            new Vector4(moon, moonRad),
            new Vector4(Storm.Clamp01(s.Strength), Storm.Clamp01(s.Aerial), ozoneBoost, eclipse));
    }

    static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    static Vector3 SafeUnit(Vector3 v)
    {
        float l = v.Length();
        return float.IsFinite(l) && l > 1e-6f ? v / l : Vector3.UnitY;
    }
}
