#include "vehicle_restore_adapter.h"
#include "vehicle_checkpoint.h"
#include "aerodynamic_state.h"
#include "tire_puncture_state.h"
#include "suspension_attachment_state.h"
#include "detached_component_transaction.h"
#include "../runtime/native_lock_witness.h"
#include "../runtime/lmu_build_layout.h" // Active Reset: per-build offsets
#include "sector_carry.h"                     // Active Reset: checkpoint carried across a car rebuild
#include "pit_state.h"                        // Active Reset: LMU's "in the pits" state ends with a carried restore
#include <cmath>
#include <cstring>
#include <new>

struct VehicleRestoreAdapter {
    VehicleRestoreHost host;
    VehicleRestoreContext context;
    ResetIdentity saved_identity;
    uint64_t saved_epoch;
    uint64_t bound_tick_ms;
    VehicleCaptureCause capture_cause = VehicleCaptureCause::none;
    int capture_detail = 0; // Active Reset: the check that refused a save (checkpoint_diag), for the report
    bool bound, occupied, held, quarantined;
    SnapshotFrame saved, current;
    WheelDeformation saved_deformation[4], current_deformation[4];
    unsigned char saved_deformed[4], current_deformed[4];
    double saved_hinge_axes[64][6], current_hinge_axes[64][6];
    sector_aero::State saved_aero, current_aero;
    sector_puncture::State current_puncture;
    std::unique_ptr<sector_puncture::State> saved_puncture;
    RestoreBindings bindings;
    uintptr_t scoring;
    int32_t saved_sector;
    VehicleCheckpointWorkspace *workspace;
    ContactBatchFlow contacts;
    double saved_angular[4], saved_dt[4], saved_horizon[4];
    float saved_export[24];
    float saved_collision_mass;
    double saved_position[3], saved_orientation[9];
    double saved_velocity[3], saved_omega[3];
    std::unique_ptr<sector_bodywork::Transaction> bodywork;
    sector_bodywork::Checkpoint saved_bodywork;
    uint64_t graphics_generation = 0;
    bool bodywork_applied = false;
    sector_bodywork::Report bodywork_report;
    sector_attachment::SuspensionCheckpoint saved_suspension;
    std::unique_ptr<sector_attachment::RegistryTransaction> attachment;
    unsigned detached_mask = 0;
    bool attachment_applied = false;
    // Active Reset: the carry section and whether the saved checkpoint came from it (a rebuilt car: no bodywork,
    // suspension joints and hinge axes stay as the rebuilt car has them).
    sector_carry::Section *carry = nullptr;
    bool carried = false;
#ifdef LMU_VEHICLE_ADAPTER_FIXTURE
    VehicleFixtureReader reader = vehicle_read_25661166;
    uintptr_t fixture_scoring;
#endif
};
static bool prepare_contacts(VehicleRestoreAdapter *);
template <typename T> static bool field(uintptr_t address, T &value);

static bool read_failed(VehicleRestoreAdapter *adapter, VehicleCaptureCause cause) {
    adapter->capture_cause = cause;
    return false;
}

static int capture_failed(VehicleRestoreAdapter *adapter, VehicleCaptureCause cause) {
    adapter->capture_cause = cause;
    return 1;
}

template <typename T, size_t N> static bool finite(const T (&values)[N]) {
    for (auto value : values)
        if (!std::isfinite(value))
            return false;
    return true;
}
template <typename T> static bool rotation(const T *matrix) {
    for (unsigned i = 0; i < 3; ++i)
        for (unsigned j = 0; j < 3; ++j) {
            double product = 0;
            for (unsigned k = 0; k < 3; ++k)
                product += double(matrix[i * 3 + k]) * matrix[j * 3 + k];
            if (!std::isfinite(product) || std::fabs(product - double(i == j)) > 1e-3)
                return false;
        }
    const double determinant =
        double(matrix[0]) * (double(matrix[4]) * matrix[8] - double(matrix[5]) * matrix[7]) -
        double(matrix[1]) * (double(matrix[3]) * matrix[8] - double(matrix[5]) * matrix[6]) +
        double(matrix[2]) * (double(matrix[3]) * matrix[7] - double(matrix[4]) * matrix[6]);
    return std::fabs(determinant - 1) <= 1e-3;
}

static int owner(void *user, uint64_t epoch) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    return adapter && adapter->bound && !adapter->quarantined && epoch == adapter->context.epoch &&
           GetCurrentThreadId() == adapter->host.owner_thread &&
           native_lock_witness(adapter->host.native_lock).held_by_caller &&
           native_lock_witness(adapter->host.control_lock).held_by_caller &&
           adapter->host.pinned(adapter->host.user, &adapter->context) &&
           // Active Reset: a carried restore leaves the bodywork alone, so it pins no graphics (enter)
           (!adapter->held || !adapter->bodywork || adapter->carried ||
            graphics_pin_valid(adapter->host.graphics_lifetime, adapter->graphics_generation));
}

// Active Reset: the ownership check at the start and end of a stage - always complete, also with the fast restore.
static int stage_owner(VehicleRestoreAdapter *adapter, uint64_t epoch) {
    if (adapter && adapter->host.check_next)
        adapter->host.check_next(adapter->host.user);
    return owner(adapter, epoch);
}
static int batch_owner(void *user, uint64_t epoch) {
    return stage_owner(static_cast<VehicleRestoreAdapter *>(user), epoch); // LMU's own code runs between these
}

static bool same_identity(const ResetIdentity &a, const ResetIdentity &b) {
    return std::memcmp(&a, &b, sizeof(a)) == 0;
}

