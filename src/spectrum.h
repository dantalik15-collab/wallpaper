#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>

namespace lunarion {
struct SpectrumOptions {
    int sensitivity=100, bass=125, decayMs=85;
    bool operator==(const SpectrumOptions&) const = default;
};

// Each value drives one mirrored pair of bars, from bass to treble.
class Spectrum {
public:
    static constexpr int count=26;
    using Bars=std::array<float,count>;
private:
    struct Band {
        float b{}, a1{}, a2{}, weight{}, bass{};
        struct Channel {
            float z1{},z2{};
            float run(float sample,const Band& f) {
                const float x=f.b*sample;
                const float y=x+z1;
                z1=z2-f.a1*y;
                z2=-x-f.a2*y;
                return y;
            }
        } left,right;
        float peak{};
    };
    std::array<Band,count> bands_{};
    Bars levels_{};
public:
    explicit Spectrum(unsigned rate) {
        // Constant-peak band-pass biquads. Slightly wider bass filters give
        // short kick drums a faster attack. No FFT window to wait for.
        const float top=std::min(15500.f,.43f*rate);
        for (int i=0;i<count;++i) {
            const float hz=42.f*std::pow(top/42.f,float(i)/(count-1));
            const float omega=6.283185307f*hz/rate;
            auto& f=bands_[i];
            f.bass=std::clamp((220.f-hz)/90.f,0.f,1.f);
            const float alpha=std::sin(omega)/(2*(4.4f-1.5f*f.bass));
            f.b=alpha/(1+alpha);
            f.a1=-2*std::cos(omega)/(1+alpha);
            f.a2=(1-alpha)/(1+alpha);
            f.weight=std::pow(hz/120.f,.19f);
        }
    }
    void resetFilters(bool clearPeak=true) {
        for (auto& f:bands_) { f.left={}; f.right={}; if (clearPeak) f.peak=0; }
    }
    void push(float left,float right) {
        // Preserve opposite-phase stereo and peaks between display frames.
        for (auto& f:bands_) {
            float l=f.left.run(left,f),r=f.right.run(right,f);
            f.peak=std::max(f.peak,std::max(std::abs(l),std::abs(r)));
        }
    }
    const Bars& frame(float elapsed,const SpectrumOptions& options) {
        const float decay=std::exp(-1000.f*elapsed/options.decayMs);
        for (int i=0;i<count;++i) {
            auto& f=bands_[i];
            const float gain=options.sensitivity*.01f*(1+(options.bass*.01f-1)*f.bass);
            const float x=std::max(0.f,f.peak-.0005f)*gain*f.weight;
            const float level=std::min(1.f,1.25f*x/(.165f+x));
            levels_[i]=std::max(level,levels_[i]*decay);
            if (levels_[i]<.003f) levels_[i]=0;
            f.peak=0;
            // Avoid subnormal tails during long stretches of silence.
            for (auto channel:{&f.left,&f.right})
                if (std::abs(channel->z1)+std::abs(channel->z2)<1e-20f) *channel={};
        }
        return levels_;
    }
};

// Little-endian interleaved WASAPI mix samples, possibly unaligned.
struct AudioFormat {
    unsigned channels{},bytes{};
    bool floating{};
    bool valid() const {
        return channels>=1 && channels<=32 && (floating ? bytes==4 : bytes>=2 && bytes<=4);
    }
    float sample(const uint8_t* p) const {
        if (floating) {
            float x;
            std::memcpy(&x,p,4);
            return std::isfinite(x) ? std::clamp(x,-1.f,1.f) : 0.f;
        }
        int32_t x=0;
        std::memcpy(reinterpret_cast<uint8_t*>(&x)+4-bytes,p,bytes);
        return float(x)*(1.f/2147483648.f);
    }
    void consume(Spectrum& spectrum,const uint8_t* p,unsigned frames) const {
        for (unsigned i=0;i<frames;++i,p+=channels*bytes) {
            float l=sample(p),r=channels>1 ? sample(p+bytes) : l;
            // Include center, LFE and surround channels on multichannel endpoints.
            for (unsigned c=2;c<channels;++c) {
                const float v=sample(p+c*bytes)*.7071f;
                if (c<4 || c%2==0) l+=v;
                if (c<4 || c%2!=0) r+=v;
            }
            spectrum.push(l,r);
        }
    }
};
}
