// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// The strike's light in the air: one post pass in the Scene stage (ModContext.AddPostPass, MeitouClient docs/modding.md "Post passes"), linear
// HDR before the exposure, the bloom and the tone map. The lighting hook (lightning.glsl) lights the surfaces; the sky is not a lit surface
// and the weather fog is laid over the lit colour, so neither showed the flash. This pass adds:
//   - on sky pixels (depthIsSky): the sky and the clouds light up, more towards the strike, and brighter clouds more than dark sky;
//   - on everything else: a glow by how much air is between the eye and the pixel: the weather fog's weight (WeatherState.FogEnabled) times
//     1 - exp(-3 z / fog distance), plus the rain-filled air of the storm, eased in over 300-4000 m. So a fogged swamp glows with a strike.
//   - the bolt itself (0.2.0): a jagged line with forks from the clouds to the ground, as far off as its thunder says, behind whatever
//     stands nearer, with the cloud it comes from lit from inside.
// The pass is skipped (Prepare sets Skip) whenever the flash is 0: it costs nothing between strikes.
namespace PZA.Skies.Meitou;

public static class AirShader
{
    /// <summary>The uniforms the pass sets in Prepare (the game sets uImage, uDepth, uPlanes, uViewport).</summary>
    public static readonly string[] OwnUniforms = ["uFlash", "uDir", "uFog", "uColour", "uUp", "uBolt"];

    /// <summary>The whole fragment, with the game's depth convention (PostPass.DepthGlsl) pasted in after the uniforms.</summary>
    public static string Fragment(string depthGlsl) => Head + depthGlsl + Body;

    const string Head = """
        #version 330 core
        in vec2 vUv;
        out vec4 fragColour;
        uniform sampler2D uImage;
        uniform sampler2D uDepth;
        uniform vec2 uPlanes;
        uniform vec4 uFlash;    // x flash (0..MaxFlash), y sky gain, z air gain, w rain-filled air 0..1
        uniform vec4 uDir;      // xyz towards the strike in view space (unit), w 1 when vUv.y 0 is the top row (Metal)
        uniform vec4 uFog;      // x weather fog weight 0..1, y fog distance (world units), z tan(field of view / 2), w aspect
        uniform vec3 uColour;   // the flash colour
        uniform vec4 uUp;       // xyz the world's up in view space, w the bolt's seed
        uniform vec4 uBolt;     // x distance (world units), y top (tangent of its height angle), z brightness (0 no bolt), w how much air is left at that distance

        """;

