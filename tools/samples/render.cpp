#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
using namespace std;
const int W = 1280, H = 720, N = 192;
constexpr int width = 1920, height = 1080;
constexpr double scale = double(width) / W;
static_assert(width * H == height * W);
unsigned char bg[height][width][3], frame[height][width][3];
double randomUnit() { return rand() / double(RAND_MAX); }
void draw(double x, double y, double radius, double light, double g, double b, bool ring = false) {
    // Keep trajectories in the original coordinate system and rasterize at output resolution.
    x *= scale;
    y *= scale;
    radius *= scale;
    int m = int(radius * 2) + 1;
    for (int j = max(0, int(y) - m); j <= min(height - 1, int(y) + m); j++)
        for (int i = max(0, int(x) - m); i <= min(width - 1, int(x) + m); i++) {
            double d = ((i - x) * (i - x) + (j - y) * (j - y)) / (radius * radius);
            double q = light * (ring ? exp(-12 * (d - 1) * (d - 1)) * (0.65 - 0.25 * (j - y) / radius)
                                     : exp(-1.8 * d));
            auto p = frame[j][i];
            p[0] = min(255., p[0] + q);
            p[1] = min(255., p[1] + q * g);
            p[2] = min(255., p[2] + q * b);
        }
}
int main(int argc, char **argv) {
    if (argc != 2 || argv[1][0] < '0' || argv[1][0] > '8' || argv[1][1])
        return 2;
    int mode = atoi(argv[1]);
    if (fread(bg, 1, sizeof(bg), stdin) != sizeof(bg))
        return 1;
    for (int f = 0; f < N; f++) {
        double t = double(f) / N, a = t * 2 * M_PI;
        memcpy(frame, bg, sizeof(bg));
        // Keep each particle's initial position stable across frames.
        srand(mode + 19);
        // Pulsing stars and short meteor trails.
        if (mode == 0 || mode == 7 || mode == 5) {
            for (int i = 0; i < 115; i++) {
                double x = W * randomUnit(), y = randomUnit() * 220, phase = 6.28 * randomUnit(),
                       k = pow(randomUnit(), 2);
                double v = pow(.5 + .5 * sin(phase + a * (1 + i % 4)), 4);
                draw(x, y, k * 2 + 0.7, 170 * v, 1, 1.3);
                draw(x, y, k * 6 + 1, 25 * v, 1, 1.4);
            }
            for (int i = 0; i < 3; i++) {
                double s = fmod(t + i * .33, 1.) * 9;
                if (s < 1)
                    for (int j = 0; j < 84; j++)
                        draw(330 + i * 387 - s * 320 + j * 1.6, 15 + s * 160 - j * .8, 1.55,
                             150 * sin(s * M_PI) * exp(-j * .047), 1, 1.35);
            }
        }
        // Moving highlights.
        if (mode == 0 || mode == 1 || mode == 7) {
            for (int i = 0; i < 130; i++) {
                double x = 530 + 180 * (randomUnit() - randomUnit()), y = 570 + randomUnit() * 150,
                       phase = randomUnit() * 6.28;
                if (mode == 1) {
                    x = randomUnit() * W;
                    y = 420 + randomUnit() * 300;
                }
                double v = pow(.5 + .5 * sin(phase + a * (2 + i % 4)), 5);
                for (int j = -5; j <= 5; j++)
                    draw(x + j + 6 * sin(phase + a), y + 1.5 * cos(phase + a * 2), 1.3,
                         45 * v * (1 - abs(j) / 6.), .78, mode == 1 ? .2 : 1.35);
            }
        }
        // Rain.
        if (mode == 2 || mode == 6)
            for (int i = 0; i < 380; i++) {
                int speed = 4 + i % 6;
                double x = fmod(W * randomUnit() + W * (1 - t), W),
                       y = fmod(H * randomUnit() + speed * t * H, H);
                for (int j = 0; j < 10 + i % 14; j++)
                    draw(x + j * W / (H * double(speed)), y - j, 1, 23, .95, 1.5);
            }
        // Bubbles or luminous particles.
        if (mode == 3 || mode == 4 || mode == 1 || mode == 8)
            for (int i = 0; i < (mode == 3 ? 66 : 98); i++) {
                double phase = randomUnit() * 6.28, k = randomUnit(),
                       x = W * randomUnit() + sin(a + phase) * 42, y = fmod(randomUnit() + t, 1.);
                double v = pow(sin(M_PI * y), .5) * (.65 + .35 * sin(phase + a * 3));
                if (mode == 3) {
                    draw(x, 760 - 800 * y, 1.6 + k * k * 8, 120 * v, 1.25, 1.6, true);
                } else {
                    double h = (mode == 8 ? y : 1 - y) * 760 - 20 + 12 * sin(phase + 2 * a);
                    draw(x, h, 1.1 + 2.1 * k, 235 * v, .83, .32);
                    draw(x, h, 5 + 7 * k, 45 * v, .69, .1);
                }
            }
        if (fwrite(frame, 1, sizeof(frame), stdout) != sizeof(frame))
            return 1;
    }
}
