// Loaded only by the library. Read one video frame on a background MTA thread.
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstdint>
#include <cstdlib>
#include <cstring>

using Microsoft::WRL::ComPtr;
namespace {
constexpr DWORD video = static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM);
struct Info {
    UINT32 width, height, thumbWidth, thumbHeight;
    double fps, seconds;
};
#define CHECK_HR(call) do { const HRESULT result = (call); if (FAILED(result)) return result; } while (false)

HRESULT extract(const wchar_t* path, Info& info, BYTE* pixels, UINT limit) {
    ComPtr<IMFAttributes> attrs;
    CHECK_HR(MFCreateAttributes(&attrs, 1));
    CHECK_HR(attrs->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, TRUE));
    ComPtr<IMFSourceReader> reader;
    CHECK_HR(MFCreateSourceReaderFromURL(path, attrs.Get(), &reader));
    CHECK_HR(reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_ALL_STREAMS), FALSE));
    CHECK_HR(reader->SetStreamSelection(video, TRUE));
    ComPtr<IMFMediaType> native, format, actual;
    CHECK_HR(reader->GetNativeMediaType(video, 0, &native));
    CHECK_HR(MFGetAttributeSize(native.Get(), MF_MT_FRAME_SIZE, &info.width, &info.height));
    if (!info.width || !info.height || info.width > 8192 || info.height > 8192) return E_INVALIDARG;
    UINT32 n{}, d{};
    if (SUCCEEDED(MFGetAttributeRatio(native.Get(), MF_MT_FRAME_RATE, &n, &d)) && d)
        info.fps = double(n) / d;
    PROPVARIANT duration{};
    if (SUCCEEDED(reader->GetPresentationAttribute(static_cast<DWORD>(MF_SOURCE_READER_MEDIASOURCE),
        MF_PD_DURATION, &duration)) && duration.vt == VT_UI8)
        info.seconds = static_cast<double>(duration.uhVal.QuadPart) / 10000000.0;
    PropVariantClear(&duration);
    CHECK_HR(MFCreateMediaType(&format));
    CHECK_HR(format->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
    CHECK_HR(format->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32));
    CHECK_HR(reader->SetCurrentMediaType(video, nullptr, format.Get()));
    CHECK_HR(reader->GetCurrentMediaType(video, &actual));
    UINT32 width{}, height{};
    CHECK_HR(MFGetAttributeSize(actual.Get(), MF_MT_FRAME_SIZE, &width, &height));
    if (!width || !height || width > 8192 || height > 8192) return E_INVALIDARG;
    if (info.seconds > 2) {
        PROPVARIANT pos{};
        pos.vt = VT_I8;
        pos.hVal.QuadPart = 10000000;
        reader->SetCurrentPosition(GUID_NULL, pos);
    }
    ComPtr<IMFSample> sample;
    for (int i = 0; i < 12 && !sample; ++i) {
        DWORD flags{};
        CHECK_HR(reader->ReadSample(video, 0, nullptr, &flags, nullptr, &sample));
        if (flags & (MF_SOURCE_READERF_ERROR | MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED)) return E_FAIL;
        if (flags & MF_SOURCE_READERF_ENDOFSTREAM) break;
    }
    if (!sample) return E_FAIL;
    ComPtr<IMFMediaBuffer> buffer;
    CHECK_HR(sample->ConvertToContiguousBuffer(&buffer));
    ComPtr<IMF2DBuffer> surface;
    BYTE* row{};
    LONG stride{};
    if (SUCCEEDED(buffer.As(&surface))) {
        CHECK_HR(surface->Lock2D(&row, &stride));
    } else {
        stride = static_cast<LONG>(MFGetAttributeUINT32(actual.Get(), MF_MT_DEFAULT_STRIDE,
                                                       static_cast<UINT32>(-static_cast<LONG>(width * 4))));
        DWORD bytes{};
        CHECK_HR(buffer->Lock(&row, nullptr, &bytes));
        const auto pitch = std::abs(static_cast<long long>(stride));
        if (pitch < width * 4 || pitch * height > bytes) {
            buffer->Unlock();
            return E_FAIL;
        }
        if (stride < 0) row += pitch * (height - 1);
    }
    const UINT side = std::max(width, height);
    info.thumbWidth = std::max(1u, width * limit / side);
    info.thumbHeight = std::max(1u, height * limit / side);
    for (UINT y = 0; y < info.thumbHeight; ++y) {
        const auto line = row + static_cast<ptrdiff_t>(y * height / info.thumbHeight) * stride;
        for (UINT x = 0; x < info.thumbWidth; ++x) {
            std::memcpy(pixels, line + (x * width / info.thumbWidth) * 4, 4);
            pixels += 4;
        }
    }
    if (surface) surface->Unlock2D();
    else buffer->Unlock();
    return S_OK;
}
}

extern "C" __declspec(dllexport) HRESULT WINAPI ReadCover(const wchar_t* path, Info* info,
                                                        BYTE* pixels, UINT limit) {
    if (!path || !info || !pixels || !limit || limit > 1024) return E_INVALIDARG;
    *info = {};
    CHECK_HR(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
    auto hr = MFStartup(MF_VERSION);
    if (SUCCEEDED(hr)) {
        hr = extract(path, *info, pixels, limit);
        MFShutdown();
    }
    CoUninitialize();
    return hr;
}
