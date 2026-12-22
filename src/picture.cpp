#include "picture.h"
#include <objidl.h>
#include <gdiplus.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <algorithm>
#include <cwchar>
#include <cstring>

namespace lunarion {
namespace {
bool suffix(const std::wstring& path, const wchar_t* extension) {
    const auto dot = path.rfind(L'.');
    return dot != std::wstring::npos && !_wcsicmp(path.c_str() + dot, extension);
}

// WIC also discovers the WebP extension supplied by Windows.
HRESULT readStill(const wchar_t* path, std::unique_ptr<Gdiplus::Bitmap>& image, UINT& w, UINT& h) {
    using Microsoft::WRL::ComPtr;
    ComPtr<IWICImagingFactory> factory;
    ComPtr<IWICBitmapDecoder> decoder;
    ComPtr<IWICBitmapFrameDecode> frame;
    ComPtr<IWICFormatConverter> converter;
    HRESULT hr = CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&factory));
    if (SUCCEEDED(hr)) hr = factory->CreateDecoderFromFilename(path, nullptr, GENERIC_READ,
                                                            WICDecodeMetadataCacheOnDemand, &decoder);
    if (SUCCEEDED(hr)) hr = decoder->GetFrame(0, &frame);
    if (SUCCEEDED(hr)) hr = frame->GetSize(&w, &h);
    if (FAILED(hr)) return hr;
    if (!w || !h || UINT64(w) * h > 64000000) return E_INVALIDARG;
    if (FAILED(hr = factory->CreateFormatConverter(&converter))) return hr;
    if (FAILED(hr = converter->Initialize(frame.Get(), GUID_WICPixelFormat32bppPBGRA,
        WICBitmapDitherTypeNone, nullptr, 0, WICBitmapPaletteTypeCustom))) return hr;
    auto bitmap = std::make_unique<Gdiplus::Bitmap>(static_cast<INT>(w), static_cast<INT>(h), PixelFormat32bppPARGB);
    Gdiplus::BitmapData data{};
    const Gdiplus::Rect rect(0, 0, static_cast<INT>(w), static_cast<INT>(h));
    if (!bitmap || bitmap->LockBits(&rect, Gdiplus::ImageLockModeWrite, PixelFormat32bppPARGB, &data) != Gdiplus::Ok)
        return E_OUTOFMEMORY;
    const UINT stride = static_cast<UINT>(data.Stride);
    hr = data.Stride > 0 ? converter->CopyPixels(nullptr, stride, stride * h, static_cast<BYTE*>(data.Scan0)) : E_FAIL;
    bitmap->UnlockBits(&data);
    if (SUCCEEDED(hr)) image = std::move(bitmap);
    return hr;
}
}

bool isPicture(const std::wstring& path) {
    return suffix(path,L".jpg") || suffix(path,L".jpeg") || suffix(path,L".png") ||
           suffix(path,L".webp") || suffix(path,L".gif");
}

Picture::Picture() = default;
Picture::~Picture() { close(); }
void Picture::close() {
    image_.reset();
    if (token_) Gdiplus::GdiplusShutdown(token_);
    token_ = 0;
    delays_.clear();
    index_ = width_ = height_ = 0;
}

HRESULT Picture::open(const std::wstring& path) {
    close();
    Gdiplus::GdiplusStartupInput startup;
    if (Gdiplus::GdiplusStartup(&token_, &startup, nullptr) != Gdiplus::Ok) return E_FAIL;
    if (!suffix(path, L".gif")) return readStill(path.c_str(), image_, width_, height_);
    auto bitmap = std::make_unique<Gdiplus::Bitmap>(path.c_str());
    if (!bitmap || bitmap->GetLastStatus() != Gdiplus::Ok) return E_FAIL;
    width_ = bitmap->GetWidth();
    height_ = bitmap->GetHeight();
    if (!width_ || !height_ || UINT64(width_) * height_ > 64000000) return E_INVALIDARG;
    const UINT count = bitmap->GetFrameCount(&Gdiplus::FrameDimensionTime);
    if (count > 1) {
        if (count > 100000) return E_INVALIDARG;
        delays_.assign(count, 100);
        const UINT size = bitmap->GetPropertyItemSize(PropertyTagFrameDelay);
        if (size >= sizeof(Gdiplus::PropertyItem) && size <= 1024 * 1024) {
            std::vector<BYTE> bytes(size);
            auto item = reinterpret_cast<Gdiplus::PropertyItem*>(bytes.data());
            if (bitmap->GetPropertyItem(PropertyTagFrameDelay, size, item) == Gdiplus::Ok &&
                item->type == PropertyTagTypeLong && item->length >= count * sizeof(UINT) && item->value) {
                const auto delay = static_cast<const UINT*>(item->value);
                for (UINT i = 0; i < count; ++i) delays_[i] = std::clamp(delay[i], 2u, 60000u) * 10;
            }
        }
    }
    image_ = std::move(bitmap);
    return S_OK;
}

HRESULT Picture::copy(BYTE* dst, UINT pitch) {
    Gdiplus::BitmapData data{};
    Gdiplus::Rect rect(0,0,static_cast<INT>(width_),static_cast<INT>(height_));
    if (!image_ || pitch<width_*4 || image_->LockBits(&rect,Gdiplus::ImageLockModeRead,PixelFormat32bppPARGB,&data)!=Gdiplus::Ok)
        return E_FAIL;
    for (UINT y=0; y<height_; ++y)
        std::memcpy(dst+y*pitch,static_cast<BYTE*>(data.Scan0)+ptrdiff_t(y)*data.Stride,width_*4);
    image_->UnlockBits(&data);
    return S_OK;
}

void Picture::advance() {
    if (!delay()) return;
    index_ = (index_ + 1) % static_cast<UINT>(delays_.size());
    image_->SelectActiveFrame(&Gdiplus::FrameDimensionTime, index_);
}

bool Picture::draw(HDC dc, RECT bounds) const {
    if (!image_ || IsRectEmpty(&bounds)) return false;
    const int w = bounds.right - bounds.left, h = bounds.bottom - bounds.top;
    const double scale = std::max(double(w) / width_, double(h) / height_);
    const auto sw = static_cast<float>(w / scale), sh = static_cast<float>(h / scale);
    Gdiplus::Graphics graphics(dc);
    graphics.SetCompositingMode(Gdiplus::CompositingModeSourceCopy);
    graphics.SetInterpolationMode(Gdiplus::InterpolationModeBilinear);
    return graphics.DrawImage(image_.get(), Gdiplus::RectF(0,0,static_cast<float>(w),static_cast<float>(h)),
        (static_cast<float>(width_) - sw) / 2, (static_cast<float>(height_) - sh) / 2,
        sw, sh, Gdiplus::UnitPixel) == Gdiplus::Ok;
}

std::wstring Picture::info() const {
    return std::wstring(delay() ? L"GIF" : L"Изображение") + L" · " +
           std::to_wstring(width_) + L" × " + std::to_wstring(height_);
}
}
