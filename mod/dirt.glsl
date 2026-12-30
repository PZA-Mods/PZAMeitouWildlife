// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// Patchy dirt on worn items (Meitou character surface hook; needs a Meitou with CharacterSurface.SetValue). Maths: docs/maths.md "The shader".
// meitouCharacterValue (mod/src/Patches.cs packs it, four whole numbers of 24 bits), zero for a clean or unknown item:
//   x = dust above the line | dust below it << 8 | grime above << 16      y = grime below | sun fade << 8 | pattern seed << 16
//   z = dust colour, sRGB r | g << 8 | b << 16                            w = water line / 0.08 | wet mud << 8 | rain streaks (5 bits) << 16 | slot << 21
// PZA_DIRT_SHAPE (mod/src/DirtShape.cs adds it to the game's program): pzaDirtNormal = the surface's direction on the mesh as modelled,
// pzaDirtFacing = how squarely it faces the eye (1 head-on, 0 edge-on). Without it the dirt knows only the place on the mesh.
// tests/fuzz/glsl_to_cs.py turns this file into C# so the fuzz harness runs the same text: keep to the plain GLSL it knows.

float wgHash(vec3 p)
{
    p = fract(p * 0.3183099 + vec3(0.11, 0.27, 0.43));
    p *= 17.0;
    return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float wgNoise(vec3 p)
{
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(mix(wgHash(i), wgHash(i + vec3(1.0, 0.0, 0.0)), f.x), mix(wgHash(i + vec3(0.0, 1.0, 0.0)), wgHash(i + vec3(1.0, 1.0, 0.0)), f.x), f.y),
               mix(mix(wgHash(i + vec3(0.0, 0.0, 1.0)), wgHash(i + vec3(1.0, 0.0, 1.0)), f.x), mix(wgHash(i + vec3(0.0, 1.0, 1.0)), wgHash(i + vec3(1.0, 1.0, 1.0)), f.x), f.y), f.z);
}

float wgByte(uint v, int at) { return float((v >> at) & 255u) / 255.0; }

float wgBand(float v, float at, float reach) { return 1.0 - smoothstep(reach * 0.4, reach, abs(v - at)); }

// The rain's runs down the item, 0 washed clean .. 1 left behind: stretched along the height, as often one as the other.
float wgRun(vec3 q) { return smoothstep(0.25, 0.75, wgNoise(q * vec3(5.5, 0.22, 5.5) + 53.0)); }

// Where cloth rubs, 0..1, by slot (WearCore.Slot) and place: 10 units a metre, feet at 0, the front is +z, the arms hang down.
float wgRub(uint slot, vec3 p)
{
    float side = abs(p.x);
    if (slot == 3u)   // legs: knees at the front, the seat behind
        return max(wgBand(p.y, 5.2, 1.3) * smoothstep(-0.1, 0.6, p.z), wgBand(p.y, 9.3, 1.3) * (1.0 - smoothstep(-1.5, -0.7, p.z)) * 0.8);
    if (slot == 4u)   // boots: the toes
        return smoothstep(1.0, 1.9, p.z) * (1.0 - smoothstep(0.8, 1.5, p.y));
    if (slot == 1u || slot == 2u)   // coats and shirts: elbows behind, cuffs, a long coat's hem
        return max(max(wgBand(p.y, 11.3, 1.1) * smoothstep(1.6, 2.1, side) * (1.0 - smoothstep(-0.5, 0.2, p.z)) * 0.8, wgBand(p.y, 8.6, 0.7) * smoothstep(1.7, 2.2, side)),
                   (1.0 - smoothstep(5.2, 6.6, p.y)) * 0.9);
    if (slot == 6u)   // a pack: the bottom edge, set down on the ground
        return 1.0 - smoothstep(11.2, 12.2, p.y);
    return 0.0;
}

