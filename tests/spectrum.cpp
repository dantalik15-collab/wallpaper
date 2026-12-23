#include "spectrum.h"
#include <cstdio>
#include <limits>
using namespace lunarion;
#define CHECK(x) do { if (!(x)) { std::fprintf(stderr,"Spectrum check failed: %s\n",#x); return 1; } } while(false)

static void tone(Spectrum& analyzer,int rate,float hz,float gain,int ms) {
    for (int i=0;i<rate*ms/1000;++i) {
        float sample=gain*std::sin(6.283185307f*hz*i/rate);
        analyzer.push(sample,-sample);
    }
}
static int strongest(const Spectrum::Bars& b) {
    return static_cast<int>(std::max_element(b.begin(),b.end())-b.begin());
}
static Spectrum::Bars pulse(float hz,float gain,SpectrumOptions settings={}) {
    Spectrum s(48000);
    tone(s,48000,hz,gain,20);
    return s.frame(.033f,settings);
}
int main() {
    AudioFormat pcm16{2,2,false},pcm24{1,3,false},pcm32{6,4,false},fp{2,4,true};
    const uint8_t samples[]={0,0x40,0,0,0xc0,0,0,0,0x80};
    CHECK(pcm16.sample(samples)==.5f && pcm24.sample(samples+2)==-.5f && pcm32.sample(samples+5)==-1);
    float bad=std::numeric_limits<float>::quiet_NaN();
    CHECK(fp.sample(reinterpret_cast<uint8_t*>(&bad))==0);
    CHECK(!(AudioFormat{0,4,true}.valid()) && !(AudioFormat{2,3,true}.valid()));
    for (int rate:{44100,48000,96000}) {
        for (int hz:{65,1000,8400}) {
            Spectrum s(rate);
            tone(s,rate,float(hz),.12f,80);
            const auto b=s.frame(.08f,{});
            int peak=strongest(b);
            std::printf("Spectrum %d Hz, tone %d Hz, peak %d, amplitude %.3f\n",rate,hz,peak,b[peak]);
            CHECK(hz==65 ? peak<=3 : hz==1000 ? peak>=12 && peak<=15 : peak>=21);
            CHECK(b[peak]>.3f && b[peak]>3*b[hz==65 ? 22 : 1]);
        }
    }
    const auto kick=pulse(65,.12f);
    int k=strongest(kick);
    CHECK(kick[k]>.25f && pulse(65,.36f)[k]>kick[k]+.2f);
    CHECK(pulse(65,.12f,{100,200,85})[k]>kick[k]);
    CHECK(pulse(65,.12f,{100,0,85})[k]==0);
    CHECK(pulse(65,.12f,{50,125,85})[k]<kick[k]);
    CHECK(pulse(8000,.02f,{100,0,85})[22]==pulse(8000,.02f)[22]);

    Spectrum s(48000);
    // A short hit at the beginning of a frame must survive until presentation.
    float click[]={0,0,0,.9f,0,0};
    fp.consume(s,reinterpret_cast<const uint8_t*>(click),3);
    for(int i=0;i<1900;i++) s.push(0,0);
    auto hit=s.frame(.04f,{});
    CHECK(hit[22]>.3f);
    s.resetFilters();
    auto after=s;
    auto a=s.frame(1.f/30,{});
    after.frame(1.f/60,{});
    auto b=after.frame(1.f/60,{});
    CHECK(std::abs(a[22]-b[22])<.0001f && a[22]<hit[22]);
    CHECK(s.frame(.1f,{100,125,35})[22]<after.frame(.1f,{100,125,300})[22]);
    CHECK((s.frame(1.f,{})==Spectrum::Bars{}));
    // Same tone after a long gap, independent of animation time.
    tone(s,48000,65,.12f,20);
    CHECK(std::abs(s.frame(.033f,{})[k]-kick[k])<.001f);
    std::puts("Spectrum stereo, transient, silence, sensitivity, bass and frame-rate independent decay OK");
}
