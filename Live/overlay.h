// Names the running anti-lag method in OptiScaler's own stats overlay.
//
// OptiScaler 0.9.x prints its overlay from a handful of printf formats, each used in exactly one place. This points
// those places at copies of the same formats with room for one more word at the end. Nothing in the game is touched,
// only the OptiScaler module, and a build whose formats or code look any different is left exactly as it was.
//
// The method comes from fakenvapi's log, because asking fakenvapi itself from this thread could race its own switch.
#pragma once

#define OVERLAY_LABEL 48

struct OverlayFormat { const char* was; const char* now; bool label; };
static const OverlayFormat kOverlayFormats[] = {
    { "%s | %6.1f/%5.1f %s", NULL, true },                                    // FPS only
    { "%s | %6.1f %s", NULL, true },
    { "%s | FPS: %6.1f/%5.1f %s", NULL, true },                               // the same, 0.9.4
    { "%s | FPS: %6.1f %s", NULL, true },
    { "%s | FPS: %6.1f/%5.1f, %7.2f ms %s | %s -> %s %u.%u.%u", NULL, true }, // FPS + frame time
    { "%s | FPS: %6.1f, %7.2f ms %s | %s -> %s %u.%u.%u", NULL, true },
    { "%s | FPS: %6.1f/%5.1f, %7.2f ms %s", NULL, true },
    { "%s | FPS: %6.1f, %7.2f ms %s", NULL, true },
    { "%s | FPS: %6.1f/%5.1f, Avg: %6.1f %s | %s -> %s %u.%u.%u", NULL, true }, // detailed
    { "%s | FPS: %6.1f, Avg: %6.1f %s | %s -> %s %u.%u.%u", NULL, true },
    { "%s | FPS: %6.1f/%5.1f, Avg: %6.1f %s", NULL, true },
    { "%s | FPS: %6.1f, Avg: %6.1f %s", NULL, true },
    { "Reflex timings, whole frame: %.1fms", "Frame latency on this PC: %.1f ms", false },
    { "FGId: %llu, RfxId: %llu", "Anti-lag timing", false },
};
static const int kOverlayCount = sizeof(kOverlayFormats) / sizeof(kOverlayFormats[0]);

static char* g_labels[sizeof(kOverlayFormats) / sizeof(kOverlayFormats[0])];
static int g_overlayPatched = 0;
static char g_antiLag[OVERLAY_LABEL] = "";

/** Memory a 32-bit displacement can reach from anywhere in the module. */
static char* AllocNear(unsigned char* base, size_t imageSize, size_t bytes) {
    for (unsigned char* p = base + imageSize; p < base + 0x70000000;) {
        MEMORY_BASIC_INFORMATION m;
        if (!VirtualQuery(p, &m, sizeof(m))) break;
        unsigned char* at = (unsigned char*) (((uintptr_t) m.BaseAddress + 0xFFFF) & ~(uintptr_t) 0xFFFF);
        unsigned char* end = (unsigned char*) m.BaseAddress + m.RegionSize;
        if (m.State == MEM_FREE && at + bytes <= end)
            if (void* got = VirtualAlloc(at, bytes, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE)) return (char*) got;
        p = end;
    }
    return NULL;
}

