#pragma once
#include <windows.h>
// Win32 rectangles used by the renderer/region code are physical desktop pixels.
// Restore the caller's context after every operation, including failures.
class LiqvessaDpiContext {
    using Set=HANDLE(WINAPI*)(HANDLE);
    static Set Function(){static auto fn=reinterpret_cast<Set>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"SetThreadDpiAwarenessContext"));return fn;}
    HANDLE previous{};
public:
    LiqvessaDpiContext(){if(auto fn=Function())previous=fn(reinterpret_cast<HANDLE>(static_cast<LONG_PTR>(-4)));}
    ~LiqvessaDpiContext(){if(previous)if(auto fn=Function())fn(previous);}
    LiqvessaDpiContext(const LiqvessaDpiContext&)=delete;
};
