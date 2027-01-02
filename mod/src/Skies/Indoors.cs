// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// Is the camera over a building's inside? The same test the game's audio makes for its Indoors switch (MeitouClient 0.24.1:
// Audio/WorldAudio.cs: host.ActiveObjects?.InteriorUnder(pivot.X, pivot.Z), the indoor volume under the camera's target). Read by reflection:
// ModFrame._host -> GameHost.ActiveObjects (WorldObjectRenderer, internal) -> InteriorUnder(float x, float z) (InteriorVolume or null).
// A missing name switches the indoor dimming off with one log line (the flash then stays full indoors, as in 0.1.0).
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;

namespace PZA.Skies.Meitou;

public static class Indoors
{
    static readonly MemberPath s_objects = new("_host", "ActiveObjects");
    static Type? s_type;
    static Func<object, float, float, bool>? s_under;
    static string? s_said;

    /// <summary>Why the indoor test is off, or null while it works.</summary>
    public static string? Missing { get; private set; }

    /// <summary>True when the camera target is over a building's inside, false when not or when it cannot tell (never throws).</summary>
    public static bool At(object? frame, Vector3 target, Action<string>? log = null)
    {
        if (Missing is not null || !float.IsFinite(target.X) || !float.IsFinite(target.Z)) return false;
        object? objects = s_objects.Read(frame);
        if (s_objects.Missing is { } why) return Off(why, log);
        if (objects is null) return false;
        try
        {
            var t = objects.GetType();
            if (t != s_type)
            {
                s_type = t;
                s_under = Resolve(t);
            }
            if (s_under is null) return Off($"{t.Name}.InteriorUnder(float, float) missing", log);
            return s_under(objects, target.X, target.Z);
        }
        catch (Exception e)
        {
            return Off($"InteriorUnder threw {e.GetBaseException().GetType().Name}", log);
        }
    }

    /// <summary>Caches a typed null-check call for InteriorUnder so the per-frame test does not reflect or allocate an argument array.</summary>
    static Func<object, float, float, bool>? Resolve(Type t)
    {
        var method = t.GetMethod("InteriorUnder", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, [typeof(float), typeof(float)]);
        if (method is null || method.ReturnType == typeof(void) || method.ReturnType.IsByRef) return null;
        var objects = Expression.Parameter(typeof(object), "objects");
        var x = Expression.Parameter(typeof(float), "x");
        var z = Expression.Parameter(typeof(float), "z");
        var call = Expression.Call(Expression.Convert(objects, t), method, x, z);
        var body = method.ReturnType.IsValueType && Nullable.GetUnderlyingType(method.ReturnType) is null
            ? Expression.NotEqual(Expression.Convert(call, typeof(object)), Expression.Constant(null))
            : Expression.NotEqual(call, Expression.Constant(null, method.ReturnType));
        return Expression.Lambda<Func<object, float, float, bool>>(body, objects, x, z).Compile();
    }

    static bool Off(string why, Action<string>? log)
    {
        Missing = why;
        if (s_said != why) { s_said = why; log?.Invoke($"indoor test OFF: {why} (the flash stays full indoors)"); }
        return false;
    }

    public static void Reset() { Missing = null; s_said = null; s_type = null; s_under = null; }
}
