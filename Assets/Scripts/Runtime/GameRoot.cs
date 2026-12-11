using RocketWorld.Sim;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace RocketWorld
{
    /// <summary>
    /// Builds the whole scene from code at startup: an infinite baseplate, the Fennec (RocketSim physics) with a chase camera,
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

        static readonly Color Sky = new Color(0.62f, 0.78f, 0.95f);

        void Awake()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebGLInput.captureAllKeyboardInput = true;
#endif
            PhysicsSetup.Apply();
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            Application.runInBackground = false;

            BuildEnvironment();
            var baseplate = InfiniteBaseplate.Create(null);

            // car
            var go = new GameObject("Car");
            var input = go.AddComponent<CarInput>();
            carCtl = go.AddComponent<RocketCar>();                       // builds Rigidbody + hitbox collider + vehicle model in Awake
            carCtl.input = input;
            carCtl.visual = CarVisual.Build(go.transform, new Color(0.15f, 0.45f, 0.95f), -0.3406f);   // Octane rest height: CoM 17 uu above the ground
            baseplate.target = go.transform;

            // ball
            ball = gameObject.AddComponent<RocketBall>();
            ball.car = carCtl;

            gameObject.AddComponent<CarSimLoop>().Init(carCtl, ball);

            BuildCamera();

            // start: on the ground at the origin facing +Z, ball 8 m ahead
            Physics.SyncTransforms();
            carCtl.PlaceDirect(new Vector3(0f, 0.34f + 0.12f, 0f), Quaternion.identity);
            ball.Summon();
        }

        void BuildEnvironment()
        {
            var l = new GameObject("Sun");
            var sun = l.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.None;
            sun.intensity = 1.15f;
            sun.color = new Color(1f, 0.97f, 0.9f);
            l.transform.rotation = Quaternion.Euler(52f, -30f, 0f);
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.62f, 0.66f, 0.72f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Sky;
            RenderSettings.fogStartDistance = 400f;
            RenderSettings.fogEndDistance = 4000f;
        }

        void BuildCamera()
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 15000f;
            cam.fieldOfView = 72f;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.Medium;
            data.renderShadows = false;
            go.AddComponent<AudioListener>();
            go.AddComponent<ChaseCamera>().car = carCtl;
        }
    }
}
