#include "checkpoint_pit_limiter.h"
#include "../runtime/lmu_build_layout.h"
#include <string.h>
/* Active Reset: see checkpoint_pit_limiter.h. Planned exactly like the energy store (checkpoint_energy_store.c). */
#ifdef LMU_PIT_LIMITER
int pit_limiter_supported(void) { return 1; }
uint32_t pit_limiter_offset(void) { return LMU_PIT_LIMITER; }
#else
int pit_limiter_supported(void) { return 0; }
uint32_t pit_limiter_offset(void) { return 0; }
#endif

int pit_limiter_valid(const PitLimiterState *s) {
    return s && pit_limiter_supported() && s->valid == 1 && s->value <= 1;
}

int pit_limiter_save(PitLimiterBank *bank, uint64_t sequence, const PitLimiterState *state) {
    if (!bank || !sequence || !state)
        return 0;
    memset(bank, 0, sizeof(*bank));
    if (!pit_limiter_valid(state))
        return 1; /* not readable on this build or car: nothing to restore */
    bank->state = *state;
    bank->sequence = sequence;
    return 1;
}

int pit_limiter_plan(const PitLimiterBank *bank, uint64_t sequence, const PitLimiterState *current,
                     const RestoreBackend *backend, RestorePlan *work, RestorePlan *out) {
    if (!bank || !sequence || !current || !backend || !backend->context || !backend->allowed ||
        !backend->read || !work || !out || work == out || work->count >= RESTORE_MAX_FIELDS)
        return RESTORE_BAD_PLAN;
    if (!backend->context(backend->user, work->epoch))
        return RESTORE_CONTEXT_CHANGED;
    if (bank->sequence == sequence && pit_limiter_valid(&bank->state) && pit_limiter_valid(current)) {
        const uint32_t offset = pit_limiter_offset();
        for (size_t j = 0; j < work->count; j++) {
            const RestoreField *f = work->fields + j;
            if (f->object_slot == 104 && f->field_offset < offset + 1 &&
                (uint64_t)f->field_offset + f->size > offset)
                return RESTORE_BAD_PLAN;
        }
        if (!backend->allowed(backend->user, 104, offset, 1))
            return RESTORE_FIELD_FORBIDDEN;
        RestoreField *f = work->fields + work->count;
        memset(f, 0, sizeof(*f));
        f->object_slot = 104;
        f->field_offset = offset;
        f->size = 1;
        if (!backend->read(backend->user, 104, offset, f->expected, 1))
            return RESTORE_READ_FAILED;
        f->desired[0] = bank->state.value;
        ++work->count;
        if (!backend->context(backend->user, work->epoch))
            return RESTORE_CONTEXT_CHANGED;
    }
    *out = *work;
    return RESTORE_OK;
}
