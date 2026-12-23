#include "look.h"
#include <cstdio>
#include <cstdlib>
#ifdef _WIN32
#include "scene.h"
#include "web.h"
#include <objbase.h>
#include <fstream>
#endif

using namespace lunarion;
using Buffer = std::vector<unsigned char>;
static void put(Buffer& b, int v) {
    for (int i=0; i<4; ++i) b.push_back(static_cast<unsigned char>(v >> (i*8)));
}
static Buffer config(int type, int mask) {
    Buffer b;
    for (int v : {60,15,35,1,type,1,80,100,80,0,2,2500,10,7500,90}) put(b,v);
    b.resize(b.size()+512*288,static_cast<unsigned char>(mask));
    return b;
}
#define CHECK(x) do { if (!(x)) { std::fprintf(stderr,"Scene check failed: %s\n",#x); return 1; } } while(false)
#ifdef _WIN32
int main(int argc, char** argv) {
    if (argc==2 && std::strcmp(argv[1],"--web")==0) {
        // An isolated host in place of Explorer. Exercise the same process,
        // cross-process child HWND, pause and teardown as the desktop.
        auto host=CreateWindowW(L"STATIC",L"",WS_POPUP|WS_VISIBLE,0,0,800,450,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        CHECK(host);
        wchar_t file[MAX_PATH]{};
        CHECK(GetFullPathNameW(L"Samples\\Web\\CosmicRift.html",MAX_PATH,file,nullptr));
        WebPlayer web;
        CHECK(isWeb(file) && web.open(host,file));
        auto pumpUntil=[](auto condition,ULONGLONG ms){
            auto end=GetTickCount64()+ms;
            while(GetTickCount64()<end) {
                MSG msg{};
                while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)) {TranslateMessage(&msg);DispatchMessageW(&msg);}
                if(condition()) return true;
                MsgWaitForMultipleObjects(0,nullptr,FALSE,20,QS_ALLINPUT);
            }
            return false;
        };
        HANDLE child=OpenProcess(SYNCHRONIZE,FALSE,HandleToULong(GetPropW(host,L"Lunarion.Web.Pid")));
        CHECK(child);
        CHECK(pumpUntil([&]{return web.poll()!=0;},45000) && web.poll()==1);
        for(int state : {2,1,2}) {
            web.pause(state==1);
            CHECK(pumpUntil([&]{return HandleToLong(GetPropW(host,L"Lunarion.Web.State"))==state;},7000));
        }
        web.close();
        DestroyWindow(host);
        CHECK(pumpUntil([&]{return WaitForSingleObject(child,0)==WAIT_OBJECT_0;},8000));
        CloseHandle(child);
        std::puts("WebView2 child started, paused, resumed and exited with its parent surface");
        return 0;
    }
    if (argc==2 && std::strcmp(argv[1],"--variant")==0) {
        wchar_t path[MAX_PATH]{};
        auto n=GetFullPathNameW(L"Сцена.lunar",MAX_PATH,path,nullptr);
        CHECK(n>0 && n<MAX_PATH);
        auto saved=loadLook(path);
        CHECK(saved[Look::Brightness]==22 && saved[Look::Clock]==1);
        CHECK(saved.text==u"Лунная ночь" && saved.mask.size()==512*288);
        CHECK(saved[Look::Meter]==1 && saved.audio.sensitivity==145 && saved.audio.bass==155 && saved.audio.decayMs==65);
        std::puts("Native variant and spectrum settings read OK");
        return 0;
    }
    if (argc==2) {
        CHECK(SUCCEEDED(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED)));
        auto window=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,480,270,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        CHECK(window);
        {
            Scene edited;
            CHECK(SUCCEEDED(edited.open(window,L"editor-check.lunar")));
            CHECK(edited.fps()==60 && edited.animated());
            CHECK(SUCCEEDED(edited.draw(3.25,.5f,-.2f)));
        }
        DestroyWindow(window);
        CoUninitialize();
        std::puts("Editor file opened and presented by native renderer");
        return 0;
    }
