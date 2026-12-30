// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The wear rules, with no game types in them (so the fuzz harness and the offline check drive them directly). Maths and its checks:
// docs/maths.md. Every channel follows dx/dt = a (1 - x) - b x over a step with constant rates, solved exactly:
//     x(t + h) = x_inf + (x - x_inf) e^{-(a + b) h},   x_inf = a / (a + b)
// so one step of h hours and two of h/2 give the same wear (step-size free; fuzz target wear.split).
using System.Numerics;

namespace PZA.Weathered.Meitou;

/// <summary>The ground a character walks on, as the dust it kicks up (from the game's ground types, GameRead.GroundOf).</summary>
public enum Ground : byte { None, Sand, Ash, Dirt, Rock, Grass, Swamp, Floor }

/// <summary>The worn slots we weather (the game's AttachSlot, mapped in GameRead.SlotOf). Order = save order; never renumber.</summary>
public enum Slot : byte { Hat, Body, Shirt, Legs, Boots, Belt, Backpack, Other }

/// <summary>What a character went through during one step (filled by GameRead from the world, or by the fuzz harness).</summary>
public struct Exposure
{
    public Ground Ground;
    /// <summary>0 standing, 1 walking, 1.6 running (MoveOf).</summary>
    public float Move;
    /// <summary>Dust storm strength reaching the character, after its worn weather protection (0..1).</summary>
    public float Storm;
    /// <summary>The weather's wetness reaching the character (0 indoors, 0..1).</summary>
    public float Rain;
    /// <summary>Water depth over the character's feet in metres (0 dry; large while swimming).</summary>
    public float Wade;
    public bool Indoors;
    /// <summary>In a bed (resting, sleeping, healing).</summary>
    public bool Resting;
    /// <summary>Hits taken in this step (each splashes and scuffs, Preset.HitGrime).</summary>
    public int Hits;
    /// <summary>Outdoors under the sun (daytime, not indoors): the slow fade.</summary>
    public bool Sun;
}

/// <summary>One worn item's wear: dust on it, grime in it, sun fade of it (each 0..1) and the dust's colour.</summary>
public struct Wear
{
    public float Dust, Grime, Fade;
    public Vector3 DustColour;
    /// <summary>
    /// This wading spell only (never saved): the share of the item the water has washed so far, for dust and for grime (0..1). Water
    /// washes an item up to the depth waded (Rates.Submerged), so a knee-deep wade cleans the boots and the lower legs, not the coat.
    /// Back to 0 when the item is out of the water.
    /// </summary>
    public float WashedDust, WashedGrime;
    /// <summary>
    /// The water line, for the patchy look (never saved): the share of the item's band below it, and how much less dust and grime lies
    /// below than above. It stays after the water and fades as new dirt covers it (docs/maths.md "The water line").
    /// </summary>
    public float Line, GapDust, GapGrime;
    /// <summary>How fresh the mud is (1 just trodden in: dark and shiny, 0 dry), and how streaked the rain left the dust (0..1). Drawn only, never saved.</summary>
    public float Wet, Streak;

    public static Wear Clean => new() { DustColour = Rates.GroundColour(Ground.Dirt) };

    public readonly bool Valid => Ok(Dust) && Ok(Grime) && Ok(Fade)
        && Ok(DustColour.X) && Ok(DustColour.Y) && Ok(DustColour.Z);

    static bool Ok(float v) => float.IsFinite(v) && v >= 0f && v <= 1f;
}

/// <summary>The rates (per game hour) and slot tables. Numbers chosen so the look reads at Kenshi's zoom: docs/design.md "Rates".</summary>
public static class Rates
{
    /// <summary>Dust picked up per game hour of walking on each ground (Sand fills about half in 3.5 h of walking).</summary>
    public static float DustGain(Ground g) => g switch
    {
        Ground.Sand => 0.20f,
        Ground.Ash => 0.18f,
        Ground.Dirt => 0.10f,
        Ground.Rock => 0.05f,
        Ground.Grass => 0.03f,
        _ => 0f,          // Swamp gives mud (grime), a floor gives nothing, None: unknown
    };

