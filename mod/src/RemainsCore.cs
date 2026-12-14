// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Skeletons, remains (user 2026-12-05, after Cosmosyn on Discord: "12 hours normal corpse -> 12 hour bones"): the game removes a corpse lying free
// 12 game hours after death, and a body drawn as bones goes with it. The remains keep drawing the bones where the body lay for more game hours
// (RemainsHours, default 12), as a drawing only: no character, nothing to loot, never saved, gone on a reload or when the area unloads.
// Pure rules (no game types): which corpses are watched, when one counts as "decayed" (removed by the 12-hour rule, not by its area unloading
// or anything else), how long the remains last, and a bounded book of both. The game link is BonesLook.cs.
namespace PZA.Wildlife.Meitou;

public static class RemainsPreset
{
    public const float MinHours = 0, MaxHours = 12, DefaultHours = 12;
    /// <summary>A corpse last seen at least this old (game hours) and then gone was removed by the 12-hour rule (the last drawing is up to a frame old).</summary>
    public const double DecayedAt = BonesPreset.CorpseHours - 0.05;
    public const int MaxTracked = 128, MaxRemains = 64;
}

public static class RemainsRules
{
    /// <summary>The setting held in 0..12 (NaN and junk give the default); 0 = the bones go with the body.</summary>
    public static float ClampHours(float hours) =>
        float.IsFinite(hours) ? Math.Clamp(hours, RemainsPreset.MinHours, RemainsPreset.MaxHours) : RemainsPreset.DefaultHours;

    /// <summary>The corpse was old enough, when last drawn, to have been removed by the game's 12-hour rule.</summary>
    public static bool Decayed(double ageHours) => double.IsFinite(ageHours) && ageHours >= RemainsPreset.DecayedAt;

    /// <summary>The remains made at <paramref name="start"/> (a tick) are over: the setting is 0, the clock ran backwards (a load), or the hours passed.</summary>
    public static bool Expired(long tick, long start, double tickSeconds, float hours)
    {
        if (ClampHours(hours) <= 0 || tick < start || !double.IsFinite(tickSeconds) || tickSeconds <= 0) return true;
        return (tick - start) * tickSeconds / BonesPreset.SecondsPerGameHour >= ClampHours(hours);
    }
}

/// <summary>The corpses drawn as bones (watched) and the remains they leave when the game removes them, both bounded.</summary>
public sealed class RemainsBook<T> where T : class
{
    readonly Dictionary<long, (T Payload, double Age)> _tracked = [];
    readonly Dictionary<long, (T Payload, long Start)> _remains = [];
    readonly List<long> _scratch = [];

    public int TrackedCount => _tracked.Count;
    public int RemainsCount => _remains.Count;

    public void Reset()
    {
        _tracked.Clear();
        _remains.Clear();
    }

    /// <summary>A corpse drawn as bones this frame (its last look, and its age in game hours).</summary>
    public void Seen(long key, T payload, double ageHours)
    {
        if (!_tracked.ContainsKey(key) && _tracked.Count >= RemainsPreset.MaxTracked) return;
        _tracked[key] = (payload, ageHours);
        _remains.Remove(key);   // drawn as a body again: no remains of it
    }

    /// <summary>
    /// After the frame's <see cref="Seen"/> calls. A watched corpse not drawn this frame and <paramref name="gone"/> (no longer in the world) that
    /// had decayed becomes remains at <paramref name="tick"/>; one gone before that (its area unloaded, a bug) is forgotten. Remains end by
    /// <see cref="RemainsRules.Expired"/> or when <paramref name="wanted"/> says no (its area unloaded).
    /// </summary>
    public void Step(long tick, double tickSeconds, float hours, HashSet<long> seenNow, Func<long, T, bool> gone, Func<long, T, bool> wanted)
    {
        if (RemainsRules.ClampHours(hours) <= 0)
        {
            Reset();
            return;
        }
        _scratch.Clear();
        foreach (var (key, (payload, age)) in _tracked)
        {
            if (seenNow.Contains(key) || !gone(key, payload)) continue;
            _scratch.Add(key);
            if (RemainsRules.Decayed(age) && _remains.Count < RemainsPreset.MaxRemains) _remains[key] = (payload, tick);
        }
        foreach (long key in _scratch) _tracked.Remove(key);
        _scratch.Clear();
        foreach (var (key, (payload, start)) in _remains)
            if (RemainsRules.Expired(tick, start, tickSeconds, hours) || !wanted(key, payload)) _scratch.Add(key);
        foreach (long key in _scratch) _remains.Remove(key);
    }

    /// <summary>The remains to draw now.</summary>
    public IEnumerable<(long Key, T Payload)> Active()
    {
        foreach (var (key, (payload, _)) in _remains) yield return (key, payload);
    }

    public bool IsRemains(long key) => _remains.ContainsKey(key);
}
