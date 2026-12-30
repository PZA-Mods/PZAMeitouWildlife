// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The patchy look: what mod/dirt.glsl reads for one worn item (four floats), and the water line. No game types: fuzzed directly.
using System.Numerics;

namespace PZA.Weathered.Meitou;

public static class Patches
{
    /// <summary>One worn item's value for one character.</summary>
    public readonly record struct Item(int Person, Slot Slot, Vector4 Value);

    /// <summary>World and mesh units per metre.</summary>
    public const float UnitsPerMetre = 10f;

    /// <summary>The water line's height travels in steps of this many mesh units (8 mm), one byte.</summary>
    public const float LineStep = 0.08f;

    /// <summary>Hats and backpacks hang on a bone, so their mesh has no height above the feet: they get no water line.</summary>
    public static bool HasLine(Slot s) => s is not (Slot.Hat or Slot.Backpack);

    /// <summary>
    /// The shader's value for <paramref name="w"/> in <paramref name="slot"/> under <paramref name="p"/>; zero for a clean item. The item
    /// keeps the average wear x, the washed share of its band L and the gap between the parts above and below: above = x + gap L,
    /// below = above - gap (docs/maths.md "The water line").
    /// </summary>
    public static Vector4 Value(in Wear w, Slot slot, Preset p, byte seed)
    {
        if (!w.Valid) return default;
        float line = HasLine(slot) ? WearCore.Unit(w.Line) : 0f;
        float dustCap = WearCore.Unit(p.DustCap), grimeCap = WearCore.Unit(p.GrimeCap);
        float dustHi = WearCore.Unit(w.Dust + WearCore.Unit(w.GapDust) * line), grimeHi = WearCore.Unit(w.Grime + WearCore.Unit(w.GapGrime) * line);
        float dustLo = line > 0f ? WearCore.Unit(dustHi - WearCore.Unit(w.GapDust)) : dustHi;
        float grimeLo = line > 0f ? WearCore.Unit(grimeHi - WearCore.Unit(w.GapGrime)) : grimeHi;
        uint a = Byte(dustHi * dustCap) | Byte(dustLo * dustCap) << 8 | Byte(grimeHi * grimeCap) << 16;
        uint low = Byte(grimeLo * grimeCap) | Byte(w.Fade * WearCore.Unit(p.FadeCap)) << 8;
        if (a == 0 && low == 0) return default;
        uint colour = Byte(w.DustColour.X) | Byte(w.DustColour.Y) << 8 | Byte(w.DustColour.Z) << 16;
        uint height = 0;
        if (line > 0f)
        {
            var (lo, hi) = Rates.Band(slot);
            height = Math.Clamp((uint)MathF.Round((lo + (hi - lo) * line) * UnitsPerMetre / LineStep), 1u, 255u);
        }
        uint streak = (uint)MathF.Round(WearCore.Unit(w.Streak) * 31f);
        uint rest = height | Byte(w.Wet) << 8 | streak << 16 | ((uint)slot & 7u) << 21;   // 24 bits: a float holds them exactly
        return new Vector4(a, low | (uint)seed << 16, colour, rest);
    }

    static uint Byte(float v) => (uint)MathF.Round(WearCore.Unit(v) * 255f);
}
