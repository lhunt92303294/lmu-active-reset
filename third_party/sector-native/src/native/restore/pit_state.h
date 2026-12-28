// LMU Active Reset (MIT, change to Sector's reset module): LMU's own "in the pits" state of the player's car.
//
// After a restore from the garage LMU kept that state, although the car is on track, and gave a pit speeding penalty
// a moment later. The restore clears it together with the car, in the same transaction (compare, write, read back,
// roll back), as a genuine pit exit does.
//
// The place is found by the app in the running LMU (the position restore's resolver) and passed as addresses. It is used
// only when it proves to belong to this car: the app also passes where it found LMU's lap-count state, which must be
// the very address this module uses for it, found another way. Any doubt: nothing is planned and the restore goes on
// without it.
#pragma once
#include "vehicle_memory_bindings.h"
#include <cstring>

namespace sector_pit {

// Outcome for the app's log (sector_carry::Header.pit_result; pit_detail = state | flag << 8).
enum Result : uint64_t {
    not_looked = 0,
    no_address = 1,    // the app gave no place (not found, or the checkpoint was not saved on track)
    already_clear = 2,
    planned = 3,       // both values are cleared with this restore
    other_car = 4,     // the place does not belong to this car
    unexpected = 5,    // values LMU never uses there
    unreadable = 6,
    no_room = 7,
};

constexpr uint32_t flag_offset = RESTORE_PIT_FLAG_OFFSET;
constexpr int32_t max_state = 6;

template <class Read>
Result plan(uintptr_t scoring, uint64_t count_address, uint64_t state_address, RestoreBindings &bindings,
            RestorePlan &out, uint64_t &detail, Read read) {
    detail = 0;
    bindings.address[RESTORE_PIT_SLOT] = 0;
    if (!count_address || !state_address)
        return no_address;
    // same car, and the same part of its structure (never past the lap state's neighbourhood)
    if (!scoring || count_address != scoring + 0x160 || state_address >= count_address ||
        count_address - state_address > 0x20000 || state_address % 4)
        return other_car;
    int32_t state = 0;
    unsigned char flag = 0;
    if (!read(static_cast<uintptr_t>(state_address), &state, sizeof(state)) ||
        !read(static_cast<uintptr_t>(state_address + flag_offset), &flag, sizeof(flag)))
        return unreadable;
    detail = static_cast<uint32_t>(state) & 0xff;
    detail |= static_cast<uint64_t>(flag) << 8;
    if (state < 0 || state > max_state || flag > 1)
        return unexpected;
    if (!state && !flag)
        return already_clear;
    if (out.count > RESTORE_MAX_FIELDS - 2)
        return no_room;
    bindings.address[RESTORE_PIT_SLOT] = static_cast<uintptr_t>(state_address);
    auto &s = out.fields[out.count++];
    s = {};
    s.object_slot = RESTORE_PIT_SLOT;
    s.field_offset = 0;
    s.size = sizeof(state);
    std::memcpy(s.expected, &state, sizeof(state));
    auto &f = out.fields[out.count++];
    f = {};
    f.object_slot = RESTORE_PIT_SLOT;
    f.field_offset = flag_offset;
    f.size = sizeof(flag);
    f.expected[0] = flag;
    return planned;
}

} // namespace sector_pit
