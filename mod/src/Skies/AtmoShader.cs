// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// Prototype #1: physically-based atmospheric scattering (Rayleigh + Mie + Ozone), giant moon with atmospheric limb scatter,
// eclipse corona, and distance aerial perspective in one Scene-stage PostPass (linear HDR before exposure/bloom/tonemap).
// No custom texture inputs (procedural 8x4 raymarch on sky pixels, single-step aerial perspective on terrain/buildings).
namespace PZA.Skies.Meitou;

public static class AtmoShader
{
    public static readonly string[] OwnUniforms = ["uRight", "uUp", "uForward", "uSun", "uMoon", "uParams"];

    public static string Fragment(string depthGlsl) => Head + depthGlsl + Body;

    const string Head = """
        #version 330 core
        in vec2 vUv;
        out vec4 fragColour;
        uniform sampler2D uImage;
        uniform sampler2D uDepth;
        uniform vec2 uPlanes;
        uniform vec4 uRight;    // xyz world camera right * tan(fov/2) * aspect, w topDown (1 when vUv.y 0 is top)
        uniform vec4 uUp;       // xyz world camera up * tan(fov/2), w unused
        uniform vec4 uForward;  // xyz world camera forward (unit), w dust 0..1
        uniform vec4 uSun;      // xyz world sun dir (unit), w exposure
        uniform vec4 uMoon;     // xyz world moon dir (unit), w angular sin-radius (0 = off)
        uniform vec4 uParams;   // x sky strength, y aerial strength, z ozone boost, w eclipse 0..1

        """;

