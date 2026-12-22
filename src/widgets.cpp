#include "widgets.h"
#include <objidl.h>
#include <gdiplus.h>
#include <mmdeviceapi.h>
#include <endpointvolume.h>
#ifndef __IAudioMeterInformation_INTERFACE_DEFINED__
struct IAudioMeterInformation : IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetPeakValue(float*)=0;
};
__CRT_UUID_DECL(IAudioMeterInformation,0xc02216f6,0x8c67,0x4b5b,0x9d,0x00,0xd0,0x08,0xe7,0x3e,0x00,0x64)
#endif
#include <wrl/client.h>
#include <algorithm>
namespace lunarion {
using Microsoft::WRL::ComPtr;
struct Widgets::State {
    ULONG_PTR token{};
    ComPtr<IAudioMeterInformation> meter;
    ULONGLONG retry{};
    WORD minute=61;
    float peak{};
    std::vector<BYTE> bytes;
    ~State() { if(token) Gdiplus::GdiplusShutdown(token); }
};
Widgets::Widgets(): state_(std::make_unique<State>()) {}
Widgets::~Widgets()=default;
const BYTE* Widgets::data() const {return state_->bytes.data();}
float Widgets::level() {
    auto& s=*state_;
    if (!s.meter && GetTickCount64()>=s.retry) {
        s.retry=GetTickCount64()+5000;
        ComPtr<IMMDeviceEnumerator> devices;
        ComPtr<IMMDevice> audio;
        if(SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&devices))) &&
           SUCCEEDED(devices->GetDefaultAudioEndpoint(eRender,eMultimedia,&audio)))
            audio->Activate(__uuidof(IAudioMeterInformation),CLSCTX_ALL,nullptr,reinterpret_cast<void**>(s.meter.GetAddressOf()));
    }
    float v=0;
    if(s.meter && FAILED(s.meter->GetPeakValue(&v))) s.meter.Reset();
    s.peak=std::max(s.peak*.88f,v);
    return s.peak;
}
bool Widgets::refresh(const Look& look,bool force) {
    auto& s=*state_;
    SYSTEMTIME time{};
    GetLocalTime(&time);
    if (!force && s.minute==time.wMinute) return false;
    if (!s.token) {
        Gdiplus::GdiplusStartupInput init;
        if(Gdiplus::GdiplusStartup(&s.token,&init,nullptr)!=Gdiplus::Ok) return false;
        s.bytes.resize(768*256*4);
    }
    s.minute=time.wMinute;
    Gdiplus::Bitmap sheet(768,256,768*4,PixelFormat32bppPARGB,s.bytes.data());
    Gdiplus::Graphics g(&sheet);
    g.Clear(Gdiplus::Color(0,0,0,0));
    g.SetTextRenderingHint(Gdiplus::TextRenderingHintAntiAliasGridFit);
    int rgb=look[Look::TextColor];
    Gdiplus::SolidBrush ink(Gdiplus::Color(0xff000000u|rgb)),shadow(Gdiplus::Color(155,0,0,0));
    Gdiplus::StringFormat format;
    format.SetAlignment(Gdiplus::StringAlignmentCenter);
    format.SetTrimming(Gdiplus::StringTrimmingEllipsisCharacter);
    format.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
    auto write=[&](const wchar_t* label,float y,float size) {
        Gdiplus::Font font(L"Segoe UI",size,Gdiplus::FontStyleRegular,Gdiplus::UnitPixel);
        g.DrawString(label,-1,&font,Gdiplus::RectF(2,y+2,764,125),&format,&shadow);
        g.DrawString(label,-1,&font,Gdiplus::RectF(0,y,764,125),&format,&ink);
    };
    float y=0;
    wchar_t text[64]{};
    if (look[Look::Clock]) {
        swprintf_s(text,L"%02u:%02u",unsigned(time.wHour),unsigned(time.wMinute));
        write(text,y,84); y+=111;
    }
    if (look[Look::Date]) {
        swprintf_s(text,L"%02u.%02u.%04u",unsigned(time.wDay),unsigned(time.wMonth),unsigned(time.wYear));
        write(text,y,36); y+=55;
    }
    if (!look.text.empty()) {
        std::wstring caption(look.text.begin(),look.text.end());
        write(caption.c_str(),y,std::min(40.f,1120.f/float(caption.size())));
    }
    return true;
}
}
