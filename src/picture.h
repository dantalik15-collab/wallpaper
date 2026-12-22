#pragma once
#include <windows.h>
#include <memory>
#include <string>
#include <vector>

namespace Gdiplus { class Bitmap; }
namespace lunarion {
bool isPicture(const std::wstring& path);

class Picture {
    ULONG_PTR token_{};
    std::unique_ptr<Gdiplus::Bitmap> image_;
    std::vector<UINT> delays_;
    UINT index_{};
    UINT width_{}, height_{};
public:
    Picture();
    ~Picture();
    HRESULT open(const std::wstring& path);
    void close();
    bool active() const { return image_ != nullptr; }
    UINT delay() const { return delays_.empty() ? 0 : delays_[index_]; }
    UINT width() const {return width_;}
    UINT height() const {return height_;}
    HRESULT copy(BYTE* dst, UINT pitch);
    void advance();
    bool draw(HDC dc, RECT bounds) const;
    std::wstring info() const;
};
}
