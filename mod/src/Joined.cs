// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Multiplayer. In a joined game GameHost.Session is a replica (ClientSession, Meitou 0.27.1 nightlies): snapshots, camera and clocks, no World.
// Everything this mod draws is built from those, so this reads them by name (the mod builds against 0.20.1, which has no ClientSession). The
// single-player WorldSession is read as before. Drawing only, as everywhere: each player sees their own birds, fireflies and bones.
using System.Numerics;
using System.Reflection;
using Meitou.Game.Host;
using Meitou.Game.Host.Cameras;
using Meitou.Simulation;
using Meitou.Simulation.Session;

namespace PZA.Wildlife.Meitou;

/// <summary>What the mod reads of the running session: the world's own in single player (<see cref="World"/> set), the replica's in a joined
/// game. <see cref="Key"/> changes when the world does (a new or loaded game; in a joined game, another server or another epoch).</summary>
public sealed record SessionView(object Key, bool Joined, WorldSnapshot Snapshot, double GameHours, float TickSeconds, Vector3 Pivot, bool Paused);

public static class JoinedGame
{
    static PropertyInfo? s_snapshot, s_camera, s_clock, s_simulation, s_epoch;
    static Type? s_type;

    /// <summary>This Meitou has joined games and the replica's members this mod reads are all there.</summary>
    public static bool Supported { get; private set; }

    /// <summary>One line for the log: what <see cref="Resolve"/> found.</summary>
    public static string Resolve()
    {
        Supported = false;
        var type = s_type = typeof(WorldSession).Assembly.GetType("Meitou.Game.Host.ClientSession");
        if (type is null) return "multiplayer: this Meitou has no joined games; single player only";
        s_snapshot = type.GetProperty("CurrentSnapshot");
        s_camera = type.GetProperty("Camera");
        s_clock = type.GetProperty("Clock");
        s_simulation = type.GetProperty("Simulation");
        s_epoch = type.GetProperty("Epoch");
        var missing = new List<string>();
        if (s_snapshot?.PropertyType != typeof(WorldSnapshot)) missing.Add("CurrentSnapshot");
        if (s_camera?.PropertyType != typeof(CameraRig)) missing.Add("Camera");
        if (s_clock?.PropertyType != typeof(GameClock)) missing.Add("Clock");
        if (s_simulation?.PropertyType != typeof(SimulationClock)) missing.Add("Simulation");
        if (missing.Count > 0) return "multiplayer: off in a joined game, the game lacks ClientSession." + string.Join(", ", missing);
        Supported = true;
        return "multiplayer: a joined game is read from the player's own view (birds, fireflies, swamp creatures, skeletons)";
    }

    /// <summary>The view of what GameHost.Session holds; null on the title screen, or for a joined game this Meitou's members don't allow.</summary>
    public static SessionView? View(object? session)
    {
        if (session is WorldSession own)
        {
            var world = own.World;
            return new SessionView((object?)world ?? own, false, own.CurrentSnapshot, world?.GameHours ?? 12.0,
                world?.TickSeconds is > 0 and var ts ? ts : 1 / 30f, own.Camera.Current.Target, own.TimeScale <= 0);
        }
        if (session is null || !Supported || !s_type!.IsInstanceOfType(session)) return null;
        if (s_snapshot!.GetValue(session) is not WorldSnapshot snapshot || s_camera!.GetValue(session) is not CameraRig camera
            || s_clock!.GetValue(session) is not GameClock clock || s_simulation!.GetValue(session) is not SimulationClock simulation) return null;
        long epoch = s_epoch?.GetValue(session) is long e ? e : 0;
        float tickSeconds = simulation.TickSeconds > 0 ? (float)simulation.TickSeconds : 1 / 30f;
        return new SessionView((session, epoch), true, snapshot, clock.TotalHours, tickSeconds, camera.Current.Target, simulation.Speed <= 0);
    }
}
