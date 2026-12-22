#include "feed.h"
#include <mfapi.h>
#include <algorithm>
#include <cmath>
#include <cstdio>
namespace lunarion {
using Microsoft::WRL::ComPtr;
constexpr DWORD streamId=static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM);
#define TRY(call) do { HRESULT result_ = (call); if (FAILED(result_)) { std::fprintf(stderr,"Feed %s: 0x%08lX\n",#call,static_cast<unsigned long>(result_)); return result_; } } while(false)
Feed::~Feed() {
    sample_.Reset(); reader_.Reset();
    if (mf_) MFShutdown();
}
HRESULT Feed::open(const wchar_t* path) {
    if (isPicture(path)) {
        TRY(picture_.open(path));
        width=picture_.width(); height=picture_.height();
        fps=picture_.delay() ? 60 : 30;
        return S_OK;
    }
    TRY(MFStartup(MF_VERSION));
    mf_=true;
    ComPtr<IMFAttributes> attrs;
    TRY(MFCreateAttributes(&attrs,2));
    TRY(attrs->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING,TRUE));

    wchar_t resolved[32768]{};
    const auto len=GetFullPathNameW(path,32768,resolved,nullptr);
    if (!len || len>=32768) return E_INVALIDARG;
    TRY(MFCreateSourceReaderFromURL(resolved,attrs.Get(),&reader_));
    TRY(reader_->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_ALL_STREAMS),FALSE));
    TRY(reader_->SetStreamSelection(streamId,TRUE));
    ComPtr<IMFMediaType> output,type,native;
    TRY(reader_->GetNativeMediaType(streamId,0,&native));
    TRY(MFCreateMediaType(&output));
    TRY(output->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));
    TRY(output->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_RGB32));
    TRY(reader_->SetCurrentMediaType(streamId,nullptr,output.Get()));
    TRY(reader_->GetCurrentMediaType(streamId,&type));
    TRY(MFGetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,&width,&height));
    if (!width || !height || width>8192 || height>8192) return E_INVALIDARG;
    rows_=height;
    UINT n{},d{};
    if (SUCCEEDED(MFGetAttributeRatio(type.Get(),MF_MT_FRAME_RATE,&n,&d)) && n && d) {
        interval_=std::clamp(double(d)/n,1./120,1.);
        fps=std::clamp(int(std::round(1/interval_)),24,60);
    }
    stride_=static_cast<LONG>(MFGetAttributeUINT32(type.Get(),MF_MT_DEFAULT_STRIDE,
        static_cast<UINT32>(-static_cast<LONG>(width*4))));
    return S_OK;
}
HRESULT Feed::readFrame() {
    sample_.Reset();
    for (int i=0;i<16;++i) {
        DWORD flags{};
        LONGLONG time{};
        DWORD actual{};
        TRY(reader_->ReadSample(streamId,0,&actual,&flags,&time,&sample_));
        if (flags & MF_SOURCE_READERF_ERROR) return E_FAIL;
        if (flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) {
            // Windows can renegotiate stride on the first decoded sample.
            ComPtr<IMFMediaType> current;
            TRY(reader_->GetCurrentMediaType(streamId,&current));
            GUID subtype{};
            UINT w{},h{};
            TRY(current->GetGUID(MF_MT_SUBTYPE,&subtype));
            TRY(MFGetAttributeSize(current.Get(),MF_MT_FRAME_SIZE,&w,&h));
            // H.264 often returns a macroblock-aligned buffer (e.g. 1088
            // lines for 1080 visible). Preserve the original visible rectangle.
            if (subtype!=MFVideoFormat_RGB32 || w<width || h<height || w-width>31 || h-height>31) {
                std::fprintf(stderr,"Feed changed from %ux%u to %ux%u, format %lu\n",width,height,w,h,subtype.Data1);
                return E_INVALIDARG;
            }
            rows_=h;
            stride_=static_cast<LONG>(MFGetAttributeUINT32(current.Get(),MF_MT_DEFAULT_STRIDE,
                static_cast<UINT>(-static_cast<LONG>(w*4))));
        }
        if (sample_) {
            if (initial_) origin_=time;
            next_=std::max(next_,start_+(double(time)-double(origin_))*1e-7);
            return S_OK;
        }
        if (flags & MF_SOURCE_READERF_ENDOFSTREAM) {
            PROPVARIANT pos{};
            pos.vt=VT_I8;
            TRY(reader_->SetCurrentPosition(GUID_NULL,pos));
            start_=next_+interval_;
            initial_=true;
        }
    }
    return E_FAIL;
}
HRESULT Feed::upload(ID3D11DeviceContext* ctx,ID3D11Texture2D* texture) {
    ComPtr<IMFMediaBuffer> buffer;
    TRY(sample_->ConvertToContiguousBuffer(&buffer));
    ComPtr<IMF2DBuffer> surface;
    BYTE* src{};
    LONG stride=stride_;
    if (SUCCEEDED(buffer.As(&surface))) {
        TRY(surface->Lock2D(&src,&stride));
    } else {
        DWORD length{};
        TRY(buffer->Lock(&src,nullptr,&length));
        auto pitch=std::abs(static_cast<long long>(stride));
        if (pitch*rows_>length) { buffer->Unlock(); return E_FAIL; }
        if (stride<0) src+=pitch*(rows_-1);
    }
    D3D11_MAPPED_SUBRESOURCE map{};
    HRESULT hr=std::abs(static_cast<long long>(stride))<width*4 ? E_FAIL :
        ctx->Map(texture,0,D3D11_MAP_WRITE_DISCARD,0,&map);
    if (SUCCEEDED(hr)) {
        for (UINT y=0;y<height;++y)
            std::memcpy(static_cast<BYTE*>(map.pData)+map.RowPitch*y,src+ptrdiff_t(y)*stride,width*4);
        ctx->Unmap(texture,0);
    }
    if (surface) surface->Unlock2D(); else buffer->Unlock();
    return hr;
}
HRESULT Feed::advance(ID3D11DeviceContext* ctx,ID3D11Texture2D* texture,double seconds,bool& changed) {
    changed=false;
    if (picture_.active()) {
        if (!initial_ && (!picture_.delay() || seconds<next_)) return S_OK;
        if (!initial_) picture_.advance();
        next_=std::max(next_,seconds-.02)+picture_.delay()*.001;
        initial_=false;
        D3D11_MAPPED_SUBRESOURCE map{};
        TRY(ctx->Map(texture,0,D3D11_MAP_WRITE_DISCARD,0,&map));
        auto hr=picture_.copy(static_cast<BYTE*>(map.pData),map.RowPitch);
        ctx->Unmap(texture,0);
        changed=true;
        return hr;
    }
    if (!sample_) TRY(readFrame());
    // Keep only one future sample. Bound catch-up after pausing the message loop.
    if (seconds-next_>1) { start_+=seconds-next_; next_=seconds; }
    for (int i=0;i<5 && seconds+.003>=next_;++i) {
        TRY(upload(ctx,texture));
        changed=true; initial_=false;
        TRY(readFrame());
    }
    return S_OK;
}
}
