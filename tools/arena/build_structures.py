#!/usr/bin/env python3
"""
Exports the arena shell of Beckwith Park (arena.json of the RocketGym map: side frames and trim, goals, nets, glass, ad boards, boost pads;
NOT the scenery: no stands, buildings, trees, skyline) as Unity-space triangle lists grouped by material class.

Each instance is placed with the original transform chain (parent * local, Unreal rotation units 65536 = 360 deg), then converted to Unity
(x = UE y, y = UE z, z = UE x, 1 uu = 0.02 m). Triangle winding is fixed per triangle against the exported vertex normals.

File layout (little endian): 'ASTR', int classCount, then per class: int classId, int vertexCount V, int triangleCount T, float pos[3V], float normal[3V], float uv[2V], int index[3T].
"""
import json, os, struct, sys
import numpy as np
from PIL import Image

UU = 0.02
# the cage over the field and its tall poles are stadium dressing, not part of the field: left out
EXCLUDE = {'net', 'metal'}
CLASSES = ['frame', 'glowBlue', 'glowOrange', 'glassBlue', 'glassOrange', 'grate', 'adDark', 'adStrip', 'boostLarge', 'boostSmall', 'net', 'metal']


def classify(name, mesh):
    n = name or ''
    if 'TrimLight_Glow_Team1' in n: return 'glowBlue', None
    if 'TrimLight_Glow_Team2' in n or 'GoalGenerator_Team2' in n: return 'glowOrange', None
    if 'HexGlass' in n and 'Team1' in n: return 'glassBlue', None
    if 'HexGlass' in n and 'Team2' in n: return 'glassOrange', None
    if 'CrossHatched_Grate' in n: return 'grate', None
    if 'Advert_StripSingle_' in n:
        return 'adStrip', int(n.split('Advert_StripSingle_')[1][:2])
    if '4x1_' in n: return 'adDark', None
    if 'BoostPad_Large' in n: return 'boostLarge', None
    if 'BoostPad_Small' in n: return 'boostSmall', None
    if 'Park_Fence_Dark' in n: return 'net', None
    if 'MetalBeam' in n or 'Bleachers_02' in n or 'DarkMetal' in n: return 'metal', None
    return 'frame', None


def matrix(t, r, s, u):
    a = 2 * np.pi / 65536.0
    ex, ey, ez = -r[2] * a, -r[0] * a, r[1] * a
    cx, sx, cy, sy, cz, sz = np.cos(ex), np.sin(ex), np.cos(ey), np.sin(ey), np.cos(ez), np.sin(ez)
    Rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]]); Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]); Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    R = Rz @ Ry @ Rx
    M = np.eye(4); M[:3, :3] = R @ np.diag(np.array(s, float) * u); M[:3, 3] = t
    return M


