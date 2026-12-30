// PZA's Skies & Weather for Meitou. Author: PZA. Licence: GPLv3 or later.
// Headless looks only (tests/headless/skies_run.py): when the environment variable PZA_SKIES_TEST_HOLD names a file, the mod reads it
// about twenty times a second. A line "hold <flash> [<dx> <dy> <dz>]" holds the flash at that value (a still can show it), "hold off" lets
// the clock drive it again, "strike" forces one strike (the 4 s rule still holds; the same call as the debug row), "look <Gentle|Kenshi|
// Tempest>" picks a look, "lightning on|off" sets the switch, "weather <name>" forces one of the game's weathers at the camera
// (WeatherWorld.ForceWeather, as Meitou's own debug panel does) and "weather off" releases it, "param <name> <value>" sets a lighting-hook
// parameter (tuning), "gain sky|air <value>|off" overrides the look's air-pass gains, "bolt <distance> <seed>" places the held
// flash's bolt, "sea <metres>" takes the sea to that height at once, "stormnow on|off" and "seamode <name>" set those settings. A player's game never has the variable, so this never runs.
using System.Globalization;
using System.Numerics;

namespace PZA.Skies.Meitou;

public static class TestHold
{
    public const string Variable = "PZA_SKIES_TEST_HOLD";
    static readonly string? s_path = Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } p ? p : null;
    static double s_next;
    static DateTime s_seen;

    public static bool Active => s_path is not null;

    static readonly MemberPath s_world = new("_host", "ActiveWeather", "World");
    static object? s_frame;

    public static void Poll(double now, object? frame = null)
    {
        s_frame = frame;
        if (s_path is null || now < s_next) return;
        s_next = now + 0.05;
        try
        {
            var info = new FileInfo(s_path);
            if (!info.Exists || info.LastWriteTimeUtc == s_seen) return;
            s_seen = info.LastWriteTimeUtc;
            Apply(File.ReadAllText(s_path));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>One command (public for the fuzzer): never throws, ignores what it cannot read.</summary>
    public static void Apply(string? text)
    {
        var w = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (w.Length == 0) return;
        if (w[0] == "strike") { SkiesMod.Log("test: strike " + (Driver.Strike() ? "ok" : "refused (4 s rule)")); return; }
        if (w[0] == "look" && w.Length >= 2 && Enum.TryParse<StormPreset>(w[1], true, out var look) && Enum.IsDefined(look))
        {
            Driver.Settings.Look = look;
            SkiesMod.Log($"test: look {look}");
            return;
        }
        if (w[0] == "lightning" && w.Length >= 2 && (w[1] == "on" || w[1] == "off"))
        {
            Driver.Settings.Lightning = w[1] == "on";
            SkiesMod.Log($"test: lightning {w[1]}");
            return;
        }
        if (w[0] == "atmo" && w.Length >= 2 && Enum.TryParse<AtmoLook>(w[1], true, out var atmo) && Enum.IsDefined(atmo))
        {
            Driver.Settings.Atmosphere = atmo;
            if (w.Length >= 3 && Num(w[2], out float str)) Driver.Settings.AtmosphereStrength = Math.Clamp(str, 0f, 1f);
            Driver.Atmo = AtmoMath.BuildState(Driver.Settings.Atmosphere, Driver.Settings.AtmosphereStrength, Driver.Weather, Driver.Sun);
            SkiesMod.Log($"test: atmo {atmo} strength={Driver.Settings.AtmosphereStrength:0.00}");
            return;
        }
        if (w[0] == "weather" && w.Length >= 2) { Force(string.Join(" ", w.Skip(1))); return; }
        if (w[0] == "bolt" && w.Length >= 3 && Num(w[1], out float bd) && Num(w[2], out float bs)) { Driver.Place(bd, bs); return; }
        if (w[0] == "param" && w.Length >= 3 && w[1].Length <= 32 && Num(w[2], out float pv))
        {
            SkiesMod.Log($"test: param {w[1]} = {pv} ({(Driver.SetParam(w[1], pv) ? "set" : "refused")})");
            return;
        }
        if (w[0] == "gain" && w.Length >= 3 && (w[1] == "sky" || w[1] == "air"))
        {
            float? g = w[2] == "off" ? null : Num(w[2], out float gv) ? Math.Clamp(gv, 0f, 2f) : null;
            if (w[2] != "off" && g is null) return;
            if (w[1] == "sky") Driver.SkyGainOverride = g; else Driver.AirGainOverride = g;
            SkiesMod.Log($"test: gain {w[1]} {(g is { } gx ? gx.ToString("0.00", CultureInfo.InvariantCulture) : "off")}");
            return;
        }
        if (w[0] != "hold" || w.Length < 2) return;
        if (w[1] == "off") { Driver.Hold(null, default); SkiesMod.Log("test: hold off"); return; }
        if (!Num(w[1], out float flash)) return;
        var dir = Vector3.UnitY;
        if (w.Length >= 5 && Num(w[2], out float x) && Num(w[3], out float y) && Num(w[4], out float z)) dir = new Vector3(x, y, z);
        Driver.Hold(flash, dir);
        SkiesMod.Log($"test: hold flash {Driver.HeldFlash:0.00} from ({Driver.HeldDirection.X:0.00}, {Driver.HeldDirection.Y:0.00}, {Driver.HeldDirection.Z:0.00})");
    }

    static void Force(string name)
    {
        if (s_world.Read(s_frame) is not global::Meitou.Data.World.WeatherWorld world)
        {
            SkiesMod.Log($"test: weather '{name}' not forced: no weather world ({s_world.Missing ?? "none yet"})");
            return;
        }
        if (name == "off") { world.ForceWeather((global::Meitou.Data.World.WeatherDef?)null); SkiesMod.Log("test: weather released"); return; }
        bool ok = world.ForceWeather(name);
        SkiesMod.Log(ok ? $"test: weather forced: {name}" : $"test: no weather named '{name}'");
    }

    static bool Num(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && float.IsFinite(v);
}
