#include "native_lock_witness.h"
#include <cstddef>
static_assert(sizeof(CRITICAL_SECTION) == 40 && offsetof(CRITICAL_SECTION, OwningThread) == 16,
              "Win64 lock ABI");
static volatile bool direct = false; // Active Reset: fast restore
void native_lock_witness_direct(bool on) {
    direct = on;
}
NativeLockWitness native_lock_witness(uintptr_t address) {
    if (direct) {
        if (address < 0x10000 || address > 0x800000000000ULL - sizeof(CRITICAL_SECTION))
            return {};
        const auto *lock = reinterpret_cast<const volatile CRITICAL_SECTION *>(address);
        const auto held = reinterpret_cast<uintptr_t>(lock->OwningThread);
        const LONG depth = lock->RecursionCount;
        return {held, depth, held == GetCurrentThreadId() && depth > 0};
    }
    CRITICAL_SECTION copy{};
    SIZE_T got = 0;
    if (address < 0x10000 || address > 0x800000000000ULL - sizeof(copy) ||
        !ReadProcessMemory(GetCurrentProcess(), (void *)address, &copy, sizeof(copy), &got) ||
        got != sizeof(copy))
        return {};
    auto owner = (uintptr_t)copy.OwningThread;
    return {owner, copy.RecursionCount, owner == GetCurrentThreadId() && copy.RecursionCount > 0};
}
