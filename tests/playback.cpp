#include "player.h"
#include "diagnostics.h"
#include <cstdio>
#include <filesystem>

using namespace lunarion;

namespace {
bool play(HWND window, const wchar_t* path, bool gpu) {
    Player player;
    HRESULT hr = player.open(window, window, path, gpu);
    std::printf("Open: 0x%08lX, DXGI: %d\n", static_cast<unsigned long>(hr), player.gpuRequested());
    if (FAILED(hr)) return false;
    bool started = false;
    bool reopened = false;
    double position{};
    Diagnostics diagnostics;
    const auto deadline = GetTickCount64() + 12000;
    while (GetTickCount64() < deadline) {
        MSG msg{};
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            if (msg.message != mediaMessage) {
                DispatchMessageW(&msg);
                continue;
            }
            if (!player.current(msg.wParam)) continue;
            auto event = player.details(MediaEvent::unpack(msg.lParam));
            std::printf("Event: %lu, MF: %u, HRESULT: 0x%08lX\n", event.type,
                        static_cast<unsigned>(event.mediaError), static_cast<unsigned long>(event.result));
            if (event.type == MF_MEDIA_ENGINE_EVENT_ERROR || event.type == MF_MEDIA_ENGINE_EVENT_RESOURCELOST)
                return false;
            if (event.type == MF_MEDIA_ENGINE_EVENT_CANPLAY && !started) {
                hr = player.resize(window);
                if (SUCCEEDED(hr) && reopened) hr = player.seek(position);
                if (SUCCEEDED(hr)) {
                    ShowWindow(window, SW_SHOWNOACTIVATE);
                    hr = player.pause(false);
                }
                if (FAILED(hr)) {
                    std::printf("Render/play: 0x%08lX\n", static_cast<unsigned long>(hr));
                    return false;
                }
                started = true;
                diagnostics.start(player.renderedFrames());
            }
        }
        const auto frames = started ? player.renderedFrames() : 0;
        if (frames >= 3) {
            std::printf("Frames rendered: %lu\n", frames);
            if (FAILED(player.pause(true))) return false;
            if (diagnostics.finish(frames).empty() || diagnostics.active()) return false;
            if (reopened) return true;
            position = player.position();
            player.close();
            if (player.gpuRequested() || player.renderedFrames() != 0) return false;
            reopened = true;
            started = false;
            std::printf("Reopening player at %.3f seconds\n", position);
            if (FAILED(player.open(window, window, path, gpu))) return false;
        }
        MsgWaitForMultipleObjects(0, nullptr, FALSE, 50, QS_ALLINPUT);
    }
    std::puts("Timed out waiting for frames");
    return false;
}
}

int main() {
    const MediaEvent original{MF_MEDIA_ENGINE_EVENT_ERROR, MF_MEDIA_ENGINE_ERR_DECODE, E_ACCESSDENIED};
    const auto decoded = MediaEvent::unpack(original.pack());
    if (decoded.type != original.type || decoded.result != original.result ||
        decoded.mediaError != original.mediaError) return 1;

    // Exercise a local path with whitespace and non-ASCII characters on Windows.
    const std::filesystem::path path = L"Тест Lunarion.mp4";
    std::filesystem::copy_file("Lunarion-Test.mp4", path, std::filesystem::copy_options::overwrite_existing);
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 1;
    if (FAILED(MFStartup(MF_VERSION))) {
        CoUninitialize();
        return 1;
    }
    HWND window = CreateWindowExW(WS_EX_TOOLWINDOW, L"STATIC", L"Lunarion playback test",
                                  WS_POPUP, 0, 0, 320, 180, nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
    const auto info = videoInfo(std::filesystem::absolute(path).c_str());
    const bool metadata = info.find(L"H.264") != std::wstring::npos &&
                          info.find(L"640 × 360") != std::wstring::npos &&
                          info.find(L"24.00") != std::wstring::npos;
    std::printf("H.264, 640x360, 24 fps metadata: %s\n", metadata ? "OK" : "FAIL");
    const bool result = window && metadata && (play(window, path.c_str(), true) || play(window, path.c_str(), false));
    if (window) DestroyWindow(window);
    MFShutdown();
    CoUninitialize();
    std::filesystem::remove(path);
    return result ? 0 : 1;
}
