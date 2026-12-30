// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// The air pass's numbers for one frame (pure; fuzzed: air.uniforms): from what the host thread last published (Driver.Air) and the scene
// camera Prepare gets (PostPassFrame.View, FieldOfView, Aspect, TopDown). Skipped when there is no scene or no flash.
using System.Numerics;

namespace PZA.Skies.Meitou;

/// <summary>What the host thread hands the render thread each frame: the flash (already dimmed indoors for the hook, not for the air), the
/// strike's world direction, the look's gains, and the weather's fog and rain.</summary>
public sealed record AirState(float Flash, Vector3 Direction, float SkyGain, float AirGain, float Fog, float FogDistance, float Rain, float Cloud,
    float BoltDistance = 0f, float BoltSeed = 0f)
{
    public static readonly AirState Off = new(0f, Vector3.UnitY, 0f, 0f, 0f, 0f, 0f, 0f);
}

public readonly record struct AirUniforms(bool Skip, Vector4 Flash, Vector4 Dir, Vector4 Fog,
    Vector4 Up = default, Vector4 Bolt = default)
{
    public static readonly AirUniforms Skipped = new(true, default, default, default);
}

public static class AirMath
{
    /// <summary>How high the storm's clouds stand over the ground (world units): 900 m.</summary>
    public const float CloudBase = 9000f;

    public static AirUniforms For(AirState? s, Matrix4x4 view, float fov, float aspect, bool topDown, bool hasScene)
    {
        if (s is null || !hasScene || !(s.Flash > 0f) || !float.IsFinite(s.Flash)) return AirUniforms.Skipped;
        if (!float.IsFinite(fov) || fov < 0.01f || fov > 3.1f || !float.IsFinite(aspect) || aspect < 1e-3f || aspect > 1e3f) return AirUniforms.Skipped;
        var d = Vector3.TransformNormal(Safe(s.Direction), view);
        float len = d.Length();
        if (!float.IsFinite(len) || len < 1e-6f) return AirUniforms.Skipped;
        d /= len;
        var up = Vector3.TransformNormal(Vector3.UnitY, view);
        up = up.LengthSquared() > 1e-6f && float.IsFinite(up.LengthSquared()) ? Vector3.Normalize(up) : Vector3.UnitY;
        // a bolt right overhead has no line to draw: only the flash
        float away = float.IsFinite(s.BoltDistance) ? Math.Clamp(s.BoltDistance, 0f, 2e5f) : 0f;
        bool bolt = away >= 2000f && MathF.Abs(Vector3.Dot(d, up)) < 0.995f;
        // the weather's air in front of it, never all: lightning shines through rain
        float haze = s.FogDistance > 100f && float.IsFinite(s.FogDistance) ? Storm.Clamp01(s.Fog) * (1f - MathF.Exp(-1.2f * away / s.FogDistance)) : 0f;
        float rainAir = Math.Clamp(Storm.Clamp01(s.Rain / 100f) * 0.8f + Storm.Clamp01(s.Cloud) * 0.2f, 0f, 1f);
        float seed = float.IsFinite(s.BoltSeed) ? ((s.BoltSeed % 97f) + 97f) % 97f : 0f;
        return new AirUniforms(false,
            new Vector4(Math.Min(s.Flash, Flash.MaxFlash), Gain(s.SkyGain), Gain(s.AirGain), rainAir),
            new Vector4(d, topDown ? 1f : 0f),
            new Vector4(Storm.Clamp01(s.Fog), float.IsFinite(s.FogDistance) ? Math.Clamp(s.FogDistance, 0f, 1e6f) : 0f, MathF.Tan(fov * 0.5f), aspect),
            new Vector4(up, seed),
            bolt ? new Vector4(away, CloudBase / away, Math.Min(s.Flash, Flash.MaxFlash), 1f - 0.75f * haze) : default);
    }

    static float Gain(float g) => float.IsFinite(g) ? Math.Clamp(g, 0f, 2f) : 0f;

    static Vector3 Safe(Vector3 v)
    {
        float l = v.Length();
        return float.IsFinite(l) && l > 1e-6f ? v / l : Vector3.UnitY;
    }
}