#else
int main() {
#endif
    Buffer wire;
    put(wire,0x31564e4c);
    Look defaults,parsed;
    for(int value:defaults.value) put(wire,value);
    for(int i=0;i<8;++i) for(int v:{-1,100,-1,-1,180,-1}) put(wire,v);
    for(int i=0;i<4;++i) put(wire,0);
    CHECK(parsed.parse(wire) && parsed==defaults);
    CHECK(!parsed.parse(Bytes(wire).first(200)));
    auto audio=wire;
    for (int v:{0x31445541,140,175,60}) put(audio,v);
    CHECK(parsed.parse(audio) && parsed.audio.bass==175);
    CHECK(!parsed.parse(Bytes(audio).first(audio.size()-1)));
    audio.back()=1;
    CHECK(!parsed.parse(audio));
    CHECK(parsed.parse(wire) && parsed==defaults);
    wire.back()=127;
    CHECK(!parsed.parse(wire));
    SceneData data;
    Bytes masks;
    auto b = config(1,255);
    CHECK(data.parse(b,masks) && masks.size()==512*288);
    const auto& l = data.layers[0];
    CHECK(std::abs(l.intensity(.75f)-.9f)<.001f && std::abs(l.intensity(.5f)-.5f)<.001f);
    CHECK(std::abs(l.intensity(0)-l.intensity(1))<.001f);
    for (size_t i=0; i<66; ++i) CHECK(!data.parse(Bytes(b).first(i),masks));
    for (int index : {0,1,2,3,4,5,6,7,8,9,10,11,12,13,14}) {
        auto bad = b;
        bad[index*4+3]=0x70;
        CHECK(!data.parse(bad,masks));
    }
    b.push_back(0);
    CHECK(!data.parse(b,masks));
    std::puts("Scene parser, bounds and cyclic interpolation OK");
#ifdef _WIN32
    CHECK(SUCCEEDED(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED)));
    const int w=320,h=180;
    Buffer photo(w*h*4);
    for (int i=0; i<w*h; ++i) photo[i*4+2]=static_cast<BYTE>((i/w)*3);
    Scene scene;
    CHECK(SUCCEEDED(scene.init(nullptr,w,h,photo,w,h)));
    Buffer base(photo.size()),a(photo.size()),c(photo.size());
    CHECK(SUCCEEDED(scene.update(config(1,0))));
    CHECK(SUCCEEDED(scene.draw(1,0,0,base.data(),w*4)));
    for (int effect=1; effect<=6; ++effect) {
        CHECK(SUCCEEDED(scene.update(config(effect,255))));
        CHECK(SUCCEEDED(scene.draw(1,0,0,a.data(),w*4)) && a!=base);
        CHECK(SUCCEEDED(scene.draw(1.83,0,0,c.data(),w*4)) && c!=a);
        CHECK(SUCCEEDED(scene.draw(16,0,0,c.data(),w*4)) && c==a);
        CHECK(SUCCEEDED(scene.draw(1,1,1,c.data(),w*4)) && c!=a);
        CHECK(SUCCEEDED(scene.update(config(effect,0))));
        CHECK(SUCCEEDED(scene.draw(1,0,0,c.data(),w*4)) && c==base);
    }
    auto neon=config(1,0);
    for(int v:{0x3250554c,1,65535,63,0}) put(neon,v);
    CHECK(SUCCEEDED(scene.update(neon)));
    CHECK(SUCCEEDED(scene.draw(0,0,0,base.data(),w*4)));
    Look look;
    look.value[Look::Horizon]=0xff8a19;
    look.value[Look::GridNear]=0xffb929;
    CHECK(SUCCEEDED(scene.configure(look)));
    CHECK(SUCCEEDED(scene.draw(0,0,0,a.data(),w*4)) && a!=base);
    CHECK(SUCCEEDED(scene.configure({})));
    CHECK(SUCCEEDED(scene.draw(0,0,0,c.data(),w*4)) && c==base);
    std::puts("Sunset palette and original restored");
    // Supply deterministic peaks without requiring a Windows audio endpoint.
    Look spectrum;
    spectrum.value[Look::Meter]=1;
    CHECK(SUCCEEDED(scene.configure(spectrum)));
    Spectrum::Bars bars{};
    CHECK(SUCCEEDED(scene.draw(0,0,0,base.data(),w*4,&bars)));
    bars[2]=1;
    CHECK(SUCCEEDED(scene.draw(0,0,0,a.data(),w*4,&bars)));
    bars[2]=0; bars[22]=1;
    CHECK(SUCCEEDED(scene.draw(0,0,0,c.data(),w*4,&bars)));
    auto changed=[&](const Buffer& frame,int bar,int side) {
        int x=w/2+side*int((bar+.5)*w/90)-(side<0 ? 1 : 0);
        int offset=(x+w*int(h*.85))*4;
        return std::memcmp(frame.data()+offset,base.data()+offset,3)!=0;
    };
    for (int side:{-1,1}) {
        CHECK(changed(a,2,side) && !changed(a,22,side));
        CHECK(changed(c,22,side) && !changed(c,2,side));
    }
    scene.listen(true);
    CHECK(SUCCEEDED(scene.draw(.1,0,0,c.data(),w*4)));
    scene.listen(false);
    CHECK(SUCCEEDED(scene.draw(0,0,0,c.data(),w*4)) && c==base);
    std::puts("Spectrum D3D mirrored bass and treble, pause and silence OK");
    for(auto path:{L"Lunarion-Test.mp4",L"motion.gif"}) {
        Scene movie;
        CHECK(SUCCEEDED(movie.openSource(nullptr,path,w)));
        auto hr=movie.draw(0,0,0,base.data(),w*4);
        std::printf("Postprocess %ls initial frame: 0x%08lX\n",path,static_cast<unsigned long>(hr));
        CHECK(SUCCEEDED(hr));
        CHECK(SUCCEEDED(movie.draw(.22,0,0,c.data(),w*4)) && c!=base);
        Look style;
        style.value[Look::Brightness]=80;
        CHECK(SUCCEEDED(movie.configure(style)));
        CHECK(SUCCEEDED(movie.draw(.22,0,0,a.data(),w*4)) && a!=c);
        style.mask.assign(512*288,0);
        CHECK(SUCCEEDED(movie.configure(style)));
        CHECK(SUCCEEDED(movie.draw(.22,0,0,a.data(),w*4)) && a==c);
        style.value[Look::Clock]=1;
        style.text=u"Lunarion";
        CHECK(SUCCEEDED(movie.configure(style)));
        CHECK(SUCCEEDED(movie.draw(.22,0,0,a.data(),w*4)) && a!=c);
    }
    std::puts("Animated GIF and H.264 variant, masked correction and clock OK");
    Buffer file{'L','U','N','A','R','0','0','1'};
    put(file,w); put(file,h);
    file.insert(file.end(),photo.begin(),photo.end());
    b=config(6,255);
    file.insert(file.end(),b.begin(),b.end());
    std::ofstream("sample.lunar",std::ios::binary).write(reinterpret_cast<char*>(file.data()),file.size());
    auto window=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,w,h,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    CHECK(window);
    {
        Scene display;
        CHECK(SUCCEEDED(display.open(window,L"sample.lunar")));
        CHECK(SUCCEEDED(display.draw(.5,0,0)));
    }
    DestroyWindow(window);
    DeleteFileW(L"sample.lunar");
    CoUninitialize();
    std::puts("D3D11 six effects, loop, masks, parallax and DXGI presentation OK");
#endif
}
