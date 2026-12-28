// LMU Active Reset (MIT, change to Sector's reset module): carry the saved checkpoint across a car rebuild.
//
// LMU rebuilds the player's car when it leaves the garage. Sector's host then stops (HOST_STOP_LIFECYCLE) and the
// listener loads a fresh copy of this module, so the checkpoint in the old adapter is gone. Every successful save
// therefore also copies the saved, pointer-free checkpoint into a named section of the LMU process
// ("Local\AR_SectorCarry_<pid>"). The section outlives the module that wrote it (the handle is never closed). A later
// module copy may adopt it for one restore when the app arms it (armed + armed_tick, written by LMU Active Reset),
// then plans everything except the suspension joints against the rebuilt car's own bindings.
#pragma once
#include "vehicle_state_reader.h"
#include "aerodynamic_state.h"
#include "tire_puncture_state.h"
#include <cwchar>
#include <type_traits>

namespace sector_carry {

constexpr uint32_t magic = 0x59524341; // "ACRY"
constexpr uint32_t version = 5;
constexpr uint32_t max_nodes = sector_puncture::max_nodes;

// Result codes the module writes for the app (header.result; header.detail carries a sub-code).
enum Result : uint64_t {
    none = 0,
    adopted = 1,            // carried checkpoint taken over, planning follows
    planned = 2,            // plan ready (detail = fields)
    not_armed = 10,
    stale = 11,             // armed too long ago, or for another process
    wheel_state = 20,       // deformed / detached wheel, or a flat tyre now
    tyre_layout = 30,       // tread node count / compound differ (detail = wheel)
    prepare_failed = 40,    // Sector's preparation refused (detail = checkpoint_diag)
    configuration = 41,     // the car's configuration differs (detail = Diag::config_diff bits)
    plan_failed = 50,       // a later planning step refused (detail = step)
    read_failed = 60,       // the rebuilt car could not be read
};

struct Node {
    double coefficients[LMU_PUNCTURE_COEFFICIENTS];
    uint64_t history[2];
};
struct Tire {
    unsigned char wheel_flat, model_flat, pad[6];
    double pressure, wear, gas[2], model[8], response[6];
    double rim;
    uint64_t material_token;
    sector_puncture::Row rows[sector_puncture::row_count];
    uint32_t node_count, pad2;
    Node nodes[max_nodes];
};
struct Data {
    SnapshotFrame saved;
    WheelDeformation deformation[4];
    unsigned char deformed[4];
    int32_t sector;
    sector_aero::State aero;
    float exported[24];
    float collision_mass;
    uint32_t has_collision;
    double position[3], orientation[9], velocity[3], omega[3];
    double angular[4], dt[4], horizon[4];
    Tire tires[4];
};
static_assert(std::is_trivially_copyable<Data>::value, "carry data must be plain bytes");

// Fixed layout, read by the app (SectorCarry.cs): keep the offsets.
struct Header {
    uint32_t magic, version;           // 0, 4
    volatile LONG64 sequence;          // 8: +1 per carried save
    volatile LONG ready;               // 16: 1 = data complete
    volatile LONG armed;               // 20: set by the app for one restore
    volatile uint64_t armed_tick;      // 24: GetTickCount64 when armed
    volatile uint64_t result;          // 32: Result of the last adoption / planning
    volatile uint64_t detail;          // 40
    uint32_t pid, reserved;            // 48
    uint64_t data_size;                // 56
    volatile uint64_t adoptions;       // 64: carried restores planned
    // LMU's pit state of the player's car, found by the app before it arms (0 = leave it alone), see pit_state.h
    volatile uint64_t pit_count_address; // 72: the lap-count state, to prove it is this car
    volatile uint64_t pit_state_address; // 80
    volatile uint64_t pit_result;        // 88: sector_pit::Result of the last planning
    volatile uint64_t pit_detail;        // 96
    uint64_t pad[3];                     // to 128
};
static_assert(sizeof(Header) == 128, "carry header ABI");

// v0.14.7: what the module compared for the last adoption (read by the app for the Copy log).
struct Diag {
    uint64_t config_diff;        // bit 0 fuel density, 1 engine type, 2 wheel base inertia, 3 wheel inertia factor,
                                 // 4 engine channels, 5 powertrain control tables, 6 gear count, 7 shift timing
    uint64_t aero_changed;       // 1 = another aero setup: the rebuilt car's aero kept
    double disc_saved[4], disc_current[4];     // wheel +0x5D8 (brake disc term of the wheel inertia)
    double term4b8_saved[4], term4b8_current[4];
    double rim_saved[4], rim_current[4];
    double pressure_saved[4], pressure_current[4]; // wheel +0x3B8
};

struct Section {
    Header header;
    Data data;
    Diag diag;
};

// Opens (or creates) the process's carry section. Never closed: it must outlive this module copy.
inline Section *open_section() {
    wchar_t name[64];
    swprintf(name, 64, L"Local\\AR_SectorCarry_%lu", GetCurrentProcessId());
    const uint64_t size = sizeof(Section);
    HANDLE mapping = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE,
                                        static_cast<DWORD>(size >> 32), static_cast<DWORD>(size), name);
    if (!mapping)
        return nullptr;
    auto *section = static_cast<Section *>(MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, size));
    if (!section)
        return nullptr;
    if (section->header.magic != magic || section->header.version != version ||
        section->header.data_size != sizeof(Data)) {
        // a new section (zeroed by Windows) or another layout: start empty
        section->header.ready = 0;
        section->header.armed = 0;
        section->header.sequence = 0;
        section->header.data_size = sizeof(Data);
        section->header.pid = GetCurrentProcessId();
        section->header.version = version;
        section->header.magic = magic;
    }
    return section;
}

inline void set_result(Section *s, uint64_t result, uint64_t detail) {
    if (!s)
        return;
    s->header.detail = detail;
    s->header.result = result;
}

// Armed by the app within the last 15 s for this process, with complete data.
inline bool armed(const Section *s) {
    return s && s->header.magic == magic && s->header.ready == 1 && s->header.armed == 1 &&
           s->header.pid == GetCurrentProcessId() && GetTickCount64() >= s->header.armed_tick &&
           GetTickCount64() - s->header.armed_tick < 15000;
}

} // namespace sector_carry
