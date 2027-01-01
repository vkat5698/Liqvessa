#pragma once
#include <windows.h>
#include <chrono>

// Match the output containing the host instead of polling every window at 60Hz.
// Re-query periodically for a rate change, immediately for a monitor change.
// This only schedules submissions: it does not claim DWM scanout synchronization.
class LiqvessaFrameCadence {
    HMONITOR monitor{};
    ULONGLONG checked{};
    std::chrono::nanoseconds period{16666667};
public:
    std::chrono::nanoseconds Period(HWND host){
        auto current=MonitorFromWindow(host,MONITOR_DEFAULTTONEAREST);
        auto now=GetTickCount64();
        if(!monitor||current!=monitor||now-checked>=1000){
            checked=now;monitor=current;
            MONITORINFOEXW info{};info.cbSize=sizeof(info);
            DEVMODEW mode{};mode.dmSize=sizeof(mode);
            DWORD hz=60;
            if(current&&GetMonitorInfoW(current,&info)&&EnumDisplaySettingsW(info.szDevice,ENUM_CURRENT_SETTINGS,&mode)
                &&mode.dmDisplayFrequency>=24&&mode.dmDisplayFrequency<=360)hz=mode.dmDisplayFrequency;
            period=std::chrono::nanoseconds(1000000000ull/hz);
        }
        return period;
    }
};
