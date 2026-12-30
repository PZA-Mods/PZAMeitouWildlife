// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// Tells the dirt shader which way the surface points and how squarely it faces the eye. Meitou's surface hook hands a mod the place on the mesh
// but not these; its character program has both in reach at the point of the call (vNormal, the mesh's own axes vAxisX / vColour, vWorld,
// view.eye), in the colour pass and in the visibility buffer's resolve alike. Two Harmony postfixes add text to what the game's own builder
// returns (CharacterSurfaceHooks.Block, Call); the game's CONTRIBUTING asks mods to do such things by patch before proposing a new hook.
// Anything missing: nothing is patched, a line says so, and mod/dirt.glsl draws without it (#ifdef PZA_DIRT_SHAPE).
using System.Reflection;
using HarmonyLib;

namespace PZA.Weathered.Meitou;

public static class DirtShape
{
    const string Hooks = "Meitou.Game.Rendering.Characters.CharacterSurfaceHooks";
    const string Shaders = "Meitou.Game.Rendering.Characters.CharacterShaders";

    /// <summary>The program's own names the added text reads; the fragment must declare each, the vertex program must fill the axes so.</summary>
    static readonly string[] FragmentNeeds = ["in vec3 vWorld;", "in vec3 vNormal;", "in vec4 vColour;", "in vec3 vAxisX;", "view.eye - vWorld"];
    static readonly string[] VertexNeeds = ["vAxisX = n[0];", ": vec4(n[1], ", "vNormal = n * "];

    public const string Globals = "#define PZA_DIRT_SHAPE 1\nvec3 pzaDirtNormal = vec3(0.0);\nfloat pzaDirtFacing = 1.0;\n";

    /// <summary>Only for an item with dirt on it: an icon or a portrait has no value, and its vColour is no axis.</summary>
    public const string Step = """
        if (vSurfaceValue != vec4(0.0) && dot(vAxisX, vAxisX) > 1e-8 && dot(vColour.xyz, vColour.xyz) > 1e-8)
                    {
                        vec3 pzaN = normalize(vNormal);
                        pzaDirtNormal = vec3(dot(pzaN, normalize(vAxisX)), dot(pzaN, normalize(vColour.xyz)), dot(pzaN, normalize(cross(vAxisX, vColour.xyz))));
                        pzaDirtFacing = abs(dot(pzaN, normalize(view.eye - vWorld)));
                    }

        """;

    public const string PatchId = "pza.wildlife.weathered";

    /// <summary>How often the game asked for the patched text (0 after the first frame: the programs were made before us).</summary>
    public static int Asked;

    /// <summary>Patches; returns the line for the log. Never throws.</summary>
    public static string Apply()
    {
        // an id of our own: the birds' start takes off every patch under Wildlife's id when it fails (Patches.Apply), and these must stay
        var harmony = new Harmony(PatchId);
        try
        {
            var game = typeof(global::Meitou.Modding.ModContext).Assembly;
            var block = Method(game, Hooks, "Block");
            var call = Method(game, Hooks, "Call");
            if (block is null || call is null) return "shape: this Meitou has no surface hook text to add to; dirt is placed by height only";
            if (Missing(game) is { } what) return $"shape: this Meitou's character program changed ({what}); dirt is placed by height only";
            // Call first: were Block to fail after it, the text would name globals nobody declared, so a failure takes Call's patch off again
            harmony.Patch(call, postfix: new HarmonyMethod(typeof(DirtShape), nameof(AfterCall)));
            try { harmony.Patch(block, postfix: new HarmonyMethod(typeof(DirtShape), nameof(AfterBlock))); }
            catch
            {
                harmony.Unpatch(call, HarmonyPatchType.Postfix, harmony.Id);
                throw;
            }
            if (Text(game) is { } made && made.Contains("meitouCharacterValue", StringComparison.Ordinal)
                && !(made.Contains(Globals, StringComparison.Ordinal) && made.Contains("pzaDirtFacing = abs", StringComparison.Ordinal)))
            {
                harmony.Unpatch(call, HarmonyPatchType.Postfix, harmony.Id);
                harmony.Unpatch(block, HarmonyPatchType.Postfix, harmony.Id);
                return "shape: the added text did not reach the character program; dirt is placed by height only";
            }
            Asked = 0;
            return "shape: dust settles on what faces up and thickens edge-on (character program text)";
        }
        catch (Exception e)
        {
            return $"shape: not added ({e.GetType().Name}: {e.Message}); dirt is placed by height only";
        }
    }

    static MethodInfo? Method(Assembly game, string type, string name) =>
        game.GetType(type)?.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, []) is { } m && m.ReturnType == typeof(string) ? m : null;

    const BindingFlags Any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>The colour program's text as the game builds it now.</summary>
    static string? Text(Assembly game) => game.GetType(Shaders)?.GetMethod("FragmentBody", Any, [typeof(bool)])?.Invoke(null, [false]) as string;

    /// <summary>The first text the character programs lack, or null when all is there.</summary>
    static string? Missing(Assembly game)
    {
        if (Text(game) is not { } fragment) return "no FragmentBody";
        if (game.GetType(Shaders)?.GetMethod("Vertex", Any, [])?.Invoke(null, null) is not string vertex) return "no Vertex";
        return FragmentNeeds.FirstOrDefault(n => !fragment.Contains(n, StringComparison.Ordinal))
               ?? VertexNeeds.FirstOrDefault(n => !vertex.Contains(n, StringComparison.Ordinal));
    }

    static void AfterBlock(ref string __result)
    {
        if (string.IsNullOrEmpty(__result)) return;   // no hook installed: the game's own program, untouched
        Interlocked.Increment(ref Asked);
        __result = Globals + __result;
    }

    static void AfterCall(ref string __result)
    {
        if (!string.IsNullOrEmpty(__result)) __result = Step + __result;
    }
}
