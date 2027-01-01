#pragma once
#include <windows.h>
#include <tlhelp32.h>
#include <cwchar>
#include <initializer_list>
#include <string>
#include <cstdint>
// The same short-lived, process-bound confirmation used by the managed agent.
// Checking the process name alone cannot distinguish idle AnyDesk from a connection.
inline bool LiqvessaLocalCaptureConfirmed(){
    wchar_t folder[32768]{};
    DWORD length=GetEnvironmentVariableW(L"AURELIS_DATA_DIR",folder,32768);
    std::wstring path;
    if(length&&length<32768)path=folder;
    else {length=GetEnvironmentVariableW(L"LOCALAPPDATA",folder,32768);if(!length||length>=32768)return false;path=std::wstring(folder)+L"\\AurelisStudio";}
    path+=L"\\local-capture-session.json";
    HANDLE file=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(file==INVALID_HANDLE_VALUE)return false;
    LARGE_INTEGER size{};char bytes[4097]{};DWORD read{};
    bool valid=GetFileSizeEx(file,&size)&&size.QuadPart>0&&size.QuadPart<=4096&&ReadFile(file,bytes,DWORD(size.QuadPart),&read,nullptr)&&read==size.QuadPart;CloseHandle(file);
    if(!valid)return false;std::string json(bytes,read);
    auto number=[&](const char* key,uint64_t& result){
        std::string field=std::string("\"")+key+"\"";auto pos=json.find(field);
        if(pos==std::string::npos||json.find(field,pos+field.size())!=std::string::npos)return false;
        pos=json.find_first_not_of(" \t\r\n",pos+field.size());if(pos==std::string::npos||json[pos++]!=':')return false;
        pos=json.find_first_not_of(" \t\r\n",pos);if(pos==std::string::npos)return false;
        size_t first=pos;result=0;
        while(pos<json.size()&&json[pos]>='0'&&json[pos]<='9'){unsigned digit=json[pos++]-'0';if(result>(UINT64_MAX-digit)/10)return false;result=result*10+digit;}
        if(pos==first)return false;pos=json.find_first_not_of(" \t\r\n",pos);return pos!=std::string::npos&&(json[pos]==','||json[pos]=='}');
    };
    uint64_t pid{},started{},session{},expires{};
    if(!number("processId",pid)||!number("processStarted",started)||!number("sessionId",session)||!number("expires",expires)||pid>MAXDWORD||session>MAXDWORD)return false;
    auto ticks=[](FILETIME time){return (uint64_t(time.dwHighDateTime)<<32|time.dwLowDateTime)+504911232000000000ull;};
    FILETIME now{};GetSystemTimeAsFileTime(&now);auto utc=ticks(now);if(expires<=utc||expires-utc>250000000ull)return false;
    DWORD ownerSession{},currentSession{};
    if(!ProcessIdToSessionId(DWORD(pid),&ownerSession)||!ProcessIdToSessionId(GetCurrentProcessId(),&currentSession)||ownerSession!=currentSession||ownerSession!=session)return false;
    HANDLE owner=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION|SYNCHRONIZE,FALSE,DWORD(pid));if(!owner)return false;
    FILETIME created{},ended{},kernel{},user{};
    valid=WaitForSingleObject(owner,0)==WAIT_TIMEOUT&&GetProcessTimes(owner,&created,&ended,&kernel,&user)&&ticks(created)==started;CloseHandle(owner);return valid;
}
inline bool LiqvessaRemoteAccessPresent(){
    static thread_local ULONGLONG checked{};static thread_local bool remote=true;
    if(GetSystemMetrics(SM_REMOTESESSION)!=0)return true;
    auto now=GetTickCount64();if(checked&&now-checked<500)return remote&&!LiqvessaLocalCaptureConfirmed();checked=now;
    remote=false;
    HANDLE snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0);if(snapshot==INVALID_HANDLE_VALUE){remote=true;return true;}
    PROCESSENTRY32W entry{};entry.dwSize=sizeof(entry);
    if(Process32FirstW(snapshot,&entry))do{
        for(const wchar_t* name:{L"AnyDesk.exe",L"TeamViewer.exe",L"TeamViewer_Service.exe",L"rustdesk.exe",L"remoting_host.exe",L"ScreenConnect.ClientService.exe",L"winvnc.exe",L"tvnserver.exe"})if(!_wcsicmp(entry.szExeFile,name))remote=true;
    }while(Process32NextW(snapshot,&entry));
    CloseHandle(snapshot);return remote&&!LiqvessaLocalCaptureConfirmed();
}
inline bool LiqvessaDiagnosticCapture(HWND host){
    wchar_t process[32768]{},type[128]{},flag[8]{},directory[32768]{};GetModuleFileNameW(nullptr,process,32768);GetClassNameW(host,type,128);auto tail=wcsrchr(process,L'\\');auto name=tail?tail+1:process;
    if(!_wcsicmp(name,L"Liqvessa.Preview.exe")&&!wcscmp(type,L"LiqvessaPreviewWindow"))return true;
    return !_wcsicmp(name,L"Liqvessa.Studio.exe")&&GetEnvironmentVariableW(L"AURELIS_SHELL_DISABLED",flag,8)&&!wcscmp(flag,L"1")&&GetEnvironmentVariableW(L"AURELIS_DATA_DIR",directory,32768)>0;
}
