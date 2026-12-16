#!/usr/bin/env python3
"""
Exports the Frame_V2 pieces of the arena (side frames and trim, goal frames, ad board frames) for the FrameRG shader: one mesh per placed
instance with normal, tangent, UV0 (material UV) and the baked-light UV (UV1 * coordinateScale + coordinateBias, into one of the two native
lightmap pages), plus that instance's lightmap page and colour scales.

File ('AFRM'): int instanceCount, then per instance:
  int page, float scaleAverage[3], float scaleDirectional[3], int V, int T,
  float pos[3V], float normal[3V], float tangent[4V], float uv0[2V], float uv1[2V], int index[3T]
"""
import json, os, shutil, struct, sys
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_structures as bs

UU = 0.02


def main(rg, out):
    O = os.path.join(rg, 'public/map/assets/original')
    a = json.load(open(os.path.join(O, 'arena.json'))); g = json.load(open(os.path.join(O, 'geometry.json')))
    cl = json.load(open(os.path.join(O, 'component-lighting.json')))['components']
    B = np.fromfile(os.path.join(O, 'geometry.bin'), dtype=np.uint8)
    def read(att, comps):
        return np.frombuffer(B[att['offset']:att['offset'] + att['length'] * 4].tobytes(), dtype='<f4').reshape(-1, comps).astype(np.float64)
    blobs = []; count = 0
    for inst in a['instances']:
        mats = inst.get('materials') or a['materials'][inst['mesh']]
        bind = cl.get(inst['name'])
        if not bind or bind.get('lightMapType') != 2: continue
        M = bs.matrix(inst['parentTranslation'], inst['parentRotation'], inst['parentScale'], inst['parentScaleUniform']) @ \
            bs.matrix(inst['translation'], inst['rotation'], inst['scale'], inst['scaleUniform'])
        L = M[:3, :3]; Linv_T = np.linalg.inv(L).T
        ch = bind['lightMapCoordinateIndex']; cs = bind['coordinateScale']; cb = bind['coordinateBias']
        page = 0 if bind['slots'][0]['texture'].endswith('_1') else 1
        P_, N_, T_, U0_, U1_ = [], [], [], [], []
        for prim in g[inst['mesh']]:
            name = mats[prim['materialIndex']] if prim['materialIndex'] < len(mats) else None
            if not name or ('Frame_V2_MIC' not in name and 'Frame_01_V2_Mat' not in name): continue
            at = prim['attributes']
            P = read(at['POSITION'], 3); N = read(at['NORMAL'], 3); T4 = read(at['TANGENT'], 4); U0 = read(at['TEXCOORD_0'], 2)
            U1 = read(at['TEXCOORD_%d' % ch], 2)
            Bv = np.cross(N, T4[:, :3]) * T4[:, 3:4]                                        # original bitangent (UE frame)
            Pw = (M @ np.c_[P, np.ones(len(P))].T).T[:, :3]
            Nw = (Linv_T @ N.T).T; Nw /= np.maximum(np.linalg.norm(Nw, axis=1, keepdims=True), 1e-9)
            Tw = (L @ T4[:, :3].T).T; Tw /= np.maximum(np.linalg.norm(Tw, axis=1, keepdims=True), 1e-9)
            Bw = (L @ Bv.T).T
            w = np.where(np.einsum('ij,ij->i', np.cross(Nw, Tw), Bw) >= 0, 1.0, -1.0)   # handedness after the instance transform
            T4w = np.c_[Tw, w]
            pu = np.stack([Pw[:, 1], Pw[:, 2], Pw[:, 0]], -1) * UU
            nu = np.stack([Nw[:, 1], Nw[:, 2], Nw[:, 0]], -1)
            tu = np.stack([T4w[:, 1], T4w[:, 2], T4w[:, 0], T4w[:, 3]], -1)
            tri = pu.reshape(-1, 3, 3); ntri = nu.reshape(-1, 3, 3).mean(1)
            face = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
            flip = np.einsum('ij,ij->i', face, ntri) < 0
            order = np.arange(len(pu)).reshape(-1, 3); order[flip] = order[flip][:, [0, 2, 1]]; order = order.reshape(-1)
            P_.append(pu[order]); N_.append(nu[order]); T_.append(tu[order]); U0_.append(U0[order])
            U1_.append(U1[order] * np.array(cs) + np.array(cb))
        if not P_: continue
        P = np.vstack(P_); N = np.vstack(N_); T = np.vstack(T_); U0 = np.vstack(U0_); U1 = np.vstack(U1_)
        rows = np.hstack([np.round(P, 4), np.round(N, 3), np.round(T, 3), np.round(U0, 4), np.round(U1, 5)]).astype('<f4')
        uniq, inv = np.unique(rows, axis=0, return_inverse=True); inv = inv.reshape(-1).astype('<i4')
        s87 = bind['slots'][0]['scale']; s88 = bind['slots'][1]['scale']
        blobs += [struct.pack('<i', page), struct.pack('<3f', *s87), struct.pack('<3f', *s88), struct.pack('<ii', len(uniq), len(inv) // 3),
                  uniq[:, 0:3].tobytes(), uniq[:, 3:6].tobytes(), uniq[:, 6:10].tobytes(), uniq[:, 10:12].tobytes(), uniq[:, 12:14].tobytes(), inv.tobytes()]
        count += 1
        print('%-26s page %d  %6d verts %6d tris' % (inst['mesh'], page + 1, len(uniq), len(inv) // 3))
    p = os.path.join(out, 'Resources/Arena/arena_frames.bytes')
    open(p, 'wb').write(b'AFRM' + struct.pack('<i', count) + b''.join(blobs)); print('wrote', p, os.path.getsize(p), 'bytes,', count, 'instances')

    # textures
    R = os.path.join(out, 'Resources/Arena/frame'); os.makedirs(R, exist_ok=True)
    pairs = {'FrameTexture_N.png': 'NativeDetail__FutureTech_Textures__FrameTexture_N.png',
             'BrushedMetal_N.png': 'NativeDetail__Stadiums_DetailNormals__ENV_BrushedMetal_N.png',
             'CarbonFiber_N.png': 'NativeDetail__Stadiums_DetailNormals__ENV_CarbonFiber_N.png',
             'FrameTexture_PACK.png': 'NativeDetail__FutureTech_Textures__FrameTexture_PACK.png',
             'TireMarks.png': 'NativeDetail__City_Textures__TireMarks.png',
             'Noise_Smoke_03_Pack.png': 'NativeDetail__FX_Textures__Noise__Noise_Smoke_03_Pack.png',
             'LM_Average_1.png': 'NativeLightmap__NormalizedAverageColor0_1.png', 'LM_Directional_1.png': 'NativeLightmap__DirectionalMaxComponent0_1.png',
             'LM_Average_2.png': 'NativeLightmap__NormalizedAverageColor0_2.png', 'LM_Directional_2.png': 'NativeLightmap__DirectionalMaxComponent0_2.png'}
    for dst, src in pairs.items():
        Image.open(os.path.join(O, src)).convert('RGBA').save(os.path.join(R, dst))
    print('frame textures written')
    # frame meshes handled here must not also be exported as plain frames
    return


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
