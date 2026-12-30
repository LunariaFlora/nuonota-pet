// Nuonota's offscreen renderer. The WPF host owns timing, input and the transparent window.
// Color and radiance stay separate until the last pass so light can cross a silhouette
// without reducing the opacity of the character. All entry points run on the UI thread.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <wrl/client.h>
#include <array>
#include <cstring>
#include <memory>
#include <cstdio>
#include "ModelVS.h"
#include "ModelPS.h"
#include "QuadVS.h"
#include "ResolvePS.h"

using Microsoft::WRL::ComPtr;
namespace {
constexpr UINT maxVerts=12288, maxIndices=53248;
struct Vertex { float xyz[3], normal[3], uv[2], aux[4]; };
struct Scene { float width, height, worldWidth, centreZ, time, glow, detail, spare; };
static_assert(sizeof(Vertex)==48 && sizeof(Scene)==32);

struct Failure { HRESULT result; const char* command; };
#define CHECK(x) do { const HRESULT code_=(x); if(FAILED(code_))throw Failure{code_,#x}; } while(false)

struct Color {
    ComPtr<ID3D11Texture2D> tex;
    ComPtr<ID3D11RenderTargetView> rtv;
    ComPtr<ID3D11ShaderResourceView> srv;
};
struct Frame {
    UINT w=0,h=0;
    Color scene, emission, out;
    ComPtr<ID3D11Texture2D> z, readback;
    ComPtr<ID3D11DepthStencilView> dsv;
    ComPtr<ID3D11ShaderResourceView> zsrv;
};
class Renderer {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<ID3D11VertexShader> modelVS,quadVS;
    ComPtr<ID3D11PixelShader> modelPS,resolvePS;
    ComPtr<ID3D11InputLayout> layout;
    ComPtr<ID3D11Buffer> vertices,indices,constant;
    ComPtr<ID3D11DepthStencilState> solid,translucent;
    ComPtr<ID3D11BlendState> over;
    ComPtr<ID3D11RasterizerState> raster;
    ComPtr<ID3D11SamplerState> clamp,wrap;
    std::array<ComPtr<ID3D11ShaderResourceView>,4> maps;
    Frame frame;

