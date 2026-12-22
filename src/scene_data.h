#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <span>
#include <vector>

namespace lunarion {
using Bytes = std::span<const unsigned char>;
struct Reader {
    Bytes rest;
    bool valid = true;
    Bytes take(size_t n) {
        if (rest.size() < n) { valid = false; return {}; }
        auto block = rest.first(n);
        rest = rest.subspan(n);
        return block;
    }
    int32_t number() {
        int32_t v = -1;
        auto s = take(4);
        if (valid) std::memcpy(&v, s.data(), 4);
        return v;
    }
    int range(int lo, int hi) {
        int v = number();
        if (v < lo || v > hi) { valid = false; return lo; }
        return v;
    }
};

struct Layer {
    int effect{}, enabled{}, opacity{}, speed{}, density{}, angle{};
    int exposed=63;
    struct Key { int time, value; };
    std::vector<Key> keys;
    // Normalized key times keep edits in place when the cycle length changes.
    float intensity(float phase) const {
        if (keys.empty()) return opacity * .01f;
        float tick = phase * 10000;
        auto it = std::find_if(keys.begin(),keys.end(),[&](Key k){return k.time > tick;});
        auto a = it == keys.begin() ? keys.back() : *(it-1);
        auto b = it == keys.end() ? keys.front() : *it;
        if (it == keys.begin()) a.time -= 10000;
        if (it == keys.end()) b.time += 10000;
        return (a.value + (b.value-a.value) * (tick-a.time) / (b.time-a.time)) * .01f;
    }
};
struct SceneData {
    int fps{}, seconds{}, parallax{};
    bool neon=false;
    int global=0xffff;
    std::vector<Layer> layers;
    // Masks follow the metadata in the same bottom-to-top order as the layers.
    bool parse(Bytes bytes, Bytes& masks) {
        Reader r{bytes};
        fps = r.number();
        if (fps != 24 && fps != 30 && fps != 60) return false;
        seconds = r.range(5,120);
        parallax = r.range(0,100);
        int count = r.range(0,8);
        layers.clear();
        for (int i=0; i<count; ++i) {
            auto& l = layers.emplace_back();
            l.effect = r.range(1,6);
            l.enabled = r.range(0,1);
            l.opacity = r.range(0,100);
            l.speed = r.range(10,300);
            l.density = r.range(1,100);
            l.angle = r.range(-90,90);
            int n = r.range(0,100);
            int prev = -1;
            for (int j=0; j<n; ++j) {
                int t = r.range(prev+1,9999);
                l.keys.push_back({t, r.range(0,100)});
                prev = t;
            }
        }
        masks = r.take(512u*288u*count);
        neon=false; global=0xffff;
        if (!r.rest.empty()) {
            if (r.number()!=0x3250554c) return false;
            neon=r.range(0,1)!=0;
            global=r.range(0,65535);
            for (auto& l:layers) {
                l.exposed=r.range(0,63);
                r.take(r.range(0,48)*2u); // Display label used by the library.
            }
        }
        return r.valid && r.rest.empty();
    }
};
inline bool readBackground(Reader& r, int& w, int& h, Bytes& pixels) {
    auto id = r.take(8);
    if (!r.valid || (std::memcmp(id.data(),"LUNAR001",8) && std::memcmp(id.data(),"LUNAR002",8))) return false;
    w = r.range(16,3840);
    h = r.range(9,2160);
    if (!r.valid || w*9 != h*16) return false;
    pixels = r.take(size_t(w)*h*4);
    return r.valid;
}
}
