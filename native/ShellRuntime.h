#pragma once
struct XamlReaderStatics : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE Load(HSTRING,IInspectable**) = 0;
    virtual HRESULT STDMETHODCALLTYPE LoadWithInitialTemplateValidation(HSTRING,IInspectable**) = 0;
};
struct Thickness { double left; double top; double right; double bottom; };
struct CornerRadius { double topLeft,topRight,bottomRight,bottomLeft; };
struct RectangleRadius : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_RadiusX(double*) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_RadiusX(double) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_RadiusY(double*) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_RadiusY(double) = 0;
};
const IID rectangleIid={0x855bc230,0x8a11,0x4e18,{0xa1,0x36,0x4b,0xc2,0x1c,0x78,0x27,0xb0}};
struct ShapeBrush : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_Fill(IInspectable**) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Fill(IInspectable*) = 0;
};
struct BorderBrush : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_BorderBrush(IInspectable**) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_BorderBrush(IInspectable*) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_BorderThickness(Thickness*) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_BorderThickness(Thickness) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Background(IInspectable**) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Background(IInspectable*) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_CornerRadius(CornerRadius*) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_CornerRadius(CornerRadius) = 0;
};
const IID shapeIid = {0x786f2b75,0x9aa0,0x454d,{0xae,0x06,0xa2,0x46,0x6e,0x37,0xc8,0x32}};
const IID borderIid = {0x797c4539,0x45bd,0x4633,{0xa0,0x44,0xbf,0xb0,0x2e,0xf5,0x17,0x0f}};
const IID brushIid = {0x8806a321,0x1e06,0x422c,{0xa1,0xcc,0x01,0x69,0x65,0x59,0xe0,0x21}};
const IID shellControlIid={0xa8912263,0x2951,0x4f58,{0xa9,0xc5,0x5a,0x13,0x4e,0xaa,0x7f,0x07}};
struct Node { InstanceHandle handle; bool overlay; bool stroke; std::wstring property; };
struct Original {
    InstanceHandle target;
    bool border;
    IInspectable* object;
    IInspectable* held;
    IInspectable* applied;
    CornerRadius corner{};
    RectangleRadius* rectangle{};
    double radiusX{},radiusY{};
    bool radiusKnown{};
    bool control{};
    std::shared_ptr<LiqvessaOptics::XamlGlass> optical{};
    // Keep an independent COM reference: a native replacement can release
    // held before a failed write leaves this last-written identity in use.
    Microsoft::WRL::ComPtr<IInspectable> visible{};
};
HRESULT GetBrush(Original& original,IInspectable** brush) {
    if(original.control){auto methods=*reinterpret_cast<void***>(original.object);return reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**)>(methods[36])(original.object,brush);}
    return original.border ? static_cast<BorderBrush*>(original.object)->get_Background(brush)
        : static_cast<ShapeBrush*>(original.object)->get_Fill(brush);
}
HRESULT PutBrush(Original& original,IInspectable* brush) {
    if(original.control){auto methods=*reinterpret_cast<void***>(original.object);return reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*)>(methods[37])(original.object,brush);}
    return original.border ? static_cast<BorderBrush*>(original.object)->put_Background(brush)
        : static_cast<ShapeBrush*>(original.object)->put_Fill(brush);
}
bool SameObject(IInspectable* first,IInspectable* second) {
    if (!first || !second) return first == second;
    IUnknown* firstIdentity{}; IUnknown* secondIdentity{};
    first->QueryInterface(IID_IUnknown,reinterpret_cast<void**>(&firstIdentity));
    second->QueryInterface(IID_IUnknown,reinterpret_cast<void**>(&secondIdentity));
    bool same = firstIdentity == secondIdentity;
    if (firstIdentity) firstIdentity->Release();
    if (secondIdentity) secondIdentity->Release();
    return same;
}
void PublishWindow(HWND window) {
    static std::once_flag initialized;
    static ShellShared* shared{};
    std::call_once(initialized,[] {
        auto name = L"Local\\LiqvessaShellBridge.29-" + std::to_wstring(GetCurrentProcessId());
        HANDLE mapping = CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(ShellShared),name.c_str());
        if (mapping) shared = static_cast<ShellShared*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,sizeof(ShellShared)));
        if (shared) shared->version = 1;
    });
    if (shared) {
        LONG index = InterlockedIncrement(&shared->count) - 1;
        if (index < 32) InterlockedExchange64(reinterpret_cast<volatile LONG64*>(&shared->windows[index]),reinterpret_cast<LONG64>(window));
    }
}
struct ThreadState;
LRESULT CALLBACK Receiver(HWND,UINT,WPARAM,LPARAM);
struct ThreadState {
    struct ElementInfo { InstanceHandle parent;std::wstring type,name; };
    std::unordered_map<InstanceHandle,ElementInfo> elements;
    IVisualTreeService2* visualTree;
    IXamlDiagnostics* diagnostics;
    HWND window{};
    std::vector<Node> nodes;
    std::vector<Original> originals;
    ShellCommand current{};
    ULONGLONG heartbeat{};
    InstanceHandle clipRoot{},clipSource{};
    std::unique_ptr<LiqvessaOptics::RoundedVisualClip> startClip;
    void UpdateFrameClip(){
        if(!IsStartHost())return;
        if(!startClip){
            for(const auto& [handle,node]:elements)if(node.name==L"AcrylicBorder"){
                auto parent=node.parent;
                for(int depth=0;parent&&depth<10;++depth){auto p=elements.find(parent);if(p==elements.end())break;
                    if(p->second.name==L"FrameRoot"){
                        Microsoft::WRL::ComPtr<IInspectable> root,source;
                        if(SUCCEEDED(diagnostics->GetIInspectableFromHandle(parent,&root))&&SUCCEEDED(diagnostics->GetIInspectableFromHandle(handle,&source))){startClip=std::make_unique<LiqvessaOptics::RoundedVisualClip>(root.Get(),source.Get());clipRoot=parent;clipSource=handle;}
                        break;
                    }parent=p->second.parent;
                }
                if(startClip)break;
            }
        }
        if(startClip){HRESULT hr=startClip->Update(float(current.radius));if(FAILED(hr))lastError=hr;SetPropW(window,L"Liqvessa.FrameClip",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(hr==S_OK)));}
    }
    void Dump(){
        wchar_t directory[32768]{};if(!GetEnvironmentVariableW(L"LOCALAPPDATA",directory,32768))return;
        auto path=std::wstring(directory)+L"\\AurelisStudio\\shell\\snapshot-"+std::to_wstring(GetCurrentProcessId())+L"-"+std::to_wstring(GetCurrentThreadId())+L".log";
        FILE* file=_wfopen(path.c_str(),L"w, ccs=UTF-8");if(!file)return;
        for(const auto& [handle,node]:elements)fwprintf(file,L"%llu parent=%llu %ls name=%ls\n",handle,node.parent,node.type.c_str(),node.name.c_str());
        for(const auto& [handle,node]:elements)if(node.name==L"LightDismissLayer"||node.name==L"AcrylicBorder"||node.name==L"AcrylicOverlay"||node.type==L"Windows.UI.Xaml.Controls.MenuFlyoutPresenter"){
            unsigned sourceCount{},valueCount{};PropertyChainSource* sources{};PropertyChainValue* values{};
            HRESULT result=visualTree->GetPropertyValuesChain(handle,&sourceCount,&sources,&valueCount,&values);
            if(SUCCEEDED(result))for(unsigned i=0;i<valueCount;++i){auto& value=values[i];std::wstring property=value.PropertyName?value.PropertyName:L"";
                if(property==L"Opacity"||property==L"Visibility"||property==L"Fill"||property==L"Background"||property==L"IsOpen"||property==L"ActualWidth"||property==L"ActualHeight")fwprintf(file,L"PROPERTY %llu %ls %ls=%ls overridden=%d bits=%lld\n",handle,node.name.c_str(),property.c_str(),value.Value?value.Value:L"",value.Overridden,value.MetadataBits);
            }
            for(unsigned i=0;i<sourceCount;++i){SysFreeString(sources[i].TargetType);SysFreeString(sources[i].Name);SysFreeString(sources[i].SrcInfo.FileName);SysFreeString(sources[i].SrcInfo.Hash);}CoTaskMemFree(sources);
            for(unsigned i=0;i<valueCount;++i){SysFreeString(values[i].Type);SysFreeString(values[i].DeclaringType);SysFreeString(values[i].ValueType);SysFreeString(values[i].ItemType);SysFreeString(values[i].Value);SysFreeString(values[i].PropertyName);}CoTaskMemFree(values);
        }
        for(const auto& node:nodes){IInspectable* object{};if(FAILED(diagnostics->GetIInspectableFromHandle(node.handle,&object)))continue;IInspectable* typed{};
            bool border=node.property==L"Background",control=node.property==L"ControlBackground";HRESULT hr=object->QueryInterface(control?shellControlIid:border?borderIid:shapeIid,reinterpret_cast<void**>(&typed));object->Release();if(FAILED(hr))continue;
            Original currentBrush{node.handle,border,typed,nullptr,nullptr};currentBrush.control=control;IInspectable* actual{};hr=GetBrush(currentBrush,&actual);HSTRING name{};if(actual)actual->GetRuntimeClassName(&name);UINT32 size{};auto type=name?WindowsGetStringRawBuffer(name,&size):L"";
            bool same{};for(const auto& original:originals)if(original.target==node.handle)same=SameObject(actual,original.applied);
            fwprintf(file,L"BRUSH %llu identity=%d hr=%08lx type=%ls\n",node.handle,same,hr,type);WindowsDeleteString(name);
            if(actual){
                const IID solidColor={0x9d850850,0x66f3,0x48df,{0x9a,0x8f,0x82,0x4b,0xd5,0xe0,0x70,0xaf}};
                const IID acrylic={0x79bbcf4e,0xcd66,0x4f1b,{0xa8,0xb6,0xcd,0x6d,0x29,0x77,0xc1,0x8d}};
                const IID composition={0x1513f3d8,0x0457,0x4e1c,{0xad,0x77,0x11,0xc1,0xd9,0x87,0x97,0x43}};
                IInspectable* settings{};
                if(SUCCEEDED(actual->QueryInterface(solidColor,reinterpret_cast<void**>(&settings)))){
                    struct Color{unsigned char a,r,g,b;} color{};auto methods=*reinterpret_cast<void***>(settings);
                    hr=reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,Color*)>(methods[6])(settings,&color);
                    fwprintf(file,L"SOLID hr=%08lx ARGB=%02X%02X%02X%02X\n",hr,color.a,color.r,color.g,color.b);settings->Release();
                }
                if(SUCCEEDED(actual->QueryInterface(acrylic,reinterpret_cast<void**>(&settings)))){
                    auto methods=*reinterpret_cast<void***>(settings);int source{};double opacity{};unsigned char fallback{};
                    reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,int*)>(methods[6])(settings,&source);
                    reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,double*)>(methods[10])(settings,&opacity);
                    reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,unsigned char*)>(methods[14])(settings,&fallback);
                    fwprintf(file,L"ACRYLIC source=%d tintOpacity=%f alwaysFallback=%d\n",source,opacity,fallback);settings->Release();
                }
                if(SUCCEEDED(actual->QueryInterface(composition,reinterpret_cast<void**>(&settings)))){
                    IInspectable* brush{};auto methods=*reinterpret_cast<void***>(settings);
                    hr=reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**)>(methods[6])(settings,&brush);
                    name=nullptr;if(brush)brush->GetRuntimeClassName(&name);type=name?WindowsGetStringRawBuffer(name,&size):L"";
                    fwprintf(file,L"COMPOSITION hr=%08lx type=%ls\n",hr,type);WindowsDeleteString(name);if(brush)brush->Release();settings->Release();
                }
                actual->Release();
            }
            typed->Release();
        }
        fclose(file);
    }
    HRESULT lastError{};
    ThreadState(IVisualTreeService2* tree,IXamlDiagnostics* source) : visualTree(tree),diagnostics(source) {
        visualTree->AddRef();
        diagnostics->AddRef();
        HMODULE module{};
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&Receiver),&module);
        WNDCLASSW registration{};
        registration.lpfnWndProc = Receiver; registration.hInstance = module; registration.lpszClassName = shellClass;
        RegisterClassW(&registration);
        auto title = L"LiqvessaShell:" + std::to_wstring(GetCurrentProcessId()) + L":" + std::to_wstring(GetCurrentThreadId());
        window = CreateWindowExW(WS_EX_TOOLWINDOW,shellClass,title.c_str(),WS_POPUP,0,0,0,0,nullptr,nullptr,module,this);
        if (window) { PublishWindow(window); SetTimer(window,1,33,nullptr); }
    }
    void Publish() {
        unsigned changed{},rounded{},optical{},opticalReady{},fallback{};
        for (auto& original : originals) {
            if(original.optical)++optical;
            IInspectable* actual{};
            HRESULT status = GetBrush(original,&actual);
            if (SUCCEEDED(status) && SameObject(actual,original.visible.Get())) {
                if(SameObject(actual,original.applied)){++changed;if(original.optical&&original.optical->status==0)++opticalReady;}
                else if(original.optical)++fallback;
            } else lastError = E_UNEXPECTED;
            if (actual) actual->Release();
            if(original.radiusKnown){
                bool matches{};
                if(original.border){CornerRadius radius{};auto expected=CornerRadius{double(current.radius),double(current.radius),double(current.radius),double(current.radius)};matches=SUCCEEDED(static_cast<BorderBrush*>(original.object)->get_CornerRadius(&radius))&&radius.topLeft==expected.topLeft&&radius.topRight==expected.topRight&&radius.bottomRight==expected.bottomRight&&radius.bottomLeft==expected.bottomLeft;}
                else{double x{},y{};matches=SUCCEEDED(original.rectangle->get_RadiusX(&x))&&SUCCEEDED(original.rectangle->get_RadiusY(&y))&&x==current.radius&&y==current.radius;}
                if(matches)++rounded;else lastError=E_UNEXPECTED;
            }
        }
        SetPropW(window,L"Liqvessa.Rounded",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(rounded)));
        SetPropW(window,L"Liqvessa.Optical",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(optical)));
        SetPropW(window,L"Liqvessa.OpticalReady",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(opticalReady)));
        SetPropW(window,L"Liqvessa.OpticalFallback",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(fallback)));
        SetPropW(window,L"Liqvessa.Color",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(current.color&0xFFFFFF)));
        SetPropW(window,L"Liqvessa.Opacity",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(current.opacity)));
        SetPropW(window,L"Liqvessa.Radius",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(current.radius)));
        SetPropW(window,L"Liqvessa.Targets",reinterpret_cast<HANDLE>(nodes.size()));
        SetPropW(window,L"Liqvessa.Changed",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(changed)));
        SetPropW(window,L"Liqvessa.Error",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(static_cast<uint32_t>(lastError))));
    }
    bool RejectHighContrast() {
        HIGHCONTRASTW contrast{}; contrast.cbSize = sizeof(contrast);
        if (!SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(contrast),&contrast,0) || !(contrast.dwFlags & HCF_HIGHCONTRASTON)) return false;
        // Disarm before restoring: later tree callbacks and heartbeats must not
        // resume a command that was rejected by the accessibility policy.
        current.command = 0;
        if (Restore()) lastError = E_ACCESSDENIED;
        Publish(); return true;
    }
    void Maintain() {
        if (current.command != 1 || RejectHighContrast()) return;
        lastError=S_OK;
        UpdateFrameClip();
        for(auto& original:originals){
            if(original.optical){LiqvessaGlassOptions options;options.regular=current.materialMode==2;options.refraction=float(current.refraction);options.blur=float(current.blur);options.radius=float(current.radius);options.tint=current.opacity/100.f;options.color=current.color;
                int status=original.optical->Update(options);if(status<0)lastError=E_FAIL;
            }
            IInspectable* actual{};HRESULT hr=GetBrush(original,&actual);auto observed=actual;
            if(SUCCEEDED(hr)&&!SameObject(actual,original.visible.Get())&&!SameObject(actual,original.applied)){
                // Windows replaces secondary-taskbar brushes after layout/theme changes.
                // Reapply only this background; retain the latest native brush for Restore.
                if(original.held)original.held->Release();original.held=actual;actual=nullptr;
            }
            IInspectable* wanted=original.optical&&original.optical->status!=0?original.held:original.applied;
            if(SUCCEEDED(hr)){
                if(!SameObject(observed,wanted))hr=PutBrush(original,wanted);
                if(SUCCEEDED(hr))original.visible=wanted;
            }
            if(actual)actual->Release();
            if(SUCCEEDED(hr)&&original.radiusKnown){double r=current.radius;
                if(original.border){CornerRadius actualRadius{};hr=static_cast<BorderBrush*>(original.object)->get_CornerRadius(&actualRadius);
                    if(SUCCEEDED(hr)&&(actualRadius.topLeft!=r||actualRadius.topRight!=r||actualRadius.bottomRight!=r||actualRadius.bottomLeft!=r))hr=static_cast<BorderBrush*>(original.object)->put_CornerRadius({r,r,r,r});}
                else {double x{},y{};hr=original.rectangle->get_RadiusX(&x);if(SUCCEEDED(hr))hr=original.rectangle->get_RadiusY(&y);if(SUCCEEDED(hr)&&(x!=r||y!=r)){hr=original.rectangle->put_RadiusX(r);if(SUCCEEDED(hr))hr=original.rectangle->put_RadiusY(r);}}
            }
            if(FAILED(hr))lastError=hr;
        }
        Publish();
    }
    IInspectable* Brush(bool clear,bool stroke,bool stable,const ShellCommand& current) {
        wchar_t color[16]{}; swprintf(color,16,L"#%08X",current.color | 0xFF000000u);
        wchar_t fallback[16]{};
        swprintf(fallback,16,L"#%02X%06X",current.opacity * 255 / 100,current.color & 0xFFFFFFu);
        std::wstring markup = L" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" ";
        if (clear || stroke) markup = L"<SolidColorBrush" + markup + L"Color=\"" + (clear ? L"#00000000" : L"#66FFFFFF") + L"\"/>";
        // HostBackdrop may turn opaque black on taskbar activation, especially in remote sessions.
        else if(stable)markup=L"<SolidColorBrush"+markup+L"Color=\""+fallback+L"\"/>";
        else markup = L"<AcrylicBrush" + markup + L"BackgroundSource=\"HostBackdrop\" TintColor=\"" + color
            + L"\" TintOpacity=\"" + std::to_wstring(current.opacity / 100.0) + L"\" TintLuminosityOpacity=\"0.12\" FallbackColor=\"" + fallback + L"\"/>";
        HSTRING className{},xaml{};
        const std::wstring runtime = L"Windows.UI.Xaml.Markup.XamlReader";
        WindowsCreateString(runtime.c_str(),static_cast<UINT32>(runtime.size()),&className);
        WindowsCreateString(markup.c_str(),static_cast<UINT32>(markup.size()),&xaml);
        const IID readerIid = {0x9891c6bd,0x534f,0x4955,{0xb8,0x5a,0x8a,0x8d,0xc0,0xdc,0xa6,0x02}};
        XamlReaderStatics* reader{};
        HRESULT status = RoGetActivationFactory(className,readerIid,reinterpret_cast<void**>(&reader));
        IInspectable* instance{}; IInspectable* brush{};
        if (SUCCEEDED(status)) { status = reader->Load(xaml,&instance); reader->Release(); }
        if (SUCCEEDED(status)) { status = instance->QueryInterface(brushIid,reinterpret_cast<void**>(&brush)); instance->Release(); }
        WindowsDeleteString(xaml); WindowsDeleteString(className);
        if (FAILED(status)) { lastError = status; return nullptr; }
        return brush;
    }
    // Taskbar flyouts are Windows.UI.Xaml, but follow Explorer's menu profile
    // and heartbeat independently of the taskbar background command.
    struct Flyout {
        Microsoft::WRL::ComPtr<BorderBrush> border;
        Microsoft::WRL::ComPtr<IInspectable> native, brush;
        CornerRadius corners{};
        uint32_t color{},opacity{};
    };
    std::unordered_map<InstanceHandle,Flyout> flyouts;
    ULONGLONG nextFlyoutCheck{};
    void UpdateFlyouts(){
        if(flyouts.empty())return;
        nextFlyoutCheck=GetTickCount64()+150;
        ShellCommand menu{};
        const auto key=explorerMappingPrefix+std::to_wstring(GetCurrentProcessId());
        HANDLE map=OpenFileMappingW(FILE_MAP_READ,FALSE,key.c_str());
        if(map){
            auto p=static_cast<const ExplorerShared*>(MapViewOfFile(map,FILE_MAP_READ,0,0,sizeof(ExplorerShared)));
            if(p){
                if(p->version==explorerProtocolVersion && p->menuEnabled==1 && GetTickCount64()-p->heartbeat<10000){
                    menu.color=p->menuColor;menu.opacity=p->menuOpacity;menu.radius=p->menuRadius;
                    if(menu.opacity<=100 && menu.radius<=64)menu.command=1;
                }
                UnmapViewOfFile(p);
            }
            CloseHandle(map);
        }
        HIGHCONTRASTW hc{sizeof(hc)};
        if(!SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(hc),&hc,0)||(hc.dwFlags&HCF_HIGHCONTRASTON))menu.command=0;
        for(auto& [id,f]:flyouts){
            if(!f.border){
                if(!menu.command)continue;
                Microsoft::WRL::ComPtr<IInspectable> element;
                if(FAILED(diagnostics->GetIInspectableFromHandle(id,&element))||!element||
                    FAILED(element->QueryInterface(borderIid,reinterpret_cast<void**>(f.border.GetAddressOf()))))continue;
            }
            Microsoft::WRL::ComPtr<IInspectable> actual;
            CornerRadius c{};
            if(FAILED(f.border->get_Background(&actual))||FAILED(f.border->get_CornerRadius(&c)))continue;
            const bool owned=f.brush && SameObject(actual.Get(),f.brush.Get());
            if(!menu.command){
                if(!f.brush)continue;
                if(owned && FAILED(f.border->put_Background(f.native.Get())))continue;
                if(SUCCEEDED(f.border->put_CornerRadius(f.corners)))f=Flyout{};
                continue;
            }
            if(!owned)f.native=actual;
            if(!f.brush)f.corners=c;
            if(!f.brush||menu.color!=f.color||menu.opacity!=f.opacity){
                Microsoft::WRL::ComPtr<IInspectable> next;
                next.Attach(Brush(false,false,true,menu));
                if(!next||FAILED(f.border->put_Background(next.Get())))continue;
                f.brush=next;f.color=menu.color;f.opacity=menu.opacity;
            }else if(!owned)f.border->put_Background(f.brush.Get());
            double r=menu.radius;
            if(c.topLeft!=r||c.topRight!=r||c.bottomLeft!=r||c.bottomRight!=r)
                f.border->put_CornerRadius({r,r,r,r});
        }
    }
    void ApplyNode(const Node& node) {
        if (current.command != 1 || RejectHighContrast()) return;
        IInspectable* target{};
        HRESULT status = diagnostics->GetIInspectableFromHandle(node.handle,&target);
        if (FAILED(status)) { lastError = status; return; }
        bool border = node.property == L"Background";
        bool control=node.property==L"ControlBackground";
        IInspectable* typed{};
        status = target->QueryInterface(control?shellControlIid:border ? borderIid : shapeIid,reinterpret_cast<void**>(&typed));
        target->Release();
        if (FAILED(status)) { lastError = status; return; }
        Original original{node.handle,border,typed,nullptr,nullptr};
        original.control=control;
        status = GetBrush(original,&original.held);
        if (FAILED(status)) { typed->Release(); lastError = status; return; }
        if(current.materialMode&&!node.overlay&&!node.stroke){
            HWND island{};auto parent=node.handle;
            for(int depth=0;parent&&depth<40;++depth){auto found=elements.find(parent);if(found==elements.end())break;
                if(found->second.type==L"Windows.UI.Xaml.Hosting.DesktopWindowXamlSource"){IInspectable* root{};if(SUCCEEDED(diagnostics->GetIInspectableFromHandle(parent,&root))){island=LiqvessaOptics::Island(root);root->Release();}break;}parent=found->second.parent;}
            original.optical=std::make_shared<LiqvessaOptics::XamlGlass>(typed,false,island);original.applied=original.optical->Brush();if(original.applied)original.applied->AddRef();
        }else original.applied = Brush(node.overlay,node.stroke,border||control||CurrentShellHost()==ShellHost::Taskbar,current);
        if (!original.applied) { if(original.optical)lastError=E_NOINTERFACE;if (original.held) original.held->Release(); typed->Release(); return; }
        if(border)original.radiusKnown=SUCCEEDED(static_cast<BorderBrush*>(typed)->get_CornerRadius(&original.corner));
        else if(!control&&SUCCEEDED(typed->QueryInterface(rectangleIid,reinterpret_cast<void**>(&original.rectangle))))
            original.radiusKnown=SUCCEEDED(original.rectangle->get_RadiusX(&original.radiusX))&&SUCCEEDED(original.rectangle->get_RadiusY(&original.radiusY));
        original.visible=original.optical?original.held:original.applied;
        // Never install an ImageBrush before it contains a valid frame.
        status = PutBrush(original,original.visible.Get());
        if(SUCCEEDED(status)&&original.radiusKnown){
            double radius=current.radius;
            if(border)status=static_cast<BorderBrush*>(typed)->put_CornerRadius({radius,radius,radius,radius});
            else {status=original.rectangle->put_RadiusX(radius);if(SUCCEEDED(status))status=original.rectangle->put_RadiusY(radius);}
        }
        if (SUCCEEDED(status)) { originals.push_back(original); Log(L"ACTUAL SET " + std::to_wstring(node.handle)); }
        else {
            PutBrush(original,original.held);
            if(original.radiusKnown){if(border)static_cast<BorderBrush*>(typed)->put_CornerRadius(original.corner);else{original.rectangle->put_RadiusX(original.radiusX);original.rectangle->put_RadiusY(original.radiusY);}}
            if(original.rectangle)original.rectangle->Release(); original.applied->Release(); if (original.held) original.held->Release(); typed->Release(); lastError = status;
        }
    }
    bool Restore() {
        lastError = S_OK;
        if(startClip){HRESULT hr=startClip->Restore();if(FAILED(hr))lastError=hr;else{startClip.reset();clipRoot=clipSource=0;RemovePropW(window,L"Liqvessa.FrameClip");}}
        for (auto iterator = originals.begin(); iterator != originals.end();) {
            IInspectable* actual{};
            HRESULT status = GetBrush(*iterator,&actual);
            if(SUCCEEDED(status)&&!SameObject(actual,iterator->visible.Get())&&!SameObject(actual,iterator->applied)){
                // A theme change can precede Restore/contrast rejection without
                // a maintenance tick. Adopt its getter reference, including null.
                if(iterator->held)iterator->held->Release();iterator->held=actual;actual=nullptr;
            }
            if(actual)actual->Release();
            if(SUCCEEDED(status)){status = PutBrush(*iterator,iterator->held);if(SUCCEEDED(status))iterator->visible=iterator->held;}
            if(SUCCEEDED(status)&&iterator->radiusKnown){
                if(iterator->border)status=static_cast<BorderBrush*>(iterator->object)->put_CornerRadius(iterator->corner);
                else{status=iterator->rectangle->put_RadiusX(iterator->radiusX);if(SUCCEEDED(status))status=iterator->rectangle->put_RadiusY(iterator->radiusY);}
            }
            if (SUCCEEDED(status)) {
                if (iterator->held) iterator->held->Release();
                if (iterator->applied) iterator->applied->Release();
                if(iterator->rectangle)iterator->rectangle->Release();
                iterator->object->Release();
                iterator = originals.erase(iterator);
            } else { lastError = status; ++iterator; }
        }
        Publish(); return originals.empty()&&!startClip;
    }
    LRESULT Command(const ShellCommand& command) {
        if (command.version != 1 || command.command > 3 || command.opacity > 100 || command.radius > 64||command.materialMode>2||command.refraction>48||command.blur>30) return -1;
        if(command.command==3){Dump();Publish();return static_cast<LRESULT>(originals.size());}
        if (command.command != 2) heartbeat = GetTickCount64();
        if (command.command == 2) { Publish(); return static_cast<LRESULT>(originals.size()); }
        if (command.command == 1 && RejectHighContrast()) return -3;
        if (command.command == 1 && current.command == 1 && command.color == current.color && command.opacity == current.opacity && command.radius == current.radius&&command.materialMode==current.materialMode&&command.refraction==current.refraction&&command.blur==current.blur && !originals.empty()) {
            Maintain(); return static_cast<LRESULT>(originals.size());
        }
        current = command;
        if (!Restore()) return -2;
        if (command.command == 1) {
            for (const auto& node : nodes) ApplyNode(node);
        }
        Publish(); return static_cast<LRESULT>(originals.size());
    }
};
LRESULT CALLBACK Receiver(HWND window,UINT message,WPARAM word,LPARAM parameter) {
    auto state = reinterpret_cast<ThreadState*>(GetWindowLongPtrW(window,GWLP_USERDATA));
    if (message == WM_NCCREATE) {
        auto create = reinterpret_cast<CREATESTRUCTW*>(parameter);
        SetWindowLongPtrW(window,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(create->lpCreateParams));
    }
    if (state && message == WM_COPYDATA) {
        auto data = reinterpret_cast<COPYDATASTRUCT*>(parameter);
        if (data->dwData != shellMagic || data->cbData != sizeof(ShellCommand) || !data->lpData) return -1;
        try { return state->Command(*reinterpret_cast<ShellCommand*>(data->lpData)); }
        catch (...) { state->lastError = E_FAIL; state->Publish(); return -4; }
    }
    if(state&&message==WM_TIMER&&!state->flyouts.empty()&&GetTickCount64()>=state->nextFlyoutCheck)state->UpdateFlyouts();
    if (state && message == WM_TIMER && state->current.command == 1 && GetTickCount64() - state->heartbeat > 10000) {
        state->current.command = 0; state->Restore(); Log(L"WATCHDOG RESTORED"); return 0;
    }
    if(state&&message==WM_TIMER&&state->current.command==1){state->Maintain();return 0;}
    return DefWindowProcW(window,message,word,parameter);
}