static bool graphics_pinned(void *user) {
    auto *a = static_cast<VehicleRestoreAdapter *>(user);
    return owner(a, a->context.epoch) &&
           graphics_pin_valid(a->host.graphics_lifetime, a->graphics_generation);
}
static uint64_t graphics_generation(void *user) {
    return static_cast<VehicleRestoreAdapter *>(user)->graphics_generation;
}
static bool graphics_read(void *, uintptr_t address, void *out, size_t size) {
    SIZE_T count = 0;
    return ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void *>(address), out, size,
                             &count) &&
           count == size;
}
static bool graphics_write(void *, uintptr_t address, const void *value, size_t size) {
    // Do not let WriteProcessMemory temporarily change a protected page. The
    // admitted CPU buffers and metadata must already be ordinary writable RAM.
    uintptr_t cursor = address;
    while (cursor < address + size) {
        MEMORY_BASIC_INFORMATION page{};
        if (VirtualQuery(reinterpret_cast<void *>(cursor), &page, sizeof(page)) != sizeof(page) ||
            page.State != MEM_COMMIT ||
            (page.Protect != PAGE_READWRITE && page.Protect != PAGE_WRITECOPY))
            return false;
        const auto end = reinterpret_cast<uintptr_t>(page.BaseAddress) + page.RegionSize;
        if (end <= cursor)
            return false;
        cursor = end;
    }
    SIZE_T count = 0;
    return WriteProcessMemory(GetCurrentProcess(), reinterpret_cast<void *>(address), value, size,
                              &count) &&
           count == size;
}
static bool graphics_lock(void *, uintptr_t address) {
    return TryEnterCriticalSection(reinterpret_cast<CRITICAL_SECTION *>(address)) != 0;
}
static void graphics_unlock(void *, uintptr_t address) {
    LeaveCriticalSection(reinterpret_cast<CRITICAL_SECTION *>(address));
}
static bool pin_graphics(VehicleRestoreAdapter *a) {
    a->bodywork_report = {};
    if (graphics_try_pin(a->host.graphics_lifetime, &a->graphics_generation))
        return true;
    a->bodywork_report.result = sector_bodywork::Result::busy;
    return false;
}
static void release_graphics(VehicleRestoreAdapter *a) {
    graphics_release_pin(a->host.graphics_lifetime);
    a->graphics_generation = 0;
}

static bool read_current(VehicleRestoreAdapter *adapter, bool restoring = false) {
    const auto &context = adapter->context;
    if (!stage_owner(adapter, context.epoch))
        return read_failed(adapter, VehicleCaptureCause::owner);
#ifdef LMU_VEHICLE_ADAPTER_FIXTURE
    const auto reader = adapter->reader;
#else
    const auto reader = restoring && adapter->host.restore_detached_wheels
                            ? vehicle_read_detached_25661166
                            : vehicle_read_25661166;
#endif
    if (!reader(adapter->host.module_base, context.physics, context.epoch, context.simulation_time,
                &adapter->current, &adapter->bindings))
        return read_failed(adapter, VehicleCaptureCause::physical_state);
    if (!stage_owner(adapter, context.epoch))
        return read_failed(adapter, VehicleCaptureCause::owner);
    if (!sector_aero::capture(context.physics, adapter->current_aero, field<double>))
        return read_failed(adapter, VehicleCaptureCause::aero_state);
    for (unsigned w = 0; w < 4; ++w) {
        const auto wheel = adapter->bindings.address[RESTORE_WHEEL_BASE + w];
        if (!field(wheel + LMU_WHEEL(0x302), adapter->current_deformed[w]) ||
            !field(wheel + LMU_WHEEL(0x308), adapter->current_deformation[w]) ||
            adapter->current_deformed[w] != adapter->current.wheel_phase[w].spin.deformed)
            return read_failed(adapter, VehicleCaptureCause::wheel_deformation);
    }
    adapter->detached_mask = 0;
    for (unsigned w = 0; w < 4; ++w)
        if (!adapter->current.wheel_phase[w].spin.attached)
            adapter->detached_mask |= 1u << w;
    if ((adapter->detached_mask && (!restoring || !adapter->host.restore_detached_wheels)) ||
        !wheel_phase_detached_valid(adapter->current.wheel_phase, adapter->current_deformation,
                                    adapter->current.bodies, adapter->current.total_count,
                                    adapter->detached_mask))
        return read_failed(adapter, VehicleCaptureCause::wheel_deformation);
    // PureHinge stores its two physical alignment axes separately from the
    // solver row basis at +0xa8/+0x150. Impact repair changes the body-B axis
    // at +0x68 through native setter 3F4D90 (parameter 3).
    for (unsigned i = 0; i < adapter->current.constraint_count; ++i) {
        if (adapter->current.recipes[i].kind != CONSTRAINT_HINGE)
            continue;
        auto &axes = adapter->current_hinge_axes[i];
        if (!field(adapter->bindings.address[RESTORE_CONSTRAINT_BASE + i] + 0x50, axes) ||
            !finite(axes))
            return read_failed(adapter, VehicleCaptureCause::hinge_axes);
        for (unsigned side = 0; side < 2; ++side) {
            double norm = 0;
            for (unsigned k = 0; k < 3; ++k)
                norm += axes[side * 3 + k] * axes[side * 3 + k];
            if (std::fabs(norm - 1) > 1e-3)
                return read_failed(adapter, VehicleCaptureCause::hinge_axes);
        }
    }
    if (adapter->host.collision_vehicle)
        adapter->bindings.address[RESTORE_COLLISION_EXPORT_SLOT] =
            adapter->host.collision_vehicle + LMU_VEH_EXPORT;
    if (!sector_puncture::capture(
            adapter->bindings, adapter->current_puncture,
            [](uintptr_t address, auto &value) { return field(address, value); }))
        return read_failed(adapter, VehicleCaptureCause::puncture_state);
    return true;
}

