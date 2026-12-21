#pragma once
#include <windows.h>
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
    void start(ULONG frames);
    std::wstring finish(ULONG frames);
    void cancel();

private:
    bool measuring_{};
    PDH_HQUERY query_{};
    PDH_HCOUNTER decode_{};
    ULONGLONG startMs_{};
    ULONGLONG cpuStart_{};
    ULONG framesStart_{};
};
}