    /// <summary>Mud per game hour of walking (the Swamp's wet ground soils the boots and legs).</summary>
    public static float MudGain(Ground g) => g == Ground.Swamp ? 0.12f : 0f;

    /// <summary>The dust's colour on each ground (linear-ish albedo the tint blends towards).</summary>
    public static Vector3 GroundColour(Ground g) => g switch
    {
        Ground.Sand => new(0.66f, 0.55f, 0.40f),
        Ground.Ash => new(0.42f, 0.41f, 0.40f),
        Ground.Dirt => new(0.45f, 0.36f, 0.27f),
        Ground.Rock => new(0.52f, 0.49f, 0.45f),
        Ground.Grass => new(0.40f, 0.38f, 0.28f),
        Ground.Swamp => new(0.25f, 0.22f, 0.16f),
        _ => new(0.50f, 0.44f, 0.36f),
    };

    /// <summary>How much of the ground's dust reaches a slot (the feet kick it up).</summary>
    public static float KickUp(Slot s) => s switch
    {
        Slot.Boots => 1.0f,
        Slot.Legs => 0.75f,
        Slot.Belt => 0.5f,
        Slot.Backpack => 0.45f,
        Slot.Body or Slot.Shirt => 0.4f,
        Slot.Hat => 0.25f,
        _ => 0.4f,
    };

    /// <summary>How much of a dust storm a slot catches (it hits everything; the boots least, the coat most).</summary>
    public static float StormCatch(Slot s) => s switch
    {
        Slot.Body or Slot.Backpack => 1.0f,
        Slot.Hat or Slot.Legs or Slot.Shirt => 0.9f,
        Slot.Boots => 0.8f,
        _ => 0.9f,
    };

    /// <summary>The height band (m above the feet) a slot's item covers: its lowest and highest point on a standing person.</summary>
    public static (float Low, float High) Band(Slot s) => s switch
    {
        Slot.Boots => (0f, 0.25f),
        Slot.Legs => (0.05f, 1.0f),
        Slot.Belt => (0.85f, 1.1f),
        Slot.Body => (0.45f, 1.55f),
        Slot.Shirt => (0.95f, 1.55f),
        Slot.Backpack => (0.95f, 1.6f),
        Slot.Hat => (1.55f, 1.85f),
        _ => (0.5f, 1.5f),
    };

    /// <summary>
    /// The share of a slot's item under water <paramref name="depth"/> m deep: 0 above its band, 1 below it, linear in between (user
    /// 2026-12-05: "wading into water will clean up to the level that you dipped in"). The game says only dry / shallow / waist / deep
    /// (CharacterCold.WaterState: 0, 0.3, 0.95, 2.0 m here): shallow washes the boots and a quarter of the legs, waist deep the legs, half
    /// the coat and the belt, deep everything.
    /// </summary>
    public static float Submerged(Slot s, float depth)
    {
        if (!float.IsFinite(depth) || depth <= 0f) return 0f;
        var (lo, hi) = Band(s);
        return Math.Clamp((depth - lo) / (hi - lo), 0f, 1f);
    }

    public const float StormGain = 1.6f;      // a full dust storm: half the dust in about 25 game minutes
    public const float DustShake = 0.02f;     // dust falls off by itself (35 h half-life)
    public const float DustIndoors = 0.05f;   // shaken off indoors
    public const float DustRest = 0.15f;      // and in bed
    public const float RainWash = 0.6f;       // full rain: half the dust gone in about 70 game minutes
    public const float WaterWash = 20f;       // under water: gone in minutes
    public const float SweatGain = 0.004f;    // grime from being worn outdoors on the move (about 7 game days to a third)
    public const float GrimeRest = 0.04f;     // grime eased in bed (a wash, a night's rest: 17 h half-life)
    public const float GrimeRain = 0.05f;
    public const float GrimeWater = 1.5f;     // soaked: half the grime in 30 game minutes
    public const float HitGrime = 0.03f;      // one hit taken: blood, sweat and scuffs (Meitou draws the blood itself)
    public const float SunFade = 0.0015f;     // sun fade: about 19 game days of daylight to a quarter; only a new item undoes it
    public const float MudWet = 12f;          // trodden in the Swamp: fresh mud within minutes
    public const float MudDry = 3f;           // and dry in about a game hour, unless it rains
    public const float RainStreak = 4f;       // full rain draws its streaks in about 15 game minutes, long before the dust is gone
    public const float StreakFade = 0.1f;     // they blur by themselves over a night, and sooner under new dust
    public const float MaxHours = 48f;        // longest step taken (a skipped stretch: sleeping, a load); longer steps are cut to it
}