// Active Reset: copy the checkpoint just saved into the carry section (pointer-free values only).
static void write_carry(VehicleRestoreAdapter *a) {
    auto *s = a->carry;
    if (!s || !a->saved_puncture)
        return;
    InterlockedExchange(&s->header.ready, 0);
    InterlockedExchange(&s->header.armed, 0);
    auto &d = s->data;
    d.saved = a->saved;
    std::memcpy(d.deformation, a->saved_deformation, sizeof(d.deformation));
    std::memcpy(d.deformed, a->saved_deformed, sizeof(d.deformed));
    d.sector = a->saved_sector;
    d.aero = a->saved_aero;
    d.has_collision = a->host.collision_vehicle ? 1 : 0;
    std::memcpy(d.exported, a->saved_export, sizeof(d.exported));
    d.collision_mass = a->saved_collision_mass;
    std::memcpy(d.position, a->saved_position, sizeof(d.position));
    std::memcpy(d.orientation, a->saved_orientation, sizeof(d.orientation));
    std::memcpy(d.velocity, a->saved_velocity, sizeof(d.velocity));
    std::memcpy(d.omega, a->saved_omega, sizeof(d.omega));
    std::memcpy(d.angular, a->saved_angular, sizeof(d.angular));
    std::memcpy(d.dt, a->saved_dt, sizeof(d.dt));
    std::memcpy(d.horizon, a->saved_horizon, sizeof(d.horizon));
    for (unsigned w = 0; w < 4; ++w) {
        const auto &t = (*a->saved_puncture)[w];
        auto &c = d.tires[w];
        if (t.nodes.size() > sector_carry::max_nodes)
            return; // ready stays 0
        c.wheel_flat = t.wheel_flat;
        c.model_flat = t.model_flat;
        c.pressure = t.pressure;
        c.wear = t.wear;
        c.rim = t.rim;
        std::memcpy(c.gas, t.gas, sizeof(c.gas));
        std::memcpy(c.model, t.model, sizeof(c.model));
        std::memcpy(c.response, t.response, sizeof(c.response));
        c.material_token = t.material_token;
        for (unsigned r = 0; r < sector_puncture::row_count; ++r)
            c.rows[r] = t.rows[r];
        c.node_count = static_cast<uint32_t>(t.nodes.size());
        for (size_t i = 0; i < t.nodes.size(); ++i) {
            std::memcpy(c.nodes[i].coefficients, t.nodes[i].coefficients, sizeof(c.nodes[i].coefficients));
            std::memcpy(c.nodes[i].history, t.nodes[i].history, sizeof(c.nodes[i].history));
        }
    }
    s->header.pid = GetCurrentProcessId();
    InterlockedIncrement64(&s->header.sequence);
    InterlockedExchange(&s->header.ready, 1);
}

// Active Reset: which parts of Sector's configuration token differ between two frames (sector_carry::Diag).
static uint64_t config_diff(const SnapshotFrame &a, const SnapshotFrame &b) {
    uint64_t bits = 0;
    // the same parts, in the same bytes, as the configuration token (prepare_native_bank): density, base mass,
    // additional mass - not the fuel quantity, which always differs
    if (std::memcmp(&a.dependencies.fuel.density, &b.dependencies.fuel.density, sizeof(double) * 3))
        bits |= 1;
    if (a.powertrain.engine_type_rva != b.powertrain.engine_type_rva)
        bits |= 2;
    for (unsigned w = 0; w < 4; ++w) {
        if (std::memcmp(&a.dependencies.wheels[w].base_130, &b.dependencies.wheels[w].base_130, sizeof(double)))
            bits |= 4;
        if (std::memcmp(&a.dependencies.wheels[w].factor_4f0, &b.dependencies.wheels[w].factor_4f0, sizeof(double)))
            bits |= 8;
    }
    if (a.integration.channel_count != b.integration.channel_count)
        bits |= 16;
    if (a.powertrain_control.table_token != b.powertrain_control.table_token)
        bits |= 32;
    if (a.shift_observed.gears[0] != b.shift_observed.gears[0])
        bits |= 64;
    if (std::memcmp(&a.shift_observed.dt_b0, &b.shift_observed.dt_b0, sizeof(double)))
        bits |= 128;
    return bits;
}

// Active Reset: take over the carried checkpoint for this (rebuilt) car. read_current(restoring) has just run.
static bool adopt_carry(VehicleRestoreAdapter *a, const ResetIdentity *identity) {
    auto *s = a->carry;
    if (!sector_carry::armed(s)) {
        sector_carry::set_result(s, sector_carry::not_armed, 0);
        return false;
    }
    const auto &d = s->data;
    if (a->detached_mask || !sector_puncture::healthy(a->current_puncture)) {
        sector_carry::set_result(s, sector_carry::wheel_state, a->detached_mask ? 1 : 2);
        return false;
    }
    for (unsigned w = 0; w < 4; ++w)
        if (d.deformed[w] || a->current_deformed[w]) {
            sector_carry::set_result(s, sector_carry::wheel_state, 10 + w);
            return false;
        }
    std::unique_ptr<sector_puncture::State> puncture;
    try {
        puncture = std::make_unique<sector_puncture::State>(a->current_puncture);
    } catch (const std::bad_alloc &) {
        sector_carry::set_result(s, sector_carry::read_failed, 1);
        return false;
    }
    for (unsigned w = 0; w < 4; ++w) {
        auto &t = (*puncture)[w]; // the rebuilt car's addresses, the checkpoint's values
        const auto &c = d.tires[w];
        if (c.node_count != t.nodes.size() || c.material_token != t.material_token ||
            c.wheel_flat || c.model_flat) {
            sector_carry::set_result(s, sector_carry::tyre_layout, w);
            return false;
        }
        t.wheel_flat = c.wheel_flat;
        t.model_flat = c.model_flat;
        t.pressure = c.pressure;
        t.wear = c.wear;
        t.rim = c.rim;
        std::memcpy(t.gas, c.gas, sizeof(t.gas));
        std::memcpy(t.model, c.model, sizeof(t.model));
        std::memcpy(t.response, c.response, sizeof(t.response));
        for (unsigned r = 0; r < sector_puncture::row_count; ++r)
            t.rows[r] = c.rows[r];
        for (size_t i = 0; i < t.nodes.size(); ++i) {
            std::memcpy(t.nodes[i].coefficients, c.nodes[i].coefficients, sizeof(t.nodes[i].coefficients));
            std::memcpy(t.nodes[i].history, c.nodes[i].history, sizeof(t.nodes[i].history));
        }
    }
    // diagnostics for the app (Copy log): what differs between the checkpoint and the rebuilt car
    auto &g = s->diag;
    g = {};
    g.config_diff = config_diff(d.saved, a->current);
    g.aero_changed = sector_aero::same_config(d.aero, a->current_aero) ? 0 : 1;
    for (unsigned w = 0; w < 4; ++w) {
        g.disc_saved[w] = d.saved.dependencies.wheels[w].term_5d8;
        g.disc_current[w] = a->current.dependencies.wheels[w].term_5d8;
        g.term4b8_saved[w] = d.saved.dependencies.wheels[w].term_4b8;
        g.term4b8_current[w] = a->current.dependencies.wheels[w].term_4b8;
        g.rim_saved[w] = d.tires[w].rim;
        g.rim_current[w] = a->current_puncture[w].rim;
        g.pressure_saved[w] = d.tires[w].pressure;
        g.pressure_current[w] = a->current_puncture[w].pressure;
    }
    // another aero setup: the rebuilt car's aero is kept (prepare), but only from a healthy (undamaged) car
    if (g.aero_changed && !sector_aero::healthy(a->current_aero)) {
        sector_carry::set_result(s, sector_carry::wheel_state, 3);
        return false;
    }
    a->saved = d.saved;
    // The token hashes object addresses, so a rebuilt car always differs; the structure itself is compared by
    // Sector's own preparation (body and joint counts, joint kinds and bodies, configuration token, masses).
    a->saved.topology_token = a->current.topology_token;
    // A checkpoint kept in an earlier session carries that session's physics clock, which is ahead of the clock
    // that restarted with the new session. Sector's preparation reads a clock going back as a new session (it
    // clears its bank) and the gear-shift bank refuses a saved clock ahead of the car's. Rebase both onto the
    // rebuilt car's clocks, keeping the elapsed shift time, as Sector's own shift preparation does.
    if (a->saved.simulation_time > a->current.simulation_time)
        a->saved.simulation_time = a->current.simulation_time;
    if (a->saved.shift_observed.clock_a8 > a->current.shift_observed.clock_a8) {
        const double elapsed = a->saved.shift_observed.clock_a8 - a->saved.shift_observed.event_50;
        a->saved.shift_observed.clock_a8 = a->current.shift_observed.clock_a8;
        a->saved.shift_observed.event_50 = a->current.shift_observed.clock_a8 - elapsed;
    }
    std::memcpy(a->saved_deformation, d.deformation, sizeof(a->saved_deformation));
    std::memcpy(a->saved_deformed, d.deformed, sizeof(a->saved_deformed));
    a->saved_sector = d.sector;
    a->saved_aero = d.aero;
    std::memcpy(a->saved_export, d.exported, sizeof(a->saved_export));
    a->saved_collision_mass = d.collision_mass;
    std::memcpy(a->saved_position, d.position, sizeof(a->saved_position));
    std::memcpy(a->saved_orientation, d.orientation, sizeof(a->saved_orientation));
    std::memcpy(a->saved_velocity, d.velocity, sizeof(a->saved_velocity));
    std::memcpy(a->saved_omega, d.omega, sizeof(a->saved_omega));
    std::memcpy(a->saved_angular, d.angular, sizeof(a->saved_angular));
    std::memcpy(a->saved_dt, d.dt, sizeof(a->saved_dt));
    std::memcpy(a->saved_horizon, d.horizon, sizeof(a->saved_horizon));
    std::memcpy(a->saved_hinge_axes, a->current_hinge_axes, sizeof(a->saved_hinge_axes));
    a->saved_suspension = {};
    a->saved_puncture = std::move(puncture);
    a->saved_identity = *identity;
    a->saved_epoch = a->context.epoch;
    a->occupied = true;
    a->carried = true;
    sector_carry::set_result(s, sector_carry::adopted, 0);
    return true;
}

