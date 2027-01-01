#pragma once
#include <windows.h>
#include <cstdint>
struct LiqvessaGlassOptions {
    uint32_t size=sizeof(LiqvessaGlassOptions),regular=0;
    float refraction=24,blur=6,radius=8,tint=.08f;
    uint32_t color=0x202331;
    float dpi=96;
};
inline constexpr uint32_t LiqvessaGlassRegular=1u, LiqvessaGlassZeroTintMenuContrast=2u;
// Opt-in host-child presenter. Unknown flag bits are rejected.
inline constexpr uint32_t LiqvessaGlassCreateChildPresenter=1u;
inline constexpr wchar_t LiqvessaGlassHostIdentityProperty[]=L"Liqvessa.GlassPresenter.Identity.1";
using GlassCreateBound=void*(__cdecl*)(HWND,uint32_t,ULONG_PTR);
using GlassCreateForHost=void*(__cdecl*)(HWND,uint32_t);
using GlassCreate=void*(__cdecl*)(HWND);
using GlassRender=int(__cdecl*)(void*,RECT,const LiqvessaGlassOptions*,unsigned char*,uint32_t);
using GlassDestroy=void(__cdecl*)(void*);
using GlassPresent=int(__cdecl*)(void*,RECT,const LiqvessaGlassOptions*);
using GlassPane=int(__cdecl*)(void*,RECT);

using GlassFreeze=int(__cdecl*)(void*,uint32_t);
