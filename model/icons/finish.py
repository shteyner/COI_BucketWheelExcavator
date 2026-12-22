"""Icon drafts (1024, transparent) -> 256x256 game icons with the dark outline of the vanilla ones.

finish.py sheet <kind> <folder>   contact sheet of all drafts of that kind on the toolbar's grey
finish.py one <draft.png> <out>   one finished icon
"""
import glob
import os
import sys

from PIL import Image, ImageChops, ImageEnhance, ImageFilter


def finish(path, size=256, margin=5, outline=3, gain=1.12):
    im = Image.open(path).convert("RGBA")
    im = im.crop(im.getchannel("A").point(lambda a: 255 if a > 8 else 0).getbbox())
    k = (size - 2 * margin) / max(im.size)
    w, h = (max(1, round(s * k)) for s in im.size)
    # premultiplied, so that the edges do not pick up the black of the empty background
    im = im.convert("RGBa").resize((w, h), Image.LANCZOS).convert("RGBA")
    alpha = im.getchannel("A")
    rgb = ImageEnhance.Contrast(ImageEnhance.Brightness(im.convert("RGB")).enhance(gain)).enhance(1.08)
    rgb = rgb.filter(ImageFilter.UnsharpMask(0.8, 70, 0))
    icon = Image.new("RGBA", (size, size))
    icon.paste(Image.merge("RGBA", (*rgb.split(), alpha)), ((size - w) // 2, (size - h) // 2))
    solid = icon.getchannel("A")
    edge = solid.point(lambda a: 255 if a > 90 else 0).filter(ImageFilter.MaxFilter(2 * outline + 1))
    edge = edge.filter(ImageFilter.GaussianBlur(0.8))
    back = Image.merge("RGBA", (*Image.new("RGB", icon.size, (8, 8, 8)).split(), ImageChops.lighter(edge, solid)))
    return Image.alpha_composite(back, icon)


if sys.argv[1] == "sheet":
    files = sorted(glob.glob(os.path.join(sys.argv[3], "drafts", sys.argv[2] + "_*.png")))
    sheet = Image.new("RGB", (4 * 330, 350 * ((len(files) + 3) // 4)), (62, 71, 80))
    for i, f in enumerate(files):
        icon = finish(f).resize((320, 320), Image.LANCZOS)
        sheet.paste(icon, (i % 4 * 330 + 5, i // 4 * 350 + 5), icon)
        print(i, os.path.basename(f))
    sheet.save(os.path.join(sys.argv[3], "sheet_%s.png" % sys.argv[2]))
else:
    finish(sys.argv[2]).save(sys.argv[3])
    print("saved", sys.argv[3])