static int capture(void *user, const ResetIdentity *identity) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    adapter->capture_cause = VehicleCaptureCause::none;
    adapter->capture_detail = 0;
    if (!identity || !same_identity(*identity, adapter->context.identity))
        return capture_failed(adapter, VehicleCaptureCause::identity);
    if (!read_current(adapter))
        return 1;
    if (!sector_aero::healthy(adapter->current_aero))
        return capture_failed(adapter, VehicleCaptureCause::aero_damage);
    if (!sector_puncture::healthy(adapter->current_puncture))
        return capture_failed(adapter, VehicleCaptureCause::punctured_checkpoint);
    std::unique_ptr<sector_puncture::State> next_puncture;
    try {
        next_puncture = std::make_unique<sector_puncture::State>(adapter->current_puncture);
    } catch (const std::bad_alloc &) {
        return capture_failed(adapter, VehicleCaptureCause::puncture_state);
    }
    checkpoint_diag = 0;
    if (vehicle_checkpoint_validate(adapter->workspace, &adapter->current)) {
        adapter->capture_detail = checkpoint_diag;
        return capture_failed(adapter, VehicleCaptureCause::checkpoint);
    }
    sector_attachment::SuspensionCheckpoint next_suspension;
    if (adapter->host.restore_detached_wheels) {
        // An unrecognized suspension retains ordinary attached-wheel reset.
        // It cannot later authorize a detached restore without this checkpoint.
        sector_attachment::capture_suspension(
            adapter->bindings, next_suspension,
            [](uintptr_t address, auto &value) { return field(address, value); });
    }
    if (!prepare_contacts(adapter))
        return 1;
    if (!stage_owner(adapter, adapter->context.epoch))
        return capture_failed(adapter, VehicleCaptureCause::owner);
    uintptr_t scoring =
        vehicle_scoring_25661166(adapter->host.module_base, adapter->context.physics);
#ifdef LMU_VEHICLE_ADAPTER_FIXTURE
    scoring = adapter->fixture_scoring;
