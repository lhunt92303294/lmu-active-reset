#include "checkpoint_energy_store.h"
#include "../runtime/lmu_build_layout.h"
#include <math.h>
#include <string.h>
/* Active Reset: see checkpoint_energy_store.h (same checks and results as Sector's released module). */
const uint32_t energy_store_offsets[4] = {LMU_PHYS(0x4f8), LMU_PHYS(0x500), LMU_PHYS(0x520), LMU_PHYS(0x528)};

int energy_store_valid(const EnergyStoreState *s) {
    if (!s || s->valid != 1)
        return 0;
    const double *v = s->values;
    for (unsigned i = 0; i < 4; i++)
        if (!isfinite(v[i]))
            return 0;
    /* Active Reset (v0.22.10): no lower limit of 0. LMU keeps counting below zero once the virtual energy is used up
     * (its telemetry shows 0 %), and a check for >= 0 left out the whole energy restore from that moment on. */
    return fabs(v[0]) <= 1e9 && fabs(v[1]) <= 1e9 && fabs(v[2]) <= 1e11 && fabs(v[3]) <= 1e11;
}

int energy_store_save(EnergyStoreBank *bank, uint64_t sequence, const EnergyStoreState *state) {
    if (!bank || !sequence || !state)
        return 0;
    memset(bank, 0, sizeof(*bank));
    if (!energy_store_valid(state))
        return 1; /* a car without these values: nothing to restore */
    bank->state = *state;
    bank->sequence = sequence;
    return 1;
}

int energy_store_plan(const EnergyStoreBank *bank, uint64_t sequence, const EnergyStoreState *current,
                      const RestoreBackend *backend, RestorePlan *work, RestorePlan *out) {
    if (!bank || !sequence || !current || !backend || !backend->context || !backend->allowed ||
        !backend->read || !work || !out || work == out || work->count - 1 >= RESTORE_MAX_FIELDS - 4)
        return RESTORE_BAD_PLAN;
    if (!backend->context(backend->user, work->epoch))
        return RESTORE_CONTEXT_CHANGED;
    if (bank->sequence == sequence && energy_store_valid(&bank->state) && energy_store_valid(current)) {
        for (unsigned i = 0; i < 4; i++) {
            const uint32_t offset = energy_store_offsets[i];
            for (size_t j = 0; j < work->count; j++) {
                const RestoreField *f = work->fields + j;
                if (f->object_slot == 104 && f->field_offset < offset + 8 &&
                    (uint64_t)f->field_offset + f->size > offset)
                    return RESTORE_BAD_PLAN;
            }
            if (!backend->allowed(backend->user, 104, offset, 8))
                return RESTORE_FIELD_FORBIDDEN;
            RestoreField *f = work->fields + work->count;
            memset(f, 0, sizeof(*f));
            f->object_slot = 104;
            f->field_offset = offset;
            f->size = 8;
            if (!backend->read(backend->user, 104, offset, f->expected, 8))
                return RESTORE_READ_FAILED;
            memcpy(f->desired, &bank->state.values[i], 8);
            ++work->count;
        }
        if (!backend->context(backend->user, work->epoch))
            return RESTORE_CONTEXT_CHANGED;
    }
    *out = *work;
    return RESTORE_OK;
}
