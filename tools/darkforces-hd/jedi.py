"""Readers for Dark Forces (Jedi engine) data files: GOB, BM, PAL, CMP, LEV, WAX, FME."""
import struct


def read_gob(path):
    """Return {NAME: bytes} for every file in a GOB archive."""
    data = open(path, "rb").read()
    if data[:4] != b"GOB\x0a":
        raise ValueError(f"{path} is not a GOB file")
    (index,) = struct.unpack_from("<I", data, 4)
    (count,) = struct.unpack_from("<I", data, index)
    files = {}
    for i in range(count):
        off, size, name = struct.unpack_from("<II13s", data, index + 4 + i * 21)
        name = name.split(b"\0", 1)[0].decode("ascii").upper()
        files[name] = data[off:off + size]
    return files


def read_pal(data):
    """256 VGA colours (6-bit) -> list of (r, g, b) 8-bit."""
    return [tuple(min(255, (c * 255 + 31) // 63) for c in data[i * 3:i * 3 + 3]) for i in range(256)]


def read_cmp(data):
    """32 light levels x 256 entries."""
    return [data[l * 256:(l + 1) * 256] for l in range(32)]


def _rle_column(src, pos, height, kind):
    """kind 1 = RLE (run of one colour), kind 2 = RLE0 (run of transparent pixels)."""
    out = bytearray()
    while len(out) < height:
        n = src[pos]; pos += 1
        if n & 0x80:
            n &= 0x7f
            if kind == 1:
                out += bytes([src[pos]]) * n; pos += 1
            else:
                out += bytes(n)
        else:
            out += src[pos:pos + n]; pos += n
    return bytes(out[:height])


class Bitmap:
    """One BM image, stored column-major (image[x*h + y], y=0 is the bottom row)."""
    def __init__(self, w, h, flags, image):
        self.w, self.h, self.flags, self.image = w, h, flags, image


def read_bm(data):
    """Return (frames, frame_rate, animated). Animated BMs give one Bitmap per frame."""
    if data[:4] != b"BM \x1e":
        raise ValueError("not a BM")
    w, h, uvw, uvh, flags, logy, comp, dsize = struct.unpack_from("<HHhhBBhi", data, 4)
    body = data[32:]
    if uvw == -2:
        # Multiple BM (animated). uvh = frame count.
        count = uvh
        rate = body[0]
        offs = struct.unpack_from(f"<{count}I", body, 2)
        base = 2
        frames = []
        for o in offs:
            p = base + o
            fw, fh = struct.unpack_from("<HH", body, p)
            fflags = body[p + 0x18]
            img = body[p + 0x1c:p + 0x1c + fw * fh]
            img = img + bytes(fw * fh - len(img))
            frames.append(Bitmap(fw, fh, fflags, img))
        return frames, rate, True
    if comp:
        columns = struct.unpack_from(f"<{w}I", data, 32 + dsize)
        img = b"".join(_rle_column(body, c, h, comp) for c in columns)
    else:
        img = body[:w * h]
    return [Bitmap(w, h, flags, img)], 0, False


def lev_info(text):
    """Return (palette name, [texture names]) from a .LEV file."""
    pal, tex = None, []
    for line in text.decode("latin-1").splitlines():
        t = line.strip().split()
        if not t:
            continue
        if t[0].upper() == "PALETTE":
            pal = t[1].upper()
        elif t[0].upper() == "TEXTURE:":
            tex.append(t[1].upper())
    return pal, tex


def o_info(text):
    """Sprites (WAX) and frames (FME) listed in a level's .O file."""
    wax, fme = [], []
    for line in text.decode("latin-1").splitlines():
        t = line.strip().split()
        if len(t) >= 2 and t[0].upper() in ("SPR:", "SPRITE:"):
            wax.append(t[1].upper())
        elif len(t) >= 2 and t[0].upper() in ("FME:", "FRAME:"):
            fme.append(t[1].upper())
    return wax, fme


# ---- Sprites -----------------------------------------------------------------
# WAX: header 32 bytes + 32 action offsets; action: 16 bytes + 32 view offsets;
# view: 16 bytes + 32 frame offsets; frame: 24 bytes (offsetX, offsetY, flip, cellOffset, ...);
# cell: sizeX, sizeY, compressed, dataSize, columnOffset, pad (24 bytes).

def read_cell(data, cell_off):
    sx, sy, comp, dsize, coloff = struct.unpack_from("<iiiii", data, cell_off)
    cols = []
    if comp == 1:
        offs = struct.unpack_from(f"<{sx}I", data, cell_off + 24)
        for o in offs:
            cols.append(_rle_column(data, cell_off + o, sy, 2))
    else:
        base = cell_off + 24
        for x in range(sx):
            cols.append(data[base + x * sy: base + (x + 1) * sy])
    return sx, sy, b"".join(cols)


def fme_cell(data):
    """FME: frame header (24 bytes) then the cell."""
    (cell_off,) = struct.unpack_from("<i", data, 12)
    return read_cell(data, cell_off)


def wax_cells(data):
    """Unique cells of a WAX in the order TFE numbers them (s_cellOffsets)."""
    anims = struct.unpack_from("<32i", data, 32)
    cells, seen = [], set()
    for a in anims:
        if not a:
            break
        views = struct.unpack_from("<32i", data, a + 28)
        for v in views:
            frames = struct.unpack_from("<32i", data, v + 16)
            for f in frames:
                if not f:
                    break
                (c,) = struct.unpack_from("<i", data, f + 12)
                if c and c not in seen:
                    seen.add(c)
                    cells.append(c)
    return [read_cell(data, c) for c in cells]
