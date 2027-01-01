#pragma once
#include "XamlGlass.h"
#include <algorithm>

// ABI interfaces/slots are read from the installed Windows.UI(.Xaml).winmd.
// Clip a complete XAML frame once, not just its background brush. This leaves
// layout, hit testing and popup commands untouched, and retains the old clip.
namespace LiqvessaOptics {
struct Vector2 {float x{},y{};};
inline HRESULT MakeRoundedClip(IInspectable* compositor,Point offset,Point size,float radius,IInspectable** result){
    if(!compositor||!result||size.x<=0||size.y<=0)return E_INVALIDARG;*result=nullptr;
    ComPtr<IInspectable> factory5,factory6,rounded,geometry,geometric;
    HRESULT hr=compositor->QueryInterface(Id(L"{48ea31ad-7fcd-4076-a79c-90cc4b852c9b}"),reinterpret_cast<void**>(factory5.GetAddressOf()));
    if(SUCCEEDED(hr))hr=compositor->QueryInterface(Id(L"{7a38b2bd-cec8-4eeb-830f-d8d07aedebc3}"),reinterpret_cast<void**>(factory6.GetAddressOf()));
    using Create=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);
    if(SUCCEEDED(hr))hr=Method<Create>(factory5.Get(),20)(factory5.Get(),&rounded);
    using Pair=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,Vector2);
    radius=std::clamp(radius,0.f,std::min(size.x,size.y)*.5f);
    if(SUCCEEDED(hr))hr=Method<Pair>(rounded.Get(),7)(rounded.Get(),{radius,radius});
    if(SUCCEEDED(hr))hr=Method<Pair>(rounded.Get(),9)(rounded.Get(),{offset.x,offset.y});
    if(SUCCEEDED(hr))hr=Method<Pair>(rounded.Get(),11)(rounded.Get(),{size.x,size.y});
    if(SUCCEEDED(hr))hr=rounded->QueryInterface(Id(L"{e985217c-6a17-4207-abd8-5fd3dd612a9d}"),reinterpret_cast<void**>(geometry.GetAddressOf()));
    using FromGeometry=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*,IInspectable**);
    if(SUCCEEDED(hr))hr=Method<FromGeometry>(factory6.Get(),7)(factory6.Get(),geometry.Get(),&geometric);
    if(SUCCEEDED(hr))hr=geometric->QueryInterface(Id(L"{1ccd2a52-cfc7-4ace-9983-146bb8eb6a3c}"),reinterpret_cast<void**>(result));
    return hr;
}
class RoundedVisualClip {
    ComPtr<IInspectable> root,source,visual,original,assigned;
    bool captured=false;
    float oldRadius=-1;Point oldOffset{},oldSize{};
public:
    RoundedVisualClip(IInspectable* element,IInspectable* bounds):root(element),source(bounds){}
    HRESULT Update(float radius){
        using Getter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);
        using Setter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*);
        if(!visual){
            HSTRING runtime{};const wchar_t name[]=L"Windows.UI.Xaml.Hosting.ElementCompositionPreview";WindowsCreateString(name,UINT32(std::size(name)-1),&runtime);
            ComPtr<IInspectable> statics,ui;
            HRESULT hr=RoGetActivationFactory(runtime,Id(L"{08c92b38-ec99-4c55-bc85-a1c180b27646}"),reinterpret_cast<void**>(statics.GetAddressOf()));WindowsDeleteString(runtime);
            if(SUCCEEDED(hr))hr=root->QueryInterface(Id(L"{676d0be9-b65c-41c6-ba40-58cf87f201c1}"),reinterpret_cast<void**>(ui.GetAddressOf()));
            using GetVisual=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*,IInspectable**);
            if(SUCCEEDED(hr))hr=Method<GetVisual>(statics.Get(),6)(statics.Get(),ui.Get(),&visual);
            if(FAILED(hr))return hr;
        }
        if(!captured){HRESULT hr=Method<Getter>(visual.Get(),14)(visual.Get(),&original);if(FAILED(hr))return hr;captured=true;}
        ComPtr<IInspectable> framework,sourceUi,rootUi,transform,object,compositor;
        HRESULT hr=source->QueryInterface(Id(L"{a391d09b-4a99-4b7c-9d8d-6fa5d01f6fbf}"),reinterpret_cast<void**>(framework.GetAddressOf()));
        double width{},height{};using Double=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,double*);
        if(SUCCEEDED(hr))hr=Method<Double>(framework.Get(),13)(framework.Get(),&width);
        if(SUCCEEDED(hr))hr=Method<Double>(framework.Get(),14)(framework.Get(),&height);
        if(FAILED(hr)||!std::isfinite(width)||!std::isfinite(height)||width<1||height<1)return S_FALSE;
        hr=source->QueryInterface(Id(L"{676d0be9-b65c-41c6-ba40-58cf87f201c1}"),reinterpret_cast<void**>(sourceUi.GetAddressOf()));
        if(SUCCEEDED(hr))hr=root->QueryInterface(Id(L"{676d0be9-b65c-41c6-ba40-58cf87f201c1}"),reinterpret_cast<void**>(rootUi.GetAddressOf()));
        using Transform=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*,IInspectable**);
        if(SUCCEEDED(hr))hr=Method<Transform>(sourceUi.Get(),98)(sourceUi.Get(),rootUi.Get(),&transform);
        Point offset{};using TransformPoint=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,Point,Point*);
        if(SUCCEEDED(hr))hr=Method<TransformPoint>(transform.Get(),7)(transform.Get(),Point{},&offset);
        if(SUCCEEDED(hr)&&assigned&&oldRadius==radius&&oldOffset.x==offset.x&&oldOffset.y==offset.y&&oldSize.x==float(width)&&oldSize.y==float(height)){
            ComPtr<IInspectable> actual;hr=Method<Getter>(visual.Get(),14)(visual.Get(),&actual);if(SUCCEEDED(hr)&&actual.Get()==assigned.Get())return S_OK;
        }
        if(SUCCEEDED(hr))hr=visual->QueryInterface(Id(L"{bcb4ad45-7609-4550-934f-16002a68fded}"),reinterpret_cast<void**>(object.GetAddressOf()));
        if(SUCCEEDED(hr))hr=Method<Getter>(object.Get(),6)(object.Get(),&compositor);
        ComPtr<IInspectable> clip;if(SUCCEEDED(hr))hr=MakeRoundedClip(compositor.Get(),offset,{float(width),float(height)},radius,&clip);
        if(SUCCEEDED(hr))hr=Method<Setter>(visual.Get(),15)(visual.Get(),clip.Get());
        if(SUCCEEDED(hr)){assigned=clip;oldRadius=radius;oldOffset=offset;oldSize={float(width),float(height)};}
        return hr;
    }
    HRESULT Restore(){if(!captured)return S_OK;using Setter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*);HRESULT hr=Method<Setter>(visual.Get(),15)(visual.Get(),original.Get());if(SUCCEEDED(hr)){assigned.Reset();captured=false;}return hr;}
    ~RoundedVisualClip(){Restore();}
};
}
