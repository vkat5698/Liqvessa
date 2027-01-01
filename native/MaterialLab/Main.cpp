#define _WIN32_WINNT 0x0A00
#define WINVER 0x0A00
#include <windows.h>
#include <windowsx.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <dxgi1_2.h>
#include <dcomp.h>
#include <dwmapi.h>
#include <d2d1_1.h>
#include <dwrite.h>
#include <wrl/client.h>
#include <shellapi.h>
#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <sstream>
#include <stdexcept>
#include <string>
#include <vector>
#include <memory>
#include <unordered_map>
#include <mutex>
#include <atomic>
#include "../DpiContext.h"
#include "../RemoteCapture.h"
using Microsoft::WRL::ComPtr;
using Clock=std::chrono::steady_clock;
static void Check(HRESULT hr,const char* step) {
    if(FAILED(hr)){std::ostringstream s;s<<step<<" (0x"<<std::hex<<static_cast<unsigned>(hr)<<")";throw std::runtime_error(s.str());}
}
static std::filesystem::path Base() {wchar_t p[32768]{};HMODULE module{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&Base),&module);GetModuleFileNameW(module,p,32768);return std::filesystem::path(p).parent_path();}
struct FrameTimer {HANDLE value=CreateWaitableTimerExW(nullptr,nullptr,0x2,TIMER_ALL_ACCESS);~FrameTimer(){if(value)CloseHandle(value);}void Wait(Clock::duration delay){
    if(!value){MsgWaitForMultipleObjectsEx(0,nullptr,1,QS_ALLINPUT,MWMO_INPUTAVAILABLE);return;}
    LARGE_INTEGER due{};due.QuadPart=-std::max<int64_t>(1,std::chrono::duration_cast<std::chrono::nanoseconds>(delay).count()/100);
    if(!SetWaitableTimerEx(value,&due,0,nullptr,nullptr,nullptr,0))throw std::runtime_error("Frame timer failed");
    MsgWaitForMultipleObjectsEx(1,&value,INFINITE,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
}};
struct alignas(16) Frame {float view[4],desktop[4],optics[4],state[4],extras[4];std::array<std::array<float,4>,8> available{};float color[4]{},navigation[4]{};};
#include "DesktopCapture.h"
struct Preferences {float lens=24,blur=6,radius=58,tint=.08f;bool regular=false,english=false;};
class Lab {
public:
    HWND window{}; bool live=false,paused=false,selfTest=false,allowLiveCapture=false; Preferences settings;
    bool rendering=false,moving=false;
    DesktopCapture desktopCapture;
    bool genericSurface=false, zeroTintMenuContrast=false;uint32_t surfaceColor=0x202331;RECT navigation{};
    POINT sampleOrigin{};bool sampleOriginKnown=false;
    std::wstring notice; unsigned frames=0,captured=0,recoveries=0; float fps=0,tone=1; bool darkInk=false;
    int width=960,height=620; float scale=1; int selected=0,dragging=-1; float pointerX=480,pointerY=100;
    std::filesystem::path report; Clock::time_point started=Clock::now(),tick=started,lastCapture=started;
    ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGISwapChain1> swap;ComPtr<IDCompositionDevice> composition;ComPtr<IDCompositionTarget> target;ComPtr<IDCompositionVisual> visual;
    ComPtr<ID3D11VertexShader> vertex;ComPtr<ID3D11PixelShader> pixel;ComPtr<ID3D11Buffer> constants;ComPtr<ID3D11SamplerState> sampler;
    ComPtr<ID3D11PixelShader> lumaShader;ComPtr<ID3D11Texture2D> lumaTexture,lumaRead;ComPtr<ID3D11RenderTargetView> lumaTarget;
    ComPtr<ID3D11PixelShader> sceneShader;ComPtr<ID3D11Texture2D> sceneTexture;ComPtr<ID3D11ShaderResourceView> sceneView;ComPtr<ID3D11RenderTargetView> sceneTarget;
    Clock::time_point nextLuma=started;float luminance=.3f;
    ComPtr<ID3D11RenderTargetView> renderTarget;ComPtr<ID2D1Factory1> factory;ComPtr<ID2D1Device> d2device;ComPtr<ID2D1DeviceContext> drawing;
    ComPtr<ID2D1Bitmap1> bitmap;ComPtr<ID2D1SolidColorBrush> ink;ComPtr<IDWriteFactory> textFactory;
    ComPtr<IDWriteTextFormat> small,body,title,icons;
    ComPtr<IDXGIOutput1> output;ComPtr<IDXGIOutputDuplication> duplication;ComPtr<ID3D11Texture2D> desktopTexture;
    ComPtr<ID3D11ShaderResourceView> desktopView;DXGI_OUTPUT_DESC monitor{};
    unsigned captureWidth=1,captureHeight=1; Clock::time_point nextRetry=started;
    float Value(int i) const {return i==0?settings.lens:i==1?settings.blur:i==2?settings.radius:settings.tint*100;}
    static float Maximum(int i){return i==0?48:i==1?30:i==2?100:40;}
    void Value(int i,float value){if(!std::isfinite(value))return;value=std::clamp(value,0.f,Maximum(i));if(i==0)settings.lens=value;else if(i==1)settings.blur=value;else if(i==2)settings.radius=std::max(10.f,value);else settings.tint=value/100;}
    std::filesystem::path SettingsPath(){wchar_t p[32768]{};DWORD n=GetEnvironmentVariableW(L"LOCALAPPDATA",p,32768);if(!n||n>=32768)throw std::runtime_error("LOCALAPPDATA unavailable");return std::filesystem::path(p)/L"AurelisStudio"/L"material-lab.json";}
    void Load() {
        try{std::ifstream f(SettingsPath());std::string all((std::istreambuf_iterator<char>(f)),{});
            auto number=[&](const char* name,float fallback){auto p=all.find(std::string("\"")+name+"\"");if(p==std::string::npos)return fallback;p=all.find(':',p);return p==std::string::npos?fallback:std::stof(all.substr(p+1));};
            Value(0,number("refraction",24));Value(1,number("blur",6));Value(2,number("radius",58));Value(3,number("tint",8));
            settings.regular=number("regular",0)!=0;settings.english=number("english",0)!=0;
        }catch(...){settings={};}
    }
    void Save() noexcept {if(selfTest)return;try{auto p=SettingsPath();std::filesystem::create_directories(p.parent_path());auto temp=p;temp+=L".tmp";
        {std::ofstream f(temp,std::ios::trunc);f<<"{\n  \"schema\": 1,\n  \"refraction\": "<<settings.lens<<",\n  \"blur\": "<<settings.blur<<",\n  \"radius\": "<<settings.radius<<",\n  \"tint\": "<<settings.tint*100<<",\n  \"regular\": "<<settings.regular<<",\n  \"english\": "<<settings.english<<"\n}\n";f.flush();if(!f)throw std::runtime_error("Settings write failed");}
        if(!MoveFileExW(temp.c_str(),p.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH))throw std::runtime_error("Settings replace failed");
    }catch(...){notice=L"Не удалось сохранить настройки / Cannot save settings";}}
    void Format(float size,const wchar_t* face,ComPtr<IDWriteTextFormat>& result) {Check(textFactory->CreateTextFormat(face,nullptr,DWRITE_FONT_WEIGHT_NORMAL,DWRITE_FONT_STYLE_NORMAL,DWRITE_FONT_STRETCH_NORMAL,size,L"ru-RU",&result),"Text format");result->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);}
    void Initialize() {
        RECT client{};GetClientRect(window,&client);width=std::max(1L,client.right);height=std::max(1L,client.bottom);scale=std::min(width/960.f,height/620.f);
        ComPtr<IDXGIFactory1> adapters;Check(CreateDXGIFactory1(IID_PPV_ARGS(&adapters)),"DXGI factory");
        HMONITOR wanted=genericSurface?MonitorFromPoint(POINT{0,0},MONITOR_DEFAULTTOPRIMARY):MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST);ComPtr<IDXGIAdapter1> chosen;
        for(UINT a=0;;a++){ComPtr<IDXGIAdapter1> adapter;if(adapters->EnumAdapters1(a,&adapter)==DXGI_ERROR_NOT_FOUND)break;
            for(UINT o=0;;o++){ComPtr<IDXGIOutput> candidate;if(adapter->EnumOutputs(o,&candidate)==DXGI_ERROR_NOT_FOUND)break;DXGI_OUTPUT_DESC desc{};candidate->GetDesc(&desc);if(desc.Monitor==wanted){chosen=adapter;Check(candidate.As(&output),"Output interface");monitor=desc;break;}}if(chosen)break;}
        if(!chosen)throw std::runtime_error("No desktop adapter/output available");
        D3D_FEATURE_LEVEL level;const D3D_FEATURE_LEVEL levels[]={D3D_FEATURE_LEVEL_11_0};
        Check(D3D11CreateDevice(chosen.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,levels,1,D3D11_SDK_VERSION,&device,&level,&context),"D3D11 device");
        ComPtr<IDXGIDevice> dxgi;Check(device.As(&dxgi),"DXGI device");ComPtr<IDXGIFactory2> factory2;Check(chosen->GetParent(IID_PPV_ARGS(&factory2)),"Swap factory");
        DXGI_SWAP_CHAIN_DESC1 desc{};desc.Width=width;desc.Height=height;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.BufferCount=2;desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;desc.AlphaMode=DXGI_ALPHA_MODE_PREMULTIPLIED;
        Check(factory2->CreateSwapChainForComposition(device.Get(),&desc,nullptr,&swap),"Composition swapchain");
        Check(DCompositionCreateDevice(dxgi.Get(),IID_PPV_ARGS(&composition)),"DirectComposition device");Check(composition->CreateTargetForHwnd(window,TRUE,&target),"Composition target");Check(composition->CreateVisual(&visual),"Composition visual");Check(visual->SetContent(swap.Get()),"Visual content");Check(target->SetRoot(visual.Get()),"Visual root");Check(composition->Commit(),"Composition commit");
        D2D1_FACTORY_OPTIONS options{};Check(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,__uuidof(ID2D1Factory1),&options,reinterpret_cast<void**>(factory.GetAddressOf())),"D2D factory");Check(factory->CreateDevice(dxgi.Get(),&d2device),"D2D device");Check(d2device->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE,&drawing),"D2D context");
        drawing->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        Check(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED,__uuidof(IDWriteFactory),reinterpret_cast<IUnknown**>(textFactory.GetAddressOf())),"DWrite factory");
        Format(12,L"Segoe UI",small);Format(16,L"Segoe UI",body);Format(36,L"Segoe UI Variable",title);Format(22,L"Segoe MDL2 Assets",icons);
        Check(drawing->CreateSolidColorBrush(D2D1::ColorF(1,1,1),&ink),"Text brush");
        // Compile at build time: shader compilation must not delay opening a window.
        ComPtr<ID3DBlob> vs,ps;Check(D3DReadFileToBlob((Base()/L"Glass.VS.cso").c_str(),&vs),"Load vertex shader");Check(D3DReadFileToBlob((Base()/L"Glass.PS.cso").c_str(),&ps),"Load pixel shader");
        Check(device->CreateVertexShader(vs->GetBufferPointer(),vs->GetBufferSize(),nullptr,&vertex),"Vertex shader");Check(device->CreatePixelShader(ps->GetBufferPointer(),ps->GetBufferSize(),nullptr,&pixel),"Pixel shader");
        ComPtr<ID3DBlob> luma;Check(D3DReadFileToBlob((Base()/L"Glass.LumaPS.cso").c_str(),&luma),"Load luminance shader");Check(device->CreatePixelShader(luma->GetBufferPointer(),luma->GetBufferSize(),nullptr,&lumaShader),"Luminance shader object");
        ComPtr<ID3DBlob> scene;Check(D3DReadFileToBlob((Base()/L"Glass.ScenePS.cso").c_str(),&scene),"Load scene shader");Check(device->CreatePixelShader(scene->GetBufferPointer(),scene->GetBufferSize(),nullptr,&sceneShader),"Scene shader object");
        D3D11_TEXTURE2D_DESC lt{};lt.Width=lt.Height=lt.MipLevels=lt.ArraySize=lt.SampleDesc.Count=1;lt.Format=DXGI_FORMAT_B8G8R8A8_UNORM;lt.Usage=D3D11_USAGE_DEFAULT;lt.BindFlags=D3D11_BIND_RENDER_TARGET;Check(device->CreateTexture2D(&lt,nullptr,&lumaTexture),"Luminance texture");Check(device->CreateRenderTargetView(lumaTexture.Get(),nullptr,&lumaTarget),"Luminance target");lt.Usage=D3D11_USAGE_STAGING;lt.BindFlags=0;lt.CPUAccessFlags=D3D11_CPU_ACCESS_READ;Check(device->CreateTexture2D(&lt,nullptr,&lumaRead),"Luminance readback");
        D3D11_BUFFER_DESC cb{};cb.ByteWidth=sizeof(Frame);cb.Usage=D3D11_USAGE_DEFAULT;cb.BindFlags=D3D11_BIND_CONSTANT_BUFFER;Check(device->CreateBuffer(&cb,nullptr,&constants),"Constants");
        D3D11_SAMPLER_DESC sd{};sd.Filter=D3D11_FILTER_MIN_MAG_MIP_LINEAR;sd.AddressU=sd.AddressV=sd.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;sd.MaxLOD=D3D11_FLOAT32_MAX;Check(device->CreateSamplerState(&sd,&sampler),"Sampler");
        desktopCapture.Initialize(device.Get(),context.Get());Targets();
    }
    void Targets() {
        ComPtr<ID3D11Texture2D> back;Check(swap->GetBuffer(0,IID_PPV_ARGS(&back)),"Backbuffer");Check(device->CreateRenderTargetView(back.Get(),nullptr,&renderTarget),"Render target");
        ComPtr<IDXGISurface> surface;Check(back.As(&surface),"DXGI surface");
        D2D1_BITMAP_PROPERTIES1 props{};props.pixelFormat={DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED};props.dpiX=props.dpiY=96;props.bitmapOptions=D2D1_BITMAP_OPTIONS_TARGET|D2D1_BITMAP_OPTIONS_CANNOT_DRAW;
        Check(drawing->CreateBitmapFromDxgiSurface(surface.Get(),&props,&bitmap),"D2D target bitmap");drawing->SetTarget(bitmap.Get());
        sceneTarget.Reset();sceneView.Reset();sceneTexture.Reset();D3D11_TEXTURE2D_DESC scene{};scene.Width=width;scene.Height=height;scene.MipLevels=0;scene.ArraySize=scene.SampleDesc.Count=1;scene.Format=DXGI_FORMAT_B8G8R8A8_UNORM;scene.Usage=D3D11_USAGE_DEFAULT;scene.BindFlags=D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE;scene.MiscFlags=D3D11_RESOURCE_MISC_GENERATE_MIPS;Check(device->CreateTexture2D(&scene,nullptr,&sceneTexture),"Scene texture");Check(device->CreateRenderTargetView(sceneTexture.Get(),nullptr,&sceneTarget),"Scene target");Check(device->CreateShaderResourceView(sceneTexture.Get(),nullptr,&sceneView),"Scene view");
    }
    void Resize() {if(!swap)return;RECT r{};GetClientRect(window,&r);if(r.right<1||r.bottom<1)return;
        width=r.right;height=r.bottom;scale=std::min(width/960.f,height/620.f);drawing->SetTarget(nullptr);bitmap.Reset();renderTarget.Reset();context->OMSetRenderTargets(0,nullptr,nullptr);context->Flush();Check(swap->ResizeBuffers(0,width,height,DXGI_FORMAT_UNKNOWN,0),"Resize buffers");Targets();}
    void StartCapture() {
        if(!selfTest&&(!allowLiveCapture||!LiqvessaLocalCaptureConfirmed()||LiqvessaRemoteAccessPresent()))throw std::runtime_error("Live capture requires shared local permission and a local session; the test scene remains available");
        if(!SetWindowDisplayAffinity(window,0x11))throw std::runtime_error("Cannot exclude own window from capture; live mode disabled to prevent feedback");
        DWORD affinity=0;if(!GetWindowDisplayAffinity(window,&affinity)||affinity!=0x11)throw std::runtime_error("Capture exclusion verification failed");
        desktopCapture.Reset();desktopView.Reset();desktopTexture.Reset();live=true;captured=0;lastCapture=Clock::now();nextRetry=Clock::now();notice.clear();Capture();
    }
    void StopCapture() {live=false;desktopCapture.Reset();duplication.Reset();desktopView.Reset();desktopTexture.Reset();SetWindowDisplayAffinity(window,WDA_NONE);notice.clear();}
    void ToggleCapture() {if(live){StopCapture();return;}try{StartCapture();}catch(const std::exception& e){StopCapture();notice=std::wstring(e.what(),e.what()+strlen(e.what()));}}
    void Capture() {
        if(!live)return;
        if(!selfTest&&(!allowLiveCapture||!LiqvessaLocalCaptureConfirmed()||LiqvessaRemoteAccessPresent())){StopCapture();notice=L"Живой захват отключён: проверьте общую галочку локальной работы / Live capture disabled: check shared local permission";return;}
        if(Clock::now()<nextRetry)return;
        try {desktopCapture.Update(window);desktopView=desktopCapture.view;desktopTexture=desktopCapture.texture;monitor.DesktopCoordinates=desktopCapture.bounds;
            captureWidth=std::max(1L,desktopCapture.bounds.right-desktopCapture.bounds.left);captureHeight=std::max(1L,desktopCapture.bounds.bottom-desktopCapture.bounds.top);
            captured=desktopCapture.frames;recoveries=desktopCapture.recoveries;notice=desktopCapture.notice;if(desktopCapture.Ready())lastCapture=Clock::now();
        }catch(const std::exception&){desktopCapture.Reset();desktopView.Reset();desktopTexture.Reset();nextRetry=Clock::now()+std::chrono::milliseconds(500);notice=L"Живой фон временно недоступен; повтор подключения / Live capture unavailable; retrying";}
    }
    Frame Parameters(int variation=0) {
        RECT r{};if(genericSurface&&sampleOriginKnown){r.left=sampleOrigin.x;r.top=sampleOrigin.y;}else GetWindowRect(window,&r);
        float elapsed=std::chrono::duration<float>(Clock::now()-started).count();
        Frame f{{float(width),float(height),scale,selfTest?1.25f:elapsed},{float(r.left-monitor.DesktopCoordinates.left),float(r.top-monitor.DesktopCoordinates.top),float(captureWidth),float(captureHeight)},
            {settings.lens,settings.blur,settings.radius,settings.tint},{live?1.f:0.f,settings.regular?1.f:0.f,pointerX,pointerY},{float(variation),desktopView?1.f:0.f,0,0}};
        f.available=desktopCapture.readyBounds;
        f.extras[2]=genericSurface?1.f:0.f; f.extras[3]=zeroTintMenuContrast?1.f:0.f;
        f.color[0]=((surfaceColor>>16)&255)/255.f;f.color[1]=((surfaceColor>>8)&255)/255.f;f.color[2]=(surfaceColor&255)/255.f;
        f.navigation[0]=navigation.left/scale;f.navigation[1]=navigation.top/scale;f.navigation[2]=navigation.right/scale;f.navigation[3]=navigation.bottom/scale;
        if(selfTest&&live&&desktopView&&!desktopCapture.Ready())f.available[0]={0,0,float(captureWidth),float(captureHeight)};
        return f;
    }
    void AdaptInk() {
        if(Clock::now()<nextLuma || (live&&!desktopView))return;nextLuma=Clock::now()+std::chrono::milliseconds(400);
        // Read one luminance value, not a CPU copy of the desktop. Hysteresis avoids text flicker.
        auto rt=lumaTarget.Get();context->OMSetRenderTargets(1,&rt,nullptr);D3D11_VIEWPORT vp{0,0,1,1,0,1};context->RSSetViewports(1,&vp);context->PSSetShader(lumaShader.Get(),nullptr,0);auto view=live?desktopView.Get():sceneView.Get();context->PSSetShaderResources(0,1,&view);context->Draw(3,0);ID3D11ShaderResourceView* empty=nullptr;context->PSSetShaderResources(0,1,&empty);context->OMSetRenderTargets(0,nullptr,nullptr);context->CopyResource(lumaRead.Get(),lumaTexture.Get());
        D3D11_MAPPED_SUBRESOURCE m{};Check(context->Map(lumaRead.Get(),0,D3D11_MAP_READ,0,&m),"Luminance readback");luminance=static_cast<unsigned char*>(m.pData)[0]/255.f;context->Unmap(lumaRead.Get(),0);
        float effective=luminance*(1-std::min(.95f,settings.tint));
        if(effective>.64f)darkInk=true;else if(effective<.49f)darkInk=false;tone=darkInk?.055f:1.f;
    }
    void Shader(int variation=0) {
        auto f=Parameters(variation);context->UpdateSubresource(constants.Get(),0,nullptr,&f,0,0);
        auto rt=renderTarget.Get();context->OMSetRenderTargets(1,&rt,nullptr);context->OMSetBlendState(nullptr,nullptr,0xffffffff);context->OMSetDepthStencilState(nullptr,0);context->RSSetState(nullptr);float clear[4]{};context->ClearRenderTargetView(rt,clear);
        D3D11_VIEWPORT vp{0,0,float(width),float(height),0,1};context->RSSetViewports(1,&vp);context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);context->IASetInputLayout(nullptr);context->VSSetShader(vertex.Get(),nullptr,0);auto cb=constants.Get();context->PSSetConstantBuffers(0,1,&cb);auto s=sampler.Get();context->PSSetSamplers(0,1,&s);
        if(!live){auto scene=sceneTarget.Get();context->OMSetRenderTargets(1,&scene,nullptr);context->PSSetShader(sceneShader.Get(),nullptr,0);context->Draw(3,0);context->OMSetRenderTargets(1,&rt,nullptr);context->GenerateMips(sceneView.Get());}
        context->PSSetShader(pixel.Get(),nullptr,0);auto view=live?desktopView.Get():sceneView.Get();context->PSSetShaderResources(0,1,&view);context->Draw(3,0);ID3D11ShaderResourceView* empty=nullptr;context->PSSetShaderResources(0,1,&empty);
    }
    const wchar_t* L(const wchar_t* ru,const wchar_t* en){return settings.english?en:ru;}
    void Text(const std::wstring& text,float x,float y,float w,IDWriteTextFormat* font,float alpha=1){ink->SetColor(D2D1::ColorF(tone,tone,tone,alpha));drawing->DrawTextW(text.c_str(),UINT32(text.size()),font,D2D1::RectF(x,y,x+w,y+50),ink.Get(),D2D1_DRAW_TEXT_OPTIONS_CLIP);}
    void Line(float x,float y,float xx,float yy,float alpha,float weight=1){ink->SetColor(D2D1::ColorF(tone,tone,tone,alpha));drawing->DrawLine({x,y},{xx,yy},ink.Get(),weight);}
    void Round(float x,float y,float w,float h,float radius,float alpha){ink->SetColor(D2D1::ColorF(tone,tone,tone,alpha));drawing->FillRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(x,y,x+w,y+h),radius,radius),ink.Get());}
    void Overlay() {
        drawing->BeginDraw();drawing->SetTransform(D2D1::Matrix3x2F::Scale(scale,scale));
        Text(L"L I Q V E S S A   /   L I V I N G   G L A S S",60,33,410,small.Get());
        Text(L"L — RU / EN",622,33,120,small.Get(),.8f);
        Text(live?L(L"D · Рабочий стол",L"D · Live desktop"):L(L"D · Тестовая сцена",L"D · Test scene"),751,33,150,small.Get());
        Text(L"×",890,25,27,body.Get());
        Text(L(L"Свет. Глубина. Стекло.",L"Light. Depth. Glass."),66,122,790,title.Get());
        Text(L(L"Живой фон преломляется у кромки. Текст остаётся чётким.",L"Live background bends at the edge. Text remains sharp."),68,174,800,body.Get(),.84f);
        Round(68,220,158,38,19,!settings.regular?.23f:.07f);Round(234,220,158,38,19,settings.regular?.23f:.07f);
        Text(L"1   Clear",101,229,120,body.Get());Text(L"2   Regular",258,229,125,body.Get());
        const wchar_t* ru[]={L"Преломление",L"Размытие",L"Радиус",L"Тонировка"};const wchar_t* en[]={L"Refraction",L"Blur",L"Radius",L"Tint"};
        for(int i=0;i<4;i++){float x=68+(i%2)*443.f,y=292+(i/2)*80.f;std::wostringstream label;label<<(settings.english?en[i]:ru[i])<<L"  "<<int(Value(i))<<(i==3?L" %":L" px");Text(label.str(),x,y,355,small.Get(),.9f);Round(x,y+35,352,3,1.5,.24f);float k=Value(i)/Maximum(i);Round(x,y+35,352*k,3,1.5,.8f);ink->SetColor(D2D1::ColorF(tone,tone,tone));drawing->FillEllipse(D2D1::Ellipse({x+352*k,y+36.5f},7,7),ink.Get());if(selected==i)drawing->DrawEllipse(D2D1::Ellipse({x+352*k,y+36.5f},11,11),ink.Get(),.7f);}
        // Foreground controls never enter the refractive input image.
        const wchar_t* symbols[]={L"\xE80F",L"\xE721",L"\xE8A5",L"\xE713"};for(int i=0;i<4;i++){float x=282+i*110.f;Round(x-9,516,52,50,25,i==0?.17f:.025f);Text(symbols[i],x+5,529,32,icons.Get(),.98f);}
        Text(L"+",714+std::sin(std::chrono::duration<float>(Clock::now()-started).count()*.65f)*16,530,38,body.Get());
        std::wostringstream status;status<<int(fps)<<L" fps  ·  "<<L(L"Tab — параметр · ← → — значение · P — пауза",L"Tab — parameter · arrows — value · P — pause");Text(status.str(),240,592,660,small.Get(),.84f);
        if(!notice.empty()){Round(42,474,875,24,12,.24f);Text(notice,55,477,850,small.Get());}
        else Text(L(L"Материал Liqvessa · отдельное окно · Esc — закрыть",L"Liqvessa material · standalone window · Esc — close"),68,436,800,small.Get(),.7f);
        HRESULT hr=drawing->EndDraw();Check(hr,"Text drawing");
    }
    void Render() {if(rendering||!swap||paused||IsIconic(window))return;struct Guard{bool& flag;Guard(bool& v):flag(v){flag=true;}~Guard(){flag=false;}} guard(rendering);Capture();Shader();AdaptInk();Overlay();Check(swap->Present(1,0),"Present");frames++;auto now=Clock::now();float seconds=std::chrono::duration<float>(now-tick).count();if(seconds>=1){static unsigned previous=0;fps=(frames-previous)/seconds;previous=frames;tick=now;}}
    void Mouse(float x,float y,bool down) {
        pointerX=x/scale;pointerY=y/scale;
        if(down){if(pointerY<68){if(pointerX>880){DestroyWindow(window);return;}if(pointerX>742){ToggleCapture();return;}ReleaseCapture();SendMessageW(window,WM_NCLBUTTONDOWN,HTCAPTION,0);return;}
            if(pointerY>218&&pointerY<261&&pointerX>68&&pointerX<393){settings.regular=pointerX>=230;Save();return;}
            if(pointerY>=506&&pointerY<=577){if(pointerX>=268&&pointerX<330){bool english=settings.english;settings={};settings.english=english;}else if(pointerX>=378&&pointerX<440)settings.lens=settings.lens>0?0:24;else if(pointerX>=488&&pointerX<550)settings.radius=settings.radius>20?10:58;else if(pointerX>=598&&pointerX<660)settings.regular=!settings.regular;else if(pointerX>=681&&pointerX<775)Value(0,settings.lens+4);Save();return;}
            for(int i=0;i<4;i++){float xx=68+(i%2)*443.f,yy=292+(i/2)*80.f;if(pointerX>=xx-12&&pointerX<xx+365&&pointerY>=yy+18&&pointerY<yy+57){dragging=selected=i;SetCapture(window);break;}}}
        if(dragging>=0){float xx=68+(dragging%2)*443.f;Value(dragging,(pointerX-xx)/352*Maximum(dragging));}
    }
    void Key(WPARAM key) {if(key==VK_ESCAPE){DestroyWindow(window);return;}if(key=='D')ToggleCapture();if(key=='L')settings.english=!settings.english;if(key=='P')paused=!paused;if(key=='1')settings.regular=false;if(key=='2')settings.regular=true;
        if(key==VK_TAB)selected=(selected+(GetKeyState(VK_SHIFT)<0?3:1))%4;if(key==VK_LEFT||key==VK_DOWN)Value(selected,Value(selected)-1);if(key==VK_RIGHT||key==VK_UP)Value(selected,Value(selected)+1);Save();}
    std::vector<unsigned char> Pixels(){ComPtr<ID3D11Texture2D> back,read;Check(swap->GetBuffer(0,IID_PPV_ARGS(&back)),"Test buffer");D3D11_TEXTURE2D_DESC d{};back->GetDesc(&d);d.Usage=D3D11_USAGE_STAGING;d.BindFlags=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;d.MiscFlags=0;Check(device->CreateTexture2D(&d,nullptr,&read),"Readback buffer");context->CopyResource(read.Get(),back.Get());D3D11_MAPPED_SUBRESOURCE mapped{};Check(context->Map(read.Get(),0,D3D11_MAP_READ,0,&mapped),"Readback map");std::vector<unsigned char> pixels(size_t(width)*height*4);for(int y=0;y<height;y++)memcpy(pixels.data()+size_t(y)*width*4,static_cast<unsigned char*>(mapped.pData)+y*mapped.RowPitch,size_t(width)*4);context->Unmap(read.Get(),0);return pixels;}
    double Difference(const std::vector<unsigned char>& a,const std::vector<unsigned char>& b){double sum=0;for(size_t i=0;i<a.size();i+=4)for(int c=0;c<3;c++)sum+=std::abs(int(a[i+c])-int(b[i+c]));return sum/(width*height*3.);}
    void Tests() {
        selfTest=true;settings={};live=false;Shader();auto normal=Pixels();Shader(1);auto plain=Pixels();Shader(2);auto lensless=Pixels();Shader(3);auto sharp=Pixels();settings.radius=10;Shader();auto square=Pixels();settings.radius=58;settings.regular=true;Shader();auto regular=Pixels();settings.regular=false;
        double effect=Difference(normal,plain),lens=Difference(normal,lensless),blur=Difference(normal,sharp),radius=Difference(normal,square),material=Difference(normal,regular);
        bool valid=true;for(size_t i=0;i<normal.size();i+=4)if(normal[i]>normal[i+3]||normal[i+1]>normal[i+3]||normal[i+2]>normal[i+3]){valid=false;break;}
        // Feed real solid GPU textures through the same adaptation pass.
        D3D11_TEXTURE2D_DESC td{};td.Width=td.Height=td.MipLevels=td.ArraySize=td.SampleDesc.Count=1;td.Format=DXGI_FORMAT_B8G8R8A8_UNORM;td.Usage=D3D11_USAGE_DEFAULT;td.BindFlags=D3D11_BIND_SHADER_RESOURCE;unsigned color=0xffffffff;D3D11_SUBRESOURCE_DATA data{&color,4,0};ComPtr<ID3D11Texture2D> input;Check(device->CreateTexture2D(&td,&data,&input),"White test input");Check(device->CreateShaderResourceView(input.Get(),nullptr,&desktopView),"White test view");live=true;captureWidth=captureHeight=1;Shader();nextLuma=started;AdaptInk();bool whiteDark=darkInk;
        color=0xff000000;context->UpdateSubresource(input.Get(),0,nullptr,&color,4,0);Shader();nextLuma=started;AdaptInk();bool blackLight=!darkInk;Shader();auto alphaPixels=Pixels();bool alphaClear=alphaPixels[(size_t(width)*height-1)*4+3]==0;desktopView.Reset();live=false;
        bool captureOkay=false,excluded=false;std::string captureError;
        try{StartCapture();DWORD a=0;excluded=GetWindowDisplayAffinity(window,&a)&&a==0x11;auto end=Clock::now()+std::chrono::seconds(3);while(Clock::now()<end&&captured<3){Capture();Shader();Overlay();Check(swap->Present(1,0),"Test present");MSG msg{};while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessageW(&msg);}}captureOkay=captured>0&&desktopView;}catch(const std::exception& e){captureError=e.what();}
        unsigned liveFrames=captured;
        unsigned moveFrames=0,monitorsTested=0;bool monitorOkay=true;std::vector<unsigned> dpiValues;
        RECT original{};GetWindowRect(window,&original);
        auto pumpFor=[&](std::chrono::milliseconds duration){auto end=Clock::now()+duration;while(Clock::now()<end){MSG msg{};while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessageW(&msg);}MsgWaitForMultipleObjectsEx(0,nullptr,10,QS_ALLINPUT,MWMO_INPUTAVAILABLE);}};
        SendMessageW(window,WM_ENTERSIZEMOVE,0,0);auto initial=frames;pumpFor(std::chrono::milliseconds(450));moveFrames=frames-initial;SendMessageW(window,WM_EXITSIZEMOVE,0,0);
        std::vector<RECT> displays;EnumDisplayMonitors(nullptr,nullptr,[](HMONITOR,HDC,LPRECT rect,LPARAM value)->BOOL{reinterpret_cast<std::vector<RECT>*>(value)->push_back(*rect);return TRUE;},reinterpret_cast<LPARAM>(&displays));
        for(auto r:displays){SetWindowPos(window,nullptr,r.left+60,r.top+60,0,0,SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE);dpiValues.push_back(GetDpiForWindow(window));
            SendMessageW(window,WM_ENTERSIZEMOVE,0,0);pumpFor(std::chrono::milliseconds(650));SendMessageW(window,WM_EXITSIZEMOVE,0,0);
            bool covered=false;auto p=Parameters();float x=p.desktop[0]+width/2.f,y=p.desktop[1]+height/2.f;
            for(auto b:desktopCapture.readyBounds)covered|=x>=b[0]&&y>=b[1]&&x<b[2]&&y<b[3];
            monitorOkay&=live&&desktopView&&covered;++monitorsTested;
        }
        SetWindowPos(window,nullptr,original.left,original.top,original.right-original.left,original.bottom-original.top,SWP_NOZORDER|SWP_NOACTIVATE);StopCapture();
        for(int i=0;i<3;i++){StartCapture();pumpFor(std::chrono::milliseconds(30));StopCapture();Shader();}
        bool passed=effect>.1&&lens>.05&&blur>.01&&radius>.01&&material>.1&&valid&&captureOkay&&excluded&&whiteDark&&blackLight&&alphaClear&&moveFrames>5&&monitorOkay;
        std::ofstream out(report);out<<"{\n\"passed\": "<<(passed?"true":"false")<<",\n\"effectDifference\": "<<effect<<",\n\"refractionDifference\": "<<lens<<",\n\"blurDifference\": "<<blur<<",\n\"radiusDifference\": "<<radius<<",\n\"regularDifference\": "<<material<<",\n\"premultipliedAlpha\": "<<(valid?"true":"false")<<",\n\"darkTextOnWhite\": "<<(whiteDark?"true":"false")<<",\n\"lightTextOnBlack\": "<<(blackLight?"true":"false")<<",\n\"transparentOutsideMaterial\": "<<(alphaClear?"true":"false")<<",\n\"liveFrames\": "<<liveFrames<<",\n\"ownWindowExcluded\": "<<(excluded?"true":"false")<<",\n\"desktopPixelsSaved\": false\n}\n";out.close();
        std::ofstream motion(std::filesystem::path(report.wstring()+L".motion.json"));motion<<"{\"moveLoopFrames\":"<<moveFrames<<",\"monitorsTested\":"<<monitorsTested<<",\"allMonitorCentersCaptured\":"<<(monitorOkay?"true":"false")<<",\"dpi\":[";for(size_t i=0;i<dpiValues.size();++i)motion<<(i?",":"")<<dpiValues[i];motion<<"],\"modeSwitches\":3,\"desktopPixelsSaved\":false}";
        if(!captureError.empty())throw std::runtime_error(captureError);if(!passed)throw std::runtime_error("GPU material checks failed; see report");
    }
};
static Lab* app=nullptr;
static LRESULT CALLBACK WindowProc(HWND h,UINT m,WPARAM w,LPARAM l) {
    try{if(app)switch(m){case WM_ERASEBKGND:return 1;case WM_PAINT:{PAINTSTRUCT p;BeginPaint(h,&p);EndPaint(h,&p);return 0;}
        case WM_SIZE:if(w!=SIZE_MINIMIZED)app->Resize();return 0;
        case WM_GETMINMAXINFO:{auto info=reinterpret_cast<MINMAXINFO*>(l);info->ptMinTrackSize={672,434};return 0;}
        case WM_MOUSEMOVE:app->Mouse(GET_X_LPARAM(l),GET_Y_LPARAM(l),false);return 0;
        case WM_LBUTTONDOWN:app->Mouse(GET_X_LPARAM(l),GET_Y_LPARAM(l),true);return 0;
        case WM_LBUTTONUP:app->dragging=-1;ReleaseCapture();app->Save();return 0;
        case WM_CAPTURECHANGED:app->dragging=-1;return 0;
        case WM_KEYDOWN:app->Key(w);return 0;
        case WM_DPICHANGED:{auto rect=reinterpret_cast<RECT*>(l);SetWindowPos(h,nullptr,rect->left,rect->top,rect->right-rect->left,rect->bottom-rect->top,SWP_NOACTIVATE|SWP_NOZORDER);return 0;}
        case WM_DISPLAYCHANGE:app->desktopCapture.Invalidate();return 0;
        case WM_ENTERSIZEMOVE:app->moving=true;SetTimer(h,42,16,nullptr);return 0;
        case WM_TIMER:if(w==42&&app->moving)app->Render();return 0;
        case WM_EXITSIZEMOVE:app->moving=false;KillTimer(h,42);app->Render();return 0;
        case WM_CLOSE:DestroyWindow(h);return 0;
        case WM_DESTROY:app->Save();PostQuitMessage(0);return 0;}
    }catch(const std::exception& e){MessageBoxA(h,e.what(),"Liqvessa material error",MB_OK|MB_ICONERROR);PostQuitMessage(1);return 0;}
    return DefWindowProcW(h,m,w,l);
}

