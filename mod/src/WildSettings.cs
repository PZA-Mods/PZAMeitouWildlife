// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The Settings > Mods group (MeitouClient docs/modding.md "Settings"): one switch and the language. The behaviour is one ready-made preset
// (Preset, "Carrion"), no sliders. The page sets these on the interface thread; the bird thread reads Driver.On (volatile).
using Meitou.Modding;

namespace PZA.Wildlife.Meitou;

public sealed class WildSettings
{
    bool _carrion = true;

    /// <summary>Birds come to corpses, land, peck and fly off from people.</summary>
    [Setting(Strings.En.CarrionLabel, Hint = Strings.En.CarrionHint)]
    public bool Carrion
    {
        get => _carrion;
        set
        {
            _carrion = value;
            Driver.On = value;
        }
    }

    /// <summary>The game's own bird moved by Mesh2Motion's bird skeleton and clips (CC0); off = the bent wing poses.</summary>
    [Setting(Strings.En.AnimatedLabel, Hint = Strings.En.AnimatedHint, VisibleWhen = nameof(Carrion))]
    public bool AnimatedBirds { get; set; } = true;

    bool _blood = true;

    /// <summary>A small blood mist where a landed bird bites at the body (display only; needs Meitou's code-mod effects).</summary>
    [Setting(Strings.En.BloodLabel, Hint = Strings.En.BloodHint, VisibleWhen = nameof(Carrion))]
    public bool Blood
    {
        get => _blood;
        set
        {
            _blood = value;
            Driver.Core.Bites = value;
        }
    }

    bool _fireflies = true;

    /// <summary>Warm glowing fireflies drifting over the Swamp at dusk and night (render-side only, never saved).</summary>
    [Setting(Strings.En.FirefliesLabel, Hint = Strings.En.FirefliesHint)]
    public bool Fireflies
    {
        get => _fireflies;
        set
        {
            _fireflies = value;
            Driver.Fireflies.Enabled = value;
        }
    }

    /// <summary>Night sounds: the biome's night ambience from dusk (19:30) instead of 23:00, and its calls a little louder (sound only).</summary>
    [Setting(Strings.En.NightSoundsLabel, Hint = Strings.En.NightSoundsHint)]
    public bool NightSounds { get; set; } = true;

    bool _frogs = true;

    /// <summary>Frogs at the Swamp's water edges that leap into the water when someone comes near (display only).</summary>
    [Setting(Strings.En.FrogsLabel, Hint = Strings.En.FrogsHint)]
    public bool Frogs
    {
        get => _frogs;
        set
        {
            _frogs = value;
            Driver.Frogs.Enabled = value;
        }
    }

    bool _froxlotls = true;

    /// <summary>Froxlotls (TheIvoryDisaster's model) resting at the Swamp's water edges; they run into the water when someone comes near.</summary>
    [Setting(Strings.En.FroxLabel, Hint = Strings.En.FroxHint)]
    public bool Froxlotls
    {
        get => _froxlotls;
        set
        {
            _froxlotls = value;
            Driver.Frox.Enabled = value;
        }
    }

    bool _stilts = true;

    /// <summary>Mire Stilts (the user's own Meshy models on Mesh2Motion's bird rig) fly in, wade and hunt in the Swamp's shallows.</summary>
    [Setting(Strings.En.StiltsLabel, Hint = Strings.En.StiltsHint)]
    public bool Stilts
    {
        get => _stilts;
        set
        {
            _stilts = value;
            Driver.Stilts.Enabled = value;
        }
    }

    bool _skeletons;

    /// <summary>Corpses still lying in the loaded world turn to bare bones some game hours after death (drawing only; off by default).</summary>
    [Setting(Strings.En.BonesLabel, Hint = Strings.En.BonesHint)]
    public bool Skeletons
    {
        get => _skeletons;
        set
        {
            _skeletons = value;
            BonesLook.On = value;
        }
    }

    bool _decay;

