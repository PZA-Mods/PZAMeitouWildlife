// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// Weathered Gear was a mod of its own (pza.weathered) up to 0.4.0 and kept its wear in the save's meitou-mods\pza.weathered.dat. Meitou hands a mod only
// its own file, so the first time a save without our wear is loaded, that file is read here (never written, never deleted). Its layout is
// MeitouClient docs/formats/save.md "Mod data": magic MTMD, format 1, a count, then per system its name, a length and the bytes.
using System.Text;

namespace PZA.Weathered.Meitou;

public static class OldSave
{
    public const string File = "pza.weathered.dat";
    public const string System = "pza.weathered.wear";
    const uint Magic = 0x444D544D;
    const int Format = 1, MaxSystems = 64;
    public const int MaxBytes = 4 << 20;   // the wear store's cap (4096 items) is well under 1 MB

    public static string PathIn(string saveFolder) => global::System.IO.Path.Combine(saveFolder, "meitou-mods", File);

    /// <summary>The wear system's bytes from the old mod's file; null with the reason when it holds none. Never throws on bad bytes.</summary>
    public static byte[]? Wear(byte[] file, out string? why)
    {
        why = null;
        try
        {
            using var r = new BinaryReader(new MemoryStream(file), Encoding.UTF8);
            if (r.ReadUInt32() != Magic) { why = "not a mod data file"; return null; }
            if (r.ReadInt32() is var format && format != Format) { why = $"format {format}"; return null; }
            int count = r.ReadInt32();
            if (count is < 0 or > MaxSystems) { why = $"{count} systems"; return null; }
            for (int i = 0; i < count; i++)
            {
                string name = r.ReadString();
                int length = r.ReadInt32();
                if (length < 0 || length > r.BaseStream.Length - r.BaseStream.Position) { why = "a bad length"; return null; }
                byte[] data = r.ReadBytes(length);
                if (name == System) return data;
            }
            why = "no wear in it";
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or IOException or ArgumentException)
        {
            why = "cut short";
        }
        return null;
    }
}
