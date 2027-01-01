#include "ShellProtocol.h"
#include "LoadedBridge.h"
#include <tlhelp32.h>
#include <cstdio>
#include <string>
#include <thread>
#include <vector>

namespace {
struct Search { DWORD process; std::vector<HWND> windows; };
BOOL CALLBACK Find(HWND window,LPARAM data) {
    auto& search = *reinterpret_cast<Search*>(data);
    DWORD process{}; GetWindowThreadProcessId(window,&process);
    wchar_t name[128]{}; GetClassNameW(window,name,128);
    if (process == search.process && std::wstring(name) == shellClass) search.windows.push_back(window);
    return TRUE;
}
DWORD Process(const wchar_t* name) {
    auto snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0);
    if (snapshot == INVALID_HANDLE_VALUE) return 0;
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    DWORD result{},session{}; ProcessIdToSessionId(GetCurrentProcessId(),&session);
    if (Process32FirstW(snapshot,&entry)) do {
        DWORD targetSession{};
        if (_wcsicmp(entry.szExeFile,name) == 0 && ProcessIdToSessionId(entry.th32ProcessID,&targetSession) && targetSession == session) { result = entry.th32ProcessID; break; }
    } while (Process32NextW(snapshot,&entry));
    CloseHandle(snapshot); return result;
}
void Collect(Search& search) {
    search.windows.clear();
    auto name = L"Local\\LiqvessaShellBridge.29-" + std::to_wstring(search.process);
    HANDLE mapping = OpenFileMappingW(FILE_MAP_READ,FALSE,name.c_str());
    if (mapping) {
        auto shared = static_cast<const ShellShared*>(MapViewOfFile(mapping,FILE_MAP_READ,0,0,sizeof(ShellShared)));
        if (shared) {
            for (LONG index = 0; index < shared->count && index < 32; ++index)
                Find(reinterpret_cast<HWND>(shared->windows[index]),reinterpret_cast<LPARAM>(&search));
            UnmapViewOfFile(shared);
        }
        CloseHandle(mapping);
    }
    if (!search.windows.empty()) return;
    auto snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);
    if (snapshot == INVALID_HANDLE_VALUE) return;
    THREADENTRY32 entry{}; entry.dwSize = sizeof(entry);
    if (Thread32First(snapshot,&entry)) do {
        if (entry.th32OwnerProcessID == search.process) EnumThreadWindows(entry.th32ThreadID,Find,reinterpret_cast<LPARAM>(&search));
    } while (Thread32Next(snapshot,&entry));
    CloseHandle(snapshot);
}
LiqvessaBridgeCompatibility BridgeInspection(DWORD process){
    wchar_t path[32768]{}; GetModuleFileNameW(nullptr,path,32768);
    std::wstring dll(path); dll = dll.substr(0,dll.find_last_of(L"\\") + 1) + L"Liqvessa.ShellBridge.dll";
    return LiqvessaInspectBridge(process,dll);
}
HRESULT Attach(DWORD process) {
    auto inspection=BridgeInspection(process);
    if(!inspection.compatible)return HRESULT_FROM_WIN32(ERROR_REVISION_MISMATCH);
    auto dll=inspection.path;
    HMODULE xaml = LoadLibraryExW(L"Windows.UI.Xaml.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!xaml) return HRESULT_FROM_WIN32(GetLastError());
    using Initialize = HRESULT(WINAPI*)(PCWSTR,DWORD,PCWSTR,PCWSTR,CLSID,PCWSTR);
    auto initialize = reinterpret_cast<Initialize>(GetProcAddress(xaml,"InitializeXamlDiagnosticsEx"));
    if (!initialize) { FreeLibrary(xaml); return E_NOTIMPL; }
    HRESULT result = E_FAIL;
    for (int attempt = 1; attempt <= 8 && FAILED(result); ++attempt) {
        std::thread worker([&] { auto connection = L"VisualDiagConnection" + std::to_wstring(attempt); result = initialize(connection.c_str(),process,nullptr,dll.c_str(),shellClsid,nullptr); });
        worker.join();
    }
    FreeLibrary(xaml); return result;
}
}

