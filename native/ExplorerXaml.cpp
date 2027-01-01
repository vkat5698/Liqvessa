#include "ExplorerProtocol.h"
#include "ExplorerTargets.h"
#include <ocidl.h>
#include <roapi.h>
#include <winstring.h>
#include <xamlom.h>
#include <atomic>
#include <mutex>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>
#include <cstdio>
#include "XamlGlass.h"

namespace {
const CLSID tapClass = {0x1fb1780d,0x2445,0x4bb2,{0xb1,0x58,0x7b,0xe1,0x73,0x8e,0x70,0xc6}};
const IID borderIid={0x1ca13b47,0xff5c,0x5abc,{0xa4,0x11,0xa1,0x77,0xdf,0x94,0x82,0xa9}};
const IID panelIid = {0x27a1b418,0x56f3,0x525e,{0xb8,0x83,0xce,0xfe,0xd9,0x05,0xee,0xd3}};
const IID controlIid = {0x857d6e8a,0xd45a,0x5c69,{0xa9,0x9c,0xbf,0x6a,0x5c,0x54,0xfb,0x38}};
const IID readerIid = {0x82a4cd9e,0x435e,0x5aeb,{0x8c,0x4f,0x30,0x0c,0xec,0xe4,0x5c,0xae}};
const IID brushIid = {0x2de3cb83,0x1329,0x5679,{0x88,0xf8,0xc8,0x22,0xbc,0x54,0x42,0xcb}};
struct Reader : IInspectable { virtual HRESULT STDMETHODCALLTYPE Load(HSTRING,IInspectable**) = 0; };
ExplorerShared* shared{};
UINT refreshMessage{};
std::atomic<bool> started{};

bool Active() { return shared && shared->version == explorerProtocolVersion && shared->enabled == 1 && GetTickCount64() - static_cast<ULONGLONG>(shared->heartbeat) < 10000; }
bool Identity(IInspectable* first,IInspectable* second) {
    IUnknown* firstIdentity{}; IUnknown* secondIdentity{};
    if (first) first->QueryInterface(IID_IUnknown,reinterpret_cast<void**>(&firstIdentity));
    if (second) second->QueryInterface(IID_IUnknown,reinterpret_cast<void**>(&secondIdentity));
    bool same = firstIdentity == secondIdentity;
    if (firstIdentity) firstIdentity->Release(); if (secondIdentity) secondIdentity->Release(); return same;
}
HRESULT GetBackground(IInspectable* target,int kind,IInspectable** value) {
    auto table = *reinterpret_cast<void***>(target);
    using Getter = HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);
    return reinterpret_cast<Getter>(table[kind==2 ? 10 : kind==1 ? 40 : 7])(target,value);
}
HRESULT PutBackground(IInspectable* target,int kind,IInspectable* value) {
    auto table = *reinterpret_cast<void***>(target);
    using Setter = HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*);
    return reinterpret_cast<Setter>(table[kind==2 ? 11 : kind==1 ? 41 : 8])(target,value);
}
HRESULT UpdateOwnedBackground(IInspectable* target,int kind,IInspectable* assigned,IInspectable*& original,bool restore,Microsoft::WRL::ComPtr<IInspectable>* visible=nullptr,bool useAssigned=true) {
    IInspectable* actual{};
    HRESULT result=GetBackground(target,kind,&actual);
    if(FAILED(result)){if(actual)actual->Release();return result;}
    auto observed=actual;
    bool replaced=!Identity(actual,visible?visible->Get():assigned)&&!Identity(actual,assigned);
    if(replaced){
        // Adopt the getter's reference, including a native null background.
        // Keep this latest value even if reapplying our brush fails.
        if(original)original->Release();original=actual;actual=nullptr;
    }
    auto wanted=restore||!useAssigned?original:assigned;
    HRESULT written=restore||!Identity(observed,wanted)?PutBackground(target,kind,wanted):S_OK;
    if(SUCCEEDED(written)&&visible)*visible=wanted;
    if(actual)actual->Release();
    return written;
}
struct Original { IInspectable* target; IInspectable* original; IInspectable* assigned; int kind;std::shared_ptr<LiqvessaOptics::XamlGlass> optical; };
#include "ExplorerMenu.h"
struct State;
std::mutex receiversMutex;
std::vector<HWND> receivers;
LRESULT CALLBACK Receiver(HWND,UINT,WPARAM,LPARAM);

