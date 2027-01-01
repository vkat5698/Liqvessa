#pragma once
#include "MaterialLab/RenderApi.h"
#include <string>
#include <vector>
#include <memory>
inline HMODULE GlassLibrary(){
    static HMODULE module=[](){HMODULE owner{};GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&GlassLibrary),&owner);wchar_t path[32768]{};GetModuleFileNameW(owner,path,32768);std::wstring location(path);location=location.substr(0,location.find_last_of(L"\\")+1)+L"Liqvessa.GlassRender.dll";return LoadLibraryExW(location.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);}();return module;
}
class GlassSurface {
    void* instance{};GlassRender render{};GlassDestroy destroy{};GlassPresent present{};GlassPane pane{};
public:
    std::vector<unsigned char> pixels;int width{},height{};int status=1;
    explicit GlassSurface(HWND host,uint32_t flags=0,ULONG_PTR expectedIdentity=0){HMODULE module=GlassLibrary();if(!module){status=-10;return;}auto create=reinterpret_cast<GlassCreate>(GetProcAddress(module,"LiqvessaGlassCreate"));render=reinterpret_cast<GlassRender>(GetProcAddress(module,"LiqvessaGlassRender"));destroy=reinterpret_cast<GlassDestroy>(GetProcAddress(module,"LiqvessaGlassDestroy"));present=reinterpret_cast<GlassPresent>(GetProcAddress(module,"LiqvessaGlassPresent"));pane=reinterpret_cast<GlassPane>(GetProcAddress(module,"LiqvessaGlassSetPane"));if(render&&destroy){if(expectedIdentity){auto createBound=reinterpret_cast<GlassCreateBound>(GetProcAddress(module,"LiqvessaGlassCreateBound"));if(createBound)instance=createBound(host,flags,expectedIdentity);}else if(flags){auto createForHost=reinterpret_cast<GlassCreateForHost>(GetProcAddress(module,"LiqvessaGlassCreateForHost"));if(createForHost)instance=createForHost(host,flags);}else if(create)instance=create(host);}if(!instance)status=-11;}
    ~GlassSurface(){if(instance&&destroy)destroy(instance);}
    GlassSurface(const GlassSurface&)=delete;GlassSurface& operator=(const GlassSurface&)=delete;
    int Freeze(uint32_t milliseconds){auto freeze=reinterpret_cast<GlassFreeze>(GetProcAddress(GlassLibrary(),"LiqvessaGlassFreezeFrame"));return instance&&freeze?freeze(instance,milliseconds):-1;}
    int Present(RECT area,const LiqvessaGlassOptions& options,RECT navigation={}){if(!instance)return status;if(!present||!pane)return status=-40;pane(instance,navigation);return status=present(instance,area,&options);}
    int Update(RECT area,const LiqvessaGlassOptions& options){
        if(!instance)return status;
        int w=area.right-area.left,h=area.bottom-area.top;if(w<1||h<1||w>8192||h>8192)return status=-12;
        width=w;height=h;pixels.resize(size_t(w)*h*4);return status=render(instance,area,&options,pixels.data(),static_cast<uint32_t>(pixels.size()));
    }
};