/// <summary>The ready-made looks (user rule: ship named presets, no sliders). Caps = the most each channel may tint.</summary>
public sealed record Preset(string Name, float Speed, float DustCap, float GrimeCap, float FadeCap)
{
    // 0.2.0 (user 2026-12-05 after playing 0.1.0: "a bit too much and can tone down a bit"): every cap about a third lower
    public static readonly Preset RoadWorn = new("Road-Worn", 1.0f, 0.36f, 0.26f, 0.18f);
    public static readonly Preset LightDust = new("Light Dust", 0.7f, 0.22f, 0.16f, 0.11f);
    public static readonly Preset Wasteland = new("Wasteland", 1.6f, 0.50f, 0.36f, 0.26f);
    public static readonly Preset[] All = [RoadWorn, LightDust, Wasteland];

    public static Preset Named(string? name) => All.FirstOrDefault(p => p.Name == name) ?? RoadWorn;

    /// <summary>Grime's colour (sweat, soot, old blood) and the sun fade's (bleached cloth).</summary>
    public static readonly Vector3 GrimeColour = new(0.16f, 0.13f, 0.10f);
    public static readonly Vector3 FadeColour = new(0.78f, 0.76f, 0.70f);

    /// <summary>The most a tint may move a texel towards its colour (the engine takes 0..1; we never cover the item).</summary>
    public const float MaxShare = 0.45f;
}

