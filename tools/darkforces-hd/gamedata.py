"""Loads a Dark Forces installation and works out which palette each asset is seen with."""
import os
import jedi

LEVELS = ["SECBASE", "TALAY", "SEWERS", "TESTBASE", "GROMAS", "DTENTION", "RAMSHED", "ROBOTICS",
          "NARSHADA", "JABSHIP", "IMPCITY", "FUELSTAT", "EXECUTOR", "ARC"]


def find(folder, name):
    for f in os.listdir(folder):
        if f.lower() == name.lower():
            return os.path.join(folder, f)
    raise FileNotFoundError(f"{name} not found in {folder}")


class Game:
    def __init__(self, folder):
        self.dark = jedi.read_gob(find(folder, "DARK.GOB"))
        self.textures = jedi.read_gob(find(folder, "TEXTURES.GOB"))
        self.sprites = jedi.read_gob(find(folder, "SPRITES.GOB"))
        allf = {**self.textures, **self.sprites, **self.dark}
        self.files = allf
        self.levels = {}
        for lev in LEVELS:
            pal_name, tex = jedi.lev_info(allf[lev + ".LEV"])
            pal = jedi.read_pal(allf[pal_name])
            cmp_data = allf.get(lev + ".CMP") or allf.get("DEFAULT.CMP")
            cmp = jedi.read_cmp(cmp_data)
            wax, fme = jedi.o_info(allf[lev + ".O"]) if lev + ".O" in allf else ([], [])
            self.levels[lev] = dict(pal=pal, cmp=cmp, tex=tex, wax=wax, fme=fme)

    def colours(self, level, fullbright=False):
        """Return 256 RGB colours as the GPU renderer bakes them (light level 31)."""
        L = self.levels[level]
        pal, remap = L["pal"], L["cmp"][31]
        if fullbright:
            return list(pal)
        return [pal[i] if i < 32 else pal[remap[i]] for i in range(256)]
