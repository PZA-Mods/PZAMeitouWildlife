// PZA's Wildlife for Meitou (Weathered Gear part). Author: PZA. Licence: GPLv3 or later.
// The admin console command `weathered` (handoff multiplayer how-to, section 9): help, status, on|off, reset [--yes], reload, show <character>.
//   - The console runs on the host's thread and must not touch the world: read-only answers (help, status, show where the world is local)
//     come from immutable views the wear step publishes; everything that changes the world is queued as a PzaAdminCommand and run by
//     WearSystem.Inputs on the simulation thread, logged, and answered in the game's message line (world.Post, Meitou 0.27.1+) and the log.
//   - A local world (single player, a dedicated server's own console) runs it as seat 0. A replica (a joined player) sends it through the net
//     shim's registered command; the server's check (PZAWeathered.Net.dll) takes it only from a seat whose verified identity is on the
//     server's pza-admins.txt. On a Meitou without the networked mod API a replica's admin subcommand says it needs 0.27.1+.
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Meitou.Content;
using Meitou.Modding;
using Meitou.Simulation;

using Strings = PZA.Wildlife.Meitou.Strings;

namespace PZA.Weathered.Meitou;

/// <summary>An admin subcommand of a mod's console command, run by the world (and sent from a replica to the server).</summary>
public sealed record PzaAdminCommand : SimCommand
{
    /// <summary>The console command's name (here always "weathered").</summary>
    public string Key { get; init; } = "";

    /// <summary>The words after it, joined by spaces ("off", "reset --yes", "show #12.3").</summary>
    public string Args { get; init; } = "";

    public const int MaxKey = 32;
    public const int MaxArgs = 256;

    /// <summary>The byte form the net shim's codec writes (the tick travels beside it).</summary>
    public static void Write(BinaryWriter w, PzaAdminCommand c)
    {
        w.Write((byte)1);
        w.Write(Cut(c.Key, MaxKey));
        w.Write(Cut(c.Args, MaxArgs));
    }

    /// <summary>Reads <see cref="Write"/>'s bytes back for <paramref name="tick"/>; throws InvalidDataException on anything else.</summary>
    public static PzaAdminCommand Read(BinaryReader r, long tick)
    {
        try
        {
            if (r.ReadByte() is var v && v != 1) throw new InvalidDataException($"admin command version {v}");
            string key = r.ReadString(), args = r.ReadString();
            if (key.Length > MaxKey || args.Length > MaxArgs) throw new InvalidDataException("admin command too long");
            return new PzaAdminCommand { Tick = tick, Key = key, Args = args };
        }
        catch (FormatException e)
        {
            throw new InvalidDataException("a bad admin command: " + e.Message, e);
        }
    }

    static string Cut(string? s, int n)
    {
        if (s is null) return "";
        if (s.Length <= n) return s;
        return char.IsHighSurrogate(s[n - 1]) ? s[..(n - 1)] : s[..n];   // never split a surrogate pair
    }
}

/// <summary>A server's PZA admin list: one verified identity a line, text after '#' and blank lines ignored; re-read when the file changes;
/// a missing or unreadable file means nobody.</summary>
public sealed class AdminList(Func<string> path)
{
    readonly object _lock = new();
    HashSet<string> _ids = new(StringComparer.Ordinal);
    (bool Exists, DateTime Written, long Length) _stamp = (false, DateTime.MinValue, -1);

    public static HashSet<string> Parse(string text)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            int hash = raw.IndexOf('#');
            var line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length > 0 && line.Length <= 128) ids.Add(line);
        }
        return ids;
    }

    /// <summary>Whether <paramref name="identity"/> is on the list as the file says now.</summary>
    public bool Contains(string? identity)
    {
        if (string.IsNullOrEmpty(identity)) return false;
        lock (_lock)
        {
            Refresh(false);
            return _ids.Contains(identity);
        }
    }

    /// <summary>The number of identities, after a re-read (forced by <paramref name="force"/>).</summary>
    public int Count(bool force = false)
    {
        lock (_lock)
        {
            Refresh(force);
            return _ids.Count;
        }
    }

    void Refresh(bool force)
    {
        try
        {
            var p = path();
            var info = new FileInfo(p);
            var stamp = info.Exists ? (true, info.LastWriteTimeUtc, info.Length) : (false, DateTime.MinValue, -1L);
            if (!force && stamp == _stamp) return;
            _stamp = stamp;
            _ids = info.Exists && info.Length <= 1 << 20 ? Parse(File.ReadAllText(p)) : new HashSet<string>(StringComparer.Ordinal);
        }
        catch
        {
            _ids = new HashSet<string>(StringComparer.Ordinal);   // unreadable: nobody
            _stamp = (false, DateTime.MinValue, -1);
        }
    }
}

public static class Admin
{
    public const string Key = "weathered";
    public const string Usage = "weathered [help | status | on | off | reset [--yes] | reload | show <character>]";