    /// <summary>Dead Hivers dry out and shrivel, dead Skeletons (the robots) rust, in four steps over the 12 game hours a corpse lies (drawing only; off by default).</summary>
    [Setting(Strings.En.DecayLabel, Hint = Strings.En.DecayHint)]
    public bool HiveRobotDecay
    {
        get => _decay;
        set
        {
            _decay = value;
            DecayLook.On = value;
        }
    }

    float _bonesHours = BonesPreset.DefaultHours;

    /// <summary>Game hours from death to bones (1 to 11; the game takes a corpse away at 12).</summary>
    [Setting(Strings.En.BonesHoursLabel, Hint = Strings.En.BonesHoursHint, Min = BonesPreset.MinHours, Max = BonesPreset.MaxHours, Step = 1,
        VisibleWhen = nameof(Skeletons))]
    public float BonesHours
    {
        get => _bonesHours;
        set
        {
            _bonesHours = BonesCore.ClampHours(value);
            BonesLook.Hours = _bonesHours;
        }
    }

    float _remainsHours = RemainsPreset.DefaultHours;

    /// <summary>Game hours the bones stay where the body lay after the game removes the body (0 = they go with it; 12 at most).</summary>
    [Setting(Strings.En.RemainsLabel, Hint = Strings.En.RemainsHint, Min = RemainsPreset.MinHours, Max = RemainsPreset.MaxHours, Step = 1,
        VisibleWhen = nameof(Skeletons))]
    public float RemainsHours
    {
        get => _remainsHours;
        set
        {
            _remainsHours = RemainsRules.ClampHours(value);
            BonesLook.RemainsHours = _remainsHours;
        }
    }

    /// <summary>Worn clothes and armour gather dust, grime and sun fade (mod/src/Weathered; the wear is kept in the save).</summary>
    [Setting(Strings.En.WeatheredLabel, Hint = Strings.En.WeatheredHint)]
    public bool WeatheredGear
    {
        get => PZA.Weathered.Meitou.WeatheredMod.Settings.On;
        set => PZA.Weathered.Meitou.WeatheredMod.Settings.On = value;
    }

    /// <summary>One of the ready-made looks (WearCore.Preset).</summary>
    [Setting(Strings.En.WearLookLabel, Hint = Strings.En.WearLookHint, Options = ["Light Dust", "Road-Worn", "Wasteland"], VisibleWhen = nameof(WeatheredGear))]
    public string WeatheredLook
    {
        get => PZA.Weathered.Meitou.WeatheredMod.Settings.Look;
        set => PZA.Weathered.Meitou.WeatheredMod.Settings.Look = value;
    }

    /// <summary>A steady travel-worn look for the people near the camera.</summary>
    [Setting(Strings.En.WearNpcsLabel, Hint = Strings.En.WearNpcsHint, VisibleWhen = nameof(WeatheredGear))]
    public bool WeatheredNpcs
    {
        get => PZA.Weathered.Meitou.WeatheredMod.Settings.Npcs;
        set => PZA.Weathered.Meitou.WeatheredMod.Settings.Npcs = value;
    }

    // ---- Skies & Weather (mod/src/Skies; StormSea stays in Natural Disasters) ----

    [Setting(PZA.Skies.Meitou.Strings.En.OnLabel, Hint = PZA.Skies.Meitou.Strings.En.OnHint, SubGroup = "Storms and sky")]
    public bool Lightning
    {
        get => PZA.Skies.Meitou.Driver.Settings.Lightning;
        set => PZA.Skies.Meitou.Driver.Settings.Lightning = value;
    }

    [Setting(PZA.Skies.Meitou.Strings.En.ThunderLabel, Hint = PZA.Skies.Meitou.Strings.En.ThunderHint, VisibleWhen = nameof(Lightning), SubGroup = "Storms and sky")]
    public bool Thunder
    {
        get => PZA.Skies.Meitou.Driver.Settings.Thunder;
        set => PZA.Skies.Meitou.Driver.Settings.Thunder = value;
    }

