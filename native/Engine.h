#pragma once
#include <windows.h>
#include <cstdint>

struct LiqvessaStyle {
    uint32_t mask;
    uint32_t dark;
    uint32_t corner;
    uint32_t border;
    uint32_t caption;
    uint32_t text;
    uint32_t backdrop;
    uint32_t radius;
};

struct LiqvessaSnapshot {
    uint64_t window;
    uint64_t processStarted;
    uint64_t marker;
    uint32_t processId;
    LiqvessaStyle style;
};

struct LiqvessaWindow {
    uint64_t window;
    uint32_t processId;
    wchar_t title[256];
    wchar_t executable[260];
    wchar_t className[128];
};

#ifdef AURELIS_EXPORTS
#define AURELIS_API extern "C" __declspec(dllexport)
#else
#define AURELIS_API extern "C" __declspec(dllimport)
#endif

AURELIS_API int __cdecl LiqvessaEnumerate(LiqvessaWindow* windows, int capacity);
AURELIS_API int __cdecl LiqvessaCapture(uint64_t window, uint64_t marker, LiqvessaSnapshot* snapshot);
AURELIS_API int __cdecl LiqvessaApply(const LiqvessaSnapshot* snapshot, const LiqvessaStyle* style);
AURELIS_API int __cdecl LiqvessaRestore(const LiqvessaSnapshot* snapshot);
AURELIS_API int __cdecl LiqvessaCheck(const LiqvessaSnapshot* snapshot);
AURELIS_API int __cdecl LiqvessaVersion();
AURELIS_API int __cdecl LiqvessaRound(const LiqvessaSnapshot* snapshot, int radius);
