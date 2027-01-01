#pragma once
#include "GlassSurface.h"
#include <wrl/client.h>
#include <roapi.h>
#include <winstring.h>
#include <cmath>
#include "DpiContext.h"

namespace LiqvessaOptics {
using Microsoft::WRL::ComPtr;
struct Point{float x{},y{};};struct ScreenPoint{int x{},y{};};
template<class F>F Method(IUnknown* object,int slot){return reinterpret_cast<F>((*reinterpret_cast<void***>(object))[slot]);}
inline IID Id(const wchar_t* value){IID id{};IIDFromString(value,&id);return id;}
inline float Dpi(HWND window){using F=UINT(WINAPI*)(HWND);static auto fn=reinterpret_cast<F>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));return fn?float(fn(window)):96.f;}
struct NativeIsland: IUnknown {virtual HRESULT STDMETHODCALLTYPE AttachToWindow(HWND)=0;virtual HRESULT STDMETHODCALLTYPE get_WindowHandle(HWND*)=0;};
struct ByteAccess: IUnknown {virtual HRESULT STDMETHODCALLTYPE Buffer(unsigned char**)=0;};
struct XamlReader: IInspectable {virtual HRESULT STDMETHODCALLTYPE Load(HSTRING,IInspectable**)=0;};
inline HWND Island(IInspectable* source){ComPtr<NativeIsland> island;HWND result{};if(source&&SUCCEEDED(source->QueryInterface(Id(L"{3CBCF1BF-2F76-4E9C-96AB-E84B37972554}"),reinterpret_cast<void**>(island.GetAddressOf()))))island->get_WindowHandle(&result);return result;}
inline HWND ThreadHost(){HWND result{};EnumThreadWindows(GetCurrentThreadId(),[](HWND window,LPARAM data)->BOOL{wchar_t name[128]{};GetClassNameW(window,name,128);if(!wcscmp(name,L"Windows.UI.Core.CoreWindow")||!wcscmp(name,L"CabinetWClass")){*reinterpret_cast<HWND*>(data)=window;return FALSE;}return TRUE;},reinterpret_cast<LPARAM>(&result));return result;}
class XamlGlass {
    bool modern;
    HWND island{},host{},surfaceHost{};
    ComPtr<IInspectable> element,framework,ui,brush,imageBrush,bitmap;
    std::unique_ptr<GlassSurface> surface;
    IID frameworkId,uiId,brushId,imageId,bitmapId,factoryId,sourceId;
    int bitmapWidth{},bitmapHeight{};
    bool cleared=false;
public:
    int status=1;
    bool visible=false;
    bool visibilityKnown=false;
    XamlGlass(IInspectable* value,bool winui,HWND nativeIsland):modern(winui),island(nativeIsland),element(value){
        frameworkId=Id(winui?L"{fe08f13d-dc6a-5495-ad44-c2d8d21863b0}":L"{a391d09b-4a99-4b7c-9d8d-6fa5d01f6fbf}");
        uiId=Id(winui?L"{c3c01020-320c-5cf6-9d24-d396bbfa4d8b}":L"{676d0be9-b65c-41c6-ba40-58cf87f201c1}");
        brushId=Id(winui?L"{2de3cb83-1329-5679-88f8-c822bc5442cb}":L"{8806a321-1e06-422c-a1cc-01696559e021}");
        imageId=Id(winui?L"{edcd91a3-a868-5ba6-9489-5b12b4c29d85}":L"{9fd11377-c12a-4493-bf7d-f3a8ad74b554}");
        bitmapId=Id(winui?L"{78c824a9-0e43-5f1e-93bc-d046cca82b7e}":L"{bf0b7e6f-df7c-4a85-8413-a1216285835c}");
        factoryId=Id(winui?L"{26e861d9-b080-512b-96c4-80050e7e08d1}":L"{5563ebb1-3ef2-42c5-9c6d-1cf5dcc041ff}");
        sourceId=Id(winui?L"{6c2038f6-d6d5-55e9-9b9e-082f12dbff60}":L"{737ef309-ea41-4d96-a71c-98e98efcab07}");
        value->QueryInterface(frameworkId,reinterpret_cast<void**>(framework.GetAddressOf()));value->QueryInterface(uiId,reinterpret_cast<void**>(ui.GetAddressOf()));
        HSTRING runtime{},markup{};std::wstring name=winui?L"Microsoft.UI.Xaml.Markup.XamlReader":L"Windows.UI.Xaml.Markup.XamlReader";WindowsCreateString(name.c_str(),UINT32(name.size()),&runtime);
        const std::wstring text=L"<ImageBrush xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Stretch=\"Fill\"/>";WindowsCreateString(text.c_str(),UINT32(text.size()),&markup);
        ComPtr<XamlReader> reader;HRESULT hr=RoGetActivationFactory(runtime,Id(winui?L"{82a4cd9e-435e-5aeb-8c4f-300cece45cae}":L"{9891c6bd-534f-4955-b85a-8a8dc0dca602}"),reinterpret_cast<void**>(reader.GetAddressOf()));
        ComPtr<IInspectable> created;if(SUCCEEDED(hr))hr=reader->Load(markup,&created);WindowsDeleteString(runtime);WindowsDeleteString(markup);
        if(SUCCEEDED(hr)){created->QueryInterface(brushId,reinterpret_cast<void**>(brush.GetAddressOf()));created->QueryInterface(imageId,reinterpret_cast<void**>(imageBrush.GetAddressOf()));}
        if(!framework)status=-201;else if(!ui)status=-202;else if(!brush)status=-203;else if(!imageBrush)status=-204;
    }
    IInspectable* Brush()const{return brush.Get();}
    bool Bounds(RECT& area,float& dpi){
        LiqvessaDpiContext physicalPixels;
        if(!framework||!ui)return false;
        double width{},height{};using Double=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,double*);
        if(FAILED(Method<Double>(framework.Get(),13)(framework.Get(),&width))||FAILED(Method<Double>(framework.Get(),14)(framework.Get(),&height))||!std::isfinite(width)||!std::isfinite(height))return false;
        if(width<1||height<1){visibilityKnown=true;visible=false;return false;}
        ComPtr<IInspectable> transform;using ToVisual=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*,IInspectable**);
        if(FAILED(Method<ToVisual>(ui.Get(),modern?217:98)(ui.Get(),nullptr,&transform)))return false;
        Point local{};using Transform=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,Point,Point*);
        if(FAILED(Method<Transform>(transform.Get(),7)(transform.Get(),Point{},&local)))return false;
        ScreenPoint screen{};
        if(modern){
            ComPtr<IInspectable> root,environmentRoot,environment,converterRoot,converter;using Getter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);
            if(FAILED(Method<Getter>(ui.Get(),109)(ui.Get(),&root)))return false;
            if(FAILED(root->QueryInterface(Id(L"{bdee0f42-71cb-50c5-829b-4614d98c5794}"),reinterpret_cast<void**>(environmentRoot.GetAddressOf())))||FAILED(Method<Getter>(environmentRoot.Get(),6)(environmentRoot.Get(),&environment)))return false;
            uint64_t id{};using WindowId=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,uint64_t*);
            if(FAILED(Method<WindowId>(environment.Get(),6)(environment.Get(),&id)))return false;
            auto runtime=GetModuleHandleW(L"Microsoft.Internal.FrameworkUdk.dll");using Native=HRESULT(WINAPI*)(uint64_t,HWND*);auto get=runtime?reinterpret_cast<Native>(GetProcAddress(runtime,"Windowing_GetWindowFromWindowId")):nullptr;
            if(!get||FAILED(get(id,&host)))return false;host=GetAncestor(host,GA_ROOT);
            if(FAILED(root->QueryInterface(Id(L"{b71dbf3b-2e0f-5de0-ac68-f0c1f65114c8}"),reinterpret_cast<void**>(converterRoot.GetAddressOf())))||FAILED(Method<Getter>(converterRoot.Get(),6)(converterRoot.Get(),&converter)))return false;
            using Convert=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,Point,ScreenPoint*);if(FAILED(Method<Convert>(converter.Get(),6)(converter.Get(),local,&screen)))return false;
            if(FAILED(Method<Double>(root.Get(),8)(root.Get(),&widthScale)))return false;dpi=float(widthScale*96);
        }else{if(!island)island=ThreadHost();if(!island)return false;host=GetAncestor(island,GA_ROOT);POINT origin{};if(!ClientToScreen(island,&origin))return false;dpi=Dpi(island);screen={origin.x+int(std::lround(local.x*dpi/96)),origin.y+int(std::lround(local.y*dpi/96))};}
        if(!IsWindow(host)||!std::isfinite(dpi)||dpi<48||dpi>384)return false;
        area={screen.x,screen.y,screen.x+int(std::ceil(width*dpi/96)),screen.y+int(std::ceil(height*dpi/96))};
        return area.right-area.left<=8192&&area.bottom-area.top<=8192;
    }
    double widthScale=1;
    int Update(LiqvessaGlassOptions options){
        visible=false;visibilityKnown=false;
        if(!brush||!imageBrush)return status;
        RECT area{};float dpi{};if(!Bounds(area,dpi)){ClearBitmap();return status=1;}
        visible=IsWindowVisible(host)&&!IsIconic(host);visibilityKnown=true;
        if(!visible){ClearBitmap();return status=1;}
        if(!surface||surfaceHost!=host){surface.reset();surface=std::make_unique<GlassSurface>(host);surfaceHost=host;}
        options.dpi=dpi;int result=surface->Update(area,options);if(result!=0){ClearBitmap();return status=result;}
        int width=surface->width,height=surface->height;
        using Getter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);
        if(!bitmap||width!=bitmapWidth||height!=bitmapHeight){
            HSTRING runtime{};std::wstring name=modern?L"Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap":L"Windows.UI.Xaml.Media.Imaging.WriteableBitmap";WindowsCreateString(name.c_str(),UINT32(name.size()),&runtime);
            ComPtr<IInspectable> factory;HRESULT hr=RoGetActivationFactory(runtime,factoryId,reinterpret_cast<void**>(factory.GetAddressOf()));WindowsDeleteString(runtime);if(FAILED(hr))return status=-21;
            using Create=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,int,int,IInspectable**);bitmap.Reset();if(FAILED(Method<Create>(factory.Get(),6)(factory.Get(),width,height,&bitmap)))return status=-22;
            ComPtr<IInspectable> source;if(FAILED(bitmap->QueryInterface(sourceId,reinterpret_cast<void**>(source.GetAddressOf()))))return status=-23;
            using Setter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable*);if(FAILED(Method<Setter>(imageBrush.Get(),7)(imageBrush.Get(),source.Get())))return status=-24;
            bitmapWidth=width;bitmapHeight=height;
        }
        ComPtr<IInspectable> buffer;if(FAILED(Method<Getter>(bitmap.Get(),6)(bitmap.Get(),&buffer)))return status=-25;
        ComPtr<ByteAccess> bytes;if(FAILED(buffer->QueryInterface(Id(L"{905a0fef-bc53-11df-8c49-001e4fc686da}"),reinterpret_cast<void**>(bytes.GetAddressOf()))))return status=-26;
        unsigned char* data{};if(FAILED(bytes->Buffer(&data)))return status=-27;
        uint32_t capacity{};using Capacity=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,uint32_t*);if(FAILED(Method<Capacity>(buffer.Get(),6)(buffer.Get(),&capacity))||capacity<surface->pixels.size())return status=-28;
        memcpy(data,surface->pixels.data(),surface->pixels.size());cleared=false;using Invalidate=HRESULT(STDMETHODCALLTYPE*)(IInspectable*);return status=SUCCEEDED(Method<Invalidate>(bitmap.Get(),7)(bitmap.Get()))?0:-29;
    }
    void ClearBitmap(){
        if(!bitmap||cleared)return;
        ComPtr<IInspectable> buffer;using Getter=HRESULT(STDMETHODCALLTYPE*)(IInspectable*,IInspectable**);
        if(FAILED(Method<Getter>(bitmap.Get(),6)(bitmap.Get(),&buffer)))return;
        ComPtr<ByteAccess> bytes;if(FAILED(buffer->QueryInterface(Id(L"{905a0fef-bc53-11df-8c49-001e4fc686da}"),reinterpret_cast<void**>(bytes.GetAddressOf()))))return;
        unsigned char* data{};if(FAILED(bytes->Buffer(&data)))return;memset(data,0,size_t(bitmapWidth)*bitmapHeight*4);using Invalidate=HRESULT(STDMETHODCALLTYPE*)(IInspectable*);Method<Invalidate>(bitmap.Get(),7)(bitmap.Get());cleared=true;
    }
};
}
