#pragma once
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfmediaengine.h>
#include <wrl/client.h>

namespace lunarion {
inline constexpr UINT mediaMessage = WM_APP + 2;

class Player {
public:
    Player() = default;
    Player(const Player&) = delete;
    Player& operator=(const Player&) = delete;
    ~Player() { close(); }

    HRESULT open(HWND owner, HWND surface, const wchar_t* path, bool useGpu);
    HRESULT resize(HWND surface);
    HRESULT pause(bool value);
    void repaint();
    void close();
    bool current(WPARAM id) const { return engine_ && id == id_; }
    bool gpuRequested() const { return manager_ != nullptr; }
private:
    Microsoft::WRL::ComPtr<IMFMediaEngineEx> engine_;
    Microsoft::WRL::ComPtr<IMFDXGIDeviceManager> manager_;
    WPARAM id_{};
};
}