    /// <summary>The server's PZA admins (beside Meitou's own multiplayer allowlist.txt).</summary>
    public static readonly AdminList Admins = new(() => DataFolder.Folder("multiplayer", "pza-admins.txt"));

    /// <summary>Who gave a command: set by the net shim (a seat's verified identity, "server" for seat 0); null before 0.27.1.</summary>
    public static Func<World, SimCommand, string>? WhoOf;

    /// <summary>Answers the seat that gave a command in its message line (world.Post): set by the net shim; null before 0.27.1.</summary>
    public static Action<World, SimCommand, string>? Reply;

    /// <summary>Answers to post at the next inputs phase (the shim's refusals: its check runs between ticks).</summary>
    public static readonly ConcurrentQueue<(SimCommand Command, string Text)> PendingReplies = new();

    /// <summary>The newest admin result in this process, for `weathered status`.</summary>
    public static volatile string? LastResult;

    /// <summary>The language file's folder (for reload).</summary>
    public static string? Folder;

    /// <summary>The console command (host's thread). <paramref name="joined"/>: this game is a replica of a server.</summary>
    public static string Console(ConsoleCommandContext ctx, bool joined)
    {
        var args = ctx.Arguments.Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        string sub = args.Count == 0 ? "help" : args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToList();
        switch (sub)
        {
            case "help":
                return Help();
            case "status":
                return joined ? RemoteStatus() : LocalStatus();
            case "show":
            {
                string who = rest.Count > 0 ? string.Join(' ', rest) : ctx.Selected.Count > 0 ? "#" + ctx.Selected[0] : "";
                if (who.Length == 0) return "weathered show: name a character (part of the name, or #slot.generation), or select one";
                if (!joined) return Show(WearSystem.Shown, who);
                return Send(ctx, joined, "show " + who);
            }
            case "on" or "off" or "reload":
                return Send(ctx, joined, sub);
            case "reset":
                if (!rest.Any(a => a == "--yes"))
                    return joined
                        ? "weathered reset: would clear the server's kept wear of every player character (NPC looks are not kept). Add --yes to do it."
                        : $"weathered reset: would clear the kept wear of {WearSystem.Info?.Kept ?? 0} worn items (NPC looks are not kept; on/off stays). Add --yes to do it.";
                return Send(ctx, joined, "reset --yes");
            default:
                return $"weathered: no subcommand '{sub}'.\n" + Help();
        }
    }

    static string Send(ConsoleCommandContext ctx, bool joined, string args)
    {
        if (joined && !WeatheredMod.NetRegistered)
            return $"weathered {args}: admin commands from a joined game need Meitou 0.27.1+ (the networked mod API) on both sides.";
        ctx.Enqueue(new PzaAdminCommand { Tick = ctx.Tick, Key = Key, Args = args });
        return joined
            ? $"weathered {args}: sent to the server; its answer comes in the message line (only an admin on the server's pza-admins.txt is taken)."
            : $"weathered {args}: queued for the next tick; the result goes to the log{(Reply is null ? "" : " and the message line")} (and `weathered status`).";
    }

    public static string Help() => Strings.T("weathered.cmd.help");

    static string LocalStatus()
    {
        var i = WearSystem.Info;
        var sb = new StringBuilder();
        sb.Append($"Weathered gear (PZA's Wildlife {WeatheredMod.Version}): setting {(WeatheredMod.Settings.On ? "On" : "Off")}, look {WeatheredMod.Settings.Look}, NPCs {(WeatheredMod.Settings.Npcs ? "on" : "off")}");
        if (i is null) sb.Append("; no world running yet");
        else
            sb.Append($"; this world {(i.WorldOn ? "ON" : "OFF")} (saved with the world); {i.Kept} worn items' wear kept; last wear step at game hour {i.GameHour:0.0}, "
                      + $"{i.People} characters drawn ({i.Tints} tints planned, at most {Planner.MaxTargets}); NPC looks round {(i.Seats ? $"{i.Anchors} player characters (no camera: a server)" : "the camera")}");
        sb.Append($"; multiplayer: {(WeatheredMod.NetRegistered ? "the server sends its tints (net shim registered)" : "single player only on this Meitou (needs 0.27.1+)")}");
        if (WeatheredMod.NetRegistered) sb.Append($"; pza-admins.txt: {Admins.Count()} identities");
        if (LastResult is { } last) sb.Append($"; last admin command: {last}");
        return sb.ToString();
    }

    static string RemoteStatus()
    {
        if (!WeatheredMod.NetRegistered)
            return $"Weathered gear (PZA's Wildlife {WeatheredMod.Version}): joined game; wear runs on the server, and this Meitou cannot receive its tints (needs 0.27.1+).";
        if (WeatheredMod.LastRemote is not { } v)
            return $"Weathered gear (PZA's Wildlife {WeatheredMod.Version}): joined game; wear runs on the server; no tints received from it yet (is the mod on there?).";
        return $"Weathered gear (PZA's Wildlife {WeatheredMod.Version}): joined game; the server's wear is {(v.On ? "ON" : "OFF")}; it sends {v.People.Count} characters, {v.Tints} tints "
               + $"(at most {Planner.MaxTargets}), step {v.Serial}; this game draws {WeatheredMod.Drawn} of them; your setting {(WeatheredMod.Settings.On ? "On" : "Off")}"
               + (LastResult is { } last ? $"; last admin answer: {last}" : "");
    }

