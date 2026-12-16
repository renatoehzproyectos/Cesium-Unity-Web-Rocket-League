using RocketWorld.Sim;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace RocketWorld
{
    /// <summary>
    /// Builds the whole scene from code at startup: the pitch of Beckwith Park with its collisions and animated clouds, the Fennec (RocketSim physics) with a chase camera,
    /// and the ball in front of it. Nothing else.
    /// </summary>
    public class GameRoot : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindFirstObjectByType<GameRoot>() != null) return;
            new GameObject("RocketWorld").AddComponent<GameRoot>();
        }

        public RocketCar carCtl;
        public RocketBall ball;
        public Camera cam;

        void Awake()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebGLInput.captureAllKeyboardInput = true;
#endif
            PhysicsSetup.Apply();
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            Application.runInBackground = false;

            BuildEnvironment();
            Arena.Create();                                              // the pitch + its collisions (no endless floor any more)

            // car
            var go = new GameObject("Car");
            var input = go.AddComponent<CarInput>();
            carCtl = go.AddComponent<RocketCar>();                       // builds Rigidbody + hitbox collider + vehicle model in Awake
            carCtl.input = input;
            carCtl.visual = CarVisual.Build(go.transform, new Color(0.15f, 0.45f, 0.95f), -0.3406f);   // Octane rest height: CoM 17 uu above the ground

            // ball
            ball = gameObject.AddComponent<RocketBall>();
            ball.car = carCtl;

            gameObject.AddComponent<CarSimLoop>().Init(carCtl, ball);

            BuildCamera();
            gameObject.AddComponent<MainMenu>();

            // start: on the ground at the origin facing +Z, ball 8 m ahead
            Physics.SyncTransforms();
            carCtl.PlaceDirect(new Vector3(0f, 0.34f + 0.12f, 0f), Quaternion.Euler(0f, 125f, 0f));
            ball.Summon();
            Debug.Log("[RocketWorld] start: car at " + carCtl.transform.position + ", camera at " + cam.transform.position + ", phase " + carCtl.CurrentPhase);
        }

        void BuildEnvironment()
        {
            // Sun: low warm light with soft cascaded shadows; the procedural sky (Rayleigh / Mie scattering) follows its direction.
            var l = new GameObject("Sun");
            var sun = l.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            sun.intensity = 2.1f;
            sun.color = new Color(1f, 0.95f, 0.87f);
            l.transform.rotation = Quaternion.Euler(38f, -35f, 0f);
            RenderSettings.sun = sun;

            var sky = Resources.Load<Material>("Materials/Sky");
            if (sky != null) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;          // image-based ambient light from the sky
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Skybox;   // sky reflections on paint, glass, metal and the ball
            RenderSettings.reflectionIntensity = 1f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;                            // aerial perspective: the far floor melts into the haze
            RenderSettings.fogDensity = 0.00045f;
            RenderSettings.fogColor = new Color(0.72f, 0.80f, 0.90f);
            DynamicGI.UpdateEnvironment();
        }

        void BuildCamera()
        {
            bool lowEnd = Application.isMobilePlatform;
            var rp = UniversalRenderPipeline.asset;
            if (rp != null && lowEnd)
            {
                rp.renderScale = 0.8f; rp.msaaSampleCount = 2; rp.shadowDistance = 70f;     // phones: lighter frame, same look
            }

            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;                  // the animated sky domes replace the camera skybox (which would paint over them)
            cam.backgroundColor = new Color(0.20f, 0.36f, 0.62f);
            cam.nearClipPlane = 0.4f;
            cam.farClipPlane = 20000f;
            cam.fieldOfView = 72f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            var data = cam.GetUniversalAdditionalCameraData();
            data.antialiasing = AntialiasingMode.None;                                      // MSAA from the pipeline asset
            data.renderShadows = true;
            data.renderPostProcessing = true;
            data.requiresDepthTexture = true;
            go.AddComponent<AudioListener>();
            go.AddComponent<ChaseCamera>().car = carCtl;
            PostFx.Create(lowEnd);
            SkyDomes.Create(go.transform);
        }
    }
}