#endif
    int32_t sector;
    if (!scoring || !field(scoring + 0x18, sector) || sector < 0 || sector > 2)
        return capture_failed(adapter, VehicleCaptureCause::scoring_sector);
    sector_bodywork::Checkpoint next_bodywork;
    if (adapter->bodywork) {
        if (!pin_graphics(adapter))
            return 1;
        const auto result = adapter->bodywork->capture(adapter->host.graphics, next_bodywork);
        adapter->bodywork_report = adapter->bodywork->report();
        release_graphics(adapter);
        if (result != sector_bodywork::Result::ok)
            return 1;
    }
    // Publish only after every subsystem validates. A failed replacement keeps
    // the previous checkpoint and identity intact.
    if (adapter->host.collision_vehicle) {
        float exported[24];
        double position[3], orientation[9], velocity[3], omega[3];
        float mass;
        if (!field(adapter->host.collision_vehicle + LMU_VEH_EXPORT, exported) || !finite(exported) ||
            !rotation(exported) || !field(adapter->context.physics + LMU_PHYS(0x24b0), position) ||
            !finite(position) || !field(adapter->context.physics + LMU_PHYS(0x2500), orientation) ||
            !rotation(orientation) || !field(adapter->context.physics + LMU_PHYS(0x2498), velocity) ||
            !finite(velocity) || !field(adapter->context.physics + LMU_PHYS(0x2550), omega) ||
            !finite(omega) || !field(adapter->host.collision_vehicle + LMU_VEH_EXPORT_MASS, mass) ||
            !std::isfinite(mass) || mass <= 0)
            return capture_failed(adapter, VehicleCaptureCause::collision_state);
        std::memcpy(adapter->saved_export, exported, sizeof(exported));
        std::memcpy(adapter->saved_position, position, sizeof(position));
        std::memcpy(adapter->saved_orientation, orientation, sizeof(orientation));
        std::memcpy(adapter->saved_velocity, velocity, sizeof(velocity));
        std::memcpy(adapter->saved_omega, omega, sizeof(omega));
        adapter->saved_collision_mass = mass;
    }
    adapter->saved = adapter->current;
    adapter->saved_suspension = next_suspension;
    adapter->saved_sector = sector;
    if (adapter->bodywork)
        adapter->saved_bodywork = std::move(next_bodywork);
    adapter->saved_aero = adapter->current_aero;
    adapter->saved_puncture = std::move(next_puncture);
    std::memcpy(adapter->saved_deformation, adapter->current_deformation,
                sizeof(adapter->saved_deformation));
    std::memcpy(adapter->saved_deformed, adapter->current_deformed,
                sizeof(adapter->saved_deformed));
    std::memcpy(adapter->saved_hinge_axes, adapter->current_hinge_axes,
                sizeof(adapter->saved_hinge_axes));
    adapter->saved_identity = *identity;
    adapter->saved_epoch = adapter->context.epoch;
    for (unsigned i = 0; i < 4; ++i) {
        adapter->saved_angular[i] = adapter->context.contacts[i].angular;
        adapter->saved_dt[i] = adapter->context.contacts[i].dt;
        adapter->saved_horizon[i] = adapter->context.contacts[i].horizon;
    }
    adapter->occupied = true;
    adapter->carried = false;
    write_carry(adapter);
    return 0;
}

static int allowed(void *user, uint32_t slot, uint32_t offset, uint32_t size) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    return owner(adapter, adapter->context.epoch) &&
           restore_binding_field(&adapter->bindings, slot, offset, size);
}

static int read(void *user, uint32_t slot, uint32_t offset, void *value, uint32_t size) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    if (!allowed(user, slot, offset, size))
        return 0;
    SIZE_T count = 0;
    return ReadProcessMemory(GetCurrentProcess(),
                             reinterpret_cast<void *>(adapter->bindings.address[slot] + offset),
                             value, size, &count) &&
           count == size;
}

template <typename T> static bool field(uintptr_t address, T &value) {
    SIZE_T count = 0;
    return address >= 0x10000 &&
           ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void *>(address), &value,
                             sizeof(value), &count) &&
           count == sizeof(value);
}

static bool prepare_contacts(VehicleRestoreAdapter *adapter) {
    auto &batch = adapter->contacts.batch;
    batch = {};
    adapter->contacts.report = {};
    batch.owner_thread = adapter->host.owner_thread;
    batch.epoch = adapter->context.epoch;
    batch.user = adapter;
    batch.owner_alive = batch_owner;
    batch.refresh = adapter->host.refresh;
    batch.world = reinterpret_cast<void *>(adapter->host.module_base + LMU_RVA_CONTACT_WORLD);
    // Both native locks pin this context from bind through capture/restore.
    // Check freshness at entry, not after our own snapshot validation has
    // consumed wall time while the simulation could not produce newer samples.
    const auto now = adapter->bound_tick_ms;
    for (unsigned i = 0; i < 4; ++i) {
        const auto &sample = adapter->context.contacts[i];
        if (sample.tire != adapter->bindings.address[96 + i] || sample.epoch != batch.epoch ||
            sample.thread != batch.owner_thread ||
            sample.world != reinterpret_cast<uintptr_t>(batch.world) || sample.tick_ms > now ||
            now - sample.tick_ms > 100)
            return read_failed(adapter, VehicleCaptureCause::contact_sample);
        batch.tire[i] = sample.tire;
        batch.dt[i] = sample.dt;
        batch.horizon[i] = sample.horizon;
        batch.angular[i] = sample.angular;
    }
    return contact_batch_preflight_25661166(&batch) != 0 ||
           read_failed(adapter, VehicleCaptureCause::contact_state);
}

static int prepare(void *user, const ResetIdentity *identity, RestorePlan *plan,
                   RestoreBindings *bindings, uintptr_t *scoring) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    plan->count = 0;
    *bindings = {};
    *scoring = 0;
    // Active Reset: no checkpoint of this module's own for this car, but an armed carried one: take it over.
    if (identity && adapter->carry &&
        (!adapter->occupied || adapter->saved_epoch != adapter->context.epoch ||
         !same_identity(*identity, adapter->saved_identity)) &&
        sector_carry::armed(adapter->carry)) {
        if (!read_current(adapter, true)) {
            sector_carry::set_result(adapter->carry, sector_carry::read_failed,
                                     static_cast<uint64_t>(adapter->capture_cause));
            return 1;
        }
        if (!adopt_carry(adapter, identity))
            return 1;
    }
    if (!identity || !adapter->occupied || !adapter->saved_puncture ||
        adapter->saved_epoch != adapter->context.epoch ||
        !same_identity(*identity, adapter->saved_identity) ||
        !same_identity(*identity, adapter->context.identity) || !read_current(adapter, true) ||
        (!sector_aero::same_config(adapter->saved_aero, adapter->current_aero) &&
         !(adapter->carried && sector_aero::healthy(adapter->current_aero)))) {
        if (adapter->carried)
            sector_carry::set_result(adapter->carry, sector_carry::plan_failed, 2); // e.g. another wing setting
        return 1;
    }
    adapter->scoring =
        vehicle_scoring_25661166(adapter->host.module_base, adapter->context.physics);
#ifdef LMU_VEHICLE_ADAPTER_FIXTURE
    adapter->scoring = adapter->fixture_scoring;
