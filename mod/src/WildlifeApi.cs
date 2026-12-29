// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// WildlifeApi (0.16.0): the birds for another mod to shoot at, agreed with PZA's Air Combat (the user: "I want to demo shooting birds out of
// the sky with this"). Found by type name: neither mod references the other. Every call is for the host thread. The game's birds live on its
// bird thread, so Birds() hands out a copy the driver makes on each bird step (one step stale, about 1/30 s); Hit() is queued and applied on
// the next bird step to the birds' places then (Driver.ApplyHits): each bird within the radius goes limp, tumbles down (WildCore's Shot
// phase), lies a while and is handed back to the game out of sight. TakeDowned() gives the birds that have come down since the last call.
// Display only: nothing here is simulated or saved. Off (Birds at carrion off, or no birds near): Birds gives nothing, Hit returns 0.
using System.Numerics;

namespace PZA.Wildlife.Meitou;

public static class WildlifeApi
{
    /// <summary>The contract's version: Birds, Hit, TakeDowned as below.</summary>
    public const int Version = 1;
    /// <summary>The most hits waiting for the next bird step, the largest radius taken (units: 50 m), the most downed birds kept for TakeDowned.</summary>
    public const int MaxHits = 32, MaxDowned = 256;
    public const float MaxRadius = 500;

    static volatile (long Id, Vector3 Position, Vector3 Velocity)[] s_birds = [];
    static readonly object s_lock = new();
    static readonly List<(Vector3 At, float Radius)> s_emptyHits = [];
    static readonly List<(Vector3 At, float Radius)> s_hits = [];
    static readonly List<(long Id, Vector3 At)> s_downed = [];
    static volatile bool s_on = true;

    /// <summary>The birds in the air near the camera, as of the last bird step: id (Meitou's bird id), place and velocity (units, units/s).</summary>
    public static void Birds(List<(long Id, Vector3 Position, Vector3 Velocity)> into)
    {
        if (into is null || !s_on) return;
        into.AddRange(s_birds);
    }

    /// <summary>A burst at <paramref name="at"/>: every bird within <paramref name="radius"/> (units, at most MaxRadius) is knocked out of the air
    /// on the next bird step. Returns how many birds were within it in the last copy (an estimate); 0 when off, not finite, or the queue is full.</summary>
    public static int Hit(Vector3 at, float radius)
    {
        if (!s_on || !WildCore.Finite(at) || !float.IsFinite(radius) || radius <= 0) return 0;
        radius = MathF.Min(radius, MaxRadius);
        lock (s_lock)
        {
            if (s_hits.Count >= MaxHits)
            {
                Counters.Add("api.hit_dropped");
                return 0;
            }
            s_hits.Add((at, radius));
        }
        Counters.Add("api.hit");
        return Within(s_birds, at, radius);
    }

    /// <summary>The birds that came down since the last call: id and where they hit the ground.</summary>
    public static void TakeDowned(List<(long Id, Vector3 At)> into)
    {
        if (into is null) return;
        lock (s_lock)
        {
            into.AddRange(s_downed);
            s_downed.Clear();
        }
    }

    #region Wildlife's side

    /// <summary>How many of <paramref name="birds"/> are within <paramref name="radius"/> of <paramref name="at"/> (3D).</summary>
    public static int Within(IReadOnlyList<(long Id, Vector3 Position, Vector3 Velocity)> birds, Vector3 at, float radius)
    {
        float r2 = radius * radius;
        int n = 0;
        foreach (var b in birds)
            if (WildCore.Finite(b.Position) && Vector3.DistanceSquared(b.Position, at) <= r2) n++;
        return n;
    }

    /// <summary>The driver's copy of the birds after a bird step (bird thread).</summary>
    public static void Publish((long, Vector3, Vector3)[] birds) => s_birds = birds;

    /// <summary>On or off with Birds at carrion: off clears the copy and the waiting hits.</summary>
    public static bool On
    {
        get => s_on;
        set
        {
            s_on = value;
            if (value) return;
            s_birds = [];
            lock (s_lock) s_hits.Clear();
        }
    }

    /// <summary>The hits waiting (bird thread, once a step).</summary>
    public static List<(Vector3 At, float Radius)> TakeHits()
    {
        lock (s_lock)
        {
            if (s_hits.Count == 0) return s_emptyHits;
            var taken = new List<(Vector3, float)>(s_hits);
            s_hits.Clear();
            return taken;
        }
    }

    /// <summary>A shot bird reached the ground (bird thread).</summary>
    public static void NoteDown(long id, Vector3 at)
    {
        lock (s_lock)
        {
            if (s_downed.Count >= MaxDowned) s_downed.RemoveAt(0);
            s_downed.Add((id, at));
        }
        Counters.Add("api.downed");
    }

    /// <summary>Clears everything (a new world, the check).</summary>
    public static void Reset()
    {
        s_birds = [];
        lock (s_lock)
        {
            s_hits.Clear();
            s_downed.Clear();
        }
    }

    #endregion
}
