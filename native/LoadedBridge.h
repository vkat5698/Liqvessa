#pragma once
#include <windows.h>
#include <tlhelp32.h>
#include <psapi.h>
#include <cstring>
#include <string>
#include <vector>
#include <cstdint>
inline bool LiqvessaSameBridgeFile(const std::wstring& left,const std::wstring& right){
    HANDLE a=CreateFileW(left.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,0,nullptr);
    if(a==INVALID_HANDLE_VALUE)return false;
    HANDLE b=CreateFileW(right.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,0,nullptr);
    if(b==INVALID_HANDLE_VALUE){CloseHandle(a);return false;}
    LARGE_INTEGER as{},bs{};bool equal=GetFileSizeEx(a,&as)&&GetFileSizeEx(b,&bs)&&as.QuadPart==bs.QuadPart&&as.QuadPart>0&&as.QuadPart<=32*1024*1024;
    unsigned char ab[8192],bb[8192];
    while(equal){DWORD ac{},bc{};equal=ReadFile(a,ab,sizeof(ab),&ac,nullptr)&&ReadFile(b,bb,sizeof(bb),&bc,nullptr)&&ac==bc&&!std::memcmp(ab,bb,ac);if(!equal||!ac)break;}
    CloseHandle(a);CloseHandle(b);return equal;
}
inline bool LiqvessaMappedBridgeFile(DWORD process,const void* base,const std::wstring& expected){
    HANDLE host=OpenProcess(PROCESS_QUERY_INFORMATION|PROCESS_VM_READ,FALSE,process);
    if(!host)return false;
    wchar_t backing[32768]{};
    DWORD length=K32GetMappedFileNameW(host,const_cast<void*>(base),backing,32768);
    DWORD queryError=length?ERROR_SUCCESS:GetLastError();
    std::wstring mapped;
    if(length&&length<32768)mapped.assign(backing,length);
    else if(!length&&queryError==ERROR_MORE_DATA){
        // PSAPI can reject a device-form name exceeding MAX_PATH even with a
        // larger caller buffer. Query the same mapping metadata, preserving
        // the same process rights. Never fall back on access-denied/errors to
        // a loader's cached path or unverified disk bytes.
        struct Name {USHORT length,capacity;PWSTR text;};
        using Query=LONG(NTAPI*)(HANDLE,const void*,int,void*,SIZE_T,SIZE_T*);
        auto query=reinterpret_cast<Query>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"),"NtQueryVirtualMemory"));
        std::vector<uintptr_t> storage((65536+sizeof(Name)+sizeof(uintptr_t)-1)/sizeof(uintptr_t));
        SIZE_T returned{};
        if(query&&query(host,base,2,storage.data(),storage.size()*sizeof(uintptr_t),&returned)>=0&&
            returned>=sizeof(Name)&&returned<=storage.size()*sizeof(uintptr_t)){
            auto name=reinterpret_cast<const Name*>(storage.data());
            auto first=reinterpret_cast<uintptr_t>(storage.data()),last=first+returned;
            auto text=reinterpret_cast<uintptr_t>(name->text);
            if(name->length&&name->length%sizeof(wchar_t)==0&&name->capacity>=name->length&&
                text>=first+sizeof(Name)&&text<=last&&name->length<=last-text)
                mapped.assign(name->text,name->length/sizeof(wchar_t));
        }
    }
    CloseHandle(host);
    // The loader's cached path can now name a replacement file. Query the
    // actual mapped file (including a rename), using its NT device path.
    return !mapped.empty()&&mapped[0]==L'\\'&&LiqvessaSameBridgeFile(std::wstring(L"\\\\?\\GLOBALROOT")+mapped,expected);
}
struct LiqvessaBridgeCompatibility {bool compatible=false,loaded=false;std::wstring path;};
// Inspect every same-name image, not just the first reusable one. An unreadable
// snapshot/backing file cannot establish that applying a new bridge is safe.
inline LiqvessaBridgeCompatibility LiqvessaInspectBridge(DWORD process,const std::wstring& expected){
    LiqvessaBridgeCompatibility result;result.path=expected;
    HANDLE snapshot=INVALID_HANDLE_VALUE;
    for(unsigned retry=0;retry<3;++retry){snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPMODULE|TH32CS_SNAPMODULE32,process);if(snapshot!=INVALID_HANDLE_VALUE||GetLastError()!=ERROR_BAD_LENGTH)break;}
    if(snapshot==INVALID_HANDLE_VALUE)return result;
    auto separator=expected.find_last_of(L"\\/");auto name=expected.substr(separator==std::wstring::npos?0:separator+1);
    MODULEENTRY32W module{};module.dwSize=sizeof(module);
    if(Module32FirstW(snapshot,&module))do{
        if(_wcsicmp(module.szModule,name.c_str())!=0)continue;
        result.loaded=true;
        if(!LiqvessaSameBridgeFile(module.szExePath,expected)||!LiqvessaMappedBridgeFile(process,module.modBaseAddr,expected)){CloseHandle(snapshot);return result;}
        if(result.path==expected)result.path=module.szExePath;
    }while(Module32NextW(snapshot,&module));
    result.compatible=GetLastError()==ERROR_NO_MORE_FILES;
    CloseHandle(snapshot);return result;
}
// Legacy path selection: callers that activate Explorer must first require a
// compatible inspection; choosing the expected path alone does not retire DLLs.
inline std::wstring LiqvessaLoadedBridge(DWORD process,const std::wstring& expected){
    auto result=LiqvessaInspectBridge(process,expected);return result.compatible?result.path:expected;
}
