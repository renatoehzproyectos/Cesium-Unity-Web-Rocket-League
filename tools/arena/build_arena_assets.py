#!/usr/bin/env python3
"""
Converts the Beckwith Park data of a RocketGym checkout into the Unity-ready files under Assets/Resources/:

  Arena/arena_collision.bytes   the 16 RocketSim soccar collision meshes (corners, back walls + goals, ramps)
  Arena/arena_floor.bytes       the pitch grass mesh (Grass_Base) with planar UVs
  Arena/field_albedo.png        baked top-down grass colour (grass + wear patches from the original grass mask)
  Sky/sky_domes.bytes           the two original sky domes (Park + PartlyCloudy) with their native UV / alpha
  Sky/Noise_Smoke_03_Pack.png   the cloud noise texture the original sky shader samples

Unity space: x = RocketSim y, y = RocketSim z (up), z = RocketSim x; 1 Unity metre = 1 RocketSim bullet unit = 50 uu.

usage: python3 tools/arena/build_arena_assets.py /path/to/RocketGym [/path/to/unity/Assets]   (needs numpy + Pillow; the pitch bake takes about a minute)
"""
import json, os, struct, sys, shutil
import numpy as np
from PIL import Image

UU = 0.02   # uu -> Unity metres


def unity_from_ue(p):
    """UE / RocketSim (x, y, z-up) in uu -> Unity (y, z, x) in metres."""
    p = np.asarray(p, dtype=np.float64)
    return np.stack([p[..., 1], p[..., 2], p[..., 0]], axis=-1) * UU


def write(path, blobs):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'wb') as f:
        for b in blobs: f.write(b)
    print('wrote', path, os.path.getsize(path), 'bytes')


def i32(*v): return struct.pack('<%di' % len(v), *v)
def f32(a): return np.asarray(a, dtype='<f4').tobytes()
def idx32(a): return np.asarray(a, dtype='<i4').tobytes()


def collision(rg, out):
    d = os.path.join(rg, 'public/map/assets/arena/collision')
    blobs = [b'ACOL', i32(16)]
    for i in range(16):
        raw = open(os.path.join(d, 'mesh_%d.cmf' % i), 'rb').read()
        t, v = struct.unpack('<ii', raw[:8])
        idx = np.frombuffer(raw[8:8 + 12 * t], dtype='<i4').reshape(-1, 3)
        ver = np.frombuffer(raw[8 + 12 * t:], dtype='<f4').reshape(-1, 3).astype(np.float64)   # already bullet units (= Unity metres) in RocketSim axes
        uv = np.stack([ver[:, 1], ver[:, 2], ver[:, 0]], axis=-1)                              # (y, z, x)
        blobs += [i32(len(uv), len(idx)), f32(uv), idx32(idx)]
    write(os.path.join(out, 'Resources/Arena/arena_collision.bytes'), blobs)


def floor(rg, out):
    g = json.load(open(os.path.join(rg, 'public/map/assets/original/ground/Grass_Base.gltf')))
    binary = open(os.path.join(rg, 'public/map/assets/original/ground/Grass_Base.bin'), 'rb').read()
    bv, acc = g['bufferViews'], g['accessors']

    def get(i):
        a = acc[i]; v = bv[a['bufferView']]
        n = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4}[a['type']]
        dt = {5123: '<u2', 5126: '<f4'}[a['componentType']]
        return np.frombuffer(binary, dtype=dt, count=a['count'] * n, offset=bv[a['bufferView']]['byteOffset'] + a.get('byteOffset', 0)).reshape(a['count'], n)

    X0, X1, Y0, Y1 = -3840.0, 3840.0, -5760.0, 5760.0       # area covered by field_albedo.png (uu)
    P, I, base = [], [], 0
    for p in g['meshes'][0]['primitives']:
        pos = get(p['attributes']['POSITION']).astype(np.float64)
        ue = np.stack([pos[:, 0] * 100.0, pos[:, 2] * 100.0, pos[:, 1] * 100.0], axis=-1)       # glTF (x, y-up, z) -> UE (x, y, z-up), 1 unit = 100 uu
        idx = get(p['indices']).reshape(-1, 3).astype(np.int64)
        P.append(ue); I.append(idx + base); base += len(ue)
    ue = np.vstack(P); idx = np.vstack(I)
    u = unity_from_ue(ue)
    a, b, c = u[idx[:, 0]], u[idx[:, 1]], u[idx[:, 2]]
    n = np.cross(b - a, c - a)                                  # Unity front face = cross(b - a, c - a)
    flip = n[:, 1] < 0
    idx[flip] = idx[flip][:, [0, 2, 1]]
    print('floor: flipped', int(flip.sum()), 'of', len(idx), 'triangles to face up')
    uvs = np.stack([(ue[:, 1] - Y0) / (Y1 - Y0), (ue[:, 0] - X0) / (X1 - X0)], axis=-1)       # planar: u along Unity x (= UE y), v along Unity z (= UE x)
    print('floor bounds (m):', u.min(0).round(2), u.max(0).round(2))
    write(os.path.join(out, 'Resources/Arena/arena_floor.bytes'), [b'AFLR', i32(len(u), len(idx)), f32(u), f32(uvs), idx32(idx)])
    return (X0, X1, Y0, Y1)


def noise(shape, cells, rng):
    """Smooth value noise in 0..1 (bicubic upsample of a random lattice)."""
    h, w = shape
    small = rng.random((cells[0] + 1, cells[1] + 1)).astype(np.float32)
    im = Image.fromarray((small * 255).astype(np.uint8)).resize((w, h), Image.BICUBIC)
    return np.asarray(im, dtype=np.float32) / 255.0


