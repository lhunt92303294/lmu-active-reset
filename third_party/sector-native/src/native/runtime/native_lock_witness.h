#ifndef LMU_NATIVE_LOCK_WITNESS_H
#define LMU_NATIVE_LOCK_WITNESS_H
#include <windows.h>
#include <stdint.h>
struct NativeLockWitness {
    uintptr_t owner;
    LONG recursion;
    bool held_by_caller;
};
/* Observe an ALREADY held native lock. Never acquires/releases it, and does not
 * establish that every relevant lifecycle writer uses this same lock. */
NativeLockWitness native_lock_witness(uintptr_t critical_section);
// Active Reset (v0.22.8, fast restore): read the lock's owner straight from memory instead of asking Windows for a copy.
// Every lock checked by the reset host is static data of the game or of this module, so it is always mapped. The check
// itself stays the same and is made just as often.
void native_lock_witness_direct(bool on);
#endif
