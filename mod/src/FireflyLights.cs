// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Real light from the swamp fireflies: the nearest few flies become small point lights in Meitou's own lamp pass, the way the lanterns
// characters carry do (docs/render-lights.md "Which lights": WorldFrame.UpdateLamps fills WorldLamps.Moving each frame, and
// CharacterRenderer.CollectLamps adds the carried lanterns to it). A postfix on CollectLamps appends ours, so the ground, the reeds and the
// people near a fly glow with its flash. Display only: the lamps are rebuilt every frame and never saved.
// WorldLight's constructor grew over Meitou's releases, so it is called by reflection with its parameters filled by name; a game without
// CollectLamps or a usable constructor keeps the glowing motes and casts no light (one log line says so).
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.World;

namespace PZA.Wildlife.Meitou;

public static class FireflyLights
{
    const int MaxPlacementIds = 512;

    static Func<Vector3, float, float, string, WorldLight>? s_factory;
    static readonly Dictionary<long, string> s_placementIds = [];
    public static MethodInfo? CollectLamps { get; private set; }
    public static string? Missing { get; private set; } = "not set up";

    /// <summary>Finds CharacterRenderer.CollectLamps(List of WorldLight) and WorldLight's longest constructor (every parameter must be one this
    /// file can fill); returns what is missing, or null.</summary>
    public static string? Resolve()
    {
        var renderer = AccessTools.TypeByName("Meitou.Game.Rendering.Characters.CharacterRenderer");
        CollectLamps = renderer is null ? null : AccessTools.Method(renderer, "CollectLamps", [typeof(List<WorldLight>)]);
        var ctor = typeof(WorldLight).GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
        var parameters = ctor?.GetParameters() ?? [];
        var unknown = new List<string>();
        var posParam = Expression.Parameter(typeof(Vector3), "position");
        var powerParam = Expression.Parameter(typeof(float), "power");
        var radiusParam = Expression.Parameter(typeof(float), "radius");
        var placementParam = Expression.Parameter(typeof(string), "placementId");
        var args = new Expression[parameters.Length];

        for (int i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            var expr = ArgExpression(p, posParam, powerParam, radiusParam, placementParam);
            if (expr is null) unknown.Add(p.Name ?? $"arg{i}");
            else args[i] = expr;
        }

        Missing = CollectLamps is null ? "CharacterRenderer.CollectLamps(List<WorldLight>)"
                : ctor is null ? "a WorldLight constructor"
                : unknown.Count > 0 ? "WorldLight parameters " + string.Join(", ", unknown)
                : null;
        s_factory = Missing is null
            ? Expression.Lambda<Func<Vector3, float, float, string, WorldLight>>(
                Expression.New(ctor!, args), posParam, powerParam, radiusParam, placementParam).Compile()
            : null;
        return Missing;
    }

    /// <summary>Render thread, once a frame (CollectLamps postfix): the nearest flies within reach of the eye, brightest light at the flash.</summary>
    public static void Add(List<WorldLight> into)
    {
        if (Missing is not null || s_factory is null || into is null || !Driver.Settings.Fireflies) return;
        var snap = Driver.Fireflies.Snapshot();
        if (snap.Length == 0) return;

        var eye = Driver.FireflyEye;
        if (!WildCore.Finite(eye)) return;
        float reach2 = FireflyPreset.LightReach * FireflyPreset.LightReach;

        // Keep only the nearest LightCount flies in a stack buffer to avoid per-frame LINQ/sorting allocations.
        Span<int> bestIdx = stackalloc int[FireflyPreset.LightCount];
        Span<float> bestDist2 = stackalloc float[FireflyPreset.LightCount];
        int count = 0;
        for (int i = 0; i < snap.Length; i++)
        {
            ref readonly var f = ref snap[i];
            if (!WildCore.Finite(f.Position) || f.Brightness <= 0) continue;
            float d2 = Vector3.DistanceSquared(f.Position, eye);
            if (d2 >= reach2) continue;

            int insertAt = count;
            if (count == FireflyPreset.LightCount)
            {
                if (d2 >= bestDist2[count - 1]) continue;
                insertAt = count - 1;
            }
            else
            {
                count++;
            }
            while (insertAt > 0 && d2 < bestDist2[insertAt - 1])
            {
                bestIdx[insertAt] = bestIdx[insertAt - 1];
                bestDist2[insertAt] = bestDist2[insertAt - 1];
                insertAt--;
            }
            bestIdx[insertAt] = i;
            bestDist2[insertAt] = d2;
        }

        int added = 0;
        for (int i = 0; i < count; i++)
        {
            ref readonly var f = ref snap[bestIdx[i]];
            float power = FireflyPreset.LightPower * f.Brightness;
            if (power < 0.005f) continue;
            into.Add(s_factory(f.Position, power, FireflyPreset.LightRadius, PlacementId(f.Id)));
            added++;
        }
        if (added > 0) Counters.Add("fireflies.lit");
    }

    static string PlacementId(long id)
    {
        if (s_placementIds.TryGetValue(id, out var cached)) return cached;
        if (s_placementIds.Count >= MaxPlacementIds) s_placementIds.Clear();
        string made = "pza.firefly/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        s_placementIds[id] = made;
        return made;
    }

    static readonly Vector3 Colour = new(0.75f, 1.0f, 0.30f);

    /// <summary>One constructor argument expression by its name (the record's own parameter names), or null for a name unknown here
    /// that has no default.</summary>
    static Expression? ArgExpression(ParameterInfo p, ParameterExpression pos, ParameterExpression power, ParameterExpression radius,
        ParameterExpression placementId) => p.Name?.ToLowerInvariant() switch
    {
        "position" => pos,
        "colour" or "color" => Expression.Constant(Colour, p.ParameterType),
        "intensity" or "power" => power,
        "radius" => radius,
        "type" => Expression.Constant(Enum.Parse(p.ParameterType, "Point"), p.ParameterType),
        "direction" => Expression.Constant(-Vector3.UnitY, p.ParameterType),
        "innerangle" or "outerangle" => Expression.Constant(0f, p.ParameterType),
        "falloff" => Expression.Constant(1f, p.ParameterType),
        "effect" => Expression.Constant(Enum.Parse(p.ParameterType, "None"), p.ParameterType),
        "rule" => Expression.Constant(Enum.Parse(p.ParameterType, "WhenBuildingOn"), p.ParameterType),
        "interior" => Expression.Constant(false, p.ParameterType),
        "floor" => Expression.Constant(0, p.ParameterType),
        "lightid" => Expression.Constant("pza.firefly", p.ParameterType),
        "buildingid" => Expression.Constant("", p.ParameterType),
        "placementid" => placementId,
        _ when p.HasDefaultValue => Expression.Constant(p.DefaultValue, p.ParameterType),
        _ => null,
    };
}
