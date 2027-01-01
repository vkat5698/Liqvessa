#pragma once
#include <windows.h>
#include <commctrl.h>
#include <dwmapi.h>
#include <algorithm>
#include <vector>
#include "DpiContext.h"

// Explorer-specific frame replacement. A real window region clips every
// foreground surface. DWM stops drawing captions for region-shaped windows,
// so accessible BUTTON controls replace those captions while this mode is on.
// Only the host's frame bits are replaced and restored. No capture, system
// patch or compositor injection is involved.
namespace LiqvessaExplorerContour {
inline constexpr wchar_t radiusProperty[]=L"Liqvessa.ExplorerContour.Radius.83";
inline constexpr UINT_PTR buttonSubclass=0x41555252;
inline UINT ContentRefreshMessage(){static UINT value=RegisterWindowMessageW(L"Liqvessa.ExplorerContour.ContentRefresh.83");return value;}
class Frame {
    HWND host{},buttons[3]{};
    RECT insets{};
    int requested=61,effective=-1;
    LONG oldWidth{},oldHeight{};
    bool updating{},restorePending{},destroyPending{},shaped{},dark=true,paintedDark=true,captionZoomed{},wasIconic{};
    DWORD thread{};
    LONG_PTR frameBits{};bool styleChanged{};
    UINT_PTR refreshTimer{};
    DWORD originalBorder=0xffffffffu;
    bool borderChanged{},changingBorder{};
    bool SetBorder(DWORD color){changingBorder=true;HRESULT result=DwmSetWindowAttribute(host,34,&color,sizeof(color));changingBorder=false;return SUCCEEDED(result);}
    DWORD originalCorner{};bool cornerChanged{},changingCorner{};
    bool SetCorner(DWORD value){changingCorner=true;HRESULT result=DwmSetWindowAttribute(host,33,&value,sizeof(value));changingCorner=false;return SUCCEEDED(result);}
    struct BodyLayout {HWND window{};RECT native{},applied{};bool owned{};};
    std::vector<BodyLayout> bodies;
    struct Bitmap {
        HDC dc=CreateCompatibleDC(nullptr);HBITMAP bitmap{};HGDIOBJ old{};unsigned* pixels{};
        Bitmap(int width,int height){BITMAPINFO info{};info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);info.bmiHeader.biWidth=width;info.bmiHeader.biHeight=-height;info.bmiHeader.biPlanes=1;info.bmiHeader.biBitCount=32;info.bmiHeader.biCompression=BI_RGB;bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,reinterpret_cast<void**>(&pixels),nullptr,0);if(bitmap)old=SelectObject(dc,bitmap);}
        ~Bitmap(){if(old)SelectObject(dc,old);if(bitmap)DeleteObject(bitmap);if(dc)DeleteDC(dc);}
    };
    static LRESULT CALLBACK ButtonProc(HWND window,UINT message,WPARAM word,LPARAM parameter,UINT_PTR,DWORD_PTR data){
        auto self=reinterpret_cast<Frame*>(data);
        if(message==BM_CLICK){SendMessageW(self->host,WM_COMMAND,MAKEWPARAM(GetDlgCtrlID(window),BN_CLICKED),reinterpret_cast<LPARAM>(window));return 0;}
        if(message==WM_PAINT){PAINTSTRUCT paint{};BeginPaint(window,&paint);EndPaint(window,&paint);self->PaintButton(window);return 0;}
        if(message==WM_ERASEBKGND)return 1;
        if(message==WM_MOUSEMOVE){TRACKMOUSEEVENT track{sizeof(track),TME_LEAVE,window,0};TrackMouseEvent(&track);SetPropW(window,L"Liqvessa.Caption.Hover",reinterpret_cast<HANDLE>(1));self->PaintButton(window);}
        if(message==WM_MOUSELEAVE){RemovePropW(window,L"Liqvessa.Caption.Hover");self->PaintButton(window);}
        if(message==WM_NCDESTROY){RemoveWindowSubclass(window,ButtonProc,buttonSubclass);RemovePropW(window,L"Liqvessa.Caption.Hover");}
        return DefSubclassProc(window,message,word,parameter);
    }
    UINT Dpi()const{using GetDpi=UINT(WINAPI*)(HWND);static auto get=reinterpret_cast<GetDpi>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));return get?get(host):96;}
    RECT ContentBounds(LONG width,LONG height)const{
        // Do not retain an invisible non-client rectangle around the shaped
        // surface: DWM/island composition can still expose that outer frame.
        // InsetBodies supplies the safe layout space for bottom controls.
        return {0,0,width,height};
    }
    RECT ChildBounds(HWND child)const{RECT value{};GetWindowRect(child,&value);MapWindowPoints(nullptr,host,reinterpret_cast<POINT*>(&value),2);return value;}
    bool RestoreBodies(){
        for(auto iterator=bodies.begin();iterator!=bodies.end();){
            if(iterator->owned&&IsWindow(iterator->window)&&GetParent(iterator->window)==host){
                auto actual=ChildBounds(iterator->window);
                if(EqualRect(&actual,&iterator->applied)&&!SetWindowPos(iterator->window,nullptr,iterator->native.left,iterator->native.top,iterator->native.right-iterator->native.left,iterator->native.bottom-iterator->native.top,SWP_NOZORDER|SWP_NOACTIVATE))return false;
            }iterator=bodies.erase(iterator);
        }return true;
    }
    bool InsetBodies(){
        // Keep Explorer's bottom view buttons and navigation content inside a
        // large rounded contour. Resize only its native body host; do not
        // translate painted glyphs away from their native hit-test positions.
        RECT client{};GetClientRect(host,&client);int padding=IsZoomed(host)?0:MulDiv(requested/2,Dpi(),96);
        for(HWND child=GetWindow(host,GW_CHILD);child;child=GetWindow(child,GW_HWNDNEXT)){
            wchar_t name[80]{};GetClassNameW(child,name,80);if(wcscmp(name,L"ShellTabWindowClass"))continue;
            auto actual=ChildBounds(child);auto found=std::find_if(bodies.begin(),bodies.end(),[&](const BodyLayout& entry){return entry.window==child;});
            if(found==bodies.end()){bodies.push_back({child,actual,{ },false});found=std::prev(bodies.end());}
            else if(!found->owned||!EqualRect(&actual,&found->applied))found->native=actual;
            RECT area=found->native;area.left=std::max(0L,area.left)+padding;area.right=std::min(client.right,area.right)-padding;area.bottom=std::min(client.bottom,area.bottom)-padding;
            if(area.right<=area.left||area.bottom<=area.top)continue;
            if(!EqualRect(&actual,&area)){
                if(!SetWindowPos(child,nullptr,area.left,area.top,area.right-area.left,area.bottom-area.top,SWP_NOZORDER|SWP_NOACTIVATE))return false;
                actual=ChildBounds(child);
            }found->applied=actual;found->owned=true;
        }return true;
    }
    bool CreateButtons(){
        if(buttons[0])return true;
        const wchar_t* labels[]={L"Свернуть / Minimize",L"Развернуть / Maximize",L"Закрыть / Close"};
        for(int i=0;i<3;++i){
            buttons[i]=CreateWindowExW(WS_EX_LAYERED|WS_EX_NOACTIVATE,L"BUTTON",labels[i],WS_CHILD|BS_PUSHBUTTON|BS_OWNERDRAW,0,0,1,1,host,reinterpret_cast<HMENU>(static_cast<INT_PTR>(0xA850+i)),GetModuleHandleW(nullptr),nullptr);
            if(!buttons[i]||!SetWindowSubclass(buttons[i],ButtonProc,buttonSubclass,reinterpret_cast<DWORD_PTR>(this)))return false;
        }return true;
    }
    void PaintButton(HWND button){
        RECT area{};GetClientRect(button,&area);int width=area.right,height=area.bottom;if(width<1||height<1)return;
        Bitmap image(width,height),mask(width,height);if(!image.pixels||!mask.pixels)return;
        bool hover=GetPropW(button,L"Liqvessa.Caption.Hover")!=nullptr;int index=button==buttons[0]?0:button==buttons[1]?1:2;
        // A zero-alpha layered pixel is input-transparent to Windows. The
        // near-transparent alpha=1 hit surface keeps the entire button usable.
        unsigned base=hover?(index==2?0xFFE81123u:dark?0x30FFFFFFu:0x30000000u):0x01000000u;
        // Premultiplied colors; a transparent background remains exactly zero.
        if(hover&&index!=2&&dark)base=0x30303030u;
        std::fill_n(image.pixels,width*height,base);std::fill_n(mask.pixels,width*height,0u);
        auto font=CreateFontW(-MulDiv(10,Dpi(),72),0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,L"Segoe MDL2 Assets");
        auto oldFont=SelectObject(mask.dc,font);SetBkMode(mask.dc,TRANSPARENT);SetTextColor(mask.dc,RGB(255,255,255));
        wchar_t glyph[2]={static_cast<wchar_t>(index==0?0xE921:index==1?(IsZoomed(host)?0xE923:0xE922):0xE8BB),0};
        DrawTextW(mask.dc,glyph,1,&area,DT_CENTER|DT_VCENTER|DT_SINGLELINE|DT_NOPREFIX);GdiFlush();
        unsigned foreground=(dark||(index==2&&hover))?255:25;
        for(int i=0;i<width*height;++i){unsigned a=std::max({mask.pixels[i]&255u,(mask.pixels[i]>>8)&255u,(mask.pixels[i]>>16)&255u});if(!a)continue;unsigned prior=image.pixels[i],inverse=255-a;unsigned alpha=a+((prior>>24)*inverse+127)/255;unsigned b=foreground*a/255+((prior&255)*inverse+127)/255;unsigned g=foreground*a/255+(((prior>>8)&255)*inverse+127)/255;unsigned r=foreground*a/255+(((prior>>16)&255)*inverse+127)/255;image.pixels[i]=(alpha<<24)|(r<<16)|(g<<8)|b;}
        SelectObject(mask.dc,oldFont);DeleteObject(font);
        // For a layered CHILD window UpdateLayeredWindow expects parent-client
        // coordinates, unlike a top-level layered window's desktop coordinates.
        POINT destination{};MapWindowPoints(button,host,&destination,1);POINT source{};SIZE size{width,height};BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
        UpdateLayeredWindow(button,nullptr,&destination,&size,image.dc,&source,0,&blend,ULW_ALPHA);
    }
    void HideButtons(){for(auto button:buttons)if(button)ShowWindow(button,SW_HIDE);}
