"""Generate the app icon (256px master and multi-size Windows .ico)."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def render_master(S=1024):
    # Diagonal blue -> teal gradient.
    top = (48, 116, 255)
    bottom = (17, 164, 170)
    grad = Image.new("RGB", (S, S))
    px = grad.load()
    for y in range(S):
        ty = y / (S - 1)
        for x in range(S):
            tx = x / (S - 1)
            t = max(0.0, min(1.0, 0.25 * tx + 0.75 * ty))
            # Extra small horizontal lift makes the top-left feel lit.
            px[x, y] = lerp(top, bottom, t)
    grad = grad.convert("RGBA")

    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, S - 1, S - 1), radius=int(0.225 * S), fill=255)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    img.paste(grad, (0, 0), mask)

    # Soft highlight along the top edge.
    hi = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    hd = ImageDraw.Draw(hi)
    hd.rounded_rectangle((int(0.04 * S), int(0.025 * S), int(0.96 * S), int(0.38 * S)),
                         radius=int(0.19 * S), fill=(255, 255, 255, 24))
    hi = hi.filter(ImageFilter.GaussianBlur(int(0.035 * S)))
    img = Image.alpha_composite(img, Image.composite(hi, Image.new("RGBA", (S, S), (0, 0, 0, 0)), mask))

    d = ImageDraw.Draw(img)
    white = (255, 255, 255, 255)

    # Battery outline (drawn as an outer white shape with an inner gradient/color cutout).
    bx0, by0, bx1, by1 = 0.135 * S, 0.265 * S, 0.755 * S, 0.735 * S
    radius = 0.095 * S
    stroke = 0.060 * S
    d.rounded_rectangle((bx0, by0, bx1, by1), radius=radius, fill=white)
    # Terminal nub
    d.rounded_rectangle((0.775 * S, 0.405 * S, 0.895 * S, 0.595 * S), radius=0.042 * S, fill=white)
    # Cut out the inside with the same gradient so the outline reads at small sizes.
    inner = (bx0 + stroke, by0 + stroke, bx1 - stroke, by1 - stroke)
    inner_mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(inner_mask).rounded_rectangle(inner, radius=radius * 0.58, fill=255)
    img.paste(grad, (0, 0), inner_mask)
    d = ImageDraw.Draw(img)

    # Charge level: a rounded white fill block covering ~78 % of the inside.
    ix0, iy0, ix1, iy1 = inner
    inner_w = ix1 - ix0
    fill_right = ix0 + inner_w * 0.74
    d.rounded_rectangle((ix0 + 0.018 * S, iy0 + 0.025 * S, fill_right, iy1 - 0.025 * S),
                        radius=0.032 * S, fill=(255, 255, 255, 255))

    # A bolt cut through the filled block.
    bolt = [
        (0.495 * S, 0.325 * S), (0.365 * S, 0.535 * S), (0.455 * S, 0.535 * S),
        (0.405 * S, 0.690 * S), (0.590 * S, 0.455 * S), (0.495 * S, 0.455 * S),
        (0.555 * S, 0.325 * S),
    ]
    # Use the gradient color from the middle of the image so the bolt matches the tile.
    mid = gradient_at(S, 0.5, 0.5)
    d.polygon(bolt, fill=mid + (255,))

    return img


_GRAD_CACHE = {}


def gradient_at(S, tx, ty):
    key = S
    if key not in _GRAD_CACHE:
        top = (48, 116, 255)
        bottom = (17, 164, 170)
        _GRAD_CACHE[key] = (top, bottom)
    top, bottom = _GRAD_CACHE[key]
    t = max(0.0, min(1.0, 0.25 * tx + 0.75 * ty))
    return lerp(top, bottom, t)


def main():
    ASSETS.mkdir(parents=True, exist_ok=True)
    master = render_master(1024)
    master_256 = master.resize((256, 256), Image.Resampling.LANCZOS)
    master_256.save(ASSETS / "app.png")

    base_sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = []
    for sz in base_sizes:
        if sz >= 256:
            frame = master_256.copy()
        else:
            frame = master.resize((sz * 4, sz * 4), Image.Resampling.LANCZOS).resize((sz, sz), Image.Resampling.LANCZOS)
        frames.append(frame)
    # Pillow's ICO writer takes the largest frame and lets sizes= choose entries.
    # Saving via the append_images API preserves our individually-fitted frames.
    frames[-1].save(ASSETS / "app.ico", format="ICO", sizes=[(s, s) for s in base_sizes], append_images=frames[:-1])
    print("wrote", ASSETS / "app.ico")
    print("wrote", ASSETS / "app.png")


if __name__ == "__main__":
    main()