struct State : ExplorerTargets {
    IXamlDiagnostics* diagnostics;
    MenuState menus;
    std::unordered_map<InstanceHandle,Original> originals;
    HWND window{};
    bool refreshPosted{};
    void Schedule() { if(!refreshPosted&&window){refreshPosted=true;PostMessageW(window,refreshMessage,0,0);} }
    LONG publishedTargets{},publishedChanged{},appliedOpacity{-1},appliedColor{-1},publishedNodes{},appliedMode{-1},appliedSystemBlur{-1},appliedRefraction{-1},appliedBlur{-1},publishedOptical{},publishedReady{};
    State(IXamlDiagnostics* value) : diagnostics(value),menus(*this,value) {
        diagnostics->AddRef();
        HMODULE module{}; GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&Receiver),&module);
        WNDCLASSW registration{};registration.lpfnWndProc=Receiver;registration.hInstance=module;registration.lpszClassName=explorerXamlClass;
        RegisterClassW(&registration);
        window=CreateWindowExW(WS_EX_TOOLWINDOW,explorerXamlClass,L"Liqvessa Explorer material receiver",WS_POPUP,0,0,0,0,nullptr,nullptr,module,this);
        if(window)SetTimer(window,2,33,nullptr);
        if (window) {
            std::lock_guard<std::mutex> guard(receiversMutex); receivers.push_back(window);
            if (shared) { LONG index=InterlockedIncrement(&shared->xamlCount)-1; if(index<16)InterlockedExchange64(reinterpret_cast<volatile LONG64*>(&shared->xamlReceivers[index]),reinterpret_cast<LONG64>(window)); }
        }
    }
    IInspectable* Transparent(bool tinted) {
        HSTRING runtime{},markup{};
        const std::wstring className=L"Microsoft.UI.Xaml.Markup.XamlReader";
        wchar_t color[16]{};swprintf(color,16,L"#%08X",tinted&&!shared->systemBlur&&!shared->materialMode ? (static_cast<unsigned>(shared->opacity)*255/100<<24)|(shared->color&0xFFFFFF) : 0u);
        const std::wstring xaml=std::wstring(L"<SolidColorBrush xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Color=\"")+color+L"\"/>";
        WindowsCreateString(className.c_str(),static_cast<UINT32>(className.size()),&runtime);
        WindowsCreateString(xaml.c_str(),static_cast<UINT32>(xaml.size()),&markup);
        Reader* reader{}; IInspectable* brush{};
        HRESULT result=RoGetActivationFactory(runtime,readerIid,reinterpret_cast<void**>(&reader));
        if(SUCCEEDED(result)){IInspectable* instance{};result=reader->Load(markup,&instance);reader->Release();if(SUCCEEDED(result)){result=instance->QueryInterface(brushIid,reinterpret_cast<void**>(&brush));instance->Release();}}
        WindowsDeleteString(runtime);WindowsDeleteString(markup);
        if(FAILED(result)&&shared)shared->xamlError=static_cast<LONG>(result);
        return brush;
    }
    void Apply(InstanceHandle handle) {
        if(!Target(handle))return;
        auto existing=originals.find(handle);
        if(existing!=originals.end()){
            auto& entry=existing->second;
            HRESULT status=UpdateOwnedBackground(entry.target,entry.kind,entry.assigned,entry.original,false);
            if(FAILED(status)&&shared)shared->xamlError=static_cast<LONG>(status);return;
        }
        int kind=nodes.at(handle).type==L"Microsoft.UI.Xaml.Controls.Grid"?0:nodes.at(handle).type==L"Microsoft.UI.Xaml.Controls.Border"?2:1;
        IInspectable* object{}; IInspectable* typed{};
        HRESULT result=diagnostics->GetIInspectableFromHandle(handle,&object);
        if(SUCCEEDED(result)){result=object->QueryInterface(kind==2?borderIid:kind==1?controlIid:panelIid,reinterpret_cast<void**>(&typed));object->Release();}
        if(FAILED(result)){if(shared)shared->xamlError=static_cast<LONG>(result);return;}
        IInspectable* original{};result=GetBackground(typed,kind,&original);
        if(FAILED(result)){typed->Release();if(shared)shared->xamlError=static_cast<LONG>(result);return;}
        std::shared_ptr<LiqvessaOptics::XamlGlass> optical;
        IInspectable* brush{};
        // The single native underlay owns the optical material; XAML wrappers stay clear.
        brush=Transparent(TintTarget(handle));
        if(!brush){if(original)original->Release();typed->Release();return;}
        result=PutBackground(typed,kind,brush);
        if(SUCCEEDED(result))originals.emplace(handle,Original{typed,original,brush,kind,optical});
        else{if(original)original->Release();brush->Release();typed->Release();if(shared)shared->xamlError=static_cast<LONG>(result);}
    }
    void Remove(InstanceHandle handle,bool restore) {
        auto found=originals.find(handle);if(found==originals.end())return;
        auto& entry=found->second;
        if(restore && FAILED(UpdateOwnedBackground(entry.target,entry.kind,entry.assigned,entry.original,true)))return;
        if(entry.original)entry.original->Release();entry.assigned->Release();entry.target->Release();originals.erase(found);
    }
    void Publish() {
        if(!shared)return;
        LONG targets{},changed{},optical{},ready{};
        for(const auto& entry:nodes)if(Target(entry.first))++targets;
        for(auto& entry:originals){IInspectable* actual{};if(SUCCEEDED(GetBackground(entry.second.target,entry.second.kind,&actual))&&Identity(actual,entry.second.assigned))++changed;if(actual)actual->Release();}
        for(const auto& [h,o]:originals)if(o.optical){++optical;if(o.optical->status==0)++ready;}
        InterlockedExchangeAdd(&shared->xamlOptical,optical-publishedOptical);InterlockedExchangeAdd(&shared->xamlOpticalReady,ready-publishedReady);publishedOptical=optical;publishedReady=ready;
        InterlockedExchangeAdd(&shared->xamlTargets,targets-publishedTargets);
        InterlockedExchangeAdd(&shared->xamlChanged,changed-publishedChanged);
        InterlockedExchangeAdd(&shared->xamlNodes,static_cast<LONG>(nodes.size())-publishedNodes);publishedNodes=static_cast<LONG>(nodes.size());
        publishedTargets=targets;publishedChanged=changed;
    }
    void Refresh() {
        LARGE_INTEGER started{},frequency{};QueryPerformanceCounter(&started);QueryPerformanceFrequency(&frequency);
        refreshPosted=false; UpdateAncestors();
        menus.Refresh();
        std::vector<InstanceHandle> stale;for(const auto& entry:originals)if(!Target(entry.first))stale.push_back(entry.first);for(auto handle:stale)Remove(handle,true);
        if(Active()){
            if(appliedOpacity!=shared->opacity||appliedColor!=shared->color||appliedMode!=shared->materialMode||appliedSystemBlur!=shared->systemBlur){
                std::vector<InstanceHandle> handles;for(const auto& entry:originals)handles.push_back(entry.first);for(auto handle:handles)Remove(handle,true);
                appliedOpacity=shared->opacity;appliedColor=shared->color;appliedMode=shared->materialMode;appliedSystemBlur=shared->systemBlur;
            }
            for(const auto& entry:nodes)Apply(entry.first);
        }
        else{std::vector<InstanceHandle> handles;for(const auto& entry:originals)handles.push_back(entry.first);for(auto handle:handles)Remove(handle,true);}
        Publish();
        LARGE_INTEGER ended{};QueryPerformanceCounter(&ended);
        LONG micros=static_cast<LONG>((ended.QuadPart-started.QuadPart)*1000000/frequency.QuadPart);
        if(shared){InterlockedExchange(&shared->xamlMicros,micros);LONG previous=shared->xamlMaxMicros;while(previous<micros){auto observed=InterlockedCompareExchange(&shared->xamlMaxMicros,micros,previous);if(observed==previous)break;previous=observed;}}
    }
    void LiveFrame(){
        if(Active()&&shared->materialMode)for(auto& [handle,entry]:originals)if(entry.optical){LiqvessaGlassOptions options;options.regular=shared->materialMode==2;options.refraction=float(shared->materialRefraction);options.blur=float(shared->materialBlur);options.radius=0;options.tint=shared->opacity/100.f;options.color=shared->color;int result=entry.optical->Update(options);if(result<0)shared->xamlError=E_FAIL;}
        menus.LiveFrame();
        Publish();
    }
};
LRESULT CALLBACK Receiver(HWND window,UINT message,WPARAM word,LPARAM parameter) {
    auto state=reinterpret_cast<State*>(GetWindowLongPtrW(window,GWLP_USERDATA));
    if(message==WM_NCCREATE){auto create=reinterpret_cast<CREATESTRUCTW*>(parameter);SetWindowLongPtrW(window,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(create->lpCreateParams));}
    if(state&&message==WM_TIMER){try{state->LiveFrame();}catch(...){if(shared)shared->xamlError=E_FAIL;}return 0;}
    if(state&&message==refreshMessage){try{
        if(word==1){
            wchar_t folder[32768]{};GetEnvironmentVariableW(L"LOCALAPPDATA",folder,32768);
            auto path=std::wstring(folder)+L"\\AurelisStudio\\explorer-tree-"+std::to_wstring(GetCurrentThreadId())+L".log";
            FILE* file=_wfopen(path.c_str(),L"w, ccs=UTF-8");
            if(file){for(const auto& entry:state->nodes)fwprintf(file,L"%llu parent=%llu %ls name=%ls target=%d\n",entry.first,entry.second.parent,entry.second.type.c_str(),entry.second.name.c_str(),state->Target(entry.first));fclose(file);}
        }
        state->Refresh();}catch(...){if(shared)shared->xamlError=E_FAIL;}return 0;}
    return DefWindowProcW(window,message,word,parameter);
}
class Tap final : public IObjectWithSite,public IVisualTreeServiceCallback2 {
    std::atomic<ULONG> references{1}; IVisualTreeService2* tree{};IXamlDiagnostics* diagnostics{};
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** result) override {
        if(!result)return E_POINTER;*result=nullptr;
        if(iid==IID_IUnknown||iid==IID_IObjectWithSite)*result=static_cast<IObjectWithSite*>(this);
        else if(iid==__uuidof(IVisualTreeServiceCallback)||iid==__uuidof(IVisualTreeServiceCallback2))*result=static_cast<IVisualTreeServiceCallback2*>(this);
        if(!*result)return E_NOINTERFACE;AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return ++references;}
    ULONG STDMETHODCALLTYPE Release() override{ULONG remaining=--references;if(!remaining)delete this;return remaining;}
    ~Tap(){if(tree)tree->Release();if(diagnostics)diagnostics->Release();}
    HRESULT STDMETHODCALLTYPE GetSite(REFIID iid,void** result) override{return diagnostics?diagnostics->QueryInterface(iid,result):E_FAIL;}
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* site) override {
        if(!site)return S_OK;if(tree)return E_UNEXPECTED;
        HRESULT result=site->QueryInterface(__uuidof(IVisualTreeService2),reinterpret_cast<void**>(&tree));
        if(SUCCEEDED(result))result=site->QueryInterface(__uuidof(IXamlDiagnostics),reinterpret_cast<void**>(&diagnostics));
        if(FAILED(result))return result;
        AddRef();auto worker=CreateThread(nullptr,0,[](LPVOID parameter)->DWORD{auto self=static_cast<Tap*>(parameter);CoInitializeEx(nullptr,COINIT_MULTITHREADED);HRESULT result=self->tree->AdviseVisualTreeChange(self);if(FAILED(result)&&shared)shared->xamlError=static_cast<LONG>(result);self->Release();CoUninitialize();return 0;},this,0,nullptr);
        if(worker)CloseHandle(worker);else{Release();return E_FAIL;}return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation relation,VisualElement element,VisualMutationType mutation) override {
        try{thread_local State* state{};if(!state)state=new State(diagnostics);
            if(mutation==Add){
                state->nodes[element.Handle]={relation.Parent,element.Type?element.Type:L"",element.Name?element.Name:L""};
                if(state->nodes[element.Handle].name==L"HomeViewControlRoot")state->homeRoots.insert(element.Handle);
            }
            else{state->menus.Remove(element.Handle,true);state->Remove(element.Handle,true);state->homeRoots.erase(element.Handle);state->homeAncestors.erase(element.Handle);state->nodes.erase(element.Handle);}
            state->Schedule();
        }catch(...){if(shared)shared->xamlError=E_FAIL;}
        if(mutation==Add){SysFreeString(element.Name);SysFreeString(element.Type);SysFreeString(element.SrcInfo.FileName);SysFreeString(element.SrcInfo.Hash);}return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle,VisualElementState,LPCWSTR) override{return S_OK;}
};
class Factory final : public IClassFactory {
    std::atomic<ULONG> references{1};
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** result) override{if(!result)return E_POINTER;*result=nullptr;if(iid!=IID_IUnknown&&iid!=IID_IClassFactory)return E_NOINTERFACE;*result=static_cast<IClassFactory*>(this);AddRef();return S_OK;}
    ULONG STDMETHODCALLTYPE AddRef() override{return ++references;}
    ULONG STDMETHODCALLTYPE Release() override{ULONG remaining=--references;if(!remaining)delete this;return remaining;}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer,REFIID iid,void** result) override{if(outer)return CLASS_E_NOAGGREGATION;auto tap=new Tap();HRESULT status=tap->QueryInterface(iid,result);tap->Release();return status;}
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) override{return S_OK;}
};
DWORD WINAPI Initialize(LPVOID) {
    CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    auto mapping=OpenFileMappingW(FILE_MAP_ALL_ACCESS,FALSE,(explorerMappingPrefix+std::to_wstring(GetCurrentProcessId())).c_str());
    if(mapping)shared=static_cast<ExplorerShared*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,sizeof(ExplorerShared)));
    if(!shared){CoUninitialize();return 1;}
    refreshMessage=RegisterWindowMessageW(explorerXamlRefresh);
    using InitializeDiagnostics=HRESULT(WINAPI*)(PCWSTR,DWORD,PCWSTR,PCWSTR,CLSID,PCWSTR);
    auto runtime=GetModuleHandleW(L"Microsoft.Internal.FrameworkUdk.dll");
    auto initialize=runtime?reinterpret_cast<InitializeDiagnostics>(GetProcAddress(runtime,"InitializeXamlDiagnosticsEx")):nullptr;
    if(!initialize){shared->xamlError=ERROR_NOT_SUPPORTED;started=false;CoUninitialize();return 2;}
    HMODULE own{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&Initialize),&own);
    wchar_t path[32768]{};GetModuleFileNameW(own,path,32768);
    HRESULT result=HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
    for(int index=1;index<=16 && result==HRESULT_FROM_WIN32(ERROR_NOT_FOUND);++index)result=initialize((L"WinUIVisualDiagConnection"+std::to_wstring(index)).c_str(),GetCurrentProcessId(),L"",path,tapClass,nullptr);
    if(FAILED(result)){shared->xamlError=static_cast<LONG>(result);started=false;CoUninitialize();return 3;}
    shared->xamlError=0;
    for(;;){Sleep(1000);std::vector<HWND> pending;{std::lock_guard<std::mutex> guard(receiversMutex);pending=receivers;}for(HWND window:pending){DWORD_PTR ignored{};SendMessageTimeoutW(window,refreshMessage,0,0,SMTO_ABORTIFHUNG,1500,&ignored);}}
}
}
extern "C" __declspec(dllexport) void WINAPI LiqvessaInitializeExplorerXaml() {
    if(started.exchange(true))return;HMODULE pinned{};
    if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(&Initialize),&pinned))return;
    auto worker=CreateThread(nullptr,0,Initialize,nullptr,0,nullptr);if(worker)CloseHandle(worker);
}
extern "C" __declspec(dllexport) HRESULT WINAPI DllGetClassObject(REFCLSID clsid,REFIID iid,void** result) {
    if(clsid!=tapClass)return CLASS_E_CLASSNOTAVAILABLE;auto factory=new Factory();HRESULT status=factory->QueryInterface(iid,result);factory->Release();return status;
}
extern "C" __declspec(dllexport) HRESULT WINAPI DllCanUnloadNow(){return S_FALSE;}
