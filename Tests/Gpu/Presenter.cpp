// Test-only, single STA, one adapter. Never loaded by MacConnect.exe.
#include <windows.h>
#include <d3d9.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <wrl/client.h>
using Microsoft::WRL::ComPtr;

static const char shader[]=R"(
ByteAddressBuffer planes : register(t0);
cbuffer Layout : register(b0) { uint pitch, height, full, unused; };
float4 vertex(uint id:SV_VertexID):SV_Position {
    return float4(id==1?3:-1,id==2?-3:1,0,1);
}
int sampleByte(uint offset) {
    return (planes.Load(offset & ~3u) >> (8*(offset & 3))) & 255;
}
float4 pixel(float4 position:SV_Position):SV_Target {
    uint index=uint(position.y)*pitch+uint(position.x), plane=pitch*height;
    int y=sampleByte(index), u=sampleByte(index+plane)-128, v=sampleByte(index+2*plane)-128;
    int l=(y-(full?0:16))*(full?256:298)+128;
    int3 rgb=int3(l+(full?403:459)*v,l-(full?48:55)*u-(full?120:136)*v,l+(full?475:541)*u);
    return float4(clamp(rgb>>8,0,255)/255.0,1);
}
)";

#define API extern "C" __declspec(dllexport) HRESULT
#define CHECK(expr) do { HRESULT hr=(expr); if(FAILED(hr)) return hr; } while(0)

struct Presenter {
    ComPtr<IDirect3D9Ex> api;
    ComPtr<IDirect3DDevice9Ex> legacy;
    ComPtr<IDirect3DTexture9> texture;
    ComPtr<IDirect3DSurface9> surface;
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11Texture2D> output;
    ComPtr<ID3D11RenderTargetView> target;
    ComPtr<ID3D11Buffer> input,layout;
    ComPtr<ID3D11ShaderResourceView> view;
    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> ps;
    ComPtr<ID3D11Query> fence;

    HRESULT init(UINT width,UINT height,UINT pitch,UINT full) {
        CHECK(Direct3DCreate9Ex(D3D_SDK_VERSION,&api));
        D3DPRESENT_PARAMETERS pp={};
        pp.Windowed=TRUE;
        pp.SwapEffect=D3DSWAPEFFECT_DISCARD;
        pp.hDeviceWindow=GetDesktopWindow();
        pp.BackBufferWidth=pp.BackBufferHeight=1;
        CHECK(api->CreateDeviceEx(0,D3DDEVTYPE_HAL,pp.hDeviceWindow,
            D3DCREATE_HARDWARE_VERTEXPROCESSING|D3DCREATE_MULTITHREADED|D3DCREATE_FPU_PRESERVE,&pp,nullptr,&legacy));
        HANDLE shared=nullptr;
        CHECK(legacy->CreateTexture(width,height,1,D3DUSAGE_RENDERTARGET,D3DFMT_A8R8G8B8,
            D3DPOOL_DEFAULT,&texture,&shared));
        CHECK(texture->GetSurfaceLevel(0,&surface));
        CHECK(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context));
        CHECK(device->OpenSharedResource(shared,IID_PPV_ARGS(&output)));
        CHECK(device->CreateRenderTargetView(output.Get(),nullptr,&target));
        D3D11_BUFFER_DESC desc={pitch*height*3,D3D11_USAGE_DEFAULT,D3D11_BIND_SHADER_RESOURCE,
            0,D3D11_RESOURCE_MISC_BUFFER_ALLOW_RAW_VIEWS,0};
        CHECK(device->CreateBuffer(&desc,nullptr,&input));
        D3D11_SHADER_RESOURCE_VIEW_DESC srv={};
        srv.Format=DXGI_FORMAT_R32_TYPELESS;
        srv.ViewDimension=D3D11_SRV_DIMENSION_BUFFEREX;
        srv.BufferEx.NumElements=desc.ByteWidth/4;
        srv.BufferEx.Flags=D3D11_BUFFEREX_SRV_FLAG_RAW;
        CHECK(device->CreateShaderResourceView(input.Get(),&srv,&view));
        UINT data[]={pitch,height,full,0};
        desc={16,D3D11_USAGE_IMMUTABLE,D3D11_BIND_CONSTANT_BUFFER,0,0,0};
        D3D11_SUBRESOURCE_DATA initial={data,0,0};
        CHECK(device->CreateBuffer(&desc,&initial,&layout));
        ComPtr<ID3DBlob> vertex,pixel;
        CHECK(D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"vertex","vs_5_0",0,0,&vertex,nullptr));
        CHECK(D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"pixel","ps_5_0",0,0,&pixel,nullptr));
        CHECK(device->CreateVertexShader(vertex->GetBufferPointer(),vertex->GetBufferSize(),nullptr,&vs));
        CHECK(device->CreatePixelShader(pixel->GetBufferPointer(),pixel->GetBufferSize(),nullptr,&ps));
        D3D11_VIEWPORT viewport={0,0,float(width),float(height),0,1};
        context->RSSetViewports(1,&viewport);
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        context->VSSetShader(vs.Get(),nullptr,0);
        context->PSSetShader(ps.Get(),nullptr,0);
        context->PSSetConstantBuffers(0,1,layout.GetAddressOf());
        context->OMSetRenderTargets(1,target.GetAddressOf(),nullptr);
        D3D11_QUERY_DESC query={D3D11_QUERY_EVENT,0};
        return device->CreateQuery(&query,&fence);
    }
};
API Create(int width,int height,int pitch,int full,Presenter** instance,void** buffer,void** surface) {
    auto p=new Presenter();
    *instance=p;
    CHECK(p->init(width,height,pitch,full));
    *buffer=p->input.Get();
    *surface=p->surface.Get();
    return S_OK;
}
API Draw(Presenter* p) {
    auto c=p->context.Get();
    c->PSSetShaderResources(0,1,p->view.GetAddressOf());
    c->Draw(3,0);
    ID3D11ShaderResourceView* empty=nullptr;
    c->PSSetShaderResources(0,1,&empty);
    c->End(p->fence.Get());
    c->Flush();
    // Count GPU completion, not just command submission.
    auto start=GetTickCount64();
    HRESULT result;
    while((result=c->GetData(p->fence.Get(),nullptr,0,0))==S_FALSE) {
        if(GetTickCount64()-start>3000) return HRESULT_FROM_WIN32(WAIT_TIMEOUT);
        SwitchToThread();
    }
    return result;
}
API Verify(Presenter* p,const UINT* expected) {
    D3DSURFACE_DESC desc={};
    CHECK(p->surface->GetDesc(&desc));
    ComPtr<IDirect3DSurface9> copy;
    CHECK(p->legacy->CreateOffscreenPlainSurface(desc.Width,desc.Height,desc.Format,D3DPOOL_SYSTEMMEM,&copy,nullptr));
    CHECK(p->legacy->GetRenderTargetData(p->surface.Get(),copy.Get()));
    D3DLOCKED_RECT rect;
    CHECK(copy->LockRect(&rect,nullptr,D3DLOCK_READONLY));
    HRESULT result=S_OK;
    for(UINT y=0;y<desc.Height;y++) {
        auto row=(const UINT*)((const BYTE*)rect.pBits+y*rect.Pitch);
        for(UINT x=0;x<desc.Width;x++)
            if(row[x]!=(0xff000000u|expected[y*desc.Width+x])) result=E_FAIL;
    }
    copy->UnlockRect();
    return result;
}
API Destroy(Presenter* p) { delete p; return S_OK; }
