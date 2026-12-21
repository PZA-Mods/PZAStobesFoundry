// Stobe's Foundry by PZA in multiplayer: the registrations (code-mod API 9). Author: PZA. Licence: GPLv3 or later.
// Built against a Meitou nightly with multiplayer and loaded by PZAAirCombat.Meitou.dll only where ModContext has RegisterCommand, so an
// older Meitou never touches it. It sits at the mod folder's root (multiplayer parity hashes it) and is not in meitou.json's assemblies.
// Phase 1 (0.17.12): the "air" admin command only; the guns, shells and charges as player commands and the air view as a snapshot extra
// are the later port.
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;

namespace PZA.AirCombat.Meitou.Net;

public static class Hook
{
    public static void Register(ModContext context)
    {
        NetRules.SeatOf = (world, command) => world.Players.SeatOf(command) is { } seat ? new SeatInfo(seat.Id, seat.Faction.Index, seat.PlayerId) : null;
        NetRules.Reply = (world, command, text) => world.Post(command, text);
        context.RegisterCommand<AirAdmin>("admin", new AdminCodec(), NetRules.Allow);
    }

    sealed class AdminCodec : ICommandCodec<AirAdmin>
    {
        public void Write(BinaryWriter writer, AirAdmin command) => CommandWire.Write(writer, command);
        public AirAdmin Read(BinaryReader reader, long tick) => CommandWire.ReadAdmin(reader, tick);
    }
}
