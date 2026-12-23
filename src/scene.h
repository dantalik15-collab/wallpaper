#pragma once
#include "look.h"
#include <windows.h>
#include <memory>
#include <string>

namespace lunarion {
bool isScene(const std::wstring& file);
class Scene {
    struct Gpu;
    std::unique_ptr<Gpu> gpu_;
    SceneData data_;
    Look look_;
    double scaled_{},previous_{};
    bool changed_{true},listening_{};
public:
    Scene();
    ~Scene();
    HRESULT open(HWND window, const std::wstring& file,UINT size=0);
    HRESULT openSource(HWND target,const std::wstring& path,UINT size=0);
    HRESULT configure(const Look& look);
    void resetClock() {scaled_=previous_=0;}
    HRESULT init(HWND window, int width, int height, Bytes pixels, UINT outW, UINT outH);
    HRESULT update(Bytes config);
    HRESULT draw(double seconds, float x, float y, BYTE* pixels = nullptr, UINT stride = 0,
                 const Spectrum::Bars* externalAudio=nullptr);
    void listen(bool enabled);
    bool timeVarying() const;
    bool calendar() const {return look_[Look::Clock] || look_[Look::Date];}
    bool animated() const {
        int depth=(data_.global&1) && look_[Look::Depth]>=0 ? look_[Look::Depth] : data_.parallax;
        return depth || look_[Look::Cursor] || timeVarying();
    }
    int fps() const { return data_.fps; }
    std::wstring info() const;
};
}
