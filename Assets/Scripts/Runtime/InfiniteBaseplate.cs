using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// An endless flat baseplate. A big textured quad and a big box collider (1 m thick, top face at y = 0) follow the target in whole-tile
    /// steps, so the grid never appears to move and the edge is always far beyond the fog.
    /// </summary>
    public class InfiniteBaseplate : MonoBehaviour
    {
        public Transform target;
        const float Size = 20000f;           // metres per side (the edge sits ~10 km away, far beyond the fog)
        const float Tile = 8f;               // metres per grid cell
        const float Step = 96f;              // re-centre after moving this far (multiple of Tile)

        Transform _visual, _col;

        public static InfiniteBaseplate Create(Transform target)
        {
            var go = new GameObject("Baseplate");
            var b = go.AddComponent<InfiniteBaseplate>();
            b.target = target;
            b.Build();
            return b;
        }

        void Build()
        {
            // collider: top face at y = 0
            var colGo = new GameObject("BaseplateCollider");
            colGo.transform.SetParent(transform, false);
            var box = colGo.AddComponent<BoxCollider>();
            box.size = new Vector3(Size, 2f, Size);
            box.center = new Vector3(0f, -1f, 0f);
            box.sharedMaterial = PhysicsSetup.WorldMaterial;
            _col = colGo.transform;

            // visual: a single quad lying at y = 0
            var vGo = new GameObject("BaseplateVisual");
            vGo.transform.SetParent(transform, false);
            var mf = vGo.AddComponent<MeshFilter>();
            var mr = vGo.AddComponent<MeshRenderer>();
            float h = Size * 0.5f, uv = Size / Tile;
            var m = new Mesh { name = "BaseplateQuad" };
            m.vertices = new[] { new Vector3(-h, 0, -h), new Vector3(-h, 0, h), new Vector3(h, 0, h), new Vector3(h, 0, -h) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(0, uv), new Vector2(uv, uv), new Vector2(uv, 0) };
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.bounds = new Bounds(Vector3.zero, new Vector3(Size, 1f, Size));
            mf.sharedMesh = m;

            var baseMat = Resources.Load<Material>("Materials/Ground");
            Material mat = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var tex = MakeGridTexture();
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _visual = vGo.transform;
            Follow(true);
        }

        /// <summary>Roblox-like baseplate: flat grey cells with a slightly darker grid line.</summary>
        static Texture2D MakeGridTexture()
        {
            const int n = 256, line = 3;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true, false)
            {
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 16, name = "BaseplateGrid",
            };
            var fill = new Color32(99, 95, 98, 255);        // Roblox "baseplate" grey
            var edge = new Color32(82, 78, 81, 255);        // slightly darker grid line
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    px[y * n + x] = (x < line || y < line) ? edge : fill;
            t.SetPixels32(px);
            t.Apply(true, false);
            return t;
        }

        void LateUpdate() { Follow(false); }

        void Follow(bool force)
        {
            if (target == null) return;
            var p = target.position;
            var c = transform.position;
            if (!force && Mathf.Abs(p.x - c.x) < Step && Mathf.Abs(p.z - c.z) < Step) return;
            float sx = Mathf.Round(p.x / Step) * Step, sz = Mathf.Round(p.z / Step) * Step;
            transform.position = new Vector3(sx, 0f, sz);
        }
    }
}
