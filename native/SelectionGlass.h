#pragma once
#include <vsstyle.h>

// Match theme class tokens, not substrings: ItemsView::Header is a header,
// and an ordinary Button must never become a file selection surface.
bool SelectionClasses(const std::wstring& classes){
    for(size_t start=0;start<classes.size();){
        auto end=classes.find(L';',start);if(end==std::wstring::npos)end=classes.size();
        auto token=classes.substr(start,end-start);auto scope=token.rfind(L"::");
        if(scope!=std::wstring::npos)token.erase(0,scope+2);
        if(token==L"itemsview"||token==L"listview")return true;
        start=end+1;
    }
    return false;
}
bool SelectionDevice(HDC device,HWND themeOwner){
    if(GetMapMode(device)!=MM_TEXT)return false;
    HWND owner=WindowFromDC(device);
    if(!owner)for(auto frame=paintFrames.rbegin();frame!=paintFrames.rend();++frame)
        if(frame->buffered==device||frame->original==device){owner=frame->window;break;}
    if(!owner)owner=paintingWindow?paintingWindow:themeOwner;
    wchar_t type[64]{};GetClassNameW(owner,type,64);
    if(wcscmp(type,L"DirectUIHWND")&&wcscmp(type,L"SysListView32"))return false;
    HWND root=GetAncestor(owner,GA_ROOT);if(!Cabinet(root))return false;
    std::lock_guard<std::recursive_mutex> guard(mutex);
    auto found=windows.find(root);
    return found!=windows.end()&&!found->second.restorePending;
}
bool SelectionHighlight(HDC device,int part,int state,const RECT& bounds,HWND owner){
    if(part!=LVP_LISTITEM||!SelectionDevice(device,owner))return false;
    LONG width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;
    if(width<=0||height<=0||width>8192||height>8192)return false;
    // Let native code retain disabled/unknown states and all other parts
    // (including focus cues). Never infer selection from a hot row or geometry.
    if(state==LISS_NORMAL)return true;
    if(state!=LISS_HOT&&state!=LISS_SELECTED&&state!=LISS_SELECTEDNOTFOCUS&&state!=LISS_HOTSELECTED)return false;
    const bool dark=shared->dark!=0,regular=shared->materialMode==2;
    const bool selected=state!=LISS_HOT;
    // Keep the fill light enough for the root's material to remain visible.
    // Dense neutral white looked gray even though its alpha was below 255.
    unsigned alpha=state==LISS_HOT?8:state==LISS_SELECTEDNOTFOCUS?16:state==LISS_HOTSELECTED?30:24;
    if(regular)alpha+=selected?8:4;
    if(!dark)alpha=alpha*3/4;
    unsigned rim=selected?(state==LISS_SELECTEDNOTFOCUS?40:64):alpha;
    if(!dark)rim=rim*3/4;
    thread_local Surface layer;GdiFlush();if(!layer.Ensure(width,height))return false;
    float scale=std::max(96.f,LiqvessaOpticsDpi(owner))/96.f;
    float radius=std::min(5.f*scale,std::min(width,height)*.5f);
    for(LONG y=0;y<height;++y)for(LONG x=0;x<width;++x){
        float dx=std::max(std::abs(x+.5f-width*.5f)-(width*.5f-radius),0.f);
        float dy=std::max(std::abs(y+.5f-height*.5f)-(height*.5f-radius),0.f);
        float distance=std::sqrt(dx*dx+dy*dy)-radius;
        float coverage=std::clamp(.5f-distance,0.f,1.f);
        float edge=selected?std::clamp(1.5f+distance,0.f,1.f):0.f;
        float fill=alpha+(selected?3.f*(1.f-2.f*(y+.5f)/height):0.f);
        unsigned a=unsigned((fill+(rim-fill)*edge)*coverage);
        // A faint cool highlight avoids a flat neutral gray slab. Only the
        // background is blended; native foreground is drawn unchanged.
        unsigned r=dark?200:24,g=dark?234:48,b=dark?255:72;
        layer.pixels[y*layer.width+x]=(a<<24)|((r*a/255)<<16)|((g*a/255)<<8)|(b*a/255);
    }
    // Background-only source-over: preserve the captured glass beneath and
    // leave subsequent native icon/text draws at their original opacity.
    BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
    return AlphaBlend(device,bounds.left,bounds.top,width,height,layer.device,0,0,width,height,blend)!=FALSE;
}
