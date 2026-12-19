"""Builds an HD texture and sprite pack for STAR WARS: Dark Forces, to play with The Force Engine.

Every wall, floor, sign and sprite of your own copy of the game is upscaled 2x (the size TFE's HD
asset support takes) with Real-ESRGAN, and written as a TFE mod: a GOB with the HD files plus a
MOD_CONF.txt that keeps the original image in the few levels whose palette colours an asset
differently from the HD version.

Usage:
    python build_pack.py <game folder with DARK.GOB> <output folder> --models <realesrgan models dir>
"""
import argparse
import json
import os
import struct
import sys
import time

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import convert  # noqa: E402
import gamedata  # noqa: E402
import jedi  # noqa: E402
import upscale  # noqa: E402

OPACITY_TRANS = 0x08
# A colour counts as changed between two levels above this |dR|+|dG|+|dB|.
SAME_COLOUR = 30
# Two levels show an image alike if the average change over its pixels is at most MAX_MEAN_DIFF
# and at most MAX_CHANGED of its pixels change noticeably.
MAX_MEAN_DIFF = 12
MAX_CHANGED = 0.04
MOD_NAME = "DFHD"


def pixel_counts(images):
    """How many pixels use each palette index (index 0, see-through, not counted)."""
    counts = np.zeros(256, np.int64)
    for im in images:
        counts += np.bincount(np.frombuffer(im, np.uint8), minlength=256)
    counts[0] = 0
    return counts


def same_look(a, b, counts):
    """Two levels show an image the same way if its pixels change little on average and only a
    few pixels change noticeably (a lamp or a blinking light in another colour is fine)."""
    total = counts.sum()
    if total == 0:
        return True
    diff = np.abs(a - b).sum(axis=1)
    mean = (diff * counts).sum() / total
    changed = counts[diff > SAME_COLOUR].sum() / total
    return mean <= MAX_MEAN_DIFF and changed <= MAX_CHANGED


def choose_palette(game, candidates, counts, cache):
    """Pick the level whose colours most other candidate levels share.
    Returns (reference level, levels that show the asset differently)."""
    if not candidates:
        candidates = list(game.levels)
    best, best_agree = None, []
    for lv in candidates:
        agree = [o for o in candidates if same_look(cache[lv], cache[o], counts)]
        if len(agree) > len(best_agree):
            best, best_agree = lv, agree
    return best, [lv for lv in candidates if lv not in best_agree]


class Upscaler:
    def __init__(self, models, blend):
        self.net = upscale.ESRGAN(os.path.join(models, "realesrgan-x4plus.param"),
                                  os.path.join(models, "realesrgan-x4plus.bin"))
        self.blend = blend

    def colour(self, rgb, tile):
        hd = upscale.upscale2x(self.net, rgb, tile)
        if self.blend > 0:
            h, w, _ = rgb.shape
            soft = upscale.resize(rgb, w * 2, h * 2, Image.BICUBIC)
            hd = hd * (1 - self.blend) + soft * self.blend
        return hd

    def mask(self, mask, tile):
        """Smooth, clean outline for see-through pixels: upscale the mask itself, then threshold."""
        m = np.repeat(mask.astype(np.float32)[:, :, None], 3, axis=2)
        h, w = mask.shape
        pad = 8
        py, px = min(pad, h), min(pad, w)
        if tile:
            padded = np.pad(m, ((py, py), (px, px), (0, 0)), mode="wrap")
        else:
            padded = np.pad(m, ((py, py), (px, px), (0, 0)), mode="constant")
        big = self.net.x4(padded)[py * 4:(py + h) * 4, px * 4:(px + w) * 4]
        small = upscale.resize(big, w * 2, h * 2).mean(axis=2)
        return small >= 0.5

    def image(self, idx, colours, tile, see_through_black):
        """Top-down palette indices -> 2x RGBA uint8 in TFE's HD encoding
        (alpha 0 = see-through, 255 = normal, 128 = fullbright)."""
        h, w = idx.shape
        pal = np.array(colours, np.float32) / 255.0
        rgb = pal[idx]
        opaque = idx != 0
        emissive = (idx > 0) & (idx < 32)
        if not opaque.all():
            rgb = upscale.bleed(rgb, opaque)
        hd = self.colour(rgb, tile)
        out = np.zeros((h * 2, w * 2, 4), np.uint8)
        out[:, :, :3] = np.clip(hd * 255 + 0.5, 0, 255).astype(np.uint8)
        if opaque.all():
            alpha = np.ones((h * 2, w * 2), bool)
        elif not opaque.any():
            alpha = np.zeros((h * 2, w * 2), bool)
        else:
            alpha = self.mask(opaque, tile)
        em2 = np.repeat(np.repeat(emissive, 2, 0), 2, 1)
        out[:, :, 3] = np.where(alpha, np.where(em2, 128, 255), 0)
        if see_through_black:
            out[~alpha, :3] = 0
        return out