def albedo(rg, out, rect):
    X0, X1, Y0, Y1 = rect
    W, H = 1536, 2304                                       # texture u runs along UE y (11520 uu), v along UE x (7680 uu)
    rng = np.random.default_rng(7)
    ys = Y0 + (np.arange(W) + 0.5) / W * (Y1 - Y0)           # u axis
    xs = X0 + (np.arange(H) + 0.5) / H * (X1 - X0)           # v axis
    U, V = np.meshgrid(ys, xs)                              # U = UE y, V = UE x   (H x W)
    lo = noise((H, W), (6, 9), rng); mid = noise((H, W), (24, 36), rng); fine = noise((H, W), (96, 144), rng)
    grass_a = np.array([74, 106, 44], np.float32); grass_b = np.array([98, 124, 52], np.float32)
    t = np.clip(0.15 + 0.7 * lo + 0.25 * (mid - 0.5), 0, 1)[..., None]
    col = grass_a * (1 - t) + grass_b * t
    stripe = 0.5 + 0.5 * np.sin(2 * np.pi * V / 1280.0)         # soft mowing bands across the pitch
    col *= (0.96 + 0.08 * stripe)[..., None]
    col *= (0.93 + 0.14 * fine)[..., None]
    # wear patches: the original grass mask (white = grass, dark = worn), laid out on a 12300 x 12300 uu square centred on the pitch
    mask = np.asarray(Image.open(os.path.join(rg, 'public/map/assets/original/FieldSkin_Park__Park_GrassMask_Low_M.png')).convert('L'), dtype=np.float32) / 255.0
    mu = np.clip((V / 12300.0 + 0.5) * 511, 0, 511); mv = np.clip((U / 12300.0 + 0.5) * 511, 0, 511)
    m = np.asarray(Image.fromarray((mask * 255).astype(np.uint8)).resize((2048, 2048), Image.BICUBIC), dtype=np.float32) / 255.0
    sample = m[(mv / 511 * 2047).astype(int), (mu / 511 * 2047).astype(int)]
    wear = np.clip((1.0 - sample) * 2.6, 0, 1)
    wear = np.clip(wear * (0.55 + 0.9 * mid), 0, 1) ** 1.3
    dirt = np.array([102, 84, 58], np.float32) * (0.85 + 0.3 * fine)[..., None]
    col = col * (1 - 0.8 * wear[..., None]) + dirt * (0.8 * wear[..., None])
    img = Image.fromarray(np.clip(col, 0, 255).astype(np.uint8), 'RGB')
    # texture rows run along Unity z (= UE x) with v = 0 at the bottom: flip so image row 0 = highest v
    img = img.transpose(Image.FLIP_TOP_BOTTOM)
    p = os.path.join(out, 'Resources/Arena/field_albedo.png'); os.makedirs(os.path.dirname(p), exist_ok=True)
    img.save(p, optimize=True); print('wrote', p, os.path.getsize(p), 'bytes')


def sky(rg, out):
    d = json.load(open(os.path.join(rg, 'public/map/assets/original/source-sky-geometry.json')))
    blobs = [b'ASKY', i32(len(d['meshes']))]
    for m in d['meshes']:
        kind = 1 if m['material'].startswith('Sky_PartlyCloudy') else 0
        p = np.asarray(m['position'], dtype=np.float64).reshape(-1, 3)             # RocketGym world metres: x_t = x/100, y_t = up, z_t = y/100
        u = np.stack([p[:, 2], p[:, 1], p[:, 0]], axis=-1) * 0.04                    # Unity metres, domes scaled down (direction-only sky, well inside the far plane)
        uv = np.asarray(m['uv'], dtype=np.float64).reshape(-1, 2)
        al = np.asarray(m['sourceAlpha'], dtype=np.float64).reshape(-1)
        tri = u.reshape(-1, 3, 3)
        n = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]); cen = tri.mean(1)
        inward = (np.einsum('ij,ij->i', n, -cen) > 0)
        print('sky', m['material'], 'verts', len(u), 'faces pointing inward: %.2f' % inward.mean(), 'radius', np.linalg.norm(u, axis=1).min().round(0), np.linalg.norm(u, axis=1).max().round(0))
        if inward.mean() < 0.5:                                                      # make front faces look at the camera inside the dome
            order = np.arange(len(u)).reshape(-1, 3)[:, [0, 2, 1]].reshape(-1)
            u, uv, al = u[order], uv[order], al[order]
        blobs += [i32(kind, len(u)), f32(u), f32(uv), f32(al)]
    write(os.path.join(out, 'Resources/Sky/sky_domes.bytes'), blobs)
    shutil.copy(os.path.join(rg, 'public/map/assets/original/FX_Textures__Noise__Noise_Smoke_03_Pack.png'), os.path.join(out, 'Resources/Sky/Noise_Smoke_03_Pack.png'))


if __name__ == '__main__':
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    rg = sys.argv[1]
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../Assets')
    collision(rg, out)
    rect = floor(rg, out)
    import bake_field, build_structures, build_frames, gen_frame_shader
    bake_field.main(rg, os.path.join(out, 'Resources/Arena/field_albedo.png'))       # the real field shader, evaluated from above
    build_structures.main(rg, out)                                                  # trim lights, ads, boost pads
    build_frames.main(rg, out)                                                      # walls, ramps and goal frames (own shader + lightmaps)
    gen_frame_shader.main(rg, out)                                                  # Assets/Shaders/FrameRG.shader
    sky(rg, out)
