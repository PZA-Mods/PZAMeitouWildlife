// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The console command `wildlife help | status` (multiplayer pass, 2026-12-13). Wildlife only draws what this player sees, so both are read-only,
// anyone may run them, and there are no admin subcommands: nothing is sent to a server. Meitou has console commands from 0.25.0; the mod builds
// against 0.20.1, so the method is found by name (an older game simply has no command).
using System.Reflection;

namespace PZA.Wildlife.Meitou;

public static class ConsoleCommands
{
    public const string Name = "wildlife";

    /// <summary>Registers the command; returns one line for the log.</summary>
    public static string Register(object modContext, string version)
    {
        try
        {
            var add = modContext.GetType().GetMethods().FirstOrDefault(m => m.Name == "AddConsoleCommand" && m.GetParameters().Length == 4);
            if (add is null) return "console command: this Meitou has none (0.25.0 and later do)";
            // Func<in T, out TResult>: a Func<object, string> is accepted where Func<ConsoleCommandContext, string> is asked
            Func<object, string> run = context => Run(Arguments(context), version);
            add.Invoke(modContext, [Name, "wildlife help | status", Strings.T("cmd.about"), run]);
            return "console command: wildlife help | status";
        }
        catch (Exception e) { return "console command not added: " + (e.InnerException ?? e).Message; }
    }

    static IReadOnlyList<string> Arguments(object context) =>
        context.GetType().GetProperty("Arguments")?.GetValue(context) as IReadOnlyList<string> ?? [];

    /// <summary>The answer to the command's arguments (public for the offline check).</summary>
    public static string Run(IReadOnlyList<string> arguments, string version)
    {
        string sub = arguments.Count > 0 ? arguments[0].ToLowerInvariant() : "help";
        if (sub != "status") return Strings.T("cmd.help");
        var settings = Driver.Settings;
        string On(bool on) => Strings.T(on ? "cmd.on" : "cmd.off");
        return string.Format(Strings.T("cmd.status"), version, Strings.T(Patches.InJoinedGame ? "cmd.joined" : "cmd.own"))
               + "\n" + string.Format(Strings.T("cmd.status.birds"), On(settings.Carrion), Driver.Core.HeldCount, Driver.Core.CorpseCount)
               + "\n" + string.Format(Strings.T("cmd.status.bones"), On(settings.Skeletons), Counters.Get("bones.turned"), BonesLook.RemainsCount)
               + "\n" + string.Format(Strings.T("cmd.status.swamp"), Driver.Fireflies.ActiveCount, Driver.Frogs.ActiveCount,
                   Driver.Frox.ActiveCount, Driver.Stilts.ActiveCount);
    }
}
