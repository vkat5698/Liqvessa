#include <windows.h>
#include "ShellProtocol.h"
#include "ExplorerProtocol.h"
#include <ocidl.h>
#include <roapi.h>
#include <winstring.h>
#include <xamlom.h>
#include <shlobj.h>
#include <atomic>
#include <algorithm>
#include <fstream>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>
#include "XamlGlass.h"
#include "RoundedVisualClip.h"

namespace {
ShellHost CurrentShellHost(){
    static const ShellHost host=[] {wchar_t path[32768]{};DWORD length=GetModuleFileNameW(nullptr,path,32768);if(!length||length>=32768)return ShellHost::Other;const wchar_t* name=wcsrchr(path,L'\\');return ShellHostFromImage(name?name+1:path);}();
    return host;
}
bool IsStartHost(){return CurrentShellHost()==ShellHost::Start;}
std::mutex logMutex;
void Log(const std::wstring& line) {
    std::lock_guard<std::mutex> guard(logMutex);
    wchar_t directory[32768]{};
    if (!GetEnvironmentVariableW(L"LOCALAPPDATA", directory, 32768)) return;
    std::wstring folder = std::wstring(directory) + L"\\AurelisStudio";
    CreateDirectoryW(folder.c_str(), nullptr);
    folder += L"\\shell";
    CreateDirectoryW(folder.c_str(), nullptr);
    auto path = folder + L"\\tree-" + std::to_wstring(GetCurrentProcessId()) + L".log";
    FILE* file = _wfopen(path.c_str(), L"a, ccs=UTF-8");
    if (file) { fwprintf(file, L"%ls\n", line.c_str()); fclose(file); }
}

#include "ShellRuntime.h"

class Bridge final : public IObjectWithSite, public IVisualTreeServiceCallback2 {
    std::atomic<ULONG> references{1};
    IUnknown* site{};
    IVisualTreeService2* tree{};
    IXamlDiagnostics* diagnostics{};
    std::atomic<unsigned> count{};
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (iid == IID_IUnknown || iid == IID_IObjectWithSite) *result = static_cast<IObjectWithSite*>(this);
        else if (iid == __uuidof(IVisualTreeServiceCallback) || iid == __uuidof(IVisualTreeServiceCallback2)) *result = static_cast<IVisualTreeServiceCallback2*>(this);
        if (!*result) return E_NOINTERFACE;
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++references; }
    ULONG STDMETHODCALLTYPE Release() override { ULONG remaining = --references; if (!remaining) delete this; return remaining; }
    ~Bridge() {
        if (tree) tree->Release();
        if (diagnostics) diagnostics->Release();
        if (site) site->Release();
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID iid, void** result) override { return site ? site->QueryInterface(iid, result) : E_FAIL; }
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value) override {
        if (!value) return S_OK;
        if (site) return E_UNEXPECTED;
        site = value; site->AddRef();
        HRESULT result = site->QueryInterface(__uuidof(IVisualTreeService2), reinterpret_cast<void**>(&tree));
        if (FAILED(result)) return result;
        result = site->QueryInterface(__uuidof(IXamlDiagnostics), reinterpret_cast<void**>(&diagnostics));
        if (FAILED(result)) return result;
        AddRef();
        std::thread([this] {
            HRESULT result = tree->AdviseVisualTreeChange(this);
            Log(L"ADVISE " + std::to_wstring(static_cast<uint32_t>(result)) + L" elements=" + std::to_wstring(count.load()));
            Release();
        }).detach();
        wchar_t image[32768]{};GetModuleFileNameW(nullptr,image,32768);
        Log(L"CONNECTED image="+std::wstring(image));
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation relation, VisualElement element, VisualMutationType mutation) override {
        try {
            thread_local ThreadState* state{};
            if (!state) state = new ThreadState(tree,diagnostics);
            if (mutation == Add) {
                state->elements[element.Handle]={relation.Parent,element.Type?element.Type:L"",element.Name?element.Name:L""};
                std::wstring name = element.Name ? element.Name : L"";
                std::wstring type = element.Type ? element.Type : L"";
                if(CurrentShellHost()==ShellHost::Taskbar && type==L"Windows.UI.Xaml.Controls.Border"){
                    auto parent=state->elements.find(relation.Parent);
                    if(parent!=state->elements.end() && parent->second.type==L"Windows.UI.Xaml.Controls.MenuFlyoutPresenter"){
                        state->flyouts.try_emplace(element.Handle);
                        state->UpdateFlyouts();
                    }
                }
                auto background=ShellClassifyBackground(CurrentShellHost(),type,name);
                if (background!=ShellBackground::None&&std::none_of(state->nodes.begin(),state->nodes.end(),[&](const Node& node){return node.handle==element.Handle;})) {
                    bool rectangle=background==ShellBackground::Fill||background==ShellBackground::Stroke;
                    state->nodes.push_back({element.Handle,background==ShellBackground::Overlay,background==ShellBackground::Stroke,background==ShellBackground::ControlBackground?L"ControlBackground":rectangle?L"Fill":L"Background"});
                    Log(L"TARGET " + name + L" " + std::to_wstring(element.Handle));
                    if (state->current.command == 1) state->ApplyNode(state->nodes.back());
                    state->Publish();
                }
            } else {
                if(element.Handle==state->clipRoot||element.Handle==state->clipSource){state->startClip.reset();state->clipRoot=state->clipSource=0;}
                state->flyouts.erase(element.Handle);
                state->elements.erase(element.Handle);
                std::erase_if(state->nodes,[&](const Node& node) { return node.handle == element.Handle; });
                std::erase_if(state->originals,[&](Original& original) {
                    if (original.target != element.Handle) return false;
                    if (original.held) original.held->Release();
                    if (original.applied) original.applied->Release();
                    if(original.rectangle)original.rectangle->Release();
                    original.object->Release(); return true;
                });
                state->Publish();
            }
        } catch (...) { }
        if (mutation == Add) {
            SysFreeString(element.Name); SysFreeString(element.Type);
            SysFreeString(element.SrcInfo.FileName); SysFreeString(element.SrcInfo.Hash);
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) override { return S_OK; }
};

class Factory final : public IClassFactory {
    std::atomic<ULONG> references{1};
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (iid != IID_IUnknown && iid != IID_IClassFactory) return E_NOINTERFACE;
        *result = static_cast<IClassFactory*>(this); AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++references; }
    ULONG STDMETHODCALLTYPE Release() override { ULONG remaining = --references; if (!remaining) delete this; return remaining; }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** result) override {
        if (outer) return CLASS_E_NOAGGREGATION;
        auto bridge = new Bridge();
        HRESULT status = bridge->QueryInterface(iid, result);
        bridge->Release(); return status;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) override { return S_OK; }
};
}

extern "C" __declspec(dllexport) HRESULT WINAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result) {
    if (clsid != shellClsid) return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = new Factory();
    HRESULT status = factory->QueryInterface(iid, result);
    factory->Release(); return status;
}
extern "C" __declspec(dllexport) HRESULT WINAPI DllCanUnloadNow() { return S_FALSE; }
