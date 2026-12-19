#pragma once
#include <cstdint>

namespace lunarion {

struct PauseState {
    bool manual{};
    bool fullscreen{};
    bool locked{};
    bool displayOff{};
    bool suspended{};

    constexpr bool paused() const {
        return manual || fullscreen || locked || displayOff || suspended;
    }
};

struct Bounds {
    long left, top, right, bottom;
};

constexpr bool covers(Bounds window, Bounds monitor) {
    // DWM can round the outer frame by a pixel at fractional DPI.
    return window.left <= monitor.left + 1 && window.top <= monitor.top + 1 &&
           window.right >= monitor.right - 1 && window.bottom >= monitor.bottom - 1;
}

struct Crop {
    float left{}, top{}, right{1}, bottom{1};
};

constexpr Crop centerFill(std::uint32_t videoW, std::uint32_t videoH,
                          std::uint32_t screenW, std::uint32_t screenH) {
    if (!videoW || !videoH || !screenW || !screenH) return {};
    const double ratio = (double(videoW) * screenH) / (double(videoH) * screenW);
    if (ratio > 1) {
        const auto dx = static_cast<float>((1 - 1 / ratio) / 2);
        return {dx, 0, 1 - dx, 1};
    }
    const auto dy = static_cast<float>((1 - ratio) / 2);
    return {0, dy, 1, 1 - dy};
}
}
