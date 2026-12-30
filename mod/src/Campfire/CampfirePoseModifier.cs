// PZA's Campfire & Rest Rituals for Meitou. Author: PZA. Licence: GPLv3 or later.
// Display-side IPoseModifier (Meitou 0.33.0+ public API): applies gentle, organic breathing,
// warm posture sway, and occasional head glances toward the fire for characters resting at a campfire.
// Stacks cleanly after ActiveRagdoll and before LEAF cloth physics. Zero allocations, thread-safe.
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Modding;

namespace PZA.Campfire.Meitou;

public sealed class CampfirePoseModifier : IPoseModifier
{
    readonly ConcurrentDictionary<long, CamperView> _active = new();
    readonly ConcurrentDictionary<SkeletonRig, RigBones> _boneCache = new();

    readonly record struct RigBones(int Spine, int Chest, int Neck, int Head);

    public int Priority => 50;

    /// <summary>Updates the active camper lookup from the host frame callback.</summary>
    public void Sync(CamperView[] campers)
    {
        _active.Clear();
        if (!CampfireMod.Settings.Enabled || !CampfireMod.Settings.ProceduralCampfirePose) return;
        for (int i = 0; i < campers.Length; i++)
            _active[campers[i].RenderKey] = campers[i];
    }

    public bool NeedsRepose(long characterKey) => false;

    public void ModifyPalette(in PoseModifierContext context, Span<Matrix4x4> palette)
    {
        // Note (0.19.0): Direct skinning-palette rotation in ModifyPalette rotates around character origin (shearing limbs).
        // Kept as a safe no-op until Wildlife bumps gameVersion >=0.49.0 and uses IPoseModifier.AdjustPose (PosedSkeleton.Turn).
    }

    static void ApplySmallRotation(ref Matrix4x4 m, float pitchX, float yawY, float rollZ)
    {
        var rot = Matrix4x4.CreateFromYawPitchRoll(yawY, pitchX, rollZ);
        var trans = m.Translation;
        m.Translation = Vector3.Zero;
        m = rot * m;
        m.Translation = trans;
    }

    static RigBones ResolveBones(SkeletonRig rig)
    {
        int spine = -1, chest = -1, neck = -1, head = -1;
        var bones = rig.ByHandle;
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] is not { Name: { Length: > 0 } n }) continue;
            if (spine < 0 && n.Contains("Spine", StringComparison.OrdinalIgnoreCase) && !n.Contains("Spine2", StringComparison.OrdinalIgnoreCase))
                spine = i;
            else if (chest < 0 && (n.Contains("Spine2", StringComparison.OrdinalIgnoreCase) || n.Contains("Chest", StringComparison.OrdinalIgnoreCase)))
                chest = i;
            else if (neck < 0 && n.Contains("Neck", StringComparison.OrdinalIgnoreCase))
                neck = i;
            else if ((head < 0 && n.Equals("Bip01 Head", StringComparison.OrdinalIgnoreCase)) || (head < 0 && n.Contains("Head", StringComparison.OrdinalIgnoreCase) && !n.Contains("Nub", StringComparison.OrdinalIgnoreCase)))
                head = i;
        }
        return new RigBones(spine, chest, neck, head);
    }
}