def write_gob(path, files):
    names = sorted(files)
    with open(path, "wb") as f:
        f.write(b"GOB\x0a" + b"\0\0\0\0")
        entries = []
        for n in names:
            entries.append((f.tell(), len(files[n]), n))
            f.write(files[n])
        index = f.tell()
        f.write(struct.pack("<I", len(entries)))
        for off, size, n in entries:
            f.write(struct.pack("<II13s", off, size, n.encode("ascii")))
        f.seek(4)
        f.write(struct.pack("<I", index))


MOD_TEXT = """Dark Forces HD

HD textures and sprites made from your own copy of Dark Forces: every wall, floor, sign,
enemy and item upscaled 2x with Real-ESRGAN. Graphics only: levels, enemies and gameplay
are the original ones.

The HD images are in enhanced.gob, next to DARK.GOB. This mod only adds per-level colour
fixes: in the few levels whose palette colours an image differently, the original image
is kept so the level looks as intended.
"""


SHOWCASE = ("STORMFIN.WAX", "OFFCFIN.WAX", "COMMANDO.WAX", "PHASE1.WAX")


def poster(showcase, path):
    """Mod poster for TFE's Mods menu, made from a few of the HD sprites (top-down RGBA)."""
    from PIL import ImageDraw, ImageFont
    W, H = 640, 400
    img = Image.new("RGB", (W, H), (12, 14, 20))
    slot = W // max(1, len(showcase))
    for i, rgba in enumerate(showcase):
        sprite = Image.fromarray(rgba, "RGBA")
        scale = min((slot - 16) / sprite.width, 290 / sprite.height)
        sprite = sprite.resize((max(1, int(sprite.width * scale)), max(1, int(sprite.height * scale))),
                               Image.LANCZOS)
        img.paste(sprite, (i * slot + (slot - sprite.width) // 2, H - 10 - sprite.height), sprite)
    d = ImageDraw.Draw(img)
    try:
        font = ImageFont.truetype("DejaVuSans-Bold.ttf", 44)
    except OSError:
        font = ImageFont.load_default()
    d.text((W // 2, 40), "DARK FORCES HD", fill=(255, 214, 60), font=font, anchor="mm")
    img.save(path, quality=92)


def package(out, files, conf, showcase=()):
    """enhanced.gob (all HD images, loaded by TFE on its own) + Mods/DarkForcesHD (colour fixes)."""
    os.makedirs(out, exist_ok=True)
    write_gob(os.path.join(out, "enhanced.gob"), files)
    mod = os.path.join(out, "Mods", "DarkForcesHD")
    os.makedirs(mod, exist_ok=True)
    write_gob(os.path.join(mod, MOD_NAME + ".GOB"), {
        "MOD_CONF.TXT": json.dumps(conf, indent=2).encode(),
    })
    with open(os.path.join(mod, MOD_NAME + ".txt"), "w", newline="\r\n") as f:
        f.write(MOD_TEXT)
    poster(showcase, os.path.join(mod, MOD_NAME + ".jpg"))


def hd_name(name, ext):
    return name.rsplit(".", 1)[0] + "." + ext


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("game")
    ap.add_argument("out")
    ap.add_argument("--models", required=True, help="folder with realesrgan-x4plus.param/.bin (ncnn)")
    ap.add_argument("--blend", type=float, default=0.15, help="share of the plain bicubic image mixed in")
    ap.add_argument("--only", help="comma separated asset names, for testing")
    args = ap.parse_args()

    game = gamedata.Game(args.game)
    up = Upscaler(args.models, args.blend)
    only = set(args.only.upper().split(",")) if args.only else None
    cache = {lv: np.array(game.colours(lv), np.int32) for lv in game.levels}
    files = {}
    ignore = {lv: {"BM": [], "FME": [], "WAX": []} for lv in game.levels}
    showcase = []
    stats = {"BM": 0, "FME": 0, "WAX": 0, "skipped": []}

    cache_dir = os.path.join(args.out, "cache")
    os.makedirs(cache_dir, exist_ok=True)

    def cached(key, make):
        path = os.path.join(cache_dir, key)
        if os.path.exists(path):
            with open(path, "rb") as f:
                return f.read()
        data = make()
        with open(path + ".tmp", "wb") as f:
            f.write(data)
        os.replace(path + ".tmp", path)
        return data

    tex_levels = {}
    for lv, L in game.levels.items():
        for t in L["tex"]:
            tex_levels.setdefault(t, []).append(lv)

    t0 = time.time()
    bms = sorted(n for n in game.textures if n.endswith(".BM"))
    for i, name in enumerate(bms):
        if only and name not in only:
            continue
        frames, _, animated = jedi.read_bm(game.textures[name])
        f0 = frames[0]
        if f0.w * f0.h <= 4 or any((f.w, f.h) != (f0.w, f0.h) for f in frames):
            stats["skipped"].append(name)
            continue
        ref, odd = choose_palette(game, tex_levels.get(name, ["SECBASE"]),
                                  pixel_counts(f.image for f in frames), cache)
        colours = game.colours(ref)

        def make_raw():
            data = b""
            for f in frames:
                idx = np.frombuffer(f.image, np.uint8).reshape(f.w, f.h).T[::-1]
                rgba = up.image(idx, colours, tile=True, see_through_black=not (f.flags & OPACITY_TRANS))
                data += convert.raw_bytes(rgba)
            return data
        files[hd_name(name, "RAW")] = cached(f"{hd_name(name, 'RAW')}.{ref}", make_raw)
        for lv in odd:
            ignore[lv]["BM"].append(name)
        stats["BM"] += 1
        if i % 25 == 0:
            print(f"  textures {i}/{len(bms)}  {time.time() - t0:.0f}s", flush=True)

    for name in sorted(game.sprites):
        if only and name not in only:
            continue
        data = game.sprites[name]
        if name.endswith(".FME"):
            cells = [jedi.fme_cell(data)]
        elif name.endswith(".WAX"):
            cells = jedi.wax_cells(data)
        else:
            continue
        if not cells:
            continue
        ref, odd = choose_palette(game, list(game.levels), pixel_counts(c[2] for c in cells), cache)
        colours = game.colours(ref)
        ext = "FXX" if name.endswith(".FME") else "WXX"

        def make_cells():
            sizes, blobs = [], []
            for sx, sy, pix in cells:
                idx = convert.cell_to_index(sx, sy, pix)
                rgba = up.image(idx, colours, tile=False, see_through_black=False)
                sizes.append(sx * sy * 4)
                blobs.append(convert.cell_hd_bytes(rgba))
            return struct.pack(f"<i{len(sizes)}I", len(sizes), *sizes) + b"".join(blobs)
        data_hd = cached(f"{hd_name(name, ext)}.{ref}", make_cells)
        files[hd_name(name, ext)] = data_hd
        if name in SHOWCASE:
            sx, sy, _ = cells[0]
            first = np.frombuffer(data_hd, np.uint8, sx * sy * 16, 4 + 4 * len(cells))
            showcase.append(first.reshape(sy * 2, sx * 2, 4)[:, ::-1].copy())
        kind = "FME" if ext == "FXX" else "WAX"
        for lv in odd:
            ignore[lv][kind].append(name)
        stats[kind] += 1
        print(f"  sprite {name} ({len(cells)} cells)  {time.time() - t0:.0f}s", flush=True)

    conf = {"TFE_VERSION": 1}
    for lv in game.levels:
        lists = {k: v for k, v in ignore[lv].items() if v}
        if lists:
            conf[lv + ".LEV"] = lists
    package(args.out, files, conf, showcase)
    print(json.dumps({k: (v if k != "skipped" else len(v)) for k, v in stats.items()}),
          f"ignore entries: {sum(len(x) for d in ignore.values() for x in d.values())}",
          f"{time.time() - t0:.0f}s")


if __name__ == "__main__":
    main()