int wmain(int count,wchar_t** arguments) {
    if (count < 3) { puts("{\"ok\":false,\"error\":\"usage: target apply/restore/status [RRGGBB opacity radius]\"}"); return 2; }
    std::wstring target(arguments[1]),action(arguments[2]);
    if (target != L"taskbar" && target != L"start" && target != L"search") return 2;
    const bool menuOnly=target==L"taskbar"&&action==L"menuonly";
    if(menuOnly)action=L"restore";
    if (action != L"apply" && action != L"restore" && action != L"status" && action != L"tree") return 2;
    // Search is independently addressable for diagnostics/recovery. Never
    // activate or style it by assuming it has Start's background elements.
    if (target==L"search" && action==L"apply") {
        puts("{\"ok\":false,\"error\":\"SearchHost XAML targets are not verified\",\"stylingSupported\":false,\"changed\":0,\"targets\":0,\"errors\":1}");
        return 1;
    }
    DWORD process = target == L"start" ? Process(L"StartMenuExperienceHost.exe") : target==L"search" ? Process(L"SearchHost.exe") : 0;
    if (target == L"taskbar") GetWindowThreadProcessId(FindWindowW(L"Shell_TrayWnd",nullptr),&process);
    if (!process) {
        if (action != L"apply") { printf("{\"ok\":true,\"changed\":0,\"targets\":0,\"errors\":0,\"attachHresult\":0,\"processId\":0,\"stylingSupported\":%s}\n",target==L"search"?"false":"true"); return 0; }
        puts("{\"ok\":false,\"error\":\"target process not found\",\"changed\":0,\"targets\":0}"); return 1;
    }
    if((menuOnly||action==L"apply"||action==L"tree")&&!BridgeInspection(process).compatible){
        printf("{\"ok\":false,\"restartRequired\":true,\"processId\":%lu,\"attachHresult\":%lu,\"targets\":0,\"changed\":0,\"errors\":1}\n",process,DWORD(HRESULT_FROM_WIN32(ERROR_REVISION_MISMATCH)));
        return 1;
    }
    Search search{process,{}}; Collect(search);
    HRESULT attached = S_OK;
    if (search.windows.empty() && (menuOnly||action == L"apply"||action==L"tree")) {
        attached = Attach(process);
        for (int attempt = 0; attempt < 50 && search.windows.empty() && SUCCEEDED(attached); ++attempt) {
            Sleep(100); Collect(search);
        }
        if(SUCCEEDED(attached)&&search.windows.empty())attached=HRESULT_FROM_WIN32(ERROR_TIMEOUT);
    }
    // The receiver exists before the asynchronous initial XAML enumeration
    // reaches its background elements. Wait off the UI thread for ready targets.
    if(action==L"apply"&&SUCCEEDED(attached))for(int attempt=0;attempt<40;++attempt){
        bool ready=false;for(HWND window:search.windows)if(GetPropW(window,L"Liqvessa.Targets")){ready=true;break;}
        if(ready)break;Sleep(25);Collect(search);
    }
    ShellCommand command{1,action == L"apply" ? 1u : action == L"restore" ? 0u : action==L"tree"?3u:2u,0xFF202331u,35,24};
    if (action == L"apply" && count >= 6) {
        command.color = static_cast<uint32_t>(wcstoul(arguments[3],nullptr,16));
        command.opacity = static_cast<uint32_t>(wcstoul(arguments[4],nullptr,10));
        command.radius = static_cast<uint32_t>(wcstoul(arguments[5],nullptr,10));
        if(count>=9){command.materialMode=static_cast<uint32_t>(wcstoul(arguments[6],nullptr,10));command.refraction=static_cast<uint32_t>(wcstoul(arguments[7],nullptr,10));command.blur=static_cast<uint32_t>(wcstoul(arguments[8],nullptr,10));}
    }
    unsigned targets{},changed{},errors{},rounded{},color{},opacity{},radius{},optical{},opticalReady{},opticalFallback{},frameClips{};
    for (HWND window : search.windows) {
        COPYDATASTRUCT data{shellMagic,sizeof(command),&command}; DWORD_PTR result{};
        if (!SendMessageTimeoutW(window,WM_COPYDATA,0,reinterpret_cast<LPARAM>(&data),SMTO_ABORTIFHUNG | SMTO_BLOCK,2500,&result)) { ++errors; continue; }
        targets += static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Targets")));
        changed += static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Changed")));
        rounded += static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Rounded")));
        optical+=static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Optical")));opticalReady+=static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.OpticalReady")));
        opticalFallback+=static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.OpticalFallback")));
        color = static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Color")));
        opacity = static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Opacity")));
        radius = static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Radius")));
        frameClips+=static_cast<unsigned>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.FrameClip")));
        auto error = static_cast<uint32_t>(reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Error")));
        if (error) { ++errors; fwprintf(stderr,L"bridge error 0x%08x\n",error); }
    }
    bool pending=opticalFallback>0;
    bool ok = SUCCEEDED(attached) && errors == 0 && (action != L"apply" || (changed+opticalFallback==targets&&targets>0&&(command.materialMode==0||optical>0))) && (action != L"restore" || changed == 0);
    printf("{\"ok\":%s,\"targets\":%u,\"changed\":%u,\"errors\":%u,\"attachHresult\":%u,\"processId\":%lu,\"color\":%u,\"opacity\":%u,\"radius\":%u,\"rounded\":%u,\"optical\":%u,\"opticalReady\":%u,\"opticalFallback\":%u,\"pending\":%s,\"frameClips\":%u,\"stylingSupported\":%s}\n",ok ? "true":"false",targets,changed,errors,static_cast<uint32_t>(attached),process,color,opacity,radius,rounded,optical,opticalReady,opticalFallback,pending?"true":"false",frameClips,target==L"search"?"false":"true");
    fprintf(stderr,"readback color=%06X opacity=%u radius=%u rounded=%u/%u\n",color,opacity,radius,rounded,targets);
    return ok ? 0 : 1;
}