def main(rg, out):
    O = os.path.join(rg, 'public/map/assets/original')
    a = json.load(open(os.path.join(O, 'arena.json'))); g = json.load(open(os.path.join(O, 'geometry.json')))
    B = np.fromfile(os.path.join(O, 'geometry.bin'), dtype=np.uint8)
    def read(att, comps):
        return np.frombuffer(B[att['offset']:att['offset'] + att['length'] * 4].tobytes(), dtype='<f4').reshape(-1, comps).astype(np.float64)
    buckets = {c: ([], [], []) for c in CLASSES}
    for inst in a['instances']:
        M = matrix(inst['parentTranslation'], inst['parentRotation'], inst['parentScale'], inst['parentScaleUniform']) @ \
            matrix(inst['translation'], inst['rotation'], inst['scale'], inst['scaleUniform'])
        L = M[:3, :3]; Linv_T = np.linalg.inv(L).T
        mats = inst.get('materials') or a['materials'][inst['mesh']]
        for prim in g[inst['mesh']]:
            name = mats[prim['materialIndex']] if prim['materialIndex'] < len(mats) else None
            cls, ad = classify(name, inst['mesh'])
            if cls in EXCLUDE: continue
            P = read(prim['attributes']['POSITION'], 3); Nn = read(prim['attributes']['NORMAL'], 3)
            UV = read(prim['attributes']['TEXCOORD_0'], 2) if 'TEXCOORD_0' in prim['attributes'] else np.zeros((len(P), 2))
            Pw = (M @ np.c_[P, np.ones(len(P))].T).T[:, :3]
            Nw = (Linv_T @ Nn.T).T; Nw /= np.maximum(np.linalg.norm(Nw, axis=1, keepdims=True), 1e-9)
            pu = np.stack([Pw[:, 1], Pw[:, 2], Pw[:, 0]], -1) * UU                    # Unity metres
            nu = np.stack([Nw[:, 1], Nw[:, 2], Nw[:, 0]], -1)
            tri = pu.reshape(-1, 3, 3); ntri = nu.reshape(-1, 3, 3).mean(1)
            face = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
            flip = np.einsum('ij,ij->i', face, ntri) < 0                               # Unity front face = cross(b - a, c - a)
            order = np.arange(len(pu)).reshape(-1, 3)
            order[flip] = order[flip][:, [0, 2, 1]]
            order = order.reshape(-1)
            uv = UV.copy()
            if cls == 'adStrip': uv[:, 0] = (ad + np.mod(uv[:, 0], 1.0)) / 8.0
            uv[:, 1] = 1.0 - uv[:, 1]
            buckets[cls][0].append(pu[order]); buckets[cls][1].append(nu[order]); buckets[cls][2].append(uv[order])
    blobs = [b'ASTR']
    present = [c for c in CLASSES if buckets[c][0]]
    blobs.append(struct.pack('<i', len(present)))
    total = 0
    for c in present:
        P = np.vstack(buckets[c][0]); Nn = np.vstack(buckets[c][1]); UV = np.vstack(buckets[c][2])
        rows = np.hstack([np.round(P, 4), np.round(Nn, 3), np.round(UV, 4)]).astype('<f4')
        uniq, inv = np.unique(rows, axis=0, return_inverse=True)                      # the source is a flat triangle list: weld identical vertices
        inv = inv.reshape(-1).astype('<i4')
        blobs += [struct.pack('<iii', CLASSES.index(c), len(uniq), len(inv) // 3), uniq[:, 0:3].tobytes(), uniq[:, 3:6].tobytes(), uniq[:, 6:8].tobytes(), inv.tobytes()]
        print('%-12s %7d verts -> %7d welded, %6d tris  bounds %s .. %s' % (c, len(P), len(uniq), len(inv) // 3, P.min(0).round(1), P.max(0).round(1))); total += len(uniq)
    p = os.path.join(out, 'Resources/Arena/arena_structures.bytes'); os.makedirs(os.path.dirname(p), exist_ok=True)
    open(p, 'wb').write(b''.join(blobs)); print('wrote', p, os.path.getsize(p), 'bytes,', total, 'vertices')

    # textures: ad boards as they are, boost pads converted to emission colour maps (orange glow)
    R = os.path.join(out, 'Resources/Arena')
    for src, dst in (('Adverts_Textures__RocketLeagueAd_Dark.png', 'ad_dark.png'), ('Adverts_Textures__Advert_Strip.png', 'ad_strip.png')):
        Image.open(os.path.join(O, src)).convert('RGB').save(os.path.join(R, dst))
    for src, dst in (('Pickup_Boost_Textures__BoostPad_Large_D.png', 'boost_large_e.png'), ('Pickup_Boost_Textures__BoostPad_Small_D.png', 'boost_small_e.png')):
        t = np.asarray(Image.open(os.path.join(O, src)).convert('RGBA'), np.float32) / 255.0
        rr, gg = t[..., 0], t[..., 1]
        e = np.stack([rr * 1.0 + gg * 0.55, rr * 0.42 + gg * 0.50, rr * 0.06 + gg * 0.10], -1)
        Image.fromarray((np.clip(e, 0, 1) * 255).astype(np.uint8), 'RGB').save(os.path.join(R, dst))
    print('textures written')


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
