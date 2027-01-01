#pragma once
#include <algorithm>
#include <memory>
#include <windows.h>
#include <dwmapi.h>
#include "DpiContext.h"
#include "ExplorerContour.h"
#include "RoundedVisualClip.h"
#include <roapi.h>
#include <winstring.h>
#include <windows.ui.composition.h>
#include <dispatcherqueue.h>
#include <wrl/client.h>

// The blur belongs to our own input-transparent window immediately behind
// Explorer. No composition visual covers GDI text or native caption buttons.
// No foreign accent policy is changed (Windows cannot read it back reliably).
namespace LiqvessaSystemGlass {
inline constexpr wchar_t readyProperty[]=L"Liqvessa.SystemGlass.83";
namespace C=ABI::Windows::UI::Composition;
using Microsoft::WRL::ComPtr;
struct DesktopInterop:IUnknown {virtual HRESULT STDMETHODCALLTYPE CreateDesktopWindowTarget(HWND,BOOL,IInspectable**)=0;virtual HRESULT STDMETHODCALLTYPE EnsureOnThread(DWORD)=0;};
struct HostFactory:IInspectable {virtual HRESULT STDMETHODCALLTYPE CreateHostBackdropBrush(IInspectable**)=0;};
inline const IID desktopIid={0x29e691fa,0x4567,0x4dca,{0xb3,0x19,0xd0,0xf2,0x07,0xeb,0x68,0x07}};
inline const IID hostIid={0xc9dd8ef0,0x6eb1,0x4e3c,{0xa6,0x58,0x67,0x5d,0x9c,0x64,0xd4,0xab}};
struct ThreadContext {
    ComPtr<C::ICompositor> compositor;
    ComPtr<ABI::Windows::System::IDispatcherQueueController> ownedQueue;
    HRESULT Initialize(){
        if(compositor)return S_OK;
        HRESULT hr=RoInitialize(RO_INIT_SINGLETHREADED);if(FAILED(hr)&&hr!=RPC_E_CHANGED_MODE)return hr;
        HSTRING runtime{};ComPtr<ABI::Windows::System::IDispatcherQueueStatics> factory;ComPtr<ABI::Windows::System::IDispatcherQueue> queue;
        WindowsCreateString(L"Windows.System.DispatcherQueue",30,&runtime);
        hr=RoGetActivationFactory(runtime,__uuidof(ABI::Windows::System::IDispatcherQueueStatics),reinterpret_cast<void**>(factory.GetAddressOf()));WindowsDeleteString(runtime);
        if(SUCCEEDED(hr))hr=factory->GetForCurrentThread(&queue);
        if(SUCCEEDED(hr)&&!queue){DispatcherQueueOptions options{sizeof(options),DQTYPE_THREAD_CURRENT,DQTAT_COM_STA};hr=CreateDispatcherQueueController(options,&ownedQueue);}
        if(FAILED(hr))return hr;
        WindowsCreateString(L"Windows.UI.Composition.Compositor",33,&runtime);ComPtr<IInspectable> object;
        hr=RoActivateInstance(runtime,&object);WindowsDeleteString(runtime);if(SUCCEEDED(hr))hr=object.As(&compositor);return hr;
    }
};
// Shell modules stay loaded; never release their dispatcher from DllMain.
inline ThreadContext& Context(){static thread_local auto context=new ThreadContext;return *context;}
class Surface {
    ComPtr<C::ICompositionTarget> target;
    ComPtr<C::IContainerVisual> container;
    ComPtr<C::IVisual> root,backVisual,tintVisual;
    ComPtr<C::ISpriteVisual> backdrop,tint;
    ComPtr<C::ICompositionColorBrush> colorBrush;
    LONG clipWidth{},clipHeight{};int clipRadius=-1;
public:
    HRESULT Initialize(HWND window){
        auto& context=Context();HRESULT hr=context.Initialize();ComPtr<DesktopInterop> interop;ComPtr<IInspectable> desktop;
        if(SUCCEEDED(hr))hr=context.compositor->QueryInterface(desktopIid,reinterpret_cast<void**>(interop.GetAddressOf()));
        if(SUCCEEDED(hr))hr=interop->CreateDesktopWindowTarget(window,FALSE,&desktop);
        if(SUCCEEDED(hr))hr=desktop.As(&target);
        if(SUCCEEDED(hr))hr=context.compositor->CreateContainerVisual(&container);
        if(SUCCEEDED(hr))hr=container.As(&root);
        if(SUCCEEDED(hr))hr=context.compositor->CreateSpriteVisual(&backdrop);
        if(SUCCEEDED(hr))hr=backdrop.As(&backVisual);
        ComPtr<HostFactory> factory;ComPtr<IInspectable> brushObject;ComPtr<C::ICompositionBrush> brush;
        if(SUCCEEDED(hr))hr=context.compositor->QueryInterface(hostIid,reinterpret_cast<void**>(factory.GetAddressOf()));
        if(SUCCEEDED(hr))hr=factory->CreateHostBackdropBrush(&brushObject);
        if(SUCCEEDED(hr))hr=brushObject.As(&brush);
        if(SUCCEEDED(hr))hr=backdrop->put_Brush(brush.Get());
        if(SUCCEEDED(hr))hr=context.compositor->CreateSpriteVisual(&tint);
        if(SUCCEEDED(hr))hr=tint.As(&tintVisual);
        if(SUCCEEDED(hr))hr=context.compositor->CreateColorBrush(&colorBrush);
        if(SUCCEEDED(hr))hr=colorBrush.As(&brush);
        if(SUCCEEDED(hr))hr=tint->put_Brush(brush.Get());
        ComPtr<C::IVisualCollection> children;if(SUCCEEDED(hr))hr=container->get_Children(&children);
        if(SUCCEEDED(hr))hr=children->InsertAtBottom(backVisual.Get());if(SUCCEEDED(hr))hr=children->InsertAtTop(tintVisual.Get());
        if(SUCCEEDED(hr))hr=target->put_Root(root.Get());return hr;
    }
    HRESULT Resize(LONG width,LONG height,int radius){if(!root)return E_UNEXPECTED;ABI::Windows::Foundation::Numerics::Vector2 size{float(width),float(height)};
        HRESULT hr=root->put_Size(size);if(SUCCEEDED(hr))hr=backVisual->put_Size(size);if(SUCCEEDED(hr))hr=tintVisual->put_Size(size);
        if(SUCCEEDED(hr)&&(width!=clipWidth||height!=clipHeight||radius!=clipRadius)){
            ComPtr<IInspectable> compositor,object;ComPtr<C::ICompositionClip> clip;
            hr=Context().compositor.As(&compositor);
            if(SUCCEEDED(hr))hr=LiqvessaOptics::MakeRoundedClip(compositor.Get(),{0,0},{float(width),float(height)},float(radius),&object);
            if(SUCCEEDED(hr))hr=object.As(&clip);if(SUCCEEDED(hr))hr=root->put_Clip(clip.Get());
            if(SUCCEEDED(hr)){clipWidth=width;clipHeight=height;clipRadius=radius;}
        }return hr;}
    HRESULT Tint(unsigned color,unsigned opacity,bool /*regular*/){unsigned a=std::min(opacity,100u)*255/100;
        ABI::Windows::UI::Color value{static_cast<BYTE>(a),static_cast<BYTE>(color>>16),static_cast<BYTE>(color>>8),static_cast<BYTE>(color)};return colorBrush?colorBrush->put_Color(value):E_UNEXPECTED;}
    unsigned TintAlpha()const{ABI::Windows::UI::Color value{};return colorBrush&&SUCCEEDED(colorBrush->get_Color(&value))?value.A:999;}
    ~Surface(){if(target)target->put_Root(nullptr);}
};
inline LRESULT CALLBACK LayerProcedure(HWND window,UINT message,WPARAM word,LPARAM parameter){
    if(message==WM_NCHITTEST)return HTTRANSPARENT;
    if(message==WM_ERASEBKGND)return 1;
    if(message==WM_PAINT){PAINTSTRUCT paint{};auto dc=BeginPaint(window,&paint);FillRect(dc,&paint.rcPaint,static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH)));EndPaint(window,&paint);return 0;}
    return DefWindowProcW(window,message,word,parameter);
}
class Background {
    HWND host{},layer{};
    unsigned oldColor=~0u,oldOpacity=~0u;bool oldRegular{};
    RECT oldBounds{};int oldRadius=-1;std::unique_ptr<Surface> surface;
public:
    HRESULT Resize(){
        if(!IsWindow(host)||!IsWindow(layer))return E_UNEXPECTED;
        LiqvessaDpiContext physicalPixels;
        if(!IsWindowVisible(host)||IsIconic(host)){ShowWindow(layer,SW_HIDE);return S_OK;}
        RECT bounds{};if(FAILED(DwmGetWindowAttribute(host,DWMWA_EXTENDED_FRAME_BOUNDS,&bounds,sizeof(bounds)))&&!GetWindowRect(host,&bounds))return HRESULT_FROM_WIN32(GetLastError());
        LONG width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;if(width<1||height<1)return S_FALSE;
        DWORD corner=2;DwmGetWindowAttribute(host,33,&corner,sizeof(corner));
        using GetDpi=UINT(WINAPI*)(HWND);static auto dpi=reinterpret_cast<GetDpi>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));
        int customRadius{};bool custom=LiqvessaExplorerContour::Bounds(host,bounds,customRadius);
        width=bounds.right-bounds.left;height=bounds.bottom-bounds.top;
        int radius=IsZoomed(host)?0:custom?MulDiv(customRadius,dpi?dpi(host):96,96):corner==1?0:MulDiv(corner==3?4:8,dpi?dpi(host):96,96);
        bool resized=width!=oldBounds.right-oldBounds.left||height!=oldBounds.bottom-oldBounds.top;
        if(resized||oldRadius!=radius){HRGN region=radius?CreateRoundRectRgn(0,0,width+1,height+1,radius*2,radius*2):CreateRectRgn(0,0,width,height);if(!region)return E_OUTOFMEMORY;
            if(!SetWindowRgn(layer,region,FALSE)){DeleteObject(region);return HRESULT_FROM_WIN32(GetLastError());}oldRadius=radius;}
        if(!EqualRect(&bounds,&oldBounds)||!IsWindowVisible(layer)||GetWindow(host,GW_HWNDNEXT)!=layer){
            if(!SetWindowPos(layer,host,bounds.left,bounds.top,width,height,SWP_NOACTIVATE|SWP_SHOWWINDOW|SWP_NOOWNERZORDER))return HRESULT_FROM_WIN32(GetLastError());oldBounds=bounds;
        }
        return surface?surface->Resize(width,height,radius):E_UNEXPECTED;
    }
    unsigned TintAlpha()const{return surface?surface->TintAlpha():999;}
    HRESULT Configure(unsigned color,unsigned opacity,bool regular){
        if(!IsWindow(layer))return E_UNEXPECTED;
        if(color!=oldColor||opacity!=oldOpacity||regular!=oldRegular){
            HRESULT hr=surface?surface->Tint(color,opacity,regular):E_UNEXPECTED;if(FAILED(hr))return hr;
            oldColor=color;oldOpacity=opacity;oldRegular=regular;
        }
        return Resize();
    }
    HRESULT Initialize(HWND window,unsigned color,unsigned opacity,bool regular){
        host=window;HMODULE module{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&LayerProcedure),&module);
        WNDCLASSW registration{};registration.hInstance=module;registration.lpfnWndProc=LayerProcedure;registration.lpszClassName=L"Liqvessa.SystemGlass.Background.83";RegisterClassW(&registration);
        layer=CreateWindowExW(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TRANSPARENT,registration.lpszClassName,L"Liqvessa system glass background",WS_POPUP|WS_DISABLED,0,0,1,1,nullptr,nullptr,module,nullptr);
        if(!layer)return HRESULT_FROM_WIN32(GetLastError());
        // The compositor brush supplies the backdrop. A separate DWM Acrylic
        // base can paint outside the geometric clip and expose white corners.
        BOOL hostBrush=TRUE;HRESULT hr=DwmSetWindowAttribute(layer,17,&hostBrush,sizeof(hostBrush));
        DWORD none=1;if(SUCCEEDED(hr))hr=DwmSetWindowAttribute(layer,38,&none,sizeof(none));if(FAILED(hr))return hr;
        DWORD noFrame=DWMNCRP_DISABLED;DwmSetWindowAttribute(layer,DWMWA_NCRENDERING_POLICY,&noFrame,sizeof(noFrame));
        MARGINS full{-1,-1,-1,-1};DwmExtendFrameIntoClientArea(layer,&full);
        HRGN empty=CreateRectRgn(0,0,-1,-1);DWM_BLURBEHIND blur{};blur.dwFlags=DWM_BB_ENABLE|DWM_BB_BLURREGION;blur.fEnable=TRUE;blur.hRgnBlur=empty;
        hr=DwmEnableBlurBehindWindow(layer,&blur);DeleteObject(empty);
        surface=std::make_unique<Surface>();if(SUCCEEDED(hr))hr=surface->Initialize(layer);
        if(SUCCEEDED(hr))hr=Configure(color,opacity,regular);
        if(SUCCEEDED(hr)&&!SetPropW(host,readyProperty,reinterpret_cast<HANDLE>(this)))hr=HRESULT_FROM_WIN32(GetLastError());
        return hr;
    }
    ~Background(){surface.reset();if(layer)DestroyWindow(layer);if(host&&GetPropW(host,readyProperty)==reinterpret_cast<HANDLE>(this))RemovePropW(host,readyProperty);}
};
}