void hookSurface(inout vec3 albedo, inout float gloss, inout float metal, inout float alpha, vec2 uv, vec4 meshColour, vec3 bind)
{
#ifdef MEITOU_CHARACTER_VALUE
    vec4 v = meitouCharacterValue;
    if (v == vec4(0.0)) return;
    uint a = uint(round(v.x));
    uint b = uint(round(v.y));
    uint c = uint(round(v.z));
    uint e = uint(round(v.w));
    float seed = float((b >> 16) & 255u);
    float wet = wgByte(e, 8);
    float streak = float((e >> 16) & 31u) / 31.0;
    float line = float(e & 255u) * 0.08;
    vec3 q = bind + vec3(seed * 1.37, seed * 0.71, seed * 2.11);

    // below the water line the item was washed: a ragged edge a few centimetres wide
    float edge = bind.y - line + (wgNoise(q * 1.3) - 0.5) * 0.7;
    float below = line > 0.0 ? 1.0 - smoothstep(-0.15, 0.15, edge) : 0.0;
    float dust = mix(wgByte(a, 0), wgByte(a, 8), below);
    float grime = mix(wgByte(a, 16), wgByte(b, 0), below);
    float fade = wgByte(b, 8);
    float rub = wgRub(e >> 21, bind);

    // the cloth's own pattern shows through: dirt gathers in its dark creases and leaves the worn, bright threads. held = 0 bright .. 1 dark
    float weave = clamp(dot(albedo, vec3(0.30, 0.59, 0.11)), 0.0, 1.0);
    float held = 1.0 - smoothstep(0.02, 0.35, weave);
    float grain = wgNoise(q * 9.0) * 0.6 + wgNoise(q * 23.0 + 11.0) * 0.4;   // 1 cm and 4 mm: powder, not paint

    // the sun bleaches evenly; where cloth rubs it wears paler sooner
    albedo = mix(albedo, pow(vec3(0.78, 0.76, 0.70), vec3(2.2)), clamp(fade * (1.0 + 0.8 * rub), 0.0, 0.5));

    // grime sits in blotches and streaks (stretched down the item), and is worked in where it rubs; mud goes on dark and dries lighter
    float blot = wgNoise(q * vec3(0.95, 0.4, 0.95)) * 0.7 + wgNoise(q * 2.1 + 31.0) * 0.3;
    float g = clamp(grime * (0.15 + 3.0 * smoothstep(0.42, 0.68, blot) + 0.7 * rub) * (0.55 + 0.5 * held + 0.5 * grain), 0.0, 0.85);
    albedo = mix(albedo, pow(vec3(0.16, 0.13, 0.10), vec3(2.2)) * (1.0 - 0.55 * wet), g);

    // the tide mark: what the water washed off below the line it left at the line, where it dried
    float left = clamp((wgByte(a, 0) - wgByte(a, 8)) + (wgByte(a, 16) - wgByte(b, 0)), 0.0, 1.0);
    vec3 dustColour = pow(vec3(wgByte(c, 0), wgByte(c, 8), wgByte(c, 16)), vec3(2.2));
    float tide = line > 0.0 ? clamp(left * 1.3, 0.0, 0.4) * smoothstep(-0.02, 0.10, edge) * (1.0 - smoothstep(0.14, 0.45, edge)) : 0.0;

    // dust lies in patches that grow as it builds up, and heavier near the ground
    float n = wgNoise(q * 0.6) * 0.65 + wgNoise(q * 1.6 + 7.0) * 0.35;
    float low = 1.0 + 0.6 * (1.0 - smoothstep(0.0, 9.0, bind.y));
    float d = clamp(dust * low * (0.45 + 1.3 * smoothstep(0.58 - dust, 0.86 - dust * 0.3, n)), 0.0, 0.8);
    // rain runs down in streaks: some washed clean first, the rest left behind (mean 1, so the total is the wear's)
    d *= (0.55 + 0.45 * held) * (0.6 + 0.8 * grain);
    d *= 1.0 + 0.85 * streak * (2.0 * wgRun(q) - 1.0);
    d *= 1.0 - 0.45 * rub;
    float seen = 1.0;
#ifdef PZA_DIRT_SHAPE
    // more settles on what faces up, less under it; a thin layer hides more seen edge-on (the look passes through more of it)
    d *= 1.0 + 0.75 * smoothstep(0.15, 0.9, pzaDirtNormal.y) - 0.35 * smoothstep(0.15, 0.9, -pzaDirtNormal.y);
    seen = 1.0 / clamp(pzaDirtFacing, 0.5, 1.0);
#endif
    d = clamp(d, 0.0, 0.65);
    // a thin coat lies on the threads, so their light and dark still shows in it
    vec3 coat = dustColour * mix(1.0, clamp(weave * 9.0, 0.45, 1.35), 0.6);
    albedo = mix(albedo, min(coat, vec3(1.0)), 1.0 - pow(1.0 - d, seen));
    albedo = mix(albedo, dustColour * 0.35, tide);

    // dust takes the shine about ten times faster than it changes the colour (measured: Sun et al. 2007); it never adds any
    float cover = max(g, tide);
    float flat0 = min(gloss, 0.12);
    float shine = pow(1.0 - d, 10.0);
    gloss = mix(gloss, mix(flat0, max(gloss, 0.5), wet), cover);
    gloss = mix(min(gloss, flat0), gloss, shine);
    metal *= (1.0 - cover * 0.8) * pow(1.0 - d, 3.0);
#endif
}
