#include "scene.h"
#include "feed.h"
#include "widgets.h"
#include "loopback.h"
#include "scene_shader.h"
#include <d3d11.h>
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <fstream>
#include <filesystem>
#include <iterator>

namespace lunarion {
using Microsoft::WRL::ComPtr;
#define TRY(call) do { HRESULT result_ = (call); if (FAILED(result_)) return result_; } while(false)
namespace {
struct Vec {
    float x,y,z,w;
};
Vec rgb(int c) {
    return {((c>>16)&255)/255.f,((c>>8)&255)/255.f,(c&255)/255.f,c<0 ? 0.f : 1.f};
}
struct Params {
    float phase, seconds, effect, alpha;
    float speed, density, sine, cosine;
    float x,y,margin,seed;
    float scaleX,scaleY,panX,panY;
    Vec tint,tone,shift,mouse,widget;
    Vec top,base,horizon,peaks,nearGrid,farGrid,climate,media;
    float spectrum[28]; // 7 HLSL float4 registers, 26 active bands
};
HRESULT compile(const char* entry, const char* profile, ID3DBlob** code) {
    ComPtr<ID3DBlob> errors;
    HRESULT hr = D3DCompile(sceneShader,sizeof(sceneShader)-1,nullptr,nullptr,nullptr,
                            entry,profile,D3DCOMPILE_OPTIMIZATION_LEVEL3,0,code,&errors);
    if (FAILED(hr) && errors) {
        const auto message = static_cast<char*>(errors->GetBufferPointer());
        OutputDebugStringA(message);
        fprintf(stderr,"%s\n",message);
    }
    return hr;
}
constexpr UINT bgraPitch = 4;
constexpr auto format = DXGI_FORMAT_B8G8R8A8_UNORM;
}
struct Scene::Gpu {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<IDXGISwapChain> swap;
    ComPtr<ID3D11Texture2D> color, staging;
    ComPtr<ID3D11RenderTargetView> target;
    ComPtr<ID3D11ShaderResourceView> photo, masks[8];
    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> ps;
    ComPtr<ID3D11Buffer> params;
    ComPtr<ID3D11SamplerState> sampler;
    ComPtr<ID3D11BlendState> blend;
    std::unique_ptr<Feed> feed;
    std::unique_ptr<Widgets> widgets;
    std::unique_ptr<Loopback> audio;
    ComPtr<ID3D11Texture2D> video;
    ComPtr<ID3D11ShaderResourceView> composite,mask,caption,badge;
    ComPtr<ID3D11RenderTargetView> pass;
    UINT w{}, h{};
    bool warp{};
    HRESULT texture(const BYTE* data, UINT width, UINT height, bool mono, ID3D11ShaderResourceView** view) {
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = width; desc.Height = height;
        desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
        desc.Format = mono ? DXGI_FORMAT_R8_UNORM : format;
        desc.Usage = D3D11_USAGE_IMMUTABLE;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA initial{data,width*(mono ? 1u : bgraPitch),0};
        ComPtr<ID3D11Texture2D> texture;
        TRY(device->CreateTexture2D(&desc,&initial,&texture));
        return device->CreateShaderResourceView(texture.Get(),nullptr,view);
    }
};
Scene::Scene() = default;
Scene::~Scene() = default;
bool isScene(const std::wstring& file) {
    auto dot = file.rfind(L'.');
    return dot != std::wstring::npos && !_wcsicmp(file.c_str()+dot,L".lunar");
}

HRESULT Scene::open(HWND window, const std::wstring& file,UINT size) try {
    std::ifstream stream(std::filesystem::path(file),std::ios::binary|std::ios::ate);
    const std::streamoff len = stream.tellg();
    if (len < 32 || len > 36*1024*1024) return E_INVALIDARG;
    std::vector<BYTE> bytes(static_cast<size_t>(len));
    if (!stream.seekg(0).read(reinterpret_cast<char*>(bytes.data()),len)) return E_FAIL;
    Reader r{bytes};
    int w{}, h{};
    Bytes pixels;
    if (!readBackground(r,w,h,pixels)) return E_INVALIDARG;
    RECT rect{0,0,LONG(size),LONG(size*9/16)};
    if (window && !GetClientRect(window,&rect)) return E_FAIL;
    TRY(init(window,w,h,pixels,rect.right,rect.bottom));
    return update(r.rest);
} catch (...) { return E_FAIL; }

HRESULT Scene::init(HWND window, int width, int height, Bytes pixels, UINT outW, UINT outH) {
    if (!outW || !outH || width<16 || width>3840 || height<9 || height>2160 ||
        pixels.size()!=size_t(width)*height*4) return E_INVALIDARG;
    gpu_ = std::make_unique<Gpu>();
    auto& g = *gpu_;
    g.w = outW; g.h = outH;
    DXGI_SWAP_CHAIN_DESC swap{};
    swap.BufferDesc.Width = outW; swap.BufferDesc.Height = outH;
    swap.BufferDesc.Format = format; swap.SampleDesc.Count = 1;
    swap.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    swap.OutputWindow = window; swap.Windowed = TRUE; swap.BufferCount = 1;
    auto create = [&](D3D_DRIVER_TYPE driver) {
        return D3D11CreateDeviceAndSwapChain(nullptr,driver,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,window ? &swap : nullptr,window ? g.swap.ReleaseAndGetAddressOf() : nullptr,
            g.device.ReleaseAndGetAddressOf(),nullptr,g.ctx.ReleaseAndGetAddressOf());
    };
    if (FAILED(create(D3D_DRIVER_TYPE_HARDWARE))) {
        g.warp = true;
        TRY(create(D3D_DRIVER_TYPE_WARP));
    }
    if (window) {
        TRY(g.swap->GetBuffer(0,IID_PPV_ARGS(&g.color)));
    } else {
        // Only WPF previews need readback. The desktop presents directly via DXGI.
        D3D11_TEXTURE2D_DESC d{};
        d.Width = outW; d.Height = outH;
        d.MipLevels = d.ArraySize = d.SampleDesc.Count = 1;
        d.Format = format; d.BindFlags = D3D11_BIND_RENDER_TARGET;
        TRY(g.device->CreateTexture2D(&d,nullptr,&g.color));
        d.Usage = D3D11_USAGE_STAGING;
        d.CPUAccessFlags = D3D11_CPU_ACCESS_READ; d.BindFlags = 0;
        TRY(g.device->CreateTexture2D(&d,nullptr,&g.staging));
    }
    TRY(g.device->CreateRenderTargetView(g.color.Get(),nullptr,&g.target));
    TRY(g.texture(pixels.data(),width,height,false,&g.photo));
    ComPtr<ID3DBlob> code;
    TRY(compile("VS","vs_4_0",&code));
    TRY(g.device->CreateVertexShader(code->GetBufferPointer(),code->GetBufferSize(),nullptr,&g.vs));
    TRY(compile("PS","ps_4_0",code.ReleaseAndGetAddressOf()));
    TRY(g.device->CreatePixelShader(code->GetBufferPointer(),code->GetBufferSize(),nullptr,&g.ps));
    D3D11_BUFFER_DESC bd{};
    bd.ByteWidth = sizeof(Params); bd.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
    TRY(g.device->CreateBuffer(&bd,nullptr,&g.params));
    D3D11_SAMPLER_DESC sd{};
    sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.Filter = D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
    sd.ComparisonFunc = D3D11_COMPARISON_NEVER; sd.MaxAnisotropy = 1;
    TRY(g.device->CreateSamplerState(&sd,&g.sampler));
    D3D11_BLEND_DESC bdsc{};
    auto& rt = bdsc.RenderTarget[0];
    rt.BlendEnable = TRUE;
    rt.RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
    rt.SrcBlend = D3D11_BLEND_SRC_ALPHA; rt.DestBlend = D3D11_BLEND_INV_SRC_ALPHA;
    rt.BlendOp = rt.BlendOpAlpha = D3D11_BLEND_OP_ADD;
    rt.SrcBlendAlpha = D3D11_BLEND_ONE; rt.DestBlendAlpha = D3D11_BLEND_INV_SRC_ALPHA;
    TRY(g.device->CreateBlendState(&bdsc,&g.blend));
    D3D11_VIEWPORT viewport{0,0,float(outW),float(outH),0,1};
    g.ctx->RSSetViewports(1,&viewport);
    g.ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    g.ctx->VSSetShader(g.vs.Get(),nullptr,0);
    g.ctx->PSSetShader(g.ps.Get(),nullptr,0);
    g.ctx->PSSetConstantBuffers(0,1,g.params.GetAddressOf());
    g.ctx->PSSetSamplers(0,1,g.sampler.GetAddressOf());
    g.ctx->PSSetShaderResources(0,1,g.photo.GetAddressOf());
    return S_OK;
}
HRESULT Scene::update(Bytes config) {
    Bytes masks;
    SceneData next;
    if (!next.parse(config,masks)) return E_INVALIDARG;
    auto& g = *gpu_;
    ComPtr<ID3D11ShaderResourceView> views[8];
    for (size_t i=0; i<next.layers.size(); ++i)
        TRY(g.texture(masks.data()+512*288*i,512,288,true,&views[i]));
    std::swap(g.masks,views);
    data_ = std::move(next);
    return S_OK;
}
HRESULT Scene::openSource(HWND window,const std::wstring& path,UINT size) try {
    if (isScene(path)) return open(window,path,size);
    auto input=std::make_unique<Feed>();
    TRY(input->open(path.c_str()));
    RECT rect{0,0,LONG(size),LONG(size*9/16)};
    if (window && !GetClientRect(window,&rect)) return E_FAIL;
    unsigned char placeholder[16*9*4]{};
    TRY(init(window,16,9,placeholder,rect.right,rect.bottom));
    auto& g=*gpu_;
    data_.seconds=30; data_.fps=input->fps; data_.parallax=0;
    D3D11_TEXTURE2D_DESC d{};
    d.Width=input->width; d.Height=input->height;
    d.MipLevels=d.ArraySize=d.SampleDesc.Count=1;
    d.Format=format; d.Usage=D3D11_USAGE_DYNAMIC;
    d.BindFlags=D3D11_BIND_SHADER_RESOURCE; d.CPUAccessFlags=D3D11_CPU_ACCESS_WRITE;
    TRY(g.device->CreateTexture2D(&d,nullptr,&g.video));
    TRY(g.device->CreateShaderResourceView(g.video.Get(),nullptr,g.photo.ReleaseAndGetAddressOf()));
    g.ctx->PSSetShaderResources(0,1,g.photo.GetAddressOf());
    g.feed=std::move(input);
    return S_OK;
} catch (...) {return E_FAIL;}

HRESULT Scene::configure(const Look& v) try {
    auto& g=*gpu_;
    bool labels=v[Look::Clock] || v[Look::Date] || !v.text.empty();
    bool pass=labels || v[Look::Meter] || v[Look::Cursor] || !v.badge.empty() ||
        v[Look::Filter] || v[Look::Brightness] || v[Look::Contrast]!=100 ||
        v[Look::Saturation]!=100 || v[Look::Warmth] || v[Look::Hue] || v[Look::Blur];
    if (pass && !g.pass) {
        D3D11_TEXTURE2D_DESC d{};
        d.Width=g.w; d.Height=g.h;
        d.MipLevels=d.ArraySize=d.SampleDesc.Count=1;
        d.Format=format;
        d.BindFlags=D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE;
        ComPtr<ID3D11Texture2D> target;
        TRY(g.device->CreateTexture2D(&d,nullptr,&target));
        TRY(g.device->CreateShaderResourceView(target.Get(),nullptr,g.composite.ReleaseAndGetAddressOf()));
        TRY(g.device->CreateRenderTargetView(target.Get(),nullptr,&g.pass));
    }
    if (!pass) {g.pass.Reset(); g.composite.Reset();}
    if (v.mask.empty()) g.mask.Reset();
    else if (v.mask!=look_.mask) TRY(g.texture(v.mask.data(),512,288,true,g.mask.ReleaseAndGetAddressOf()));
    if (v.badge.empty()) g.badge.Reset();
    else if (v.badge!=look_.badge || v.width!=look_.width)
        TRY(g.texture(v.badge.data(),v.width,v.height,false,g.badge.ReleaseAndGetAddressOf()));
    if (!v[Look::Meter]) g.audio.reset();
    if (labels && !g.widgets) g.widgets=std::make_unique<Widgets>();
    if (!labels) g.widgets.reset();
    if (!labels) g.caption.Reset();
    if (labels && (!g.caption || v.text!=look_.text || v[Look::Clock]!=look_[Look::Clock] ||
        v[Look::Date]!=look_[Look::Date] || v[Look::TextColor]!=look_[Look::TextColor])) {
        if (!g.widgets->refresh(v,true)) return E_FAIL;
        TRY(g.texture(g.widgets->data(),768,256,false,g.caption.ReleaseAndGetAddressOf()));
    }
    look_=v;
    changed_=true;
    return S_OK;
} catch (...) {return E_FAIL;}
void Scene::listen(bool enabled) {
    listening_=enabled;
    if (!enabled && gpu_) gpu_->audio.reset();
}
bool Scene::timeVarying() const {
    if ((gpu_->feed && gpu_->feed->moving()) || data_.neon || look_[Look::Meter] ||
        look_[Look::Rain] || look_[Look::Snow] || look_[Look::Fog]) return true;
    for (size_t i=0;i<data_.layers.size();++i) {
        auto& l=data_.layers[i]; auto& o=look_.layers[i];
        if (((l.exposed&1) && o.visible!=-1 ? o.visible : l.enabled) &&
            (!(l.exposed&2) || o.strength) && (l.opacity || !l.keys.empty())) return true;
    }
    return false;
}
std::wstring Scene::info() const {
    std::wstring kind=gpu_->feed ? L"Медиа с эффектами" : L"Сцена Lunarion";
    return kind+L" · "+std::to_wstring(fps())+L" кадр/с · "+(gpu_->warp ? L"WARP" : L"GPU");
}
HRESULT Scene::draw(double seconds, float x, float y, BYTE* pixels, UINT stride,const Spectrum::Bars* externalAudio) {
    auto& g = *gpu_;
    if (!data_.seconds) return E_UNEXPECTED;
    const auto& v=look_;
    if (seconds<previous_) scaled_=seconds;
    else scaled_+=(seconds-previous_)*v[Look::Rate]*.01;
    previous_=seconds;
    if (g.feed) {
        bool fresh=false;
        TRY(g.feed->advance(g.ctx.Get(),g.video.Get(),scaled_,fresh));
        if (!fresh && !changed_ && g.swap && g.feed->moving() && !v[Look::Cursor] &&
            !v[Look::Meter] && !v[Look::Rain] && !v[Look::Snow] && !v[Look::Fog] &&
            !v[Look::Clock] && !v[Look::Date]) return S_FALSE;
    }
    changed_=false;
    Params p{};
    p.seconds = float(data_.seconds);
    p.phase = float(std::fmod(scaled_,p.seconds)/p.seconds);
    p.margin = ((data_.global&1)&&v[Look::Depth]>=0 ? v[Look::Depth] : data_.parallax) * .00045f;
    p.x = std::clamp(x,-1.f,1.f)*p.margin;
    p.y = std::clamp(y,-1.f,1.f)*p.margin;
    float zoom=100.f/v[Look::Zoom];
    p.scaleX = zoom*std::min(1.f,float(g.w)*9/(float(g.h)*16));
    p.scaleY = zoom*std::min(1.f,float(g.h)*16/(float(g.w)*9));
    p.panX=(1-p.scaleX)*v[Look::PanX]*.005f;
    p.panY=(1-p.scaleY)*v[Look::PanY]*.005f;
    p.tone={v[Look::Brightness]*.01f,v[Look::Contrast]*.01f,v[Look::Saturation]*.01f,v[Look::Blur]*.01f};
    float hue=v[Look::Hue]*.01745329f;
    p.shift={v[Look::Warmth]*.01f,std::sin(hue),std::cos(hue),float(v[Look::Filter])};
    p.mouse={.5f+x*.5f,.5f+y*.5f,float(v[Look::Cursor]),float(v[Look::Meter])};
    if (v[Look::Meter] && (externalAudio || listening_)) {
        // A supplied spectrum can also drive an offline render without a device.
        if (!externalAudio && !g.audio) g.audio=std::make_unique<Loopback>();
        const auto bars=externalAudio ? *externalAudio : g.audio->read(v.audio);
        std::copy(bars.begin(),bars.end(),p.spectrum);
    }
    if (g.caption && (v[Look::Clock] || v[Look::Date]) && g.widgets->refresh(v,false))
        TRY(g.texture(g.widgets->data(),768,256,false,g.caption.ReleaseAndGetAddressOf()));
    constexpr float positions[]={.225f,.42f,.64f,.83f};
    p.widget={g.caption ? v[Look::Size]*.0044f : 0.f,positions[v[Look::Position]],
        g.badge ? float(v.height)/v.width : 0.f,g.mask ? 1.f : 0.f};
    p.top=rgb(v[Look::SunTop]); p.base=rgb(v[Look::SunBottom]); p.horizon=rgb(v[Look::Horizon]);
    p.peaks=rgb(v[Look::Peaks]); p.nearGrid=rgb(v[Look::GridNear]); p.farGrid=rgb(v[Look::GridFar]);
    p.climate={v[Look::Mountain]*.01f,v[Look::Glow]*.01f,float(v[Look::Stars]),float(v[Look::Bands])};
    float aspect=g.feed ? float(g.feed->width)/g.feed->height : 16.f/9;
    p.media={std::min(1.f,(16.f/9)/aspect),std::min(1.f,aspect*9/16),float(data_.neon),.21f*std::min(1.f,p.widget.z)};
    auto draw = [&] {
        g.ctx->UpdateSubresource(g.params.Get(),0,nullptr,&p,0,0);
        g.ctx->Draw(3,0);
    };
    g.ctx->OMSetRenderTargets(1,g.pass ? g.pass.GetAddressOf() : g.target.GetAddressOf(),nullptr);
    g.ctx->PSSetShaderResources(3,1,g.mask.GetAddressOf());
    g.ctx->OMSetBlendState(nullptr,nullptr,~0u);
    draw();
    g.ctx->OMSetBlendState(g.blend.Get(),nullptr,~0u);
    for (size_t i=0; i<data_.layers.size(); ++i) {
        const auto& l = data_.layers[i];
        const auto& o=look_.layers[i];
        int flags=l.exposed;
        if (!((flags&1)&&o.visible!=-1 ? o.visible : l.enabled)) continue;
        p.alpha=std::min(1.f,l.intensity(p.phase)*((flags&2) ? o.strength*.01f : 1.f));
        if (p.alpha<=0) continue;
        p.seed = float(i)*1.3721f;
        p.effect = float(l.effect);
        p.speed = .01f*((flags&4)&&o.speed>0 ? o.speed : l.speed);
        p.density = .01f*((flags&8)&&o.density>0 ? o.density : l.density);
        auto angle=(flags&16)&&o.angle<=90 ? o.angle : l.angle;
        p.sine = std::sin(.01745329f*angle);
        p.cosine = std::cos(.01745329f*angle);
        p.tint=rgb((flags&32) ? o.color : -1);
        g.ctx->PSSetShaderResources(1,1,g.masks[i].GetAddressOf());
        draw();
    }
    for (int i=0;i<3;++i) {
        int strength=v.value[Look::Rain+i];
        if (!strength) continue;
        p.alpha=strength*.01f; p.seed=100.f+i; p.effect=float(i+1);
        p.speed=1; p.density=.72f; p.sine=0; p.cosine=1; p.tint={};
        draw();
    }
    if (g.pass) {
        g.ctx->OMSetRenderTargets(1,g.target.GetAddressOf(),nullptr);
        g.ctx->OMSetBlendState(nullptr,nullptr,~0u);
        g.ctx->PSSetShaderResources(2,1,g.composite.GetAddressOf());
        g.ctx->PSSetShaderResources(4,1,g.caption.GetAddressOf());
        g.ctx->PSSetShaderResources(5,1,g.badge.GetAddressOf());
        p.effect=9;
        draw();
        ID3D11ShaderResourceView* empty[4]{};
        g.ctx->PSSetShaderResources(2,4,empty);
    }
    if (g.swap) return g.swap->Present(0,0);
    if (!pixels || stride < g.w*4) return E_INVALIDARG;
    g.ctx->CopyResource(g.staging.Get(),g.color.Get());
    D3D11_MAPPED_SUBRESOURCE map{};
    TRY(g.ctx->Map(g.staging.Get(),0,D3D11_MAP_READ,0,&map));
    for (UINT row=0; row<g.h; ++row)
        std::memcpy(pixels+row*stride,static_cast<const BYTE*>(map.pData)+row*map.RowPitch,g.w*4);
    g.ctx->Unmap(g.staging.Get(),0);
    return S_OK;
}
}
