#include "settings.h"
#include "playlist.h"
#include <cstdio>
#include <filesystem>

using namespace lunarion;

#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "Failure: %s, line %d\n", #expr, __LINE__); return false; } } while (false)

namespace {
bool verify(HKEY root) {
    const Settings settings(root);
    CHECK(settings.load().lastVideo.empty());
    CHECK(settings.load().unloadFullscreen);
    CHECK(settings.startup() == Startup::off);

    const auto video = resolveVideo(L".\\Lunarion-Test.mp4");
    CHECK(!video.empty() && std::filesystem::path(video).is_absolute());
    CHECK(resolveVideo(L"missing.mp4").empty());
    CHECK(resolveVideo(L"settings_test.exe").empty());
    const std::wstring unicode = L"C:\\Мои обои\\Луна #1.mp4";
    CHECK(settings.saveVideo(unicode) == ERROR_SUCCESS);
    CHECK(settings.saveUnload(false) == ERROR_SUCCESS);

    const auto second = resolveVideo(L"motion.gif");
    CHECK(!second.empty());
    Playlist queue;
    CHECK(!queue.parse(L"1\n" + video + L"\n" + second));
    CHECK(!queue.parse(L"10\n" + video));
    CHECK(queue.parse(L"10\n" + video + L"\n" + second));
    CHECK(queue.next(0, false).empty() && queue.next(9999, false).empty());
    CHECK(queue.next(10000, true).empty());
    CHECK(queue.next(11000, false) == second);
    CHECK(queue.next(12000, false).empty());
    CHECK(queue.next(22000, false) == video);
    settings.record(video);
    settings.record(second);
    settings.record(video);
    wchar_t history[1024]{};
    DWORD bytes = sizeof(history);
    CHECK(RegGetValueW(root, L"Software\\Lunarion", L"History", RRF_RT_REG_SZ, nullptr, history, &bytes) == ERROR_SUCCESS);
    CHECK(history == video + L"\n" + second);
    const Settings restarted(root);
    CHECK(restarted.load().lastVideo == unicode);
    CHECK(!restarted.load().unloadFullscreen);
    CHECK(restarted.saveVideo(video) == ERROR_SUCCESS);
    CHECK(resolveVideo(restarted.load().lastVideo) == video);
    CHECK(restarted.startup() == Startup::off);
    CHECK(restarted.setStartup(true) == ERROR_SUCCESS);
    CHECK(restarted.startup() == Startup::current);

    // Read the test command directly. Neither the real Run key nor an executable
    // in it is used by this test.
    constexpr auto key = L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
    wchar_t command[MAX_PATH]{}, exe[MAX_PATH]{};
    DWORD size = sizeof(command);
    CHECK(RegGetValueW(root, key, L"Lunarion.Core", RRF_RT_REG_SZ, nullptr, command, &size) == ERROR_SUCCESS);
    CHECK(GetModuleFileNameW(nullptr, exe, MAX_PATH) > 0);
    CHECK(command == std::wstring(L"\"") + exe + L"\" --startup");
    constexpr wchar_t old[] = L"\"C:\\Old folder\\Lunarion.Core.exe\" --startup";
    CHECK(RegSetKeyValueW(root, key, L"Lunarion.Core", REG_SZ, old, sizeof(old)) == ERROR_SUCCESS);
    CHECK(settings.startup() == Startup::other);
    CHECK(settings.setStartup(false) == ERROR_SUCCESS);
    CHECK(settings.startup() == Startup::off);
    CHECK(settings.saveVideo({}) == ERROR_SUCCESS);
    CHECK(settings.saveVideo({}) == ERROR_SUCCESS); // Clearing twice is safe.
    CHECK(settings.load().lastVideo.empty() && !settings.load().unloadFullscreen);
    CHECK(settings.saveUnload(true) == ERROR_SUCCESS);
    CHECK(settings.load().unloadFullscreen);
    return true;
}
}

int main() {
    const auto name = L"Software\\LunarionTest-" + std::to_wstring(GetCurrentProcessId()) +
                      L"-" + std::to_wstring(GetTickCount64());
    HKEY root{};
    DWORD disposition{};
    if (RegCreateKeyExW(HKEY_CURRENT_USER, name.c_str(), 0, nullptr, 0, KEY_READ | KEY_WRITE,
                        nullptr, &root, &disposition) != ERROR_SUCCESS) return 1;
    if (disposition != REG_CREATED_NEW_KEY) {
        RegCloseKey(root);
        return 1;
    }
    const bool passed = verify(root);
    RegCloseKey(root);
    if (RegDeleteTreeW(HKEY_CURRENT_USER, name.c_str()) != ERROR_SUCCESS) return 1;
    if (passed) std::puts("Settings round trip and isolated startup registration passed");
    return passed ? 0 : 1;
}
