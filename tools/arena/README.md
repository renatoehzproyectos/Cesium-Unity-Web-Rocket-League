# Beckwith Park playable-field asset pipeline

This pipeline extracts only the Beckwith Park playable grass surface, the 16 RocketSim Soccar collision meshes, and the two source sky domes plus the original cloud-noise texture. It does not import the stadium scenery, stands, audience, buildings, banners, or decorative architecture.

## Build

Requires Python 3, NumPy and Pillow:

```sh
python3 tools/arena/build_arena_assets.py /path/to/RocketGym-main Assets
```

The generated Unity Resources are loaded by `BeckwithArena` at runtime:

- `Assets/Resources/Arena/arena_floor.bytes`
- `Assets/Resources/Arena/arena_collision.bytes`
- `Assets/Resources/Arena/field_albedo.png`
- `Assets/Resources/Sky/sky_domes.bytes`
- `Assets/Resources/Sky/Noise_Smoke_03_Pack.png`

`ACOL`, `AFLR`, and `ASKY` are small project-specific binary containers. `BeckwithArena.cs` validates their headers, counts, indices and end-of-file before creating meshes/colliders.

The sky uses the source dome geometry, UVs, per-vertex alpha and source noise texture. The Unity shader animates the cloud-noise layers with time-based UV panning; this is a Unity-side animated adaptation, not a byte-for-byte port of RocketGym's recovered Three.js/Unreal sky pixel shader.