public:
    bool Initialize(HWND window){
        if(host)return host==window;
        host=window;thread=GetCurrentThreadId();frameBits=GetWindowLongPtrW(host,GWL_STYLE)&(WS_CAPTION|WS_THICKFRAME);RECT outer{},frame{};if(!GetWindowRect(host,&outer))return false;
        if(FAILED(DwmGetWindowAttribute(host,DWMWA_EXTENDED_FRAME_BOUNDS,&frame,sizeof(frame))))return false;
        insets={frame.left-outer.left,frame.top-outer.top,outer.right-frame.right,outer.bottom-frame.bottom};
        // Some DWM builds do not expose the getter. Explorer then returns to
        // the system-default border on Restore, rather than an invented color.
        if(FAILED(DwmGetWindowAttribute(host,34,&originalBorder,sizeof(originalBorder))))originalBorder=0xffffffffu;
        if(FAILED(DwmGetWindowAttribute(host,33,&originalCorner,sizeof(originalCorner))))return false;
        return CreateButtons();
    }
    bool Active()const{return shaped;}
    int Radius()const{return requested;}
    bool Resize(){
        if(!host||GetCurrentThreadId()!=thread)return false;if(updating)return true;
        updating=true;struct Guard{Frame* owner;~Guard(){owner->updating=false;if(owner->restorePending){bool destroying=owner->destroyPending;owner->restorePending=owner->destroyPending=false;owner->Restore(destroying);}}}guard{this};LiqvessaDpiContext physical;
        bool iconic=IsIconic(host)!=FALSE,restored=wasIconic&&!iconic;wasIconic=iconic;
        // Minimize must not re-create Explorer's frame/client surfaces.
        // Retain the region and style, hiding only our own child controls.
        if(requested<=60&&iconic){HideButtons();return true;}
        bool use=requested<=60;
        if(!use){
            if(refreshTimer){KillTimer(host,refreshTimer);refreshTimer=0;}
            if(!RestoreBodies())return false;
            if(shaped||styleChanged){
                bool hadRegion=shaped;shaped=false;
                if(hadRegion&&!SetWindowRgn(host,nullptr,TRUE)){shaped=true;return false;}
                RemovePropW(host,radiusProperty);effective=-1;
                if(styleChanged){
                    LONG_PTR nativeStyle=(GetWindowLongPtrW(host,GWL_STYLE)&~static_cast<LONG_PTR>(WS_CAPTION|WS_THICKFRAME))|frameBits;
                    // Zero can be a successful previous style. Only an explicit
                    // error makes this write fail; keep ownership for retry.
                    SetLastError(ERROR_SUCCESS);
                    if(!SetWindowLongPtrW(host,GWL_STYLE,nativeStyle)&&GetLastError()!=ERROR_SUCCESS)return false;
                }
                // Style bits alone do not restore the cached non-client layout.
                // Keep styleChanged and the replacement captions until both steps finish.
                if(!SetWindowPos(host,nullptr,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED))return false;
                styleChanged=false;
                RedrawWindow(host,nullptr,nullptr,RDW_INVALIDATE|RDW_FRAME);
            }
            if(borderChanged){if(!SetBorder(originalBorder))return false;borderChanged=false;}
            if(cornerChanged){if(!SetCorner(originalCorner))return false;cornerChanged=false;}
            HideButtons();return true;
        }
        // Windows 11's independent rounded DWM silhouette can remain behind
        // a larger HRGN. Only the custom region may own the active outline.
        DWORD corner=99;
        if(FAILED(DwmGetWindowAttribute(host,33,&corner,sizeof(corner))))return false;
        if(corner!=1&&!SetCorner(1))return false;
        cornerChanged=true;
        if(!borderChanged){if(!SetBorder(0xfffffffeu))return false;borderChanged=true;}
        // Explorer can write its native frame bits again after our early Apply.
        // Reconcile those writes even when neither size nor radius has changed.
        LONG_PTR actualStyle=GetWindowLongPtrW(host,GWL_STYLE);
        bool frameReappeared=(actualStyle&(WS_CAPTION|WS_THICKFRAME))!=0;
        if(frameReappeared){
            frameBits=actualStyle&(WS_CAPTION|WS_THICKFRAME);
            SetLastError(ERROR_SUCCESS);
            if(!SetWindowLongPtrW(host,GWL_STYLE,actualStyle&~static_cast<LONG_PTR>(WS_CAPTION|WS_THICKFRAME))&&GetLastError()!=ERROR_SUCCESS)return false;
            styleChanged=true;
        }
        RECT outer{};if(!GetWindowRect(host,&outer))return false;LONG width=outer.right-outer.left,height=outer.bottom-outer.top;
        // The native client layout, foreground region and backdrop must use
        // the same rectangle. Old DWM resize insets leave an exposed glass band.
        RECT frame=ContentBounds(width,height);
        int pixels=IsZoomed(host)?0:std::min(MulDiv(requested,Dpi(),96),int(std::min(frame.right-frame.left,frame.bottom-frame.top)/2));
        bool repaint=restored||!shaped||width!=oldWidth||height!=oldHeight||pixels!=effective||dark!=paintedDark;
        bool refreshContent=restored||!shaped;
        if(!shaped||width!=oldWidth||height!=oldHeight||pixels!=effective){
            HRGN region=pixels?CreateRoundRectRgn(frame.left,frame.top,frame.right+1,frame.bottom+1,pixels*2,pixels*2):CreateRectRgn(frame.left,frame.top,frame.right,frame.bottom);
            if(!region)return false;bool wasShaped=shaped,radiusChanged=pixels!=effective;shaped=true;
            if(!styleChanged){SetWindowLongPtrW(host,GWL_STYLE,GetWindowLongPtrW(host,GWL_STYLE)&~static_cast<LONG_PTR>(WS_CAPTION|WS_THICKFRAME));styleChanged=true;}
            if(!SetWindowRgn(host,region,TRUE)){DeleteObject(region);shaped=wasShaped;return false;}
            oldWidth=width;oldHeight=height;effective=pixels;SetPropW(host,radiusProperty,reinterpret_cast<HANDLE>(static_cast<INT_PTR>(requested+1)));
            if(!wasShaped||radiusChanged)SetWindowPos(host,nullptr,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED);
        }
        if(frameReappeared&&shaped)SetWindowPos(host,nullptr,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED);
        bool zoomed=IsZoomed(host)!=FALSE;if(captionZoomed!=zoomed){SetWindowTextW(buttons[1],zoomed?L"Восстановить / Restore":L"Развернуть / Maximize");captionZoomed=zoomed;repaint=true;}
        RECT client{};GetClientRect(host,&client);int buttonWidth=MulDiv(46,Dpi(),96),buttonHeight=MulDiv(30,Dpi(),96),padding=zoomed?0:MulDiv(std::max(0,requested-36)/2,Dpi(),96);
        if(repaint)for(int i=0;i<3;++i){SetWindowPos(buttons[i],HWND_TOP,client.right-padding-(3-i)*buttonWidth,0,buttonWidth,buttonHeight,SWP_NOACTIVATE|SWP_SHOWWINDOW);PaintButton(buttons[i]);}paintedDark=dark;
        // Explorer may raise its title-bar input scaffold after layout. Keep
        // captions above sibling input surfaces even when size is unchanged.
        bool siblingAhead=false,obscured=false;
        for(HWND child=GetTopWindow(host);child;child=GetWindow(child,GW_HWNDNEXT)){
            bool caption=child==buttons[0]||child==buttons[1]||child==buttons[2];
            if(caption){if(siblingAhead){obscured=true;break;}}
            else siblingAhead=true;
        }
        if(obscured)for(auto button:buttons)SetWindowPos(button,HWND_TOP,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOREDRAW);
        if(!InsetBodies())return false;
        // Changing the client frame can discard Explorer's redirected child
        // surfaces. Request one repaint on entry/restoration, never per move.
        if(refreshContent){SetPropW(host,L"Liqvessa.Contour.RefreshPosted",reinterpret_cast<HANDLE>(reinterpret_cast<ULONG_PTR>(GetPropW(host,L"Liqvessa.Contour.RefreshPosted"))+1));PostMessageW(host,ContentRefreshMessage(),0,0);}
        return true;
    }
    bool Configure(int radius,bool isDark){if(radius<0||radius>61||!buttons[0]||!buttons[1]||!buttons[2])return false;requested=radius;dark=isDark;return Resize();}
    DWORD FilterBorderRequest(DWORD value){if(borderChanged&&!changingBorder){originalBorder=value;return 0xfffffffeu;}return value;}
    DWORD FilterCornerRequest(DWORD value){if(cornerChanged&&!changingCorner){originalCorner=value;return 1;}return value;}
    DWORD NativeCornerPreference()const{return originalCorner;}
    void RememberNativeCorner(DWORD value){originalCorner=value;}
    bool Handle(UINT message,WPARAM word,LPARAM parameter,LRESULT& result){
        if(!shaped&&!styleChanged)return false;
        // A cleared region may still have a failed native-style/layout restore.
        // Its retained buttons must work without overriding native frame layout.
        if(message==WM_COMMAND&&HIWORD(word)==BN_CLICKED){for(int i=0;i<3;++i)if(reinterpret_cast<HWND>(parameter)==buttons[i]){if(i==2)PostMessageW(host,WM_CLOSE,0,0);else SendMessageW(host,WM_SYSCOMMAND,i==0?SC_MINIMIZE:(IsZoomed(host)?SC_RESTORE:SC_MAXIMIZE),0);result=0;return true;}}
        if(!shaped)return false;
        if(message==ContentRefreshMessage()){if(!refreshTimer)refreshTimer=SetTimer(host,reinterpret_cast<UINT_PTR>(this),USER_TIMER_MINIMUM,nullptr);result=0;return true;}
        if(message==WM_TIMER&&refreshTimer&&word==refreshTimer){
            KillTimer(host,refreshTimer);refreshTimer=0;
            SetPropW(host,L"Liqvessa.Contour.RefreshHandled",reinterpret_cast<HANDLE>(reinterpret_cast<ULONG_PTR>(GetPropW(host,L"Liqvessa.Contour.RefreshHandled"))+1));
            // GDI controls retain theme-backed cached surfaces across minimize.
            // Invalidating pixels alone can replay an empty/old alpha cache.
            EnumChildWindows(host,[](HWND child,LPARAM ownerThread)->BOOL{
                wchar_t type[64]{};GetClassNameW(child,type,64);
                if(GetWindowThreadProcessId(child,nullptr)==static_cast<DWORD>(ownerThread)&&
                   (!wcscmp(type,L"DirectUIHWND")||!wcscmp(type,L"SysTreeView32")||!wcscmp(type,L"SysHeader32")||!wcscmp(type,L"msctls_statusbar32"))){auto root=GetAncestor(child,GA_ROOT);SetPropW(root,L"Liqvessa.Contour.RefreshChildren",reinterpret_cast<HANDLE>(reinterpret_cast<ULONG_PTR>(GetPropW(root,L"Liqvessa.Contour.RefreshChildren"))+1));SendMessageW(child,WM_THEMECHANGED,0,0);}
                return TRUE;
            },static_cast<LPARAM>(thread));
            RedrawWindow(host,nullptr,nullptr,RDW_INVALIDATE|RDW_ALLCHILDREN|RDW_FRAME);result=0;return true;
        }
        // A shaped DWM frame otherwise leaves classic, opaque resize borders.
        // Give Explorer the entire client surface while our captions are active.
        // Its original non-client layout returns via FRAMECHANGED on restore.
        if(message==WM_NCCALCSIZE){
            auto area=word?&reinterpret_cast<NCCALCSIZE_PARAMS*>(parameter)->rgrc[0]:reinterpret_cast<RECT*>(parameter);
            if(area){RECT content=ContentBounds(area->right-area->left,area->bottom-area->top);OffsetRect(&content,area->left,area->top);*area=content;}
            result=0;return true;
        }
        if(message==WM_NCHITTEST&&!IsZoomed(host)){
            RECT bounds{};GetWindowRect(host,&bounds);int x=static_cast<short>(LOWORD(parameter))-bounds.left,y=static_cast<short>(HIWORD(parameter))-bounds.top;
            RECT content=ContentBounds(bounds.right-bounds.left,bounds.bottom-bounds.top);
            int edge=MulDiv(7,Dpi(),96);bool left=x<content.left+edge,right=x>=content.right-edge,top=y<content.top+edge,bottom=y>=content.bottom-edge;
            if(top||bottom||left||right){result=top?(left?HTTOPLEFT:right?HTTOPRIGHT:HTTOP):bottom?(left?HTBOTTOMLEFT:right?HTBOTTOMRIGHT:HTBOTTOM):left?HTLEFT:HTRIGHT;return true;}
        }
        if(message==WM_NCLBUTTONDBLCLK&&word==HTCAPTION){PostMessageW(host,WM_SYSCOMMAND,IsZoomed(host)?SC_RESTORE:SC_MAXIMIZE,0);result=0;return true;}
        if(message==WM_NCPAINT){
            // Erase only non-client frame pixels, never file/text surfaces.
            HDC dc=GetWindowDC(host);if(dc){RECT outer{},client{};GetWindowRect(host,&outer);GetClientRect(host,&client);POINT p{};ClientToScreen(host,&p);OffsetRect(&client,p.x-outer.left,p.y-outer.top);SaveDC(dc);ExcludeClipRect(dc,client.left,client.top,client.right,client.bottom);Bitmap clear(outer.right-outer.left,outer.bottom-outer.top);if(clear.pixels){std::fill_n(clear.pixels,(outer.right-outer.left)*(outer.bottom-outer.top),0u);BitBlt(dc,0,0,outer.right-outer.left,outer.bottom-outer.top,clear.dc,0,0,SRCCOPY);}RestoreDC(dc,-1);ReleaseDC(host,dc);}result=0;return true;
        }
        if(message==WM_NCACTIVATE){result=TRUE;return true;}
        return false;
    }
    // A false result keeps the host and captions owned and callable. The bridge
    // must retain this Frame until a later restore succeeds or the host dies.
    bool Restore(bool destroying=false){
        if(updating){restorePending=true;destroyPending|=destroying;return false;}
        if(refreshTimer&&host)KillTimer(host,refreshTimer);refreshTimer=0;
        if(host&&IsWindow(host)&&!destroying){
            int previous=requested;requested=61;
            if(!Resize()){if(shaped)requested=previous;return false;}
            for(const wchar_t* name:{L"Liqvessa.Contour.RefreshPosted",L"Liqvessa.Contour.RefreshHandled",L"Liqvessa.Contour.RefreshChildren"})RemovePropW(host,name);
        }
        bodies.clear();
        for(auto& button:buttons){if(button&&IsWindow(button))DestroyWindow(button);button=nullptr;}
        host=nullptr;return true;
    }
    ~Frame(){if(!Restore())Restore(true);}
};
inline bool Bounds(HWND window,RECT& bounds,int& radius){
    auto property=GetPropW(window,radiusProperty);if(!property)return false;RECT outer{};if(!GetWindowRect(window,&outer))return false;
    HRGN region=CreateRectRgn(0,0,0,0);if(!region)return false;bool valid=GetWindowRgn(window,region)!=ERROR&&GetRgnBox(region,&bounds)!=ERROR;DeleteObject(region);if(!valid)return false;OffsetRect(&bounds,outer.left,outer.top);radius=int(reinterpret_cast<INT_PTR>(property))-1;return true;
}
}
