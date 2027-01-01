#pragma once
#include "GlassSurface.h"
#include <atomic>
#include <algorithm>
#include <thread>
#include <mutex>
#include <chrono>
#include <objbase.h>
#include "DpiContext.h"
#include "FrameCadence.h"
inline constexpr UINT glassFrameMessage=WM_APP+0x2a7;
inline std::atomic<ULONG_PTR> aurelisGlassNextHostIdentity{1};
inline float LiqvessaOpticsDpi(HWND window){using F=UINT(WINAPI*)(HWND);static auto dpi=reinterpret_cast<F>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));return dpi?float(dpi(window)):96.f;}
class WindowGlass {
    HWND host;uint32_t createFlags;ULONG_PTR expectedIdentity{};
    std::atomic<bool> stopped=false;
    std::atomic<unsigned> snapshotMillis=0;
    std::mutex settingsMutex;
    LiqvessaGlassOptions options;
    HANDLE stopEvent=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    HANDLE snapshotEvent=CreateEventW(nullptr,FALSE,FALSE,nullptr);
    HANDLE frameTimer=[](){auto timer=CreateWaitableTimerExW(nullptr,nullptr,2,TIMER_MODIFY_STATE|SYNCHRONIZE);return timer?timer:CreateWaitableTimerExW(nullptr,nullptr,0,TIMER_MODIFY_STATE|SYNCHRONIZE);}();
    std::thread worker;
    bool BindingCurrent()const{return !expectedIdentity||reinterpret_cast<ULONG_PTR>(GetPropW(host,LiqvessaGlassHostIdentityProperty))==expectedIdentity;}
    void RetireBinding(){if(expectedIdentity&&BindingCurrent())RemovePropW(host,LiqvessaGlassHostIdentityProperty);}
    bool PumpUntil(std::chrono::steady_clock::time_point deadline){
        // Bound each batch: a self-reposting HWND must not hide the timer or
        // cancellation event behind an endlessly replenished posted queue.
        for(unsigned count=0;count<64&&!stopped&&std::chrono::steady_clock::now()<deadline;++count){
            MSG message{};if(!PeekMessageW(&message,nullptr,0,0,PM_REMOVE))break;
            if(message.message==WM_QUIT){stopped=true;return false;}
            TranslateMessage(&message);DispatchMessageW(&message);
        }
        return !stopped;
    }
    bool WaitNext(std::chrono::steady_clock::time_point deadline){
        auto remaining=deadline-std::chrono::steady_clock::now();
        if(remaining<=std::chrono::steady_clock::duration::zero())return !stopped;
        LARGE_INTEGER due{};due.QuadPart=-std::max<LONGLONG>(1,std::chrono::duration_cast<std::chrono::nanoseconds>(remaining).count()/100);
        if(!SetWaitableTimer(frameTimer,&due,0,nullptr,nullptr,FALSE)){status=-51;return false;}
        HANDLE handles[]{stopEvent,snapshotEvent,frameTimer};
        while(!stopped){
            if(std::chrono::steady_clock::now()>=deadline)return true;
            auto result=MsgWaitForMultipleObjectsEx(3,handles,INFINITE,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
            if(result==WAIT_OBJECT_0)return false;
            if(result==WAIT_OBJECT_0+1||result==WAIT_OBJECT_0+2)return true;
            if(result!=WAIT_OBJECT_0+3){status=-52;return false;}
            if(!PumpUntil(deadline))return false;
        }
        return false;
    }
    void Run(){
        if(stopped||!IsWindow(host)||!BindingCurrent())return;
        if(!stopEvent||!snapshotEvent||!frameTimer){status=-50;return;}
        LiqvessaDpiContext physicalPixels;
        HRESULT apartment=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
        {
            GlassSurface surface(host,createFlags,expectedIdentity);bool first=true;LiqvessaFrameCadence cadence;
            while(!stopped&&IsWindow(host)&&BindingCurrent()){
                auto nextFrame=std::chrono::steady_clock::now()+cadence.Period(host);
                // The presenter is now a visible Win32 window. Dispatch sent
                // messages too; a condition-variable-only worker strands region,
                // hit-testing and window-manager requests from other threads.
                if(!PumpUntil(nextFrame)||!BindingCurrent())break;
                if(auto milliseconds=snapshotMillis.exchange(0))surface.Freeze(milliseconds);
                LiqvessaGlassOptions settings;{std::lock_guard lock(settingsMutex);settings=options;}
                RECT area{};
                if(GetClientRect(host,&area)){
                    POINT origin{};ClientToScreen(host,&origin);OffsetRect(&area,origin.x,origin.y);
                    settings.dpi=LiqvessaOpticsDpi(host);
                    // The GPU target needs the same contour as the native host.
                    // DWM/window regions alone do not clip a composition visual.
                    if(IsZoomed(host))settings.radius=0;
                    status=surface.Present(area,settings);
                    if(stopped||!BindingCurrent())break;
                    if(status==0){++frames;if(first){PostMessageW(host,glassFrameMessage,0,0);first=false;}}
                }
                // The deadline includes rendering. A coarse 33 ms sleep AFTER
                // Present produced ~47 ms gaps on Windows (about 21 fps).
                // Keep the visible HWND responsive while waiting; no global
                // timer-resolution changes or busy-wait loop are required.
                if(!WaitNext(nextFrame))break;
            }
        }
        if(SUCCEEDED(apartment))CoUninitialize();
    }
public:
    std::atomic<int> status=1;
    std::atomic<unsigned long long> frames=0;
    WindowGlass(HWND window,const LiqvessaGlassOptions& settings,uint32_t flags=0):host(window),createFlags(flags),options(settings){
        if(createFlags&LiqvessaGlassCreateChildPresenter){
            if(GetWindowThreadProcessId(host,nullptr)!=GetCurrentThreadId()){status=-55;return;}
            do{expectedIdentity=aurelisGlassNextHostIdentity.fetch_add(1);}while(!expectedIdentity);
            if(!SetPropW(host,LiqvessaGlassHostIdentityProperty,reinterpret_cast<HANDLE>(expectedIdentity))){status=-55;return;}
        }
        try{worker=std::thread([this]{Run();});}catch(...){RetireBinding();throw;}
    }
    ~WindowGlass(){
        stopped=true;if(stopEvent)SetEvent(stopEvent);
        // Retire before sent-message pumping can reenter and publish a new owner.
        // Never remove a replacement's stamp or restore the previous generation.
        RetireBinding();
        if(worker.joinable()){
            if(createFlags&LiqvessaGlassCreateChildPresenter){
                // Cross-thread child creation/destruction may synchronously ask
                // its parent for window state. Service sent messages only while
                // waiting; never dispatch posted input or return before cleanup.
                HANDLE thread=worker.native_handle();
                while(WaitForSingleObject(thread,0)==WAIT_TIMEOUT){
                    DWORD ready=MsgWaitForMultipleObjectsEx(1,&thread,INFINITE,QS_SENDMESSAGE,MWMO_INPUTAVAILABLE);
                    if(ready==WAIT_OBJECT_0)break;
                    if(ready!=WAIT_OBJECT_0+1)break;
                    MSG message{};PeekMessageW(&message,nullptr,0,0,PM_NOREMOVE|PM_QS_SENDMESSAGE);
                }
            }
            worker.join();
        }
        if(frameTimer)CloseHandle(frameTimer);if(snapshotEvent)CloseHandle(snapshotEvent);if(stopEvent)CloseHandle(stopEvent);
    }
    bool FreezeForSnapshot(unsigned milliseconds){unsigned duration=milliseconds&0xffffu,mode=milliseconds>>16;if(duration<500||duration>5000||mode>2)return false;snapshotMillis=milliseconds;if(snapshotEvent)SetEvent(snapshotEvent);return true;}
    void Configure(const LiqvessaGlassOptions& value){std::lock_guard lock(settingsMutex);options=value;}
    bool Paint(HDC destination,HWND owner,const RECT& bounds){
        if(status!=0||!owner||bounds.right<=bounds.left||bounds.bottom<=bounds.top)return false;
        // Transparent GDI reveals the independent GPU layer. No per-frame text repaint.
        return PatBlt(destination,bounds.left,bounds.top,bounds.right-bounds.left,bounds.bottom-bounds.top,BLACKNESS)!=FALSE;
    }
};
