#pragma once
#include <windows.h>

namespace lunarion {
bool fullscreenOnPrimary();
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
