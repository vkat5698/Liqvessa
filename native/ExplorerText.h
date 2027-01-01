#pragma once
#include <cstring>
// GDI may write RGB without updating alpha (for example ETO_OPAQUE fills).
// Such pixels must not become additive light when composed over glass.
inline uint32_t PremultipliedPixel(uint32_t pixel){
    unsigned a=pixel>>24;if(!a)return 0;if(a==255)return pixel;
    return (a<<24)|(std::min((pixel>>16)&255u,a)<<16)|(std::min((pixel>>8)&255u,a)<<8)|std::min(pixel&255u,a);
}
inline void NormalizeTextDestination(HDC dc,RECT bounds){
    DIBSECTION section{};if(GetObjectW(GetCurrentObject(dc,OBJ_BITMAP),sizeof(section),&section)!=sizeof(section)||!section.dsBm.bmBits||section.dsBm.bmBitsPixel!=32)return;
    RECT clip{};if(GetClipBox(dc,&clip)==ERROR||!IntersectRect(&bounds,&bounds,&clip))return;
    LONG width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;if(width<1||height<1||width>8192||height>8192)return;
    // GetObject normalizes biHeight's sign; do not guess an external DIB's row
    // direction. GDI maps it into our explicitly top-down scratch surface.
    thread_local Surface clean;if(!clean.Ensure(width,height))return;
    if(!BitBlt(clean.device,0,0,width,height,dc,bounds.left,bounds.top,SRCCOPY))return;
    GdiFlush();for(LONG y=0;y<height;++y)for(LONG x=0;x<width;++x)clean.pixels[y*clean.width+x]=PremultipliedPixel(clean.pixels[y*clean.width+x]);
    BitBlt(dc,bounds.left,bounds.top,width,height,clean.device,0,0,SRCCOPY);
}
// Render grayscale coverage separately from text color. ClearType RGB fringes
// cannot be used as alpha on a transparent surface. Preserve the LOGFONT metrics.
int PaintTextMask(HDC destination,LPCWSTR value,int length,const RECT& rectangle,UINT format,COLORREF color,const LOGFONTW* themedFont,bool& painted){
    painted=false;
    if(!value||GetMapMode(destination)!=MM_TEXT||(format&(DT_CALCRECT|DT_MODIFYSTRING)))return 0;
    LOGFONTW description{};
    if(themedFont)description=*themedFont;
    else if(!GetObjectW(GetCurrentObject(destination,OBJ_FONT),sizeof(description),&description))return 0;
    if(description.lfEscapement||description.lfOrientation)return 0;
    description.lfQuality=ANTIALIASED_QUALITY;
    struct Font { LOGFONTW description{};HFONT handle{};~Font(){if(handle)DeleteObject(handle);} };
    thread_local Font font;
    if(!font.handle||memcmp(&font.description,&description,sizeof(description))){
        auto next=CreateFontIndirectW(&description);if(!next)return 0;
        if(font.handle)DeleteObject(font.handle);font.handle=next;font.description=description;
    }
    constexpr LONG padding=8;
    LONG width=rectangle.right-rectangle.left+padding*2,height=rectangle.bottom-rectangle.top+padding*2;
    if(width<=padding*2||height<=padding*2||width>8192||height>8192)return 0;
    thread_local Surface mask;GdiFlush();if(!mask.Ensure(width,height))return 0;
    for(LONG row=0;row<height;++row)std::fill_n(mask.pixels+row*mask.width,width,0u);
    int saved=SaveDC(mask.device);
    SelectObject(mask.device,font.handle);SetBkMode(mask.device,TRANSPARENT);SetTextColor(mask.device,RGB(255,255,255));
    SetTextAlign(mask.device,GetTextAlign(destination));
    SetViewportOrgEx(mask.device,padding-rectangle.left,padding-rectangle.top,nullptr);
    RECT bounds=rectangle;
    int result=textOriginal(mask.device,value,length,&bounds,format);
    RestoreDC(mask.device,saved);GdiFlush();
    const unsigned red=GetRValue(color),green=GetGValue(color),blue=GetBValue(color);
    for(LONG row=0;row<height;++row)for(LONG column=0;column<width;++column){
        auto& pixel=mask.pixels[row*mask.width+column];
        unsigned coverage=std::max({pixel&255u,(pixel>>8)&255u,(pixel>>16)&255u});
        pixel=(coverage<<24)|((red*coverage/255)<<16)|((green*coverage/255)<<8)|(blue*coverage/255);
    }
    RECT destinationBounds{rectangle.left-padding,rectangle.top-padding,rectangle.right+padding,rectangle.bottom+padding};
    NormalizeTextDestination(destination,destinationBounds);
    BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
    painted=AlphaBlend(destination,rectangle.left-padding,rectangle.top-padding,width,height,mask.device,0,0,width,height,blend)!=FALSE;
    return result;
}

