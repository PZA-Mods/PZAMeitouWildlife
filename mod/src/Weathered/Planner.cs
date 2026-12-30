// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// Which tints to draw this frame. Meitou keeps at most 256 glows and tints for ALL mods together (ModGlows.MaxGlowing), so we take at most
// MaxTargets: the player's characters first, then the nearest NPCs within reach of the camera (on a server: of any seat's characters), nearest
// first. No game types: fuzzed directly.
using System.Numerics;

namespace PZA.Weathered.Meitou;

public static class Planner
{
    /// <summary>Our share of Meitou's 256 glows and tints (others' glows, the kill cam's, keep the rest).</summary>
    public const int MaxTargets = 160;

    /// <summary>The smallest share worth a tint (the engine keeps the share in 7 bits: 1/127).</summary>
    public const float MinShare = 1f / 127f;

    /// <summary>One character: Key (1-based, the caller's index), whether it is the player's, where it is, its worn slots' tints.</summary>
    public sealed record Person(int Key, bool Player, Vector3 Position, IReadOnlyList<(Slot Slot, Vector3 Colour, float Share)> Slots);

    public readonly record struct Target(int Character, Slot Slot, Vector3 Colour, float Share);

    public static List<Target> Plan(IReadOnlyList<Person> people, Vector3 eye, float reach) => Plan(people, [eye], reach);

    /// <summary>
    /// The same plan round several eyes (a server's: every seat's characters): an NPC's distance is to the nearest eye. With one eye it is
    /// exactly the single-eye plan; with no finite eye only the players' characters are drawn.
    /// </summary>
    public static List<Target> Plan(IReadOnlyList<Person> people, IReadOnlyList<Vector3> eyes, float reach)
    {
        var plan = new List<Target>();
        if (!float.IsFinite(reach) || reach < 0f) reach = 0f;
        var ok = eyes.Where(Finite).Select(e => new Vector2(e.X, e.Z)).ToArray();
        var order = people
            .Select(p => (p, d: ok.Length > 0 && Finite(p.Position) ? ok.Min(e => Vector2.Distance(new(p.Position.X, p.Position.Z), e)) : float.PositiveInfinity))
            .Where(x => x.p.Player || x.d <= reach)
            .OrderBy(x => x.p.Player ? 0 : 1).ThenBy(x => x.d).ThenBy(x => x.p.Key);
        foreach (var (p, _) in order)
        {
            var done = new HashSet<Slot>();
            foreach (var (slot, colour, share) in p.Slots)
            {
                if (plan.Count >= MaxTargets) return plan;
                if (!done.Add(slot)) continue;
                if (!float.IsFinite(share) || share < MinShare) continue;
                var c = Vector3.Clamp(Finite(colour) ? colour : Vector3.Zero, Vector3.Zero, Vector3.One);
                plan.Add(new Target(p.Key, slot, c, Math.Min(share, Preset.MaxShare)));
            }
        }
        return plan;
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
