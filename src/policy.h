#pragma once
#include <cstdint>

namespace lunarion {

struct PauseState {
    bool manual{};
    bool fullscreen{};
    bool locked{};
    bool displayOff{};
    bool suspended{};
    bool battery{};

    constexpr bool paused() const {
        return manual || fullscreen || locked || displayOff || suspended || battery;
    }
};

enum class Foreground { normal, fullscreen, capture };
enum class Transition { keep, release, restore };

struct FullscreenPolicy {
    std::uint64_t delayMs{10000};
    bool enabled{true};
    bool released{};
    std::uint64_t releaseAt{};

    void reset() {
        released = false;
        releaseAt = 0;
    }

    Transition update(PauseState& pause, Foreground active, std::uint64_t now) {
        // Capture tools temporarily cover the desktop. Leave its contents alone.
        if (active == Foreground::capture || pause.locked || pause.displayOff || pause.suspended) {
            releaseAt = 0;
            return Transition::keep;
        }
        pause.fullscreen = active == Foreground::fullscreen;
        if (pause.manual) {
            releaseAt = 0;
            return Transition::keep;
        }
        if (!enabled || !pause.fullscreen) {
            releaseAt = 0;
            if (released) {
                released = false;
                return Transition::restore;
            }
        } else if (!released) {
            if (!releaseAt) releaseAt = now + delayMs;
            if (now >= releaseAt) {
                released = true;
                releaseAt = 0;
                return Transition::release;
            }
        }
        return Transition::keep;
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