    void buffer(ComPtr<ID3D11Buffer>& b,UINT bytes,UINT binding) {
        D3D11_BUFFER_DESC d{};
        d.ByteWidth=bytes; d.Usage=D3D11_USAGE_DYNAMIC; d.BindFlags=binding;
        d.CPUAccessFlags=D3D11_CPU_ACCESS_WRITE;
        CHECK(device->CreateBuffer(&d,nullptr,&b));
    }
    void put(ID3D11Buffer* b,const void* p,size_t size) {
        D3D11_MAPPED_SUBRESOURCE m{};
        CHECK(ctx->Map(b,0,D3D11_MAP_WRITE_DISCARD,0,&m));
        std::memcpy(m.pData,p,size);
        ctx->Unmap(b,0);
    }
    void color(Color& c,UINT w,UINT h,DXGI_FORMAT format,bool mips,bool sample) {
        D3D11_TEXTURE2D_DESC d{};
        d.Width=w; d.Height=h; d.Format=format;
        d.MipLevels=mips?0:1; d.ArraySize=1; d.SampleDesc.Count=1;
        d.BindFlags=D3D11_BIND_RENDER_TARGET|(sample?D3D11_BIND_SHADER_RESOURCE:0u);
        d.MiscFlags=mips?D3D11_RESOURCE_MISC_GENERATE_MIPS:0u;
        CHECK(device->CreateTexture2D(&d,nullptr,&c.tex));
        CHECK(device->CreateRenderTargetView(c.tex.Get(),nullptr,&c.rtv));
        if(sample)CHECK(device->CreateShaderResourceView(c.tex.Get(),nullptr,&c.srv));
    }
    void resize(UINT w,UINT h) {
        if(w==frame.w && h==frame.h)return;
        Frame f; f.w=w; f.h=h;
        color(f.scene,2*w,2*h,DXGI_FORMAT_R8G8B8A8_UNORM,false,true);
        color(f.emission,2*w,2*h,DXGI_FORMAT_R16G16B16A16_FLOAT,true,true);
        color(f.out,w,h,DXGI_FORMAT_B8G8R8A8_UNORM,false,false);
        D3D11_TEXTURE2D_DESC d{};
        d.Width=2*w;d.Height=2*h;d.ArraySize=1;d.MipLevels=1;
        d.Format=DXGI_FORMAT_R32_TYPELESS;d.SampleDesc.Count=1;
        d.BindFlags=D3D11_BIND_DEPTH_STENCIL|D3D11_BIND_SHADER_RESOURCE;
        CHECK(device->CreateTexture2D(&d,nullptr,&f.z));
        D3D11_DEPTH_STENCIL_VIEW_DESC depth{};
        depth.Format=DXGI_FORMAT_D32_FLOAT;depth.ViewDimension=D3D11_DSV_DIMENSION_TEXTURE2D;
        CHECK(device->CreateDepthStencilView(f.z.Get(),&depth,&f.dsv));
        D3D11_SHADER_RESOURCE_VIEW_DESC sd{};
        sd.ViewDimension=D3D11_SRV_DIMENSION_TEXTURE2D;sd.Format=DXGI_FORMAT_R32_FLOAT;
        sd.Texture2D.MipLevels=1;
        CHECK(device->CreateShaderResourceView(f.z.Get(),&sd,&f.zsrv));
        f.out.tex->GetDesc(&d);
        d.BindFlags=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;d.Usage=D3D11_USAGE_STAGING;
        CHECK(device->CreateTexture2D(&d,nullptr,&f.readback));
        frame=std::move(f);
    }
    void viewport(float w,float h) {
        const D3D11_VIEWPORT vp={0,0,w,h,0,1};
        ctx->RSSetViewports(1,&vp);
    }
public:
    void init(wchar_t* label, int count) {
        D3D_FEATURE_LEVEL need=D3D_FEATURE_LEVEL_11_0;
        CHECK(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,
              D3D11_CREATE_DEVICE_BGRA_SUPPORT|D3D11_CREATE_DEVICE_SINGLETHREADED,
              &need,1,D3D11_SDK_VERSION,&device,nullptr,&ctx));
        ComPtr<IDXGIDevice> dx; ComPtr<IDXGIAdapter> adapt;
        DXGI_ADAPTER_DESC desc{};
        CHECK(device.As(&dx));CHECK(dx->GetAdapter(&adapt));CHECK(adapt->GetDesc(&desc));
        wcsncpy_s(label,count,desc.Description,_TRUNCATE);

