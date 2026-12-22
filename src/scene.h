#pragma once
#include "scene_data.h"
#include <windows.h>
#include <memory>
#include <string>

namespace lunarion {
bool isScene(const std::wstring& file);
class Scene {
    struct Gpu;
    std::unique_ptr<Gpu> gpu_;
    SceneData data_;
public:
    Scene();
    ~Scene();
    HRESULT open(HWND window, const std::wstring& file);
    HRESULT init(HWND window, int width, int height, Bytes pixels, UINT outW, UINT outH);
    HRESULT update(Bytes config);
    HRESULT draw(double seconds, float x, float y, BYTE* pixels = nullptr, UINT stride = 0);
    bool timeVarying() const;
    bool animated() const { return data_.parallax || timeVarying(); }
    int fps() const { return data_.fps; }
    std::wstring info() const;
};
}
