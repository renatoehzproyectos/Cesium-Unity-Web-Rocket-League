using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace RocketWorld
{
    /// <summary>
    /// Loads only Beckwith Park's playable field, RocketSim collision hulls and animated source sky domes.
    /// No stands, stadium buildings, audience or decorative stadium meshes are loaded.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class BeckwithArena : MonoBehaviour
    {
        private const int MaxVertices16 = 65535;
        private Transform _skyRoot;
        private Transform _skyCamera;

        public static BeckwithArena Create(Camera camera)
        {
            var root = new GameObject("Beckwith Park - playable field only");
            var arena = root.AddComponent<BeckwithArena>();
            arena.Build(camera);
            return arena;
        }

        private void Build(Camera camera)
        {
            BuildField();
            BuildCollision();
            BuildSky(camera);
        }

        private void BuildField()
        {
            TextAsset asset = Resources.Load<TextAsset>("Arena/arena_floor");
            if (asset == null) throw new InvalidOperationException("Missing Resources/Arena/arena_floor.bytes");

            using (var reader = Reader(asset.bytes, "AFLR"))
            {
                int vertexCount = ReadCount(reader, "floor vertices", 2_000_000);
                int triangleCount = ReadCount(reader, "floor triangles", 2_000_000);
                var vertices = ReadVector3Array(reader, vertexCount);
                var uv = ReadVector2Array(reader, vertexCount);
                var triangles = ReadIntArray(reader, checked(triangleCount * 3));
                ValidateIndices(triangles, vertexCount, "floor");
                EnsureEnd(reader, "floor");

                var mesh = new Mesh { name = "Beckwith Park playable grass" };
                mesh.indexFormat = vertexCount > MaxVertices16 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = vertices;
                mesh.uv = uv;
                mesh.triangles = triangles;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                var go = new GameObject("Playable grass surface");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = CreateFieldMaterial();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = true;

                // The extracted grass mesh is also the physical field surface. The 16 CMF meshes
                // add the curved corners, ramps, side/back walls and goal collision geometry.
                var floorCollider = go.AddComponent<MeshCollider>();
                floorCollider.sharedMesh = mesh;
                floorCollider.convex = false;
                floorCollider.sharedMaterial = PhysicsSetup.WorldMaterial;
            }
        }

        private Material CreateFieldMaterial()
        {
            // Load the RocketGym source textures. The previous build used a procedurally
            // generated green bitmap here, which discarded the actual field markings.
            Shader shader = Resources.Load<Shader>("Shaders/BeckwithField");
            if (shader == null) shader = Shader.Find("RocketWorld/Beckwith Original Field");
            if (shader == null) throw new InvalidOperationException("Missing RocketWorld/Beckwith Original Field shader.");

            Texture2D fieldSkin = Resources.Load<Texture2D>("Arena/FieldSkin_Park");
            Texture2D grassMask = Resources.Load<Texture2D>("Arena/Park_GrassMask");
            Texture2D fieldPattern = Resources.Load<Texture2D>("Arena/FieldGrassPattern");
            Texture2D dirt = Resources.Load<Texture2D>("Arena/RockyDirt_D");
            Texture2D noise = Resources.Load<Texture2D>("Arena/Noise_Generic_02_Pack");
            if (fieldSkin == null || grassMask == null || fieldPattern == null || dirt == null || noise == null)
                throw new InvalidOperationException("One or more original RocketGym field textures are missing from Resources/Arena.");

            ConfigureTexture(fieldSkin, TextureWrapMode.Clamp, FilterMode.Trilinear, 8);
            ConfigureTexture(grassMask, TextureWrapMode.Clamp, FilterMode.Trilinear, 8);
            ConfigureTexture(fieldPattern, TextureWrapMode.Clamp, FilterMode.Trilinear, 8);
            ConfigureTexture(dirt, TextureWrapMode.Repeat, FilterMode.Trilinear, 8);
            ConfigureTexture(noise, TextureWrapMode.Repeat, FilterMode.Trilinear, 4);

            var material = new Material(shader) { name = "Beckwith Park - RocketGym source field textures" };
            material.SetTexture("_FieldSkin", fieldSkin);
            material.SetTexture("_GrassMask", grassMask);
            material.SetTexture("_FieldPattern", fieldPattern);
            material.SetTexture("_DirtTex", dirt);
            material.SetTexture("_NoiseTex", noise);
            material.SetColor("_FieldTint", Color.white);
            material.SetFloat("_DetailStrength", 0.22f);
            material.SetFloat("_WearStrength", 0.55f);
            return material;
        }

        private static void ConfigureTexture(Texture2D texture, TextureWrapMode wrap, FilterMode filter, int aniso)
        {
            texture.wrapMode = wrap;
            texture.filterMode = filter;
            texture.anisoLevel = aniso;
        }

        private void BuildCollision()
        {
            TextAsset asset = Resources.Load<TextAsset>("Arena/arena_collision");
            if (asset == null) throw new InvalidOperationException("Missing Resources/Arena/arena_collision.bytes");

            using (var reader = Reader(asset.bytes, "ACOL"))
            {
                int meshCount = ReadCount(reader, "collision mesh count", 64);
                if (meshCount != 16) Debug.LogWarning("Beckwith collision asset contains " + meshCount + " meshes; expected 16.");

                for (int i = 0; i < meshCount; i++)
                {
                    int vertexCount = ReadCount(reader, "collision vertices", 2_000_000);
                    int triangleCount = ReadCount(reader, "collision triangles", 2_000_000);
                    var vertices = ReadVector3Array(reader, vertexCount);
                    var triangles = ReadIntArray(reader, checked(triangleCount * 3));
                    ValidateIndices(triangles, vertexCount, "collision mesh " + i);

                    var mesh = new Mesh { name = "Beckwith collision " + i };
                    mesh.indexFormat = vertexCount > MaxVertices16 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    mesh.vertices = vertices;
                    mesh.triangles = triangles;
                    mesh.RecalculateBounds();

                    var part = new GameObject("Playable collision " + i);
                    part.transform.SetParent(transform, false);
                    part.layer = 0;
                    var collider = part.AddComponent<MeshCollider>();
                    collider.sharedMesh = mesh;
                    collider.convex = false;
                    collider.sharedMaterial = PhysicsSetup.WorldMaterial;
                }
                EnsureEnd(reader, "collision");
            }
        }

        private void BuildSky(Camera camera)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            // Load the shader through Resources first so WebGL builds do not strip it.
            // Shader.Find is retained as a fallback for editor/development builds.
            TextAsset asset = Resources.Load<TextAsset>("Sky/sky_domes");
            Texture2D clouds = Resources.Load<Texture2D>("Sky/Noise_Smoke_03_Pack");
            Shader shader = Resources.Load<Shader>("Shaders/BeckwithAnimatedSky");
            if (shader == null) shader = Shader.Find("RocketWorld/Beckwith Animated Sky");

            if (asset == null)
            {
                Debug.LogWarning("[RocketWorld] Beckwith sky_domes.bytes is missing. Keeping the fallback sky; gameplay will continue.");
                return;
            }
            if (clouds == null)
            {
                Debug.LogWarning("[RocketWorld] Beckwith cloud noise texture is missing. Keeping the fallback sky; gameplay will continue.");
                return;
            }
            if (shader == null)
            {
                Debug.LogWarning("[RocketWorld] Beckwith animated sky shader was not included in this build. Keeping the fallback sky; gameplay will continue.");
                return;
            }

            clouds.wrapMode = TextureWrapMode.Repeat;
            clouds.filterMode = FilterMode.Bilinear;
            clouds.anisoLevel = 4;
            _skyCamera = camera.transform;
            _skyRoot = new GameObject("Original Beckwith animated sky").transform;
            _skyRoot.SetParent(transform, false);

            using (var reader = Reader(asset.bytes, "ASKY"))
            {
                int meshCount = ReadCount(reader, "sky dome count", 8);
                for (int i = 0; i < meshCount; i++)
                {
                    int kind = reader.ReadInt32();
                    int vertexCount = ReadCount(reader, "sky vertices", 2_000_000);
                    if (vertexCount % 3 != 0) throw new InvalidDataException("Sky dome is not triangle-soup geometry.");
                    var vertices = ReadVector3Array(reader, vertexCount);
                    var uv = ReadVector2Array(reader, vertexCount);
                    var alpha = ReadFloatArray(reader, vertexCount);
                    var triangles = new int[vertexCount];
                    for (int n = 0; n < triangles.Length; n++) triangles[n] = n;

                    var mesh = new Mesh { name = kind == 1 ? "Partly cloudy sky dome" : "Park sky dome" };
                    mesh.indexFormat = vertexCount > MaxVertices16 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    mesh.vertices = vertices;
                    mesh.uv = uv;
                    mesh.colors = MakeAlphaColors(alpha);
                    mesh.triangles = triangles;
                    mesh.RecalculateBounds();

                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(_skyRoot, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    var material = new Material(shader) { name = mesh.name + " material", renderQueue = 2990 + i };
                    material.SetTexture("_CloudTex", clouds);
                    material.SetFloat("_CloudLayer", kind == 1 ? 1f : 0f);
                    material.SetFloat("_CloudStrength", kind == 1 ? 0.82f : 0f);
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                EnsureEnd(reader, "sky");
            }
            _skyRoot.position = camera.transform.position;
        }

        private void LateUpdate()
        {
            if (_skyRoot != null && _skyCamera != null)
                _skyRoot.position = _skyCamera.position;
        }

        private static Color[] MakeAlphaColors(float[] alpha)
        {
            var colors = new Color[alpha.Length];
            for (int i = 0; i < alpha.Length; i++) colors[i] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha[i]));
            return colors;
        }

        private static BinaryReader Reader(byte[] bytes, string magic)
        {
            if (bytes == null || bytes.Length < 8) throw new InvalidDataException("Arena asset is empty or truncated: " + magic);
            var stream = new MemoryStream(bytes, false);
            var reader = new BinaryReader(stream);
            string actual = new string(reader.ReadChars(4));
            if (!string.Equals(actual, magic, StringComparison.Ordinal))
            {
                reader.Dispose();
                throw new InvalidDataException("Invalid arena asset header. Expected " + magic + ", got " + actual);
            }
            return reader;
        }

        private static int ReadCount(BinaryReader reader, string label, int maximum)
        {
            int value = reader.ReadInt32();
            if (value < 0 || value > maximum) throw new InvalidDataException("Invalid " + label + ": " + value);
            return value;
        }

        private static Vector3[] ReadVector3Array(BinaryReader reader, int count)
        {
            var result = new Vector3[count];
            for (int i = 0; i < count; i++) result[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            return result;
        }

        private static Vector2[] ReadVector2Array(BinaryReader reader, int count)
        {
            var result = new Vector2[count];
            for (int i = 0; i < count; i++) result[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            return result;
        }

        private static float[] ReadFloatArray(BinaryReader reader, int count)
        {
            var result = new float[count];
            for (int i = 0; i < count; i++) result[i] = reader.ReadSingle();
            return result;
        }

        private static int[] ReadIntArray(BinaryReader reader, int count)
        {
            var result = new int[count];
            for (int i = 0; i < count; i++) result[i] = reader.ReadInt32();
            return result;
        }

        private static void ValidateIndices(int[] indices, int vertexCount, string label)
        {
            if (indices.Length % 3 != 0) throw new InvalidDataException(label + " has an invalid triangle index count.");
            for (int i = 0; i < indices.Length; i++)
                if (indices[i] < 0 || indices[i] >= vertexCount)
                    throw new InvalidDataException(label + " contains an out-of-range vertex index.");
        }

        private static void EnsureEnd(BinaryReader reader, string label)
        {
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException(label + " asset has unexpected trailing bytes.");
        }
    }
}
