#pragma once
#include "player.h"
#include <chrono>
#include <optional>
#include <pdh.h>
#include <string>

namespace lunarion {
std::wstring videoInfo(const wchar_t* path);

struct MemorySample {
    SIZE_T workingSet{};
    SIZE_T privateCommit{};
    std::optional<SIZE_T> privateWorkingSet;
};

MemorySample memorySnapshot();

class UnloadReport {
public:
    void begin(MemorySample before, ULONGLONG now);
    void sample(ULONGLONG now, bool restoring);
    std::wstring summary() const;

private:
    MemorySample before_{}, after_{};
    ULONGLONG start_{}, delay_{};
    bool pending_{};
    bool complete_{};
};

class Diagnostics {
public:
    Diagnostics() = default;
    Diagnostics(const Diagnostics&) = delete;
    Diagnostics& operator=(const Diagnostics&) = delete;
    ~Diagnostics() { cancel(); }

    bool active() const { return measuring_; }
    void start(const Player& player, const ULONGLONG* sceneFrames = nullptr);
    std::wstring finish(const Player& player, const ULONGLONG* sceneFrames = nullptr);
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
