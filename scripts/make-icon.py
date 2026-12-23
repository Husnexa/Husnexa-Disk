"""Draws the logo (SVG) and makes logo.png and icon.ico from it. Needs Pillow and Microsoft Edge."""
import pathlib, subprocess, tempfile
from PIL import Image

ASSETS = pathlib.Path(__file__).resolve().parent.parent / "src" / "HusnexaDisk" / "Assets"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"

# A disk made of map tiles; the top right piece is on its way out.
TILES = [  # x, y, width, height, from, to
    (70, 70, 184, 226, "#22D3EE", "#0891B2"),
    (70, 308, 184, 134, "#3B82F6", "#1D4ED8"),
    (266, 266, 88, 176, "#8B5CF6", "#6D28D9"),
    (366, 266, 76, 176, "#34D399", "#059669"),
]
PIECE = (266, 70, 176, 184, "#FBBF24", "#F97316")


def svg(small: bool) -> str:
    hole = 58 if small else 50
    grads, shapes = [], []
    for i, (x, y, w, h, a, b) in enumerate([*TILES, PIECE]):
        grads.append(f'<linearGradient id="g{i}" x1="0" y1="0" x2="1" y2="1"><stop stop-color="{a}"/><stop offset="1" stop-color="{b}"/></linearGradient>')
        move = ' transform="translate(26 -26)"' if i == len(TILES) else ""
        shapes.append(f'<g{move}><g mask="url(#disk)"><rect x="{x}" y="{y}" width="{w}" height="{h}" rx="10" fill="url(#g{i})"/></g></g>')
    return f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">
<defs>{"".join(grads)}
<linearGradient id="bg" x1="0" y1="0" x2="0" y2="1"><stop stop-color="#18233A"/><stop offset="1" stop-color="#070A12"/></linearGradient>
<mask id="disk"><circle cx="260" cy="260" r="184" fill="#fff"/><circle cx="260" cy="260" r="{hole}" fill="#000"/></mask></defs>
<rect x="8" y="8" width="496" height="496" rx="112" fill="url(#bg)"/>
<rect x="11" y="11" width="490" height="490" rx="109" fill="none" stroke="#2B3A58" stroke-width="6"/>
<g transform="translate(-10 6)">{"".join(shapes)}
<circle cx="260" cy="260" r="16" fill="#A3AEC0"/></g></svg>'''


def render(text: str, name: str) -> Image.Image:
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as t:
        page, out = pathlib.Path(t, "a.html"), pathlib.Path(t, name)
        page.write_text(f"<style>body{{margin:0}}svg{{display:block;width:1024px;height:1024px}}</style>{text}", "utf-8")
        subprocess.run([EDGE, "--headless", "--disable-gpu", f"--user-data-dir={t}\\p", "--window-size=1024,1024",
                        "--default-background-color=00000000", f"--screenshot={out}", page.as_uri()], check=True, capture_output=True, timeout=50)
        return Image.open(out).convert("RGBA").copy()


big, small = render(svg(False), "b.png"), render(svg(True), "s.png")
(ASSETS / "logo.svg").write_text(svg(False), "utf-8")
big.resize((512, 512), Image.LANCZOS).save(ASSETS / "logo.png")
sizes = [256, 128, 64, 48, 40, 32, 24, 20, 16]
frames = [(big if s > 48 else small).resize((s, s), Image.LANCZOS) for s in sizes]
frames[0].save(ASSETS / "icon.ico", sizes=[(s, s) for s in sizes], append_images=frames[1:])
print("ok", big.size)
