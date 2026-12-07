#ifndef LMU_CHECKPOINT_PIT_LIMITER_H
#define LMU_CHECKPOINT_PIT_LIMITER_H
#include <stdint.h>
#include "../restore/restore_transaction.h"
/* Active Reset: the pit limiter (on / off), one byte of the HDV physics object (LMU_PIT_LIMITER in
 * lmu_build_layout.h: physics +0x45E2 on Steam build 25661166). The position restore's learner proved this byte
 * against LMU's telemetry (mSpeedLimiter) on the Alpine A424, the Ferrari 499P and the BMW M Hybrid V8, and it keeps
 * a restored value. Builds whose layout does not name the byte get no pit limiter restore (valid stays 0).
 * valid: 1 when the byte was read and is 0 or 1. An invalid state saves an empty bank (no pit limiter restore),
 * never a refusal - like the energy store. */
typedef struct PitLimiterState {
    uint8_t value;
    uint8_t reserved[7];
    uint64_t valid;
} PitLimiterState;
typedef struct PitLimiterBank {
    uint64_t sequence;
    PitLimiterState state;
} PitLimiterBank;
#ifdef __cplusplus
extern "C" {
#endif
int pit_limiter_supported(void);
uint32_t pit_limiter_offset(void);
int pit_limiter_valid(const PitLimiterState *);
int pit_limiter_save(PitLimiterBank *, uint64_t, const PitLimiterState *);
int pit_limiter_plan(const PitLimiterBank *, uint64_t, const PitLimiterState *, const RestoreBackend *,
                     RestorePlan *, RestorePlan *);
#ifdef __cplusplus
}
#endif
#endif
