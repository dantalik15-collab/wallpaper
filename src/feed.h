#pragma once
#include "picture.h"
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <d3d11.h>
namespace lunarion {
// Used only when a photo, GIF or movie needs an extra compositing pass.
class Feed {
    using Reader = Microsoft::WRL::ComPtr<IMFSourceReader>;
    Reader reader_;
    Microsoft::WRL::ComPtr<IMFSample> sample_;
    Picture picture_;
    bool mf_{},initial_=true;
    LONG stride_{};
    UINT rows_{};
    double start_{},next_{},interval_=1./30;
    LONGLONG origin_{};
    HRESULT readFrame();
    HRESULT upload(ID3D11DeviceContext* ctx,ID3D11Texture2D* texture);
public:
    UINT width{},height{};
    int fps=30;
    ~Feed();
    bool moving() const { return reader_ || picture_.delay(); }
    HRESULT open(const wchar_t* path);
    HRESULT advance(ID3D11DeviceContext* ctx,ID3D11Texture2D* texture,double seconds,bool& changed);
};
}
