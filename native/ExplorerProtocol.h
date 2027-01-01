#pragma once
#include <windows.h>
#include <cstdint>
struct ExplorerShared {
    uint32_t version;
    volatile LONG enabled;
    volatile LONG windows;
    volatile LONG hooks;
    volatile LONG opacity;
    volatile LONG color;
    volatile LONG corner;
    volatile LONG windowRadius;
    volatile LONG materialMode;
    volatile LONG systemBlur;
    volatile LONG materialRefraction;
    volatile LONG materialBlur;
    volatile LONG materialStatus;
    volatile LONG dark;
    volatile LONG error;
    volatile LONG menuEnabled;
    volatile LONG menuOpacity;
    volatile LONG menuColor;
    volatile LONG menuRadius;
    volatile LONG menuChanged;
    volatile LONG menuError;
    volatile LONG menuOptical;
    volatile LONG menuOpticalReady;
    volatile LONG menuOpticalFallback;
    volatile LONG64 heartbeat;
    volatile LONG xamlTargets;
    volatile LONG xamlChanged;
    volatile LONG xamlError;
    volatile LONG xamlOptical;
    volatile LONG xamlOpticalReady;
    volatile LONG xamlNodes;
    volatile LONG xamlMicros;
    volatile LONG xamlMaxMicros;
    volatile LONG xamlCount;
    uint64_t xamlReceivers[16];
};
inline constexpr UINT_PTR explorerSubclass = 0x415545e0;
inline constexpr uint32_t explorerProtocolVersion = 83;
inline constexpr wchar_t explorerMappingPrefix[] = L"Local\\Liqvessa.ExplorerGlass.83-";
inline constexpr wchar_t explorerXamlClass[] = L"Liqvessa.ExplorerXaml.83";
inline constexpr wchar_t explorerXamlRefresh[] = L"Liqvessa.ExplorerXaml.Refresh.83";
