// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// The weather at the camera, read by reflection: Meitou has no public weather read for mods (ModFrame has none; plan doc section 1). The
// path, as MeitouClient 0.24.1 has it (src/Meitou.Game/Mods/ModFrame.cs, GameHost.cs, Rendering/Sky/WorldWeather.cs):
//   ModFrame._host (GameHost, private field) -> GameHost.ActiveWeather (WorldWeather?, internal property: the renderer's weather, else the
//   fallback) -> WorldWeather.State (WeatherState, public: Meitou.Data.World) -> Weather (WeatherDef), Strength, Rain, CloudDensity, and
//   Weather.Effects[i].Effect.Type (EffectType.PointLighting = the game's lightning).
// Each name is looked up once. When one is missing (a later Meitou renamed it) the reader says which in one log line and stays off: no
// lightning, nothing else changes. MemberPath is the generic walk (fuzzed: weather.reader).
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.World;

namespace PZA.Skies.Meitou;

/// <summary>A chain of field / property names from a root object, resolved once per root type; never throws.</summary>
public sealed class MemberPath
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    readonly string[] _names;
    // each step is resolved on the RUNTIME type of the object it reads (a field typed object or an interface still walks on), cached per step
    readonly Type?[] _types;
    readonly Func<object, object?>?[] _steps;

    public MemberPath(params string[] names)
    {
        _names = names;
        _types = new Type?[names.Length];
        _steps = new Func<object, object?>?[names.Length];
    }

    /// <summary>Why the last read did not resolve ("Type.member missing", "... threw X"), or null when it did (or met a null on the way).</summary>
    public string? Missing { get; private set; }

    /// <summary>The object at the end of the path, or null (a null on the way, a missing member, a getter that threw).</summary>
    public object? Read(object? root)
    {
        Missing = null;
        object? o = root;
        try
        {
            for (int i = 0; i < _names.Length && o is not null; i++)
            {
                var t = o.GetType();
                if (_types[i] != t)
                {
                    _steps[i] = Resolve(t, _names[i]);
                    _types[i] = t;
                }
                if (_steps[i] is not { } step)
                {
                    Missing = $"{t.Name}.{_names[i]} missing";
                    return null;
                }
                o = step(o);
            }
            return o;
        }
        catch (Exception e)
        {
            Missing = $"{string.Join(".", _names)} threw {e.GetBaseException().GetType().Name}";
            return null;
        }
    }

    static Func<object, object?>? Resolve(Type t, string name)
    {
        var f = Find(t, name, (ty, n) => ty.GetField(n, Any | BindingFlags.DeclaredOnly));
        if (f is not null) return f.GetValue;
        var p = Find(t, name, (ty, n) => ty.GetProperty(n, Any | BindingFlags.DeclaredOnly));
        if (p is not null && p.GetIndexParameters().Length == 0 && p.GetMethod is not null) return p.GetValue;
        return null;
    }

    // walk the base types too (DeclaredOnly per level keeps private members of bases reachable)
    static T? Find<T>(Type t, string name, Func<Type, string, T?> get) where T : class
    {
        for (Type? ty = t; ty is not null; ty = ty.BaseType)
        {
            try { if (get(ty, name) is { } m) return m; }
            catch (AmbiguousMatchException) { return null; }
        }
        return null;
    }
}

public static class WeatherReader
{
    static readonly MemberPath s_state = new("_host", "ActiveWeather", "State");
    static string? s_said;

    /// <summary>Why the reader is off, or null while it works.</summary>
    public static string? Missing { get; private set; }

    /// <summary>The weather at the camera from a ModFrame (public API on Meitou >=0.33.0; reflection fallback for mocks), or None.</summary>
    public static WeatherSample Read(object? frame, Action<string>? log = null)
    {
        if (Missing is not null) return WeatherSample.None;
        if (frame is global::Meitou.Modding.ModFrame mf)
        {
            try { return Sample(mf.Weather); }
            catch (Exception e) when (e is MissingMemberException or TypeLoadException or InvalidCastException)
            {
                return Off($"WeatherState read failed: {e.GetType().Name}: {e.Message}", log);
            }
        }
        object? state = s_state.Read(frame);
        if (s_state.Missing is { } why) return Off(why, log);
        if (state is null) return WeatherSample.None;   // no weather yet (title, loading): not a fault
        try { return Sample(state); }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException or InvalidCastException)
        {
            return Off($"WeatherState read failed: {e.GetType().Name}: {e.Message}", log);
        }
    }

    static WeatherSample Off(string why, Action<string>? log)
    {
        Missing = why;
        if (s_said != why) { s_said = why; log?.Invoke($"weather reader OFF: {why} (lightning stays off; a later Meitou renamed it)"); }
        return WeatherSample.None;
    }

    /// <summary>Forget a fault (the offline check and the fuzzer).</summary>
    public static void Reset() { Missing = null; s_said = null; }

    // kept apart so a renamed WeatherState member fails here (at this method's first call), where Read catches it
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeatherSample Sample(object o)
    {
        if (o is not WeatherState s) throw new InvalidCastException($"{o.GetType().FullName} is not Meitou.Data.World.WeatherState");
        bool lightning = false;
        var effects = s.Weather?.Effects;
        if (effects is not null)
            foreach (var e in effects)
                if (e?.Effect?.Type == EffectType.PointLighting) { lightning = true; break; }
        return FromValues(s.Weather?.Name ?? "", s.Strength, s.Rain, s.CloudDensity, lightning, s.FogEnabled, s.FogDistance);
    }

    /// <summary>The sample from raw values, cleaned: not a number -> 0, out of range -> clamped.</summary>
    public static WeatherSample FromValues(string? name, float strength, float rain, float cloud, bool lightning, float fog = 0f, float fogDistance = 0f) =>
        new(name ?? "", Storm.Clamp01(strength), float.IsFinite(rain) ? Math.Clamp(rain, 0f, 100f) : 0f, Storm.Clamp01(cloud), lightning,
            Storm.Clamp01(fog), float.IsFinite(fogDistance) ? Math.Clamp(fogDistance, 0f, 1e6f) : 0f);
}
