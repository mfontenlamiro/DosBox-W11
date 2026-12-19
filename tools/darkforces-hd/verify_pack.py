"""Checks an HD pack the way The Force Engine reads it: sizes, cell counts and orientation.

For each HD file the atlas TFE would build is reconstructed with TFE's own indexing
(rtexture.cpp bitmap_loadHD + texturePacker.cpp copyHdTrueColorTexture / packNodeCell),
reduced to the original size and compared with the atlas TFE builds from the 8-bit image.
A wrong orientation or size shows up as a large difference.
"""
import json
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gamedata  # noqa: E402
import jedi  # noqa: E402


def atlas8(idx_colmajor, w, h, colours):
    """TFE 8-bit -> true colour: output[y][x] = pal[image[x*h + y]]."""
    img = np.frombuffer(idx_colmajor, np.uint8).reshape(w, h).T  # [y][x], y from the bottom
    return np.array(colours, np.float32)[img], img != 0


def atlas_tex_hd(raw, w, h, frame):
    """bitmap_loadHD flips rows: dst[y] = src[h-1-y]; packer reads dst[y*w + x]."""
    W, H = w * 2, h * 2
    src = np.frombuffer(raw, np.uint8)[frame * W * H * 4:(frame + 1) * W * H * 4].reshape(H, W, 4)
    return src[::-1].astype(np.float32)


def atlas_cell_hd(data, w, h):
    """packNodeCell: output(x, y) = hd[(h-1-y)*w + (w-1-x)]."""
    W, H = w * 2, h * 2
    hd = np.frombuffer(data, np.uint8).reshape(H, W, 4)
    return hd[::-1, ::-1].astype(np.float32)


def reduce2(a):
    return (a[0::2, 0::2] + a[1::2, 0::2] + a[0::2, 1::2] + a[1::2, 1::2]) / 4


def compare(hd_atlas, colours8, mask8):
    small = reduce2(hd_atlas)
    m = mask8 & (reduce2((hd_atlas[:, :, 3] > 0).astype(np.float32)[:, :, None])[:, :, 0] > 0.99)
    if m.sum() < 4:
        return 0.0
    return float(np.abs(small[:, :, :3] - colours8)[m].mean())


def main():
    game_dir, gob = sys.argv[1], sys.argv[2]
    game = gamedata.Game(game_dir)
    pack = jedi.read_gob(gob)
    conf = {}
    mod_gob = os.path.join(os.path.dirname(gob), "Mods", "DarkForcesHD", "DFHD.GOB")
    if "MOD_CONF.TXT" in pack:
        conf = json.loads(pack["MOD_CONF.TXT"])
    elif os.path.exists(mod_gob):
        conf = json.loads(jedi.read_gob(mod_gob)["MOD_CONF.TXT"])
    errors, worst = [], []
    for name, data in pack.items():
        ext = name.rsplit(".", 1)[1]
        base = name.rsplit(".", 1)[0]
        if ext == "RAW":
            bm = base + ".BM"
            frames, _, _ = jedi.read_bm(game.files[bm])
            f0 = frames[0]
            if len(data) != f0.w * f0.h * 16 * len(frames):
                errors.append(f"{name}: size {len(data)} != {f0.w * f0.h * 16 * len(frames)}")
                continue
            # Colours: pick a level that does not ignore it.
            lv = next((l for l in game.levels if bm in game.levels[l]["tex"]
                       and bm not in conf.get(l + ".LEV", {}).get("BM", [])), "SECBASE")
            for i, f in enumerate(frames):
                c8, m8 = atlas8(f.image, f.w, f.h, game.colours(lv))
                worst.append((compare(atlas_tex_hd(data, f.w, f.h, i), c8, m8), name))
        elif ext in ("FXX", "WXX"):
            src = game.files[base + (".FME" if ext == "FXX" else ".WAX")]
            cells = [jedi.fme_cell(src)] if ext == "FXX" else jedi.wax_cells(src)
            (count,) = struct.unpack_from("<i", data)
            sizes = struct.unpack_from(f"<{count}I", data, 4)
            if count != len(cells) or any(s != c[0] * c[1] * 4 for s, c in zip(sizes, cells)):
                errors.append(f"{name}: cell count/sizes do not match")
                continue
            kind = "FME" if ext == "FXX" else "WAX"
            lv = next((l for l in game.levels if base + "." + kind
                       not in conf.get(l + ".LEV", {}).get(kind, [])), "SECBASE")
            off = 4 + 4 * count
            for (sx, sy, pix), s in zip(cells, sizes):
                c8, m8 = atlas8(pix, sx, sy, game.colours(lv))
                worst.append((compare(atlas_cell_hd(data[off:off + s * 4], sx, sy), c8, m8), name))
                off += s * 4
    worst.sort(reverse=True)
    print(f"{len(pack)} files, {len(errors)} errors")
    for e in errors[:20]:
        print("  ", e)
    diffs = np.array([w for w, _ in worst]) if worst else np.zeros(1)
    print(f"mean colour difference after reducing to original size: avg {diffs.mean():.1f}, "
          f"max {diffs.max():.1f} (0-255 scale)")
    print("largest:", [(round(w, 1), n) for w, n in worst[:8]])
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
