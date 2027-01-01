
#include "ExplorerProtocol.h"
#include "ExplorerLayout.h"

#include "third_party/minhook/include/MinHook.h"
#include <dwmapi.h>
#include <commctrl.h>
#include <uxtheme.h>
#include <atomic>
#include <algorithm>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>
#include <cmath>
#include "WindowRounding.h"
#include "WindowGlass.h"
#include "SystemGlass.h"
#ifdef AURELIS_PAINT_TRACE
#include <cstdio>
#ifdef AURELIS_PAINT_FILE
#include <cstdarg>
void TraceFile(const char* format,...){struct Log{FILE* file{};unsigned count{};~Log(){if(file)fclose(file);}};thread_local Log log;if(log.count++>6000)return;if(!log.file){wchar_t folder[32768]{};GetEnvironmentVariableW(L"LOCALAPPDATA",folder,32768);auto path=std::wstring(folder)+L"\\AurelisStudio\\paint-"+std::to_wstring(GetCurrentProcessId())+L"-"+std::to_wstring(explorerProtocolVersion)+L"-"+std::to_wstring(GetCurrentThreadId())+L".log";log.file=_wfopen(path.c_str(),L"wb");if(log.file)setvbuf(log.file,nullptr,_IOFBF,16384);}if(!log.file)return;va_list args;va_start(args,format);vfprintf(log.file,format,args);va_end(args);if(log.count%32==0)fflush(log.file);}
#define TRACE_PAINT(...) TraceFile(__VA_ARGS__)
#else
#define TRACE_PAINT(...) fprintf(stderr,__VA_ARGS__)
#endif
#else
#define TRACE_PAINT(...) ((void)0)
#endif

namespace {
ExplorerShared* shared{};
std::recursive_mutex mutex;
thread_local HWND painting{};
thread_local HWND paintingWindow{};
thread_local bool drawingText{};
thread_local HWND applyingWindow{};
thread_local bool applyRestorePending{},applyDestroyPending{};
struct WindowState { DWORD backdrop{}; DWORD dark{}; DWORD corner{}; bool cornerKnown{}; LONG appliedCorner{-1},appliedOpacity{-1},appliedColor{-1},appliedDark{-1},appliedSystemBlur{-1},appliedMaterialMode{-1}; MARGINS margins{}; bool marginsKnown{}; bool darkKnown{}; bool radiusSupported{}; bool restorePending{}; std::vector<HWND> children; std::vector<std::pair<HWND,HTHEME>> navigationThemes; std::shared_ptr<WindowGlass> glass; std::shared_ptr<LiqvessaSystemGlass::Background> systemGlass; std::shared_ptr<LiqvessaExplorerContour::Frame> contour; };
std::unordered_map<HWND,WindowState> windows;
struct RestoreOperation;
thread_local RestoreOperation* restoringWindow{};
struct RestoreOperation {
    HWND window;bool destroying;RestoreOperation* previous=restoringWindow;
    RestoreOperation(HWND value,bool dies):window(value),destroying(dies){restoringWindow=this;}
    ~RestoreOperation(){restoringWindow=previous;}
};
RestoreOperation* Restoring(HWND window){for(auto item=restoringWindow;item;item=item->previous)if(item->window==window)return item;return nullptr;}
using PaintBackground = void(__fastcall*)(void*,HDC,void*,const RECT*,const RECT*,const RECT*,const RECT*);
PaintBackground paintOriginal{};
using ElementId = ATOM(__fastcall*)(void*);
ElementId elementId{};
using ElementRoot=void*(__fastcall*)(void*);
using ElementHwnd=HWND(__fastcall*)(void*);
ElementRoot elementRoot{};
ElementRoot elementParent{};
ElementHwnd elementHwnd{};
thread_local bool composingBackground{};
struct Surface {
    HDC device=CreateCompatibleDC(nullptr);
    HBITMAP bitmap{};HGDIOBJ original{};uint32_t* pixels{};LONG width{},height{};
    ~Surface(){if(original)SelectObject(device,original);if(bitmap)DeleteObject(bitmap);if(device)DeleteDC(device);}
    bool Ensure(LONG requestedWidth,LONG requestedHeight) {
        if(bitmap&&width>=requestedWidth&&height>=requestedHeight)return true;
        if(original)SelectObject(device,original);if(bitmap)DeleteObject(bitmap);bitmap=nullptr;
        width=(requestedWidth+63)/64*64;height=(requestedHeight+31)/32*32;
        BITMAPINFO information{};information.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);information.bmiHeader.biWidth=width;information.bmiHeader.biHeight=-height;information.bmiHeader.biPlanes=1;information.bmiHeader.biBitCount=32;information.bmiHeader.biCompression=BI_RGB;
        bitmap=CreateDIBSection(device,&information,DIB_RGB_COLORS,reinterpret_cast<void**>(&pixels),nullptr,0);
        if(!bitmap)return false;auto replaced=SelectObject(device,bitmap);if(!original)original=replaced;return true;
    }
};
decltype(&DwmExtendFrameIntoClientArea) frameOriginal = DwmExtendFrameIntoClientArea;
decltype(&DwmSetWindowAttribute) attributeOriginal = DwmSetWindowAttribute;
decltype(&DrawTextW) textOriginal = DrawTextW;
decltype(&ExtTextOutW) extendedTextOriginal=ExtTextOutW;
decltype(&DrawThemeTextEx) themedTextOriginal=DrawThemeTextEx;
decltype(&DrawThemeText) themedTextPlainOriginal=DrawThemeText;
#include "ExplorerText.h"
decltype(&BeginPaint) beginOriginal = BeginPaint;
decltype(&EndPaint) endOriginal = EndPaint;
decltype(&FillRect) fillOriginal = FillRect;
decltype(&Polyline) polyOriginal=Polyline;
decltype(&ScrollWindowEx) scrollOriginal = ScrollWindowEx;
decltype(&CreateWindowExW) createOriginal = CreateWindowExW;
struct PaintFrame { HWND window; HDC original; HPAINTBUFFER buffer; HDC buffered; };
thread_local std::vector<PaintFrame> paintFrames;
decltype(&DrawThemeBackground) themeOriginal = DrawThemeBackground;
decltype(&DrawThemeBackgroundEx) themeExOriginal = DrawThemeBackgroundEx;
decltype(&OpenThemeData) openThemeOriginal=OpenThemeData;
decltype(&OpenThemeDataEx) openThemeExOriginal=OpenThemeDataEx;
using OpenThemeDpi=HTHEME(WINAPI*)(HWND,LPCWSTR,UINT);
OpenThemeDpi openThemeDpiOriginal{};
decltype(&CloseThemeData) closeThemeOriginal=CloseThemeData;
std::mutex themesMutex;
struct ThemeInfo{bool command{},scroll{},header{},navigation{},status{},selection{};unsigned references{},seeds{};HWND owner{};std::unordered_map<HWND,unsigned> seedOwners;};
std::unordered_map<HTHEME,ThemeInfo> themes;
thread_local bool composingTheme{};
std::atomic<bool> hooksReady{};
UINT watchdogMessage{};


LRESULT CALLBACK Subclass(HWND,UINT,WPARAM,LPARAM,UINT_PTR,DWORD_PTR);
void Apply(HWND);
void Restore(HWND,bool destroying=false);
BOOL CALLBACK AttachChild(HWND,LPARAM);

