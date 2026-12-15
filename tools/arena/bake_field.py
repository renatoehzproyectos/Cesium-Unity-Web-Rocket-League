#!/usr/bin/env python3
"""
Bakes the Beckwith Park pitch (grass + team paint + wear + floor light map) seen from straight above by running the recovered original
pixel shader (RocketGym: recovered-field-shaders.js, fieldShader23) on a grid of world positions with numpy.

The GLSL is converted line by line to Python: every `rN.swz = (expr).swz;` statement becomes a numpy operation on vec4 columns.
Only the view dependent parts are dropped (parallax, sky reflection): the view vector is straight down.

usage: bake_field.py <RocketGym checkout> <out.png>
"""
import json, os, re, sys
import numpy as np
from PIL import Image


class V:
    """A GLSL vecN per pixel: float32 array of shape (n, N)."""
    __slots__ = ('d',)
    def __init__(self, d): self.d = d
    @staticmethod
    def const(*vals): return V(np.array(vals, np.float32).reshape(len(vals), 1))
    def __getattr__(self, name):
        if name == 'd' or set(name) - set('xyzw'): raise AttributeError(name)
        idx = ['xyzw'.index(c) for c in name]
        return V(self.d[idx])
    def __setattr__(self, name, value):
        if name == 'd': object.__setattr__(self, 'd', value); return
        idx = ['xyzw'.index(c) for c in name]
        v = value.d if isinstance(value, V) else np.float32(value)
        if isinstance(value, V) and v.shape[0] != len(idx): raise ValueError('component count mismatch for .%s' % name)
        d = self.d
        if d.shape[1] == 1 and isinstance(value, V) and v.shape[1] > 1:
            d = np.repeat(d, v.shape[1], axis=1); object.__setattr__(self, 'd', d)
        for k, i in enumerate(idx): d[i] = v[k] if isinstance(value, V) else v
    def _b(self, o): return o.d if isinstance(o, V) else np.float32(o)
    def __add__(s, o): return V(s.d + s._b(o))
    __radd__ = __add__
    def __sub__(s, o): return V(s.d - s._b(o))
    def __rsub__(s, o): return V(s._b(o) - s.d)
    def __mul__(s, o): return V(s.d * s._b(o))
    __rmul__ = __mul__
    def __neg__(s): return V(-s.d)


N = 0          # pixels in the current chunk
def V4(*a):
    if len(a) == 1 and isinstance(a[0], V):                      # vec4(dot(..)) : scalar -> 4 components
        return V(np.repeat(a[0].d[:1], 4, axis=0))
    if len(a) == 1: return V.const(a[0], a[0], a[0], a[0])
    return V.const(*a)
def vec4z(): return V(np.zeros((4, N), np.float32))
def clamp(v, lo, hi): return V(np.clip(v.d, lo, hi))
def vmin(a, b): return V(np.minimum(a.d, a._b(b)))
def vmax(a, b): return V(np.maximum(a.d, a._b(b)))
def dot(a, b): return V(np.sum(a.d * b.d, axis=0, keepdims=True))
def inversesqrt(v): return V(1.0 / np.sqrt(v.d))
def vabs(v): return V(np.abs(v.d))


def srgb_to_lin(a): return np.where(a <= 0.04045, a / 12.92, ((a + 0.055) / 1.055) ** 2.4)
def lin_to_srgb(a):
    a = np.clip(a, 0, 1)
    return np.where(a <= 0.0031308, a * 12.92, 1.055 * a ** (1 / 2.4) - 0.055)


class Tex:
    def __init__(self, path, srgb, mirror=False):
        im = np.asarray(Image.open(path).convert('RGBA'), np.float32) / 255.0
        if srgb: im[..., :3] = srgb_to_lin(im[..., :3])
        self.im = im; self.h, self.w = im.shape[:2]; self.mirror = mirror
    def _wrap(self, i, n):
        if self.mirror:
            i = np.mod(i, 2 * n); return np.where(i >= n, 2 * n - 1 - i, i)
        return np.mod(i, n)
    def sample(self, u, v):
        x = u * self.w - 0.5; y = v * self.h - 0.5
        x0 = np.floor(x).astype(np.int64); y0 = np.floor(y).astype(np.int64)
        fx = (x - x0)[:, None]; fy = (y - y0)[:, None]
        xa, xb = self._wrap(x0, self.w), self._wrap(x0 + 1, self.w)
        ya, yb = self._wrap(y0, self.h), self._wrap(y0 + 1, self.h)
        im = self.im
        top = im[ya, xa] * (1 - fx) + im[ya, xb] * fx
        bot = im[yb, xa] * (1 - fx) + im[yb, xb] * fx
        return top * (1 - fy) + bot * fy                           # (N, 4)


