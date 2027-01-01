#pragma once
#include <windows.h>
#include <cstdint>
#include <cwchar>
#include <string_view>
inline constexpr wchar_t shellClass[] = L"Liqvessa.ShellBridge.29";
inline constexpr ULONG_PTR shellMagic = 0x41555241;
inline constexpr CLSID shellClsid = {0x6dd4af2e,0x71b0,0x4db7,{0xa6,0xe9,0x73,0x1b,0x41,0x82,0x27,0x19}};
struct ShellCommand { uint32_t version; uint32_t command; uint32_t color; uint32_t opacity; uint32_t radius;uint32_t materialMode{},refraction=24,blur=6; };
struct ShellShared { uint32_t version; LONG count; uint64_t windows[32]; };

// Generation 29: shared wire layout, guarded activation and frame-ready fallback.
enum class ShellHost { Other, Start, Taskbar, Search };
enum class ShellBackground { None, Fill, Stroke, Background, Overlay, ControlBackground };
inline ShellHost ShellHostFromImage(const wchar_t* image) {
    if (!image) return ShellHost::Other;
    if (_wcsicmp(image,L"StartMenuExperienceHost.exe")==0) return ShellHost::Start;
    if (_wcsicmp(image,L"explorer.exe")==0) return ShellHost::Taskbar;
    if (_wcsicmp(image,L"SearchHost.exe")==0) return ShellHost::Search;
    return ShellHost::Other;
}
inline ShellBackground ShellClassifyBackground(ShellHost host,std::wstring_view type,std::wstring_view name) {
    // Search has a separate process and no verified background tree yet.
    // Reusing Start's names there would silently claim unsupported coverage.
    if (host!=ShellHost::Start && host!=ShellHost::Taskbar) return ShellBackground::None;
    if (type==L"Windows.UI.Xaml.Shapes.Rectangle") {
        if (name==L"BackgroundFill") return ShellBackground::Fill;
        if (name==L"BackgroundStroke") return ShellBackground::Stroke;
    }
    if (type==L"Windows.UI.Xaml.Controls.Border") {
        if (name==L"AcrylicBorder") return ShellBackground::Background;
        if (name==L"AcrylicOverlay") return ShellBackground::Overlay;
    }
    if (host==ShellHost::Start && type==L"Windows.UI.Xaml.Controls.MenuFlyoutPresenter")
        return ShellBackground::ControlBackground;
    return ShellBackground::None;
}
