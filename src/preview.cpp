#include "scene.h"
using lunarion::Scene;
extern "C" {
__declspec(dllexport) HRESULT WINAPI NewPreview(Scene** out, BYTE* pixels, int bytes, int w, int h, UINT size) try {
    if (!out || !pixels || bytes<=0 || size<16 || size>1920 || size%16) return E_INVALIDARG;
    auto view = std::make_unique<Scene>();
    HRESULT hr = view->init(nullptr,w,h,{pixels,size_t(bytes)},size,size*9/16);
    if (SUCCEEDED(hr)) *out = view.release();
    return hr;
} catch (...) { return E_FAIL; }
__declspec(dllexport) HRESULT WINAPI SetLayers(Scene* view, BYTE* config, int bytes) try {
    if (!view || !config || bytes <= 0) return E_INVALIDARG;
    return view->update({config,size_t(bytes)});
} catch (...) { return E_FAIL; }
__declspec(dllexport) HRESULT WINAPI RenderPreview(Scene* view,double seconds,float x,float y,BYTE* pixels,UINT stride) {
    return view ? view->draw(seconds,x,y,pixels,stride) : E_INVALIDARG;
}
__declspec(dllexport) void WINAPI ListenPreview(Scene* view,int enabled) {
    if (view) view->listen(enabled!=0);
}
__declspec(dllexport) void WINAPI ClosePreview(Scene* view) { delete view; }
}

extern "C" __declspec(dllexport) HRESULT WINAPI OpenSource(Scene** out,const wchar_t* file,UINT width,UINT* fps) try {
    if (!out || !file || !fps || width<16 || width>1920 || width%16) return E_INVALIDARG;
    auto scene=std::make_unique<Scene>();
    auto hr=scene->openSource(nullptr,file,width);
    if(SUCCEEDED(hr)){*fps=scene->fps(); *out=scene.release();}
    return hr;
} catch (...) {return E_FAIL;}
extern "C" __declspec(dllexport) HRESULT WINAPI SetLook(Scene* view,BYTE* data,int size) try {
    lunarion::Look look;
    if(!view || !data || size<=0 || !look.parse({data,size_t(size)})) return E_INVALIDARG;
    return view->configure(look);
} catch (...) {return E_FAIL;}

// The HTML bridge receives only normalized band levels, never PCM samples.
#include "loopback.h"
extern "C" __declspec(dllexport) void* WINAPI WebBands(void* handle,float* levels) try {
    auto source=static_cast<lunarion::Loopback*>(handle);
    if (!levels) { delete source; return nullptr; }
    if (!source) source=new lunarion::Loopback();
    auto bars=source->read({});
    std::copy(bars.begin(),bars.end(),levels);
    return source;
} catch (...) {
    return handle;
}
