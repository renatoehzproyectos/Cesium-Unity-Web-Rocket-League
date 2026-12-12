using UnityEngine;

namespace RocketWorld
{
    /// <summary>Smoothed chase camera (port of RocketWorld's camera.js) with collision against the world.</summary>
    [DefaultExecutionOrder(100)]
    public class ChaseCamera : MonoBehaviour
    {
        public RocketCar car;
        Vector3 _heading = Vector3.forward, _lookOffset;
        bool _ready;
        float _fov = 80f;
        Camera _cam;
        // Start pose (like the garage shot): the car seen from the front-left at 3/4, camera low and close, until the player first acts.
        bool _intro = true, _introSet;
        Vector3 _introAnchor;

        static float Blend(float rate, float dt) => 1f - Mathf.Exp(-rate * dt);

        void Awake() { _cam = GetComponent<Camera>(); }
        void OnEnable() { _ready = false; }

        void LateUpdate()
        {
            if (car == null || car.CurrentPhase != RocketCar.Phase.Running) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            var carPos = car.visual != null ? car.visual.position : car.transform.position;
            var carFwd = car.visual != null ? car.visual.forward : car.transform.forward;
            bool grounded = car.State.isOnGround;

            if (_intro)
            {
                if (!_introSet) { _introAnchor = new Vector3(car.transform.position.x, 0f, car.transform.position.z); _introSet = true; }
                transform.SetPositionAndRotation(_introAnchor + new Vector3(0f, 1.05f, -4.7f), Quaternion.Euler(5f, 0f, 0f));
                _fov = 40f;
                if (_cam != null) _cam.fieldOfView = _fov;
                var c = car.input != null ? car.input.controls : default;
                bool acted = Mathf.Abs(c.throttle) > 0.01f || Mathf.Abs(c.steer) > 0.01f || Mathf.Abs(c.pitch) > 0.01f || Mathf.Abs(c.yaw) > 0.01f
                             || Mathf.Abs(c.roll) > 0.01f || c.jump || c.boost || c.handbrake || c.hyper;
                if (!acted) return;
                // first input: hand over to the chase camera, starting from this exact pose
                _intro = false; _ready = true;
                _heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                _lookOffset = (transform.position + transform.forward * 6f) - carPos;
            }

            var vel = car.UnityVelocity; var hv = new Vector3(vel.x, 0, vel.z);
            var dir = Vector3.ProjectOnPlane(carFwd, Vector3.up);
            if (!grounded && hv.magnitude > 6f) dir = hv;
            if (dir.sqrMagnitude < 1e-4f) dir = _heading;
            dir.Normalize();
            if (!_ready) _heading = dir;
            _heading = Vector3.Lerp(_heading, dir, Blend(grounded ? 3.6f : 2f, dt)).normalized;

            float sp = Mathf.Clamp01(car.SpeedMS / 46f);
            float back = 7.6f + sp * 2.2f, upD = 2.9f + sp * 0.5f, ahead = 5f;   // pulls back a little with speed
            var want = carPos - _heading * back; want.y = carPos.y + upD;
            if (Physics.Linecast(carPos + Vector3.up * 0.8f, want, out var hit, PhysicsSetup.WorldMask, QueryTriggerInteraction.Ignore))
                want = hit.point + hit.normal * 0.4f;
            var tgt = carPos + _heading * ahead + Vector3.up * 1f;
            var pos = transform.position;
            if (!_ready) { pos = want; _lookOffset = tgt - carPos; _ready = true; }
            pos = Vector3.Lerp(pos, want, Blend(6.5f, dt));
            _lookOffset = Vector3.Lerp(_lookOffset, tgt - carPos, Blend(12f, dt));
            if (Physics.Raycast(pos + Vector3.up * 50f, Vector3.down, out var gh, 60f, PhysicsSetup.TerrainMask, QueryTriggerInteraction.Ignore) && pos.y < gh.point.y + 0.8f)
                pos.y = gh.point.y + 0.8f;

            transform.SetPositionAndRotation(pos, Quaternion.LookRotation((carPos + _lookOffset) - pos, Vector3.up));
            float f = 72f + Mathf.SmoothStep(0f, 1f, Mathf.Min(car.SpeedMS / 46f, 1f)) * 16f + car.HyperT * 18f;   // Hyper Boost widens the view
            _fov += (f - _fov) * Mathf.Min(1f, dt * 2.5f);
            if (_cam != null) _cam.fieldOfView = _fov;
        }
    }
}
