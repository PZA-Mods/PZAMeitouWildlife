// PZA's Campfire & Rest Rituals for Meitou. Author: PZA. Licence: GPLv3 or later.
// Pure, deterministic math and content helpers for campfire detection, ring seating,
// cozy time/weather checks, multi-harmonic firelight flicker, and wasteland campfire banter.
using System.Numerics;

namespace PZA.Campfire.Meitou;

/// <summary>Snapshot of one active campfire in the world.</summary>
public readonly record struct CampfireView(string BuildingId, Vector3 Position, int CampersNearby);

/// <summary>Snapshot of one character currently resting/warming by a campfire.</summary>
public readonly record struct CamperView(
    long RenderKey,
    int Slot,
    string Name,
    Vector3 Position,
    Vector3 FirePosition,
    float RestSeconds,
    float WarmthLevel);

/// <summary>Pure deterministic helpers for PZA's Campfire &amp; Rest Rituals.</summary>
public static class CampfireMath
{
    /// <summary>Default radius (world units; 10 units ≈ 1m) within which idle characters count as warming by a campfire.</summary>
    public const float WarmRadius = 62f;

    /// <summary>Default cozy ring radius when gathering squadmates around a campfire.</summary>
    public const float GatherRingRadius = 26f;

    /// <summary>Seconds of resting by a fire to reach full Warmed comfort (1.0).</summary>
    public const float FullWarmthSeconds = 45f;

    static readonly string[] s_campfireTokens =
    [
        "campfire", "camp fire", "camp_fire", "firepit", "fire pit", "bonfire", "brazier", "hearth"
    ];

    static readonly string[] s_generalBanter =
    [
        "Keep the embers up. The night out here bites.",
        "Better than chewing dry gristle in the dark.",
        "Anyone else hear something moving past the ridge?",
        "First watch is yours. Wake me if the wind turns.",
        "My boots are half sand and half rust.",
        "You smell that? Almost like real cooked meat.",
        "Don't let the fire die before dawn.",
        "Quiet night... too quiet for this stretch of wasteland."
    ];

    static readonly string[] s_rainBanter =
    [
        "Rain's trying to kill the fire. Throw another scrap on.",
        "Good thing we lit this before the clouds rolled in.",
        "Nothing worse than wet rags and cold ash.",
        "Stay close to the coals till this storm passes."
    ];

    static readonly string[] s_swampBanter =
    [
        "Smoke keeps the blood spiders back. Mostly.",
        "Mud in my pack, mud in my boots, mud in the stew.",
        "Don't wander past the firelight in the Swamp."
    ];

    static readonly string[] s_desertBanter =
    [
        "Freezing at midnight, roasting by noon. Classic desert.",
        "Shake the sand out of your bedroll before you lie down.",
        "Stars are sharp tonight over the dunes."
    ];

    /// <summary>Returns true if a building's name or record id looks like a campfire/brazier/hearth.</summary>
    public static bool IsCampfireBuilding(string? name, string? record)
    {
        if (!string.IsNullOrEmpty(name))
        {
            for (int i = 0; i < s_campfireTokens.Length; i++)
                if (name.Contains(s_campfireTokens[i], StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        if (!string.IsNullOrEmpty(record))
        {
            for (int i = 0; i < s_campfireTokens.Length; i++)
                if (record.Contains(s_campfireTokens[i], StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        return false;
    }

    /// <summary>
    /// Picks a deterministic NODE_USE building record id (smallest under <see cref="StringComparer.Ordinal"/>)
    /// regardless of the enumeration order of <paramref name="candidateIds"/>.
    /// </summary>
    public static string? PickUseNodeId(IEnumerable<string> candidateIds)
    {
        string? best = null;
        foreach (var id in candidateIds)
        {
            if (string.IsNullOrEmpty(id)) continue;
            if (best is null || string.CompareOrdinal(id, best) < 0)
                best = id;
        }
        return best;
    }

    /// <summary>True when it's dusk/night (18:00–06:59), raining, or cozy mode is allowed all day.</summary>
    public static bool IsCozyTime(int hour, bool raining, bool nightAndRainOnly)
    {
        if (!nightAndRainOnly) return true;
        if (raining) return true;
        int h = ((hour % 24) + 24) % 24;
        return h >= 18 || h <= 6;
    }

    /// <summary>
    /// Computes an organic seat position on a ring around <paramref name="firePos"/> and the facing yaw toward the flames.
    /// </summary>
    public static (Vector3 SeatPos, float FacingYaw) ComputeRingSeat(Vector3 firePos, int seatIndex, int totalSeats, float radius = GatherRingRadius)
    {
        int n = Math.Max(1, totalSeats);
        int idx = ((seatIndex % n) + n) % n;
        float baseAngle = (MathF.Tau * idx) / n;
        // Deterministic subtle organic offset so the circle feels natural, not robotic
        float jitterAngle = (((idx * 2654435761u) % 100u) / 100f - 0.5f) * (0.30f / MathF.Sqrt(n));
        float jitterRadius = ((((idx + 7) * 2246822519u) % 100u) / 100f - 0.5f) * 3.5f;
        float angle = baseAngle + jitterAngle;
        float r = MathF.Max(14f, radius + jitterRadius);

        var seat = new Vector3(firePos.X + MathF.Cos(angle) * r, firePos.Y, firePos.Z + MathF.Sin(angle) * r);
        float yawToFire = MathF.Atan2(firePos.X - seat.X, firePos.Z - seat.Z);
        return (seat, yawToFire);
    }

    /// <summary>Smooth multi-harmonic firelight flicker factor in [0.76..1.18].</summary>
    public static float FlickerFactor(double seconds, int fireHash)
    {
        double phase = (fireHash & 0xFFFF) * 0.0137;
        double t = seconds + phase;
        float wave =
            0.50f * MathF.Sin((float)(t * 5.3)) +
            0.30f * MathF.Sin((float)(t * 11.7 + 1.1)) +
            0.20f * MathF.Sin((float)(t * 21.1 + 2.7));
        return Math.Clamp(0.97f + wave * 0.21f, 0.76f, 1.18f);
    }

    /// <summary>Warmth comfort level [0..1] from seconds spent resting by a fire.</summary>
    public static float WarmthProgress(float restSeconds) =>
        Math.Clamp(restSeconds / FullWarmthSeconds, 0f, 1f);

    /// <summary>Picks a deterministic atmospheric wasteland campfire banter line for the current region and weather.</summary>
    public static string PickBanter(string? region, bool raining, uint hash)
    {
        if (raining && (hash % 100u) < 65u)
            return s_rainBanter[hash % (uint)s_rainBanter.Length];

        if (!string.IsNullOrEmpty(region))
        {
            if (region.Contains("Swamp", StringComparison.OrdinalIgnoreCase) || region.Contains("Wetland", StringComparison.OrdinalIgnoreCase))
                if ((hash % 100u) < 60u)
                    return s_swampBanter[hash % (uint)s_swampBanter.Length];

            if (region.Contains("Desert", StringComparison.OrdinalIgnoreCase) || region.Contains("Dune", StringComparison.OrdinalIgnoreCase)
                || region.Contains("Heng", StringComparison.OrdinalIgnoreCase) || region.Contains("Stoat", StringComparison.OrdinalIgnoreCase))
                if ((hash % 100u) < 55u)
                    return s_desertBanter[hash % (uint)s_desertBanter.Length];
        }

        return s_generalBanter[hash % (uint)s_generalBanter.Length];
    }
}
