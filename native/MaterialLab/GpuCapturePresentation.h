#pragma once

namespace LiqvessaGpuCapture {
// Run fallback only AFTER the render callable and all its lock guards unwind.
// Nonzero statuses retain the caller's normal fallback semantics (including XAML).
template<class Render,class Clear>int RenderWithFallback(Render&& render,Clear&& clear)noexcept{
    int result=-2;
    try{result=render();}catch(...){ }
    if(result!=0){
        try{if(!clear())return -2;}catch(...){return -2;}
    }
    return result;
}
}
