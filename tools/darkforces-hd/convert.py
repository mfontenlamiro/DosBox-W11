"""Converts Jedi engine images to/from RGBA arrays in the layout TFE expects."""
import numpy as np


def bm_to_rgba(bm, colours, transparent):
    """BM (column-major, bottom-up) -> top-down HxWx4 uint8 plus emissive mask.
    Mirrors TFE's 8-bit to true-colour conversion: index 0 is see-through, 1..31 fullbright."""
    idx = np.frombuffer(bm.image, np.uint8).reshape(bm.w, bm.h).T[::-1]  # rows top-down
    return indexed_to_rgba(idx, colours, transparent)


def indexed_to_rgba(idx, colours, transparent):
    pal = np.array(colours, np.uint8)
    rgb = pal[idx]
    alpha = np.where(idx == 0, 0, 255).astype(np.uint8) if transparent else np.full(idx.shape, 255, np.uint8)
    if not transparent:
        rgb[idx == 0] = 0
    emissive = (idx > 0) & (idx < 32)
    return np.dstack([rgb, alpha]), emissive


def raw_bytes(rgba):
    """HD texture (.RAW): RGBA rows top to bottom (TFE flips them on load)."""
    return np.ascontiguousarray(rgba, np.uint8).tobytes()


def cell_to_index(sx, sy, pixels):
    """WAX/FME cell (column-major, column byte 0 is the bottom) -> top-down HxW indices."""
    return np.frombuffer(pixels, np.uint8).reshape(sx, sy).T[::-1]


def cell_hd_bytes(rgba):
    """HD sprite cell data. TFE reads hd[(h-1-y)*w + (w-1-x)] for atlas texel (x, y),
    where atlas x is the column and y counts from the bottom. With rows top-down that means
    row r = h-1-y is stored as-is, and each row is mirrored."""
    return np.ascontiguousarray(rgba[:, ::-1], np.uint8).tobytes()
