#pragma once
#include <windows.h>
// Classic Control Panel shares CabinetWClass, but has a rebar/WorkerW header
// rather than the WinUI header. Its native layout and text are not compatible
// with the modern Explorer alpha/frame replacement.
inline bool LiqvessaClassicShell(HWND window){
    return FindWindowExW(window,nullptr,L"WorkerW",nullptr)&&
        !FindWindowExW(window,nullptr,L"Microsoft.UI.Content.DesktopChildSiteBridge",nullptr);
}