static void PatchOverlay(HMODULE opti) {
    unsigned char* base = (unsigned char*) opti;
    IMAGE_NT_HEADERS* nt = (IMAGE_NT_HEADERS*) (base + ((IMAGE_DOS_HEADER*) base)->e_lfanew);
    IMAGE_SECTION_HEADER* sec = IMAGE_FIRST_SECTION(nt);
    Section text = { NULL, 0 }, rdata = { NULL, 0 };
    for (int i = 0; i < nt->FileHeader.NumberOfSections; i++) {
        if (!memcmp(sec[i].Name, ".text\0\0", 8)) text = { base + sec[i].VirtualAddress, sec[i].Misc.VirtualSize };
        if (!memcmp(sec[i].Name, ".rdata\0", 8)) rdata = { base + sec[i].VirtualAddress, sec[i].Misc.VirtualSize };
    }
    if (!text.base || !rdata.base || text.size < 16) return;

    const unsigned char* found[sizeof(kOverlayFormats) / sizeof(kOverlayFormats[0])] = {};
    for (int f = 0; f < kOverlayCount; f++) {
        size_t len = strlen(kOverlayFormats[f].was) + 1;
        const unsigned char* p = rdata.base + 1;
        const unsigned char* end = rdata.base + rdata.size - len;
        while (p < end && (p = (const unsigned char*) memchr(p, kOverlayFormats[f].was[0], end - p)) != NULL) {
            if (p[-1] == 0 && !memcmp(p, kOverlayFormats[f].was, len)) { found[f] = p; break; }
            p++;
        }
    }

    // lea reg, [rip + disp32] aimed at one of them
    unsigned char* uses[sizeof(kOverlayFormats) / sizeof(kOverlayFormats[0])] = {};
    int count[sizeof(kOverlayFormats) / sizeof(kOverlayFormats[0])] = {};
    for (unsigned char* p = text.base; p + 7 <= text.base + text.size; p++) {
        if ((p[0] != 0x48 && p[0] != 0x4C) || p[1] != 0x8D || (p[2] & 0xC7) != 0x05) continue;
        const unsigned char* target = p + 7 + *(const int32_t*) (p + 3);
        for (int f = 0; f < kOverlayCount; f++)
            if (found[f] && target == found[f]) { uses[f] = p; count[f]++; }
    }

    const size_t slot = 160;
    char* room = AllocNear(base, nt->OptionalHeader.SizeOfImage, slot * kOverlayCount);
    if (!room) { LogLine("overlay: no memory near OptiScaler"); return; }
    for (int f = 0; f < kOverlayCount; f++) {
        if (count[f] != 1) continue;
        char* copy = room + slot * f;
        strcpy(copy, kOverlayFormats[f].now ? kOverlayFormats[f].now : kOverlayFormats[f].was);
        int64_t disp = (int64_t) (copy - (char*) (uses[f] + 7));
        if (disp != (int32_t) disp) continue;
        DWORD old;
        if (!VirtualProtect(uses[f] + 3, 4, PAGE_EXECUTE_READWRITE, &old)) continue;
        InterlockedExchange((volatile LONG*) (uses[f] + 3), (LONG) disp);
        VirtualProtect(uses[f] + 3, 4, old, &old);
        FlushInstructionCache(GetCurrentProcess(), uses[f], 7);
        if (kOverlayFormats[f].label) g_labels[f] = copy + strlen(copy);
        g_overlayPatched++;
    }
    LogLine("overlay: %d lines can name the anti-lag method", g_overlayPatched);
}

/** The overlay may be printing one of these right now, so every step of the change leaves a whole string. */
static void SetOverlayLabel(const char* label) {
    if (!strcmp(label, g_antiLag)) return;
    strncpy(g_antiLag, label, OVERLAY_LABEL - 1);
    size_t len = strlen(g_antiLag);
    for (int f = 0; f < kOverlayCount; f++) {
        char* at = g_labels[f];
        if (!at) continue;
        InterlockedExchange8(at, 0);
        for (size_t i = len + 1; i-- > 1;) at[i] = g_antiLag[i];   // memory behind the label stays zero
        InterlockedExchange8(at, g_antiLag[0]);
    }
    LogLine("overlay: \"%s\"", g_antiLag);
}

/** Once a second: which method fakenvapi last said it picked. NVIDIA cards run without fakenvapi and show nothing. */
static void UpdateAntiLag() {
    static DWORD looked = 0, since = GetTickCount();
    static LONGLONG at = 0;
    static char method[OVERLAY_LABEL] = "";
    if (!g_overlayPatched || GetTickCount() - looked < 1000) return;
    looked = GetTickCount();
    if (!GetModuleHandleW(L"fakenvapi.dll")) return;

    wchar_t path[MAX_PATH];
    JoinPath(path, g_dir, L"fakenvapi.log");
    HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    if (h != INVALID_HANDLE_VALUE) {
        LARGE_INTEGER size;
        if (GetFileSizeEx(h, &size)) {
            if (size.QuadPart < at) at = 0;
            LARGE_INTEGER from;
            from.QuadPart = at > 256 ? at - 256 : 0;   // overlap, so a line cut in half last time is read whole now
            static char text[16384];
            DWORD n = 0;
            SetFilePointerEx(h, from, NULL, FILE_BEGIN);
            if (ReadFile(h, text, sizeof(text) - 1, &n, NULL) && n) {
                text[n] = 0;
                at = from.QuadPart + n;
                for (char* p = text; (p = strstr(p, "LowLatency algo: ")) != NULL;) {
                    p += 17;
                    strcpy(method, !strncmp(p, "AntiLag", 7) ? "Anti-Lag 2" : !strncmp(p, "XeLL", 4) ? "XeLL" : "LatencyFlex");
                }
            }
        }
        CloseHandle(h);
    }

    JoinPath(path, g_dir, L"fakenvapi.ini");
    char label[OVERLAY_LABEL] = "";
    if (GetPrivateProfileIntW(L"fakenvapi", L"force_reflex", 0, path) == 1) strcpy(label, " | Anti-lag: off");
    else if (method[0]) snprintf(label, sizeof(label), " | %s", method);
    else if (GetTickCount() - since > 20000) strcpy(label, " | Anti-lag: turn on Reflex in the game");
    SetOverlayLabel(label);
}
