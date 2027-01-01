// Windows 11 x64, per-user uninstall sidecar. No shell control or task deletion.
// Exit: 0 ready/clean, 1 locked, 2 unsafe ownership/path, 3 OS failure,
// 4 unknown data preserved (clean only), 5 outstanding recovery checkpoint.
#include <windows.h>
#include <aclapi.h>
#include <shlobj.h>
#include <sddl.h>
#include <taskschd.h>
#include <string>
#include <vector>
#include <memory>
#include <stdexcept>
#include <cwctype>
#include <iostream>

namespace {
struct Failure { int code; std::wstring path; };
[[noreturn]] void fail(int code, const std::wstring& path) { throw Failure{code, path}; }
int osCode() { auto e=GetLastError(); return e==ERROR_SHARING_VIOLATION || e==ERROR_LOCK_VIOLATION ? 1 : 3; }
struct Close { void operator()(void* p) const { if(p && p!=INVALID_HANDLE_VALUE) CloseHandle(p); } };
using Handle=std::unique_ptr<void,Close>;
std::vector<BYTE> sid;
std::wstring adminLocalRoot;
void currentSid() {
    HANDLE raw{};
    if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&raw)) fail(3,L"process token");
    Handle token(raw); DWORD bytes{};
    GetTokenInformation(token.get(),TokenUser,nullptr,0,&bytes);
    std::vector<BYTE> buffer(bytes);
    if(!GetTokenInformation(token.get(),TokenUser,buffer.data(),bytes,&bytes)) fail(3,L"user SID");
    auto user=reinterpret_cast<TOKEN_USER*>(buffer.data());
    sid.resize(GetLengthSid(user->User.Sid));
    if(!CopySid(static_cast<DWORD>(sid.size()),sid.data(),user->User.Sid)) fail(3,L"copy SID");
    // A full administrator token can create files owned by its default group.
    alignas(TOKEN_OWNER) BYTE owner[sizeof(TOKEN_OWNER)+SECURITY_MAX_SID_SIZE]{};
    wchar_t local[MAX_PATH]{};
    if(GetTokenInformation(token.get(),TokenOwner,owner,sizeof(owner),&bytes) &&
       IsWellKnownSid(reinterpret_cast<TOKEN_OWNER*>(owner)->Owner,WinBuiltinAdministratorsSid) &&
       SUCCEEDED(SHGetFolderPathW(nullptr,CSIDL_LOCAL_APPDATA,nullptr,SHGFP_TYPE_CURRENT,local)))
        adminLocalRoot=local;
}
std::wstring full(const wchar_t* input) {
    std::wstring s=input;
    if(s.size()<4 || s[1]!=L':' || s[2]!=L'\\' || !iswalpha(s[0]) ||
       s.find_first_of(L"/*?\"\r\n")!=s.npos || s.find(L':',2)!=s.npos) fail(2,s);
    while(s.size()>3 && s.back()==L'\\') s.pop_back();
    for(size_t start=3;start<s.size();) {
        auto end=s.find(L'\\',start); auto part=s.substr(start,end-start);
        if(part.empty() || part==L"." || part==L".." || part.back()==L'.' || part.back()==L' ') fail(2,s);
        if(end==s.npos) break;
        start=end+1;
    }
    if(GetDriveTypeW(s.substr(0,3).c_str())!=DRIVE_FIXED) fail(2,s);
    return s;
}
bool same(const std::wstring& a,const std::wstring& b) { return _wcsicmp(a.c_str(),b.c_str())==0; }
bool below(const std::wstring& a,const std::wstring& b) {
    return a.size()>b.size() && a[b.size()]==L'\\' && _wcsnicmp(a.c_str(),b.c_str(),b.size())==0;
}
bool absent(const std::wstring& path) {
    if(GetFileAttributesW(path.c_str())!=INVALID_FILE_ATTRIBUTES) return false;
    auto e=GetLastError(); if(e==ERROR_FILE_NOT_FOUND || e==ERROR_PATH_NOT_FOUND) return true;
    fail(3,path);
}
// Ancestors stay pinned against replacement for the duration of this operation.
std::vector<Handle> ancestors(const std::wstring& path) {
    std::vector<Handle> held;
    for(size_t end=3;;) {
        auto part=path.substr(0,end);
        if(absent(part)) break;
        Handle h(CreateFileW(part.c_str(),FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE,
            nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT|FILE_FLAG_BACKUP_SEMANTICS,nullptr));
        if(h.get()==INVALID_HANDLE_VALUE) fail(osCode(),part);
        BY_HANDLE_FILE_INFORMATION info{};
        if(!GetFileInformationByHandle(h.get(),&info)) fail(3,part);
        if(info.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT) fail(2,part);
        held.push_back(std::move(h));
        if(end==path.size()) break;
        auto next=path.find(L'\\',end+1); end=next==path.npos?path.size():next;
    }
    return held;
}
Handle openOwned(const std::wstring& path,bool probeDelete) {
    // DELETE alone can succeed for an image mapped by LoadLibrary even though
    // its eventual deletion fails. Write access also checks image-section locks;
    // no bytes are written. A real mapped-DLL fixture guards this distinction.
    DWORD access=READ_CONTROL|FILE_READ_ATTRIBUTES;
    if(probeDelete) {
        access|=DELETE;
        if(!(GetFileAttributesW(path.c_str())&FILE_ATTRIBUTE_DIRECTORY)) access|=GENERIC_WRITE;
    }
    Handle h(CreateFileW(path.c_str(),access,
        FILE_SHARE_READ|FILE_SHARE_WRITE,nullptr,OPEN_EXISTING,
        FILE_FLAG_OPEN_REPARSE_POINT|FILE_FLAG_BACKUP_SEMANTICS,nullptr));
    if(h.get()==INVALID_HANDLE_VALUE) fail(osCode(),path);
    BY_HANDLE_FILE_INFORMATION info{};
    if(!GetFileInformationByHandle(h.get(),&info)) fail(3,path);
    if((info.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT) ||
       (!(info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY) && info.nNumberOfLinks!=1)) fail(2,path);
    PSID owner{}; PSECURITY_DESCRIPTOR descriptor{};
    auto status=GetSecurityInfo(h.get(),SE_FILE_OBJECT,OWNER_SECURITY_INFORMATION,&owner,nullptr,nullptr,nullptr,&descriptor);
    if(status!=ERROR_SUCCESS) fail(3,path);
    bool owned=owner && EqualSid(owner,sid.data());
    if(!owned && owner && !adminLocalRoot.empty() && IsWellKnownSid(owner,WinBuiltinAdministratorsSid)) {
        for(auto suffix:{L"\\Programs\\Liqvessa",L"\\Programs\\AurelisStudio",L"\\AurelisStudio"}) {
            const auto allowed=adminLocalRoot+suffix;
            if(same(path,allowed)||below(path,allowed)){owned=true;break;}
        }
    }
    LocalFree(descriptor);
    if(!owned) fail(2,path);
    return h;
}
struct Entry { std::wstring path,name; DWORD attributes; };
std::vector<Entry> list(const std::wstring& path) {
    WIN32_FIND_DATAW f{}; auto find=FindFirstFileW((path+L"\\*").c_str(),&f);
    if(find==INVALID_HANDLE_VALUE) { if(GetLastError()==ERROR_FILE_NOT_FOUND) return {}; fail(3,path); }
    std::vector<Entry> result; DWORD error;
    do {
        if(wcscmp(f.cFileName,L".") && wcscmp(f.cFileName,L"..")) {
            if(result.size()>=100000) { FindClose(find); fail(2,path); }
            result.push_back({path+L"\\"+f.cFileName,f.cFileName,f.dwFileAttributes});
        }
    } while(FindNextFileW(find,&f));
    error=GetLastError(); FindClose(find);
    if(error!=ERROR_NO_MORE_FILES) fail(3,path);
    return result;
}
void tree(const std::wstring& path,bool probe,unsigned depth,unsigned& count) {
    if(depth>32 || ++count>100000) fail(2,path);
    auto pinned=openOwned(path,probe);
    if(!(GetFileAttributesW(path.c_str())&FILE_ATTRIBUTE_DIRECTORY)) return;
    for(auto& e:list(path)) tree(e.path,probe,depth+1,count);
}
bool digits(const std::wstring& s) { return !s.empty() && s.find_first_not_of(L"0123456789")==s.npos; }
bool recovery(const std::wstring& name,bool pending) {
    std::wstring prefix=pending?L"recovery-pending-":L"recovery-";
    return name.starts_with(prefix) && name.ends_with(L".json") &&
        digits(name.substr(prefix.size(),name.size()-prefix.size()-5));
}
bool numberedLog(const std::wstring& name,const std::wstring& prefix,unsigned min,unsigned max) {
    if(!name.starts_with(prefix) || !name.ends_with(L".log")) return false;
    auto components=name.substr(prefix.size(),name.size()-prefix.size()-4);
    unsigned count=0;
    for(size_t start=0;;) {
        auto end=components.find(L'-',start); auto number=components.substr(start,end-start);
        // PIDs, TIDs and protocol numbers are unsigned 32-bit decimal values.
        if(!digits(number) || number.size()>10 || (number.size()==10 && number>L"4294967295")) return false;
        ++count;
        if(end==components.npos) break;
        start=end+1;
    }
    return count>=min && count<=max;
}
bool shellName(const std::wstring& name) {
    return numberedLog(name,L"tree-",1,1) || numberedLog(name,L"snapshot-",2,2);
}
bool dataName(const std::wstring& name) {
    for(auto p:{L"profile.json",L"active.json",L"previous-active.json",L"active-scoped-v1.json",L"previous-scoped-v1.json",L"agent.log",L"studio.log",L"startup-result.json",
                L"last-cli-result.json",L"local-capture-session.json",L"local-work.json",L"material-lab.json",
                L"material-lab.json.tmp",L"agent.log.previous"}) if(name==p) return true;
    if(recovery(name,false) || recovery(name,true)) return true;
    if(numberedLog(name,L"explorer-paint-",1,1) || numberedLog(name,L"explorer-tree-",1,1) ||
       numberedLog(name,L"paint-",2,3)) return true;
    // ProfileStore.AtomicWrite temporary: exact owned base + 32 hexadecimal GUID + .tmp.
    if(name.ends_with(L".tmp") && name.size()>37) {
        auto start=name.size()-36;
        if(name[start-1]==L'.' && name.substr(start,32).find_first_not_of(L"0123456789abcdefABCDEF")==name.npos)
            return dataName(name.substr(0,start-1));
    }
    return false;
}
bool historyName(const std::wstring& n) {
    // yyyyMMdd-HHmmss-fffffff.json, exactly as ProfileStore.SaveWithBackup writes it.
    return n.size()==28 && n[8]==L'-' && n[15]==L'-' && n.ends_with(L".json") &&
        digits(n.substr(0,8)) && digits(n.substr(9,6)) && digits(n.substr(16,7));
}
int data(const std::wstring& path,bool probe,bool clean) {
    auto chain=ancestors(path);
    if(absent(path)) return 0;
    auto root=openOwned(path,false);
    bool foreign=false; std::vector<Handle> files; std::vector<std::wstring> directories;
    std::vector<Handle> directoryHandles;
    for(auto& e:list(path)) {
        if(e.attributes&FILE_ATTRIBUTE_REPARSE_POINT) fail(2,e.path);
        if(probe && recovery(e.name,true)) fail(5,e.path);
        if(e.name==L"history" || e.name==L"shell") {
            if(!(e.attributes&FILE_ATTRIBUTE_DIRECTORY)) fail(2,e.path);
            directoryHandles.push_back(openOwned(e.path,false));
            bool childForeign=false;
            for(auto& h:list(e.path)) {
                if(h.attributes&FILE_ATTRIBUTE_REPARSE_POINT) fail(2,h.path);
                bool known=e.name==L"history"?historyName(h.name):shellName(h.name);
                if(known) {
                    if(h.attributes&FILE_ATTRIBUTE_DIRECTORY) fail(2,h.path);
                    files.push_back(openOwned(h.path,probe));
                } else childForeign=foreign=true;
            }
            if(!childForeign) directories.push_back(e.path);
        } else if(dataName(e.name)) {
            if(e.attributes&FILE_ATTRIBUTE_DIRECTORY) fail(2,e.path);
            files.push_back(openOwned(e.path,probe));
        } else foreign=true;
    }
    // All candidate files have been validated/opened before the first deletion.
    if(clean) {
        for(auto& f:files) { FILE_DISPOSITION_INFO d{TRUE}; if(!SetFileInformationByHandle(f.get(),FileDispositionInfo,&d,sizeof(d))) fail(osCode(),path); }
        files.clear(); directoryHandles.clear();
        for(auto& dir:directories) if(!RemoveDirectoryW(dir.c_str())) fail(osCode(),dir);
        root.reset(); chain.clear();
        if(!foreign && !RemoveDirectoryW(path.c_str())) fail(osCode(),path);
    }
    return foreign && clean?4:0;
}
template<class T> struct Com { T* p{}; ~Com(){if(p)p->Release();} T** out(){return &p;} T* operator->(){return p;} };
struct Bstr { BSTR p; explicit Bstr(const wchar_t* s):p(SysAllocString(s)){} ~Bstr(){SysFreeString(p);} };
void hr(HRESULT value) { if(FAILED(value)) fail(3,L"Task Scheduler"); }
int startup(const std::wstring& agent,const wchar_t* testTask,bool mustBeAbsent) {
    hr(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED));
    Com<ITaskService> service; hr(CoCreateInstance(CLSID_TaskScheduler,nullptr,CLSCTX_INPROC_SERVER,IID_ITaskService,reinterpret_cast<void**>(service.out())));
    VARIANT empty{}; hr(service->Connect(empty,empty,empty,empty));
    Com<ITaskFolder> folder; Bstr slash(L"\\"); hr(service->GetFolder(slash.p,folder.out()));
    LPWSTR text{}; if(!ConvertSidToStringSidW(sid.data(),&text)) fail(3,L"SID");
    std::wstring name=L"AurelisStudio-Agent-"+std::wstring(text); LocalFree(text);
    if(*testTask) { name=testTask; if(!name.starts_with(L"AurelisStudio-Test-")) fail(2,name); }
    Bstr taskName(name.c_str()); Com<IRegisteredTask> task;
    auto status=folder->GetTask(taskName.p,task.out());
    if(status==HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND)) return 0;
    hr(status);
    if(mustBeAbsent) fail(2,name);
    Com<ITaskDefinition> definition; hr(task->get_Definition(definition.out()));
    Com<IActionCollection> actions; hr(definition->get_Actions(actions.out()));
    LONG count{}; hr(actions->get_Count(&count)); if(count!=1) fail(2,name);
    Com<IAction> action; hr(actions->get_Item(1,action.out())); Com<IExecAction> exec;
    hr(action->QueryInterface(IID_IExecAction,reinterpret_cast<void**>(exec.out())));
    BSTR command{}; hr(exec->get_Path(&command));
    bool owned=command && same(command,agent); SysFreeString(command);
    if(!owned) fail(2,name);
    return 0;
}
}
int wmain(int argc,wchar_t** argv) {
    try {
        currentSid();
        if(argc==3 && !wcscmp(argv[1],L"--clean-data")) return data(full(argv[2]),true,true);
        if(argc==4 && (!wcscmp(argv[1],L"--startup-check") || !wcscmp(argv[1],L"--startup-absent")))
            return startup(full(argv[2]),argv[3],!wcscmp(argv[1],L"--startup-absent"));
        if(argc!=4 || (wcscmp(argv[1],L"--check") && wcscmp(argv[1],L"--validate"))) return 2;
        bool probe=!wcscmp(argv[1],L"--check"); auto install=full(argv[2]), appdata=full(argv[3]);
        if(same(install,appdata) || below(install,appdata) || below(appdata,install)) fail(2,appdata);
        auto chain=ancestors(install); auto root=openOwned(install,false); unsigned count=0;
        // Inspect only version-shaped child payloads; Inno's own log alone decides deletion.
        for(auto& e:list(install)) if(e.name.starts_with(L"app-")) tree(e.path,probe,0,count);
        return data(appdata,probe,false);
    } catch(const Failure& e) { std::wcerr<<L"Uninstall cleanup code "<<e.code<<L": "<<e.path<<L'\n'; return e.code; }
      catch(...) { return 3; }
}
