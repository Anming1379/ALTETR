"""把一张方形 PNG 转成多尺寸 ICO（每个尺寸都是它自己画的，不是一张图硬缩）。

用法：
    python _tools/make_icon.py assets/Astetrisk.png src/Astetrisk.App/app.ico
    python _tools/make_icon.py assets/Astetrisk.png out.ico --plain   # 所有尺寸都用原图

默认生成 16 / 20 / 24 / 32 / 40 / 48 / 64 / 96 / 128 / 256 一共 10 帧。

为什么要费这个劲：
  Windows 不会自己把 256px 的图缩得好看——explorer 列表、任务栏、标题栏要的是
  16/24/32/48 这些真实尺寸的帧，拿一张大图硬缩会糊成一条灰。

两套构图：
  · 16 / 20 / 24 / 32：底板上放大字号。
    原图整张缩到 16px 时 "ATK" 只有 3px 高，糊成灰条。所以小尺寸改成
    "色块底板 + 撑满宽度的字样"：底板色和圆角比例照抄原图，字样用原图里的
    真实字形（按亮度阈值自动抠出来），只放大不拉伸，小尺寸才真的看得清。
  · 40 / 48 / 64 / 96 / 128 / 256：用原图整张（圆角底板 + 背景星芒都在）。
  ≤ 24 再补一点点 unsharp，让笔画边缘立住。

ICO 容器规范：
  ≤ 64 写 BMP(DIB) 帧（32bpp BGRA + 空 AND 掩码），> 64 写 PNG 帧——
  资源管理器在个别系统/图标缓存下对 PNG 帧支持不靠谱，DIB 最稳。
"""

from __future__ import annotations

import io
import struct
import sys

from PIL import Image, ImageDraw, ImageFilter

# 小尺寸（重新排版）与全部要生成的尺寸
PLATE_SIZES = (16, 20, 24, 32)
SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)

# 小尺寸构图参数：字样占宽度比例、底板圆角比例（和原图一致）
WORDMARK_FILL = 0.86
CORNER_RATIO = 0.155
SUPERSAMPLE = 8


def luminance_mask(image: Image.Image, threshold: int = 120) -> Image.Image:
    return image.convert("L").point(lambda value: 255 if value > threshold else 0)


def plate_and_wordmark(source: Image.Image) -> tuple[tuple[int, int, int, int], Image.Image]:
    """从原图里取出底板色和字样（自动按亮度阈值抠图）。"""
    mask = luminance_mask(source)
    box = mask.getbbox()
    if box is None:
        raise SystemExit("源图里找不到亮的字形，检查一下是不是全黑")

    wordmark = source.crop(box)

    # 底板色 = 原图里出现最多的颜色（深色圆角方块）
    counts: dict[tuple[int, int, int, int], int] = {}
    width, height = source.size
    for y in range(0, height, 17):
        for x in range(0, width, 17):
            pixel = source.getpixel((x, y))
            counts[pixel] = counts.get(pixel, 0) + 1
    plate = max(counts.items(), key=lambda item: item[1])[0]

    return plate, wordmark


def step_downscale(image: Image.Image, size: int) -> Image.Image:
    """一半一半地缩，最后一步到目标尺寸。

    一步 1080 → 16 的双三次会把细笔画平均掉；按 1/2 逐级缩，每级只丢一半信息，
    笔画保留得明显更好。
    """
    current = image
    while current.width // 2 >= size:
        current = current.resize((current.width // 2, current.height // 2), Image.LANCZOS)
    if current.width != size:
        current = current.resize((size, size), Image.LANCZOS)
    return current


def plate_frame(plate: tuple[int, int, int, int], wordmark: Image.Image, size: int) -> Image.Image:
    """底板 + 撑满宽度的字样。用 8 倍超采样画，边缘才不会有锯齿。"""
    big = size * SUPERSAMPLE
    canvas = Image.new("RGBA", (big, big), (0, 0, 0, 0))

    shape = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    draw = ImageDraw.Draw(shape)
    radius = round(big * CORNER_RATIO)
    draw.rounded_rectangle((0, 0, big - 1, big - 1), radius=radius, fill=plate)
    canvas = Image.alpha_composite(canvas, shape)

    target_width = round(big * WORDMARK_FILL)
    scale = target_width / wordmark.width
    target_height = max(1, round(wordmark.height * scale))
    word = wordmark.resize((target_width, target_height), Image.LANCZOS)

    canvas.alpha_composite(word, ((big - target_width) // 2, (big - target_height) // 2))

    return canvas.resize((size, size), Image.LANCZOS)


def frame_for(
    source: Image.Image,
    size: int,
    plate: tuple[int, int, int, int],
    wordmark: Image.Image,
    plain: bool,
) -> Image.Image:
    if size in PLATE_SIZES and not plain:
        frame = plate_frame(plate, wordmark, size)
    else:
        frame = step_downscale(source, size)

    if size <= 24:
        frame = frame.filter(ImageFilter.UnsharpMask(radius=1.0, percent=110, threshold=0))

    return frame


def dib_bytes(image: Image.Image) -> bytes:
    """32bpp 的 BMP(DIB)：BITMAPINFOHEADER + 自下而上的 BGRA + 全 0 的 AND 掩码。"""
    width, height = image.size
    pixels = image.load()

    header = struct.pack(
        "<IiiHHIIiiII",
        40,                  # biSize
        width,
        height * 2,          # 高度写两倍：XOR 图 + AND 掩码
        1,                   # biPlanes
        32,                  # biBitCount
        0,                   # biCompression = BI_RGB
        width * height * 4,  # biSizeImage
        0, 0, 0, 0,
    )

    body = bytearray()
    for y in range(height - 1, -1, -1):
        for x in range(width):
            red, green, blue, alpha = pixels[x, y]
            body += bytes((blue, green, red, alpha))

    mask_row = ((width + 31) // 32) * 4
    body += bytes(mask_row * height)

    return header + bytes(body)


def png_bytes(image: Image.Image) -> bytes:
    buffer = io.BytesIO()
    image.save(buffer, format="PNG", optimize=True)
    return buffer.getvalue()


def main() -> int:
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    plain = "--plain" in sys.argv

    if len(args) < 2:
        print(__doc__)
        return 2

    source = Image.open(args[0]).convert("RGBA")
    target = args[1]

    plate, wordmark = plate_and_wordmark(source)

    frames = []
    for size in SIZES:
        image = frame_for(source, size, plate, wordmark, plain)
        frames.append((size, png_bytes(image) if size > 64 else dib_bytes(image)))
        image.close()

    offset = 6 + 16 * len(frames)
    directory = bytearray()
    for size, data in frames:
        value = 0 if size >= 256 else size
        directory += struct.pack("<BBBBHHII", value, value, 0, 0, 1, 32, len(data), offset)
        offset += len(data)

    out = bytearray(struct.pack("<HHH", 0, 1, len(frames)))
    out += directory
    for _, data in frames:
        out += data

    with open(target, "wb") as handle:
        handle.write(out)

    mode = "全部原图" if plain else "小尺寸放大字号"
    print(f"已写出 {target}：{len(frames)} 帧 → {' / '.join(str(s) for s in SIZES)}（{mode}）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