// DirectUI glyph runs bypass DrawText/DrawThemeText. Keep native glyph indices,
// advances, alignment and current position while supplying premultiplied alpha.
BOOL PaintExtendedMask(HDC destination,int x,int y,UINT options,const RECT* clip,LPCWSTR value,UINT count,const INT* advances,bool& painted){
    painted=false;if(!value||!count||count>32768||GetMapMode(destination)!=MM_TEXT)return FALSE;
    LOGFONTW description{};if(!GetObjectW(GetCurrentObject(destination,OBJ_FONT),sizeof(description),&description)||description.lfEscapement||description.lfOrientation)return FALSE;
    description.lfQuality=ANTIALIASED_QUALITY;
    struct Font{LOGFONTW description{};HFONT handle{};~Font(){if(handle)DeleteObject(handle);}};
    thread_local Font font;
    if(!font.handle||memcmp(&font.description,&description,sizeof(description))){auto next=CreateFontIndirectW(&description);if(!next)return FALSE;if(font.handle)DeleteObject(font.handle);font.handle=next;font.description=description;}
    UINT alignment=GetTextAlign(destination);POINT anchor{x,y};if(alignment&TA_UPDATECP)GetCurrentPositionEx(destination,&anchor);
    TEXTMETRICW metrics{};if(!GetTextMetricsW(destination,&metrics))return FALSE;
    RECT bounds{};
    if(clip&&(options&ETO_CLIPPED))bounds=*clip;
    else{
        SIZE size{};BOOL measured=(options&ETO_GLYPH_INDEX)?GetTextExtentPointI(destination,const_cast<WORD*>(reinterpret_cast<const WORD*>(value)),count,&size):GetTextExtentPoint32W(destination,value,count,&size);
        if(!measured)return FALSE;
        int width=size.cx,minX=0,maxX=size.cx,minY=0,maxY=metrics.tmHeight;
        if(advances){int penX=0,penY=0;maxX=0;
            for(UINT i=0;i<count;++i){minX=std::min(minX,penX);maxX=std::max<int>(maxX,penX+metrics.tmMaxCharWidth);minY=std::min(minY,penY);maxY=std::max<int>(maxY,penY+metrics.tmHeight);penX+=advances[(options&ETO_PDY)?i*2:i];if(options&ETO_PDY)penY+=advances[i*2+1];}width=penX;}
        int left=anchor.x;if((alignment&TA_CENTER)==TA_CENTER)left-=width/2;else if(alignment&TA_RIGHT)left-=width;
        int top=anchor.y;if((alignment&TA_BASELINE)==TA_BASELINE)top-=metrics.tmAscent;else if(alignment&TA_BOTTOM)top-=metrics.tmHeight;
        bounds={left+minX-8,top+minY-8,left+maxX+8,top+maxY+8};
    }
    RECT visible{};if(GetClipBox(destination,&visible)==ERROR||!IntersectRect(&bounds,&bounds,&visible))return FALSE;
    int width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;if(width<1||height<1||width>8192||height>8192)return FALSE;
    thread_local Surface mask;GdiFlush();if(!mask.Ensure(width,height))return FALSE;
    for(int row=0;row<height;++row)std::fill_n(mask.pixels+row*mask.width,width,0u);
    int saved=SaveDC(mask.device);SelectObject(mask.device,font.handle);SetTextAlign(mask.device,alignment);SetBkMode(mask.device,TRANSPARENT);SetTextColor(mask.device,RGB(255,255,255));SetViewportOrgEx(mask.device,-bounds.left,-bounds.top,nullptr);MoveToEx(mask.device,anchor.x,anchor.y,nullptr);
    BOOL result=extendedTextOriginal(mask.device,x,y,options&~ETO_OPAQUE,clip,value,count,advances);POINT updated{};GetCurrentPositionEx(mask.device,&updated);RestoreDC(mask.device,saved);GdiFlush();if(!result)return FALSE;
    COLORREF color=GetTextColor(destination);unsigned red=GetRValue(color),green=GetGValue(color),blue=GetBValue(color);
    for(int row=0;row<height;++row)for(int column=0;column<width;++column){auto& pixel=mask.pixels[row*mask.width+column];unsigned coverage=std::max({pixel&255u,(pixel>>8)&255u,(pixel>>16)&255u});pixel=(coverage<<24)|((red*coverage/255)<<16)|((green*coverage/255)<<8)|(blue*coverage/255);}
    NormalizeTextDestination(destination,bounds);BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};painted=AlphaBlend(destination,bounds.left,bounds.top,width,height,mask.device,0,0,width,height,blend)!=FALSE;
    if(painted&&(alignment&TA_UPDATECP))MoveToEx(destination,updated.x,updated.y,nullptr);return painted?result:FALSE;
}
