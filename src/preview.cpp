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
__declspec(dllexport) void WINAPI ClosePreview(Scene* view) { delete view; }
}
