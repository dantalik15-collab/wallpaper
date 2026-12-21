#pragma once
#include "player.h"
#include <chrono>
#include <pdh.h>
#include <string>

namespace lunarion {
std::wstring videoInfo(const wchar_t* path);

class Diagnostics {
public:
    Diagnostics() = default;
    Diagnostics(const Diagnostics&) = delete;
    Diagnostics& operator=(const Diagnostics&) = delete;
    ~Diagnostics() { cancel(); }

    bool active() const { return measuring_; }
    void start(const Player& player);
    std::wstring finish(const Player& player);
    void cancel();

private:
    bool measuring_{};
    PDH_HQUERY query_{};
    PDH_HCOUNTER decode_{};
    using Clock = std::chrono::steady_clock;
    Clock::time_point start_{};
    double setupMs_{};
    ULONGLONG cpuStart_{};
    FrameStats framesStart_{};
    std::wstring memory_;
};
}