#ifdef AURELIS_RENDER_DLL
#include "RenderApi.h"
#include "GpuCapturePresentation.h"
#include "../XamlGlass.h"
#include <mutex>
namespace {
struct HostCapture {DWORD original{};unsigned users{};ULONG_PTR cookie{};bool faulted=false;};
constexpr wchar_t captureOwner[]=L"Liqvessa.GlassCapture.Owner.1";
std::atomic<ULONG_PTR> nextHostCookie{1};
std::mutex hostMutex;std::unordered_map<HWND,HostCapture> hostCaptures;
std::mutex captureMutex;
struct ProcessCapture {
    DesktopCapture capture;
    ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11Texture2D> shared;ComPtr<IDXGIKeyedMutex> gate;
    HANDLE handle{};uint64_t generation=0,copiedTopology=0;unsigned copied=0,users=0;
    Clock::time_point last{},frozenUntil{};
    void Initialize(Lab& lab){if(!device){ComPtr<IDXGIDevice> dxgi;Check(lab.device.As(&dxgi),"Capture adapter device");ComPtr<IDXGIAdapter> adapter;Check(dxgi->GetAdapter(&adapter),"Capture adapter");D3D_FEATURE_LEVEL level;Check(D3D11CreateDevice(adapter.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,&device,&level,&context),"Process capture device");capture.Initialize(device.Get(),context.Get());}}
    bool Update(Lab& lab){
        Initialize(lab);
        auto now=Clock::now();if(now<frozenUntil)return shared!=nullptr;
        // The surface worker is already paced to its output. A second 16 ms
        // gate quantizes 100 Hz calls to 50 Hz and repeats background epochs.
        // AcquireNextFrame remains nonblocking, and unchanged atlases are not
        // republished below. Never add a second independent frame-rate cap.
        capture.Update(lab.window,true);last=now;
        if(!capture.Ready())return false;
        D3D11_TEXTURE2D_DESC source{};capture.texture->GetDesc(&source);D3D11_TEXTURE2D_DESC old{};if(shared)shared->GetDesc(&old);
        bool changed=!shared||old.Width!=source.Width||old.Height!=source.Height;
        if(changed){shared.Reset();gate.Reset();source.MipLevels=1;source.MiscFlags=D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX;Check(device->CreateTexture2D(&source,nullptr,&shared),"Shared process capture");ComPtr<IDXGIResource> resource;Check(shared.As(&resource),"Shared capture handle");Check(resource->GetSharedHandle(&handle),"Get capture handle");Check(shared.As(&gate),"Shared capture synchronization");++generation;}
        // A consumer may still own the GPU resource. Never wait a frame while
        // holding captureMutex, or publish the older shared pixels as current.
        // Keep the pending revision so the next render retries publication.
        if(changed||copied!=capture.frames||copiedTopology!=capture.TopologyRevision()){HRESULT acquired=gate->AcquireSync(0,0);if(acquired==WAIT_TIMEOUT)return false;if(acquired!=S_OK)throw std::runtime_error("Capture writer synchronization failed");context->CopySubresourceRegion(shared.Get(),0,0,0,0,capture.texture.Get(),0,nullptr);context->Flush();Check(gate->ReleaseSync(0),"Release capture writer");copied=capture.frames;copiedTopology=capture.TopologyRevision();}
        return true;
    }
    void Reset(){shared.Reset();gate.Reset();handle=nullptr;capture.Reset(true);device.Reset();context.Reset();last={};frozenUntil={};copied=0;copiedTopology=0;++generation;}
};
// Never run D3D/COM releases under the DLL loader lock at process shutdown.
// The last live surface releases all GPU resources in Reset(), on its own thread.
ProcessCapture& processCapture=*new ProcessCapture;
bool HostLeaseUsableLocked(HWND host,ULONG_PTR cookie){
    auto found=hostCaptures.find(host);
    return found!=hostCaptures.end()&&found->second.cookie==cookie&&!found->second.faulted&&reinterpret_cast<ULONG_PTR>(GetPropW(host,captureOwner))==cookie;
}
bool HostLeaseUsable(HWND host,ULONG_PTR cookie){std::lock_guard lock(hostMutex);return HostLeaseUsableLocked(host,cookie);}
void FaultHostLease(HWND host,ULONG_PTR cookie){
    std::lock_guard lock(hostMutex);auto found=hostCaptures.find(host);
    if(found!=hostCaptures.end()&&found->second.cookie==cookie)found->second.faulted=true;
}
ULONG_PTR AcquireHost(HWND host){std::lock_guard<std::mutex> lock(hostMutex);auto found=hostCaptures.find(host);if(found!=hostCaptures.end()&&reinterpret_cast<ULONG_PTR>(GetPropW(host,captureOwner))==found->second.cookie){if(found->second.faulted)return 0;if(!SetWindowDisplayAffinity(host,0x11)){found->second.faulted=true;return 0;}++found->second.users;return found->second.cookie;}if(found!=hostCaptures.end())hostCaptures.erase(found);
    DWORD original{};ULONG_PTR cookie=nextHostCookie.fetch_add(1);if(!GetWindowDisplayAffinity(host,&original)||!SetPropW(host,captureOwner,reinterpret_cast<HANDLE>(cookie)))return 0;
    if(!SetWindowDisplayAffinity(host,0x11)){RemovePropW(host,captureOwner);return 0;}hostCaptures.emplace(host,HostCapture{original,1,cookie});
    {std::lock_guard captureLock(captureMutex);processCapture.capture.Invalidate();processCapture.last={};}
    return cookie;
}
void ReleaseHost(HWND host,ULONG_PTR cookie){std::lock_guard<std::mutex> lock(hostMutex);auto found=hostCaptures.find(host);if(found==hostCaptures.end()||found->second.cookie!=cookie)return;if(--found->second.users!=0){if(IsWindow(host)&&reinterpret_cast<ULONG_PTR>(GetPropW(host,captureOwner))==cookie&&!SetWindowDisplayAffinity(host,0x11))found->second.faulted=true;}else{if(IsWindow(host)&&reinterpret_cast<ULONG_PTR>(GetPropW(host,captureOwner))==cookie){SetWindowDisplayAffinity(host,found->second.original);RemovePropW(host,captureOwner);}hostCaptures.erase(found);}}
struct GlassInstance {
    Lab lab;HWND host{};ULONG_PTR hostCookie{},expectedIdentity{};bool affinityOwned{},childPresenter=false;DWORD ownerThread=GetCurrentThreadId();
    bool BindingCurrent()const{return !expectedIdentity||(IsWindow(host)&&reinterpret_cast<ULONG_PTR>(GetPropW(host,LiqvessaGlassHostIdentityProperty))==expectedIdentity);}
    bool PublicationCurrent()const{return BindingCurrent()&&HostLeaseUsable(host,hostCookie);}
    // Presentation stays on our own worker window, optionally a host child.
    // Never attach/replace a composition tree on Explorer's native GDI window.
    ComPtr<ID3D11Texture2D> readback;bool presented=false;
    ComPtr<IDCompositionRectangleClip> hostClip;
    int regionWidth=-1,regionHeight=-1,regionRadius=-1;
    Clock::time_point snapshotUntil{};
    DWORD snapshotHostAffinity=17,snapshotWorkerAffinity=17;
    bool snapshotFailed=false;unsigned snapshotMode=0;
    void RestoreSnapshot(){if(snapshotUntil!=Clock::time_point{}&&Clock::now()>=snapshotUntil){bool owned=reinterpret_cast<ULONG_PTR>(GetPropW(host,captureOwner))==hostCookie;bool foreground=owned&&SetWindowDisplayAffinity(host,0x11);if(!foreground)FaultHostLease(host,hostCookie);bool background=childPresenter||(IsWindow(lab.window)&&SetWindowDisplayAffinity(lab.window,snapshotWorkerAffinity));snapshotFailed=!(foreground&&background);if(!snapshotFailed){DwmFlush();std::lock_guard lock(captureMutex);processCapture.capture.Invalidate();processCapture.last={};}snapshotUntil={};snapshotMode=0;}}
    ComPtr<ID3D11Texture2D> sharedInput;ComPtr<IDXGIKeyedMutex> sharedGate;uint64_t captureGeneration=0;bool captureUser=false;
    void AttachHostRoot(){
        // HWND regions do not replace the clip of an independent composition
        // visual. Clip the whole GPU subtree, including the shader's soft shadow.
        if(!hostClip)Check(lab.composition->CreateRectangleClip(&hostClip),"Native background clip");
        float radius=std::clamp(lab.settings.radius*lab.scale,0.f,float(std::min(lab.width,lab.height))*.5f);
        Check(hostClip->SetLeft(0.f),"Clip left");Check(hostClip->SetTop(0.f),"Clip top");
        Check(hostClip->SetRight(float(lab.width)),"Clip right");Check(hostClip->SetBottom(float(lab.height)),"Clip bottom");
        Check(hostClip->SetTopLeftRadiusX(radius),"Clip TL x");Check(hostClip->SetTopLeftRadiusY(radius),"Clip TL y");
        Check(hostClip->SetTopRightRadiusX(radius),"Clip TR x");Check(hostClip->SetTopRightRadiusY(radius),"Clip TR y");
        Check(hostClip->SetBottomLeftRadiusX(radius),"Clip BL x");Check(hostClip->SetBottomLeftRadiusY(radius),"Clip BL y");
        Check(hostClip->SetBottomRightRadiusX(radius),"Clip BR x");Check(hostClip->SetBottomRightRadiusY(radius),"Clip BR y");
        Check(lab.visual->SetClip(hostClip.Get()),"Native background rounded clip");
        if(!lab.target)Check(lab.composition->CreateTargetForHwnd(lab.window,TRUE,&lab.target),"Separate background target");
        presented=true;
        Check(lab.target->SetRoot(lab.visual.Get()),"Native background root");
    }
    bool ClearHostRoot()noexcept{
        // Parent destruction removes the child binding on its owning worker.
        // WM_NCDESTROY clears the HWND before it can be reused.
        if(childPresenter&&!lab.window){lab.target.Reset();presented=false;return true;}
        if(lab.window)SetWindowPos(lab.window,nullptr,0,0,0,0,SWP_HIDEWINDOW|SWP_NOACTIVATE|SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOOWNERZORDER|SWP_DEFERERASE);
        if(!presented)return true; // The constructor's worker target is hidden.
        HRESULT detached=lab.target?lab.target->SetRoot(nullptr):E_UNEXPECTED;
        HRESULT committed=lab.composition?lab.composition->Commit():E_UNEXPECTED;
        if(FAILED(detached)||FAILED(committed)){
            // A failed composition transaction cannot confirm the empty tree.
            // Destroy its HWND binding before any later attempt to recreate it.
            lab.target.Reset();presented=false;return false;
        }
        return true;
    }
    ~GlassInstance(){
        ClearHostRoot();
        if(captureUser){std::lock_guard lock(captureMutex);if(--processCapture.users==0)processCapture.Reset();}
        if(affinityOwned)ReleaseHost(host,hostCookie);
        if(lab.window)DestroyWindow(lab.window);
    }
};
LRESULT CALLBACK ChildPresenterProc(HWND window,UINT message,WPARAM word,LPARAM parameter){
    if(message==WM_NCCREATE){
        auto slot=static_cast<HWND*>(reinterpret_cast<CREATESTRUCTW*>(parameter)->lpCreateParams);
        SetWindowLongPtrW(window,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(slot));*slot=window;
    }else if(message==WM_NCDESTROY){
        auto slot=reinterpret_cast<HWND*>(GetWindowLongPtrW(window,GWLP_USERDATA));
        if(slot)*slot=nullptr;
        SetWindowLongPtrW(window,GWLP_USERDATA,0);
    }
    return DefWindowProcW(window,message,word,parameter);
}
}
static void* CreateGlassInternal(HWND host,uint32_t flags,ULONG_PTR expectedIdentity){
    if(flags&~LiqvessaGlassCreateChildPresenter)return nullptr;
    LiqvessaDpiContext physicalPixels;
    DWORD pid{};GetWindowThreadProcessId(host,&pid);if(pid!=GetCurrentProcessId()||GetAncestor(host,GA_ROOT)!=host)return nullptr;
    if(LiqvessaRemoteAccessPresent()&&!LiqvessaDiagnosticCapture(host))return nullptr;
    auto instance=std::make_unique<GlassInstance>();instance->host=host;instance->childPresenter=(flags&LiqvessaGlassCreateChildPresenter)!=0;instance->expectedIdentity=expectedIdentity;
    if(!instance->BindingCurrent())return nullptr;
    instance->hostCookie=AcquireHost(host);if(!instance->hostCookie)return nullptr;
    instance->affinityOwned=true;
    if(!instance->BindingCurrent())return nullptr;
    HMODULE module{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&CreateGlassInternal),&module);
    // Legacy/readback callers retain an unowned top-level popup. Child mode
    // inherits host motion; the composition target still belongs to our worker.
    WNDCLASSW wc{};wc.lpfnWndProc=instance->childPresenter?ChildPresenterProc:DefWindowProcW;wc.hInstance=module;
    wc.lpszClassName=instance->childPresenter?L"Liqvessa.GlassChildWorker.1":L"Liqvessa.GlassWorker.3";RegisterClassW(&wc);
    RECT r{};GetWindowRect(host,&r);
    DWORD extended=WS_EX_NOACTIVATE|WS_EX_TRANSPARENT|WS_EX_NOREDIRECTIONBITMAP;
    extended|=instance->childPresenter?WS_EX_NOPARENTNOTIFY:WS_EX_TOOLWINDOW;
    instance->lab.window=CreateWindowExW(extended,wc.lpszClassName,L"Liqvessa glass background",
        (instance->childPresenter?WS_CHILD:WS_POPUP)|WS_DISABLED,
        instance->childPresenter?0:r.left,instance->childPresenter?0:r.top,32,32,
        instance->childPresenter?host:nullptr,nullptr,module,
        instance->childPresenter?&instance->lab.window:nullptr);
    if(!instance->lab.window||!instance->BindingCurrent())return nullptr;
    DWORD noFrame=DWMNCRP_DISABLED,noBorder=0xfffffffeu,noSystemCorner=1;
    DwmSetWindowAttribute(instance->lab.window,2,&noFrame,4);
    DwmSetWindowAttribute(instance->lab.window,34,&noBorder,4);
    DwmSetWindowAttribute(instance->lab.window,33,&noSystemCorner,4);
    // Affinity is top-level only: a child is protected by the unchanged host lease.
    if(!instance->childPresenter&&!SetWindowDisplayAffinity(instance->lab.window,0x11))return nullptr;
    try{instance->lab.selfTest=true;instance->lab.genericSurface=true;instance->lab.Initialize();instance->lab.live=true;
        if(!instance->BindingCurrent())return nullptr;
        {std::lock_guard lock(captureMutex);++processCapture.users;instance->captureUser=true;}
        return instance.release();}catch(...){return nullptr;}
}
extern "C" __declspec(dllexport) void* __cdecl LiqvessaGlassCreateBound(HWND host,uint32_t flags,ULONG_PTR expectedIdentity){return expectedIdentity?CreateGlassInternal(host,flags,expectedIdentity):nullptr;}
extern "C" __declspec(dllexport) void* __cdecl LiqvessaGlassCreateForHost(HWND host,uint32_t flags){return CreateGlassInternal(host,flags,0);}
extern "C" __declspec(dllexport) void* __cdecl LiqvessaGlassCreate(HWND host){return CreateGlassInternal(host,0,0);}
int RenderGlass(void* value,RECT area,const LiqvessaGlassOptions* options,unsigned char* destination,uint32_t capacity,bool present){
    LiqvessaDpiContext physicalPixels;
    auto instance=static_cast<GlassInstance*>(value);
    if(!instance||instance->ownerThread!=GetCurrentThreadId())return -1;
    return LiqvessaGpuCapture::RenderWithFallback([&]()->int{
    if(!instance->BindingCurrent())return -3;
    instance->RestoreSnapshot();
    if(instance->childPresenter&&!instance->lab.window)return -5;
    if(instance->snapshotFailed)return -8;
    if(LiqvessaRemoteAccessPresent()&&!LiqvessaDiagnosticCapture(instance->host))return -4;
    const int64_t requestedWidth=int64_t(area.right)-area.left,requestedHeight=int64_t(area.bottom)-area.top;
    if(!options||options->size!=sizeof(*options)||(!destination&&!present)||requestedWidth<1||requestedHeight<1||requestedWidth>8192||requestedHeight>8192||(!present&&uint64_t(requestedWidth)*requestedHeight*4>capacity))return -1;
    const int width=int(requestedWidth),height=int(requestedHeight);
    if(!HostLeaseUsable(instance->host,instance->hostCookie))return -3;
    if((options->regular&~(LiqvessaGlassRegular|LiqvessaGlassZeroTintMenuContrast))!=0||!std::isfinite(options->refraction)||!std::isfinite(options->blur)||!std::isfinite(options->radius)||!std::isfinite(options->tint)||!std::isfinite(options->dpi))return -1;
    if(present&&(!IsWindowVisible(instance->host)||IsIconic(instance->host)))return 1;
    if(instance->snapshotUntil!=Clock::time_point{}&&instance->snapshotMode==2){instance->ClearHostRoot();return 0;}
    auto& lab=instance->lab;
        bool resized=lab.width!=width||lab.height!=height;
        // Keep the previous frame at its previous position until the new buffer
        // has been drawn. Sampling coordinates must come from this render's
        // requested area, independently of the presenter's current HWND pose.
        if(resized){
            if(!SetWindowPos(lab.window,nullptr,0,0,width,height,SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE))return -5;
            instance->readback.Reset();lab.Resize();
        }
        lab.sampleOrigin={area.left,area.top};lab.sampleOriginKnown=true;
        lab.scale=std::clamp(options->dpi/96.f,.5f,4.f);lab.settings.lens=std::clamp(options->refraction,0.f,48.f);lab.settings.blur=std::clamp(options->blur,0.f,30.f);lab.settings.radius=std::clamp(options->radius,0.f,100.f);lab.settings.tint=std::clamp(options->tint,0.f,1.f);lab.settings.regular=(options->regular&LiqvessaGlassRegular)!=0;lab.zeroTintMenuContrast=(options->regular&LiqvessaGlassZeroTintMenuContrast)!=0;lab.surfaceColor=options->color;
        POINT pointer{};if(GetCursorPos(&pointer)){lab.pointerX=(pointer.x-area.left)/lab.scale;lab.pointerY=(pointer.y-area.top)/lab.scale;}
        {
            std::lock_guard lock(captureMutex);if(!processCapture.Update(lab)||!processCapture.capture.ReadyFor(area))return 1;
            if(instance->captureGeneration!=processCapture.generation){
                instance->sharedInput.Reset();instance->sharedGate.Reset();Check(lab.device->OpenSharedResource(processCapture.handle,IID_PPV_ARGS(&instance->sharedInput)),"Open process capture");Check(instance->sharedInput.As(&instance->sharedGate),"Capture reader synchronization");
                instance->captureGeneration=processCapture.generation;
            }
            RECT roi=area;InflateRect(&roi,int(160*lab.scale),int(160*lab.scale));RECT clipped{};if(!IntersectRect(&clipped,&roi,&processCapture.capture.bounds))return 1;roi=clipped;
            D3D11_TEXTURE2D_DESC current{};if(lab.desktopTexture)lab.desktopTexture->GetDesc(&current);
            if(!lab.desktopTexture||current.Width!=UINT(roi.right-roi.left)||current.Height!=UINT(roi.bottom-roi.top)){
                lab.desktopView.Reset();lab.desktopTexture.Reset();D3D11_TEXTURE2D_DESC td{};instance->sharedInput->GetDesc(&td);td.Width=roi.right-roi.left;td.Height=roi.bottom-roi.top;td.MipLevels=0;td.MiscFlags=D3D11_RESOURCE_MISC_GENERATE_MIPS;Check(lab.device->CreateTexture2D(&td,nullptr,&lab.desktopTexture),"Surface capture mip texture");Check(lab.device->CreateShaderResourceView(lab.desktopTexture.Get(),nullptr,&lab.desktopView),"Surface capture view");
            }
            if(instance->sharedGate->AcquireSync(0,0)!=S_OK)return 1;
            D3D11_BOX region{UINT(roi.left-processCapture.capture.bounds.left),UINT(roi.top-processCapture.capture.bounds.top),0,UINT(roi.right-processCapture.capture.bounds.left),UINT(roi.bottom-processCapture.capture.bounds.top),1};
            lab.context->CopySubresourceRegion(lab.desktopTexture.Get(),0,0,0,0,instance->sharedInput.Get(),0,&region);lab.context->Flush();Check(instance->sharedGate->ReleaseSync(0),"Release capture reader");lab.context->GenerateMips(lab.desktopView.Get());
            lab.desktopCapture.readyBounds={};unsigned available=0;
            for(auto r:processCapture.capture.readyBounds)if(r[2]>r[0]){RECT global{LONG(r[0])+processCapture.capture.bounds.left,LONG(r[1])+processCapture.capture.bounds.top,LONG(r[2])+processCapture.capture.bounds.left,LONG(r[3])+processCapture.capture.bounds.top};RECT cut{};if(IntersectRect(&cut,&global,&roi))lab.desktopCapture.readyBounds[available++]={float(cut.left-roi.left),float(cut.top-roi.top),float(cut.right-roi.left),float(cut.bottom-roi.top)};}
            lab.monitor.DesktopCoordinates=roi;lab.captureWidth=roi.right-roi.left;lab.captureHeight=roi.bottom-roi.top;
        }
        if(!instance->PublicationCurrent())return -3;
        if(instance->snapshotUntil!=Clock::time_point{}&&instance->snapshotMode==1){float zero[4]{};lab.context->ClearRenderTargetView(lab.renderTarget.Get(),zero);}else lab.Shader();
        if(present){
            if(!instance->PublicationCurrent())return -3;
            instance->AttachHostRoot();
            // Clip the native presenter as well as its visual: the compositor's
            // HWND silhouette/shadow must not retain a rectangular outer shape.
            int radius=int(std::lround(std::clamp(lab.settings.radius*lab.scale,0.f,float(std::min(width,height))*.5f)));
            if(width!=instance->regionWidth||height!=instance->regionHeight||radius!=instance->regionRadius){
                HRGN region=radius?CreateRoundRectRgn(0,0,width+1,height+1,2*radius,2*radius):CreateRectRgn(0,0,width,height);
                if(!region)return -6;
                if(!SetWindowRgn(lab.window,region,FALSE)){DeleteObject(region);return -6;}
                instance->regionWidth=width;instance->regionHeight=height;instance->regionRadius=radius;
            }
            Check(lab.visual->SetOffsetX(0.f),"Native background x");Check(lab.visual->SetOffsetY(0.f),"Native background y");
            {
                // Capture mutex has already been released. Serialize GPU
                // submission with host-lease faulting, not with window calls.
                std::lock_guard publication(hostMutex);
                if(!instance->BindingCurrent()||!HostLeaseUsableLocked(instance->host,instance->hostCookie))return -3;
                Check(lab.swap->Present(0,0),"Native background present");Check(lab.composition->Commit(),"Native background commit");
            }
            if(!instance->PublicationCurrent())return -3;
            if(instance->childPresenter){
                RECT client{};if(!GetWindowRect(lab.window,&client))return -5;
                MapWindowPoints(nullptr,instance->host,reinterpret_cast<POINT*>(&client),2);
                // No positional follow on a stable child: parent motion already
                // moves it atomically. Repair only visibility, bounds or Z order.
                if(client.left||client.top||client.right!=width||client.bottom!=height||
                   !(GetWindowLongPtrW(lab.window,GWL_STYLE)&WS_VISIBLE)||GetWindow(lab.window,GW_HWNDNEXT)){
                    if(!SetWindowPos(lab.window,HWND_BOTTOM,0,0,width,height,SWP_NOACTIVATE|SWP_SHOWWINDOW|SWP_NOOWNERZORDER|SWP_DEFERERASE))return -5;
                }
            }else if(!SetWindowPos(lab.window,instance->host,area.left,area.top,width,height,SWP_NOACTIVATE|SWP_SHOWWINDOW|SWP_NOOWNERZORDER|SWP_DEFERERASE))return -5;
            if(!instance->PublicationCurrent())return -3;
            return 0;
        }
        ComPtr<ID3D11Texture2D> back;Check(lab.swap->GetBuffer(0,IID_PPV_ARGS(&back)),"Glass surface buffer");
        if(!instance->readback){D3D11_TEXTURE2D_DESC td{};back->GetDesc(&td);td.Usage=D3D11_USAGE_STAGING;td.BindFlags=td.MiscFlags=0;td.CPUAccessFlags=D3D11_CPU_ACCESS_READ;Check(lab.device->CreateTexture2D(&td,nullptr,&instance->readback),"Glass surface readback");}
        lab.context->CopyResource(instance->readback.Get(),back.Get());D3D11_MAPPED_SUBRESOURCE mapped{};Check(lab.context->Map(instance->readback.Get(),0,D3D11_MAP_READ,0,&mapped),"Glass surface pixels");
        for(int y=0;y<height;++y)memcpy(destination+size_t(y)*width*4,static_cast<unsigned char*>(mapped.pData)+size_t(y)*mapped.RowPitch,size_t(width)*4);
        lab.context->Unmap(instance->readback.Get(),0);if(!instance->PublicationCurrent())return -3;return 0;
    },[&]{return instance->ClearHostRoot();});
}
// Bounded diagnostic only: freeze desktop sampling BEFORE allowing a snapshot.
// Live rendering resumes automatically; this is not a remote-access mode.
extern "C" __declspec(dllexport) int __cdecl LiqvessaGlassFreezeFrame(void* value,uint32_t milliseconds){
 unsigned mode=milliseconds>>16;milliseconds&=0xffffu;if(mode>2)return -1;
 auto instance=static_cast<GlassInstance*>(value);if(!instance||instance->ownerThread!=GetCurrentThreadId()||milliseconds<500||milliseconds>5000||!instance->presented)return -1;
 if(!instance->BindingCurrent()||!HostLeaseUsable(instance->host,instance->hostCookie))return -3;
 instance->RestoreSnapshot();if(instance->snapshotFailed)return -8;
 std::lock_guard lock(captureMutex);if(!processCapture.capture.Ready())return 1;
 if(instance->snapshotUntil==Clock::time_point{}){if(!GetWindowDisplayAffinity(instance->host,&instance->snapshotHostAffinity)||(!instance->childPresenter&&!GetWindowDisplayAffinity(instance->lab.window,&instance->snapshotWorkerAffinity)))return -2;}
 auto until=Clock::now()+std::chrono::milliseconds(milliseconds);processCapture.frozenUntil=std::max(processCapture.frozenUntil,until);
 if(!SetWindowDisplayAffinity(instance->host,0))return -2;
 if(!instance->childPresenter&&!SetWindowDisplayAffinity(instance->lab.window,0)){instance->snapshotFailed=!SetWindowDisplayAffinity(instance->host,0x11);return -2;}
 instance->snapshotUntil=until;instance->snapshotMode=mode;return 0;
}
extern "C" __declspec(dllexport) int __cdecl LiqvessaGlassRender(void* value,RECT area,const LiqvessaGlassOptions* options,unsigned char* destination,uint32_t capacity){return RenderGlass(value,area,options,destination,capacity,false);}
extern "C" __declspec(dllexport) int __cdecl LiqvessaGlassPresent(void* value,RECT area,const LiqvessaGlassOptions* options){return RenderGlass(value,area,options,nullptr,0,true);}
extern "C" __declspec(dllexport) int __cdecl LiqvessaGlassSetPane(void* value,RECT pane){auto instance=static_cast<GlassInstance*>(value);if(!instance||instance->ownerThread!=GetCurrentThreadId())return -1;instance->lab.navigation=pane;return 0;}
extern "C" __declspec(dllexport) void __cdecl LiqvessaGlassDestroy(void* value){auto instance=static_cast<GlassInstance*>(value);if(instance&&instance->ownerThread==GetCurrentThreadId())delete instance;}
extern "C" __declspec(dllexport) int __cdecl LiqvessaGlassTestXaml(IInspectable* target){if(!target)return -100;try{LiqvessaOptics::XamlGlass surface(target,true,nullptr);LiqvessaGlassOptions options;return surface.Update(options);}catch(...){return -101;}}
#endif
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,PWSTR,int show) {
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    struct Apartment {HRESULT hr=CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);~Apartment(){if(SUCCEEDED(hr))CoUninitialize();}} apartment;
    if(FAILED(apartment.hr))return 1;
    Lab lab;app=&lab;int count=0;auto args=CommandLineToArgvW(GetCommandLineW(),&count);bool test=false,live=false;
    int mode=-1,lens=-1,blur=-1;
    bool compile=false,benchmark=false;std::filesystem::path benchmarkPath;for(int i=1;i<count;i++){std::wstring option=args[i];if(option==L"--self-test"&&i+1<count){test=true;lab.selfTest=true;lab.report=args[++i];}else if(option==L"--live")live=true;else if(option==L"--allow-live-capture")lab.allowLiveCapture=true;else if(option==L"--compile-shaders")compile=true;else if(option==L"--benchmark"&&i+1<count){benchmark=true;lab.selfTest=true;benchmarkPath=args[++i];}
        else if(option==L"--mode"&&i+1<count){std::wstring value=args[++i];if(value!=L"clear"&&value!=L"regular")return 2;mode=value==L"regular"?1:0;}
        else if((option==L"--refraction"||option==L"--blur")&&i+1<count){wchar_t* end{};long value=wcstol(args[++i],&end,10);if(!end||*end||value<0||value>(option==L"--blur"?30:48))return 2;if(option==L"--blur")blur=int(value);else lens=int(value);}
    }LocalFree(args);
    if(compile){try{for(auto entry:{L"VS",L"PS",L"LumaPS",L"ScenePS"}){std::string name;for(auto p=entry;*p;p++)name+=char(*p);ComPtr<ID3DBlob> blob,errors;HRESULT hr=D3DCompileFromFile((Base()/L"Glass.hlsl").c_str(),nullptr,D3D_COMPILE_STANDARD_FILE_INCLUDE,name.c_str(),name=="VS"?"vs_5_0":"ps_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3|D3DCOMPILE_ENABLE_STRICTNESS,0,&blob,&errors);if(FAILED(hr))throw std::runtime_error(errors?static_cast<const char*>(errors->GetBufferPointer()):"Shader compile failed");Check(D3DWriteBlobToFile(blob.Get(),(Base()/(L"Glass."+std::wstring(entry)+L".cso")).c_str(),TRUE),"Save shader");}return 0;}catch(const std::exception& e){std::ofstream error(Base()/L"shader-build-error.txt");error<<e.what();return 1;}}
    try{if(!test)lab.Load();if(mode>=0)lab.settings.regular=mode!=0;if(lens>=0)lab.settings.lens=float(lens);if(blur>=0)lab.settings.blur=float(blur);WNDCLASSW wc{};wc.lpfnWndProc=WindowProc;wc.hInstance=instance;wc.lpszClassName=L"Liqvessa.MaterialLab.1";wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);wc.hIcon=LoadIconW(instance,MAKEINTRESOURCEW(101));RegisterClassW(&wc);
        lab.window=CreateWindowExW(WS_EX_NOREDIRECTIONBITMAP,wc.lpszClassName,L"Liqvessa Living Glass — Material Lab",WS_POPUP|WS_MINIMIZEBOX,150,100,960,620,nullptr,nullptr,instance,nullptr);
        if(!lab.window)throw std::runtime_error("CreateWindow failed");lab.Initialize();ShowWindow(lab.window,show);if(live)lab.ToggleCapture();
        if(test){lab.Tests();DestroyWindow(lab.window);return 0;}
        MSG msg{};bool running=true;auto nextFrame=Clock::now(),lastFrame=nextFrame;FrameTimer frameTimer;std::vector<double> intervals;double firstFrame=0;while(running){while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){if(msg.message==WM_QUIT){running=false;break;}TranslateMessage(&msg);DispatchMessageW(&msg);}if(!running)break;
            if(IsIconic(lab.window)||lab.paused){MsgWaitForMultipleObjectsEx(0,nullptr,100,QS_ALLINPUT,MWMO_INPUTAVAILABLE);nextFrame=Clock::now();continue;}
            auto now=Clock::now();if(now<nextFrame){frameTimer.Wait(nextFrame-now);continue;}
            nextFrame=now+std::chrono::microseconds(16667);lab.Render();auto end=Clock::now();if(!firstFrame)firstFrame=std::chrono::duration<double,std::milli>(end-lab.started).count();
            if(benchmark){if(lab.frames>30)intervals.push_back(std::chrono::duration<double,std::milli>(end-lastFrame).count());lastFrame=end;if(end-lab.started>=std::chrono::seconds(7)){std::sort(intervals.begin(),intervals.end());double median=intervals.empty()?0:intervals[intervals.size()/2],p95=intervals.empty()?0:intervals[size_t((intervals.size()-1)*.95)];std::ofstream output(benchmarkPath);output<<"{\n\"frames\": "<<lab.frames<<",\n\"firstPresentedFrameMs\": "<<firstFrame<<",\n\"medianFrameIntervalMs\": "<<median<<",\n\"p95FrameIntervalMs\": "<<p95<<",\n\"liveCaptureFrames\": "<<lab.captured<<",\n\"captureRecoveries\": "<<lab.recoveries<<",\n\"samples\": "<<intervals.size()<<",\n\"desktopPixelsSaved\": false\n}\n";output.close();DestroyWindow(lab.window);}}}
        return int(msg.wParam);
    }catch(const std::exception& e){if(test||benchmark){std::ofstream error(std::filesystem::path((test?lab.report:benchmarkPath).wstring()+L".error.txt"));error<<e.what();}else MessageBoxA(lab.window,e.what(),"Liqvessa material error",MB_OK|MB_ICONERROR);return 1;}
}
