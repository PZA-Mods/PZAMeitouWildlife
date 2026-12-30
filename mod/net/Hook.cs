// PZA's Wildlife for Meitou: the net shim (worn gear's tints for a server's players). Author: PZA. Licence: GPLv3 or later.
// Registers, with Meitou's networked mod API (0.27.1 nightlies, code-mod API 9):
//   - the tints' snapshot extra (pza.wildlife:tints), whose byte form is TintView's own;
//   - the admin command (pza.wildlife:admin, PzaAdminCommand { Key, Args }) a joined player's `weathered on|off|reset|reload|show` sends. The
//     server takes it only from seat 0 or a seat whose verified identity (PlayerSeat.PlayerId) is on its pza-admins.txt (Admin.Allowed logs
//     every refusal), and the world's answer goes back to that seat's message line with world.Post.
// The main assembly calls Hook.Register by reflection, and only when ModContext has RegisterSnapshotExtra.
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;
using PZA.Weathered.Meitou;

namespace PZA.Weathered.Net;

public static class Hook
{
    public static void Register(ModContext context)
    {
        context.RegisterSnapshotExtra(TintView.Name, new TintCodec());
        context.RegisterCommand("admin", new AdminCodec(), Allow);
        Admin.WhoOf = Who;
        Admin.Reply = static (world, command, text) => world.Post(command, text);
    }

    /// <summary>The server's check of a remote seat's admin command (between ticks or in the inputs phase).</summary>
    public static bool Allow(World world, PzaAdminCommand command)
    {
        if (world.Players.SeatOf(command) is not { } seat) return false;
        return Admin.Allowed(world, command, seat.Id, seat.PlayerId, command.Args);
    }

    /// <summary>Who gave a command, for the admin log: "server" for seat 0, else the seat's verified identity (never a name or an address).</summary>
    public static string Who(World world, SimCommand command) =>
        world.Players.SeatOf(command) is { Id: > 0 } seat ? seat.PlayerId ?? $"seat {seat.Id} with no identity" : "server";
}

public sealed class TintCodec : ISnapshotExtraCodec<TintView>
{
    public void Write(BinaryWriter writer, TintView extra) => TintView.Write(writer, extra);

    public TintView Read(BinaryReader reader) => TintView.Read(reader);
}

public sealed class AdminCodec : ICommandCodec<PzaAdminCommand>
{
    public void Write(BinaryWriter writer, PzaAdminCommand command) => PzaAdminCommand.Write(writer, command);

    public PzaAdminCommand Read(BinaryReader reader, long tick) => PzaAdminCommand.Read(reader, tick);
}