#endif
    LapGuardFlags flags{};
    int32_t current_sector;
    if (!adapter->scoring || !field(adapter->scoring + 0x160, flags.current) ||
        !field(adapter->scoring + 0x27290, flags.remembered) ||
        !field(adapter->scoring + 0x27360, flags.last_computed) ||
        !field(adapter->scoring + 0x164, flags.next_timed) ||
        !field(adapter->scoring + 0x272b8, flags.off_track) ||
        !field(adapter->scoring + 0x18, current_sector) || current_sector < 0 ||
        current_sector > 2 || adapter->saved_sector < 0 || adapter->saved_sector > 2 ||
        !prepare_contacts(adapter)) {
        if (adapter->carried)
            sector_carry::set_result(adapter->carry, sector_carry::plan_failed, 3);
        return 1;
    }
    for (unsigned i = 0; i < 4; ++i)
        if (std::fabs(adapter->contacts.batch.dt[i] - adapter->saved_dt[i]) > 1e-12 ||
            std::fabs(adapter->contacts.batch.horizon[i] - adapter->saved_horizon[i]) > 1e-12) {
            if (adapter->carried)
                sector_carry::set_result(adapter->carry, sector_carry::plan_failed, 4);
            return 1;
        }
    RestoreBackend backend{adapter, owner, allowed, read, nullptr};
    if (adapter->carried)
        checkpoint_diag = 0;
    if (vehicle_checkpoint_prepare(adapter->workspace, &adapter->saved, &adapter->current,
                                   &adapter->bindings, &backend, &flags, plan,
                                   adapter->current_deformation, adapter->detached_mask) ||
        !stage_owner(adapter, adapter->context.epoch)) {
        plan->count = 0;
        if (adapter->carried) {
            const auto diff = config_diff(adapter->saved, adapter->current);
            if (diff)
                sector_carry::set_result(adapter->carry, sector_carry::configuration, diff);
            else
                sector_carry::set_result(adapter->carry, sector_carry::prepare_failed,
                                         static_cast<uint64_t>(checkpoint_diag));
        }
        return 1;
    }
    if (adapter->carried) {
        // Active Reset: a rebuilt car keeps its own suspension joints (anchors, impulses, Jacobians, hinge axes);
        // the bodies, tyres, engine, gearbox, brakes and thermal model follow the checkpoint.
        uint32_t kept = 0;
        for (uint32_t i = 0; i < plan->count; ++i) {
            const auto slot = plan->fields[i].object_slot;
            if (slot >= static_cast<uint32_t>(RESTORE_CONSTRAINT_BASE) && slot < static_cast<uint32_t>(RESTORE_TIRE_BASE))
                continue;
            if (kept != i)
                plan->fields[kept] = plan->fields[i];
            ++kept;
        }
        plan->count = kept;
    }
    *bindings = adapter->bindings;
    *scoring = adapter->scoring;
    // Score::crossing (CEC170) admits the finish line only after sector 2.
    // Moving the car back before the line while leaving sector 0 suppresses
    // the next crossing. Restore the checkpoint's gate with the pose, without
    // rewinding the lap number, start time, records or timing eligibility.
    // This field shares preflight, readback and rollback with the physical plan.
    if (plan->count >= RESTORE_MAX_FIELDS)
        return 1;
    auto &sector = plan->fields[plan->count++];
    sector = {};
    sector.object_slot = RESTORE_OBJECT_COUNT;
    sector.field_offset = 0x18;
    sector.size = sizeof(int32_t);
    std::memcpy(sector.expected, &current_sector, sector.size);
    std::memcpy(sector.desired, &adapter->saved_sector, sector.size);
    // Aero coefficients and their dependent caches belong to the same atomic
    // restore as suspension state, including readback and compensation.
    if (plan->count > RESTORE_MAX_FIELDS - AERO_FIELD_COUNT)
        return 1;
    // Active Reset: after the pits with another aero setup, the rebuilt car's coefficients belong to that setup (the
    // checkpoint was healthy, and so is the rebuilt car - checked above): keep them
    const bool keep_aero = adapter->carried && !sector_aero::same_config(adapter->saved_aero, adapter->current_aero);
    for (unsigned i = 0; i < AERO_FIELD_COUNT && !keep_aero; ++i) {
        auto &entry = plan->fields[plan->count++];
        entry = {};
        entry.object_slot = 104;
        entry.field_offset = aero_field_offsets[i];
        entry.size = sizeof(double);
        std::memcpy(entry.expected, &adapter->current_aero.values[i], entry.size);
        std::memcpy(entry.desired, &adapter->saved_aero.values[i], entry.size);
    }
    // Restoring only row Jacobians leaves a damaged body-B reference axis.
    // The next native bias update would then drive the healthy saved pose
    // toward that damaged alignment. Include both axes in the transaction.
    for (unsigned i = 0; i < adapter->saved.constraint_count && !adapter->carried; ++i) {
        if (adapter->saved.recipes[i].kind != CONSTRAINT_HINGE)
            continue;
        if (plan->count >= RESTORE_MAX_FIELDS)
            return 1;
        auto &entry = plan->fields[plan->count++];
        entry = {};
        entry.object_slot = RESTORE_CONSTRAINT_BASE + i;
        entry.field_offset = 0x50;
        entry.size = sizeof(adapter->saved_hinge_axes[i]);
        std::memcpy(entry.expected, adapter->current_hinge_axes[i], entry.size);
        std::memcpy(entry.desired, adapter->saved_hinge_axes[i], entry.size);
    }
    // Restore deformation together with pose and saved constraint axes. Expected
    // bytes participate in preflight, readback and transaction compensation.
    if (plan->count > RESTORE_MAX_FIELDS - 8)
        return 1;
    for (unsigned w = 0; w < 4; ++w) {
        auto &flag = plan->fields[plan->count++];
        flag = {};
        flag.object_slot = RESTORE_WHEEL_BASE + w;
        flag.field_offset = LMU_WHEEL(0x302);
        flag.size = 1;
        flag.expected[0] = adapter->current_deformed[w];
        flag.desired[0] = adapter->saved_deformed[w];
        auto &state = plan->fields[plan->count++];
        state = {};
        state.object_slot = RESTORE_WHEEL_BASE + w;
        state.field_offset = LMU_WHEEL(0x308);
        state.size = sizeof(WheelDeformation);
        std::memcpy(state.expected, &adapter->current_deformation[w], state.size);
        std::memcpy(state.desired, &adapter->saved_deformation[w], state.size);
    }
    // game_vehicle+0x1cf9c is scoring+0xd4. Restore the healthy checkpoint's
    // failure latch in the same transaction as engine/rigid state, including rollback.
    // Geometry, lifetime and contact checks still reject a detached/replaced assembly.
    if (plan->count >= RESTORE_MAX_FIELDS)
        return 1;
    auto &failure = plan->fields[plan->count++];
    failure = {};
    failure.object_slot = RESTORE_OBJECT_COUNT;
    failure.field_offset = 0xd4;
    failure.size = sizeof(uint32_t);
    std::memcpy(failure.expected, &adapter->current.terminal_failure, failure.size);
    std::memcpy(failure.desired, &adapter->saved.terminal_failure, failure.size);
    if (adapter->host.collision_vehicle) {
        // Include the producer-side pose and its collision-facing projection in
        // the same transaction, including preflight, readback and compensation.
        const double no_feedback[6]{};
        struct CacheField {
            uint32_t slot, offset, size;
            const void *saved;
        };
        const CacheField caches[]{
            {RESTORE_COLLISION_EXPORT_SLOT, 0, sizeof(adapter->saved_export),
             adapter->saved_export},
            {RESTORE_COLLISION_EXPORT_SLOT, LMU_VEH_EXPORT_MASS_REL, sizeof(adapter->saved_collision_mass),
             &adapter->saved_collision_mass},
            {104, LMU_PHYS(0x24b0), sizeof(adapter->saved_position), adapter->saved_position},
            {104, LMU_PHYS(0x2500), sizeof(adapter->saved_orientation), adapter->saved_orientation},
            {104, LMU_PHYS(0x2498), sizeof(adapter->saved_velocity), adapter->saved_velocity},
            {104, LMU_PHYS(0x2550), sizeof(adapter->saved_omega), adapter->saved_omega},
            {104, LMU_PHYS(0x4bc8), sizeof(no_feedback), no_feedback}};
        if (plan->count > RESTORE_MAX_FIELDS - 7)
            return 1;
        for (const auto &cache : caches) {
            auto &entry = plan->fields[plan->count++];
            entry = {};
            entry.object_slot = cache.slot;
            entry.field_offset = cache.offset;
            entry.size = cache.size;
            if (!read(adapter, cache.slot, cache.offset, entry.expected, cache.size)) {
                plan->count = 0;
                return 1;
            }
            std::memcpy(entry.desired, cache.saved, cache.size);
        }
    }
    if (!sector_puncture::plan(*adapter->saved_puncture, adapter->current_puncture, *bindings,
                               *plan)) {
        plan->count = 0;
        if (adapter->carried)
            sector_carry::set_result(adapter->carry, sector_carry::plan_failed, 1);
        return 1;
    }
    if (adapter->detached_mask) {
        unsigned planned_mask = 0;
        if (!adapter->attachment ||
            !sector_attachment::plan_suspension(
                adapter->saved_suspension, *bindings, *plan, planned_mask,
                [](uintptr_t address, auto &value) { return field(address, value); }) ||
            planned_mask != adapter->detached_mask) {
            plan->count = 0;
            return capture_failed(adapter, VehicleCaptureCause::attachment_state);
        }
        // HOST_PREPARE must check the collision side too, without applying it.
        // Re-plan at enter while the same native pins protect the transaction.
        if (!pin_graphics(adapter)) {
            plan->count = 0;
            return capture_failed(adapter, VehicleCaptureCause::attachment_registry);
        }
        bool registry_valid = false;
        try {
            sector_attachment::RegistryPlanner planner({adapter, graphics_read});
            std::vector<sector_attachment::RegistryPatch> patches;
            registry_valid =
                planner.wheels(adapter->host.module_base, adapter->host.collision_vehicle,
                               adapter->detached_mask, patches);
        } catch (const std::bad_alloc &) {
            registry_valid = false;
        }
        release_graphics(adapter);
        if (!registry_valid || !owner(adapter, adapter->context.epoch)) {
            plan->count = 0;
            return capture_failed(adapter, VehicleCaptureCause::attachment_registry);
        }
    }
    if (adapter->carried && adapter->carry) {
        // Active Reset: the car left the garage for this restore: LMU's "in the pits" state ends with it. Never a
        // reason to refuse the restore: with any doubt it is left alone.
        auto &h = adapter->carry->header;
        uint64_t detail = 0;
        const auto pit = sector_pit::plan(
            adapter->scoring, h.pit_count_address, h.pit_state_address, *bindings, *plan, detail,
            [](uintptr_t address, void *out, size_t size) {
                SIZE_T got = 0;
                return ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void *>(address), out, size, &got) &&
                       got == size;
            });
        h.pit_detail = detail;
        h.pit_result = pit;
    }
    if (adapter->carried) {
        sector_carry::set_result(adapter->carry, sector_carry::planned, plan->count);
        InterlockedIncrement64(reinterpret_cast<volatile LONG64 *>(&adapter->carry->header.adoptions));
    }
    return 0;
}