    /// <summary>One character's per-slot wear from <paramref name="shown"/>: by #slot.generation, else by name (whole, then part).</summary>
    public static string Show(IReadOnlyList<WearSystem.ShownCharacter>? shown, string who)
    {
        if (shown is null || shown.Count == 0) return "weathered show: no player character's wear yet (it is worked out once a game minute)";
        WearSystem.ShownCharacter? c = null;
        if (who.StartsWith('#') && ParseId(who[1..]) is { } id) c = shown.FirstOrDefault(s => s.Id == id);
        c ??= shown.FirstOrDefault(s => string.Equals(s.Name, who, StringComparison.OrdinalIgnoreCase))
              ?? shown.FirstOrDefault(s => s.Name.Contains(who, StringComparison.OrdinalIgnoreCase));
        if (c is null) return $"weathered show: '{who}' is not one of the players' characters (NPC looks are worked out, not kept)";
        if (c.Slots.Count == 0) return $"{c.Name} (#{c.Id}): nothing worn that weathers";
        return $"{c.Name} (#{c.Id}): " + string.Join(", ", c.Slots.Select(s =>
            string.Create(CultureInfo.InvariantCulture, $"{s.Slot} {s.Item} dust {s.Wear.Dust:0.00} grime {s.Wear.Grime:0.00} fade {s.Wear.Fade:0.00}")));
    }

    static CharacterId? ParseId(string s)
    {
        var parts = s.Split('.');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int gen) ? new CharacterId(slot, gen) : null;
    }

    /// <summary>Runs an admin command on the world (WearSystem.Inputs, serial): the server's check already took it. Logged and answered.</summary>
    public static void Run(WearSystem sys, World world, PzaAdminCommand cmd)
    {
        string who = WhoOf?.Invoke(world, cmd) ?? (WeatheredMod.NetRegistered ? "server" : "single player");
        var words = cmd.Args.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string sub = words.Length == 0 ? "" : words[0].ToLowerInvariant();
        string result;
        switch (sub)
        {
            case "on" or "off":
                bool was = sys.WorldOn;
                sys.WorldOn = sub == "on";
                result = was == sys.WorldOn ? $"already {sub} for this world" : $"wear {sub.ToUpperInvariant()} for this world (saved with the world)";
                break;
            case "reset":
                if (!words.Contains("--yes")) { result = $"would clear the kept wear of {sys.Store.Count} worn items; add --yes"; break; }
                int n = sys.Reset();
                result = $"cleared the kept wear of {n} worn items (on/off stays {(sys.WorldOn ? "on" : "off")})";
                break;
            case "reload":
                int admins = Admins.Count(force: true);
                if (Folder is { } f) Strings.Text.Init(f, global::Meitou.Localisation.Loc.Language?.Code ?? "en", PZA.Wildlife.Meitou.Driver.Settings.Language, "lang/meitou.{code}.txt").ToList();
                result = $"re-read pza-admins.txt ({admins} identities) and the language file; the server's own settings are read at every wear step "
                         + $"(now: {(WeatheredMod.Settings.On ? "On" : "Off")}, look {WeatheredMod.Settings.Look}, NPCs {(WeatheredMod.Settings.Npcs ? "on" : "off")})";
                break;
            case "show":
                result = Show(WearSystem.Shown, string.Join(' ', words.Skip(1)));
                break;
            default:
                result = $"no admin subcommand '{sub}' (help: weathered help)";
                break;
        }
        Log.Line($"admin: {who} ran \"{cmd.Key} {cmd.Args}\" -> {result}");
        LastResult = $"{cmd.Key} {cmd.Args}: {result}";
        Reply?.Invoke(world, cmd, $"{cmd.Key} {cmd.Args}: {result}");
    }

    /// <summary>The server's check of a remote seat's admin command (called by the net shim). Logs a refusal and queues its answer.</summary>
    public static bool Allowed(World world, SimCommand cmd, int seat, string? identity, string args)
    {
        if (seat == 0) return true;
        if (Admins.Contains(identity)) return true;
        Log.Line($"admin: refused \"{Key} {args}\" from {identity ?? $"seat {seat} with no identity"} (not on pza-admins.txt)");
        if (PendingReplies.Count < 64) PendingReplies.Enqueue((cmd, "admin command: you are not on this server's PZA admin list"));
        return false;
    }

    /// <summary>Posts the queued answers (WearSystem.Inputs, serial).</summary>
    public static void Drain(World world)
    {
        while (PendingReplies.TryDequeue(out var r)) Reply?.Invoke(world, r.Command, r.Text);
    }
}
