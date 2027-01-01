#pragma once
#include <windows.h>
#include <dwmapi.h>
#include <algorithm>
#include "DpiContext.h"

// Explicit opt-in window-region mode. Existing application-shaped windows
// are excluded by the caller. Windows owns a region after successful SetWindowRgn.
inline constexpr wchar_t radiusOwner[] = L"AURELIS.Studio.Radius.1";
inline bool UnshapedWindow(HWND window) {
    HRGN region=CreateRectRgn(0,0,0,0);
    if(!region)return false;
    int kind=GetWindowRgn(window,region);DeleteObject(region);
    return kind==ERROR;
}
inline bool RegionRoundingSupported(HWND window) {
    // A region disables DWM's non-client rendering on Windows 11. Even when
    // SetWindowRgn succeeds, standard caption buttons can disappear. Never
    // treat that as a supported arbitrary-radius operation.
    BOOL nonClient{};
    if(FAILED(DwmGetWindowAttribute(window,DWMWA_NCRENDERING_ENABLED,&nonClient,sizeof(nonClient)))||nonClient)return false;
    return (GetWindowLongPtrW(window,GWL_STYLE)&WS_CAPTION)==0 && UnshapedWindow(window);
}
inline bool ResetWindowRadius(HWND window) {
    if(!GetPropW(window,radiusOwner))return true;
    if(!SetWindowRgn(window,nullptr,TRUE))return false;
    RemovePropW(window,radiusOwner);return true;
}
inline bool ApplyWindowRadius(HWND window,int radius) {
    LiqvessaDpiContext physicalPixels;
    static thread_local bool updating=false;
    if(updating)return true;
    struct Guard{bool& value;Guard(bool& flag):value(flag){value=true;}~Guard(){value=false;}} guard(updating);
    if(radius<0||radius>61)return false;
    if(radius==61||IsZoomed(window)||IsIconic(window))return ResetWindowRadius(window);
    if(!GetPropW(window,radiusOwner)&&!RegionRoundingSupported(window))return false;
    RECT outer{},frame{};
    if(!GetWindowRect(window,&outer))return false;
    MONITORINFO monitor{};monitor.cbSize=sizeof(monitor);
    if(GetMonitorInfoW(MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST),&monitor)
        && outer.left<=monitor.rcMonitor.left&&outer.top<=monitor.rcMonitor.top
        && outer.right>=monitor.rcMonitor.right&&outer.bottom>=monitor.rcMonitor.bottom)return ResetWindowRadius(window);
    frame=outer;
    RECT visible{};
    if(SUCCEEDED(DwmGetWindowAttribute(window,DWMWA_EXTENDED_FRAME_BOUNDS,&visible,sizeof(visible)))
        && visible.right>visible.left&&visible.bottom>visible.top) {
        RECT intersection{};if(IntersectRect(&intersection,&outer,&visible))frame=intersection;
    }
    OffsetRect(&frame,-outer.left,-outer.top);
    using Dpi=UINT(WINAPI*)(HWND);static auto dpi=reinterpret_cast<Dpi>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));
    int pixels=MulDiv(radius,dpi?dpi(window):96,96);
    pixels=std::min(pixels,int(std::min(frame.right-frame.left,frame.bottom-frame.top)/2));
    HRGN wanted=pixels?CreateRoundRectRgn(frame.left,frame.top,frame.right+1,frame.bottom+1,pixels*2,pixels*2)
        :CreateRectRgn(frame.left,frame.top,frame.right,frame.bottom);
    if(!wanted)return false;
    HRGN actual=CreateRectRgn(0,0,0,0);
    bool equal=actual&&GetWindowRgn(window,actual)!=ERROR&&EqualRgn(wanted,actual);
    if(actual)DeleteObject(actual);
    if(equal){DeleteObject(wanted);return true;}
    auto prior=GetPropW(window,radiusOwner);
    if(!SetPropW(window,radiusOwner,reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(radius+1)))){DeleteObject(wanted);return false;}
    if(SetWindowRgn(window,wanted,TRUE))return true;
    if(prior)SetPropW(window,radiusOwner,prior);else RemovePropW(window,radiusOwner);
    DeleteObject(wanted);return false;
}