public static class WearCore
{
    /// <summary>Clamps to 0..1; NaN becomes 0.</summary>
    public static float Unit(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : (v > 0 ? 1f : 0f);

    static float Pos(float v) => float.IsFinite(v) && v > 0 ? v : 0f;

    /// <summary>The exact solution of dx/dt = a (1 - x) - b x over h (rates per hour, h in hours).</summary>
    public static float Relax(float x, float a, float b, float h)
    {
        x = Unit(x);
        a = Pos(a);
        b = Pos(b);
        h = Pos(h);
        float k = a + b;
        if (k <= 0f || h <= 0f) return x;
        float inf = a / k;
        return Unit(inf + (x - inf) * MathF.Exp(-k * h));
    }

    /// <summary>
    /// One step of <paramref name="hours"/> game hours for one worn item in <paramref name="slot"/>. Pure: the same inputs give the same wear.
    /// <paramref name="count"/> is told each rule that acted (adversarial method: a rule that never fires is a failed test).
    /// </summary>
    public static Wear Step(Wear w, in Exposure e, Slot slot, float hours, Preset p, Action<string>? count = null)
    {
        if (!w.Valid) { w = Wear.Clean; count?.Invoke("repair.invalid"); }
        float h = Math.Min(Pos(hours), Rates.MaxHours);
        if (h <= 0f) return w;
        float speed = Pos(p.Speed);
        float move = Math.Clamp(Pos(e.Move), 0f, 2f);
        float storm = Unit(e.Storm);
        float rain = e.Indoors ? 0f : Unit(e.Rain);
        float sub = Rates.Submerged(slot, e.Wade);
        int hits = Math.Clamp(e.Hits, 0, 1000);

        // water: washes the submerged share of the item. Per channel the washed share g moves to the submerged share f,
        // g' = f + (g - f) e^{-W h}, and the wear left keeps the dry part: x' = x (1 - g') / (1 - g) (docs/maths.md "Wading").
        float wD = Unit(w.WashedDust), wG = Unit(w.WashedGrime);
        float dust0 = w.Dust, grime0 = w.Grime;
        if (sub > 0f)
        {
            (dust0, wD) = Wash(dust0, wD, sub, Rates.WaterWash, h);
            (grime0, wG) = Wash(grime0, wG, sub, Rates.GrimeWater, h);
            count?.Invoke("wash.water");
            if (sub < 1f) count?.Invoke("wash.partial");
        }
        else
        {
            wD = wG = 0f;   // out of the water: the next wade starts a new spell
        }

        // dust: kicked up by walking (none indoors), blown in by a storm; shaken off, washed by rain and water
        float walk = e.Indoors ? 0f : Rates.DustGain(e.Ground) * Rates.KickUp(slot) * move;
        float blown = e.Indoors ? 0f : Rates.StormGain * Rates.StormCatch(slot) * storm;
        float dustIn = speed * (walk + blown);
        float dustOut = Rates.DustShake + (e.Indoors ? Rates.DustIndoors : 0f) + (e.Resting ? Rates.DustRest : 0f)
                        + Rates.RainWash * rain;
        float dust = Relax(dust0, dustIn, dustOut, h);
        // the part above the water line goes on as a dry item would
        float line0 = Unit(w.Line);
        float dustHi = Relax(Unit(w.Dust + Unit(w.GapDust) * line0), dustIn, dustOut, h);
        if (walk > 0f) count?.Invoke("dust.walk");
        if (blown > 0f) count?.Invoke("dust.storm");
        if (rain > 0f) count?.Invoke("wash.rain");

        // the dust's colour: the new deposit (what the gain added over what the old dust kept) mixes in the ground's colour
        var colour = w.DustColour;
        if (dust > w.Dust && dust > 0f)
        {
            var c = blown > walk ? Rates.GroundColour(Ground.Sand) : Rates.GroundColour(e.Ground);
            float share = (dust - w.Dust) / dust;
            colour = Vector3.Clamp(Vector3.Lerp(colour, c, share), Vector3.Zero, Vector3.One);
        }

        // grime: sweat on the move outdoors, the Swamp's mud on the low slots; eased in bed, by rain and soaking. Hits add on top.
        float sweat = !e.Indoors && move > 0f ? Rates.SweatGain * move : 0f;
        float mud = e.Indoors ? 0f : Rates.MudGain(e.Ground) * Rates.KickUp(slot) * move;
        float grimeIn = speed * (sweat + mud);
        float grimeOut = (e.Resting ? Rates.GrimeRest : 0f) + Rates.GrimeRain * rain;
        float grime = Relax(grime0, grimeIn, grimeOut, h);
        float grimeHi = Relax(Unit(w.Grime + Unit(w.GapGrime) * line0), grimeIn, grimeOut, h);
        if (mud > 0f) count?.Invoke("grime.mud");
        if (e.Resting) count?.Invoke("clean.rest");
        if (hits > 0 && slot != Slot.Hat && slot != Slot.Backpack)
        {
            // n hits each take HitGrime of the clean part: 1 - (1 - g)(1 - k)^n, in any order
            float spared = MathF.Pow(1f - Math.Min(1f, Rates.HitGrime * speed), hits);
            grime = Unit(1f - (1f - grime) * spared);
            grimeHi = Unit(1f - (1f - grimeHi) * spared);
            count?.Invoke("grime.hit");
        }

        // fade: the sun, slowly, only outdoors; nothing takes it back but a new item
        float fade = e.Sun && !e.Indoors ? Relax(w.Fade, speed * Rates.SunFade, 0f, h) : w.Fade;
        if (fade > w.Fade) count?.Invoke("fade.sun");

        // the water line: the deepest share washed, and what the dry part above holds over the washed part below
        float line = Math.Max(line0, sub), gapDust = 0f, gapGrime = 0f;
        if (line > 0f && line < 0.999f)
        {
            gapDust = Unit(Math.Min((dustHi - dust) / line, dust / (1f - line)));
            gapGrime = Unit(Math.Min((grimeHi - grime) / line, grime / (1f - line)));
            if (sub > line0) count?.Invoke("line.new");
        }
        if (gapDust < 0.01f && gapGrime < 0.01f && sub <= 0f) line = gapDust = gapGrime = 0f;
        if (line >= 0.999f) line = gapDust = gapGrime = 0f;   // all under water: nothing left above

        // drawn only: mud dries, rain leaves streaks until new dust covers them
        float wet = Relax(Unit(w.Wet), mud > 0f ? Rates.MudWet : 0f, Rates.MudDry * (1f - rain), h);
        float streak = Relax(Unit(w.Streak), Rates.RainStreak * rain, rain > 0f ? 0f : Rates.StreakFade + 3f * dustIn, h);
        if (wet > w.Wet) count?.Invoke("mud.wet");
        if (streak > w.Streak) count?.Invoke("rain.streak");
        if (dust <= 1e-3f) streak = 0f;   // nothing left to streak

        return new Wear { Dust = dust, Grime = grime, Fade = fade, DustColour = colour, WashedDust = wD, WashedGrime = wG,
                          Line = line, GapDust = gapDust, GapGrime = gapGrime, Wet = wet, Streak = streak };
    }

    /// <summary>One channel in the water: the washed share g moves to the submerged share f at rate <paramref name="rate"/>; the wear
    /// keeps its dry part. A share already washed deeper (the water got shallower) stays.</summary>
    static (float X, float G) Wash(float x, float g, float f, float rate, float h)
    {
        if (g >= f) return (x, g);
        float g2 = Unit(f + (g - f) * MathF.Exp(-rate * h));
        if (1f - g < 1e-6f) return (0f, g2);
        return (Unit(x * (1f - g2) / (1f - g)), g2);
    }

    /// <summary>
    /// The tint for a worn item: three layers over the cloth (fade in it, grime in it, dust on top), each a blend towards its colour by
    /// a_k = cap_k x_k, composed into one blend the engine draws (ModContext.Tint): share s = 1 - prod(1 - a_k) and colour
    /// C = sum_k a_k c_k prod_{j>k}(1 - a_j) / s. Exact: mixing the layers one after another gives the same texel (fuzz target tint.compose).
    /// Share 0 when the item is clean.
    /// </summary>
    public static (Vector3 Colour, float Share) Tint(in Wear w, Preset p)
    {
        if (!w.Valid) return (Vector3.Zero, 0f);
        float aF = Unit(p.FadeCap) * w.Fade, aG = Unit(p.GrimeCap) * w.Grime, aD = Unit(p.DustCap) * w.Dust;
        float keep = (1f - aF) * (1f - aG) * (1f - aD);
        float s = 1f - keep;
        if (s <= 1e-4f) return (Vector3.Zero, 0f);
        var c = (Preset.FadeColour * aF * (1f - aG) * (1f - aD) + Preset.GrimeColour * aG * (1f - aD) + w.DustColour * aD) / s;
        c = Vector3.Clamp(c, Vector3.Zero, Vector3.One);
        return (c, Math.Min(s, Preset.MaxShare));
    }

    /// <summary>A texel after the layers one by one (the slow way; the fuzz harness checks Tint against it).</summary>
    public static Vector3 Layered(Vector3 albedo, in Wear w, Preset p)
    {
        var x = Vector3.Lerp(albedo, Preset.FadeColour, Unit(p.FadeCap) * w.Fade);
        x = Vector3.Lerp(x, Preset.GrimeColour, Unit(p.GrimeCap) * w.Grime);
        return Vector3.Lerp(x, w.DustColour, Unit(p.DustCap) * w.Dust);
    }

    /// <summary>
    /// The wear an NPC is drawn with (they keep no state): a baseline from the ground it stands on and a steady per-character roughness, so a
    /// desert bandit looks travel-worn and a town guard nearly clean. <paramref name="seed"/>: a stable hash of the character's record.
    /// </summary>
    public static Wear Npc(Ground ground, Slot slot, ulong seed, bool townsfolk)
    {
        float rough = (float)((seed >> 11) % 1000) / 1000f;   // 0..1, steady for the record
        float travel = townsfolk ? 0.15f + 0.25f * rough : 0.35f + 0.55f * rough;
        float dusty = ground is Ground.Sand or Ground.Ash ? 1f : ground is Ground.Dirt or Ground.Rock ? 0.7f : 0.4f;
        return new Wear
        {
            Dust = Unit(travel * dusty * (0.5f + 0.5f * Rates.KickUp(slot))),
            Grime = Unit(travel * 0.6f),
            Fade = Unit(travel * 0.5f),
            DustColour = Rates.GroundColour(ground == Ground.None || ground == Ground.Floor ? Ground.Dirt : ground),
        };
    }
}
