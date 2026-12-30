// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// The ready-made lightning looks (no sliders: the player picks one). Gentle: only the game's own lightning storms, rarer, softer. Kenshi
// (default): lightning storms plus a little in the heaviest rain. Tempest: more often, brighter, in any heavy rain. Every preset keeps the
// safety rules of Flash.cs (at least Flash.HardMinGap seconds between strikes, at most Flash.MaxFlickers flickers, the flash capped).
// The brightness numbers are not yet tuned in a picture (no headless run yet): they are first guesses in the light's own units.
namespace PZA.Skies.Meitou;

public enum StormPreset
{
    Gentle,
    Kenshi,
    Tempest,
}

/// <summary>
/// One look's numbers. Gaps in real seconds between strikes at storm level 1 (<see cref="MinGap"/>) and just above 0 (<see cref="MaxGap"/>);
/// <see cref="Peak"/> the first flicker's size (PARAM_flash); <see cref="Flickers"/> the most flickers a strike may have (1..3);
/// <see cref="RainFrom"/> the rain level 0..100 from which heavy rain counts, <see cref="CloudFrom"/> the cloud density it needs,
/// <see cref="RainShare"/> the storm level heavy rain can reach (0 = rain never counts); <see cref="Sky"/> and <see cref="Air"/> how strongly
/// the sky and the fog / rain-filled air light up with a strike (the Scene pass, AirShader.cs), 0..2.
/// </summary>
public readonly record struct Preset(float MinGap, float MaxGap, float Peak, int Flickers, float RainFrom, float CloudFrom, float RainShare,
    float Sky = 1f, float Air = 1f);

public static class Presets
{
    public static Preset For(StormPreset p) => p switch
    {
        StormPreset.Gentle => new Preset(MinGap: 14f, MaxGap: 45f, Peak: 0.45f, Flickers: 2, RainFrom: 100f, CloudFrom: 1f, RainShare: 0f, Sky: 0.7f, Air: 0.7f),
        StormPreset.Tempest => new Preset(MinGap: 5f, MaxGap: 20f, Peak: 1.0f, Flickers: 3, RainFrom: 55f, CloudFrom: 0.6f, RainShare: 0.7f, Sky: 1.4f, Air: 1.4f),
        _ => new Preset(MinGap: 8f, MaxGap: 30f, Peak: 0.7f, Flickers: 3, RainFrom: 80f, CloudFrom: 0.8f, RainShare: 0.4f, Sky: 1f, Air: 1f),
    };
}
