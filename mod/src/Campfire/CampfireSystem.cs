// PZA's Campfire & Rest Rituals for Meitou. Author: PZA. Licence: GPLv3 or later.
// Simulation-side campfire detection, idle gathering, gentle rest recovery, and save persistence.
using System.Numerics;
using System.Text;
using Meitou.Data.Gameplay.Ai;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Production;

namespace PZA.Campfire.Meitou;

/// <summary>Command to gather selected (or all idle) player characters into a cozy circle around the nearest campfire.</summary>
public sealed record CampfireGatherCommand : SimCommand
{
    public IReadOnlyList<CharacterId> Characters { get; init; } = [];
}

/// <summary>
/// Scans placed campfires, tracks characters resting near flames, applies subtle warmth recovery,
/// and publishes immutable snapshots for the pose modifier and firelight glow visuals.
/// </summary>
public sealed class CampfireSystem : ITickSystem, IModSaveData, IFurniturePolicy
{
    const uint SaveMagic = 0x50434631; // "PCF1"
    const int SaveVersion = 1;
    const int FireScanIntervalTicks = 90;  // every 3s
    const int RestStepIntervalTicks = 15;  // every 0.5s

    readonly List<(string Id, Vector3 Pos)> _fires = [];
    readonly Dictionary<int, float> _restSeconds = [];
    long _lastFireScan = -FireScanIntervalTicks;
    long _totalCampfireRestMinutes;

    public static volatile CampfireView[] CurrentFires = [];
    public static volatile CamperView[] CurrentCampers = [];
    public static volatile int CurrentHour = 12;
    public static long TotalRestMinutes { get; private set; }

    public CampfireSystem()
    {
        CurrentFires = [];
        CurrentCampers = [];
        TotalRestMinutes = 0;
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (!CampfireMod.Settings.Enabled) return;
        for (int c = 0; c < commands.Count; c++)
        {
            if (commands[c] is not CampfireGatherCommand gather) continue;
            RefreshFires(world);
            if (_fires.Count == 0) continue;

            var table = world.Characters;
            var targets = new List<(CharacterId Id, int Slot)>();
            if (gather.Characters.Count > 0)
            {
                foreach (var id in gather.Characters)
                    if (table.TryResolveNext(id, out int slot) && table.Next[slot].Alive)
                        targets.Add((id, slot));
            }
            else
            {
                for (int i = 0; i < table.Count; i++)
                {
                    if (!table.Next[i].Alive) continue;
                    var cold = table.Cold(i);
                    if (cold is not { IsPlayer: true } || cold.InCombat) continue;
                    targets.Add((table.IdOf(i), i));
                }
            }
            if (targets.Count == 0) continue;

            // Find nearest campfire to the first target character
            var leadPos = table.Next[targets[0].Slot].Position;
            var bestFire = _fires[0].Pos;
            float bestD2 = Vector3.DistanceSquared(leadPos, bestFire);
            for (int f = 1; f < _fires.Count; f++)
            {
                float d2 = Vector3.DistanceSquared(leadPos, _fires[f].Pos);
                if (d2 < bestD2) { bestD2 = d2; bestFire = _fires[f].Pos; }
            }

            // Issue move orders onto a cozy ring around the campfire
            for (int k = 0; k < targets.Count; k++)
            {
                var (seatPos, _) = CampfireMath.ComputeRingSeat(bestFire, k, targets.Count);
                world.GiveOrder(targets[k].Id, TaskType.MoveOnFreeWill, point: seatPos);
            }
        }
    }

