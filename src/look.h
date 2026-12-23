#pragma once
#include "scene_data.h"
#include "spectrum.h"
#include <array>
#include <string>

namespace lunarion {
// The same bounded payload goes to the preview, the live desktop and the local file.
// No path from a project or an override is ever opened as an additional resource.
struct Look {
    enum Field { Brightness, Contrast, Saturation, Warmth, Hue, Blur, Zoom, PanX, PanY, Rate,
        Rain, Snow, Fog, Cursor, Clock, Date, Meter, Depth, SunTop, SunBottom, Horizon,
        Peaks, GridNear, GridFar, Mountain, Glow, Stars, Bands, TextColor, Position, Filter, Size, Count };
    std::array<int,Count> value{0,100,100,0,0,0,100,0,0,100,0,0,0,0,0,0,0,-1,
        0xfff77c,0xff337b,0x00b3ff,0x56abff,0xf42cae,0x8664ff,100,75,1,1,0xffffff,0,0,100};
    struct Override {
        int visible=-1, strength=100, speed=-1, density=-1, angle=180, color=-1;
        bool operator==(const Override&) const = default;
    };
    std::array<Override,8> layers{};
    std::u16string text;
    std::vector<unsigned char> badge,mask;
    int width{},height{};
    SpectrumOptions audio;
    bool operator==(const Look&) const = default;
    bool parse(Bytes bytes) {
        Reader r{bytes};
        if (r.number()!=0x31564e4c) return false;
        static constexpr int rgb=0xffffff;
        constexpr int low[]={-100,0,0,-100,-180,0,100,-100,-100,25,0,0,0,0,0,0,0,-1,
            0,0,0,0,0,0,0,0,0,0,0,0,0,40};
        constexpr int high[]={100,200,200,100,180,100,250,100,100,250,100,100,100,1,1,1,1,100,
            rgb,rgb,rgb,rgb,rgb,rgb,200,100,1,1,rgb,3,4,200};
        static_assert(sizeof(low)==Count*sizeof(int) && sizeof(high)==sizeof(low));
        for (int i=0;i<Count;++i) value[i]=r.range(low[i],high[i]);
        for (auto& l:layers) {
            l.visible=r.range(-1,1); l.strength=r.range(0,200);
            l.speed=r.range(-1,300); l.density=r.range(-1,100);
            l.angle=r.range(-90,180); l.color=r.range(-1,rgb);
        }
        text.resize(r.range(0,80));
        auto label=r.take(text.size()*2);
        if (!label.empty()) std::memcpy(text.data(),label.data(),label.size());
        width=r.range(0,384); height=r.range(0,384);
        if ((!width)!=(!height)) return false;
        auto img=r.take(size_t(width)*height*4);
        badge.assign(img.begin(),img.end());
        auto area=r.take(r.range(0,1)*512u*288u);
        mask.assign(area.begin(),area.end());
        audio={};
        if (!r.rest.empty()) {
            if (r.number()!=0x31445541) return false; // optional AUD1
            audio.sensitivity=r.range(25,300);
            audio.bass=r.range(0,250);
            audio.decayMs=r.range(35,300);
        }
        return r.valid && r.rest.empty();
    }
    int operator[](Field key) const { return value[key]; }
};
Look loadLook(const std::wstring& file);
}
