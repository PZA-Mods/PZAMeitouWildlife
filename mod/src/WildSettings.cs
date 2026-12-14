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

    /// <summary>auto = the game's language.</summary>
    [Setting(Strings.En.LangLabel, Hint = Strings.En.LangHint, Options = ["auto", "en", "ru", "zh", "ja"])]
    public string Language { get; set; } = "auto";
}
