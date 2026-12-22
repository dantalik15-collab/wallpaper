#pragma once
#include <windows.h>
#include "policy.h"
#include "settings.h"

namespace lunarion {
Foreground foregroundOnPrimary(const Preferences& prefs);
class Desktop {
public:
    bool attach(HINSTANCE instance);
    bool valid() const;
    void detach();
    HWND window() const { return surface_; }

private:
    HWND surface_{};
    HWND host_{};
    HWND icons_{};
    DWORD explorer_{};
};
}