static int enter(void *user, uint64_t epoch) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    if (adapter->held || !stage_owner(adapter, epoch))
        return 0;
    adapter->bodywork_applied = false;
    adapter->attachment_applied = false;
    if (adapter->bodywork && !adapter->carried) {
        if (!pin_graphics(adapter))
            return 0;
        const auto result =
            adapter->bodywork->begin(adapter->host.graphics, adapter->saved_bodywork);
        adapter->bodywork_report = adapter->bodywork->report();
        if (result != sector_bodywork::Result::ok) {
            release_graphics(adapter);
            return 0;
        }
    }
    adapter->held = true;
    if (adapter->detached_mask &&
        (!adapter->attachment ||
         !adapter->attachment->begin(adapter->host.module_base, adapter->host.collision_vehicle,
                                     adapter->detached_mask))) {
        if (adapter->bodywork && !adapter->carried) {
            if (adapter->bodywork->finish(false) != sector_bodywork::Result::ok) {
                adapter->quarantined = true;
                adapter->host.finalization_failed(adapter->host.user);
            }
            release_graphics(adapter);
        }
        adapter->held = false;
        return 0;
    }
    return 1;
}

static int contacts(void *user, uint64_t epoch, int original) {
    auto *adapter = static_cast<VehicleRestoreAdapter *>(user);
    if (!adapter->held || !stage_owner(adapter, epoch) || (original != 0 && original != 1))
        return 0;
    if (adapter->attachment && adapter->attachment->active()) {
        const bool success =
            original ? adapter->attachment->rollback() : adapter->attachment->apply();
        adapter->attachment_applied = !original && success;
        if (!success)
            return 0;
    }
    if (adapter->bodywork && !adapter->carried) {
        const auto previous = adapter->bodywork_report.result;
        const auto result = original ? adapter->bodywork->rollback() : adapter->bodywork->apply();
        adapter->bodywork_report = adapter->bodywork->report();
        if (original && result == sector_bodywork::Result::ok)
            adapter->bodywork_report.result = previous;
        adapter->bodywork_applied = !original && result == sector_bodywork::Result::ok;
        if (result != sector_bodywork::Result::ok)
            return 0;
    }
    ContactBatch batch = adapter->contacts.batch;
    if (!original)
        std::memcpy(batch.angular, adapter->saved_angular, sizeof(batch.angular));
    if (!contact_batch_rebuild_25661166(&batch, &adapter->contacts.report))
        return 0;
    // Rebuild from whichever projection the transaction left in memory: saved
    // for forward restore, original after compensation. Never replay old pairs.
    const bool rebuilt =
        !adapter->host.collision_vehicle ||
        (stage_owner(adapter, epoch) &&
         adapter->host.rebuild_collision(adapter->host.user, adapter->host.collision_vehicle));
    return rebuilt && stage_owner(adapter, epoch);
}

