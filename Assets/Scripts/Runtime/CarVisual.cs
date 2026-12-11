using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// The Fennec as a static showcase model. glTF space after glTFast import: +X forward, +Y up; the root faces +Z (north at heading 0)
    /// and its wheels' bottom sits on y = 0 (the ground height set in settings).
    /// </summary>
    public static class CarVisual
    {
        // RocketWorld scale (1 uu = 2 cm): the Octane hitbox is 120.5 x 84.2 x 36.2 uu.
        public const float LengthM = 120.5f * 0.02f;
        public const float HeightM = 36.2f * 0.02f;

        public static Transform Build(Transform carRoot, Color body, float bottomY = 0f)
        {
            var root = new GameObject("Visual").transform;
            root.SetParent(carRoot, false);
            var prefab = Resources.Load<GameObject>("Cars/fennec");
            if (prefab == null)
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(box.GetComponent<Collider>());
                box.transform.SetParent(root, false);
                box.transform.localScale = new Vector3(84.2f * 0.02f, HeightM, LengthM);
                box.transform.localPosition = new Vector3(0, HeightM * 0.5f + bottomY, 0);
                SetBodyColor(root, body);
                root.gameObject.AddComponent<BoostFx>();
                return root;
            }
            var model = Object.Instantiate(prefab);
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);   // measure at identity
            var b = Measure(model);
            // Prefer length along the model's longest horizontal axis (glTFast often uses +X forward).
            float modelLen = Mathf.Max(b.size.x, b.size.z, 1e-4f);
            float s = (LengthM * 0.98f) / modelLen;
            // Work out which way the model's nose points from its headlights (falls back to +X forward).
            float noseSign = 1f; Vector3 hl = Vector3.zero; int hn = 0;
            foreach (var r in model.GetComponentsInChildren<Renderer>())
                foreach (var m in r.sharedMaterials)
                    if (m != null && Has(m.name, "Headlight")) { hl += r.bounds.center; hn++; break; }
            if (hn > 0) { float dx = hl.x / hn - b.center.x, dz = hl.z / hn - b.center.z; noseSign = (Mathf.Abs(dx) >= Mathf.Abs(dz) ? dx : dz) < 0f ? -1f : 1f; if (Mathf.Abs(dz) > Mathf.Abs(dx)) noseSign = 0f; }
            Quaternion yaw;
            if (hn > 0 && noseSign == 0f) { float dz = hl.z / hn - b.center.z; yaw = Quaternion.Euler(0f, dz > 0f ? 0f : 180f, 0f); }   // nose along Z
            else yaw = Quaternion.Euler(0f, -90f * (noseSign < 0f ? -1f : 1f), 0f);        // nose along +X -> -90, along -X -> +90
            model.transform.SetParent(root, false);
            model.transform.localRotation = yaw;
            model.transform.localScale = Vector3.one * s;
            var centre = yaw * new Vector3(b.center.x * s, 0f, b.center.z * s);
            model.transform.localPosition = new Vector3(-centre.x, -b.min.y * s + bottomY, -centre.z);   // wheels bottom at bottomY, centred on the root
            foreach (var col in model.GetComponentsInChildren<Collider>()) Object.Destroy(col);
            // Replace glTFast shader-graph materials with URP Lit so the body survives WebGL shader stripping.
            // (Otherwise you can see the boost flame but an invisible car.)
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                r.enabled = true;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
                var oldMats = r.sharedMaterials;
                var newMats = new Material[oldMats.Length];
                for (int i = 0; i < oldMats.Length; i++)
                    newMats[i] = MakeUrpLit(oldMats[i], body);
                r.sharedMaterials = newMats;
            }
            // If the GLB produced no visible mesh, fall back to a solid body cube so the car is never invisible.
            if (model.GetComponentsInChildren<Renderer>().Length == 0)
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(box.GetComponent<Collider>());
                box.transform.SetParent(root, false);
                box.transform.localScale = new Vector3(84.2f * 0.02f, HeightM, LengthM);
                box.transform.localPosition = new Vector3(0, HeightM * 0.5f + bottomY, 0);
                var br = box.GetComponent<Renderer>();
                br.sharedMaterial = MakeUrpLit(null, body);
                br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            root.gameObject.AddComponent<BoostFx>();
            return root;
        }

        static Material _paintT, _baseT, _lightT;

        static Material Template(ref Material cache, string resName)
        {
            if (cache == null) cache = Resources.Load<Material>("Materials/" + resName);
            if (cache == null) { var sh = Shader.Find("Universal Render Pipeline/Lit"); if (sh != null) cache = new Material(sh); }
            return cache;
        }

        /// <summary>
        /// Physically based car materials, cloned from the Lit / Complex Lit assets in Resources/Materials (they carry the shader keywords, so the
        /// variants exist in WebGL builds, unlike glTFast shader graphs): clear-coated metallic paint, glossy glass, rubber tyres, gold alloy rims,
        /// satin dark trim and emissive headlights (HDR, so they bloom).
        /// </summary>
        static Material MakeUrpLit(Material source, Color bodyColor)
        {
            string n = source != null ? source.name : "Body";
            Material m;
            Color c; float metal, smooth; Color emissive = Color.black;
            if (Has(n, "Headlight")) { m = new Material(Template(ref _lightT, "CarLight")); c = new Color(0.9f, 0.95f, 1f); metal = 0f; smooth = 0.9f; emissive = new Color(0.62f, 0.94f, 1f) * 3.2f; }
            else if (IsBody(n)) { m = new Material(Template(ref _paintT, "CarPaint")); c = bodyColor; metal = 0.55f; smooth = 0.62f; }
            else
            {
                m = new Material(Template(ref _baseT, "CarBase"));
                if (Has(n, "Window")) { c = new Color(0.012f, 0.017f, 0.022f); metal = 0f; smooth = 0.98f; }
                else if (Has(n, "Rim")) { c = new Color(0.83f, 0.62f, 0.22f); metal = 1f; smooth = 0.8f; }            // gold alloy
                else if (Has(n, "Tread") || Has(n, "Dieci") || Has(n, "Tire")) { c = new Color(0.025f, 0.025f, 0.028f); metal = 0f; smooth = 0.16f; }
                else if (Has(n, "Paint")) { c = new Color(0.02f, 0.02f, 0.024f); metal = 0.2f; smooth = 0.78f; }       // gloss black trim
                else { c = new Color(0.045f, 0.045f, 0.05f); metal = 0.6f; smooth = 0.42f; }                           // chassis
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (emissive.maxColorComponent > 0f && m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emissive); }
            m.name = "RW_" + n;
            return m;
        }

        public static void SetBodyColor(Transform visual, Color c)
        {
            if (visual == null) return;
            foreach (var r in visual.GetComponentsInChildren<Renderer>())
            {
                if (r == null || r.name == "Flame") continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    // Our runtime materials are named RW_<original>; treat body-ish slots as recolourable.
                    bool bodyish = IsBody(m.name) || (Has(m.name, "RW_")
                        && !Has(m.name, "Window") && !Has(m.name, "Headlight")
                        && !Has(m.name, "Wheel") && !Has(m.name, "Tire")
                        && !Has(m.name, "Alpha") && !Has(m.name, "Dieci"));
                    if (bodyish) Prop(m, c, "baseColorFactor", "_BaseColor", "_Color");
                }
            }
        }

        static bool IsBody(string n) => Has(n, "Body");

        static Bounds Measure(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(Vector3.zero, Vector3.one);
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        static bool Has(string s, string part) => s.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0;

        static void Prop(Material m, Color c, params string[] names) { foreach (var n in names) if (m.HasProperty(n)) { m.SetColor(n, c); return; } }
    }
}
