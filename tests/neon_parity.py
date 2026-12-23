"""Optional pixel regression and outer bar motion tests for Neon Pulse.

Run from a full checkout with Python, playwright and its Chromium installed:
    python tests/neon_parity.py
Set CHROMIUM to use a local browser executable. No network access is needed.
"""
import json
import os
from pathlib import Path
import subprocess

from playwright.sync_api import sync_playwright


ROOT = Path(__file__).resolve().parents[1]
REFERENCE = "1932356bf31fd37f91f7d3e79fb43feaa76ca2f9"  # Lunarion 0.6.0
SCENE = "Samples/Web/NeonPulse.html"

# Feed identical particles, timestamps and spectrum to both copies. Keep the
# native Canvas implementation so that gradients, glow and blending are tested.
HARNESS = """
let seed = 53036;
Math.random = () => (seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0) / 4294967296;
window.requestAnimationFrame = fn => { window.advance = fn; };
window.tick = (now, detail) => {
    dispatchEvent(new CustomEvent('lunarion-frame', {detail}));
    window.advance(now);
    return window.drawn;
};
"""

COMPARE = """
({now, detail, centreOnly}) => {
    const [a, b] = Array.from(document.querySelectorAll('iframe'), frame => frame.contentWindow);
    const count = a.tick(now, detail);
    if (!count || count !== b.tick(now, detail)) throw Error('Frame timing mismatch');
    const getCanvas = w => w.document.querySelector('canvas');
    const ca = getCanvas(a), cb = getCanvas(b);
    if (!ca.width || !ca.height || ca.width !== cb.width || ca.height !== cb.height)
        throw Error('Canvas resolution mismatch');
    // At default radius this square covers the central wave and stays inside the bars.
    const side = Math.floor(340 * Math.min(ca.width/1300, ca.height/870));
    const rect = centreOnly ? [(ca.width-side)/2,(ca.height-side)/2,side,side] : [0,0,ca.width,ca.height];
    const pixels = c => new Uint32Array(c.getContext('2d').getImageData(...rect).data.buffer);
    const left = pixels(ca), right = pixels(cb);
    for (let i = 0; i < left.length; i++) {
        if (left[i] !== right[i])
            throw Error('Pixel mismatch at ' + [i % rect[2], Math.floor(i / rect[2])] + ', t=' + now);
    }
}
"""


def compare(browser, sources, defaults, width, height):
    page = browser.new_page(viewport={"width": width, "height": height})
    page.set_content('<style>iframe{position:absolute;inset:0;width:100%;height:100%;border:0}</style>'
                     '<iframe></iframe><iframe></iframe>')
    for frame, source in zip(page.main_frame.child_frames, sources):
        frame.set_content(source)
    now = 0
    for i in range(24):
        now += (34, 16, 17, 50)[i % 4]
        bands = [0] * 26
        if 4 <= i <= 6:
            bands[(1, 10, 20)[i - 4]] = 1
        elif 3 <= i < 23:
            bands = [((j * 3 + i * 5) % 27) / 26 for j in range(26)]
        # With smoothing disabled, the complete original scene must match.
        settings = dict(defaults, barSmoothing=0)
        if i >= 10:
            settings.update(radius=60 if i < 16 else 135, gain=200 if i < 16 else 10,
                            cold="#f5ee97", warm="#da4400", dust=i > 15, enableMusic=i != 19)
        detail = dict(settings=settings, audio=bands, paused=12 <= i <= 14)
        page.evaluate(COMPARE, dict(now=now, detail=detail))
    for level in (1, 0.4, 0, 0.7):
        now += 34
        detail = dict(settings=defaults, audio=[level]*26)
        page.evaluate(COMPARE, dict(now=now, detail=detail, centreOnly=True))
    page.close()
    print(f"{width} x {height}: 24 full comparisons at zero smoothing and 4 centre checks at default")


def check_motion(browser, sources, defaults):
    page = browser.new_page(viewport={"width": 640, "height": 400})
    page.set_content(sources[1])
    # Measure the actual radial strokes from the canvas path, including the
    # common displacement from bass. Other effects don't use width 4.
    page.evaluate("""() => {
        const ctx = document.querySelector('canvas').getContext('2d');
        const {moveTo, lineTo, stroke} = ctx;
        let start, end;
        window.bars = [];
        ctx.moveTo = (x,y) => { start = Math.hypot(x,y); moveTo.call(ctx,x,y); };
        ctx.lineTo = (x,y) => { end = Math.hypot(x,y); lineTo.call(ctx,x,y); };
        ctx.stroke = () => {
            if (ctx.lineWidth === 4) window.bars.push([start,end-start]);
            stroke.call(ctx);
        };
    }""")
    now = 0

    def step(level, interval=34, **settings):
        nonlocal now
        now += interval
        detail = dict(settings=dict(defaults, gain=100, **settings), audio=[level]*26)
        return page.evaluate("""([now,detail]) => {
            window.bars = [];
            window.tick(now,detail);
            return window.bars;
        }""", [now, detail])

    base = defaults["radius"] * 1.85 + 82
    assert not step(0)
    rising = step(1)
    assert len(rising) == 156
    origin, length = rising[0]
    assert base < origin < base + 34 and 0.59 * 114 < length < 0.63 * 114
    assert all(abs(r-origin) < 1e-6 and abs(v-length) < 1e-6 for r, v in rising)
    falling = step(0)[0]
    assert base < falling[0] < origin and length * 0.5 < falling[1] < length
    for _ in range(14):
        last = step(0)
    assert not last
    assert step(1, barSmoothing=100)[0][1] < length
    assert not step(1, enableMusic=False)
    assert not step(0)
    # Equal elapsed time produces the same result despite different frame spacing.
    step(1, interval=34)
    after_two = step(1, interval=56)[0]
    step(0, barSmoothing=0)
    step(1, interval=45)
    after_equal_time = step(1, interval=45)[0]
    assert all(abs(a-b) < 1e-6 for a, b in zip(after_two, after_equal_time))
    page.evaluate("now => window.tick(now, {paused:true})", now + 34)
    assert not page.evaluate("""now => {
        window.bars = [];
        window.tick(now, {paused:false});
        return window.bars;
    }""", now + 68)
    page.close()
    print("Outer bars: attack, release, timing, silence, settings and pause OK")


if __name__ == "__main__":
    scene = ROOT / SCENE
    original = subprocess.check_output(["git", "show", f"{REFERENCE}:{SCENE}"], cwd=ROOT, encoding="utf-8")
    properties = json.loads(scene.with_suffix(".json").read_text(encoding="utf-8"))["properties"]
    options = {k: v["value"] for k, v in properties.items()}
    bridge = (ROOT / "web/bridge.js").read_text(encoding="utf-8")
    script = f"<script>{bridge}\n{HARNESS}</script>"
    pages = [html.replace("<title>", script + "<title>", 1)
             for html in (original, scene.read_text(encoding="utf-8"))]
    with sync_playwright() as pw:
        chromium = pw.chromium.launch(executable_path=os.getenv("CHROMIUM"))
        check_motion(chromium, pages, options)
        for size in [(1920, 1080), (577, 325), (1600, 900), (2560, 1440), (760, 1100)]:
            compare(chromium, pages, options, *size)
        chromium.close()
