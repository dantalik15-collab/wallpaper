#pragma once
#include "look.h"
#include <windows.h>
#include <memory>
namespace lunarion {
class Widgets {
    struct State;
    std::unique_ptr<State> state_;
public:
    Widgets();
    ~Widgets();
    bool refresh(const Look& look, bool force);
    const BYTE* data() const;
    float level();
};
}
