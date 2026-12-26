"""Makes the program's icon from the pictures exported from Figma. Needs Pillow. Run it in this folder.

An exe has one icon, so the program uses the dark one. The light one is written beside this script.
"""
from io import BytesIO
from struct import pack
from PIL import Image

SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]

def draw(theme, size):
    # The version with thicker lines stays clear at the small sizes.
    name = "small" if size <= 40 else "icon"
    return Image.open(f"{name}-{theme}-1024.png").convert("RGBA").resize((size, size), Image.LANCZOS)

def png(picture):
    data = BytesIO()
    picture.save(data, "PNG")
    return data.getvalue()

def bitmap(picture):
    """The uncompressed form, which every Windows program can read at the small sizes."""
    size = picture.width
    pixels = picture.transpose(Image.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    mask = bytes((size + 31) // 32 * 4 * size)
    return pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(pixels), 0, 0, 0, 0) + pixels + mask

def write(theme, path):
    images = [png(draw(theme, size)) if size == 256 else bitmap(draw(theme, size)) for size in SIZES]
    offset = 6 + 16 * len(SIZES)
    with open(path, "wb") as ico:
        ico.write(pack("<HHH", 0, 1, len(SIZES)))
        for size, data in zip(SIZES, images):
            ico.write(pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset))
            offset += len(data)
        for data in images:
            ico.write(data)

write("dark", "../src/EmAudio.ico")
write("light", "EmAudio-light.ico")
