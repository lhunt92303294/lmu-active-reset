// Active Reset (v0.22.8): how long a save, a preparation and a restore hold LMU's physics, for the app's Copy log.
// "Local\AR_ResetTiming_<pid>", written by the physics thread, read by the app (SectorTiming.cs). The handle is never
// closed: the section outlives this module copy. Diagnostics only: without it everything works the same.
#pragma once
#include <windows.h>
#include <cstdint>
#include <cwchar>

namespace reset_timing {
constexpr uint32_t magic = 0x4D495441; // "ATIM"
struct Section {
    uint32_t magic, version;           // 0, 4
    volatile LONG64 sequence;          // 8: +1 before and after each update (odd = being written)
    uint64_t fast;                     // 16: 1 = fast restore
    double save_ms, prepare_ms, restore_ms;         // 24, 32, 40: the last of each
    double restore_write_ms;           // 48: of the restore: plan, writes and read-back, without the final check
    uint64_t restore_fields;           // 56
    volatile LONG64 restores_completed; // 64: v0.24.0: +1 at every restore that completed, right before LMU goes on
    uint64_t pad[7];
};
static_assert(sizeof(Section) == 128, "timing ABI");

inline Section *open_section(bool fast) {
    wchar_t name[64];
    swprintf(name, 64, L"Local\\AR_ResetTiming_%lu", GetCurrentProcessId());
    HANDLE mapping = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(Section), name);
    if (!mapping)
        return nullptr;
    auto *s = static_cast<Section *>(MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(Section)));
    if (!s) {
        CloseHandle(mapping);
        return nullptr;
    }
    s->magic = magic;
    s->version = 1;
    if (s->sequence & 1)
        InterlockedIncrement64(&s->sequence);
    s->fast = fast ? 1 : 0;
    return s;
}
inline int64_t now() {
    LARGE_INTEGER t{};
    QueryPerformanceCounter(&t);
    return t.QuadPart;
}
inline double ms(int64_t from, int64_t to) {
    LARGE_INTEGER f{};
    QueryPerformanceFrequency(&f);
    return f.QuadPart ? static_cast<double>(to - from) * 1000.0 / static_cast<double>(f.QuadPart) : 0;
}
} // namespace reset_timing
