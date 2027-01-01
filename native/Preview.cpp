#include "Engine.h"
#include <dwmapi.h>
#include <string>
#include <cstdio>
#include <objbase.h>
#include <vector>
#include "MaterialLab/RenderApi.h"
#include "RemoteCapture.h"
unsigned nativePaints=0;

LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM word, LPARAM parameter) {
    if (message == WM_PAINT) {
        ++nativePaints;
        PAINTSTRUCT paint{};
        HDC device = BeginPaint(window, &paint);
        RECT rectangle{};
        GetClientRect(window, &rectangle);
        HBRUSH brush = CreateSolidBrush(RGB(20, 23, 35));
        FillRect(device, &rectangle, brush);
        DeleteObject(brush);
        SetBkMode(device, TRANSPARENT);
        SetTextColor(device, RGB(219, 226, 244));
        HFONT font = CreateFontW(28, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Segoe UI");
        auto previous = SelectObject(device, font);
        rectangle.left += 36;
        rectangle.top += 48;
        DrawTextW(device, L"Liqvessa / NATIVE PREVIEW\n\nApply a profile in Studio.\nTitle, border and corners use DWM.\nThis content area is drawn by this app.", -1, &rectangle, DT_LEFT | DT_WORDBREAK);
        SelectObject(device, previous);
        DeleteObject(font);
        EndPaint(window, &paint);
        return 0;
    }
    if (message == WM_DESTROY) { PostQuitMessage(0); return 0; }
    return DefWindowProcW(window, message, word, parameter);
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR arguments, int show) {
    WNDCLASSW windowClass{};
    windowClass.lpfnWndProc = WindowProc;
    windowClass.hInstance = instance;
    windowClass.lpszClassName = L"LiqvessaPreviewWindow";
    windowClass.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    windowClass.hIcon = LoadIconW(instance,MAKEINTRESOURCEW(101));
    RegisterClassW(&windowClass);
    HWND window = CreateWindowExW(0, windowClass.lpszClassName, L"Liqvessa — Native preview", WS_OVERLAPPEDWINDOW,
        CW_USEDEFAULT, CW_USEDEFAULT, 720, 430, nullptr, nullptr, instance, nullptr);
    if (!window) return 10;
    DWORD border = RGB(112, 123, 145), caption = RGB(30, 35, 50), text = RGB(224, 230, 244);
    for (auto pair : {std::pair<DWORD, DWORD>{34, border}, {35, caption}, {36, text}}) {
        if (SUCCEEDED(DwmSetWindowAttribute(window, pair.first, &pair.second, sizeof(DWORD))))
            SetPropW(window, (L"Liqvessa.Preview.Attribute." + std::to_wstring(pair.first)).c_str(), reinterpret_cast<HANDLE>(static_cast<uint64_t>(pair.second) + 1));
    }
    if (std::wstring(arguments).find(L"--self-test") != std::wstring::npos) {
        ShowWindow(window, SW_SHOWNOACTIVATE);
        UpdateWindow(window);
        LiqvessaSnapshot before{};
        if (LiqvessaCapture(reinterpret_cast<uint64_t>(window), 123456789, &before) != 0) return 11;
        LiqvessaStyle style{31, 1, 2, RGB(190, 156, 92), RGB(28, 31, 45), RGB(242, 241, 237), 0,0};
        int applied = LiqvessaApply(&before, &style);
        wchar_t temporary[MAX_PATH]{};
        GetTempPathW(MAX_PATH, temporary);
        FILE* diagnostic = _wfopen((std::wstring(temporary) + L"LiqvessaNativeTest.log").c_str(), L"w");
        if (diagnostic) {
            fprintf(diagnostic, "mask=%u apply=%d\n", before.style.mask, applied);
            for (DWORD attribute : {20u, 33u, 34u, 35u, 36u}) {
                DWORD value{};
                HRESULT result = DwmGetWindowAttribute(window, attribute, &value, sizeof(value));
                fprintf(diagnostic, "attribute=%lu hr=%lx value=%lu\n", attribute, static_cast<unsigned long>(result), value);
            }
            fclose(diagnostic);
        }
        if (applied != 0) return 12;
        LiqvessaSnapshot appliedState{};
        if (LiqvessaCapture(reinterpret_cast<uint64_t>(window), before.marker, &appliedState) != 0 || appliedState.style.caption != style.caption) return 13;
        if (LiqvessaRestore(&before) != 0) return 14;
        LiqvessaSnapshot restoredState{};
        if (LiqvessaCapture(reinterpret_cast<uint64_t>(window), before.marker, &restoredState) != 0 || restoredState.style.caption != before.style.caption) return 15;
        LiqvessaRestore(&restoredState);
        if (LiqvessaRestore(&before) != 1) return 16;
        RemovePropW(window, L"Liqvessa.Preview.Attribute.34");
        RemovePropW(window, L"Liqvessa.Preview.Attribute.35");
        RemovePropW(window, L"Liqvessa.Preview.Attribute.36");
        LiqvessaSnapshot partial{};
        if (LiqvessaCapture(reinterpret_cast<uint64_t>(window), 987654321, &partial) != 0) return 17;
        if ((partial.style.mask & 3u) != 3u) return 18;
        if ((partial.style.mask & 31u) != 31u && LiqvessaApply(&partial, &style) != -3) return 19;
        style.mask = partial.style.mask;
        if (LiqvessaApply(&partial, &style) != 0 || LiqvessaRestore(&partial) != 0) return 20;
        if (LiqvessaCapture(reinterpret_cast<uint64_t>(window), 987654322, &partial) != 0) return 21;
        BOOL nativeCaption{};DwmGetWindowAttribute(window,DWMWA_NCRENDERING_ENABLED,&nativeCaption,sizeof(nativeCaption));
        if(!nativeCaption||(partial.style.mask&64u)||LiqvessaRound(&partial,16)!=-3)return 43;
        BOOL stillCaption{};RECT captionBounds{};DwmGetWindowAttribute(window,DWMWA_NCRENDERING_ENABLED,&stillCaption,sizeof(stillCaption));DwmGetWindowAttribute(window,DWMWA_CAPTION_BUTTON_BOUNDS,&captionBounds,sizeof(captionBounds));
        if(!stillCaption||captionBounds.right<=captionBounds.left)return 44;
        LiqvessaRestore(&partial);
        // A genuinely borderless fixture can use regions; standard captions cannot.
        SetWindowLongPtrW(window,GWL_STYLE,WS_POPUP|WS_VISIBLE);DWORD noCaption=DWMNCRP_DISABLED;DwmSetWindowAttribute(window,DWMWA_NCRENDERING_POLICY,&noCaption,sizeof(noCaption));
        SetWindowPos(window,nullptr,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED);
        if(LiqvessaCapture(reinterpret_cast<uint64_t>(window),987654325,&partial)!=0)return 45;
        if(!(partial.style.mask&64u))return 23;
        for(int radius:{0,30,60}){
            if(LiqvessaRound(&partial,radius)!=0)return 24;
            HRGN shape=CreateRectRgn(0,0,0,0);RECT box{};int kind=GetWindowRgn(window,shape);GetRgnBox(shape,&box);
            bool corner=PtInRegion(shape,box.left,box.top)!=FALSE,center=PtInRegion(shape,(box.left+box.right)/2,(box.top+box.bottom)/2)!=FALSE;DeleteObject(shape);
            if(kind==ERROR||!center||corner!=(radius==0))return 25;
        }
        SetWindowPos(window,nullptr,0,0,820,500,SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE);
        if(LiqvessaRound(&partial,60)!=0||LiqvessaRound(&partial,61)!=0)return 26;
        HRGN shape=CreateRectRgn(0,0,0,0);bool reset=GetWindowRgn(window,shape)==ERROR;DeleteObject(shape);if(!reset)return 27;
        if(LiqvessaRound(&partial,62)!=-3)return 28;
        if(LiqvessaRound(&partial,30)!=0||LiqvessaRestore(&partial)!=0)return 29;
        shape=CreateRectRgn(0,0,0,0);reset=GetWindowRgn(window,shape)==ERROR;DeleteObject(shape);if(!reset)return 30;
        // App-defined window shapes must not be replaced by custom rounding.
        shape=CreateRectRgn(10,10,300,200);SetWindowRgn(window,shape,TRUE);
        if(LiqvessaCapture(reinterpret_cast<uint64_t>(window),987654323,&partial)!=0||(partial.style.mask&64u)||LiqvessaRound(&partial,60)!=-3)return 31;
        if(LiqvessaRestore(&partial)!=0)return 32;
        shape=CreateRectRgn(0,0,0,0);GetWindowRgn(window,shape);RECT originalRegion{};GetRgnBox(shape,&originalRegion);DeleteObject(shape);if(originalRegion.left!=10||originalRegion.right!=300)return 33;
        SetWindowRgn(window,nullptr,TRUE);
        {
            auto trace=[&](const char* stage){FILE* log=_wfopen((std::wstring(temporary)+L"LiqvessaNativeTest.log").c_str(),L"a");if(log){fprintf(log,"shared: %s\n",stage);fclose(log);}};
            trace("load");
            HRESULT apartment=CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
            HMODULE renderer=LoadLibraryW(L"Liqvessa.GlassRender.dll");if(!renderer)return 35;
            auto create=reinterpret_cast<GlassCreate>(GetProcAddress(renderer,"LiqvessaGlassCreate"));auto render=reinterpret_cast<GlassRender>(GetProcAddress(renderer,"LiqvessaGlassRender"));auto release=reinterpret_cast<GlassDestroy>(GetProcAddress(renderer,"LiqvessaGlassDestroy"));if(!create||!render||!release)return 36;
            DWORD originalAffinity{};GetWindowDisplayAffinity(window,&originalAffinity);
            if(LiqvessaRemoteAccessPresent()){
                HWND remoteFixture=CreateWindowExW(0,L"STATIC",L"Capture safety fixture",WS_OVERLAPPEDWINDOW,0,0,320,200,nullptr,nullptr,instance,nullptr);
                if(!remoteFixture)return 49;
                void* blocked=create(remoteFixture);DWORD remoteAffinity{};
                bool visibleToCapture=GetWindowDisplayAffinity(remoteFixture,&remoteAffinity)&&remoteAffinity==WDA_NONE;
                if(blocked)release(blocked);DestroyWindow(remoteFixture);
                if(blocked||!visibleToCapture)return 50;
                trace("remote access blocks non-diagnostic capture: PASS");
            }
            trace("first create");void* first=create(window);trace("second create");void* second=create(window);trace("created");if(!first||!second)return 37;
            RECT area{};GetWindowRect(window,&area);std::vector<unsigned char> pixels(size_t(area.right-area.left)*(area.bottom-area.top)*4);LiqvessaGlassOptions optics;
            trace("render");int result=1;for(int attempt=0;attempt<100&&result==1;++attempt){result=render(first,area,&optics,pixels.data(),static_cast<uint32_t>(pixels.size()));if(result==1)Sleep(10);}trace("rendered");if(result!=0)return 38;
            bool any=false;for(size_t i=0;i<pixels.size();i+=4){if(pixels[i]>pixels[i+3]||pixels[i+1]>pixels[i+3]||pixels[i+2]>pixels[i+3])return 39;any|=pixels[i+3]>0;}if(!any)return 40;
            auto present=reinterpret_cast<GlassPresent>(GetProcAddress(renderer,"LiqvessaGlassPresent"));auto pane=reinterpret_cast<GlassPane>(GetProcAddress(renderer,"LiqvessaGlassSetPane"));if(!present||!pane)return 46;
            RECT client{};GetClientRect(window,&client);POINT origin{};ClientToScreen(window,&origin);OffsetRect(&client,origin.x,origin.y);
            if(pane(first,{0,40,160,client.bottom-client.top-25})!=0)return 47;
            UpdateWindow(window);unsigned beforePaints=nativePaints;int presented=0;
            for(int frame=0;frame<20;++frame){if(present(first,client,&optics)==0)++presented;MSG m{};while(PeekMessageW(&m,nullptr,0,0,PM_REMOVE)){TranslateMessage(&m);DispatchMessageW(&m);}Sleep(5);}
            if(presented<10||nativePaints-beforePaints>2)return 48;
            trace("composition presents without per-frame native repaint: PASS");
            trace("release first");release(first);DWORD affinity{};if(!GetWindowDisplayAffinity(window,&affinity)||affinity!=0x11)return 41;
            trace("release second");release(second);trace("released");if(!GetWindowDisplayAffinity(window,&affinity)||affinity!=originalAffinity)return 42;
            trace("unload");FreeLibrary(renderer);trace("unloaded");if(SUCCEEDED(apartment))CoUninitialize();trace("apartment released");
        }
        if(LiqvessaCapture(reinterpret_cast<uint64_t>(window),987654324,&partial)!=0)return 34;
        DestroyWindow(window);
        if (LiqvessaRestore(&partial) != 1) return 22;
        return 0;
    }
    ShowWindow(window, show);
    MSG message{};
    while (GetMessageW(&message, nullptr, 0, 0) > 0) { TranslateMessage(&message); DispatchMessageW(&message); }
    return 0;
}
