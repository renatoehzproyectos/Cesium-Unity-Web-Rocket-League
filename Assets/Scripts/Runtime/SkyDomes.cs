using System.IO;
using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// The two sky domes of Beckwith Park with the original animated clouds (recovered shader, see Assets/Shaders/SkyDome.shader).
    /// The domes are pinned to the far plane and follow the camera, so they behave like a backdrop at infinity.
    /// </summary>
    public class SkyDomes : MonoBehaviour
    {
        class Dome { public Material mat; public bool cloudy; }
        readonly System.Collections.Generic.List<Dome> _domes = new System.Collections.Generic.List<Dome>();
        Transform _follow;

        public static SkyDomes Create(Transform follow)
        {
            var go = new GameObject("SkyDomes");
            var s = go.AddComponent<SkyDomes>();
            s._follow = follow;
            s.Build();
            return s;
        }

        void Build()
        {
            var ta = Resources.Load<TextAsset>("Sky/sky_domes");
            if (ta == null) { Debug.LogWarning("[RocketWorld] sky_domes.bytes missing."); return; }
            var noise = Resources.Load<Texture2D>("Sky/Noise_Smoke_03_Pack");
            using (var r = new BinaryReader(new MemoryStream(ta.bytes)))
            {
                r.ReadInt32();                                            // 'ASKY'
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    int kind = r.ReadInt32(), vc = r.ReadInt32();
                    var pos = new Vector3[vc]; var uv = new Vector2[vc]; var uv2 = new Vector2[vc];
                    for (int k = 0; k < vc; k++) pos[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    for (int k = 0; k < vc; k++) uv[k] = new Vector2(r.ReadSingle(), r.ReadSingle());
                    for (int k = 0; k < vc; k++) uv2[k] = new Vector2(r.ReadSingle(), 0f);
                    var tris = new int[vc];
                    for (int k = 0; k < vc; k++) tris[k] = k;
                    var mesh = new Mesh { name = kind == 0 ? "SkyPark" : "SkyCloudy" };
                    mesh.vertices = pos; mesh.uv = uv; mesh.uv2 = uv2; mesh.triangles = tris;
                    mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 200000f);           // never culled

                    var src = Resources.Load<Material>(kind == 0 ? "Materials/SkyPark" : "Materials/SkyCloudy");
                    if (src == null) { Debug.LogWarning("[RocketWorld] sky material missing."); continue; }
                    var mat = new Material(src);
                    if (noise != null) mat.SetTexture("_MainTex", noise);
                    mat.renderQueue = 1000 + kind;                                              // Park first, PartlyCloudy over it
                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                    _domes.Add(new Dome { mat = mat, cloudy = kind == 1 });
                    Debug.Log("[RocketWorld] Sky dome " + mesh.name + ": " + vc + " vertices, shader " + mat.shader.name + ", noise " + (noise != null));
                }
            }
        }

        static float Frac(double v) { return (float)(v - System.Math.Floor(v)); }

        void LateUpdate()
        {
            if (_follow != null) transform.position = _follow.position;
            double t = Time.timeAsDouble;
            for (int i = 0; i < _domes.Count; i++)
            {
                var d = _domes[i];
                // the original's skyCB[59] / skyCB[60]: frac(time * speed) per axis
                if (!d.cloudy)
                {
                    d.mat.SetVector("_CB59", new Vector4(Frac(t * 0.03125), Frac(t * 0.0125), 0, 0));
                    d.mat.SetVector("_CB60", new Vector4(Frac(t * 0.0075), Frac(t * 0.0125), 0, 0));
                }
                else
                {
                    d.mat.SetVector("_CB59", new Vector4(Frac(t * 0.015625), Frac(t * 0.00625), 0, 0));
                    d.mat.SetVector("_CB60", new Vector4(Frac(t * 0.00375), Frac(t * 0.00625), 0, 0));
                }
            }
        }
    }
}
