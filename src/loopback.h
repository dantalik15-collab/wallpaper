#pragma once
#include "spectrum.h"
#include <memory>
namespace lunarion {
class Loopback {
    struct Stream;
    std::unique_ptr<Stream> stream_;
    unsigned long long retry_{};
public:
    Loopback();
    ~Loopback();
    Spectrum::Bars read(const SpectrumOptions& options);
};
}
