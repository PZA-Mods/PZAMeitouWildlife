// PZA's Skies & Weather for Meitou (hosted in Wildlife). Author: PZA. Licence: GPLv3 or later.
// Backing store for Skies settings; [Setting] attributes live on WildSettings so ModContext.AddSettings is called once per mod.
namespace PZA.Skies.Meitou;

public class SkiesSettings
{
    StormPreset _look = StormPreset.Kenshi;
    AtmoLook _atmo = AtmoLook.Off;
    float _atmoStrength = 1f;

    public bool Lightning { get; set; } = true;
    public bool Thunder { get; set; } = true;

    public StormPreset Look
    {
        get => _look;
        set => _look = Enum.IsDefined(value) ? value : StormPreset.Kenshi;
    }

    public AtmoLook Atmosphere
    {
        get => _atmo;
        set => _atmo = Enum.IsDefined(value) ? value : AtmoLook.Off;
    }

    public float AtmosphereStrength
    {
        get => _atmoStrength;
        set => _atmoStrength = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }
}
