#pragma once
#include <limits>
#include "GpuCaptureGeometry.h"

// Physical desktop coordinates are independent of per-monitor UI scaling.
// All intersecting outputs contribute to one atlas, including negative origins.
class DesktopCapture {
    struct Output {
        DXGI_OUTPUT_DESC desc{};
        ComPtr<IDXGIOutput1> output;
        ComPtr<ID3D11Device> device;
        ComPtr<ID3D11DeviceContext> context;
        ComPtr<IDXGIOutputDuplication> duplication;
        ComPtr<ID3D11Texture2D> readback;
        bool local=true,ready=false;
        Clock::time_point retry{};
        bool Supported()const{return desc.Rotation==DXGI_MODE_ROTATION_IDENTITY||desc.Rotation==DXGI_MODE_ROTATION_UNSPECIFIED;}
    };
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    std::vector<Output> outputs;
    LiqvessaGpuCapture::CaptureTopologyState topology;
    std::vector<LiqvessaGpuCapture::OutputGeometry> ReadTopology(){
        std::vector<LiqvessaGpuCapture::OutputGeometry> result;result.reserve(8);
        // Poll on capture updates: integrated WindowGlass workers do not pump
        // posted/sent display broadcasts. Include origins AND monitor identity.
        if(!EnumDisplayMonitors(nullptr,nullptr,[](HMONITOR monitor,HDC,LPRECT r,LPARAM data)->BOOL{
            auto& list=*reinterpret_cast<std::vector<LiqvessaGpuCapture::OutputGeometry>*>(data);
            // Enumeration may include mirroring-driver pseudo-monitors; the
            // eight-output GPU limit applies to DXGI outputs, not this probe.
            try{list.push_back({reinterpret_cast<uintptr_t>(monitor),{double(r->left),double(r->top),double(r->right),double(r->bottom)}});return TRUE;}catch(...){return FALSE;}
        },reinterpret_cast<LPARAM>(&result))||result.empty()){
            Invalidate();throw std::runtime_error("Desktop topology probe unavailable");
        }
        return result;
    }
    LiqvessaGpuCapture::ReadyRects Available()const{
        LiqvessaGpuCapture::ReadyRects result{};
        for(size_t i=0;i<readyBounds.size();++i){const auto& r=readyBounds[i];result[i]={r[0],r[1],r[2],r[3]};}
        return result;
    }
public:
    RECT bounds{};
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<ID3D11ShaderResourceView> view;
    std::array<std::array<float,4>,8> readyBounds{};
    unsigned frames=0,recoveries=0;
    std::wstring notice;
    void Initialize(ID3D11Device* d,ID3D11DeviceContext* c){device=d;context=c;Invalidate();}
    void Invalidate(){topology.Invalidate();readyBounds={};}
    void Reset(bool releaseDevice=false){outputs.clear();texture.Reset();view.Reset();Invalidate();notice.clear();frames=0;recoveries=0;if(releaseDevice){context.Reset();device.Reset();}}
    uint64_t TopologyRevision()const{return topology.Revision();}
    void Topology(){
        Invalidate();const auto before=ReadTopology();
        outputs.clear();view.Reset();texture.Reset();readyBounds={};
        ComPtr<IDXGIDevice> dxgi;Check(device.As(&dxgi),"Capture device");
        ComPtr<IDXGIAdapter> renderAdapter;Check(dxgi->GetAdapter(&renderAdapter),"Render adapter");
        DXGI_ADAPTER_DESC renderDesc{};Check(renderAdapter->GetDesc(&renderDesc),"Render adapter identity");
        ComPtr<IDXGIFactory1> factory;Check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)),"Capture factory");
        bool first=true;
        for(UINT a=0;;++a){ComPtr<IDXGIAdapter1> adapter;HRESULT hr=factory->EnumAdapters1(a,&adapter);if(hr==DXGI_ERROR_NOT_FOUND)break;Check(hr,"Enumerate capture adapters");
            DXGI_ADAPTER_DESC1 identity{};Check(adapter->GetDesc1(&identity),"Capture adapter identity");
            for(UINT o=0;;++o){ComPtr<IDXGIOutput> candidate;hr=adapter->EnumOutputs(o,&candidate);if(hr==DXGI_ERROR_NOT_FOUND)break;Check(hr,"Enumerate capture outputs");
                Output item;Check(candidate->GetDesc(&item.desc),"Capture output bounds");if(!item.desc.AttachedToDesktop)continue;
                if(outputs.size()==8)throw std::runtime_error("At most eight capture outputs are supported");
                Check(candidate.As(&item.output),"Capture output interface");
                item.local=identity.AdapterLuid.LowPart==renderDesc.AdapterLuid.LowPart&&identity.AdapterLuid.HighPart==renderDesc.AdapterLuid.HighPart;
                if(item.local){item.device=device;item.context=context;}
                else {D3D_FEATURE_LEVEL level;Check(D3D11CreateDevice(adapter.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,&item.device,&level,&item.context),"Secondary capture device");}
                RECT r=item.desc.DesktopCoordinates;if(first){bounds=r;first=false;}else{RECT combined{};UnionRect(&combined,&bounds,&r);bounds=combined;}
                outputs.push_back(std::move(item));
            }
        }
        if(first)throw std::runtime_error("No attached desktop outputs");
        const LONG width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;
        if(width<=0||height<=0||width>16384||height>16384)throw std::runtime_error("Desktop atlas exceeds GPU limits");
        D3D11_TEXTURE2D_DESC td{};td.Width=width;td.Height=height;td.MipLevels=0;td.ArraySize=td.SampleDesc.Count=1;td.Format=DXGI_FORMAT_B8G8R8A8_UNORM;td.Usage=D3D11_USAGE_DEFAULT;td.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;td.MiscFlags=D3D11_RESOURCE_MISC_GENERATE_MIPS;
        Check(device->CreateTexture2D(&td,nullptr,&texture),"Desktop atlas");Check(device->CreateShaderResourceView(texture.Get(),nullptr,&view),"Desktop atlas view");
        ComPtr<ID3D11RenderTargetView> clear;Check(device->CreateRenderTargetView(texture.Get(),nullptr,&clear),"Desktop atlas clear target");float zero[4]{};context->ClearRenderTargetView(clear.Get(),zero);context->GenerateMips(view.Get());topology.Rebuilt(before);
        if(topology.Observe(ReadTopology()))Invalidate(); // Changed during enumeration: never publish mixed coordinates.
    }
    void Update(HWND window,bool allOutputs=false){
        if(topology.Observe(ReadTopology())){Invalidate();Topology();if(topology.NeedsRefresh())return;}
        RECT area{};GetWindowRect(window,&area);int margin=MulDiv(192,GetDpiForWindow(window),96);InflateRect(&area,margin,margin);
        if(allOutputs)area=bounds;
        bool dirty=false;unsigned ready=0;notice.clear();readyBounds={};
        for(auto& item:outputs){RECT intersection{};if(!IntersectRect(&intersection,&area,&item.desc.DesktopCoordinates)){item.duplication.Reset();item.ready=false;continue;}
            if(!item.Supported()){item.duplication.Reset();item.ready=false;notice=L"Поворот экрана пока не поддержан / Rotated output unsupported";continue;}
            if(!item.duplication&&Clock::now()>=item.retry){item.retry=Clock::now()+std::chrono::milliseconds(300);HRESULT hr=item.output->DuplicateOutput(item.device.Get(),&item.duplication);if(SUCCEEDED(hr))++recoveries;else notice=L"Ожидается захват экрана / Waiting for desktop capture";}
            if(item.duplication){DXGI_OUTDUPL_FRAME_INFO info{};ComPtr<IDXGIResource> resource;HRESULT hr=item.duplication->AcquireNextFrame(0,&info,&resource);
                if(hr==DXGI_ERROR_ACCESS_LOST||hr==DXGI_ERROR_SESSION_DISCONNECTED){item.duplication.Reset();item.ready=false;item.retry=Clock::now();notice=L"Переподключение экрана / Reconnecting display";Invalidate();return;}
                else if(hr!=DXGI_ERROR_WAIT_TIMEOUT){
                    if(FAILED(hr)){item.duplication.Reset();item.ready=false;notice=L"Захват временно недоступен / Capture temporarily unavailable";}
                    else {struct Release {IDXGIOutputDuplication* value;~Release(){value->ReleaseFrame();}} release{item.duplication.Get()};
                        ComPtr<ID3D11Texture2D> captured;Check(resource.As(&captured),"Captured output texture");D3D11_TEXTURE2D_DESC td{};captured->GetDesc(&td);
                        auto r=item.desc.DesktopCoordinates;
                        if(td.Format!=DXGI_FORMAT_B8G8R8A8_UNORM||td.Width!=UINT(r.right-r.left)||td.Height!=UINT(r.bottom-r.top)){item.ready=false;Invalidate();notice=L"Переподключение формата экрана / Reconnecting output format";return;}
                        else {ID3D11ShaderResourceView* empty=nullptr;context->PSSetShaderResources(0,1,&empty);UINT x=r.left-bounds.left,y=r.top-bounds.top;
                            if(item.local)context->CopySubresourceRegion(texture.Get(),0,x,y,0,captured.Get(),0,nullptr);
                            else {if(!item.readback){td.MipLevels=td.ArraySize=1;td.Usage=D3D11_USAGE_STAGING;td.BindFlags=td.MiscFlags=0;td.CPUAccessFlags=D3D11_CPU_ACCESS_READ;Check(item.device->CreateTexture2D(&td,nullptr,&item.readback),"Cross-adapter staging");}
                                item.context->CopyResource(item.readback.Get(),captured.Get());D3D11_MAPPED_SUBRESOURCE mapped{};Check(item.context->Map(item.readback.Get(),0,D3D11_MAP_READ,0,&mapped),"Cross-adapter readback");
                                D3D11_BOX box{x,y,0,x+td.Width,y+td.Height,1};context->UpdateSubresource(texture.Get(),0,&box,mapped.pData,mapped.RowPitch,0);item.context->Unmap(item.readback.Get(),0);
                            }
                            dirty=true;item.ready=true;++frames;
                        }
                    }
                }
            }
            if(item.ready&&ready<readyBounds.size()){auto r=item.desc.DesktopCoordinates;readyBounds[ready++]={float(r.left-bounds.left),float(r.top-bounds.top),float(r.right-bounds.left),float(r.bottom-bounds.top)};}
        }
        if(dirty)context->GenerateMips(view.Get());
        if(!ready&&notice.empty())notice=L"Ожидается первый кадр / Waiting for the first frame";
    }
    bool Ready()const{return LiqvessaGpuCapture::AnyReady(Available());}
    bool ReadyFor(RECT target)const{
        const auto geometry=[](RECT r)->LiqvessaGpuCapture::Rect{return {double(r.left),double(r.top),double(r.right),double(r.bottom)};};
        LiqvessaGpuCapture::PhysicalOutputs physical{};size_t count=0;
        // outputs contains every attached DXGI output, not merely ready ones.
        // Keep rotated outputs in this map so visible unsupported pixels fail.
        for(const auto& item:outputs)physical[count++]={geometry(item.desc.DesktopCoordinates),item.Supported()};
        return LiqvessaGpuCapture::CoversVisible(geometry(target),geometry(bounds),Available(),physical);
    }
};
