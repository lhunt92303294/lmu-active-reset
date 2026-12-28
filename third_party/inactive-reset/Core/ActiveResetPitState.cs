// Part of LMU Active Reset, added to the vendored Inactive Reset core (Active Reset patch 48, v0.23.1).
namespace InactiveReset.Core;

/// <summary>Where LMU keeps its "in the pits" state of the player's car, for the exact restore after the pits (Sector's
/// module clears it together with the car, see sector-native restore\pit_state.h). Only reads.</summary>
public sealed record PitPlace(ulong CountAddress, ulong StateAddress, int State, int Flag)
{
    /// <summary>pitFlag sits this far behind pitState (SpotTableResolver.FindPitState finds them as such a pair).</summary>
    public const ulong FlagOffset = 0x10;

    /// <summary>The place in the running LMU, or null with the reason.</summary>
    public static PitPlace? Find(GameSession session, out string why)
    {
        why = "";
        var reader = new LiveStateReader(session);
        int slot = reader.ResolveSlotIndex();
        if (slot is < 0 or >= 104) { why = "no player car"; return null; }
        ulong At(string field) => session.Offsets.Containers.FieldAddress(session.ModuleBase, slot, field);
        ulong count = At("countLapFlag"), state = At("pitState"), flag = At("pitFlag");
        if (flag != state + FlagOffset || state >= count) { why = "LMU's pit state is not where it is expected"; return null; }
        var now = new LapValidityController(session).Read(slot);
        return new PitPlace(count, state, now.PitState, now.PitFlag ? 1 : 0);
    }
}