    const string Body = """

        const float PI = 3.14159265;
        const float R_PLANET = 6360e3;
        const float R_ATMO   = 6420e3;
        const float H_R      = 8000.0;
        const float H_M      = 1200.0;
        const vec3  BETA_R   = vec3(5.8e-6, 13.5e-6, 33.1e-6);
        const vec3  BETA_M0  = vec3(21e-6);
        const vec3  BETA_O   = vec3(0.65e-6, 1.881e-6, 0.085e-6);

        vec2 raySphere(vec3 ro, vec3 rd, vec3 center, float radius)
        {
            vec3 oc = ro - center;
            float b = dot(oc, rd);
            float c = dot(oc, oc) - radius * radius;
            float d = b * b - c;
            if (d < 0.0) return vec2(1e9, -1e9);
            float s = sqrt(d);
            return vec2(-b - s, -b + s);
        }

        vec3 densityAt(float h, float ozoneBoost)
        {
            float dR = exp(-max(h, 0.0) / H_R);
            float dM = exp(-max(h, 0.0) / H_M);
            float dO = max(0.0, 1.0 - abs(h - 25000.0) / 15000.0) * ozoneBoost;
            return vec3(dR, dM, dO);
        }

        vec3 sunTransmittance(vec3 p, vec3 sunDir, vec3 betaM, float ozoneBoost)
        {
            vec2 hit = raySphere(p, sunDir, vec3(0.0), R_ATMO);
            if (hit.y <= 0.0) return vec3(1.0);
            float seg = hit.y / 4.0;
            vec3 od = vec3(0.0);
            for (int i = 0; i < 4; ++i)
            {
                vec3 sp = p + sunDir * ((float(i) + 0.5) * seg);
                float h = length(sp) - R_PLANET;
                od += densityAt(h, ozoneBoost) * seg;
            }
            vec3 tau = BETA_R * od.x + betaM * 1.1 * od.y + BETA_O * od.z;
            return exp(-tau);
        }

        float phaseRayleigh(float mu) { return 3.0 / (16.0 * PI) * (1.0 + mu * mu); }

        float phaseMie(float mu, float g)
        {
            float g2 = g * g;
            float denom = max(1.0 + g2 - 2.0 * g * mu, 1e-3);
            return (3.0 / (8.0 * PI)) * ((1.0 - g2) * (1.0 + mu * mu)) / ((2.0 + g2) * pow(denom, 1.5));
        }

        vec3 shadeMoon(vec3 rd, vec3 sunDir, vec3 moonDir, float moonSinR)
        {
            // Place a unit sphere at distance 1 / moonSinR along moonDir so its apparent angular radius matches moonSinR
            float dist = 1.0 / max(moonSinR, 1e-3);
            vec3 center = moonDir * dist;
            vec2 hit = raySphere(vec3(0.0), rd, center, 1.0);
            vec2 atmoHit = raySphere(vec3(0.0), rd, center, 1.06);
            vec3 outCol = vec3(0.0);

            // Thin planetary atmospheric limb glow (the Endeavour orbital rim)
            if (atmoHit.y > max(atmoHit.x, 0.0))
            {
                float tMid = 0.5 * (max(atmoHit.x, 0.0) + (hit.x < 1e8 ? hit.x : atmoHit.y));
                vec3 p = rd * tMid;
                vec3 n = normalize(p - center);
                float rim = clamp(1.0 - max(dot(n, -rd), 0.0), 0.0, 1.0);
                float sunSide = smoothstep(-0.25, 0.55, dot(n, sunDir));
                vec3 limbCol = mix(vec3(0.95, 0.42, 0.18), vec3(0.42, 0.70, 1.0), smoothstep(0.0, 0.65, dot(n, sunDir)));
                outCol += limbCol * pow(rim, 3.0) * sunSide * 1.65;
            }

            if (hit.x < 1e8 && hit.x > 0.0)
            {
                vec3 p = rd * hit.x;
                vec3 n = normalize(p - center);
                float ndl = max(dot(n, sunDir), 0.0);
                // Procedural dusty crater variation (no textures)
                float m1 = sin(n.x * 11.0 + n.z * 7.0) * sin(n.y * 9.0 - n.x * 5.0);
                float m2 = sin(n.z * 23.0 - n.y * 17.0) * 0.5 + 0.5;
                vec3 albedo = mix(vec3(0.58, 0.50, 0.43), vec3(0.84, 0.77, 0.68), clamp(0.5 + 0.35 * m1 + 0.15 * m2, 0.0, 1.0));
                float softTerm = smoothstep(-0.08, 0.25, dot(n, sunDir));
                vec3 lit = albedo * (0.02 + 1.35 * ndl * softTerm);
                outCol = lit + outCol * 0.6;
            }
            return outCol;
        }

        void main()
        {
            vec4 src = texture(uImage, vUv);
            vec3 c = src.rgb;
            vec2 uv = vUv;
            if (uRight.w > 0.5) uv.y = 1.0 - uv.y;
            vec2 ndc = uv * 2.0 - 1.0;
            vec3 rd = normalize(uForward.xyz + ndc.x * uRight.xyz + ndc.y * uUp.xyz);

            vec3 sunDir = normalize(uSun.xyz);
            float dust = clamp(uForward.w, 0.0, 1.0);
            float skyStrength = clamp(uParams.x, 0.0, 1.0);
            float aerialStrength = clamp(uParams.y, 0.0, 1.0);
            float ozoneBoost = max(uParams.z, 0.5);
            float eclipse = clamp(uParams.w, 0.0, 1.0);
            float exposure = max(uSun.w, 0.1);

            vec3 betaM = BETA_M0 * (1.0 + 3.2 * dust);
            float g = mix(0.76, 0.86, dust);
            float mu = dot(rd, sunDir);
            float pR = phaseRayleigh(mu);
            float pM = phaseMie(mu, g);

            float d = texture(uDepth, vUv).r;
            if (depthIsSky(d))
            {
                vec3 ro = vec3(0.0, R_PLANET + 200.0, 0.0);
                // Clamp ray slightly above horizon so lower hemisphere stays well-behaved
                vec3 skyRd = normalize(vec3(rd.x, max(rd.y, -0.04), rd.z));
                vec2 hit = raySphere(ro, skyRd, vec3(0.0), R_ATMO);
                float tMax = max(hit.y, 1.0);
                float stepLen = tMax / 8.0;

                vec3 sumR = vec3(0.0);
                vec3 sumM = vec3(0.0);
                vec3 od = vec3(0.0);
                for (int i = 0; i < 8; ++i)
                {
                    vec3 p = ro + skyRd * ((float(i) + 0.5) * stepLen);
                    float h = length(p) - R_PLANET;
                    vec3 dens = densityAt(h, ozoneBoost) * stepLen;
                    od += dens;
                    vec3 viewT = exp(-(BETA_R * od.x + betaM * 1.1 * od.y + BETA_O * od.z));
                    vec3 sunT = sunTransmittance(p, sunDir, betaM, ozoneBoost);
                    vec3 atten = viewT * sunT;
                    sumR += dens.x * atten;
                    sumM += dens.y * atten;
                }

                float sunPower = mix(22.0, 5.5, eclipse);
                vec3 sky = (sumR * BETA_R * pR + sumM * betaM * pM) * sunPower * exposure;
                vec3 skyT = exp(-(BETA_R * od.x + betaM * 1.1 * od.y + BETA_O * od.z));

                // Eclipse: dark occluding disc + silver-gold corona + warm horizon twilight boost
                if (eclipse > 0.01)
                {
                    float sunAng = acos(clamp(mu, -1.0, 1.0));
                    float disc = smoothstep(0.018, 0.024, sunAng);
                    float corona = exp(-abs(sunAng - 0.022) * 55.0) * 2.4 + exp(-sunAng * 12.0) * 0.45;
                    float horizonRing = exp(-abs(skyRd.y) * 9.0) * eclipse * 0.35;
                    sky = sky * mix(1.0, disc, eclipse) + vec3(0.95, 0.86, 0.72) * corona * eclipse * exposure + vec3(0.85, 0.36, 0.16) * horizonRing;
                }

                // Giant moon / planetary shell attenuated by our atmosphere's transmittance
                if (uMoon.w > 0.001)
                {
                    vec3 moonCol = shadeMoon(rd, sunDir, normalize(uMoon.xyz), uMoon.w);
                    sky += moonCol * skyT * exposure;
                }

                // Preserve bright vanilla clouds slightly while replacing/enriching the dome
                vec3 outCol = mix(c, sky + c * 0.18, skyStrength);
                fragColour = vec4(max(outCol, vec3(0.0)), src.a);
            }
            else if (aerialStrength > 0.001)
            {
                float z = depthViewZ(d, uPlanes);
                // Kenshi world units -> km-scale optical depth for desert aerial perspective
                float distM = clamp(z * 0.35, 0.0, 45000.0);
                vec3 dens = densityAt(200.0, ozoneBoost) * distM;
                vec3 tau = BETA_R * dens.x + betaM * 1.1 * dens.y + BETA_O * dens.z;
                vec3 trans = exp(-tau * aerialStrength);
                vec3 sunT = sunTransmittance(vec3(0.0, R_PLANET + 200.0, 0.0), sunDir, betaM, ozoneBoost);
                vec3 inScatter = (BETA_R * dens.x * pR + betaM * dens.y * pM) * sunT * mix(14.0, 3.5, eclipse) * exposure;
                vec3 outCol = c * trans + inScatter * aerialStrength;
                fragColour = vec4(max(outCol, vec3(0.0)), src.a);
            }
            else
            {
                fragColour = src;
            }
        }
        """;
}
