#pragma once
#include "MenuForegroundPolicy.h"
// ABI slots verified against the installed Microsoft.UI.Xaml.winmd.
struct MenuCorner { double tl,tr,br,bl; };
const IID menuGridIid={0xc4496219,0x9014,0x58a1,{0xb4,0xad,0xc5,0x04,0x49,0x13,0xa5,0xbb}};
const IID menuBackdropIid={0x6aca769f,0x1119,0x5355,{0xaf,0x7f,0xbc,0xd5,0xaa,0x75,0x12,0x29}};
bool MenuActive(){return shared&&shared->version==explorerProtocolVersion&&shared->menuEnabled==1&&GetTickCount64()-static_cast<ULONGLONG>(shared->heartbeat)<10000;}
struct MenuOriginal {
    IInspectable *background{},*held{},*assigned{},*corner{},*backdrop{},*heldBackdrop{};
    MenuCorner heldCorner{};int kind{},cornerSlot{};bool cornerKnown{};
    std::shared_ptr<LiqvessaOptics::XamlGlass> optical;
    Microsoft::WRL::ComPtr<IInspectable> visible{};
    bool panel{},backdropCleared{}; ULONGLONG nextForegroundCheck{}; bool whiteForeground{};
};
struct MenuState {
    ExplorerTargets& tree;IXamlDiagnostics* diagnostics;
    std::unordered_map<uint64_t,MenuOriginal> originals;
    std::unordered_set<uint64_t> ancestors;
    LONG color{-1},opacity{-1},radius{-1},mode{-1},published{};
    LONG publishedOptical{},publishedReady{},publishedFallback{};
    MenuState(ExplorerTargets& t,IXamlDiagnostics* d):tree(t),diagnostics(d){}
    void Publish(){
        LONG changed{},optical{},ready{},fallback{};
        for(auto& [h,o]:originals){
            IInspectable* actual{};HRESULT hr=GetBackground(o.background,o.kind,&actual);
            bool matches=SUCCEEDED(hr)&&Identity(actual,o.visible.Get());
            bool applied=matches&&Identity(actual,o.assigned);
            if(applied)++changed;
            if(o.optical){++optical;if(applied&&o.optical->status==0)++ready;else if(matches)++fallback;}
            if(actual)actual->Release();if(FAILED(hr))shared->menuError=hr;
        }
        InterlockedExchangeAdd(&shared->menuChanged,changed-published);published=changed;
        InterlockedExchangeAdd(&shared->menuOptical,optical-publishedOptical);publishedOptical=optical;
        InterlockedExchangeAdd(&shared->menuOpticalReady,ready-publishedReady);publishedReady=ready;
        InterlockedExchangeAdd(&shared->menuOpticalFallback,fallback-publishedFallback);publishedFallback=fallback;
    }
    bool AppearanceReady()const{
        if(!shared->materialMode)return true;
        bool ready=false;
        for(const auto& [h,o]:originals)if(o.optical){
            if(!o.optical->visibilityKnown)return false;
            if(o.optical->visible){if(o.optical->status!=0)return false;ready=true;}
        }
        return ready;
    }
    void SyncAppearance(){
        // Transparent wrapper brushes and native SystemBackdrop must switch
        // with the image as one group. An empty image must never expose an
        // ancestor whose backdrop we already disabled.
        bool ready=AppearanceReady();
        bool installed=true,hasPanel=false;
        for(auto& [h,o]:originals){
            // WinUI reuses flyouts and can reset the corner during reopen.
            if(o.cornerKnown && ready){
                MenuCorner actual{};double r=shared->menuRadius;
                HRESULT read=Corner(o.corner,o.cornerSlot,actual,false);
                if(SUCCEEDED(read)&&(actual.tl!=r||actual.tr!=r||actual.br!=r||actual.bl!=r)){
                    o.heldCorner=actual;
                    MenuCorner next{r,r,r,r};
                    read=Corner(o.corner,o.cornerSlot,next,true);
                }
                if(FAILED(read))shared->menuError=read;
            }
            hasPanel|=o.panel;
            bool useImage=ready&&(!o.optical||(o.optical->visibilityKnown&&o.optical->visible&&o.optical->status==0));
            HRESULT hr=UpdateOwnedBackground(o.background,o.kind,o.assigned,o.held,false,std::addressof(o.visible),useImage);
            if(FAILED(hr)){shared->menuError=hr;installed=false;}
        }
        // Clearing SystemBackdrop is the commit phase. If any background
        // write failed, roll back to native brushes before restoring backdrops.
        if(!installed)for(auto& [h,o]:originals){
            HRESULT hr=UpdateOwnedBackground(o.background,o.kind,o.assigned,o.held,false,std::addressof(o.visible),false);
            if(FAILED(hr))shared->menuError=hr;
        }
        for(auto& [h,o]:originals){
            // A system acrylic behind the tint prevents full transparency.
            // Keep it until a real panel is installed, including in live mode.
            HRESULT hr=SyncBackdrop(o,hasPanel&&ready&&installed);if(FAILED(hr))shared->menuError=hr;
        }
    }
    void Classify(){
        ancestors.clear();
        for(const auto& [handle,node]:tree.nodes)if(node.type==L"Microsoft.UI.Xaml.Controls.Primitives.CommandBarFlyoutCommandBar"){
            auto parent=node.parent;for(int depth=0;depth<9;++depth){auto found=tree.nodes.find(parent);if(found==tree.nodes.end())break;ancestors.insert(parent);parent=found->second.parent;}
        }
    }
    bool Target(uint64_t h)const{
        auto f=tree.nodes.find(h);if(f==tree.nodes.end())return false;const auto& n=f->second;
        if(n.type==L"Microsoft.UI.Xaml.Controls.Primitives.CommandBarFlyoutCommandBar")return true;
        if(n.type==L"Microsoft.UI.Xaml.Controls.Grid"&&(n.name==L"PrimaryItemsSystemBackdropRoot"||n.name==L"OverflowPopupSystemBackdropRoot"||n.name==L"OuterOverflowContentRootV2"))return true;
        return ancestors.contains(h)&&(n.type==L"Microsoft.UI.Xaml.Controls.Border"||n.type==L"Microsoft.UI.Xaml.Controls.Grid"||n.type==L"Microsoft.UI.Xaml.Controls.FlyoutPresenter");
    }
    static HRESULT Corner(IInspectable* object,int slot,MenuCorner& value,bool put){auto table=*reinterpret_cast<void***>(object);if(put){using F=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,MenuCorner);return reinterpret_cast<F>(table[slot+1])(object,value);}using F=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,MenuCorner*);return reinterpret_cast<F>(table[slot])(object,&value);}
    static HRESULT Backdrop(IInspectable* object,IInspectable*& value,bool put){auto table=*reinterpret_cast<void***>(object);if(put){using F=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*);return reinterpret_cast<F>(table[7])(object,value);}using F=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);return reinterpret_cast<F>(table[6])(object,&value);}
    static HRESULT SyncBackdrop(MenuOriginal& o,bool clear){
        if(!o.backdrop)return S_OK;
        IInspectable* actual{};HRESULT hr=Backdrop(o.backdrop,actual,false);auto observed=actual;
        if(SUCCEEDED(hr)&&!Identity(actual,o.backdropCleared?nullptr:o.heldBackdrop)){
            if(o.heldBackdrop)o.heldBackdrop->Release();o.heldBackdrop=actual;actual=nullptr;
        }
        IInspectable* wanted=clear?nullptr:o.heldBackdrop;
        if(SUCCEEDED(hr)&&!Identity(observed,wanted))hr=Backdrop(o.backdrop,wanted,true);
        if(SUCCEEDED(hr))o.backdropCleared=clear;
        if(actual)actual->Release();return hr;
    }
    IInspectable* Brush(bool tinted){
        wchar_t colorText[16]{};swprintf(colorText,16,L"#%08X",tinted?(static_cast<unsigned>(shared->menuOpacity)*255/100<<24)|(shared->menuColor&0xFFFFFF):0u);
        const std::wstring runtime=L"Microsoft.UI.Xaml.Markup.XamlReader",markup=std::wstring(L"<SolidColorBrush xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Color=\"")+colorText+L"\"/>";
        HSTRING r{},m{};WindowsCreateString(runtime.c_str(),static_cast<UINT32>(runtime.size()),&r);WindowsCreateString(markup.c_str(),static_cast<UINT32>(markup.size()),&m);
        Reader* reader{};IInspectable* brush{};HRESULT result=RoGetActivationFactory(r,readerIid,reinterpret_cast<void**>(&reader));
        if(SUCCEEDED(result)){IInspectable* instance{};result=reader->Load(m,&instance);reader->Release();if(SUCCEEDED(result)){result=instance->QueryInterface(brushIid,reinterpret_cast<void**>(&brush));instance->Release();}}
        WindowsDeleteString(r);WindowsDeleteString(m);if(FAILED(result))shared->menuError=result;return brush;
    }
    void Remove(uint64_t h,bool restore){
        auto f=originals.find(h);if(f==originals.end())return;auto& o=f->second;
        if(restore){if(FAILED(UpdateOwnedBackground(o.background,o.kind,o.assigned,o.held,true,std::addressof(o.visible))))return;if(o.cornerKnown&&FAILED(Corner(o.corner,o.cornerSlot,o.heldCorner,true)))return;if(FAILED(SyncBackdrop(o,false)))return;}
        if(o.held)o.held->Release();if(o.assigned)o.assigned->Release();if(o.corner)o.corner->Release();if(o.heldBackdrop)o.heldBackdrop->Release();if(o.backdrop)o.backdrop->Release();if(o.background)o.background->Release();originals.erase(f);
    }
    void Apply(uint64_t h){
        auto existing=originals.find(h);if(existing!=originals.end()){
            return; // Refresh commits the whole group after all targets are ready.
        }
        const auto& n=tree.nodes.at(h);MenuOriginal o{};IInspectable* source{};
        HRESULT hr=diagnostics->GetIInspectableFromHandle(h,&source);if(FAILED(hr)){shared->menuError=hr;return;}
        o.kind=n.type==L"Microsoft.UI.Xaml.Controls.Grid"?0:n.type==L"Microsoft.UI.Xaml.Controls.Border"?2:1;
        hr=source->QueryInterface(o.kind==0?panelIid:o.kind==2?borderIid:controlIid,reinterpret_cast<void**>(&o.background));
        if(SUCCEEDED(hr))hr=GetBackground(o.background,o.kind,&o.held);
        if(SUCCEEDED(hr)){
            o.cornerSlot=o.kind==0?14:o.kind==2?12:52;
            hr=source->QueryInterface(o.kind==0?menuGridIid:o.kind==2?borderIid:controlIid,reinterpret_cast<void**>(&o.corner));
            if(SUCCEEDED(hr))hr=Corner(o.corner,o.cornerSlot,o.heldCorner,false);o.cornerKnown=SUCCEEDED(hr);
        }
        if(SUCCEEDED(hr)&&n.type==L"Microsoft.UI.Xaml.Controls.Primitives.CommandBarFlyoutCommandBar"){
            hr=source->QueryInterface(menuBackdropIid,reinterpret_cast<void**>(&o.backdrop));if(SUCCEEDED(hr))hr=Backdrop(o.backdrop,o.heldBackdrop,false);
        }
        source->Release();
        if(SUCCEEDED(hr)){bool tinted=n.name==L"PrimaryItemsSystemBackdropRoot"||n.name==L"OverflowPopupSystemBackdropRoot";
            o.panel=tinted;
            if(tinted&&shared->materialMode){o.optical=std::make_shared<LiqvessaOptics::XamlGlass>(o.background,true,nullptr);o.assigned=o.optical->Brush();if(o.assigned)o.assigned->AddRef();}
            else o.assigned=Brush(tinted);if(!o.assigned)hr=E_FAIL;}
        if(SUCCEEDED(hr)){o.visible=o.held;originals.emplace(h,o);auto& saved=originals.at(h);MenuCorner c{double(shared->menuRadius),double(shared->menuRadius),double(shared->menuRadius),double(shared->menuRadius)};if(saved.cornerKnown)hr=Corner(saved.corner,saved.cornerSlot,c,true);if(FAILED(hr)){shared->menuError=hr;Remove(h,true);}return;}
        shared->menuError=hr;
        if(o.held)o.held->Release();if(o.assigned)o.assigned->Release();if(o.corner)o.corner->Release();if(o.backdrop)o.backdrop->Release();if(o.heldBackdrop)o.heldBackdrop->Release();if(o.background)o.background->Release();
    }
    void Refresh(){
        for(auto& entry:originals)entry.second.nextForegroundCheck=0;
        Classify();bool active=MenuActive();bool changed=color!=shared->menuColor||opacity!=shared->menuOpacity||radius!=shared->menuRadius||mode!=shared->materialMode;
        std::vector<uint64_t> stale;for(const auto& [h,o]:originals)if(!active||changed||!Target(h))stale.push_back(h);for(auto h:stale)Remove(h,true);
        color=shared->menuColor;opacity=shared->menuOpacity;radius=shared->menuRadius;mode=shared->materialMode;
        if(active){std::vector<uint64_t> pending;for(const auto& [h,n]:tree.nodes)if(Target(h))pending.push_back(h);for(auto h:pending)if(tree.nodes.contains(h))Apply(h);SyncAppearance();}
        Publish();
    }
    // WinUI 1.8 app SDK metadata: public ISolidColorBrush has Color as its
    // first property. IBrush::Opacity is already part of our stock runtime.
    struct BrushOpacity : IInspectable { virtual HRESULT STDMETHODCALLTYPE GetOpacity(double*)=0; };
    struct ColorValue { unsigned char A,R,G,B; };
    struct SolidColor : IInspectable { virtual HRESULT STDMETHODCALLTYPE GetColor(ColorValue*)=0; };
    static bool IsWhiteLabel(IVisualTreeService2& properties,IXamlDiagnostics& diagnostics,InstanceHandle label,bool& knownDark){
        const IID solidColorIid={0xb3865c31,0x37c8,0x55c1,{0x8a,0x72,0xd4,0x1c,0x67,0x64,0x2e,0x2a}};
        unsigned index{};InstanceHandle handle{};
        if(FAILED(properties.GetPropertyIndex(label,L"Foreground",&index))||
           FAILED(properties.GetProperty(label,index,&handle))||!handle)return false;
        Microsoft::WRL::ComPtr<IInspectable> brush;
        if(FAILED(diagnostics.GetIInspectableFromHandle(handle,&brush))||!brush)return false;
        Microsoft::WRL::ComPtr<SolidColor> solid;
        Microsoft::WRL::ComPtr<BrushOpacity> opacity;
        ColorValue color{};double alpha=0;
        bool resolved=SUCCEEDED(brush->QueryInterface(solidColorIid,reinterpret_cast<void**>(solid.GetAddressOf())))&&solid&&
               SUCCEEDED(brush->QueryInterface(brushIid,reinterpret_cast<void**>(opacity.GetAddressOf())))&&opacity&&
               SUCCEEDED(solid->GetColor(&color))&&SUCCEEDED(opacity->GetOpacity(&alpha));
        if(resolved&&alpha>0&&color.A&&color.R<128&&color.G<128&&color.B<128)knownDark=true;
        return resolved&&MenuForeground::White(color.A,color.R,color.G,color.B,alpha);
    }
    bool UseContrast(uint64_t h,MenuOriginal& o){
        if(shared->menuOpacity!=0)return false;
        HIGHCONTRASTW hc{sizeof(hc)};
        if(!SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(hc),&hc,0)||(hc.dwFlags&HCF_HIGHCONTRASTON)){
            o.whiteForeground=false;o.nextForegroundCheck=0;return false;
        }
        const auto now=GetTickCount64();
        if(now<o.nextForegroundCheck)return o.whiteForeground;
        o.nextForegroundCheck=now+100;
        Microsoft::WRL::ComPtr<IVisualTreeService2> properties;
        bool knownDark=false;
        bool verified=SUCCEEDED(diagnostics->QueryInterface(__uuidof(IVisualTreeService2),reinterpret_cast<void**>(properties.GetAddressOf())))&&properties&&
            MenuForeground::Eligible(tree,h,false,[&](auto label){return IsWhiteLabel(*properties.Get(),*diagnostics,label,knownDark);});
        // Desktop flyouts may expose shortcut labels outside the backdrop subtree.
        // Fall back to the app theme when the foreground cannot be resolved.
        DWORD light=1,size=sizeof(light);
        bool darkApps=!verified&&!knownDark&&RegGetValueW(HKEY_CURRENT_USER,
            L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
            L"AppsUseLightTheme",RRF_RT_REG_DWORD,nullptr,&light,&size)==ERROR_SUCCESS&&light==0;
        return o.whiteForeground=MenuForeground::UseToneMap(verified,darkApps,knownDark);
    }
    void LiveFrame(){if(!MenuActive())return;if(shared->materialMode)for(auto& [h,o]:originals)if(o.optical){LiqvessaGlassOptions options;options.regular=(shared->materialMode==2?LiqvessaGlassRegular:0u)|(UseContrast(h,o)?LiqvessaGlassZeroTintMenuContrast:0u);options.refraction=float(shared->materialRefraction);options.blur=float(shared->materialBlur);options.radius=float(shared->menuRadius);options.tint=shared->menuOpacity/100.f;options.color=shared->menuColor;if(o.optical->Update(options)<0)shared->menuError=E_FAIL;}SyncAppearance();Publish();}
};
