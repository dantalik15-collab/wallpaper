#include "policy.h"
#include <cmath>
#include <cstdio>
#include <initializer_list>

using namespace lunarion;
#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "Failure: %s, line %d\n", #expr, __LINE__); return 1; } } while (false)

int main() {
    for (unsigned mask = 0; mask < 64; ++mask) {
        PauseState s{bool(mask & 1), bool(mask & 2), bool(mask & 4), bool(mask & 8), bool(mask & 16), bool(mask & 32)};
        CHECK(s.paused() == (mask != 0));
        s.fullscreen = false;
        CHECK(s.paused() == ((mask & ~2u) != 0));
    }
    PauseState state{};
    state.fullscreen = true;
    state.manual = true;
    state.fullscreen = false;
    CHECK(state.paused());
    state.locked = true;
    state.manual = false;
    CHECK(state.paused());
    state.locked = false;
    CHECK(!state.paused());

    FullscreenPolicy policy;
    constexpr auto full = Foreground::fullscreen;
    constexpr auto normal = Foreground::normal;
    constexpr auto capture = Foreground::capture;
    CHECK(policy.update(state, capture, 0) == Transition::keep && !state.paused());
    CHECK(policy.update(state, full, 1) == Transition::keep && state.paused());
    CHECK(policy.update(state, full, 10000) == Transition::keep);
    CHECK(policy.update(state, normal, 10001) == Transition::keep && !state.paused());
    CHECK(policy.update(state, full, 20000) == Transition::keep);
    CHECK(policy.update(state, full, 30000) == Transition::release && policy.released);
    CHECK(policy.update(state, full, 41000) == Transition::keep && policy.released);
    CHECK(policy.update(state, capture, 42000) == Transition::keep && policy.released);
    state.manual = true;
    CHECK(policy.update(state, normal, 43000) == Transition::keep && policy.released);
    state.manual = false;
    state.locked = true;
    CHECK(policy.update(state, normal, 44000) == Transition::keep && policy.released);
    state.locked = false;
    CHECK(policy.update(state, normal, 45000) == Transition::restore && !state.paused());
    CHECK(policy.update(state, normal, 46000) == Transition::keep);
    state.manual = true;
    policy.update(state, full, 47000);
    CHECK(policy.update(state, full, 60000) == Transition::keep && !policy.released);
    state.manual = false;
    policy.enabled = false;
    policy.update(state, full, 61000);
    CHECK(policy.update(state, full, 72000) == Transition::keep && state.paused());
    policy.enabled = true;
    policy.update(state, full, 73000);
    CHECK(policy.update(state, full, 84000) == Transition::release);
    policy.enabled = false;
    CHECK(policy.update(state, full, 85000) == Transition::restore && state.paused());
    policy.reset();
    CHECK(!policy.released && !policy.enabled);

    policy.enabled = true;
    policy.delayMs = 3000;
    CHECK(policy.update(state, full, 90000) == Transition::keep);
    CHECK(policy.update(state, full, 92999) == Transition::keep);
    CHECK(policy.update(state, full, 93000) == Transition::release);
    state.battery = true;
    CHECK(policy.update(state, normal, 94000) == Transition::restore && state.paused());
    state.battery = false;
    CHECK(!state.paused());

    constexpr Bounds primary{0, 0, 1920, 1080};
    CHECK(covers(primary, primary));
    CHECK(covers({1, 0, 1920, 1079}, primary));
    CHECK(!covers({0, 0, 1920, 1032}, primary));
    CHECK(!covers({-1920, 0, 0, 1080}, primary));
    CHECK(covers({-1920, 0, 1920, 1080}, primary));
    CHECK(covers({-1920, -100, 0, 980}, {-1920, -100, 0, 980}));

    for (auto w : {720u, 1080u, 1920u, 3440u, 7680u}) {
        for (auto h : {480u, 1080u, 2160u}) {
            const auto c = centerFill(w, h, 1920, 1080);
            CHECK(c.left >= 0 && c.top >= 0 && c.right <= 1 && c.bottom <= 1);
            CHECK(c.left == 0 || c.top == 0);
            CHECK(c.left + c.right == 1 && c.top + c.bottom == 1);
            CHECK(std::abs((c.right - c.left) * w / ((c.bottom - c.top) * h) - 16.0 / 9) < 0.00001);
        }
    }
    CHECK(centerFill(0, 0, 1920, 1080).right == 1);
    CHECK(centerFill(1920, 1080, 0, 0).bottom == 1);
    return 0;
}
