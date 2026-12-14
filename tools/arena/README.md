# Beckwith Park playable-field asset pipeline

This pipeline extracts only the Beckwith Park playable grass surface, the 16 RocketSim Soccar collision meshes, the original field-skin/grass-mask/material textures, and the two source sky domes plus the original cloud-noise texture. It does not import stands, audience, buildings, banners, or decorative stadium architecture.

## Build

Requires Python 3, NumPy and Pillow:

```sh
python3 tools/arena/build_arena_assets.py /path/to/RocketGym-main Assets
```

The generated Unity Resources are loaded by `BeckwithArena` at runtime:

- `Assets/Resources/Arena/arena_floor.bytes` — source `Grass_Base.gltf` playable surface.
- `Assets/Resources/Arena/arena_collision.bytes` — 16 source RocketSim collision meshes.
- `Assets/Resources/Arena/FieldSkin_Park.png` — mirrored full-pitch atlas made from the original translucent FieldSkin source.
- `Assets/Resources/Arena/Park_GrassMask.png` — mirrored original grass-wear mask.
- `Assets/Resources/Arena/FieldGrassPattern.png` — mirrored original quarter-field markings/mowing-pattern texture.
- `Assets/Resources/Arena/RockyDirt_D.png` and `Noise_Generic_02_Pack.png` — original source material textures.
- `Assets/Resources/Sky/sky_domes.bytes` — original source sky-dome geometry, UVs and alpha.
- `Assets/Resources/Sky/Noise_Smoke_03_Pack.png` — original cloud-noise texture.

`ACOL`, `AFLR`, and `ASKY` are project-specific binary containers. `BeckwithArena.cs` validates their headers, counts, indices and end-of-file before creating meshes/colliders.

The Unity field shader is a source-texture-based material adaptation: it preserves and composites the original FieldSkin alpha and grass-wear mask over the original terrain texture. It is **not** a byte-for-byte port of RocketGym's recovered DXBC shader. The recovered source catalog itself notes that some cooked expression nodes were stripped. The sky likewise uses a Unity-side animated adaptation of the source dome geometry/noise, not an identical Unreal pixel shader.