    [Setting(PZA.Skies.Meitou.Strings.En.LookLabel, Hint = PZA.Skies.Meitou.Strings.En.LookHint, VisibleWhen = nameof(Lightning), SubGroup = "Storms and sky")]
    public PZA.Skies.Meitou.StormPreset StormLook
    {
        get => PZA.Skies.Meitou.Driver.Settings.Look;
        set => PZA.Skies.Meitou.Driver.Settings.Look = value;
    }

    [Setting(PZA.Skies.Meitou.Strings.En.AtmoLabel, Hint = PZA.Skies.Meitou.Strings.En.AtmoHint, SubGroup = "Storms and sky")]
    public PZA.Skies.Meitou.AtmoLook Atmosphere
    {
        get => PZA.Skies.Meitou.Driver.Settings.Atmosphere;
        set => PZA.Skies.Meitou.Driver.Settings.Atmosphere = value;
    }

    [Setting(PZA.Skies.Meitou.Strings.En.AtmoStrengthLabel, Hint = PZA.Skies.Meitou.Strings.En.AtmoStrengthHint, Min = 0, Max = 1, Step = 0.05, SubGroup = "Storms and sky")]
    public float AtmosphereStrength
    {
        get => PZA.Skies.Meitou.Driver.Settings.AtmosphereStrength;
        set => PZA.Skies.Meitou.Driver.Settings.AtmosphereStrength = value;
    }

    // ---- Campfire & Rest Rituals (mod/src/Campfire) ----

    [Setting("Campfire & Rest Rituals", Hint = "Master toggle for PZA's Campfire & Rest Rituals.", SubGroup = "Campfire")]
    public bool CampfireEnabled
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.Enabled;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.Enabled = value;
    }

    [Setting("Night & Rain Focus", Hint = "Apply firelight glow and banter mainly at dusk/night (18:00-06:59) or in rain. Turn off for all-day campfires.", VisibleWhen = nameof(CampfireEnabled), SubGroup = "Campfire")]
    public bool CampfireNightAndRainOnly
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.NightAndRainOnly;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.NightAndRainOnly = value;
    }

    [Setting("Warm Firelight Glow", Hint = "Cast a soft, flickering amber firelight rim onto characters resting near a campfire.", VisibleWhen = nameof(CampfireEnabled), SubGroup = "Campfire")]
    public bool CampfireFirelightGlow
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.WarmFirelightGlow;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.WarmFirelightGlow = value;
    }

    [Setting("Procedural Warming Pose", Hint = "Subtle breathing, warm sway, and gentle head glances toward the fire via IPoseModifier.", VisibleWhen = nameof(CampfireEnabled), SubGroup = "Campfire")]
    public bool CampfireWarmingPose
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.ProceduralCampfirePose;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.ProceduralCampfirePose = value;
    }

    [Setting("Gentle Warmth Recovery", Hint = "Resting by a campfire slowly eases blood loss and builds a cozy Warmed state.", VisibleWhen = nameof(CampfireEnabled), SubGroup = "Campfire")]
    public bool CampfireWarmthRecovery
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.WarmthRecoveryBuff;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.WarmthRecoveryBuff = value;
    }

    [Setting("Campfire Banter", Hint = "Occasional short wasteland remarks when squadmates gather around a campfire.", VisibleWhen = nameof(CampfireEnabled), SubGroup = "Campfire")]
    public bool CampfireBanter
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.CampfireBanter;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.CampfireBanter = value;
    }

    [Setting("Include Friendly NPCs", Hint = "Also apply campfire poses and firelight glow to non-hostile NPCs idling near campfires.", VisibleWhen = nameof(CampfireEnabled), SubGroup = "Campfire")]
    public bool CampfireIncludeFriendlyNpcs
    {
        get => PZA.Campfire.Meitou.CampfireMod.Settings.IncludeFriendlyNpcs;
        set => PZA.Campfire.Meitou.CampfireMod.Settings.IncludeFriendlyNpcs = value;
    }

    /// <summary>auto = the game's language.</summary>
    [Setting(Strings.En.LangLabel, Hint = Strings.En.LangHint, Options = ["auto", "en", "ru", "zh", "ja"])]
    public string Language { get; set; } = "auto";
}
