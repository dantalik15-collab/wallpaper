#pragma once
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfmediaengine.h>
#include <wrl/client.h>
#include <optional>

namespace lunarion {
inline constexpr UINT mediaMessage = WM_APP + 2;

// x64: pass the event, Media Engine error and HRESULT together. No heap
// allocation or pointer to the player crosses the asynchronous message queue.
struct MediaEvent {
    DWORD type{};
    USHORT mediaError{};
    HRESULT result{};
    LPARAM pack() const {
        static_assert(sizeof(LPARAM) == 8);
        return static_cast<LPARAM>((UINT64(static_cast<DWORD>(result)) << 32) |
                                   (UINT64(mediaError) << 16) | type);
    }
    static MediaEvent unpack(LPARAM value) {
        const auto bits = static_cast<UINT64>(value);
        return {static_cast<DWORD>(bits & 0xffff), static_cast<USHORT>(bits >> 16),
                static_cast<HRESULT>(bits >> 32)};
    }
};

struct FrameStats {
    std::optional<ULONGLONG> rendered;
    std::optional<ULONGLONG> dropped;
};

class Player {
public:
    Player() = default;
    Player(const Player&) = delete;
    Player& operator=(const Player&) = delete;
    ~Player() { close(); }

    HRESULT open(HWND owner, HWND surface, const wchar_t* path, bool useGpu);
    HRESULT resize(HWND surface);
    HRESULT pause(bool value);
    double position() const { return engine_ ? engine_->GetCurrentTime() : 0.0; }
    HRESULT seek(double seconds) { return engine_ ? engine_->SetCurrentTime(seconds) : E_UNEXPECTED; }
    void repaint();
    MediaEvent details(MediaEvent event) const;
    FrameStats frameStats() const;
    void close();
    bool current(WPARAM id) const { return engine_ && id == id_; }
    bool gpuRequested() const { return manager_ != nullptr; }
private:
    Microsoft::WRL::ComPtr<IMFMediaEngineEx> engine_;
    Microsoft::WRL::ComPtr<IMFDXGIDeviceManager> manager_;
    WPARAM id_{};
};
}