static void leave(void *user, int resumable) {
    auto *a = static_cast<VehicleRestoreAdapter *>(user);
    if (a->attachment && a->attachment->active() &&
        !a->attachment->finish(resumable && a->attachment_applied)) {
        a->quarantined = true;
        a->host.finalization_failed(a->host.user);
    }
    if (a->bodywork && !a->carried) {
        const auto previous = a->bodywork_report.result;
        const auto result = a->bodywork->finish(resumable && a->bodywork_applied);
        a->bodywork_report = a->bodywork->report();
        if (result == sector_bodywork::Result::ok)
            a->bodywork_report.result = previous;
        else {
            a->quarantined = true;
            a->host.finalization_failed(a->host.user);
        }
        release_graphics(a);
    }
    a->held = false;
}

static void quarantine(void *user, int) {
    static_cast<VehicleRestoreAdapter *>(user)->quarantined = true;
}

VehicleRestoreAdapter *vehicle_restore_adapter_create(const VehicleRestoreHost *host) {
    if (!host || !host->module_base || !host->native_lock || !host->control_lock ||
        host->native_lock == host->control_lock || !host->owner_thread || !host->pinned ||
        !host->refresh || (bool(host->collision_vehicle) != bool(host->rebuild_collision)) ||
        (bool(host->graphics) != bool(host->graphics_lifetime)) ||
        (host->graphics && !host->finalization_failed) ||
        (host->restore_detached_wheels && (!host->graphics || !host->collision_vehicle)))
        return nullptr;
    auto *adapter = new (std::nothrow) VehicleRestoreAdapter{};
    if (!adapter)
        return nullptr;
    adapter->host = *host;
    if (host->graphics) {
        try {
            adapter->bodywork =
                std::make_unique<sector_bodywork::Transaction>(sector_bodywork::Backend{
                    adapter, graphics_pinned, graphics_generation, graphics_read, graphics_write,
                    graphics_lock, graphics_unlock});
            if (host->restore_detached_wheels)
                adapter->attachment = std::make_unique<sector_attachment::RegistryTransaction>(
                    sector_attachment::RegistryBackend{adapter, graphics_pinned, graphics_read,
                                                       graphics_write});
        } catch (const std::bad_alloc &) {
            delete adapter;
            return nullptr;
        }
    }
    adapter->workspace = vehicle_checkpoint_workspace_create();
    if (!adapter->workspace) {
        delete adapter;
        return nullptr;
    }
    adapter->carry = sector_carry::open_section(); // optional: without it, no restore after a rebuild
    return adapter;
}

void vehicle_restore_adapter_destroy(VehicleRestoreAdapter *adapter) {
    if (!adapter || adapter->held)
        return;
    vehicle_checkpoint_workspace_destroy(adapter->workspace);
    delete adapter;
}

bool vehicle_restore_adapter_bind(VehicleRestoreAdapter *adapter,
                                  const VehicleRestoreContext *context) {
    if (!adapter || adapter->held || adapter->quarantined)
        return false;
    adapter->bound = false;
    adapter->capture_cause = VehicleCaptureCause::none;
    adapter->bound_tick_ms = GetTickCount64();
    adapter->bodywork_report = {};
    if (!context || !context->epoch || !context->physics || !context->identity.process ||
        !context->identity.session || !context->identity.vehicle ||
        !context->identity.configuration || !std::isfinite(context->simulation_time))
        return false;
    if (adapter->occupied && (context->epoch != adapter->saved_epoch ||
                              !same_identity(context->identity, adapter->saved_identity)))
        adapter->occupied = false;
    adapter->context = *context;
    adapter->bound = true;
    if (!stage_owner(adapter, context->epoch)) {
        adapter->bound = false;
        return false;
    }
    return true;
}

ResetNativeAdapter vehicle_restore_adapter_ops(VehicleRestoreAdapter *adapter) {
    return {adapter, capture, prepare, owner, {adapter, enter, owner, contacts, leave, quarantine}};
}

ContactBatchReport vehicle_restore_adapter_contact_report(const VehicleRestoreAdapter *adapter) {
    return adapter ? adapter->contacts.report : ContactBatchReport{};
}
sector_bodywork::Report
vehicle_restore_adapter_bodywork_report(const VehicleRestoreAdapter *adapter) {
    return adapter ? adapter->bodywork_report : sector_bodywork::Report{};
}

bool vehicle_restore_adapter_carry_armed(const VehicleRestoreAdapter *adapter) {
    // armed by the app, or already taken over for this car (HOST_PREPARE adopted it; the app may disarm before
    // HOST_RESTORE reaches the host)
    return adapter && (sector_carry::armed(adapter->carry) ||
                       (adapter->carried && adapter->occupied && adapter->saved_epoch == adapter->context.epoch));
}

int vehicle_restore_adapter_capture_detail(const VehicleRestoreAdapter *adapter) {
    return adapter ? adapter->capture_detail : 0;
}

VehicleCaptureCause vehicle_restore_adapter_capture_cause(const VehicleRestoreAdapter *adapter) {
    return adapter ? adapter->capture_cause : VehicleCaptureCause::identity;
}

#ifdef LMU_VEHICLE_ADAPTER_FIXTURE
void vehicle_restore_adapter_fixture_reader(VehicleRestoreAdapter *adapter,
                                            VehicleFixtureReader reader, uintptr_t scoring) {
    adapter->reader = reader;
    adapter->fixture_scoring = scoring;
}
#endif
