// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The joined-game test (handoff multiplayer how-to, section 3). Meitou 0.27.1 nightlies play a joined server as a replica: GameHost.Session is
// then a ClientSession with no World, where a local game (single player, or a dedicated server's own world) runs a WorldSession. Before those
// nightlies Session is a WorldSession field. A raw reflected read of ModFrame's host's Session, so one build binds on 0.25.0 through the
// newest nightly; a failed read counts as "not joined" (today's single-player path).
using System.Reflection;
using Meitou.Game.Host;
using Meitou.Modding;

namespace PZA.Weathered.Meitou;

public static class Joined
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly FieldInfo? s_host = typeof(ModFrame).GetField("_host", Any);
    static readonly FieldInfo? s_sessionField = s_host?.FieldType.GetField("Session", Any);
    static readonly PropertyInfo? s_sessionProp = s_sessionField is null ? s_host?.FieldType.GetProperty("Session", Any) : null;

    /// <summary>What the binding found, for the start-up log.</summary>
    public static string Shape =>
        s_host is null ? "no ModFrame host" : s_sessionField is { } f ? "field " + f.FieldType.Name : s_sessionProp is { } p ? "property " + p.PropertyType.Name : "no Session";

    /// <summary>The frame's session as an object; null when it cannot be read. Never throws.</summary>
    public static object? RawSession(ModFrame frame)
    {
        try
        {
            if (s_host?.GetValue(frame) is not { } host) return null;
            return s_sessionField?.GetValue(host) ?? s_sessionProp?.GetValue(host);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Whether this frame plays a joined server's game (a replica, the host's own game included).</summary>
    public static bool Of(ModFrame frame) => RawSession(frame) is { } s && s is not WorldSession;

    public const string Note = "multiplayer: wear is worked out by the server; tints show when the server sends them (needs Meitou 0.27.1+), "
                               + "otherwise in single player.";
}
