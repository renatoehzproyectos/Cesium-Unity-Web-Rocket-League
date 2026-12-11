using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// An endless flat floor made of concrete slabs. A big quad and a big box collider (top face at y = 0) follow the target in whole-slab
    /// steps so the pattern never appears to move and the edge is ~10 km away, buried in fog. The surface is physically based: procedural
    /// albedo, normal and metallic/smoothness maps for an 8 m slab (expansion joints, stains, wear) plus a 1 m detail layer for the grain.
    /// </summary>
    public class InfiniteBaseplate : MonoBehaviour
    {
        public Transform target;
        const float Size = 20000f;           // metres per side
        const float Tile = 8f;               // metres per slab
        const float Step = 96f;              // re-centre after moving this far (multiple of Tile)
        const int MacroRes = 512, DetailRes = 256;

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

            // visual: a single quad lying at y = 0, UVs centred on the quad (small numbers near the camera = no precision loss)
            var vGo = new GameObject("BaseplateVisual");
            vGo.transform.SetParent(transform, false);
            var mf = vGo.AddComponent<MeshFilter>();
            var mr = vGo.AddComponent<MeshRenderer>();
            float h = Size * 0.5f, uv = Size / Tile * 0.5f;
            var m = new Mesh { name = "BaseplateQuad" };
            m.vertices = new[] { new Vector3(-h, 0, -h), new Vector3(-h, 0, h), new Vector3(h, 0, h), new Vector3(h, 0, -h) };
            m.uv = new[] { new Vector2(-uv, -uv), new Vector2(-uv, uv), new Vector2(uv, uv), new Vector2(uv, -uv) };
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.tangents = new[] { new Vector4(1, 0, 0, -1), new Vector4(1, 0, 0, -1), new Vector4(1, 0, 0, -1), new Vector4(1, 0, 0, -1) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.bounds = new Bounds(Vector3.zero, new Vector3(Size, 1f, Size));
            mf.sharedMesh = m;

            var baseMat = Resources.Load<Material>("Materials/Baseplate");
            Material mat = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            ApplyTextures(mat);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
            Follow(true);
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

        // ------------------------------------------------------------------------------------------------ procedural PBR textures

        static void ApplyTextures(Material mat)
        {
            Texture2D albedo, normal, mask, dAlbedo, dNormal;
            Generate(out albedo, out normal, out mask, out dAlbedo, out dNormal);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            if (mat.HasProperty("_BumpMap")) { mat.SetTexture("_BumpMap", normal); mat.SetFloat("_BumpScale", 1f); }
            if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", mask);
            if (mat.HasProperty("_DetailAlbedoMap"))
            {
                mat.SetTexture("_DetailAlbedoMap", dAlbedo);
                mat.SetTextureScale("_DetailAlbedoMap", new Vector2(Tile, Tile));       // 1 m grain on an 8 m slab
                if (mat.HasProperty("_DetailAlbedoMapScale")) mat.SetFloat("_DetailAlbedoMapScale", 1f);
            }
            if (mat.HasProperty("_DetailNormalMap"))
            {
                mat.SetTexture("_DetailNormalMap", dNormal);
                if (mat.HasProperty("_DetailNormalMapScale")) mat.SetFloat("_DetailNormalMapScale", 0.9f);
            }
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 1f);         // smoothness comes from the mask's alpha
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
        }

        static Texture2D NewTex(int n, bool linear)
        {
            return new Texture2D(n, n, TextureFormat.RGBA32, true, linear)
            { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 16 };
        }

        static void Generate(out Texture2D albedo, out Texture2D normal, out Texture2D mask, out Texture2D dAlbedo, out Texture2D dNormal)
        {
            int n = MacroRes;
            var low = new float[n * n]; var mid = new float[n * n]; var fine = new float[n * n]; var hgt = new float[n * n]; var joint = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                    int i = y * n + x;
                    low[i] = Fbm(u, v, 3, 3, 11);
                    mid[i] = Fbm(u, v, 16, 3, 23);
                    fine[i] = Fbm(u, v, 96, 2, 37);
                    // expansion joints on the slab border: ~5 cm wide groove, 1.5 cm deep
                    float e = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * Tile;      // metres to the nearest edge
                    joint[i] = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(e / 0.04f));
                    hgt[i] = mid[i] * 0.9f + fine[i] * 0.6f + low[i] * 0.4f - joint[i] * 4.5f;
                }
            albedo = NewTex(n, false); normal = NewTex(n, true); mask = NewTex(n, true);
            var ap = new Color32[n * n]; var np = new Color32[n * n]; var mp = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    // albedo: warm light-grey concrete, large soft variation, dark stains, fine speckle, dark joints
                    float tone = 0.50f + (low[i] - 0.5f) * 0.20f + (mid[i] - 0.5f) * 0.10f + (fine[i] - 0.5f) * 0.10f;
                    float stain = Mathf.SmoothStep(0.58f, 0.82f, Fbm((x + 0.5f) / n, (y + 0.5f) / n, 4, 3, 71));
                    tone *= 1f - stain * 0.30f;
                    tone *= 1f - joint[i] * 0.55f;
                    byte r = B(tone * 1.00f), g = B(tone * 0.98f), b = B(tone * 0.94f);
                    ap[i] = new Color32(r, g, b, 255);
                    // normal from the height field (wrapping central differences)
                    int xm = (x + n - 1) % n, xp = (x + 1) % n, ym = (y + n - 1) % n, yp = (y + 1) % n;
                    float dx = (hgt[y * n + xp] - hgt[y * n + xm]) * 0.5f, dy = (hgt[yp * n + x] - hgt[ym * n + x]) * 0.5f;
                    var nn = new Vector3(-dx * 2.2f, -dy * 2.2f, 1f).normalized;
                    np[i] = new Color32(B(nn.x * 0.5f + 0.5f), B(nn.y * 0.5f + 0.5f), B(nn.z * 0.5f + 0.5f), 255);
                    // metallic (R) and smoothness (A): slightly polished, rougher where stained / in the joints
                    float smooth = 0.34f + (mid[i] - 0.5f) * 0.18f - stain * 0.10f - joint[i] * 0.20f;
                    mp[i] = new Color32(0, 0, 0, B(smooth));
                }
            albedo.SetPixels32(ap); albedo.Apply(true, false);
            normal.SetPixels32(np); normal.Apply(true, false);
            mask.SetPixels32(mp); mask.Apply(true, false);

            // 1 m detail layer: albedo multiplier centred on 0.5 (URP doubles it), plus a fine grain normal map
            int d = DetailRes;
            var dh = new float[d * d];
            for (int y = 0; y < d; y++)
                for (int x = 0; x < d; x++)
                    dh[y * d + x] = Fbm((x + 0.5f) / d, (y + 0.5f) / d, 24, 3, 91) * 0.7f + Fbm((x + 0.5f) / d, (y + 0.5f) / d, 64, 2, 97) * 0.5f;
            dAlbedo = NewTex(d, false); dNormal = NewTex(d, true);
            var dap = new Color32[d * d]; var dnp = new Color32[d * d];
            for (int y = 0; y < d; y++)
                for (int x = 0; x < d; x++)
                {
                    int i = y * d + x;
                    float t = 0.5f + (dh[i] - 0.6f) * 0.55f;
                    dap[i] = new Color32(B(t), B(t), B(t), 255);
                    int xm = (x + d - 1) % d, xp = (x + 1) % d, ym = (y + d - 1) % d, yp = (y + 1) % d;
                    float dx = (dh[y * d + xp] - dh[y * d + xm]) * 0.5f, dy = (dh[yp * d + x] - dh[ym * d + x]) * 0.5f;
                    var nn = new Vector3(-dx * 3.0f, -dy * 3.0f, 1f).normalized;
                    dnp[i] = new Color32(B(nn.x * 0.5f + 0.5f), B(nn.y * 0.5f + 0.5f), B(nn.z * 0.5f + 0.5f), 255);
                }
            dAlbedo.SetPixels32(dap); dAlbedo.Apply(true, false);
            dNormal.SetPixels32(dnp); dNormal.Apply(true, false);
        }

        static byte B(float v) { return (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255); }

        // periodic value noise (tiles seamlessly because the lattice wraps)
        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        static float Noise(float u, float v, int freq, int seed)
        {
            float x = u * freq, y = v * freq;
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f); fy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
            int x0 = ((ix % freq) + freq) % freq, x1 = (x0 + 1) % freq, y0 = ((iy % freq) + freq) % freq, y1 = (y0 + 1) % freq;
            float a = Hash(x0, y0, seed), b = Hash(x1, y0, seed), c = Hash(x0, y1, seed), dd = Hash(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, dd, fx), fy);
        }

        static float Fbm(float u, float v, int baseFreq, int octaves, int seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f; int f = baseFreq;
            for (int o = 0; o < octaves; o++)
            {
                sum += Noise(u, v, f, seed + o * 7) * amp; norm += amp;
                amp *= 0.5f; f *= 2;
            }
            return sum / norm;
        }
    }
}
