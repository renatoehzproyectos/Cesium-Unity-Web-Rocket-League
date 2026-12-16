using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RocketWorld.Editor
{
    /// <summary>
    /// Creates everything that normally lives in serialized assets (URP asset, a few materials, the empty boot scene) so the
    /// repository stays code-only and CI can build from a clean checkout. Idempotent; runs on every Editor load and before builds.
    /// </summary>
    public static class ProjectSetup
    {
        public const string ScenePath = "Assets/Scenes/Main.unity";
        const string RpPath = "Assets/Settings/RocketWorld_URP.asset";
        const string RendererPath = "Assets/Settings/RocketWorld_Renderer.asset";

        [InitializeOnLoadMethod]
        static void OnLoad() { EditorApplication.delayCall += () => { if (!Application.isPlaying) EnsureAll(); }; }

        [MenuItem("RocketWorld/Ensure project setup")]
        public static void EnsureAll()
        {
            Directory.CreateDirectory("Assets/Settings"); Directory.CreateDirectory("Assets/Scenes"); Directory.CreateDirectory("Assets/Resources/Materials");
            EnsureUrp();
            EnsureInputSystem();
            EnsureParticleMaterial("Assets/Resources/Materials/ParticleAdd.mat", true);      // ball touch sparks
            EnsureParticleMaterial("Assets/Resources/Materials/ParticleAlpha.mat", false);   // boost trail
            EnsureLitMaterials();
            EnsureArenaMaterials();
            EnsureSkyMaterial("Assets/Resources/Materials/Sky.mat");
            EnsurePostProcessing();
            RemoveEdgeBlur();
            EnsureSsao();
            EnsureScene();
            AssetDatabase.SaveAssets();
        }

        static void EnsureUrp()
        {
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(RpPath);
            if (rp == null)
            {
                var data = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(data, RendererPath);
                rp = UniversalRenderPipelineAsset.Create(data);
                AssetDatabase.CreateAsset(rp, RpPath);
            }
            // High-quality look (applied on every run so an older generated asset is upgraded): HDR, soft cascaded shadows, 4x MSAA.
            // GameRoot lowers render scale / MSAA / shadow distance at runtime on phones.
            var so = new SerializedObject(rp);
            SetBool(so, "m_SupportsHDR", true);
            SetBool(so, "m_MainLightShadowsSupported", true);
            SetBool(so, "m_AdditionalLightShadowsSupported", false);
            SetBool(so, "m_SoftShadowsSupported", true);
            SetInt(so, "m_SoftShadowQuality", 2);                       // medium
            SetInt(so, "m_MainLightShadowmapResolution", 2048);
            SetInt(so, "m_ShadowCascadeCount", 4);
            SetFloat(so, "m_ShadowDistance", 140f);
            SetFloat(so, "m_ShadowDepthBias", 1.0f);
            SetFloat(so, "m_ShadowNormalBias", 1.0f);
            SetBool(so, "m_SupportsCameraDepthTexture", true);
            SetBool(so, "m_SupportsTerrainHoles", false); SetBool(so, "m_SupportsDynamicBatching", false);
            SetInt(so, "m_ColorGradingMode", 1);                        // HDR grading
            SetInt(so, "m_MSAA", 4);
            SetFloat(so, "m_RenderScale", 1f);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rp);
            if (GraphicsSettings.defaultRenderPipeline != rp) GraphicsSettings.defaultRenderPipeline = rp;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                if (QualitySettings.renderPipeline != rp) QualitySettings.renderPipeline = rp;
            }
            QualitySettings.SetQualityLevel(current, false);
            PlayerSettings.colorSpace = ColorSpace.Linear;
        }

        /// <summary>
        /// Gamepad sticks / triggers need the Input System package to be the active input handler (Player settings: "Active Input Handling").
        /// 1 = Input System package only. Unity applies a changed value after an Editor restart; the runtime code falls back to the legacy
        /// Input Manager (keyboard + gamepad buttons only) until then.
        /// </summary>
        static void EnsureInputSystem()
        {
            var all = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (all == null || all.Length == 0) return;
            var so = new SerializedObject(all[0]);
            var p = so.FindProperty("activeInputHandler");
            if (p == null || p.intValue == 1) return;
            p.intValue = 1;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[RocketWorld] Active Input Handling set to Input System Package (restart the Editor if prompted).");
        }

        /// <summary>
        /// The renderer must have its post-processing data assigned or URP silently skips every Volume effect (grade, DoF, motion blur).
        /// A renderer created in code can end up without it, so assign the package's asset when it is missing.
        /// </summary>
        static void EnsurePostProcessing()
        {
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (data == null) return;
            var so = new SerializedObject(data);
            var p = so.FindProperty("m_PostProcessData") ?? so.FindProperty("postProcessData");
            if (p == null || p.propertyType != SerializedPropertyType.ObjectReference) { Debug.Log("[RocketWorld] renderer has no postProcessData property (this URP version keeps it elsewhere)."); return; }
            if (p.objectReferenceValue != null) return;
            var pp = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            if (pp == null) { Debug.LogWarning("[RocketWorld] URP PostProcessData asset not found: enable Post-processing on Assets/Settings/RocketWorld_Renderer.asset by hand."); return; }
            p.objectReferenceValue = pp;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log("[RocketWorld] assigned the URP post-processing data to the renderer.");
        }

        /// <summary>
        /// The edge blur effect was removed. Earlier versions registered a renderer feature (and a material) for it: take those out of the renderer
        /// asset so no broken entries or stale full-screen pass remain. Idempotent.
        /// </summary>
        static void RemoveEdgeBlur()
        {
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (data != null)
            {
                var so = new SerializedObject(data);
                var feats = so.FindProperty("m_RendererFeatures"); var map = so.FindProperty("m_RendererFeatureMap");
                if (feats != null && map != null)
                {
                    var stale = new System.Collections.Generic.List<Object>();
                    for (int i = feats.arraySize - 1; i >= 0; i--)
                    {
                        var el = feats.GetArrayElementAtIndex(i);
                        var obj = el.objectReferenceValue;
                        if (obj != null && obj.name != "RocketWorld Edge Blur") continue;   // keep every other feature
                        if (obj != null) { stale.Add(obj); el.objectReferenceValue = null; }  // (a non-null element must be cleared before it can be deleted)
                        feats.DeleteArrayElementAtIndex(i);
                        if (i < map.arraySize) map.DeleteArrayElementAtIndex(i);
                    }
                    if (so.hasModifiedProperties)
                    {
                        so.ApplyModifiedPropertiesWithoutUndo();
                        foreach (var o in stale) { AssetDatabase.RemoveObjectFromAsset(o); Object.DestroyImmediate(o, true); }
                        EditorUtility.SetDirty(data);
                        AssetDatabase.SaveAssets();
                    }
                }
            }
            if (AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/EdgeBlur.mat") != null)
                AssetDatabase.DeleteAsset("Assets/Resources/Materials/EdgeBlur.mat");
        }

        static void SetBool(SerializedObject so, string name, bool v) { var p = so.FindProperty(name); if (p != null) p.boolValue = v; else Debug.Log("[RocketWorld] URP property not found: " + name); }
        static void SetInt(SerializedObject so, string name, int v) { var p = so.FindProperty(name); if (p != null) p.intValue = v; else Debug.Log("[RocketWorld] URP property not found: " + name); }
        static void SetFloat(SerializedObject so, string name, float v) { var p = so.FindProperty(name); if (p != null) p.floatValue = v; else Debug.Log("[RocketWorld] URP property not found: " + name); }

        /// <summary>URP Particles/Unlit, transparent, additive or alpha blended. The shader + keywords live in the asset, so they survive WebGL stripping.</summary>
        static void EnsureParticleMaterial(string path, bool additive)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return;
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) { Debug.LogWarning("[RocketWorld] shader not found: Universal Render Pipeline/Particles/Unlit"); return; }
            var m = new Material(sh);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);                                   // transparent
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);                       // 0 alpha, 2 additive
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_SoftParticlesEnabled")) m.SetFloat("_SoftParticlesEnabled", 0f);
            if (m.HasProperty("_CameraFadingEnabled")) m.SetFloat("_CameraFadingEnabled", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            AssetDatabase.CreateAsset(m, path);
        }

        static Material GetOrCreate(string path, string shaderName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            var sh = Shader.Find(shaderName);
            if (sh == null) { Debug.LogWarning("[RocketWorld] shader not found: " + shaderName); return null; }
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (m.shader != sh) m.shader = sh;
            return m;
        }

        static void Kw(Material m, string keyword, bool on) { if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword); }
        static void Fl(Material m, string prop, float v) { if (m.HasProperty(prop)) m.SetFloat(prop, v); }
        static void Col(Material m, string prop, Color c) { if (m.HasProperty(prop)) m.SetColor(prop, c); }

        /// <summary>
        /// The Lit materials the runtime code clones. Each asset carries the shader keywords its clones need (normal map, emission, clear coat,
        /// detail maps), so those shader variants are compiled into the WebGL build; textures are assigned at runtime.
        /// </summary>
        static void EnsureLitMaterials()
        {
            var lit = "Universal Render Pipeline/Lit";
            // endless baseplate: procedural albedo + normal + metallic/smoothness maps and a detail layer
            var g = GetOrCreate("Assets/Resources/Materials/Baseplate.mat", lit);
            if (g != null)
            {
                Col(g, "_BaseColor", Color.white); Fl(g, "_Smoothness", 1f); Fl(g, "_Metallic", 0f);
                Kw(g, "_NORMALMAP", true); Kw(g, "_METALLICSPECGLOSSMAP", true); Kw(g, "_DETAIL_MULX2", true); Kw(g, "_EMISSION", true); Col(g, "_EmissionColor", Color.black);
                g.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(g);
            }
            // the ball: Rocket League ball textures (diffuse + normal) and a pulsing cyan emissive mask
            var b = GetOrCreate("Assets/Resources/Materials/Ball.mat", lit);
            if (b != null)
            {
                Col(b, "_BaseColor", new Color(1.2f, 1.2f, 1.2f)); Fl(b, "_Metallic", 0f); Fl(b, "_Smoothness", 1f);
                Kw(b, "_NORMALMAP", true); Kw(b, "_METALLICSPECGLOSSMAP", true); Kw(b, "_EMISSION", true); Col(b, "_EmissionColor", Color.black);
                b.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(b);
            }
            // car: plain Lit for glass / tyres / rims / trim (properties set at runtime), emissive Lit for the headlights, Complex Lit with clear coat for the paint
            var cb = GetOrCreate("Assets/Resources/Materials/CarBase.mat", lit);
            if (cb != null) { Col(cb, "_BaseColor", Color.white); cb.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(cb); }
            var cl = GetOrCreate("Assets/Resources/Materials/CarLight.mat", lit);
            if (cl != null) { Col(cl, "_BaseColor", Color.white); Kw(cl, "_EMISSION", true); Col(cl, "_EmissionColor", Color.white); cl.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(cl); }
            var cp = GetOrCreate("Assets/Resources/Materials/CarPaint.mat", "Universal Render Pipeline/Complex Lit")
                     ?? GetOrCreate("Assets/Resources/Materials/CarPaint.mat", lit);
            if (cp != null)
            {
                Col(cp, "_BaseColor", Color.white); Fl(cp, "_Metallic", 0.55f); Fl(cp, "_Smoothness", 0.6f);
                if (cp.HasProperty("_ClearCoat")) { Fl(cp, "_ClearCoat", 1f); Fl(cp, "_ClearCoatMask", 1f); Fl(cp, "_ClearCoatSmoothness", 1f); Kw(cp, "_CLEARCOAT", true); }
                cp.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(cp);
            }
        }

        /// <summary>Materials of the arena: faint glass for the walls / ramps / ceiling, and the two animated sky domes.</summary>
        static void EnsureArenaMaterials()
        {
            var gl = GetOrCreate("Assets/Resources/Materials/ArenaGlass.mat", "Universal Render Pipeline/Lit");
            if (gl != null)
            {
                Col(gl, "_BaseColor", new Color(0.72f, 0.88f, 1f, 0.07f));
                Fl(gl, "_Surface", 1f); Fl(gl, "_Blend", 0f);
                Fl(gl, "_SrcBlend", 5f); Fl(gl, "_DstBlend", 10f); Fl(gl, "_SrcBlendAlpha", 1f); Fl(gl, "_DstBlendAlpha", 10f);
                Fl(gl, "_ZWrite", 0f); Fl(gl, "_Cull", 0f); Fl(gl, "_Smoothness", 0.9f); Fl(gl, "_Metallic", 0f);
                Kw(gl, "_SURFACE_TYPE_TRANSPARENT", true);
                gl.SetOverrideTag("RenderType", "Transparent");
                gl.SetShaderPassEnabled("ShadowCaster", false);
                gl.renderQueue = 3000;
                gl.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                EditorUtility.SetDirty(gl);
            }

            var fr = GetOrCreate("Assets/Resources/Materials/ArenaFrame.mat", "Universal Render Pipeline/Lit");
            if (fr != null) { Col(fr, "_BaseColor", new Color(0.78f, 0.8f, 0.83f)); Fl(fr, "_Cull", 0f); fr.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(fr); }
            var em = GetOrCreate("Assets/Resources/Materials/ArenaEmissive.mat", "Universal Render Pipeline/Lit");
            if (em != null) { Col(em, "_BaseColor", Color.white); Kw(em, "_EMISSION", true); Col(em, "_EmissionColor", Color.white); Fl(em, "_Cull", 0f); em.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; EditorUtility.SetDirty(em); }
            var net = GetOrCreate("Assets/Resources/Materials/ArenaNet.mat", "Universal Render Pipeline/Lit");
            if (net != null)
            {
                Col(net, "_BaseColor", new Color(0.3f, 0.3f, 0.3f, 0.3f));
                Fl(net, "_Surface", 1f); Fl(net, "_Blend", 0f);
                Fl(net, "_SrcBlend", 5f); Fl(net, "_DstBlend", 10f); Fl(net, "_SrcBlendAlpha", 1f); Fl(net, "_DstBlendAlpha", 10f);
                Fl(net, "_ZWrite", 0f); Fl(net, "_Cull", 0f); Fl(net, "_Smoothness", 0.4f); Fl(net, "_Metallic", 0f);
                Kw(net, "_SURFACE_TYPE_TRANSPARENT", true);
                net.SetOverrideTag("RenderType", "Transparent");
                net.SetShaderPassEnabled("ShadowCaster", false);
                net.renderQueue = 3000;
                net.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                EditorUtility.SetDirty(net);
            }

            foreach (var pair in new[] { new[] { "FrameRG", "Assets/Shaders/FrameRG.shader" }, new[] { "TeamGlow", "Assets/Shaders/TeamGlow.shader" } })
            {
                var shd = AssetDatabase.LoadAssetAtPath<Shader>(pair[1]);
                if (shd == null) { AssetDatabase.ImportAsset(pair[1]); shd = AssetDatabase.LoadAssetAtPath<Shader>(pair[1]); }
                if (shd == null) { Debug.LogWarning("[RocketWorld] shader not found: " + pair[1]); continue; }
                string mp = "Assets/Resources/Materials/" + pair[0] + ".mat";
                var mm = AssetDatabase.LoadAssetAtPath<Material>(mp);
                if (mm == null) { mm = new Material(shd); AssetDatabase.CreateAsset(mm, mp); }
                else if (mm.shader != shd) mm.shader = shd;
                if (pair[0] == "TeamGlow") mm.renderQueue = 3000;
                EditorUtility.SetDirty(mm);
            }

            const string shaderPath = "Assets/Shaders/SkyDome.shader";
            var sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (sh == null) { AssetDatabase.ImportAsset(shaderPath); sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath); }
            if (sh == null) { Debug.LogWarning("[RocketWorld] SkyDome shader not found at " + shaderPath); return; }
            SkyMaterial("Assets/Resources/Materials/SkyPark.mat", sh, 0f, new Vector4(0.02895f, 0.14937f, 0.34916f, 1f));
            SkyMaterial("Assets/Resources/Materials/SkyCloudy.mat", sh, 1f, new Vector4(0f, 0.03419f, 0.11049f, 1f));
        }

        static void SkyMaterial(string path, Shader sh, float variant, Vector4 upperSky)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            else if (m.shader != sh) m.shader = sh;
            m.SetFloat("_Variant", variant);
            m.SetVector("_CB57", new Vector4(0f, 0f, 0f, 1f));
            m.SetVector("_CB58", upperSky);
            m.renderQueue = 1000 + (int)variant;
            EditorUtility.SetDirty(m);
        }

        /// <summary>Physically based procedural sky (Rayleigh / Mie scattering, high quality sun disc).</summary>
        static void EnsureSkyMaterial(string path)
        {
            var m = GetOrCreate(path, "Skybox/Procedural");
            if (m == null) return;
            Fl(m, "_SunDisk", 2f); Kw(m, "_SUNDISK_HIGH_QUALITY", true); Kw(m, "_SUNDISK_SIMPLE", false);
            Fl(m, "_SunSize", 0.045f); Fl(m, "_SunSizeConvergence", 5f);
            Fl(m, "_AtmosphereThickness", 1.05f); Fl(m, "_Exposure", 1.25f);
            Col(m, "_SkyTint", new Color(0.5f, 0.5f, 0.5f)); Col(m, "_GroundColor", new Color(0.28f, 0.28f, 0.29f));
            EditorUtility.SetDirty(m);
        }

        /// <summary>Screen-space ambient occlusion (contact shadows under the car and the ball). Added once to the renderer.</summary>
        static void EnsureSsao()
        {
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (data == null) return;
            foreach (var f in data.rendererFeatures) if (f is ScreenSpaceAmbientOcclusion) return;
            var ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            ssao.name = "RocketWorld SSAO";
            var sso = new SerializedObject(ssao);
            var pi = sso.FindProperty("m_Settings.Intensity"); if (pi != null) pi.floatValue = 1.0f;
            var pr = sso.FindProperty("m_Settings.Radius"); if (pr != null) pr.floatValue = 0.45f;
            var pd = sso.FindProperty("m_Settings.Downsample"); if (pd != null) pd.boolValue = true;
            sso.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.AddObjectToAsset(ssao, data);
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(ssao, out string _, out long localId)) { Debug.LogWarning("[RocketWorld] could not register the SSAO feature."); return; }
            var so = new SerializedObject(data);
            var feats = so.FindProperty("m_RendererFeatures"); var map = so.FindProperty("m_RendererFeatureMap");
            if (feats == null || map == null) { Debug.LogWarning("[RocketWorld] renderer feature list not found."); return; }
            int n = feats.arraySize;
            feats.arraySize = n + 1; feats.GetArrayElementAtIndex(n).objectReferenceValue = ssao;
            map.arraySize = n + 1; map.GetArrayElementAtIndex(n).longValue = localId;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log("[RocketWorld] added SSAO to the renderer.");
        }

        const string SceneStamp = "ProjectSettings/RocketWorldScene.v";
        const string SceneVersion = "3";

        /// <summary>
        /// The boot scene is empty, but its lighting settings (skybox, fog, ambient) decide which shader variants survive WebGL stripping
        /// (fog variants are dropped when no scene uses fog), so they are set here and the scene is regenerated when the version changes.
        /// </summary>
        static void EnsureScene()
        {
            bool stale = !File.Exists(ScenePath) || !File.Exists(SceneStamp) || File.ReadAllText(SceneStamp).Trim() != SceneVersion;
            if (stale)
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/Sky.mat");
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogDensity = 0.00045f;
                RenderSettings.fogColor = new Color(0.72f, 0.80f, 0.90f);
                Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;
                EditorSceneManager.SaveScene(scene, ScenePath);
                File.WriteAllText(SceneStamp, SceneVersion);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }

    /// <summary>Import settings for the ball textures (the normal map must be imported as a normal map).</summary>
    public class BallTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/Resources/Ball/")) return;
            string n = Path.GetFileNameWithoutExtension(assetPath);
            if (!n.StartsWith("Ball_")) return;
            var ti = (TextureImporter)assetImporter;
            if (n == "Ball_N") ti.textureType = TextureImporterType.NormalMap;
            if (n == "Ball_Mask") { ti.sRGBTexture = false; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.alphaIsTransparency = false; }
            ti.mipmapEnabled = true; ti.anisoLevel = 8; ti.wrapMode = TextureWrapMode.Repeat;
            ti.maxTextureSize = 1024; ti.isReadable = false;
        }
    }

    /// <summary>Menu textures: exact size (no power-of-two resize), no mip maps, clamped, transparent edges.</summary>
    public class UiTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/Resources/UI/")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.alphaIsTransparency = true;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }

    /// <summary>Import settings for the baked pitch texture and the cloud noise texture.</summary>
    public class ArenaTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (assetPath.StartsWith("Assets/Resources/Arena/frame/") && assetPath.EndsWith(".png"))
            {
                // data textures of the frame shader: normals and lightmap coefficients are raw values, the pack / dirt / noise are colour textures
                var fi = (TextureImporter)assetImporter;
                string fn = Path.GetFileNameWithoutExtension(assetPath);
                bool lightmap = fn.StartsWith("LM_");
                bool raw = lightmap || fn.EndsWith("_N");
                fi.textureType = TextureImporterType.Default;
                fi.sRGBTexture = !raw;
                fi.npotScale = TextureImporterNPOTScale.None;
                fi.mipmapEnabled = !lightmap;
                fi.filterMode = FilterMode.Trilinear;
                fi.wrapMode = lightmap ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                fi.anisoLevel = lightmap ? 1 : 4;
                fi.textureCompression = TextureImporterCompression.Uncompressed;
                fi.alphaSource = TextureImporterAlphaSource.FromInput; fi.alphaIsTransparency = false;
                fi.isReadable = false;
                return;
            }
            bool field = assetPath == "Assets/Resources/Arena/field_albedo.png";
            bool arenaTex = assetPath.StartsWith("Assets/Resources/Arena/") && assetPath.EndsWith(".png") && !field;
            bool noise = assetPath == "Assets/Resources/Sky/Noise_Smoke_03_Pack.png";
            if (!field && !noise && !arenaTex) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.mipmapEnabled = true;
            ti.anisoLevel = field ? 8 : 1;
            ti.filterMode = FilterMode.Trilinear;
            ti.wrapMode = noise ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            ti.maxTextureSize = field ? 4096 : 2048;
            ti.isReadable = false;
        }
    }
}
