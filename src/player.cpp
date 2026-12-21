#include "player.h"
#include "policy.h"
#include <d3d11_4.h>
#include <new>
#include <shlwapi.h>
#include <mferror.h>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace lunarion {
namespace {
// Media Foundation callbacks can outlive the video. Never dereference the UI from a worker.
class Notifications final : public IMFMediaEngineNotify {
    LONG refs_{1};
    const HWND owner_;
    const WPARAM id_;
public:
    Notifications(HWND owner, WPARAM id) : owner_(owner), id_(id) {}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (iid != IID_IUnknown && iid != __uuidof(IMFMediaEngineNotify)) return E_NOINTERFACE;
        *out = static_cast<IMFMediaEngineNotify*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override {
        const auto remaining = InterlockedDecrement(&refs_);
        if (!remaining) delete this;
        return remaining;
    }
    HRESULT STDMETHODCALLTYPE EventNotify(DWORD event, DWORD_PTR arg, DWORD code) override {
        switch (event) {
        case MF_MEDIA_ENGINE_EVENT_NOTIFYSTABLESTATE:
            SetEvent(reinterpret_cast<HANDLE>(arg));
            break;
        case MF_MEDIA_ENGINE_EVENT_CANPLAY:
        case MF_MEDIA_ENGINE_EVENT_FORMATCHANGE:
        case MF_MEDIA_ENGINE_EVENT_ERROR:
        case MF_MEDIA_ENGINE_EVENT_RESOURCELOST: {
            MediaEvent notice{event};
            if (event == MF_MEDIA_ENGINE_EVENT_ERROR) {
                notice.mediaError = static_cast<USHORT>(arg);
                notice.result = static_cast<HRESULT>(code);
            }
            PostMessageW(owner_, mediaMessage, id_, notice.pack());
            break;
        }
        // STREAMRENDERINGERROR can describe an optional stream (e.g. audio).
        // Require usable video at CANPLAY instead of aborting the entire file.
        }
        return S_OK;
    }
};

#define TRY_HR(call) do { const HRESULT result = (call); if (FAILED(result)) return result; } while (false)

HRESULT createVideoManager(IMFDXGIDeviceManager** out) {
    ComPtr<ID3D11Device> device;
    TRY_HR(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
        D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, nullptr));
    ComPtr<ID3D11Multithread> lock;
    TRY_HR(device.As(&lock));
    lock->SetMultithreadProtected(TRUE);
    UINT token{};
    ComPtr<IMFDXGIDeviceManager> manager;
    TRY_HR(MFCreateDXGIDeviceManager(&token, &manager));
    TRY_HR(manager->ResetDevice(device.Get(), token));
    *out = manager.Detach();
    return S_OK;
}
}

HRESULT Player::open(HWND owner, HWND surface, const wchar_t* path, bool useGpu) {
    close();
    ++id_;
    // SetSource expects a URL. Resolve relative arguments and escape filename
    // characters through Windows instead of using a synthetic stream name.
    std::vector<wchar_t> absolute(32768);
    const DWORD length = GetFullPathNameW(path, static_cast<DWORD>(absolute.size()), absolute.data(), nullptr);
    if (!length) return HRESULT_FROM_WIN32(GetLastError());
    if (length >= absolute.size()) return HRESULT_FROM_WIN32(ERROR_FILENAME_EXCED_RANGE);
    DWORD capacity = length * 12 + 32;
    std::vector<wchar_t> url(capacity);
    TRY_HR(UrlCreateFromPathW(absolute.data(), url.data(), &capacity, 0));
    ComPtr<IMFMediaEngineClassFactory> factory;
    TRY_HR(CoCreateInstance(CLSID_MFMediaEngineClassFactory, nullptr,
                            CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory)));
    ComPtr<IMFAttributes> attributes;
    TRY_HR(MFCreateAttributes(&attributes, 3));
    ComPtr<Notifications> events;
    events.Attach(new (std::nothrow) Notifications(owner, id_));
    if (!events) return E_OUTOFMEMORY;
    TRY_HR(attributes->SetUnknown(MF_MEDIA_ENGINE_CALLBACK, events.Get()));
    TRY_HR(attributes->SetUINT64(MF_MEDIA_ENGINE_PLAYBACK_HWND, reinterpret_cast<UINT_PTR>(surface)));
    if (useGpu && SUCCEEDED(createVideoManager(&manager_))) {
        TRY_HR(attributes->SetUnknown(MF_MEDIA_ENGINE_DXGI_MANAGER, manager_.Get()));
    }
    // Rendering mode lets Media Foundation pace frames without a timer or a busy render loop.
    ComPtr<IMFMediaEngine> base;
    TRY_HR(factory->CreateInstance(0, attributes.Get(), &base));
    const HRESULT query = base.As(&engine_);
    if (FAILED(query)) {
        base->Shutdown();
        return query;
    }
    TRY_HR(engine_->SetMuted(TRUE));
    TRY_HR(engine_->SetLoop(TRUE));
    TRY_HR(engine_->SetPreload(MF_MEDIA_ENGINE_PRELOAD_AUTOMATIC));
    BSTR name = SysAllocString(url.data());
    if (!name) return E_OUTOFMEMORY;
    // Automatic preload starts the asynchronous open. Load() here would restart it.
    const HRESULT source = engine_->SetSource(name);
    SysFreeString(name);
    return source;
}

MediaEvent Player::details(MediaEvent event) const {
    if (engine_ && event.type == MF_MEDIA_ENGINE_EVENT_ERROR) {
        ComPtr<IMFMediaError> error;
        if (SUCCEEDED(engine_->GetError(&error)) && error) {
            if (!event.mediaError) event.mediaError = error->GetErrorCode();
            if (!FAILED(event.result)) event.result = error->GetExtendedErrorCode();
        }
    }
    return event;
}

FrameStats Player::frameStats() const {
    if (!engine_) return {};
    auto read = [&](MF_MEDIA_ENGINE_STATISTIC counter) {
        PROPVARIANT stat{};
        std::optional<ULONGLONG> value;
        if (SUCCEEDED(engine_->GetStatistics(counter, &stat))) {
            if (stat.vt == VT_UI4) value = stat.ulVal;
            else if (stat.vt == VT_UI8) value = stat.uhVal.QuadPart;
        }
        PropVariantClear(&stat);
        return value;
    };
    return {read(MF_MEDIA_ENGINE_STATISTIC_FRAMES_RENDERED),
            read(MF_MEDIA_ENGINE_STATISTIC_FRAMES_DROPPED)};
}

HRESULT Player::resize(HWND surface) {
    if (!engine_ || !engine_->HasVideo()) return MF_E_INVALIDMEDIATYPE;
    RECT dst{};
    if (!GetClientRect(surface, &dst) || IsRectEmpty(&dst)) return E_FAIL;
    DWORD w{}, h{};
    if (FAILED(engine_->GetVideoAspectRatio(&w, &h)) || !w || !h)
        TRY_HR(engine_->GetNativeVideoSize(&w, &h));
    const Crop crop = centerFill(w, h, dst.right, dst.bottom);
    const MFVideoNormalizedRect src{crop.left, crop.top, crop.right, crop.bottom};
    return engine_->UpdateVideoStream(&src, &dst, nullptr);
}

HRESULT Player::pause(bool value) {
    if (!engine_) return E_UNEXPECTED;
    return value ? engine_->Pause() : engine_->Play();
}

void Player::repaint() {
    if (engine_) engine_->UpdateVideoStream(nullptr, nullptr, nullptr);
}

void Player::close() {
    if (engine_) engine_->Shutdown();
    engine_.Reset();
    manager_.Reset();
}
}
