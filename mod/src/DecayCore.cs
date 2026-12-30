// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Corpse decay for the bodies the bones stage leaves alone (idea of Pengo1 on the Workshop page, wanted by the user 2026-12-29):
//   - a dead Hiver dries out into a husk, a dead Skeleton (the robots) rusts, in four steps over the game's 12 hours a corpse lies free
//     (BonesPreset.CorpseHours). Hive bodies: Stick_person, Stick_person2, Stick_person3 and Hive_Queen; robots: every race with "is robot".
//   - drawn only: the Hiver's body mesh is swapped for a husk copy made at run time from the player's install (skin drawn in towards the bones,
//     HuskCore), the robot's body texture for a patchily rusted copy (RustCore), both with a colour blend over the whole body (ModContext.Tint,
//     the call Weathered Gear uses). The corpse, its pose, gear and inventory are the game's as before.
// Pure rules, System.Numerics only, so the check and the fuzz harness run them as they are.
using System.Numerics;

namespace PZA.Wildlife.Meitou;

public enum DecayKind { None, Hive, Robot }

public static class DecayPreset
{
    /// <summary>The four steps come at these game hours after death: 15, 40, 65 and 90 % of the 12 hours a corpse lies free.</summary>
    public static readonly double[] StageHours = [1.8, 4.8, 7.8, 10.8];
    public const int Stages = 4;
    /// <summary>A Hiver's colour blend at step 0..4 (on top of the husk shape from step 2); a robot's, when its texture is rusted by step 2 and 4.</summary>
    public static readonly float[] HiveShare = [0f, 0.20f, 0.38f, 0.55f, 0.68f];
    public static readonly float[] RustShare = [0f, 0.15f, 0f, 0.18f, 0f];
    /// <summary>A robot whose texture can not be copied gets the whole rust as a colour blend instead.</summary>
    public static readonly float[] RustFlatShare = [0f, 0.18f, 0.36f, 0.55f, 0.72f];
    /// <summary>Dull, pale, brittle husk colour and orange-brown rust, as sRGB.</summary>
    public static readonly Vector3 HiveColour = new(0.62f, 0.57f, 0.47f);
    public static readonly Vector3 RustColour = new(0.55f, 0.25f, 0.09f);
}

public static class DecayCore
{
    /// <summary>What a character's body decays as: robots rust, Hive bodies shrivel, animals and the rest never.</summary>
    public static DecayKind Kind(string? bodyMesh, bool robot, bool animal)
    {
        if (animal) return DecayKind.None;
        if (robot) return DecayKind.Robot;
        if (string.IsNullOrWhiteSpace(bodyMesh)) return DecayKind.None;
        string bare = System.IO.Path.GetFileNameWithoutExtension(bodyMesh.Replace('\\', '/').Split('/')[^1]).ToLowerInvariant();
        return bare.StartsWith("stick_person", StringComparison.Ordinal) || bare == "hive_queen" ? DecayKind.Hive : DecayKind.None;
    }

    /// <summary>The step (0 fresh to 4) of a corpse this many game hours dead; NaN, negative: 0.</summary>
    public static int Stage(double ageHours)
    {
        if (!double.IsFinite(ageHours) || ageHours <= 0) return 0;
        int stage = 0;
        foreach (double h in DecayPreset.StageHours)
            if (ageHours >= h) stage++;
        return stage;
    }

    /// <summary>Linear colour, its share (0..1) and the model step (a Hiver's husk shape 0..3, a robot's rust level 0..2); <paramref name="flat"/>: a robot without a copyable texture.</summary>
    public static (Vector3 Colour, float Share, int Level) Look(DecayKind kind, int stage, bool flat = false)
    {
        stage = Math.Clamp(stage, 0, DecayPreset.Stages);
        if (stage == 0 || kind == DecayKind.None) return (Vector3.Zero, 0f, 0);
        if (kind == DecayKind.Hive) return (Linear(DecayPreset.HiveColour), DecayPreset.HiveShare[stage], HuskCore.ShapeOf(stage));
        int level = stage >= 4 ? 2 : stage >= 2 ? 1 : 0;
        return (Linear(DecayPreset.RustColour), flat ? DecayPreset.RustFlatShare[stage] : DecayPreset.RustShare[stage], flat ? 0 : level);
    }

    static Vector3 Linear(Vector3 c) => new(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f));
}
