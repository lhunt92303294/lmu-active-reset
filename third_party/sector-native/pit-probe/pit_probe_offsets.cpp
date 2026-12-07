// LMU Active Reset (pit test): writes where each part of Sector's SnapshotFrame (observer v28) sits, as JSON, so the
// app's pit test runner can compare the parts of two frames without a copy of every structure in Python.
#include <cstddef>
#include <cstdio>
#include "../src/native/observers/snapshot_observer_v28_25661166.h"

#define PART(name) std::printf("%s\n    \"%s\": [%zu, %zu]", first ? "" : ",", #name, offsetof(SnapshotFrame, name), sizeof(((SnapshotFrame *)0)->name)), first = false

int main() {
    bool first = true;
    std::printf("{\n  \"frame_size\": %zu,\n  \"ipc_size\": %zu,\n  \"ipc_frame\": %zu,\n", sizeof(SnapshotFrame), sizeof(PoseIPC), offsetof(PoseIPC, frame));
    std::printf("  \"ipc\": {\"stop\": %zu, \"status\": %zu, \"heartbeat_ms\": %zu, \"allow_observation\": %zu, \"error\": %zu, \"callbacks\": %zu, \"observations\": %zu, \"skipped\": %zu, \"sequence\": %zu},\n",
                offsetof(PoseIPC, stop), offsetof(PoseIPC, status), offsetof(PoseIPC, heartbeat_ms), offsetof(PoseIPC, allow_observation),
                offsetof(PoseIPC, error), offsetof(PoseIPC, callbacks), offsetof(PoseIPC, observations), offsetof(PoseIPC, skipped), offsetof(PoseIPC, sequence));
    std::printf("  \"body_size\": %zu,\n  \"recipe\": {\"size\": %zu, \"identity\": %zu, \"body_indices\": %zu, \"kind\": %zu, \"geometry\": %zu, \"geometry_size\": %zu},\n",
                sizeof(RigidSavedBody), sizeof(ConstraintRecipe), offsetof(ConstraintRecipe, identity), offsetof(ConstraintRecipe, body_indices),
                offsetof(ConstraintRecipe, kind), offsetof(ConstraintRecipe, geometry), sizeof(((ConstraintRecipe *)0)->geometry));
    std::printf("  \"parts\": {");
    PART(tick_ms); PART(root_count); PART(total_count); PART(constraint_count); PART(geometry_status); PART(memory_valid);
    PART(simulation_time); PART(bodies); PART(recipes); PART(memory); PART(dependencies); PART(links); PART(mechanical_status);
    PART(tire_state); PART(powertrain); PART(transmission); PART(tire_mass_cache); PART(history); PART(topology_token);
    PART(configuration_token); PART(bank_generation); PART(bank_status); PART(integration); PART(plan_status); PART(plan_fields);
    PART(native_cache); PART(binding_status); PART(thermal_grid); PART(tread_history); PART(wheel_phase); PART(thermal_plan_status);
    PART(brake_state); PART(driveline_cache); PART(driveline_outputs); PART(terminal_failure); PART(powertrain_control); PART(shift_observed);
    PART(raw_physics); PART(raw_tires); PART(raw_engine); PART(raw_gearbox);
    std::printf("\n  }\n}\n");
    return 0;
}