bool Active() { return shared && shared->version == explorerProtocolVersion && shared->enabled == 1 && GetTickCount64() - static_cast<ULONGLONG>(shared->heartbeat) < 10000; }
bool Cabinet(HWND window) {
    wchar_t name[64]{}; GetClassNameW(window,name,64);
    return std::wstring(name) == L"CabinetWClass"&&!LiqvessaClassicShell(window);
}
HWND WINAPI Create(DWORD extended,LPCWSTR type,LPCWSTR title,DWORD style,int x,int y,int width,int height,HWND parent,HMENU menu,HINSTANCE instance,LPVOID data) {
    HWND result=createOriginal(extended,type,title,style,x,y,width,height,parent,menu,instance,data);
    // This is our GPU child, not Explorer content. Its creation must never
    // wait for the root mutex while Restore synchronously joins its worker.
    if(result){wchar_t name[64]{};GetClassNameW(result,name,64);if(!wcscmp(name,L"Liqvessa.GlassChildWorker.1"))return result;}
    if(result&&Active()){try{if(Cabinet(result))Apply(result);else{HWND root=GetAncestor(result,GA_ROOT);if(Cabinet(root)){std::lock_guard<std::recursive_mutex> guard(mutex);auto found=windows.find(root);if(found!=windows.end())AttachChild(result,reinterpret_cast<LPARAM>(&found->second));}}}catch(...){if(shared)shared->error=ERROR_UNHANDLED_EXCEPTION;}}
    return result;
}
bool Eligible(HDC device) {
    if (!Active()) return false;
    HWND window = WindowFromDC(device);
    if(!window&&!paintFrames.empty())window=paintFrames.back().window;
    if(window)return Cabinet(GetAncestor(window,GA_ROOT));
    if(!painting||!paintingWindow)return false;
    wchar_t name[64]{};GetClassNameW(paintingWindow,name,64);
    return std::wstring(name)==L"DirectUIHWND"||std::wstring(name)==L"SysTreeView32"||std::wstring(name)==L"ScrollBar"||std::wstring(name)==L"SysHeader32";
}
void Backdrop(HDC device,const RECT* rectangle,HWND hint=nullptr) {
    if(shared&&shared->materialMode&&rectangle){HWND owner=hint?hint:paintingWindow?paintingWindow:WindowFromDC(device);HWND root=owner?GetAncestor(owner,GA_ROOT):nullptr;
        std::lock_guard<std::recursive_mutex> guard(mutex);auto found=windows.find(root);
        if(found!=windows.end()&&found->second.glass){bool painted=found->second.glass->Paint(device,owner,*rectangle);wchar_t type[64]{};GetClassNameW(owner,type,64);const wchar_t* counter=!wcscmp(type,L"SysTreeView32")?(painted?L"Liqvessa.Glass.TreePaint":L"Liqvessa.Glass.TreeMiss"):nullptr;
            if(counter)SetPropW(root,counter,reinterpret_cast<HANDLE>(reinterpret_cast<ULONG_PTR>(GetPropW(root,counter))+1));if(painted)return;
        }
    }
    fillOriginal(device,rectangle,static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH)));
    // One root owns blur and tint; nested GDI backgrounds remain clear.
    if(shared&&shared->systemBlur&&!shared->materialMode)return;
    if(!shared||shared->opacity<=0)return;
    thread_local Surface surface;if(!surface.Ensure(1,1))return;
    auto opacity=static_cast<uint32_t>(shared->opacity)*255/100,color=static_cast<uint32_t>(shared->color);
    surface.pixels[0]=(opacity<<24)|((((color>>16)&255)*opacity/255)<<16)|((((color>>8)&255)*opacity/255)<<8)|((color&255)*opacity/255);
    BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
    AlphaBlend(device,rectangle->left,rectangle->top,rectangle->right-rectangle->left,rectangle->bottom-rectangle->top,surface.device,0,0,1,1,blend);
}
void ClearLayer(HDC device,const RECT* rectangle){fillOriginal(device,rectangle,static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH)));}
bool NavigationDevice(HDC device);
bool ContentDevice(HDC device) {
    if(NavigationDevice(device))return true;
    if(!Active()||!paintingWindow)return false;
    wchar_t name[64]{};GetClassNameW(paintingWindow,name,64);
    if(std::wstring(name)!=L"DirectUIHWND"&&std::wstring(name)!=L"SysHeader32"&&std::wstring(name)!=L"SysTreeView32"&&std::wstring(name)!=L"msctls_statusbar32")return false;
    return (!paintFrames.empty()&&paintFrames.back().buffered==device)||WindowFromDC(device)==paintingWindow;
}
bool NavigationDevice(HDC device){
    if(!Active()||drawingText||!paintingWindow||GetMapMode(device)!=MM_TEXT||!Cabinet(GetAncestor(paintingWindow,GA_ROOT)))return false;
    wchar_t name[64]{};GetClassNameW(paintingWindow,name,64);if(wcscmp(name,L"SysTreeView32"))return false;
    auto owner=WindowFromDC(device);return !owner||owner==paintingWindow;
}
int WINAPI Fill(HDC device,const RECT* rectangle,HBRUSH brush) {
    if(rectangle)TRACE_PAINT("FILL dc=%p owner=%p paint=%p rect=%ld,%ld,%ld,%ld nav=%d\n",device,WindowFromDC(device),paintingWindow,rectangle->left,rectangle->top,rectangle->right,rectangle->bottom,NavigationDevice(device));
    if(rectangle&&ContentDevice(device)&&rectangle->right-rectangle->left>32&&rectangle->bottom>rectangle->top){Backdrop(device,rectangle);return 1;}
    return fillOriginal(device,rectangle,brush);
}
BOOL WINAPI Poly(HDC device,const POINT* points,int count){
    if(points&&count>=2&&count<=16&&NavigationDevice(device)){
        LONG left=points[0].x,right=left,top=points[0].y,bottom=top;
        for(int i=1;i<count;++i){left=std::min(left,points[i].x);right=std::max(right,points[i].x);top=std::min(top,points[i].y);bottom=std::max(bottom,points[i].y);}
        TRACE_PAINT("POLY paint=%p points=%d bounds=%ld,%ld,%ld,%ld\n",paintingWindow,count,left,top,right,bottom);
        if(right-left>40&&bottom-top<=1)return TRUE;
    }
    return polyOriginal(device,points,count);
}
bool StatusBranch(void* element){
    if(!elementParent||!elementId)return false;
    for(int depth=0;element&&depth<16;++depth){wchar_t name[96]{};GetAtomNameW(elementId(element),name,96);if(!wcscmp(name,L"StatusBarModuleInner")||!wcscmp(name,L"StatusBarModule"))return true;element=elementParent(element);}
    return false;
}
bool StatusChildBackground(const std::wstring& id){return id==L"PropertyFieldList"||id==L"PropertyValue"||id==L"ButtonList"||id.starts_with(L"System.StatusBar")||id==L"FieldSeparator"||id==L"FieldSeparatorInner";}
bool ShortStatusBackground(const std::wstring& id,LONG width,LONG height){
    return width>70&&height>0&&height<=64&&(id==L"StatusBarModuleInner"||id==L"StatusBarModule"||id==L"StatusBarHost"||id==L"StatusBar"||id==L"StatusBarBackground");
}
int WINAPI Scroll(HWND window,int x,int y,const RECT* area,const RECT* clip,HRGN update,LPRECT updated,UINT flags) {
    wchar_t name[64]{};GetClassNameW(window,name,64);
    if(!Active()||!Cabinet(GetAncestor(window,GA_ROOT))||std::wstring(name)!=L"DirectUIHWND"||(flags&SW_SCROLLCHILDREN))
        return scrollOriginal(window,x,y,area,clip,update,updated,flags);
    // Scrolling the already-composited ARGB pixels also moves their backdrop.
    // Repaint the affected area in one buffer instead; retain native range/layout.
    RECT bounds{};GetClientRect(window,&bounds);
    if(area)IntersectRect(&bounds,&bounds,area);if(clip)IntersectRect(&bounds,&bounds,clip);
    if(updated)*updated=bounds;if(update)SetRectRgn(update,bounds.left,bounds.top,bounds.right,bounds.bottom);
    if(!IsRectEmpty(&bounds))InvalidateRect(window,&bounds,FALSE);
    return IsRectEmpty(&bounds)?NULLREGION:SIMPLEREGION;
}
void __fastcall Paint(void* element,HDC device,void* value,const RECT* rectangle,const RECT* clip,const RECT* exclude,const RECT* target) {
    HWND owner{};if(Active()&&element&&elementRoot&&elementHwnd){auto root=elementRoot(element);if(root)owner=elementHwnd(root);}
    if(!rectangle||(!Eligible(device)&&(!Active()||!Cabinet(GetAncestor(owner,GA_ROOT))))||composingBackground||GetMapMode(device)!=MM_TEXT){paintOriginal(element,device,value,rectangle,clip,exclude,target);return;}
    LONG width=rectangle->right-rectangle->left,height=rectangle->bottom-rectangle->top;
    if(width<=0||height<=0||width>8192||height>8192){paintOriginal(element,device,value,rectangle,clip,exclude,target);return;}
    wchar_t name[128]{};ATOM identifier=elementId?elementId(element):0;GetAtomNameW(identifier,name,128);
    RECT client{};GetClientRect(owner?owner:paintingWindow?paintingWindow:WindowFromDC(device),&client);
    const std::wstring id(name);
    if(id==L"ProperTree"||id==L"ProperTreeModuleInner"||id==L"ProperTreeHost"){if(shared&&shared->materialMode)Backdrop(device,rectangle,owner);else ClearLayer(device,rectangle);return;}
    TRACE_PAINT("ELEMENT owner=%p paint=%p id=%ls rect=%ld,%ld,%ld,%ld\n",owner,paintingWindow,name,rectangle->left,rectangle->top,rectangle->right,rectangle->bottom);
    bool container=id==L"main"||id==L"FolderLayoutContainer"||id==L"ProperTree"||id==L"ProperTreeModuleInner"||id==L"ProperTreeHost"||id==L"ViewHostContainer"||id==L"clientviewhost"||id==L"listview"||id==L"ViewerContainer"||id==L"UICollectionHost";
    // An icon/thumbnail can be painted as Background too. Only replace known
    // containers or anonymous surfaces spanning their owning HWND's width.
    bool backdrop=width>70&&height>35&&(container||(id.empty()&&client.right>0&&width>=client.right));
    if(backdrop||id==L"PageSpaceControlSizer"||ShortStatusBackground(id,width,height)||(StatusChildBackground(id)&&StatusBranch(element))){Backdrop(device,rectangle,owner);return;}
    paintOriginal(element,device,value,rectangle,clip,exclude,target);
}
HDC BufferedFrame(HWND window,HDC device,LPPAINTSTRUCT paint) {
    if(device&&paint&&paint->rcPaint.right>paint->rcPaint.left&&paint->rcPaint.bottom>paint->rcPaint.top){
        HDC buffered{};BP_PAINTPARAMS parameters{};parameters.cbSize=sizeof(parameters);parameters.dwFlags=BPPF_ERASE;
        auto buffer=BeginBufferedPaint(device,&paint->rcPaint,BPBF_TOPDOWNDIB,&parameters,&buffered);
        if(buffer&&buffered){paintFrames.push_back({window,device,buffer,buffered});paint->hdc=buffered;Backdrop(buffered,&paint->rcPaint);return buffered;}
        Backdrop(device,&paint->rcPaint);
    }
    return device;
}
HDC WINAPI Begin(HWND window,LPPAINTSTRUCT paint) {
    HDC device=beginOriginal(window,paint);
    wchar_t name[64]{};GetClassNameW(window,name,64);
    return Active()&&Cabinet(GetAncestor(window,GA_ROOT))&&(std::wstring(name)==L"DirectUIHWND"||std::wstring(name)==L"SysHeader32"||std::wstring(name)==L"SysTreeView32"||std::wstring(name)==L"msctls_statusbar32")?BufferedFrame(window,device,paint):device;
}
BOOL WINAPI End(HWND window,const PAINTSTRUCT* paint){
    if(paint&&!paintFrames.empty()&&paintFrames.back().window==window&&paintFrames.back().buffered==paint->hdc){
        auto frame=paintFrames.back();
#ifdef AURELIS_PAINT_TRACE
        wchar_t type[64]{};GetClassNameW(window,type,64);RGBQUAD* bits{};int stride{};RECT rect{};
        if(!wcscmp(type,L"SysTreeView32")&&SUCCEEDED(GetBufferedPaintBits(frame.buffer,&bits,&stride))&&bits&&SUCCEEDED(GetBufferedPaintTargetRect(frame.buffer,&rect))){TRACE_PAINT("TREE PIXELS rect=%ld,%ld,%ld,%ld stride=%d\n",rect.left,rect.top,rect.right,rect.bottom,stride);for(int row=0;row<rect.bottom-rect.top;row+=16){auto pixel=reinterpret_cast<unsigned*>(bits)[row*stride];TRACE_PAINT("TREE PX y=%d value=%08x\n",row+rect.top,pixel);}}
#endif
        GdiFlush();RGBQUAD* normalized{};int normalizedStride{};RECT normalizedRect{};
        if(SUCCEEDED(GetBufferedPaintBits(frame.buffer,&normalized,&normalizedStride))&&normalized&&SUCCEEDED(GetBufferedPaintTargetRect(frame.buffer,&normalizedRect))){
            LONG width=std::min<LONG>(normalizedRect.right-normalizedRect.left,normalizedStride),height=normalizedRect.bottom-normalizedRect.top;
            auto pixels=reinterpret_cast<uint32_t*>(normalized);for(LONG y=0;y<height;++y)for(LONG x=0;x<width;++x)pixels[y*normalizedStride+x]=PremultipliedPixel(pixels[y*normalizedStride+x]);}
        paintFrames.pop_back();EndBufferedPaint(frame.buffer,TRUE);
        PAINTSTRUCT original=*paint;original.hdc=frame.original;return endOriginal(window,&original);
    }
    return endOriginal(window,paint);
}
#include "SelectionGlass.h"
HTHEME RememberTheme(HTHEME theme,LPCWSTR classes,HWND owner) {
    TRACE_PAINT("OPEN theme=%p hwnd=%p classes=%ls\n",theme,owner,classes?classes:L"");
    if(theme){std::lock_guard<std::mutex> guard(themesMutex);auto& entry=themes[theme];std::wstring name=classes?classes:L"";std::transform(name.begin(),name.end(),name.begin(),[](wchar_t c){return c>=L'A'&&c<=L'Z'?c+32:c;});entry.command|=name==L"explorer::commandmodule";entry.scroll|=name.find(L"scrollbar")!=std::wstring::npos;entry.header|=name.find(L"header")!=std::wstring::npos;entry.status|=name.find(L"status")!=std::wstring::npos;entry.navigation|=name.find(L"treeview")!=std::wstring::npos;entry.selection|=SelectionClasses(name);entry.owner=owner;++entry.references;}return theme;
}
HTHEME WINAPI Open(HWND window,LPCWSTR classes){return RememberTheme(openThemeOriginal(window,classes),classes,window);}
HTHEME WINAPI OpenEx(HWND window,LPCWSTR classes,DWORD flags){return RememberTheme(openThemeExOriginal(window,classes,flags),classes,window);}
HTHEME WINAPI OpenDpi(HWND window,LPCWSTR classes,UINT dpi){return RememberTheme(openThemeDpiOriginal(window,classes,dpi),classes,window);}
HRESULT WINAPI CloseTheme(HTHEME theme){ {std::lock_guard<std::mutex> guard(themesMutex);auto found=themes.find(theme);if(found!=themes.end()){if(found->second.references)--found->second.references;if(!found->second.references&&!found->second.seeds)themes.erase(found);}}return closeThemeOriginal(theme);}
void SeedNavigationTheme(HWND owner,WindowState& window){
    // Non-client scrollbars can hold HTHEME objects created before injection.
    // Hold our own references to these shared cache entries, with explicit
    // ownership; an unseen native CloseTheme must not remove their metadata.
    for(const auto* name:{L"TreeView",L"Scrollbar"}){
        auto theme=openThemeOriginal(owner,name);if(!theme)continue;
        {std::lock_guard<std::mutex> guard(themesMutex);auto& entry=themes[theme];entry.owner=owner;entry.navigation|=std::wstring(name)==L"TreeView";entry.scroll|=std::wstring(name)==L"Scrollbar";++entry.seeds;++entry.seedOwners[owner];}
        window.navigationThemes.push_back({owner,theme});TRACE_PAINT("SEED theme=%p owner=%p class=%ls actual=%p\n",theme,owner,name,GetWindowTheme(owner));
    }
}
void SeedSelectionThemes(HWND owner,WindowState& window){
    // Existing file views may have cached themes before our OpenTheme hooks.
    // Keep independently owned cache refs; Restore/WM_NCDESTROY already release
    // this same per-window seed list without closing a control's reference.
    for(const auto* name:{L"ItemsView",L"ListView",L"ItemsView::ListView",L"Explorer::CommandModule"}){
        auto theme=openThemeOriginal(owner,name);if(!theme)continue;
        {std::lock_guard<std::mutex> guard(themesMutex);auto& entry=themes[theme];entry.owner=owner;if(!wcscmp(name,L"Explorer::CommandModule"))entry.command=true;else entry.selection=true;++entry.seeds;++entry.seedOwners[owner];}
        window.navigationThemes.push_back({owner,theme});
    }
}
void ReleaseNavigationTheme(HWND owner,HTHEME theme){
    {std::lock_guard<std::mutex> guard(themesMutex);auto found=themes.find(theme);if(found!=themes.end()){auto& entry=found->second;if(entry.seeds)--entry.seeds;auto item=entry.seedOwners.find(owner);if(item!=entry.seedOwners.end()&&!--item->second)entry.seedOwners.erase(item);if(entry.owner==owner)entry.owner=entry.seedOwners.empty()?nullptr:entry.seedOwners.begin()->first;if(!entry.seeds&&!entry.references)themes.erase(found);}}
    closeThemeOriginal(theme);
}
void NavigationHighlight(HDC device,const RECT& bounds,int state){
    // The navigation host is clear; this layer owns the profile tint exactly once.
    Backdrop(device,&bounds);
    unsigned alpha=state==3||state==5?38:state==6?48:state==2?22:0;
    LONG width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;
    if(!alpha||width<=0||height<=0||width>8192||height>8192)return;
    thread_local Surface layer;if(!layer.Ensure(width,height))return;
    float radius=std::min(5.f,height*.22f);
    for(LONG y=0;y<height;++y)for(LONG x=0;x<width;++x){float dx=std::max(std::abs(x+.5f-width*.5f)-(width*.5f-radius),0.f),dy=std::max(std::abs(y+.5f-height*.5f)-(height*.5f-radius),0.f);float coverage=std::clamp(radius+.5f-std::sqrt(dx*dx+dy*dy),0.f,1.f);unsigned a=unsigned(alpha*coverage);layer.pixels[y*layer.width+x]=a*0x01010101u;}
    BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};AlphaBlend(device,bounds.left,bounds.top,width,height,layer.device,0,0,width,height,blend);
}
bool ScrollTheme(HTHEME theme,HDC device,int part,int state,const RECT* rectangle) {
    if(!rectangle||!Active()||composingTheme)return false;
    bool command{},navigation{},header{},status{},scroll{},selection{};HWND owner{};
    {std::lock_guard<std::mutex> guard(themesMutex);auto found=themes.find(theme);if(found==themes.end())return false;
        const auto& info=found->second;owner=info.owner;if(!IsWindow(owner)&&!info.seedOwners.empty())owner=info.seedOwners.begin()->first;
        command=info.command;header=info.header;status=info.status;navigation=info.navigation;scroll=info.scroll;selection=info.selection;
    }
    // Rendering can acquire the root mutex. Never hold the theme-cache lock
    // across eligibility checks or drawing; attachment takes the opposite order.
    // Explorer::CommandModule part 4 is the status bar view switch.
    if(command && part==4 && state>=1 && state<=3 && SelectionDevice(device,owner)){
        auto w=rectangle->right-rectangle->left,h=rectangle->bottom-rectangle->top;
        if(w==h && w>0 && w<=96)
            return SelectionHighlight(device,LVP_LISTITEM,state==1?LISS_HOT:state==2?LISS_SELECTED:LISS_HOTSELECTED,*rectangle,owner);
    }
    if(selection)return SelectionHighlight(device,part,state,*rectangle,owner);
    if(!Eligible(device)&&!Cabinet(GetAncestor(owner,GA_ROOT)))return false;
    if(header){if(part<=3){Backdrop(device,rectangle);return true;}return false;}
    if(status){if(part==1||part==2){Backdrop(device,rectangle);return true;}return false;}
    if(!navigation&&!scroll)return false;
    if(navigation){if(part!=1)return false;NavigationHighlight(device,*rectangle,state);return true;}
    LONG width=rectangle->right-rectangle->left,height=rectangle->bottom-rectangle->top;
    if(width<=0||height<=0||width>8192||height>8192)return false;
    auto track=[&]{Backdrop(device,rectangle);};
    // Grippers overlay an already drawn thumb. Clearing their interior erased
    // the thin thumb after hover/track clicks and left only its two end pixels.
    if(part==8||part==9)return true;
    if(part>=4&&part<=7){track();return true;}
    if(part!=1&&part!=2&&part!=3&&part!=10)return false;
    track();
    if(part==10)return true;
    thread_local Surface surface;if(!surface.Ensure(width,height))return false;
    for(LONG row=0;row<height;++row)std::fill_n(surface.pixels+row*surface.width,width,0u);
    if(part==2||part==3){
        LONG left=part==3?std::max(0L,(width-3)/2):2, right=part==3?std::min(width,left+3):width-2;
        LONG top=part==3?2:std::max(0L,(height-3)/2),bottom=part==3?height-2:std::min(height,top+3);
        uint32_t tint=state==1?0x70707070u:0xB0B0B0B0u;
        for(LONG row=top;row<bottom;++row)for(LONG column=left;column<right;++column)surface.pixels[row*surface.width+column]=tint;
    }else{
        int saved=SaveDC(surface.device);SetViewportOrgEx(surface.device,-rectangle->left,-rectangle->top,nullptr);IntersectClipRect(surface.device,rectangle->left,rectangle->top,rectangle->right,rectangle->bottom);
        composingTheme=true;themeOriginal(theme,surface.device,part,state,rectangle,nullptr);composingTheme=false;RestoreDC(surface.device,saved);
        for(LONG row=0;row<height;++row)for(LONG column=0;column<width;++column){auto& pixel=surface.pixels[row*surface.width+column];uint32_t light=std::max({pixel&255u,(pixel>>8)&255u,(pixel>>16)&255u});pixel=light>80?(pixel&0xFFFFFFu)|(light<<24):0;}
    }
    BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};AlphaBlend(device,rectangle->left,rectangle->top,width,height,surface.device,0,0,width,height,blend);return true;
}
bool ClippedScrollTheme(HTHEME theme,HDC device,int part,int state,const RECT* rectangle,const RECT* clip){
    if(!clip)return ScrollTheme(theme,device,part,state,rectangle);
    int saved=SaveDC(device);if(!saved)return false;
    struct Guard{HDC dc;int saved;~Guard(){RestoreDC(dc,saved);}} guard{device,saved};
    if(IntersectClipRect(device,clip->left,clip->top,clip->right,clip->bottom)==ERROR)return false;
    return ScrollTheme(theme,device,part,state,rectangle);
}
HRESULT WINAPI Theme(HTHEME theme,HDC device,int part,int state,const RECT* rectangle,const RECT* clip) {
    TRACE_PAINT("THEME %p part=%d state=%d hwnd=%p paint=%p rect=%ld,%ld,%ld,%ld\n",theme,part,state,WindowFromDC(device),paintingWindow,rectangle?rectangle->left:0,rectangle?rectangle->top:0,rectangle?rectangle->right:0,rectangle?rectangle->bottom:0);
    if(ClippedScrollTheme(theme,device,part,state,rectangle,clip))return S_OK;return themeOriginal(theme,device,part,state,rectangle,clip);
}
HRESULT WINAPI ThemeEx(HTHEME theme,HDC device,int part,int state,const RECT* rectangle,const DTBGOPTS* options) {
    TRACE_PAINT("THEMEX %p part=%d state=%d hwnd=%p paint=%p rect=%ld,%ld,%ld,%ld\n",theme,part,state,WindowFromDC(device),paintingWindow,rectangle?rectangle->left:0,rectangle?rectangle->top:0,rectangle?rectangle->right:0,rectangle?rectangle->bottom:0);
    if(options&&(options->dwSize!=sizeof(DTBGOPTS)||(options->dwFlags&~DTBG_CLIPRECT)))return themeExOriginal(theme,device,part,state,rectangle,options);
    const RECT* clip=options&&(options->dwFlags&DTBG_CLIPRECT)?&options->rcClip:nullptr;
    if(ClippedScrollTheme(theme,device,part,state,rectangle,clip))return S_OK;return themeExOriginal(theme,device,part,state,rectangle,options);
}
HRESULT WINAPI Frame(HWND window,const MARGINS* margins) {
    // A renderer worker creates/styles its own unrelated popup while the host
    // may join it under mutex during Restore or a material-mode change.
    // Only Cabinet roots can have saved frame state in this bridge.
    if(!Cabinet(window))return frameOriginal(window,margins);
    std::lock_guard<std::recursive_mutex> guard(mutex);
    auto found = windows.find(window);
    if (found != windows.end() && Active() && margins) {
        found->second.margins = *margins; found->second.marginsKnown = true;
        MARGINS full{-1,-1,-1,-1}; return frameOriginal(window,&full);
    }
    return frameOriginal(window,margins);
}
HRESULT WINAPI Attribute(HWND window,DWORD attribute,LPCVOID value,DWORD size) {
    if(!Cabinet(window))return attributeOriginal(window,attribute,value,size);
    std::lock_guard<std::recursive_mutex> guard(mutex);
    auto found = windows.find(window);
    if(found!=windows.end()&&Active()&&attribute==34&&value&&size==sizeof(DWORD)&&found->second.contour){
        DWORD effective=found->second.contour->FilterBorderRequest(*static_cast<const DWORD*>(value));
        return attributeOriginal(window,attribute,&effective,sizeof(effective));
    }
    if(found!=windows.end()&&Active()&&value&&size==sizeof(DWORD)&&(attribute==33||attribute==20)){
        if(attribute==33&&found->second.contour){DWORD effective=found->second.contour->FilterCornerRequest(*static_cast<const DWORD*>(value));return attributeOriginal(window,attribute,&effective,sizeof(effective));}
        DWORD requested=*static_cast<const DWORD*>(value),effective=attribute==33?shared->corner:shared->dark;
        if(attribute==33&&found->second.cornerKnown)found->second.corner=requested;
        if(attribute==20&&found->second.darkKnown)found->second.dark=requested;
        return attributeOriginal(window,attribute,&effective,sizeof(effective));
    }
    if (found != windows.end() && Active() && attribute == 38 && size == sizeof(DWORD) && value) {
        found->second.backdrop = *static_cast<const DWORD*>(value);
        DWORD backdrop = 1; return attributeOriginal(window,attribute,&backdrop,sizeof(backdrop));
    }
    return attributeOriginal(window,attribute,value,size);
}
int WINAPI Text(HDC device,LPCWSTR value,int length,LPRECT rectangle,UINT format) {
    TRACE_PAINT("TEXT dc=%p owner=%p paint=%p eligible=%d len=%d color=%08lx\n",device,WindowFromDC(device),paintingWindow,Eligible(device),length,GetTextColor(device));
    if(!Eligible(device)||drawingText||!rectangle||(format&DT_CALCRECT))return textOriginal(device,value,length,rectangle,format);
    struct Guard{Guard(){drawingText=true;}~Guard(){drawingText=false;}} guard;
    bool painted{};int result=PaintTextMask(device,value,length,*rectangle,format,GetTextColor(device),nullptr,painted);
    return painted?result:textOriginal(device,value,length,rectangle,format);
}
BOOL WINAPI ExtendedText(HDC device,int x,int y,UINT options,const RECT* rectangle,LPCWSTR value,UINT count,const INT* advances){
    if(drawingText||!Eligible(device)||!value||!count)return extendedTextOriginal(device,x,y,options,rectangle,value,count,advances);
    struct Guard{Guard(){drawingText=true;}~Guard(){drawingText=false;}} guard;
    bool painted{};BOOL result=PaintExtendedMask(device,x,y,options,rectangle,value,count,advances,painted);
    return painted?result:extendedTextOriginal(device,x,y,options,rectangle,value,count,advances);
}
bool ThemedSurfaceText(HDC device,HTHEME theme){
    if(!Active())return false;
    HWND owner=paintingWindow?paintingWindow:WindowFromDC(device);
    if(!owner&&!paintFrames.empty())owner=paintFrames.back().window;
    if(!owner){std::lock_guard<std::mutex> guard(themesMutex);auto found=themes.find(theme);if(found!=themes.end())owner=found->second.owner;}
    wchar_t type[64]{};GetClassNameW(owner,type,64);
    return (std::wstring(type)==L"SysTreeView32"||std::wstring(type)==L"msctls_statusbar32"||std::wstring(type)==L"DirectUIHWND"||std::wstring(type)==L"SysHeader32")&&Cabinet(GetAncestor(owner,GA_ROOT));
}
HRESULT WINAPI ThemedText(HTHEME theme,HDC device,int part,int state,LPCWSTR value,int length,DWORD format,LPRECT rectangle,const DTTOPTS* options){
    if(drawingText||!rectangle||!ThemedSurfaceText(device,theme)||(format&DT_CALCRECT)||
       (options&&(options->dwSize!=sizeof(DTTOPTS)||(options->dwFlags&(DTT_CALCRECT|DTT_CALLBACK|DTT_GLOWSIZE)))))
        return themedTextOriginal(theme,device,part,state,value,length,format,rectangle,options);
    struct Guard{Guard(){drawingText=true;}~Guard(){drawingText=false;}} guard;
    COLORREF color=GetTextColor(device);if(options&&(options->dwFlags&DTT_TEXTCOLOR))color=options->crText;
    else GetThemeColor(theme,part,state,3803,&color);
    LOGFONTW font{};bool themed=options&&(options->dwFlags&DTT_FONTPROP)&&SUCCEEDED(GetThemeFont(theme,device,part,state,options->iFontPropId,&font));
    bool painted{};PaintTextMask(device,value,length,*rectangle,format,color,themed?&font:nullptr,painted);
    return painted?S_OK:themedTextOriginal(theme,device,part,state,value,length,format,rectangle,options);
}
HRESULT WINAPI ThemedTextPlain(HTHEME theme,HDC device,int part,int state,LPCWSTR value,int length,DWORD format,DWORD extra,const RECT* rectangle){
    if(!rectangle||drawingText||extra||!ThemedSurfaceText(device,theme))return themedTextPlainOriginal(theme,device,part,state,value,length,format,extra,rectangle);
    RECT bounds=*rectangle;return ThemedText(theme,device,part,state,value,length,format,&bounds,nullptr);
}
DWORD WINAPI Watchdog(LPVOID) {
    for (;;) {
        Sleep(1000);
        if (Active()) continue;
        std::vector<HWND> pending;
        { std::lock_guard<std::recursive_mutex> guard(mutex); for (const auto& entry : windows) pending.push_back(entry.first); }
        for (HWND window : pending) {
            DWORD_PTR result{};
            SendMessageTimeoutW(window,watchdogMessage,0,0,SMTO_ABORTIFHUNG,1500,&result);
        }
    }
}
void EnsureXaml(){
    static HMODULE xaml{};
    if(!xaml){HMODULE own{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&EnsureXaml),&own);wchar_t file[32768]{};GetModuleFileNameW(own,file,32768);std::wstring path(file);path=path.substr(0,path.find_last_of(L"\\")+1)+L"Liqvessa.ExplorerXaml.dll";xaml=LoadLibraryExW(path.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);}
    auto initialize=xaml?reinterpret_cast<void(WINAPI*)()>(GetProcAddress(xaml,"LiqvessaInitializeExplorerXaml")):nullptr;
    if(initialize)initialize();else shared->xamlError=ERROR_MOD_NOT_FOUND;
}
bool InstallHooks() {
    std::lock_guard<std::recursive_mutex> guard(mutex);
    if (hooksReady) {EnsureXaml();return true;}
    HMODULE pinned{};
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(&InstallHooks),&pinned)) return false;
    auto direct = LoadLibraryExW(L"dui70.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!direct) return false;
    auto background = GetProcAddress(direct,"?PaintBackground@Element@DirectUI@@QEAAXPEAUHDC__@@PEAVValue@2@AEBUtagRECT@@222@Z");
    elementId=reinterpret_cast<ElementId>(GetProcAddress(direct,"?GetID@Element@DirectUI@@QEAAGXZ"));
    elementRoot=reinterpret_cast<ElementRoot>(GetProcAddress(direct,"?GetRoot@Element@DirectUI@@QEAAPEAV12@XZ"));
    elementParent=reinterpret_cast<ElementRoot>(GetProcAddress(direct,"?GetParent@Element@DirectUI@@QEAAPEAV12@XZ"));
    elementHwnd=reinterpret_cast<ElementHwnd>(GetProcAddress(direct,"?GetHWND@HWNDElement@DirectUI@@UEAAPEAUHWND__@@XZ"));
    if (!background) { shared->error = ERROR_NOT_SUPPORTED; return false; }
    MH_STATUS init = MH_Initialize();
    openThemeDpiOriginal=reinterpret_cast<OpenThemeDpi>(GetProcAddress(GetModuleHandleW(L"uxtheme.dll"),"OpenThemeDataForDpi"));
    if(!openThemeDpiOriginal){shared->error=ERROR_NOT_SUPPORTED;return false;}
    if (init != MH_OK && init != MH_ERROR_ALREADY_INITIALIZED) { shared->error = init; return false; }
    if (MH_CreateHook(reinterpret_cast<void*>(background),reinterpret_cast<void*>(&Paint),reinterpret_cast<void**>(&paintOriginal)) != MH_OK
        || !elementRoot||!elementHwnd
        || MH_CreateHook(reinterpret_cast<void*>(&DwmExtendFrameIntoClientArea),reinterpret_cast<void*>(&Frame),reinterpret_cast<void**>(&frameOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&DwmSetWindowAttribute),reinterpret_cast<void*>(&Attribute),reinterpret_cast<void**>(&attributeOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&BeginPaint),reinterpret_cast<void*>(&Begin),reinterpret_cast<void**>(&beginOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&EndPaint),reinterpret_cast<void*>(&End),reinterpret_cast<void**>(&endOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&FillRect),reinterpret_cast<void*>(&Fill),reinterpret_cast<void**>(&fillOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&Polyline),reinterpret_cast<void*>(&Poly),reinterpret_cast<void**>(&polyOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&ScrollWindowEx),reinterpret_cast<void*>(&Scroll),reinterpret_cast<void**>(&scrollOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&CreateWindowExW),reinterpret_cast<void*>(&Create),reinterpret_cast<void**>(&createOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&DrawThemeBackground),reinterpret_cast<void*>(&Theme),reinterpret_cast<void**>(&themeOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&DrawThemeBackgroundEx),reinterpret_cast<void*>(&ThemeEx),reinterpret_cast<void**>(&themeExOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&OpenThemeData),reinterpret_cast<void*>(&Open),reinterpret_cast<void**>(&openThemeOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&OpenThemeDataEx),reinterpret_cast<void*>(&OpenEx),reinterpret_cast<void**>(&openThemeExOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(openThemeDpiOriginal),reinterpret_cast<void*>(&OpenDpi),reinterpret_cast<void**>(&openThemeDpiOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&CloseThemeData),reinterpret_cast<void*>(&CloseTheme),reinterpret_cast<void**>(&closeThemeOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&DrawThemeTextEx),reinterpret_cast<void*>(&ThemedText),reinterpret_cast<void**>(&themedTextOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&DrawThemeText),reinterpret_cast<void*>(&ThemedTextPlain),reinterpret_cast<void**>(&themedTextPlainOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&DrawTextW),reinterpret_cast<void*>(&Text),reinterpret_cast<void**>(&textOriginal)) != MH_OK
        || MH_CreateHook(reinterpret_cast<void*>(&ExtTextOutW),reinterpret_cast<void*>(&ExtendedText),reinterpret_cast<void**>(&extendedTextOriginal)) != MH_OK) {
        MH_RemoveHook(MH_ALL_HOOKS); shared->error = ERROR_PROC_NOT_FOUND; return false;
    }
    if (MH_EnableHook(MH_ALL_HOOKS) != MH_OK) { shared->error = ERROR_INVALID_FUNCTION; return false; }
    watchdogMessage = RegisterWindowMessageW(L"Liqvessa.ExplorerGlass.Watchdog.83");
    HANDLE worker = watchdogMessage ? CreateThread(nullptr,0,Watchdog,nullptr,0,nullptr) : nullptr;
    if (!worker) { MH_DisableHook(MH_ALL_HOOKS); MH_RemoveHook(MH_ALL_HOOKS); shared->error = ERROR_NOT_ENOUGH_MEMORY; return false; }
    CloseHandle(worker);
    EnsureXaml();
    hooksReady = true; shared->hooks = 1; return true;
}
BOOL CALLBACK AttachChild(HWND child,LPARAM parameter) {
    auto state = reinterpret_cast<WindowState*>(parameter);
    wchar_t name[64]{};
    GetClassNameW(child,name,64);
#ifdef AURELIS_PAINT_TRACE
    static thread_local std::unordered_map<HWND,bool> tracedChildren;
    if(!tracedChildren.contains(child)){tracedChildren[child]=true;TRACE_PAINT("CHILD hwnd=%p class=%ls\n",child,name);}
#endif
    if(wcscmp(name,L"DirectUIHWND")&&wcscmp(name,L"SysTreeView32")&&wcscmp(name,L"ScrollBar")&&wcscmp(name,L"SysHeader32")&&wcscmp(name,L"msctls_statusbar32")&&wcscmp(name,L"FileExplorer_FolderViewIsland"))return TRUE;
    if (GetWindowThreadProcessId(child,nullptr) == GetCurrentThreadId()
        && std::find(state->children.begin(),state->children.end(),child) == state->children.end()
        && SetWindowSubclass(child,Subclass,explorerSubclass,0)){state->children.push_back(child);if(!wcscmp(name,L"SysTreeView32"))SeedNavigationTheme(child,*state);if(!wcscmp(name,L"DirectUIHWND"))SeedSelectionThemes(child,*state);if(!wcscmp(name,L"SysHeader32"))SendMessageW(child,WM_THEMECHANGED,0,0);}
    return TRUE;
}
void Restore(HWND window,bool destroying) {
    std::lock_guard<std::recursive_mutex> guard(mutex);
    if(auto operation=Restoring(window)){operation->destroying|=destroying;return;}
    if(applyingWindow==window){applyRestorePending=true;applyDestroyPending|=destroying;return;}
    auto found = windows.find(window);
    if (found == windows.end()) return;
    // Keep exclusive ownership outside the live map while synchronous messages
    // run. Suppress Apply even when styling remains enabled during error rollback.
    // The operation outlives the extracted node and all its resource destructors.
    RestoreOperation operation(window,destroying);
    auto saved=windows.extract(found);auto& state=saved.mapped();
    if(state.contour&&!state.contour->Restore(destroying)){
        if(!operation.destroying&&IsWindow(window)){
            state.restorePending=true;windows.insert(std::move(saved));
            shared->windows=static_cast<LONG>(windows.size());shared->error=ERROR_INVALID_FUNCTION;return;
        }
        state.contour->Restore(true);
    }
    if(state.contour)state.corner=state.contour->NativeCornerPreference();
    state.contour.reset();state.systemGlass.reset();
    DWM_BLURBEHIND off{};off.dwFlags=DWM_BB_ENABLE;off.fEnable=FALSE;DwmEnableBlurBehindWindow(window,&off);
    for(auto [owner,theme]:state.navigationThemes)ReleaseNavigationTheme(owner,theme);
    RemovePropW(window,L"Liqvessa.BeforeShow.83");
    for(const wchar_t* name:{L"Liqvessa.Move.StartFrames",L"Liqvessa.Move.StartPaints",L"Liqvessa.Move.GpuFrames",L"Liqvessa.Move.NativePaints"})RemovePropW(window,name);RemovePropW(window,L"Liqvessa.Glass.Frames");RemovePropW(window,L"Liqvessa.Native.Paints");RemovePropW(window,L"Liqvessa.Glass.TreePaint");RemovePropW(window,L"Liqvessa.Glass.TreeMiss");
    RemoveWindowSubclass(window,Subclass,explorerSubclass);
    for (HWND child : state.children) if (IsWindow(child) && GetAncestor(child,GA_ROOT) == window) RemoveWindowSubclass(child,Subclass,explorerSubclass);
    if(!operation.destroying&&IsWindow(window)){
        if(state.radiusSupported&&!ResetWindowRadius(window))shared->error=ERROR_INVALID_FUNCTION;
        attributeOriginal(window,38,&state.backdrop,sizeof(state.backdrop));
        if (state.darkKnown) attributeOriginal(window,20,&state.dark,sizeof(state.dark));
        if (state.cornerKnown) attributeOriginal(window,33,&state.corner,sizeof(state.corner));
        MARGINS normal{}; frameOriginal(window,state.marginsKnown ? &state.margins : &normal);
        RedrawWindow(window,nullptr,nullptr,RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_FRAME);
    }
    shared->windows = static_cast<LONG>(windows.size());
}
void ConfigureWindow(HWND window,WindowState& state) {
    EnsureXaml(); // A folder may have loaded WinUI after its first HWND.
    if(shared->windowRadius<=60){
        if(!state.contour){state.contour=std::make_shared<LiqvessaExplorerContour::Frame>();if(!state.contour->Initialize(window)){state.contour.reset();shared->error=ERROR_NOT_SUPPORTED;return;}if(state.cornerKnown)state.contour->RememberNativeCorner(state.corner);}
        if(!state.contour->Configure(shared->windowRadius,shared->dark!=0)){if(state.contour->Restore()){state.corner=state.contour->NativeCornerPreference();state.contour.reset();}else state.restorePending=true;shared->error=ERROR_INVALID_FUNCTION;return;}
    }else if(state.contour){if(!state.contour->Restore()){shared->error=ERROR_INVALID_FUNCTION;return;}state.corner=state.contour->NativeCornerPreference();state.contour.reset();}
    if(shared->materialMode){state.systemGlass.reset();LiqvessaGlassOptions options;options.regular=shared->materialMode==2;options.refraction=float(shared->materialRefraction);options.blur=float(shared->materialBlur);options.radius=shared->windowRadius==61?(shared->corner==3?4.f:shared->corner==1?0.f:8.f):float(shared->windowRadius);options.tint=shared->opacity/100.f;options.color=shared->color;options.dpi=LiqvessaOpticsDpi(window);
        // A DComp child is above the host's redirected GDI bitmap even at the
        // bottom of the child Z order. Keep the optical surface behind the
        // top-level Explorer window so native content and captions stay visible.
        if(!state.glass)state.glass=std::make_shared<WindowGlass>(window,options);else state.glass->Configure(options);shared->materialStatus=state.glass->status;SetPropW(window,L"Liqvessa.Glass.Frames",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(state.glass->frames.load())));
    }else{state.glass.reset();shared->materialStatus=0;}
    if(shared->systemBlur&&!shared->materialMode){
        if(!state.systemGlass){
            state.systemGlass=std::make_shared<LiqvessaSystemGlass::Background>();
            DWORD none=1;HRESULT hr=attributeOriginal(window,38,&none,sizeof(none));
            if(SUCCEEDED(hr))hr=state.systemGlass->Initialize(window,shared->color,shared->opacity,shared->systemBlur==2);
            if(FAILED(hr)){state.systemGlass.reset();Restore(window);shared->error=hr;return;}
        }else if(FAILED(state.systemGlass->Configure(shared->color,shared->opacity,shared->systemBlur==2))){Restore(window);shared->error=ERROR_NOT_SUPPORTED;return;}
    }else{state.systemGlass.reset();DWORD none=1;attributeOriginal(window,38,&none,sizeof(none));}
    DWORD actualCorner{},effectiveCorner=state.contour&&state.contour->Active()?1u:shared->corner;
    if(state.cornerKnown&&SUCCEEDED(DwmGetWindowAttribute(window,33,&actualCorner,sizeof(actualCorner)))&&actualCorner!=effectiveCorner)state.appliedCorner=-1;
    EnumChildWindows(window,AttachChild,reinterpret_cast<LPARAM>(&state));
    if(state.appliedCorner!=static_cast<LONG>(effectiveCorner)||state.appliedOpacity!=shared->opacity||state.appliedColor!=shared->color||state.appliedDark!=shared->dark||state.appliedSystemBlur!=shared->systemBlur||state.appliedMaterialMode!=shared->materialMode){
        if(state.appliedOpacity!=shared->opacity||state.appliedColor!=shared->color)for(HWND child:state.children)if(IsWindow(child))SendMessageW(child,WM_THEMECHANGED,0,0);
        DWORD corner=effectiveCorner,dark=shared->dark;
        if(state.darkKnown)attributeOriginal(window,20,&dark,sizeof(dark));
        if(state.cornerKnown&&FAILED(attributeOriginal(window,33,&corner,sizeof(corner))))shared->error=ERROR_NOT_SUPPORTED;
        state.appliedCorner=corner;state.appliedOpacity=shared->opacity;state.appliedColor=shared->color;state.appliedDark=shared->dark;state.appliedSystemBlur=shared->systemBlur;state.appliedMaterialMode=shared->materialMode;
        RedrawWindow(window,nullptr,nullptr,RDW_INVALIDATE|RDW_ALLCHILDREN|RDW_FRAME);
    }
}
void Apply(HWND window) {
    if(LiqvessaClassicShell(window)){Restore(window);return;}
    // Creating caption children sends synchronous messages through the hook.
    // Do not reconfigure/destroy a Frame while Initialize is still on stack.
    if(applyingWindow||Restoring(window))return;
    struct ApplyGuard{HWND window;ApplyGuard(HWND value):window(value){applyingWindow=value;}~ApplyGuard(){bool restore=applyRestorePending,destroy=applyDestroyPending;applyingWindow=nullptr;applyRestorePending=applyDestroyPending=false;if(restore)Restore(window,destroy);}} applyGuard(window);
    std::lock_guard<std::recursive_mutex> guard(mutex);
    if (windows.contains(window)) {if(windows.at(window).restorePending)Restore(window);else ConfigureWindow(window,windows.at(window));return;}
    if (!InstallHooks()) return;
    WindowState state;
    state.radiusSupported=RegionRoundingSupported(window);
    LONG radiusError=0;
    if (FAILED(DwmGetWindowAttribute(window,38,&state.backdrop,sizeof(DWORD)))) { shared->error = ERROR_NOT_SUPPORTED; return; }
    state.darkKnown = SUCCEEDED(DwmGetWindowAttribute(window,20,&state.dark,sizeof(DWORD)));
    state.cornerKnown = SUCCEEDED(DwmGetWindowAttribute(window,33,&state.corner,sizeof(DWORD)));
    state.appliedCorner=shared->corner;state.appliedOpacity=shared->opacity;state.appliedColor=shared->color;state.appliedDark=shared->dark;
    windows.emplace(window,state);
    if (!SetWindowSubclass(window,Subclass,explorerSubclass,1)) { windows.erase(window); shared->error = ERROR_INVALID_WINDOW_HANDLE; return; }
    EnumChildWindows(window,AttachChild,reinterpret_cast<LPARAM>(&windows.at(window)));
    for(HWND child:windows.at(window).children){wchar_t name[64]{};GetClassNameW(child,name,64);if(std::wstring(name)==L"SysTreeView32"||std::wstring(name)==L"DirectUIHWND"||std::wstring(name)==L"ScrollBar")SendMessageW(child,WM_THEMECHANGED,0,0);}
    DWORD backdrop = 1,dark = shared->dark,corner=shared->windowRadius<=60?state.corner:shared->corner;
    if(state.cornerKnown)attributeOriginal(window,33,&corner,sizeof(corner));
    HRESULT backdropResult = attributeOriginal(window,38,&backdrop,sizeof(backdrop));
    if (state.darkKnown) attributeOriginal(window,20,&dark,sizeof(dark));
    MARGINS full{-1,-1,-1,-1}; HRESULT frameResult = frameOriginal(window,&full);
    if (FAILED(backdropResult) || FAILED(frameResult)) { Restore(window); shared->error = ERROR_NOT_SUPPORTED; return; }
    // Enable per-pixel glass with an empty blur region. The system Acrylic
    // material is disabled, so inactivity does not replace it with gray.
    HRGN region=CreateRectRgn(0,0,-1,-1);DWM_BLURBEHIND blur{};blur.dwFlags=DWM_BB_ENABLE|DWM_BB_BLURREGION;blur.fEnable=TRUE;blur.hRgnBlur=region;HRESULT alphaResult=DwmEnableBlurBehindWindow(window,&blur);DeleteObject(region);if(FAILED(alphaResult)){Restore(window);shared->error=ERROR_NOT_SUPPORTED;return;}
    RedrawWindow(window,nullptr,nullptr,RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_FRAME);
    shared->windows = static_cast<LONG>(windows.size()); shared->error = radiusError;
    SetPropW(window,L"Liqvessa.BeforeShow.83",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(IsWindowVisible(window)?2:1)));
    ConfigureWindow(window,windows.at(window));
}
bool PaintScrollBars(HWND window,HDC supplied=nullptr){
    wchar_t name[64]{};GetClassNameW(window,name,64);
    bool control=std::wstring(name)==L"ScrollBar";
    if(!control&&std::wstring(name)!=L"DirectUIHWND"&&std::wstring(name)!=L"SysTreeView32")return false;
    auto style=GetWindowLongPtrW(window,GWL_STYLE);
    if(!control&&!(style&(WS_VSCROLL|WS_HSCROLL)))return false;
    HDC device=supplied?supplied:GetWindowDC(window);if(!device)return false;
    RECT bounds{};GetWindowRect(window,&bounds);bool painted=false;
    LONG objects[2]={control?OBJID_CLIENT:OBJID_VSCROLL,OBJID_HSCROLL};
    for(int index=0;index<(control?1:2);++index){
        LONG object=objects[index];
        SCROLLBARINFO bar{};bar.cbSize=sizeof(bar);
        if(!GetScrollBarInfo(window,object,&bar)||(bar.rgstate[0]&0x8000))continue;
        RECT rectangle=bar.rcScrollBar;OffsetRect(&rectangle,-bounds.left,-bounds.top);
        TRACE_PAINT("BAR hwnd=%p type=%ls supplied=%d rect=%ld,%ld,%ld,%ld range=%d,%d\n",window,name,supplied!=nullptr,rectangle.left,rectangle.top,rectangle.right,rectangle.bottom,bar.xyThumbTop,bar.xyThumbBottom);
        LONG width=rectangle.right-rectangle.left,height=rectangle.bottom-rectangle.top;
        if(width<=0||height<=0)continue;
        thread_local Surface surface;if(!surface.Ensure(width,height))continue;
        unsigned alpha=shared->systemBlur&&!shared->materialMode?0:static_cast<unsigned>(shared->opacity)*255/100,color=shared->color;
        uint32_t base=(alpha<<24)|((((color>>16)&255)*alpha/255)<<16)|((((color>>8)&255)*alpha/255)<<8)|((color&255)*alpha/255);
        bool optical=shared->materialMode!=0;if(optical){base=0;Backdrop(device,&rectangle,window);}
        for(LONG row=0;row<height;++row)std::fill_n(surface.pixels+row*surface.width,width,base);
        bool vertical=control?(style&SBS_VERT)!=0:object==OBJID_VSCROLL;
        LONG thumbStart=std::max(0L,static_cast<LONG>(bar.xyThumbTop)),thumbEnd=std::min(vertical?height:width,static_cast<LONG>(bar.xyThumbBottom));
        SCROLLINFO info{};info.cbSize=sizeof(info);info.fMask=SIF_RANGE|SIF_PAGE|SIF_POS;
        if(GetScrollInfo(window,control?SB_CTL:vertical?SB_VERT:SB_HORZ,&info)){
            // GetScrollBarInfo caches its drawn thumb endpoints. Explorer changes
            // SCROLLINFO without a native redraw while our alpha painter owns
            // WM_PAINT, so those endpoints can remain at the previous position.
            const int64_t extent=vertical?height:width;
            const int64_t arrow=std::clamp<int64_t>(bar.dxyLineButton,0,extent/2);
            const int64_t track=extent-arrow*2;
            const int64_t range=std::max<int64_t>(0,int64_t(info.nMax)-info.nMin+1);
            const int64_t page=std::min<int64_t>(info.nPage,range);
            const int64_t minimum=std::max(1,MulDiv(8,int(std::lround(LiqvessaOpticsDpi(window))),96));
            const int64_t length=range?std::clamp<int64_t>(track*page/range,std::min(minimum,track),track):track;
            const int64_t limit=std::max<int64_t>(0,range-std::max<int64_t>(page,1));
            const int64_t position=std::clamp<int64_t>(int64_t(info.nPos)-info.nMin,0,limit);
            const int64_t travel=track-length;
            thumbStart=LONG(arrow+(limit?(travel*position+limit/2)/limit:0));
            thumbEnd=LONG(thumbStart+length);
        }
        LONG center=(vertical?width:height)/2;
        for(LONG major=thumbStart;major<thumbEnd;++major)for(LONG minor=std::max(0L,center-1);minor<std::min(vertical?width:height,center+2);++minor){
            auto index=vertical?major*surface.width+minor:minor*surface.width+major;
            surface.pixels[index]=0xB0B0B0B0u;
        }
        if(optical){BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};AlphaBlend(device,rectangle.left,rectangle.top,width,height,surface.device,0,0,width,height,blend);}
        else BitBlt(device,rectangle.left,rectangle.top,width,height,surface.device,0,0,SRCCOPY);painted=true;
    }
    if(!supplied)ReleaseDC(window,device);return painted;
}
LRESULT CALLBACK Subclass(HWND window,UINT message,WPARAM word,LPARAM parameter,UINT_PTR,DWORD_PTR isRoot) {
    HWND root = GetAncestor(window,GA_ROOT);
    if(message!=WM_NCDESTROY&&LiqvessaClassicShell(root)){Restore(root);return DefSubclassProc(window,message,word,parameter);}
    static const UINT snapshotMessage=RegisterWindowMessageW(L"Liqvessa.ExplorerGlass.FreezeSnapshot.83");
    if(isRoot&&message==snapshotMessage){
        std::lock_guard<std::recursive_mutex> guard(mutex);auto found=windows.find(window);return Active()&&found!=windows.end()&&found->second.glass&&found->second.glass->status==0&&found->second.glass->FreezeForSnapshot(unsigned(word))?1:0;
    }
    if(isRoot){std::lock_guard<std::recursive_mutex> guard(mutex);auto found=windows.find(window);LRESULT result{};auto contour=found!=windows.end()&&(Active()||found->second.restorePending)?found->second.contour:nullptr;if(contour&&contour->Handle(message,word,parameter,result))return result;}
    if(isRoot&&(message==WM_ENTERSIZEMOVE||message==WM_EXITSIZEMOVE)&&Active()){
        std::lock_guard<std::recursive_mutex> guard(mutex);auto entry=windows.find(window);
        auto frames=entry!=windows.end()&&entry->second.glass?entry->second.glass->frames.load():0ull;
        auto paints=reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Native.Paints"));
        if(message==WM_ENTERSIZEMOVE){SetPropW(window,L"Liqvessa.Move.StartFrames",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(frames)));SetPropW(window,L"Liqvessa.Move.StartPaints",reinterpret_cast<HANDLE>(paints));}
        else{SetPropW(window,L"Liqvessa.Move.GpuFrames",reinterpret_cast<HANDLE>(static_cast<ULONG_PTR>(frames)-reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Move.StartFrames"))));SetPropW(window,L"Liqvessa.Move.NativePaints",reinterpret_cast<HANDLE>(paints-reinterpret_cast<ULONG_PTR>(GetPropW(window,L"Liqvessa.Move.StartPaints"))));}
    }
    if(isRoot&&message==glassFrameMessage&&Active()){
        // Only the first GPU frame clears old native backgrounds. Later frames
        // are composed independently; item/text surfaces are not invalidated.
        RedrawWindow(window,nullptr,nullptr,RDW_INVALIDATE|RDW_ALLCHILDREN);return 0;
    }
    if(isRoot&&message==WM_WINDOWPOSCHANGED&&Active()){
        auto result=DefSubclassProc(window,message,word,parameter);
        std::lock_guard<std::recursive_mutex> guard(mutex);auto found=windows.find(window);
        auto contour=found!=windows.end()?found->second.contour:nullptr;
        if(contour&&!contour->Resize())shared->error=ERROR_INVALID_FUNCTION;
        found=windows.find(window); // Resize can synchronously restore/erase it.
        auto background=found!=windows.end()?found->second.systemGlass:nullptr;
        if(background)background->Resize();
        return result;
    }
    if(Active()){
        wchar_t name[64]{};GetClassNameW(window,name,64);
        if(std::wstring(name)==L"ScrollBar"){
            if(message==SBM_SETPOS||message==SBM_SETSCROLLINFO||message==SBM_SETRANGEREDRAW){
                // Update native range/position without its immediate opaque redraw.
                auto actualMessage=message==SBM_SETRANGEREDRAW?SBM_SETRANGE:message;
                LRESULT result=DefSubclassProc(window,actualMessage,message==SBM_SETSCROLLINFO?FALSE:word,message==SBM_SETPOS?FALSE:parameter);
                PaintScrollBars(window);return result;
            }
        }
    }
    if(message==WM_NCPAINT&&Active()&&PaintScrollBars(window))return 0;
    if (message == WM_NCDESTROY) {
        if(isRoot)Restore(window,true);
        else{
            std::lock_guard<std::recursive_mutex> guard(mutex);
            for(auto& [handle,state]:windows){std::erase(state.children,window);std::erase_if(state.navigationThemes,[&](const auto& entry){if(entry.first!=window)return false;ReleaseNavigationTheme(entry.first,entry.second);return true;});}
            RemoveWindowSubclass(window,Subclass,explorerSubclass);
        }
        return DefSubclassProc(window,message,word,parameter);
    }
    if (watchdogMessage && message == watchdogMessage && !Active()) { Restore(window); return 0; }
    if (message == WM_ERASEBKGND && Active()) {
        wchar_t name[64]{};GetClassNameW(window,name,64);
        if(std::wstring(name)==L"DirectUIHWND"||std::wstring(name)==L"SysHeader32"||std::wstring(name)==L"SysTreeView32"||std::wstring(name)==L"msctls_statusbar32")return 1; // BufferedFrame clears its own ARGB buffer, never the visible DC.
        RECT rectangle{}; GetClientRect(window,&rectangle);
        Backdrop(reinterpret_cast<HDC>(word),&rectangle); return 1;
    }
    if(message==WM_MOUSELEAVE && Active()){
        wchar_t type[64]{};GetClassNameW(window,type,64);
        if(!wcscmp(type,L"SysTreeView32")||!wcscmp(type,L"DirectUIHWND"))
            InvalidateRect(window,nullptr,FALSE);
    }
    if (message == WM_PAINT && Active()) {
        SetPropW(root,L"Liqvessa.Native.Paints",reinterpret_cast<HANDLE>(reinterpret_cast<ULONG_PTR>(GetPropW(root,L"Liqvessa.Native.Paints"))+1));
        wchar_t name[64]{};GetClassNameW(window,name,64);
        if(std::wstring(name)==L"ScrollBar"){
            PAINTSTRUCT paint{};auto device=beginOriginal(window,&paint);PaintScrollBars(window,device);endOriginal(window,&paint);return 0;
        }
        HWND previous = painting,previousWindow=paintingWindow; painting = root;paintingWindow=window;
        LRESULT result = DefSubclassProc(window,message,word,parameter);
        painting = previous;paintingWindow=previousWindow; return result;
    }
    if(Active()){
        wchar_t name[64]{};GetClassNameW(window,name,64);
        if(std::wstring(name)==L"ScrollBar"){
            HWND previous=painting,previousWindow=paintingWindow;painting=root;paintingWindow=window;
            LRESULT result=DefSubclassProc(window,message,word,parameter);
            painting=previous;paintingWindow=previousWindow;
            if(message==WM_MOUSEMOVE||message==WM_LBUTTONDOWN||message==WM_LBUTTONUP||message==WM_CAPTURECHANGED||message==WM_MOUSELEAVE||message==WM_THEMECHANGED)PaintScrollBars(window);
            return result;
        }
    }
    return DefSubclassProc(window,message,word,parameter);
}
void Connect(HWND window) {
    if (!shared) {
        auto name = explorerMappingPrefix + std::to_wstring(GetCurrentProcessId());
        auto mapping = OpenFileMappingW(FILE_MAP_ALL_ACCESS,FALSE,name.c_str());
        if (mapping) shared = static_cast<ExplorerShared*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,sizeof(ExplorerShared)));
    }
    if (!shared) return;
    HWND root = GetAncestor(window,GA_ROOT);
    if(LiqvessaClassicShell(root)){Restore(root);return;}
    if (!Cabinet(root)) {wchar_t name[64]{};GetClassNameW(root,name,64);bool menu=shared->menuEnabled==1&&GetTickCount64()-static_cast<ULONGLONG>(shared->heartbeat)<10000;if((Active()||menu)&&std::wstring(name)==L"Shell_TrayWnd")InstallHooks();return;}
    if (Active()) Apply(root); else Restore(root);
}
}
extern "C" __declspec(dllexport) LRESULT CALLBACK LiqvessaExplorerHook(int code,WPARAM word,LPARAM parameter) {
    if (code >= 0 && parameter) {
        try { Connect(reinterpret_cast<CWPSTRUCT*>(parameter)->hwnd); } catch (...) { if (shared) shared->error = ERROR_UNHANDLED_EXCEPTION; }
    }
    return CallNextHookEx(nullptr,code,word,parameter);
}
BOOL WINAPI DllMain(HINSTANCE instance,DWORD reason,LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(instance);
    return TRUE;
}
