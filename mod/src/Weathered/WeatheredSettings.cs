// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// What the wear rules and the frame read. The Settings page's switches are WildSettings' (Meitou takes one settings object a mod); they set these.
namespace PZA.Weathered.Meitou;

public sealed class WeatheredSettings
{
    volatile bool _on = true, _npcs = true;
    volatile string _look = Preset.LightDust.Name;

    public bool On { get => _on; set => _on = value; }

    /// <summary>One of <see cref="Preset.All"/>'s names. Light Dust to start with: the gentlest, since the birds are what people come for.</summary>
    public string Look { get => _look; set => _look = value; }

    public bool Npcs { get => _npcs; set => _npcs = value; }
}
