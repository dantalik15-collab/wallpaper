#include "picture.h"
#include <cstdio>
#include <objidl.h>
#include <gdiplus.h>

int main() {
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 1;
    lunarion::Picture p;
    const auto screen = GetDC(nullptr);
    const auto dc = CreateCompatibleDC(screen);
    const auto bitmap = CreateCompatibleBitmap(screen, 240, 180);
    const auto old = SelectObject(dc, bitmap);
    bool ok = SUCCEEDED(p.open(L"motion.gif")) && p.active() && p.delay() == 200;
    for (int i = 0; i < 8 && ok; ++i) {
        ok = p.draw(dc, {0,0,240,180});
        p.advance();
    }
    if (ok) {
        Gdiplus::Bitmap image(40, 30, PixelFormat32bppARGB);
        const CLSID png{0x557cf406,0x1a04,0x11d3,{0x9a,0x73,0x00,0x00,0xf8,0x1e,0xf3,0x2e}};
        ok = image.Save(L"still.png", &png, nullptr) == Gdiplus::Ok;
    }
    p.close();
    ok = ok && !p.active() && !p.delay() && SUCCEEDED(p.open(L"still.png")) &&
        p.active() && !p.delay() && p.draw(dc, {0,0,240,180});
    p.close();
    DeleteFileW(L"still.png");
    SelectObject(dc, old);
    DeleteObject(bitmap);
    DeleteDC(dc);
    ReleaseDC(nullptr, screen);
    CoUninitialize();
    std::puts(ok ? "GIF animation and WIC still OK" : "Picture test failed");
    return ok ? 0 : 1;
}
