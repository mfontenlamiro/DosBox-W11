"""Real-ESRGAN (ncnn, CPU) upscaling helpers. Images are numpy float32 arrays HxWx3 in 0..1."""
import numpy as np
import ncnn
from PIL import Image


class ESRGAN:
    def __init__(self, param, model, threads=4):
        self.net = ncnn.Net()
        self.net.opt.use_vulkan_compute = False
        self.net.opt.num_threads = threads
        self.net.load_param(param)
        self.net.load_model(model)

    def x4(self, img, tile=160, overlap=16):
        """HxWx3 float -> 4Hx4Wx3 float. Large images go through in overlapping tiles
        (memory grows with 64 feature maps at 4x size)."""
        h, w, _ = img.shape
        if h <= tile and w <= tile:
            return self._x4(img)
        out = np.zeros((h * 4, w * 4, 3), np.float32)
        step = tile - 2 * overlap
        for y0 in range(0, h, step):
            for x0 in range(0, w, step):
                ya, xa = max(0, y0 - overlap), max(0, x0 - overlap)
                yb, xb = min(h, y0 + step + overlap), min(w, x0 + step + overlap)
                part = self._x4(img[ya:yb, xa:xb])
                y1, x1 = min(h, y0 + step), min(w, x0 + step)
                out[y0 * 4:y1 * 4, x0 * 4:x1 * 4] = part[(y0 - ya) * 4:(y1 - ya) * 4, (x0 - xa) * 4:(x1 - xa) * 4]
        return out

    def _x4(self, img):
        h, w, _ = img.shape
        chw = np.ascontiguousarray(img.transpose(2, 0, 1).astype(np.float32))
        ex = self.net.create_extractor()
        ex.input("data", ncnn.Mat(chw))
        _, out = ex.extract("output")
        out = np.array(out).reshape(3, h * 4, w * 4).transpose(1, 2, 0)
        return np.clip(out, 0.0, 1.0)


def resize(img, w, h, method=Image.LANCZOS):
    """Resize a float HxWxC image with PIL, per channel."""
    chans = []
    for c in range(img.shape[2]):
        im = Image.fromarray(img[:, :, c].astype(np.float32), mode="F")
        chans.append(np.asarray(im.resize((w, h), method), dtype=np.float32))
    return np.clip(np.stack(chans, axis=2), 0.0, 1.0)


def bleed(rgb, mask, iterations=64):
    """Fill pixels where mask is False with the average of nearby opaque pixels,
    so the upscaler does not drag black into the edges of see-through areas."""
    rgb = rgb.copy()
    known = mask.copy()
    if not known.any():
        return rgb
    for _ in range(iterations):
        if known.all():
            break
        acc = np.zeros_like(rgb)
        cnt = np.zeros(known.shape, np.float32)
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (-1, 1), (1, -1), (1, 1)):
            k = np.roll(np.roll(known, dy, 0), dx, 1)
            c = np.roll(np.roll(rgb, dy, 0), dx, 1)
            acc += c * k[:, :, None]
            cnt += k
        new = (~known) & (cnt > 0)
        rgb[new] = acc[new] / cnt[new][:, None]
        known = known | new
    return rgb


def upscale2x(net, rgb, tile, pad=8):
    """Upscale HxWx3 to 2Hx2Wx3: Real-ESRGAN x4 then a Lanczos reduction to x2.
    tile=True wraps the borders (repeating wall textures stay seamless)."""
    h, w, _ = rgb.shape
    py, px = min(pad, h), min(pad, w)
    mode = "wrap" if tile else "edge"
    padded = np.pad(rgb, ((py, py), (px, px), (0, 0)), mode=mode)
    big = net.x4(padded)
    big = big[py * 4:(py + h) * 4, px * 4:(px + w) * 4]
    return resize(big, w * 2, h * 2)
