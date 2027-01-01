#include "ExplorerProtocol.h"
#include "ExplorerLayout.h"
#include "LoadedBridge.h"
#include <cstdio>
#include <string>
#include <vector>
#include <map>
namespace {
LONG nativeFallback{};
struct Target { HWND window; DWORD process; DWORD thread; bool bootstrap; };
BOOL CALLBACK Enumerate(HWND window,LPARAM parameter) {
    wchar_t name[128]{}; GetClassNameW(window,name,128);
    bool bootstrap=std::wstring(name)==L"Shell_TrayWnd";
    if (std::wstring(name) != L"CabinetWClass"&&!bootstrap) return TRUE;
    DWORD process{}; DWORD thread = GetWindowThreadProcessId(window,&process);
    DWORD session{},currentSession{}; ProcessIdToSessionId(process,&session); ProcessIdToSessionId(GetCurrentProcessId(),&currentSession);
    HANDLE processHandle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,process);
    if (!processHandle) return TRUE;
    wchar_t executable[32768]{}; DWORD length = 32768;
    bool valid = QueryFullProcessImageNameW(processHandle,0,executable,&length) != FALSE;
    HANDLE targetToken{},currentToken{};
    valid = valid && OpenProcessToken(processHandle,TOKEN_QUERY,&targetToken) && OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&currentToken);
    BYTE targetUser[1024]{},currentUser[1024]{}; DWORD returned{};
    valid = valid && GetTokenInformation(targetToken,TokenUser,targetUser,sizeof(targetUser),&returned)
        && GetTokenInformation(currentToken,TokenUser,currentUser,sizeof(currentUser),&returned)
        && EqualSid(reinterpret_cast<TOKEN_USER*>(targetUser)->User.Sid,reinterpret_cast<TOKEN_USER*>(currentUser)->User.Sid);
    if (targetToken) CloseHandle(targetToken);
    if (currentToken) CloseHandle(currentToken);
    CloseHandle(processHandle);
    wchar_t windowsDirectory[MAX_PATH]{}; GetWindowsDirectoryW(windowsDirectory,MAX_PATH);
    std::wstring expected = std::wstring(windowsDirectory) + L"\\explorer.exe";
    if (valid && session == currentSession && _wcsicmp(executable,expected.c_str()) == 0){
        if(!bootstrap&&LiqvessaClassicShell(window)){++nativeFallback;return TRUE;}
        reinterpret_cast<std::vector<Target>*>(parameter)->push_back({window,process,thread,bootstrap});
    }
    return TRUE;
}
}
int wmain(int count,wchar_t** arguments) {
    if (count < 2) return 2;
    std::wstring action(arguments[1]);
    if (action != L"apply" && action != L"restore" && action != L"status" && action != L"tree") return 2;
    std::vector<Target> targets; EnumWindows(Enumerate,reinterpret_cast<LPARAM>(&targets));
    DWORD pid{},opacity=15,color=0x202331,corner=2,windowRadius=61,materialMode=0,systemBlur=1,materialRefraction=24,materialBlur=6,dark=1,windowEnabled=1,menus=0,menuOpacity=30,menuColor=0x202331,menuRadius=8;
    for(int index=2;index<count;++index){
        std::wstring option(arguments[index]);
        if(option.starts_with(L"--")){
            if(index+1>=count)return 2; wchar_t* end{};auto value=wcstoul(arguments[++index],&end,option==L"--color"||option==L"--menu-color"?16:10);if(!end||*end)return 2;
            if(option==L"--pid")pid=value;else if(option==L"--opacity"&&value<=100)opacity=value;
            else if(option==L"--color"&&value<=0xFFFFFF)color=value;else if(option==L"--corner"&&value<=3)corner=value;else if(option==L"--dark"&&value<=1)dark=value;
            else if(option==L"--windows"&&value<=1)windowEnabled=value;else if(option==L"--menus"&&value<=1)menus=value;
            else if(option==L"--window-radius"&&value<=61)windowRadius=value;
            else if(option==L"--system-blur"&&value<=2)systemBlur=value;
            else if(option==L"--material-mode"&&value<=2)materialMode=value;else if(option==L"--refraction"&&value<=48)materialRefraction=value;else if(option==L"--blur"&&value<=30)materialBlur=value;
            else if(option==L"--menu-opacity"&&value<=100)menuOpacity=value;else if(option==L"--menu-color"&&value<=0xFFFFFF)menuColor=value;else if(option==L"--menu-radius"&&value<=64)menuRadius=value;else return 2;
        }else if(count==3)pid=wcstoul(arguments[index],nullptr,10);else return 2;
    }
    if(pid)std::erase_if(targets,[&](const Target& target){return target.process!=pid;});
    size_t windowTargets{};for(const auto& target:targets)if(!target.bootstrap)++windowTargets;
    wchar_t location[32768]{}; GetModuleFileNameW(nullptr,location,32768);
    std::wstring path(location); path = path.substr(0,path.find_last_of(L"\\") + 1) + L"Liqvessa.ExplorerBridge.dll";
    std::map<DWORD,std::wstring> bridgePaths;
    if(action==L"apply"){
        // Complete the read-only preflight for ALL processes before loading a
        // bridge, opening shared state for activation, or installing any hook.
        DWORD incompatible{};
        for(const auto& target:targets)if(!bridgePaths.contains(target.process)){
            auto inspection=LiqvessaInspectBridge(target.process,path);
            bridgePaths.emplace(target.process,inspection.path);
            if(!inspection.compatible&&!incompatible)incompatible=target.process;
        }
        if(incompatible){
            printf("{\"ok\":false,\"windows\":0,\"targets\":%llu,\"error\":%lu,\"restartRequired\":true,\"restartProcessId\":%lu}\n",static_cast<unsigned long long>(windowTargets),DWORD(ERROR_REVISION_MISMATCH),incompatible);
            return 1;
        }
    }
    HMODULE bridge{};
    if(action==L"apply"){
        bridge=LoadLibraryExW(path.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!bridge) { puts("{\"ok\":false,\"windows\":0,\"error\":126}"); return 1; }
        if (!GetProcAddress(bridge,"LiqvessaExplorerHook")) { FreeLibrary(bridge); puts("{\"ok\":false,\"windows\":0,\"error\":127}"); return 1; }
    }
    LONG changed{},error{},hooks{};
    struct Counts { LONG windows,hooks,xamlTargets,xamlChanged,xamlError,xamlNodes,xamlMicros,xamlMaxMicros,menuChanged,menuError,materialStatus,xamlOptical,xamlOpticalReady,menuOptical,menuOpticalReady,menuOpticalFallback; };
    std::map<DWORD,Counts> processCounts;
    for (auto& target : targets) {
        auto name = explorerMappingPrefix + std::to_wstring(target.process);
        HANDLE mapping = CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(ExplorerShared),name.c_str());
        auto shared = mapping ? static_cast<ExplorerShared*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,sizeof(ExplorerShared))) : nullptr;
        if (!shared) { error = GetLastError(); if (mapping) CloseHandle(mapping); continue; }
        if(action==L"apply")shared->version = explorerProtocolVersion;
        if(action==L"apply") { InterlockedExchange(&shared->opacity,opacity);InterlockedExchange(&shared->color,color);InterlockedExchange(&shared->corner,corner);InterlockedExchange(&shared->windowRadius,windowRadius);InterlockedExchange(&shared->materialMode,materialMode);InterlockedExchange(&shared->systemBlur,systemBlur);InterlockedExchange(&shared->materialRefraction,materialRefraction);InterlockedExchange(&shared->materialBlur,materialBlur);InterlockedExchange(&shared->dark,dark);InterlockedExchange(&shared->menuOpacity,menuOpacity);InterlockedExchange(&shared->menuColor,menuColor);InterlockedExchange(&shared->menuRadius,menuRadius);shared->menuError=0; }
        if (action != L"status" && action != L"tree") {InterlockedExchange(&shared->enabled,action == L"apply" ? windowEnabled : 0);InterlockedExchange(&shared->menuEnabled,action == L"apply" ? menus : 0);}
        if (action != L"status" && action != L"tree") {
            InterlockedExchange64(&shared->heartbeat,static_cast<LONG64>(GetTickCount64()));
            shared->error = 0;
            if(action==L"restore"){
                // Old subclasses/watchdogs already own their callbacks. Ask
                // them to restore with disabled shared flags; never inject a
                // changed DLL just to clean up an older mapped generation.
                DWORD_PTR result{};
                if(!SendMessageTimeoutW(target.window,RegisterWindowMessageW(L"Liqvessa.ExplorerGlass.Watchdog.83"),0,0,SMTO_ABORTIFHUNG,2500,&result))error=GetLastError()?GetLastError():ERROR_TIMEOUT;
            }else{
            const auto& selectedPath=bridgePaths.at(target.process);
            HMODULE selected=selectedPath==path?bridge:LoadLibraryExW(selectedPath.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
            auto selectedHook=selected?reinterpret_cast<HOOKPROC>(GetProcAddress(selected,"LiqvessaExplorerHook")):nullptr;
            HHOOK installed = selectedHook?SetWindowsHookExW(WH_CALLWNDPROC,selectedHook,selected,target.thread):nullptr;
            if (!installed) error = GetLastError();
            else {
                DWORD_PTR result{};
                if (!SendMessageTimeoutW(target.window,WM_NULL,0,0,SMTO_ABORTIFHUNG,2500,&result)) error = GetLastError() ? GetLastError() : ERROR_TIMEOUT;
                UnhookWindowsHookEx(installed);
            }
            if(selected&&selected!=bridge)FreeLibrary(selected);
            }
        }
        if(action!=L"status")for(LONG index=0;index<shared->xamlCount && index<16;++index){auto receiver=reinterpret_cast<HWND>(shared->xamlReceivers[index]);DWORD owner{};GetWindowThreadProcessId(receiver,&owner);wchar_t receiverClass[128]{};GetClassNameW(receiver,receiverClass,128);if(owner==target.process && std::wstring(receiverClass)==explorerXamlClass){DWORD_PTR ignored{};SendMessageTimeoutW(receiver,RegisterWindowMessageW(explorerXamlRefresh),action==L"tree"?1:0,0,SMTO_ABORTIFHUNG,1500,&ignored);}}
        if(action==L"restore"){
            LONG remaining{};for(const auto& current:targets)if(current.process==target.process&&!current.bootstrap&&GetPropW(current.window,L"Liqvessa.BeforeShow.83"))++remaining;
            InterlockedExchange(&shared->windows,remaining);
        }
        processCounts[target.process] = {shared->windows,shared->hooks,shared->xamlTargets,shared->xamlChanged,shared->xamlError,shared->xamlNodes,shared->xamlMicros,shared->xamlMaxMicros,shared->menuChanged,shared->menuError,shared->materialStatus,shared->xamlOptical,shared->xamlOpticalReady,shared->menuOptical,shared->menuOpticalReady,shared->menuOpticalFallback};
        if (shared->error) error = shared->error;
        UnmapViewOfFile(shared); CloseHandle(mapping);
    }
    LONG xamlTargets{},xamlChanged{},xamlError{},xamlNodes{},xamlMicros{},xamlMaxMicros{},menuChanged{},menuError{},materialStatus{},xamlOptical{},xamlOpticalReady{},menuOptical{},menuOpticalReady{},menuOpticalFallback{};
    // The shared aggregate may outlive the last Cabinet HWND. Count actual
    // surviving styled windows, including an unsuccessful restore (its marker
    // remains), instead of blocking shutdown on a stale process-wide count.
    for(const auto& target:targets)if(!target.bootstrap&&GetPropW(target.window,L"Liqvessa.BeforeShow.83"))++changed;
    for (auto& entry : processCounts) { hooks += entry.second.hooks; xamlTargets+=entry.second.xamlTargets; xamlChanged+=entry.second.xamlChanged; bool hasCabinet=false;for(const auto& target:targets)if(target.process==entry.first&&!target.bootstrap)hasCabinet=true;
        // A separate shell/bootstrap process may not load WinUI at all. Do not
        // attribute its "not supported yet" to real folders in another process.
        bool optionalBootstrap=!hasCabinet&&windowTargets>0&&entry.second.xamlTargets==0&&entry.second.xamlError==ERROR_NOT_SUPPORTED;
        if(entry.second.xamlError&&!optionalBootstrap)xamlError=entry.second.xamlError;xamlNodes+=entry.second.xamlNodes;xamlMicros+=entry.second.xamlMicros;if(entry.second.xamlMaxMicros>xamlMaxMicros)xamlMaxMicros=entry.second.xamlMaxMicros; }
    for(const auto& entry:processCounts){menuChanged+=entry.second.menuChanged;menuOptical+=entry.second.menuOptical;menuOpticalReady+=entry.second.menuOpticalReady;menuOpticalFallback+=entry.second.menuOpticalFallback;xamlOptical+=entry.second.xamlOptical;xamlOpticalReady+=entry.second.xamlOpticalReady;if(materialStatus>=0)materialStatus=entry.second.materialStatus;if(entry.second.menuError)menuError=entry.second.menuError;}
    unsigned long long treePaints{},treeMisses{},gpuFrames{},nativePaints{},moveGpuFrames{},moveNativePaints{};for(const auto& target:targets)if(!target.bootstrap){moveGpuFrames+=reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.Move.GpuFrames"));moveNativePaints+=reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.Move.NativePaints"));gpuFrames+=reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.Glass.Frames"));nativePaints+=reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.Native.Paints"));treePaints+=reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.Glass.TreePaint"));treeMisses+=reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.Glass.TreeMiss"));}LONG systemBlurred{};for(const auto& target:targets)if(!target.bootstrap&&GetPropW(target.window,L"Liqvessa.SystemGlass.83"))++systemBlurred;LONG preShow{};for(const auto& target:targets)if(!target.bootstrap&&reinterpret_cast<ULONG_PTR>(GetPropW(target.window,L"Liqvessa.BeforeShow.83"))==1)++preShow;
    bool okay = error == 0 && (action != L"apply" || changed == static_cast<LONG>(windowEnabled?windowTargets:0));
    printf("{\"ok\":%s,\"windows\":%ld,\"targets\":%llu,\"hooks\":%ld,\"error\":%ld,\"xamlTargets\":%ld,\"xamlChanged\":%ld,\"xamlError\":%ld,\"xamlNodes\":%ld,\"xamlMicros\":%ld,\"xamlMaxMicros\":%ld,\"menuChanged\":%ld,\"menuError\":%ld,\"preShow\":%ld,\"materialStatus\":%ld,\"xamlOptical\":%ld,\"xamlOpticalReady\":%ld,\"treeGlassPaints\":%llu,\"treeGlassMisses\":%llu,\"gpuFrames\":%llu,\"nativePaints\":%llu,\"moveGpuFrames\":%llu,\"moveNativePaints\":%llu,\"systemBlurred\":%ld,\"nativeFallback\":%ld,\"menuOptical\":%ld,\"menuOpticalReady\":%ld,\"menuOpticalFallback\":%ld}\n",okay ? "true":"false",changed,static_cast<unsigned long long>(windowTargets),hooks,error,xamlTargets,xamlChanged,xamlError,xamlNodes,xamlMicros,xamlMaxMicros,menuChanged,menuError,preShow,materialStatus,xamlOptical,xamlOpticalReady,treePaints,treeMisses,gpuFrames,nativePaints,moveGpuFrames,moveNativePaints,systemBlurred,nativeFallback,menuOptical,menuOpticalReady,menuOpticalFallback);
    if(bridge)FreeLibrary(bridge); return okay ? 0 : 1;
}
