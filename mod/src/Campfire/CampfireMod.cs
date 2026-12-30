// PZA's Campfire & Rest Rituals for Meitou (0.1.0). Author: PZA. Licence: GPLv3 or later.
// Cozy wasteland campfire gathering, flickering warm firelight glow, procedural warming poses
// (IPoseModifier), gentle rest recovery, and atmospheric wasteland banter on Meitou 0.33.0+ public APIs.
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Game.Host.Input;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Production;

namespace PZA.Campfire.Meitou;

// Backing store for Campfire settings; [Setting] attributes live on WildSettings so ModContext.AddSettings is called once per mod.
public sealed class CampfireSettings
{
    public bool Enabled { get; set; } = true;
    public bool NightAndRainOnly { get; set; } = true;
    public bool WarmFirelightGlow { get; set; } = true;
    public bool ProceduralCampfirePose { get; set; } = true;
    public bool WarmthRecoveryBuff { get; set; } = true;
    public bool CampfireBanter { get; set; } = true;
    public bool IncludeFriendlyNpcs { get; set; } = false;
}

public sealed class CampfireMod : IMod, IModDataPhase
{
    public const string ModVersion = "0.2.2";
    public const int RadialSeatCount = 6;
    const string SeatPrefix = "pza_cf_";

    public static CampfireSettings Settings { get; private set; } = new();
    static HashSet<string> s_registeredCampfires = new(StringComparer.Ordinal);
    public static bool IsRegisteredCampfire(string? recordId) =>
        !string.IsNullOrEmpty(recordId) && s_registeredCampfires.Contains(recordId);

    readonly CampfirePoseModifier _pose = new();
    double _clockSeconds;
    double _nextBanterAt = 20.0;
    uint _banterCounter;
    ModContext? _context;

    public void EditData(ModDataContext context) { }

