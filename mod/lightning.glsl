// PZA's Skies & Weather for Meitou: the lightning flash on Meitou's lighting hooks. Author: PZA. Licence: GPLv3 or later.
// Meitou 0.24.1+ puts this file into kenshiLight, the one function every lit surface goes through (meitou.json "lighting";
// MeitouClient docs/modding.md "Lighting hooks"). The C# side (Flash.cs, Driver.cs) sets the PARAM_s every frame: PARAM_flash is 0 between
// strikes, so the hook then returns the light unchanged.
//   PARAM_flash      the flash now, 0..Flash.MaxFlash (a strike's flickers, already shaped and capped on the CPU)
//   PARAM_dir_*      unit vector towards the strike (from the sky: y > 0)
//   PARAM_col_*      the flash colour (cold blue-white)
//   PARAM_floor      the flash's least size in the light's units, so it shows at night when sun + sky are near 0
//   PARAM_wrap       how much of the flash reaches surfaces turned away from the strike (0 = only facing ones, 1 = all alike)
//   PARAM_day        by day (the sun's height eases it in), the flash's size as a multiple of the full sun and sky light (0.1.1: 2.4; 0.1.0 used 1, which read as barely there
//                    by day: the tone map and the exposure squeeze a lift of the full light)
// The flash is sized by the light the surface would get from the full sun and sky (sun + sky, as Post-FX's Toon reads it) times PARAM_day,
// with a floor: by day a strike clearly lifts the land, at night it lights it. The sky and the fog are the air pass's (AirShader.cs).

float pzaSkiesLuma(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }

vec3 hookLight(vec3 light, vec3 sun, vec3 sky, vec3 n, vec3 v)
{
    float flash = clamp(PARAM_flash, 0.0, 2.0);
    if (flash <= 0.0) return light;
    vec3 dir = vec3(PARAM_dir_x, PARAM_dir_y, PARAM_dir_z);
    float len = length(dir);
    dir = len > 1e-4 ? dir / len : vec3(0.0, 1.0, 0.0);
    float wrap = clamp(PARAM_wrap, 0.0, 1.0);
    float facing = mix(max(dot(n, dir), 0.0), 1.0, wrap);
    // the day gain only while the sun is up (its height), so the night keeps 0.1.0's flash, which read well
    float dayness = smoothstep(-0.05, 0.25, hookSunDirection.y);
    float gain = mix(1.0, clamp(PARAM_day, 0.0, 4.0), dayness);
    float size = max(pzaSkiesLuma(sun + sky) * gain, max(PARAM_floor, 0.0));
    vec3 colour = max(vec3(PARAM_col_r, PARAM_col_g, PARAM_col_b), vec3(0.0));
    return light + colour * (flash * facing * size);
}
