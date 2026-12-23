#include "loopback.h"
#include <chrono>
#include <windows.h>
#include <mmreg.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <ks.h>
#include <ksmedia.h>
#include <wrl/client.h>

namespace lunarion {
using Microsoft::WRL::ComPtr;
namespace {
struct FreeTask {
    void operator()(void* p) const { CoTaskMemFree(p); }
};
using DeviceId=std::unique_ptr<wchar_t,FreeTask>;
DeviceId id(IMMDevice* device) {
    LPWSTR value{};
    if (FAILED(device->GetId(&value))) return {};
    return DeviceId(value);
}
bool decodeFormat(const WAVEFORMATEX& mix,AudioFormat& format) {
    if (mix.nSamplesPerSec<8000 || mix.nSamplesPerSec>384000 || mix.wBitsPerSample%8) return false;
    bool pcm=mix.wFormatTag==WAVE_FORMAT_PCM, floating=mix.wFormatTag==WAVE_FORMAT_IEEE_FLOAT;
    if (mix.wFormatTag==WAVE_FORMAT_EXTENSIBLE && mix.cbSize>=sizeof(WAVEFORMATEXTENSIBLE)-sizeof(WAVEFORMATEX)) {
        auto& ext=reinterpret_cast<const WAVEFORMATEXTENSIBLE&>(mix);
        pcm=ext.SubFormat==KSDATAFORMAT_SUBTYPE_PCM;
        floating=ext.SubFormat==KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
    }
    format={mix.nChannels,unsigned(mix.wBitsPerSample/8),floating};
    return (pcm || floating) && format.valid() && format.channels*format.bytes==mix.nBlockAlign;
}
}

struct Loopback::Stream {
    ComPtr<IMMDeviceEnumerator> devices;
    ComPtr<IAudioClient> client;
    ComPtr<IAudioCaptureClient> capture;
    DeviceId endpoint;
    AudioFormat format;
    std::unique_ptr<Spectrum> analyzer;
    ULONGLONG checked{},lastSignal{};
    std::chrono::steady_clock::time_point lastRead;
    bool silent=true;
    ~Stream() {
        if (capture) client->Stop();
    }
    bool start(ULONGLONG now) {
        ComPtr<IMMDevice> output;
        if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&devices))) ||
            FAILED(devices->GetDefaultAudioEndpoint(eRender,eMultimedia,&output))) return false;
        endpoint=id(output.Get());
        if (!endpoint || FAILED(output->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,
            reinterpret_cast<void**>(client.GetAddressOf())))) return false;
        WAVEFORMATEX* raw{};
        if (FAILED(client->GetMixFormat(&raw))) return false;
        std::unique_ptr<WAVEFORMATEX,FreeTask> mix(raw);
        if (!decodeFormat(*mix,format)) return false;
        // Poll the render endpoint once per displayed frame. The buffer is
        // capacity for slow frames, not a required amount of queued audio.
        if (FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK,
                1000000,0,mix.get(),nullptr)) ||
            FAILED(client->GetService(IID_PPV_ARGS(&capture))) || FAILED(client->Start())) return false;
        analyzer=std::make_unique<Spectrum>(mix->nSamplesPerSec);
        checked=now;
        lastRead=std::chrono::steady_clock::now();
        return true;
    }
    bool drain(ULONGLONG now) {
        if (now-checked>=2000) {
            checked=now;
            ComPtr<IMMDevice> active;
            if (FAILED(devices->GetDefaultAudioEndpoint(eRender,eMultimedia,&active))) return false;
            auto current=id(active.Get());
            if (!current || wcscmp(current.get(),endpoint.get())!=0) return false;
        }
        // Bound work even if an endpoint continuously supplies packets.
        for (int i=0;i<64;++i) {
            UINT32 frames{};
            BYTE* data{};
            DWORD flags{};
            auto hr=capture->GetBuffer(&data,&frames,&flags,nullptr,nullptr);
            if (hr==AUDCLNT_S_BUFFER_EMPTY) break;
            if (FAILED(hr)) return false;
            if (flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY) analyzer->resetFilters();
            if (data && !(flags&AUDCLNT_BUFFERFLAGS_SILENT)) {
                format.consume(*analyzer,data,frames);
                silent=false;
                lastSignal=now;
            } else if (!silent) {
                // A silent packet can follow an attack in the same draw.
                silent=true;
                analyzer->resetFilters(false);
            }
            if (FAILED(capture->ReleaseBuffer(frames))) return false;
        }
        if (!silent && now-lastSignal>70) {
            silent=true;
            analyzer->resetFilters();
        }
        return true;
    }
};
Loopback::Loopback()=default;
Loopback::~Loopback()=default;

Spectrum::Bars Loopback::read(const SpectrumOptions& options) {
    const auto now=GetTickCount64();
    if (!stream_ && now>=retry_) {
        stream_=std::make_unique<Stream>();
        if (!stream_->start(now)) {
            stream_.reset();
            retry_=now+2000;
        }
    }
    if (!stream_) return {};
    if (!stream_->drain(now)) {
        stream_.reset();
        retry_=now+100;
        return {};
    }
    const auto time=std::chrono::steady_clock::now();
    const float elapsed=std::chrono::duration<float>(time-stream_->lastRead).count();
    stream_->lastRead=time;
    return stream_->analyzer->frame(elapsed,options);
}
}
