#!/usr/bin/env python3
"""Собрать Manta/Assets/app.ico (несколько размеров) из assets/brand-src."""
from __future__ import annotations

import struct
import sys
from io import BytesIO
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
SRC_CANDIDATES = [
    ROOT / "assets" / "brand-src" / "manta-app-icon-src.jpg",
    ROOT / "assets" / "brand-src" / "manta-app-icon-src.png",
    ROOT / "Manta" / "Assets" / "app-icon-512.png",
]
OUT_DIR = ROOT / "Manta" / "Assets"
BRAND_DIR = ROOT / "assets" / "brand-src"
SIZES = (16, 24, 32, 48, 64, 128, 256)


def find_src() -> Path:
    for p in SRC_CANDIDATES:
        if p.is_file():
            return p
    raise FileNotFoundError(
        "Не найден исходник иконки. Положите PNG/JPG в assets/brand-src/manta-app-icon-src.*"
    )


def square_crop(im: Image.Image) -> Image.Image:
    im = im.convert("RGBA")
    w, h = im.size
    side = min(w, h)
    left = (w - side) // 2
    top = (h - side) // 2
    return im.crop((left, top, left + side, top + side))


def apply_circular_alpha(im: Image.Image) -> Image.Image:
    size = im.size[0]
    mask = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(mask)
    inset = max(1, size // 64)
    draw.ellipse([inset, inset, size - 1 - inset, size - 1 - inset], fill=255)
    out = im.copy()
    out.putalpha(mask)
    return out


def png_bytes(im: Image.Image) -> bytes:
    buf = BytesIO()
    im.save(buf, format="PNG")
    return buf.getvalue()


def write_ico(path: Path, images: list[Image.Image]) -> None:
    """ICO с PNG-сжатыми кадрами (Windows Vista+)."""
    entries: list[tuple[int, int, bytes]] = []
    for im in images:
        w, h = im.size
        entries.append((w, h, png_bytes(im)))

    count = len(entries)
    offset = 6 + 16 * count
    header = struct.pack("<HHH", 0, 1, count)
    directory = bytearray()
    blobs = bytearray()
    for w, h, data in entries:
        directory += struct.pack(
            "<BBBBHHII",
            w if w < 256 else 0,
            h if h < 256 else 0,
            0,
            0,
            1,
            32,
            len(data),
            offset + len(blobs),
        )
        blobs += data

    path.write_bytes(header + directory + blobs)


def main() -> int:
    src = find_src()
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    BRAND_DIR.mkdir(parents=True, exist_ok=True)

    base = square_crop(Image.open(src)).resize((512, 512), Image.Resampling.LANCZOS)
    base.save(OUT_DIR / "app-icon-512.png")
    apply_circular_alpha(base).resize((256, 256), Image.Resampling.LANCZOS).save(OUT_DIR / "app-256.png")

    # brand-src как PNG для повторной сборки без внешних путей
    brand_png = BRAND_DIR / "manta-app-icon-src.png"
    if src.resolve() != brand_png.resolve():
        base.save(brand_png)

    images = [base.resize((s, s), Image.Resampling.LANCZOS) for s in SIZES]
    ico_path = OUT_DIR / "app.ico"
    write_ico(ico_path, images)

    with ico_path.open("rb") as f:
        _r, _typ, cnt = struct.unpack("<HHH", f.read(6))
    print(f"OK {ico_path.relative_to(ROOT)} ({ico_path.stat().st_size} bytes), entries={cnt}")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as ex:
        print(f"ERROR: {ex}", file=sys.stderr)
        raise SystemExit(1)
