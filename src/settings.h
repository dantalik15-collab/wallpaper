#pragma once
#include <windows.h>
#include <string>

namespace lunarion {
inline constexpr wchar_t startupFlag[] = L"--startup";

struct Preferences {
    std::wstring lastVideo;
    bool unloadFullscreen{true};
    DWORD delaySeconds{10};
    bool pauseMaximized{};
    bool pauseBattery{};
    std::wstring rules;
};

enum class Startup { off, current, other };

// The application uses the current user only. Tests supply an isolated root.
class Settings {
public:
    explicit Settings(HKEY root = HKEY_CURRENT_USER) : root_(root) {}
    Preferences load() const;
    LSTATUS saveVideo(const std::wstring& path) const;
    void record(const std::wstring& path) const;
    LSTATUS saveUnload(bool enabled) const;
    Startup startup() const;
    LSTATUS setStartup(bool enabled) const;

private:
    HKEY root_;
};

std::wstring resolveVideo(const std::wstring& path);
}
