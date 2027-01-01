#pragma once
#include <algorithm>
#include <array>
#include <cstdint>
#include <vector>

// Pure physical-pixel geometry: also used by the headless capture regressions.
namespace LiqvessaGpuCapture {
struct Rect {
    double left{},top{},right{},bottom{};
    bool operator==(const Rect&)const=default;
    bool Valid()const{return right>left&&bottom>top;}
};
using ReadyRects=std::array<Rect,8>;
inline bool AnyReady(const ReadyRects& ready){for(const auto& r:ready)if(r.Valid())return true;return false;}
inline bool Covers(Rect target,const ReadyRects& ready){
    if(!target.Valid())return false;
    // Sweep at every vertical edge, then require continuous Y coverage in each
    // slab. Bounding boxes or summed areas incorrectly accept gaps/overlaps.
    std::array<double,18> edges{};size_t count=0;
    edges[count++]=target.left;edges[count++]=target.right;
    for(const auto& r:ready)if(r.Valid()){
        if(r.left>target.left&&r.left<target.right)edges[count++]=r.left;
        if(r.right>target.left&&r.right<target.right)edges[count++]=r.right;
    }
    std::sort(edges.begin(),edges.begin()+count);
    for(size_t i=1;i<count;++i){
        if(edges[i]==edges[i-1])continue;
        std::array<Rect,8> spans{};size_t used=0;
        for(const auto& r:ready)if(r.Valid()&&r.left<=edges[i-1]&&r.right>=edges[i])spans[used++]=r;
        std::sort(spans.begin(),spans.begin()+used,[](const Rect& a,const Rect& b){return a.top<b.top;});
        double bottom=target.top;
        for(size_t j=0;j<used;++j){if(spans[j].top>bottom)break;bottom=std::max(bottom,spans[j].bottom);}
        if(bottom<target.bottom)return false;
    }
    return true;
}
struct PhysicalOutput {
    Rect bounds;
    bool supported=false;
};
using PhysicalOutputs=std::array<PhysicalOutput,8>;
inline bool CoversVisible(Rect target,Rect atlas,const ReadyRects& ready,const PhysicalOutputs& physical){
    if(!target.Valid())return false;
    bool visible=false;
    // Target/output bounds are global; ready rectangles are atlas-relative.
    // Check every physical output, including ones skipped by capture. Pixels
    // outside that union are invisible and must not disable a dragging window.
    for(const auto& output:physical){
        Rect intersection{std::max(target.left,output.bounds.left),std::max(target.top,output.bounds.top),
            std::min(target.right,output.bounds.right),std::min(target.bottom,output.bounds.bottom)};
        if(!intersection.Valid())continue;
        visible=true;
        if(!output.supported||!Covers({intersection.left-atlas.left,intersection.top-atlas.top,
            intersection.right-atlas.left,intersection.bottom-atlas.top},ready))return false;
    }
    return visible;
}
struct OutputGeometry {
    uintptr_t identity{};
    Rect bounds;
    bool operator==(const OutputGeometry&)const=default;
};
class CaptureTopologyState {
    std::vector<OutputGeometry> built;
    bool refresh=true;
    uint64_t revision=0;
public:
    void Invalidate(){refresh=true;}
    bool NeedsRefresh()const{return refresh;}
    uint64_t Revision()const{return revision;}
    bool Observe(const std::vector<OutputGeometry>& current){
        if(!std::is_permutation(built.begin(),built.end(),current.begin(),current.end()))Invalidate();
        return refresh;
    }
    void Rebuilt(const std::vector<OutputGeometry>& current){built=current;refresh=false;++revision;}
};
}