    const string Body = """

        float luma(vec3 c) { return clamp(dot(max(c, vec3(0.0)), vec3(0.2126, 0.7152, 0.0722)), 0.0, 4.0); }

        // whole numbers only: the two ends of neighbouring pieces must come out exactly the same, or the bolt breaks
        float hash(float n)
        {
            uint x = uint(int(floor(n + 0.5)) + 4096) * 747796405u + uint(uUp.w * 2.0 + 0.5) * 2891336453u;
            x = ((x >> ((x >> 28u) + 4u)) ^ x) * 277803737u;
            return float((x >> 22u) ^ x) / 4294967295.0;
        }

        // a jagged line: straight pieces between random points, finer ones on top
        float jag(float x, float s)
        {
            float sum = 0.0, size = 1.0, many = 5.0;
            for (int i = 0; i < 5; i++)
            {
                float at = x * many + s * 17.0, cell = floor(at);
                sum += (mix(hash(cell + s), hash(cell + 1.0 + s), at - cell) - 0.5) * size;
                size *= 0.52; many *= 2.3;
            }
            return sum;
        }

        // the light of one arm: from height a down to b (0 ground, 1 cloud), leaning by lean; p = across, height; px = one pixel
        float arm(vec2 p, float a, float b, float x0, float lean, float s, float px, float width)
        {
            float t = clamp((a - p.y) / max(a - b, 1e-3), 0.0, 1.0);
            float across = x0 + lean * t + (jag(p.y, s) - jag(a, s)) * 0.34;
            float beyond = max(max(p.y - a, b - p.y), 0.0);
            float d = length(vec2(p.x - across, beyond));
            float w = max(width * (1.0 - 0.6 * t), px * 0.8);
            return exp(-d * d / (w * w)) * min(width / w + 0.35, 1.0) + 0.045 * exp(-d / 0.035) + 0.012 * exp(-d / 0.16);
        }

        // the bolt's light on a sky ray: heights and widths in shares of the cloud's height
        vec3 bolt(vec3 ray, vec3 c)
        {
            vec3 up = uUp.xyz, to = uDir.xyz - up * dot(uDir.xyz, up);
            float toLen = length(to);
            if (toLen < 1e-4) return vec3(0.0);
            to /= toLen;
            float ahead = dot(ray, to);
            if (ahead <= 0.05) return vec3(0.0);
            float top = max(uBolt.y, 1e-4);
            vec2 p = vec2(dot(ray, cross(to, up)), dot(ray, up)) / (ahead * top);
            if (abs(p.x) > 3.0 || p.y > 2.6) return vec3(0.0);
            float px = 2.0 * uFog.z / float(textureSize(uImage, 0).y) / top;
            float light = arm(p, 1.0, -0.02, 0.0, 0.5 * (hash(3.0) - 0.5), 1.0, px, 0.006);
            for (int i = 0; i < 4; i++)
            {
                float k = float(i), a = 0.9 - 0.17 * k - 0.08 * hash(20.0 + k), on = (jag(a, 1.0) - jag(1.0, 1.0)) * 0.34 + 0.5 * (hash(3.0) - 0.5) * (1.0 - a) / 1.02;
                float way = hash(30.0 + k) < 0.5 ? -1.0 : 1.0;
                light += 0.4 * arm(p, a, a - 0.16 - 0.25 * hash(40.0 + k), on, way * (0.12 + 0.3 * hash(50.0 + k)), 5.0 + k * 3.0, px, 0.0028);
            }
            light *= 1.0 - smoothstep(0.97, 1.12, p.y);        // it goes up into the cloud
            // the cloud it comes from, lit from inside: brightest at the root, by the cloud's own shape
            vec2 q = (p - vec2(0.0, 1.25)) * vec2(0.75, 1.5);
            float inside = exp(-dot(q, q) * 1.6) * (0.35 + 3.0 * luma(c));
            return (vec3(1.0, 0.98, 1.0) * light * 7.0 + uColour * inside * 0.55) * uBolt.z * uBolt.w;
        }

        void main()
        {
            vec4 src = texture(uImage, vUv);
            vec3 c = src.rgb;
            float flash = clamp(uFlash.x, 0.0, 2.0);
            vec2 uv = vUv;
            if (uDir.w > 0.5) uv.y = 1.0 - uv.y;
            vec3 ray = normalize(vec3((2.0 * uv.x - 1.0) * uFog.z * uFog.w, (2.0 * uv.y - 1.0) * uFog.z, -1.0));
            float side = clamp(dot(ray, uDir.xyz) * 0.5 + 0.5, 0.0, 1.0);
            float d = texture(uDepth, vUv).r;
            vec3 add;
            float flat_ = max(length(ray - uUp.xyz * dot(ray, uUp.xyz)), 1e-3);
            bool behind = depthIsSky(d) || depthViewZ(d, uPlanes) / max(-ray.z, 1e-3) * flat_ > uBolt.x;   // the pixel lies past the bolt
            if (depthIsSky(d))
            {
                float lift = flash * clamp(uFlash.y, 0.0, 2.0) * (0.2 + 0.8 * side * side);
                add = uColour * lift * (0.6 + 2.0 * luma(c));   // dark sky gets the base, bright clouds more (tuned 2026-11-30)
            }
            else
            {
                float z = depthViewZ(d, uPlanes);
                float fogW = clamp(uFog.x, 0.0, 1.0) * (1.0 - exp(-3.0 * z / max(uFog.y, 100.0)));   // the fog's share of the pixel, nearly full at its distance
                float airW = clamp(uFlash.w, 0.0, 1.0) * smoothstep(3000.0, 40000.0, z);
                float glow = flash * clamp(uFlash.z, 0.0, 2.0) * clamp(fogW + airW, 0.0, 1.0) * (0.4 + 0.6 * side);
                add = uColour * glow * (0.2 + 1.2 * luma(c));
            }
            if (uBolt.z > 0.0 && behind) add += bolt(ray, c);
            fragColour = vec4(c + max(add, vec3(0.0)), src.a);
        }
        """;
}
