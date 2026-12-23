#include "settings.h"
#include "picture.h"
#include <cwchar>

namespace lunarion {
namespace {
constexpr wchar_t preferencesKey[] = L"Software\\Lunarion";
constexpr wchar_t runKey[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
constexpr wchar_t runValue[] = L"Lunarion.Core";
constexpr DWORD pathCapacity = 32768;

std::wstring readString(HKEY root, const wchar_t* key, const wchar_t* name) {
    DWORD bytes{};
    if (RegGetValueW(root, key, name, RRF_RT_REG_SZ, nullptr, nullptr, &bytes) ||
        !bytes || bytes > pathCapacity * sizeof(wchar_t) || bytes % sizeof(wchar_t)) return {};
    std::wstring value(bytes / sizeof(wchar_t), L'\0');
    if (RegGetValueW(root, key, name, RRF_RT_REG_SZ, nullptr, value.data(), &bytes)) return {};
    value.resize(std::wcslen(value.c_str()));
    return value;
}

LSTATUS writeString(HKEY root, const wchar_t* key, const wchar_t* name, const std::wstring& value) {
    if (value.empty()) {
        const auto result = RegDeleteKeyValueW(root, key, name);
        return result == ERROR_FILE_NOT_FOUND || result == ERROR_PATH_NOT_FOUND ? ERROR_SUCCESS : result;
    }
    if (value.size() >= pathCapacity) return ERROR_FILENAME_EXCED_RANGE;
    return RegSetKeyValueW(root, key, name, REG_SZ, value.c_str(),
                           static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
}

std::wstring startupCommand() {
    std::wstring exe(pathCapacity, L'\0');
    const auto n = GetModuleFileNameW(nullptr, exe.data(), pathCapacity);
    if (!n || n >= pathCapacity) return {};
    exe.resize(n);
    return L"\"" + exe + L"\" " + startupFlag;
}
}

Preferences Settings::load() const {
    Preferences prefs;
    prefs.lastVideo = readString(root_, preferencesKey, L"LastVideo");
    DWORD flag{}, size = sizeof(flag);
    if (RegGetValueW(root_, preferencesKey, L"UnloadFullscreen", RRF_RT_REG_DWORD,
                     nullptr, &flag, &size) == ERROR_SUCCESS && size == sizeof(flag))
        prefs.unloadFullscreen = flag != 0;
    auto read = [&](const wchar_t* name, DWORD fallback) {
        DWORD value{}, bytes = sizeof(value);
        return RegGetValueW(root_, preferencesKey, name, RRF_RT_REG_DWORD, nullptr, &value, &bytes) == ERROR_SUCCESS
            ? value : fallback;
    };
    prefs.delaySeconds = read(L"DelaySeconds", 10);
    if (!prefs.delaySeconds || prefs.delaySeconds > 300) prefs.delaySeconds = 10;
    prefs.pauseMaximized = read(L"PauseMaximized", 0) != 0;
    prefs.pauseBattery = read(L"PauseBattery", 0) != 0;
    prefs.rules = readString(root_, preferencesKey, L"Rules");
    return prefs;
}

void Settings::record(const std::wstring& path) const {
    auto old = readString(root_, preferencesKey, L"History");
    std::wstring result = path;
    size_t start{};
    for (int count = 1; count < 50 && start < old.size();) {
        const auto cut = old.find(L'\n', start);
        auto item = old.substr(start, cut - start);
        if (item.size() + result.size() + 1 >= pathCapacity) break;
        if (!item.empty() && _wcsicmp(path.c_str(), item.c_str())) {
            result += L"\n" + item;
            ++count;
        }
        if (cut == std::wstring::npos) break;
        start = cut + 1;
    }
    if (result != old) writeString(root_, preferencesKey, L"History", result);
}

LSTATUS Settings::saveVideo(const std::wstring& path) const {
    return writeString(root_, preferencesKey, L"LastVideo", path);
}

LSTATUS Settings::saveUnload(bool enabled) const {
    const DWORD flag = enabled ? 1 : 0;
    return RegSetKeyValueW(root_, preferencesKey, L"UnloadFullscreen", REG_DWORD, &flag, sizeof(flag));
}

Startup Settings::startup() const {
    const auto saved = readString(root_, runKey, runValue);
    if (saved.empty()) return Startup::off;
    return _wcsicmp(saved.c_str(), startupCommand().c_str()) ? Startup::other : Startup::current;
}

LSTATUS Settings::setStartup(bool enabled) const {
    if (!enabled) return writeString(root_, runKey, runValue, {});
    const auto command = startupCommand();
    if (command.empty() || command.size() >= MAX_PATH) return ERROR_FILENAME_EXCED_RANGE;
    return writeString(root_, runKey, runValue, command);
}

std::wstring resolveVideo(const std::wstring& path) {
    const auto dot = path.find_last_of(L'.');
    if (dot == std::wstring::npos) return {};
    if (!isPicture(path)) {
        bool supported = false;
        for (const auto ext : {L".mp4",L".m4v",L".mov",L".wmv",L".avi",L".webm",L".mkv",L".lunar",L".html",L".htm"})
            if (!_wcsicmp(path.c_str() + dot, ext)) supported = true;
        if (!supported) return {};
    }
    std::wstring full(pathCapacity, L'\0');
    const auto n = GetFullPathNameW(path.c_str(), pathCapacity, full.data(), nullptr);
    if (!n || n >= pathCapacity) return {};
    full.resize(n);
    const DWORD flags = GetFileAttributesW(full.c_str());
    if (flags == INVALID_FILE_ATTRIBUTES || (flags & FILE_ATTRIBUTE_DIRECTORY)) return {};
    full.shrink_to_fit();
    return full;
}
}