        CHECK(device->CreateVertexShader(g_ModelVS,sizeof g_ModelVS,nullptr,&modelVS));
        CHECK(device->CreatePixelShader(g_ModelPS,sizeof g_ModelPS,nullptr,&modelPS));
        CHECK(device->CreateVertexShader(g_QuadVS,sizeof g_QuadVS,nullptr,&quadVS));
        CHECK(device->CreatePixelShader(g_ResolvePS,sizeof g_ResolvePS,nullptr,&resolvePS));
        const D3D11_INPUT_ELEMENT_DESC def[]={
            {"POSITION",0,DXGI_FORMAT_R32G32B32_FLOAT,0,0,D3D11_INPUT_PER_VERTEX_DATA,0},
            {"NORMAL",0,DXGI_FORMAT_R32G32B32_FLOAT,0,12,D3D11_INPUT_PER_VERTEX_DATA,0},
            {"TEXCOORD",0,DXGI_FORMAT_R32G32_FLOAT,0,24,D3D11_INPUT_PER_VERTEX_DATA,0},
            {"TEXCOORD",1,DXGI_FORMAT_R32G32B32A32_FLOAT,0,32,D3D11_INPUT_PER_VERTEX_DATA,0}
        };
        CHECK(device->CreateInputLayout(def,4,g_ModelVS,sizeof g_ModelVS,&layout));
        buffer(vertices,sizeof(Vertex)*maxVerts,D3D11_BIND_VERTEX_BUFFER);
        buffer(indices,sizeof(UINT)*maxIndices,D3D11_BIND_INDEX_BUFFER);
        buffer(constant,sizeof(Scene),D3D11_BIND_CONSTANT_BUFFER);
        D3D11_RASTERIZER_DESC rs{};rs.FillMode=D3D11_FILL_SOLID;
        rs.CullMode=D3D11_CULL_NONE;rs.DepthClipEnable=TRUE;
        CHECK(device->CreateRasterizerState(&rs,&raster));
        D3D11_DEPTH_STENCIL_DESC ds{};
        ds.DepthEnable=TRUE;ds.DepthWriteMask=D3D11_DEPTH_WRITE_MASK_ALL;
        ds.DepthFunc=D3D11_COMPARISON_LESS_EQUAL;
        CHECK(device->CreateDepthStencilState(&ds,&solid));
        ds.DepthWriteMask=D3D11_DEPTH_WRITE_MASK_ZERO;
        CHECK(device->CreateDepthStencilState(&ds,&translucent));
        // Both targets contain premultiplied values. RGB in the emissive target can exceed 1.
        D3D11_BLEND_DESC blend{};
        auto& t=blend.RenderTarget[0];t.BlendEnable=TRUE;
        t.SrcBlend=t.SrcBlendAlpha=D3D11_BLEND_ONE;
        t.DestBlend=t.DestBlendAlpha=D3D11_BLEND_INV_SRC_ALPHA;
        t.BlendOp=t.BlendOpAlpha=D3D11_BLEND_OP_ADD;
        t.RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;
        CHECK(device->CreateBlendState(&blend,&over));
        D3D11_SAMPLER_DESC ss{};
        ss.Filter=D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        ss.AddressU=ss.AddressV=ss.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;
        ss.MaxLOD=D3D11_FLOAT32_MAX;ss.ComparisonFunc=D3D11_COMPARISON_NEVER;
        CHECK(device->CreateSamplerState(&ss,&clamp));
        ss.AddressU=ss.AddressV=ss.AddressW=D3D11_TEXTURE_ADDRESS_WRAP;
        CHECK(device->CreateSamplerState(&ss,&wrap));
    }
    void texture(UINT slot,UINT w,UINT h,const void* pixels) {
        if(slot>=maps.size()||!pixels||w<1||h<1||w>4096||h>4096)throw Failure{E_INVALIDARG,"texture"};
        D3D11_TEXTURE2D_DESC d{};
        d.Width=w;d.Height=h;d.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
        d.SampleDesc.Count=1;d.ArraySize=1;d.MipLevels=0;
        d.BindFlags=D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE;
        d.MiscFlags=D3D11_RESOURCE_MISC_GENERATE_MIPS;
        ComPtr<ID3D11Texture2D> tex;
        CHECK(device->CreateTexture2D(&d,nullptr,&tex));
        ctx->UpdateSubresource(tex.Get(),0,nullptr,pixels,w*4,0);
        CHECK(device->CreateShaderResourceView(tex.Get(),nullptr,maps[slot].ReleaseAndGetAddressOf()));
        ctx->GenerateMips(maps[slot].Get());
    }
    void render(const Vertex* v,UINT nv,const UINT* ii,UINT ni,UINT opaque,
                const Scene& scene,BYTE* destination,UINT pitch) {
        if(!v||!ii||!destination||nv>maxVerts||ni>maxIndices||opaque>ni||!nv||!ni||
           !(scene.width>=32 && scene.width<=1536 && scene.height>=32 && scene.height<=2048)||
           pitch<4*scene.width)throw Failure{E_INVALIDARG,"frame"};
        resize(static_cast<UINT>(scene.width),static_cast<UINT>(scene.height));
        put(vertices.Get(),v,nv*sizeof(Vertex));put(indices.Get(),ii,ni*sizeof(UINT));
        put(constant.Get(),&scene,sizeof(Scene));
        auto& f=frame;
        ctx->RSSetState(raster.Get());
        ID3D11RenderTargetView* targets[]={f.scene.rtv.Get(),f.emission.rtv.Get()};
        ctx->OMSetRenderTargets(2,targets,f.dsv.Get());
        const float zero[4]={};
        for(auto* rt:targets)ctx->ClearRenderTargetView(rt,zero);
        ctx->ClearDepthStencilView(f.dsv.Get(),D3D11_CLEAR_DEPTH,1,0);
        viewport(scene.width*2,scene.height*2);
        const UINT stride=sizeof(Vertex),offset=0;
        ctx->IASetInputLayout(layout.Get());
        ctx->IASetVertexBuffers(0,1,vertices.GetAddressOf(),&stride,&offset);
        ctx->IASetIndexBuffer(indices.Get(),DXGI_FORMAT_R32_UINT,0);
        ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ctx->VSSetShader(modelVS.Get(),nullptr,0);ctx->PSSetShader(modelPS.Get(),nullptr,0);
        ctx->VSSetConstantBuffers(0,1,constant.GetAddressOf());ctx->PSSetConstantBuffers(0,1,constant.GetAddressOf());
        ID3D11SamplerState* samplers[]={clamp.Get(),wrap.Get()};
        ctx->PSSetSamplers(0,2,samplers);
        ID3D11ShaderResourceView* art[]={maps[0].Get(),maps[1].Get(),maps[2].Get(),maps[3].Get()};
        ctx->PSSetShaderResources(0,4,art);
        ctx->OMSetDepthStencilState(solid.Get(),0);ctx->OMSetBlendState(nullptr,nullptr,~0u);
        ctx->DrawIndexed(opaque,0,0);
        ctx->OMSetDepthStencilState(translucent.Get(),0);ctx->OMSetBlendState(over.Get(),nullptr,~0u);
        ctx->DrawIndexed(ni-opaque,opaque,0);

        ctx->OMSetRenderTargets(1,f.out.rtv.GetAddressOf(),nullptr);
        ctx->OMSetBlendState(nullptr,nullptr,~0u);ctx->OMSetDepthStencilState(nullptr,0);
        ctx->GenerateMips(f.emission.srv.Get());
        ID3D11ShaderResourceView* layers[]={f.scene.srv.Get(),f.emission.srv.Get(),f.zsrv.Get()};
        ctx->PSSetShaderResources(4,3,layers);
        viewport(scene.width,scene.height);
        ctx->IASetInputLayout(nullptr);ctx->VSSetShader(quadVS.Get(),nullptr,0);ctx->PSSetShader(resolvePS.Get(),nullptr,0);
        ctx->Draw(3,0);
        ID3D11ShaderResourceView* empty[3]={};ctx->PSSetShaderResources(4,3,empty);
        ctx->OMSetRenderTargets(0,nullptr,nullptr);
        ctx->CopyResource(f.readback.Get(),f.out.tex.Get());
        D3D11_MAPPED_SUBRESOURCE read{};
        CHECK(ctx->Map(f.readback.Get(),0,D3D11_MAP_READ,0,&read));
        const auto* src=static_cast<const BYTE*>(read.pData);
        if(read.RowPitch==pitch && pitch==4*f.w)std::memcpy(destination,src,size_t(pitch)*f.h);
        else for(UINT y=0;y<f.h;y++)std::memcpy(destination+y*pitch,src+y*read.RowPitch,4*f.w);
        ctx->Unmap(f.readback.Get(),0);
    }
};
}
#define API extern "C" __declspec(dllexport)
API Renderer* __cdecl MoonCreate(wchar_t* desc,int count) noexcept {
    if(!desc||count<2)return nullptr;
    try { auto engine=std::make_unique<Renderer>();engine->init(desc,count);return engine.release(); }
    catch(const Failure& e) { _snwprintf_s(desc,count,_TRUNCATE,L"0x%08X %hs",static_cast<unsigned>(e.result),e.command); }
    catch(...) { wcsncpy_s(desc,count,L"Renderer initialization failed",_TRUNCATE); }
    return nullptr;
}
API HRESULT __cdecl MoonTexture(Renderer* p,UINT slot,UINT w,UINT h,const void* pixels) noexcept {
    try {p->texture(slot,w,h,pixels);return S_OK;}
    catch(const Failure& e){return e.result;}catch(...){return E_FAIL;}
}
API HRESULT __cdecl MoonFrame(Renderer* p,const Vertex* v,UINT nv,const UINT* i,UINT ni,
                             UINT opaque,const Scene* scene,BYTE* dst,UINT pitch) noexcept {
    try {p->render(v,nv,i,ni,opaque,*scene,dst,pitch);return S_OK;}
    catch(const Failure& e){return e.result;}catch(...){return E_FAIL;}
}
API void __cdecl MoonDestroy(Renderer* p) noexcept {delete p;}