    /// <summary>Called on ITickSystem.SlowWorld (replaces dead Step(World, float) which Meitou never invoked).</summary>
    public void SlowWorld(World world)
    {
        CurrentHour = world.Hour;
        if (!CampfireMod.Settings.Enabled)
        {
            if (CurrentCampers.Length > 0) CurrentCampers = [];
            return;
        }

        long tick = world.Tick;
        if (tick - _lastFireScan >= FireScanIntervalTicks)
        {
            _lastFireScan = tick;
            RefreshFires(world);
        }

        if (tick % RestStepIntervalTicks != 0) return;
        if (_fires.Count == 0)
        {
            if (CurrentFires.Length > 0) CurrentFires = [];
            if (CurrentCampers.Length > 0) CurrentCampers = [];
            return;
        }

        float stepSec = RestStepIntervalTicks / 30f;
        float r2 = CampfireMath.WarmRadius * CampfireMath.WarmRadius;
        var fireCounts = new int[_fires.Count];
        var campers = new List<CamperView>(16);
        var activeSlots = new HashSet<int>();

        var table = world.Characters;
        for (int i = 0; i < table.Count; i++)
        {
            var hot = table.Next[i];
            if (!hot.Alive) continue;
            var cold = table.Cold(i);
            if (cold is null || cold.InCombat) continue;
            if (!cold.IsPlayer && !CampfireMod.Settings.IncludeFriendlyNpcs) continue;
            if (cold.Medical is { Unconscious: true }) continue;

            // Must be relatively still (resting/idling, not sprinting past)
            if (hot.Velocity.LengthSquared() > 2.2f) continue;

            // Check distance to nearest campfire
            int nearestFire = -1;
            float bestD2 = r2;
            for (int f = 0; f < _fires.Count; f++)
            {
                float d2 = Vector3.DistanceSquared(hot.Position, _fires[f].Pos);
                if (d2 <= bestD2) { bestD2 = d2; nearestFire = f; }
            }
            if (nearestFire < 0) continue;

            activeSlots.Add(i);
            fireCounts[nearestFire]++;

            float prevRest = _restSeconds.TryGetValue(i, out float rs) ? rs : 0f;
            float nextRest = MathF.Min(3600f, prevRest + stepSec);
            _restSeconds[i] = nextRest;
            float warmth = CampfireMath.WarmthProgress(nextRest);

            if (cold.IsPlayer && ((int)(prevRest / 60f) < (int)(nextRest / 60f)))
            {
                _totalCampfireRestMinutes++;
                TotalRestMinutes = _totalCampfireRestMinutes;
            }

            // Subtle, non-cheaty warmth comfort: gentle blood ease when warmed by a fire
            if (CampfireMod.Settings.WarmthRecoveryBuff && warmth >= 0.35f && cold.Medical is { } med)
            {
                if (med.Blood < 99.5f)
                    med.Blood = MathF.Min(100f, med.Blood + 0.04f * stepSec * warmth);
            }

            // Slot in high 32 bits, Generation in low 32 bits (matches Meitou CharacterKey convention).
            var cid = table.IdOf(i);
            long renderKey = ((long)cid.Slot << 32) | (uint)cid.Generation;
            campers.Add(new CamperView(
                renderKey,
                i,
                cold.Name ?? "Wanderer",
                hot.Position,
                _fires[nearestFire].Pos,
                nextRest,
                warmth));
        }

        // Cool down characters who left the fire
        if (_restSeconds.Count > activeSlots.Count)
        {
            foreach (var key in _restSeconds.Keys.ToArray())
            {
                if (activeSlots.Contains(key)) continue;
                float cooled = _restSeconds[key] - stepSec * 2.5f;
                if (cooled <= 0f) _restSeconds.Remove(key);
                else _restSeconds[key] = cooled;
            }
        }

        var fireViews = new CampfireView[_fires.Count];
        for (int f = 0; f < _fires.Count; f++)
            fireViews[f] = new CampfireView(_fires[f].Id, _fires[f].Pos, fireCounts[f]);

        CurrentFires = fireViews;
        CurrentCampers = campers.ToArray();
    }

    void RefreshFires(World world)
    {
        _fires.Clear();
        foreach (var b in world.Buildings.All)
        {
            if (b.Destroyed || !b.Complete) continue;
            if (CampfireMath.IsCampfireBuilding(b.Name, b.Record))
                _fires.Add((b.Id, b.Position));
        }
    }

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(SaveMagic);
        w.Write(SaveVersion);
        w.Write(_totalCampfireRestMinutes);
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (stream.Length < 16) return;
        uint magic = r.ReadUInt32();
        int ver = r.ReadInt32();
        if (magic != SaveMagic || ver != SaveVersion) return;
        _totalCampfireRestMinutes = Math.Max(0L, r.ReadInt64());
        TotalRestMinutes = _totalCampfireRestMinutes;
    }

    // ---- Meitou 0.36.0+ IFurniturePolicy (multi-user shared campfire seats) ----

    public bool AllowsNode(World world, in FurnitureNodeAsk ask)
    {
        if (!ask.Allowed) return false;
        if (!CampfireMod.IsRegisteredCampfire(ask.Record)) return ask.Allowed;
        if (!CampfireMod.Settings.Enabled && ask.Node > 0) return false;

        // Respect IncludeFriendlyNpcs on radial warming seats of player-owned campfires
        if (ask.Node > 0 && !CampfireMod.Settings.IncludeFriendlyNpcs && ask.Owner == world.Player.Faction)
        {
            if (world.Characters.TryResolveNext(ask.Character, out int slot)
                && world.Characters.Cold(slot) is { IsPlayer: false })
                return false;
        }
        return true;
    }

    public int PriorityOf(World world, in FurnitureNodeAsk ask, int current)
    {
        if (!CampfireMod.IsRegisteredCampfire(ask.Record)) return current;
        // Node 0 stays priority 0 (primary cooking spot); radial warming seats fill at priority 1
        return ask.Node == 0 ? 0 : Math.Max(1, current);
    }
}
