"""Optional pixel regression test for Neon Pulse.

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
({now, detail}) => {
    const [a, b] = Array.from(document.querySelectorAll('iframe'), frame => frame.contentWindow);
    const count = a.tick(now, detail);
    if (!count || count !== b.tick(now, detail)) throw Error('Frame timing mismatch');
    const getCanvas = w => w.document.querySelector('canvas');
    const ca = getCanvas(a), cb = getCanvas(b);
    if (!ca.width || !ca.height || ca.width !== cb.width || ca.height !== cb.height)
        throw Error('Canvas resolution mismatch');
    const pixels = c => new Uint32Array(c.getContext('2d').getImageData(0,0,c.width,c.height).data.buffer);
    const left = pixels(ca), right = pixels(cb);
    for (let i = 0; i < left.length; i++) {
        if (left[i] !== right[i])
            throw Error('Pixel mismatch at ' + [i % ca.width, Math.floor(i / ca.width)] + ', t=' + now);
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
        settings = defaults.copy()
        if i >= 10:
            settings.update(radius=60 if i < 16 else 135, gain=200 if i < 16 else 10,
                            cold="#f5ee97", warm="#da4400", dust=i > 15, enableMusic=i != 19)
        detail = dict(settings=settings, audio=bands, paused=12 <= i <= 14)
        page.evaluate(COMPARE, dict(now=now, detail=detail))
    page.close()
    print(f"{width} x {height}: 24 identical canvas comparisons")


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
        for size in [(1920, 1080), (577, 325), (1600, 900), (2560, 1440), (760, 1100)]:
            compare(chromium, pages, options, *size)
        chromium.close()
