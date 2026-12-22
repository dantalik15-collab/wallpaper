#include "scene.h"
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
struct Params {
    float phase, seconds, effect, alpha;
    float speed, density, sine, cosine;
    float x,y,margin,seed;
    float scaleX,scaleY,pad[2];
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
    UINT w{}, h{};
    bool warp{};
    HRESULT texture(const BYTE* data, UINT width, UINT height, bool mask, ID3D11ShaderResourceView** view) {
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = width; desc.Height = height;
        desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
        desc.Format = mask ? DXGI_FORMAT_R8_UNORM : format;
        desc.Usage = D3D11_USAGE_IMMUTABLE;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA initial{data,width*(mask ? 1u : bgraPitch),0};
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

HRESULT Scene::open(HWND window, const std::wstring& file) try {
    std::ifstream stream(std::filesystem::path(file),std::ios::binary|std::ios::ate);
    const std::streamoff len = stream.tellg();
    if (len < 32 || len > 36*1024*1024) return E_INVALIDARG;
    std::vector<BYTE> bytes(static_cast<size_t>(len));
    if (!stream.seekg(0).read(reinterpret_cast<char*>(bytes.data()),len)) return E_FAIL;
    Reader r{bytes};
    int w{}, h{};
    Bytes pixels;
    if (!readBackground(r,w,h,pixels)) return E_INVALIDARG;
    RECT rect{};
    if (!GetClientRect(window,&rect)) return E_FAIL;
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
bool Scene::animated() const {
    return data_.parallax || std::any_of(data_.layers.begin(),data_.layers.end(),
        [](const Layer& l){return l.enabled && (l.opacity || !l.keys.empty());});
}
std::wstring Scene::info() const {
    return L"Сцена Lunarion · "+std::to_wstring(data_.seconds)+L" с · "+std::to_wstring(fps())+
           L" кадр/с · "+(gpu_->warp ? L"WARP" : L"GPU");
}
HRESULT Scene::draw(double seconds, float x, float y, BYTE* pixels, UINT stride) {
    auto& g = *gpu_;
    if (!data_.seconds) return E_UNEXPECTED;
    Params p{};
    p.seconds = float(data_.seconds);
    p.phase = float(std::fmod(seconds,p.seconds)/p.seconds);
    p.margin = data_.parallax * .00045f;
    p.x = std::clamp(x,-1.f,1.f)*p.margin;
    p.y = std::clamp(y,-1.f,1.f)*p.margin;
    p.scaleX = std::min(1.f,float(g.w)*9/(float(g.h)*16));
    p.scaleY = std::min(1.f,float(g.h)*16/(float(g.w)*9));
    auto draw = [&] {
        g.ctx->UpdateSubresource(g.params.Get(),0,nullptr,&p,0,0);
        g.ctx->Draw(3,0);
    };
    g.ctx->OMSetRenderTargets(1,g.target.GetAddressOf(),nullptr);
    g.ctx->OMSetBlendState(nullptr,nullptr,~0u);
    draw();
    g.ctx->OMSetBlendState(g.blend.Get(),nullptr,~0u);
    for (size_t i=0; i<data_.layers.size(); ++i) {
        const auto& l = data_.layers[i];
        if (!l.enabled || (p.alpha = l.intensity(p.phase)) <= 0) continue;
        p.seed = float(i)*1.3721f;
        p.effect = float(l.effect);
        p.speed = .01f*l.speed;
        p.density = .01f*l.density;
        p.sine = std::sin(.01745329f*l.angle);
        p.cosine = std::cos(.01745329f*l.angle);
        g.ctx->PSSetShaderResources(1,1,g.masks[i].GetAddressOf());
        draw();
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