def convert(glsl):
    """Turns the body of recoveredFieldColour into Python statements."""
    body = glsl[glsl.index('vec4 r0='):glsl.index('return fieldOutput.rgb;')]
    lines = []
    for ln in body.split('\n'):
        ln = ln.strip()
        if not ln or ln.startswith('vec4 r0=') or ln.startswith('vec4 v3='): continue
        ln = ln.rstrip(';')
        ln = ln.replace('vec4(', 'V4(').replace('clamp(', 'clamp(').replace('min(', 'vmin(').replace('max(', 'vmax(').replace('abs(', 'vabs(')
        ln = re.sub(r'texture2D\(field_t(\d),', r'texture2D(\1,', ln)
        ln = re.sub(r'textureCube\(field_t7,', 'textureCube(', ln)
        ln = re.sub(r'fieldCB\[(\d+)\]', r'CB[\1]', ln)
        lines.append(ln)
    return lines


def main(rg, out, W=2304, H=1536, ss=3):
    O = os.path.join(rg, 'public/map/assets/original')
    shader = open(os.path.join(rg, 'public/map/recovered-field-shaders.js'), encoding='utf8').read()
    m = re.search(r'export const fieldShader23 = "(.*?)";\r?\n', shader, re.S)
    glsl = m.group(1).encode().decode('unicode_escape')
    code = convert(glsl)
    texs = [
        Tex(os.path.join(O, 'Terrain_Textures__RockyDirt_N_Packed.png'), False),
        Tex(os.path.join(O, 'FX_Textures__Noise__Noise_Generic_N.png'), False),
        Tex(os.path.join(O, 'FieldSkin_Park__Park_GrassMask_Low_M.png'), True),
        Tex(os.path.join(O, 'FX_Textures__Noise__Noise_Generic_02_Pack.png'), True),
        Tex(os.path.join(O, 'Terrain_Textures__RockyDirt_D.png'), True),
        Tex(os.path.join(rg, 'public/map/assets/field-skin.png'), True, mirror=True),
        Tex(os.path.join(O, 'Park_Assets__Textures__FloorLightMap.png'), True),
    ]
    teams = json.load(open(os.path.join(O, 'team-global-colors.json')))
    c1 = next(t for t in teams if t['name'] == 'CustomColors.Team1_ColorLookup')['shaderColor']
    c2 = next(t for t in teams if t['name'] == 'CustomColors.Team2_ColorLookup')['shaderColor']
    CB = {26: V.const(0, 0, 0, 0), 36: V.const(*c1), 38: V.const(*c2), 57: V.const(0, 0, 0, 0), 58: V.const(0.75, 0, 0, 0)}

    def texture2D(i, uv):
        return V(texs[i].sample(uv.d[0], uv.d[1]).T.copy())
    def textureCube(dirv):                                          # sky reflection dropped (Unity's own reflections take over)
        return V(np.zeros((4, dirv.d.shape[1]), np.float32))

    X0, X1, Y0, Y1 = -3840.0, 3840.0, -5760.0, 5760.0                # UE uu covered by the texture: u runs along UE y, v along UE x
    out_img = np.zeros((H, W, 3), np.float32)
    rows_per_chunk = 16
    for y0 in range(0, H, rows_per_chunk):
        y1 = min(H, y0 + rows_per_chunk)
        acc = np.zeros(((y1 - y0) * W, 3), np.float32)
        for sy in range(ss):
            for sx in range(ss):
                px = (np.arange(W) + (sx + 0.5) / ss) / W
                py = (np.arange(y0, y1) + (sy + 0.5) / ss) / H
                U, Vv = np.meshgrid(px, py)
                ue_y = Y0 + U.reshape(-1) * (Y1 - Y0)                 # texture column -> UE y
                ue_x = X0 + (1.0 - Vv.reshape(-1)) * (X1 - X0)        # texture row (top = high v) -> UE x (flipped below)
                global N
                N = ue_x.shape[0]
                g = dict(globals())
                g.update(CB=CB, texture2D=texture2D, textureCube=textureCube)
                r0, r1, r2, r3, r4, r5, r6, r7 = (vec4z() for _ in range(8))
                v3 = V(np.stack([np.zeros(N), np.zeros(N), np.ones(N), np.ones(N)]).astype(np.float32))      # view straight down
                v4 = V(np.stack([ue_x, ue_y, np.zeros(N), np.ones(N)]).astype(np.float32))
                fieldOutput = vec4z()
                loc = dict(r0=r0, r1=r1, r2=r2, r3=r3, r4=r4, r5=r5, r6=r6, r7=r7, v3=v3, v4=v4, fieldOutput=fieldOutput)
                g.update(loc)
                exec('\n'.join(code), g)
                acc += np.clip(g['fieldOutput'].d[:3].T, 0, 1)
        out_img[y0:y1] = (acc / (ss * ss)).reshape(y1 - y0, W, 3)
        print('rows', y1, '/', H, flush=True)
    img = (lin_to_srgb(out_img) * 255 + 0.5).astype(np.uint8)
    Image.fromarray(img, 'RGB').save(out, optimize=True)
    print('wrote', out)


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], *(int(a) for a in sys.argv[3:]))
