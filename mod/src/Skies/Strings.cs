// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// Every user-visible string: English compiled in, Russian / Chinese / Japanese from lang\meitou.<code>.txt when they are written (LangTable.cs). Log lines stay English. The Settings page's labels are attribute constants and show in English, as in PZA's other Meitou mods.
namespace PZA.Skies.Meitou;

public static class Strings
{
    public static class En
    {
        public const string OnLabel = "Lightning in storms";
        public const string OnHint = "In a storm the land flashes blue-white for a moment, lit from one side of the sky, two or three flickers at a time. "
            + "Never more often than once in 4 seconds and never a full white screen. Turn it off if flashing light bothers you.";
        public const string ThunderLabel = "Thunder";
        public const string ThunderHint = "Thunder after each strike: a crack soon after a bright, near one, a rolling rumble several seconds after a faint, far one. "
            + "It follows the game's sound effects volume.";
        public const string LookLabel = "Look";
        public const string LookHint = "Gentle: only the game's own lightning storms, rarer and softer. Kenshi: lightning storms and a little in the heaviest rain. "
            + "Tempest: more often and brighter, in any heavy rain.";
        public const string SeaLabel = "Sea in storms";
        public const string SeaHint = "Off: the game's own waves. Storms: a lightning storm raises waves of about 7 m, heavy rain about 3 m. Great storms: 12 m. "
            + "The sea takes a minute or two to grow and to settle. Your own \"Water wave scale\" is left as it is.";
        public const string NowLabel = "Storm now";
        public const string NowHint = "Turns the weather to a lightning storm at once and lets the sea grow, until you switch it off. For looking at it: single player only.";
        public const string AtmoLabel = "Atmospheric sky (prototype)";
        public const string AtmoHint = "Physically-based Rayleigh, Mie and Ozone sky dome, aerial perspective, twin moon shell, and eclipse corona.";
        public const string AtmoStrengthLabel = "Atmosphere strength";
        public const string AtmoStrengthHint = "How strongly the procedural atmospheric scattering blends with the sky and distant terrain.";
    }

    public static readonly (string Key, string En)[] Table =
    [
        ("mod.name", "PZA's Skies & Weather"),
        ("set.on", En.OnLabel),
        ("set.on.hint", En.OnHint),
        ("set.thunder", En.ThunderLabel),
        ("set.thunder.hint", En.ThunderHint),
        ("set.look", En.LookLabel),
        ("set.look.hint", En.LookHint),
        ("set.sea", En.SeaLabel),
        ("set.sea.hint", En.SeaHint),
        ("set.now", En.NowLabel),
        ("set.now.hint", En.NowHint),
        ("set.atmo", En.AtmoLabel),
        ("set.atmo.hint", En.AtmoHint),
        ("set.atmo.strength", En.AtmoStrengthLabel),
        ("set.atmo.strength.hint", En.AtmoStrengthHint),
        ("debug.strike", "Skies: lightning strike now"),
        ("debug.atmo", "Skies: cycle atmosphere prototype"),
    ];

    public static readonly LangTable Text = new(Table);
    public static string T(string key) => Text.T(key);
}