    /// <summary>
    /// Meitou 0.36.0+ data phase: expands vanilla and modded campfires to support up to 6 radial NODE_USE seats
    /// facing the flames so multiple characters can share one campfire natively via FurnitureUse.
    /// </summary>
    public void EditLateData(ModDataContext context)
    {
        string? useNodeRecord = CampfireMath.PickUseNodeId(
            context.Data.OfType(FcsRecordType.Building)
                .Where(static rec => rec.GetBool("is node") && rec.GetInt("node type", -1) == 4)
                .Select(static rec => rec.StringId));
        if (useNodeRecord is null) return;

        var campfires = context.Data.OfType(FcsRecordType.Building)
            .Where(static rec => !rec.GetBool("is node") && CampfireMath.IsCampfireBuilding(rec.Name, rec.StringId))
            .OrderBy(static rec => rec.StringId, StringComparer.Ordinal)
            .ToList();

        foreach (var rec in campfires)
        {
            var edit = context.Edit(rec.StringId);
            int curMax = rec.GetInt("max operators", 1);
            if (curMax < RadialSeatCount)
                edit.Ints["max operators"] = RadialSeatCount;

            for (int k = 0; k < RadialSeatCount; k++)
            {
                string instId = SeatPrefix + k;
                if (rec.Instances.ContainsKey(instId)) continue;
                var (seatPos, yawToFire) = CampfireMath.ComputeRingSeat(Vector3.Zero, k, RadialSeatCount, 22f);
                edit.Instances.Add(new FcsInstance
                {
                    Id = instId,
                    Target = useNodeRecord,
                    Position = seatPos,
                    Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawToFire)
                });
            }
        }
    }

    public void Initialize(ModContext context) => Begin(context);

    /// <summary>Starts Campfire inside Wildlife (settings are already registered once on WildSettings).</summary>
    public void Begin(ModContext context)
    {
        _context = context;

        // Register multi-user FurnitureUse for every campfire building (Meitou 0.36.0+)
        var registered = new HashSet<string>(StringComparer.Ordinal);
        var radialNodes = new FurnitureNode[RadialSeatCount];
        for (int k = 0; k < RadialSeatCount; k++)
            radialNodes[k] = new FurnitureNode { InstanceId = SeatPrefix + k, Priority = 1, FaceNode = true };

        foreach (var rec in context.Data.OfType(FcsRecordType.Building))
        {
            if (rec.GetBool("is node")) continue;
            if (!CampfireMath.IsCampfireBuilding(rec.Name, rec.StringId)) continue;
            try
            {
                context.SetFurnitureUse(new FurnitureUse(rec.StringId, radialNodes));
                registered.Add(rec.StringId);
            }
            catch (Exception ex)
            {
                context.Log($"campfire: skipped FurnitureUse for '{rec.Name}' ({rec.StringId}): {ex.Message}");
            }
        }
        s_registeredCampfires = registered;

        // Simulation system + IFurniturePolicy (persisted via IModSaveData)
        context.AddSystem("pza.campfire.rituals", _ => new CampfireSystem(), SystemAnchor.End);

        // Display-side procedural campfire pose modifier (Meitou 0.33.0+ public API)
        context.AddPoseModifier(_pose);

        // Rebindable hotkey: Shift+M gathers selected squadmates around the nearest campfire
        context.AddKeyAction(
            "campfire-gather",
            "Gather at nearest campfire",
            OnGatherKey,
            Binding.Of(Key.M).With(KeyModifiers.Shift));

        // Per-frame firelight glow + cozy banter scheduler (Meitou 0.33.0+ public ModFrame API)
        context.AddFrame(OnFrame);

        // Console command: `campfire`
        context.AddConsoleCommand(
            "campfire",
            "campfire [status|on|off|gather|banter]",
            "Inspect or trigger PZA's Campfire & Rest Rituals.",
            RunConsole);

        context.Log($"PZA's Campfire & Rest Rituals {ModVersion} loaded ({registered.Count} shared campfire type(s) registered via FurnitureUse; Shift+M gathers squad).");
    }

    void OnGatherKey(ModKeyContext ctx)
    {
        if (!Settings.Enabled || ctx.Frame is not { } frame || frame.TextInputFocused || frame.ModalOpen) return;
        var selected = frame.Selected;
        _context?.Enqueue(new CampfireGatherCommand { Tick = frame.Tick + 1, Characters = selected.ToArray() });
        frame.Notify("Gathering squad around the nearest campfire...");
    }

    void OnFrame(ModFrame frame)
    {
        if (!Settings.Enabled)
        {
            _pose.Sync([]);
            return;
        }

        _clockSeconds += Math.Clamp(frame.Seconds, 0.0, 0.1);
        var campers = CampfireSystem.CurrentCampers;
        _pose.Sync(campers);

        if (campers.Length == 0 || _context is null) return;

        // Meitou's Weather.Rain is on a 0..50+ scale (matching WeatherSurfaces.RainAmount = rain / 50).
        bool raining = float.IsFinite(frame.Weather.Rain) && Math.Clamp(frame.Weather.Rain / 50f, 0f, 1f) > 0.15f;
        bool cozy = CampfireMath.IsCozyTime(CampfireSystem.CurrentHour, raining, Settings.NightAndRainOnly);
        if (!cozy) return;

        // Soft flickering warm amber firelight rim on gathered campers
        if (Settings.WarmFirelightGlow)
        {
            var warmAmber = new Vector3(1.15f, 0.56f, 0.18f);
            for (int i = 0; i < campers.Length; i++)
            {
                var c = campers[i];
                int fireHash = HashCode.Combine((int)c.FirePosition.X, (int)c.FirePosition.Z);
                float flicker = CampfireMath.FlickerFactor(_clockSeconds, fireHash);
                float strength = (0.32f + 0.22f * c.WarmthLevel) * flicker;
                var id = new CharacterId(c.Slot, (int)(uint)c.RenderKey);
                _context.Glow(GlowTarget.Character(id), warmAmber, strength, 0.55f);
            }
        }

        // Occasional wasteland campfire banter
        if (Settings.CampfireBanter && !frame.Paused && _clockSeconds >= _nextBanterAt)
        {
            _nextBanterAt = _clockSeconds + 42.0 + (_banterCounter % 5u) * 7.0;
            var speaker = campers[(int)(_banterCounter % (uint)campers.Length)];
            string region = frame.RegionNameAt(speaker.FirePosition) ?? "";
            string line = CampfireMath.PickBanter(region, raining, _banterCounter++);
            frame.Notify($"{speaker.Name}: \"{line}\"");
        }
    }

    string RunConsole(ConsoleCommandContext ctx)
    {
        var args = ctx.Arguments;
        if (args.Count == 0 || args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            return $"PZA's Campfire & Rest Rituals {ModVersion}: {(Settings.Enabled ? "ON" : "OFF")} | " +
                   $"Fires={CampfireSystem.CurrentFires.Length} Campers={CampfireSystem.CurrentCampers.Length} " +
                   $"TotalRestMins={CampfireSystem.TotalRestMinutes} Hour={CampfireSystem.CurrentHour:00}:00";
        }

        switch (args[0].ToLowerInvariant())
        {
            case "on": Settings.Enabled = true; return "Campfire & Rest Rituals: ON";
            case "off": Settings.Enabled = false; return "Campfire & Rest Rituals: OFF";
            case "gather":
                ctx.Enqueue(new CampfireGatherCommand { Tick = ctx.Tick + 1 });
                return "Sent campfire gather order to idle squadmates.";
            case "banter":
                string sample = CampfireMath.PickBanter("", false, _banterCounter++);
                return $"Campfire banter: \"{sample}\"";
            default:
                return "Usage: campfire [status|on|off|gather|banter]";
        }
    }
}
