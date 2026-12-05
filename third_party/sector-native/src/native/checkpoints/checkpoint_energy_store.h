#ifndef LMU_CHECKPOINT_ENERGY_STORE_H
#define LMU_CHECKPOINT_ENERGY_STORE_H
#include <stdint.h>
#include "../restore/restore_transaction.h"
/* Active Reset: rebuilt from Sector's released "energy-restore" module (exports energy_store_valid / _save / _plan /
 * _offsets at RVA 0xFE50 / 0xFF40 / 0xFFC0 / 0x774B0 of lmu-physical-reset-v28-25661166.dll), which the published
 * source did not contain. Physics +0x4F8 battery charge, +0x500 its rate, +0x520 virtual energy, +0x528 its rate.
 * valid: 1 when all four were read. An invalid state saves an empty bank (no energy restore), never a refusal. */
typedef struct EnergyStoreState {
    double values[4];
    uint64_t valid;
} EnergyStoreState;
typedef struct EnergyStoreBank {
    uint64_t sequence;
    EnergyStoreState state;
} EnergyStoreBank;
extern const uint32_t energy_store_offsets[4];
int energy_store_valid(const EnergyStoreState *);
int energy_store_save(EnergyStoreBank *, uint64_t, const EnergyStoreState *);
int energy_store_plan(const EnergyStoreBank *, uint64_t, const EnergyStoreState *, const RestoreBackend *,
                      RestorePlan *, RestorePlan *);
#endif
