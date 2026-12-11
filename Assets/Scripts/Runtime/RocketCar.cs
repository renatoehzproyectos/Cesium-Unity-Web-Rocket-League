using System.Collections.Generic;
using RocketWorld.Sim;
using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// The drivable Fennec (Octane hitbox): a PhysX Rigidbody driven by the RocketSim vehicle model (RocketWorld.Sim.RocketVehicle) at a
    /// fixed 120 Hz. Tick order is RocketSim's Arena::Step: PreTick (vehicle forces) -> Physics.Simulate -> PostTick -> velocity limits.
    /// Rendering is interpolated between ticks. The ticks themselves are driven by <see cref="CarSimLoop"/>.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class RocketCar : MonoBehaviour
    {
        public enum Phase { WaitingForGround, Running }

        public CarInput input;
        public Transform visual;
        public bool infiniteBoost = true;

        /// <summary>Every car in the scene.</summary>
        public static readonly List<RocketCar> All = new List<RocketCar>();
        /// <summary>Last tick in which this car gave the ball RocketSim's extra hit impulse.</summary>
        public int ballExtraTick = -10;

        // Hyper Boost: +500 % speed. _hyperT eases 0..1 (0.6 s in, 1.8 s out) so nothing jerks.
        float _hyperT;
        public float HyperT => _hyperT;
        public float HyperMul => HyperBoost.Mul(_hyperT);
        void UpdateHyper(bool on) { _hyperT = Mathf.MoveTowards(_hyperT, on ? 1f : 0f, Tick / (on ? 0.6f : 1.8f)); }

        public bool IsBoosting => Vehicle.state.isBoosting;
        public Phase CurrentPhase { get; private set; } = Phase.WaitingForGround;
        public RocketVehicle Vehicle { get; private set; }
        public CarState State => Vehicle.state;
        public Vector3 UnityVelocity => _rb.linearVelocity;
        public Vector3 PhysVelocity => _rb != null ? _rb.linearVelocity : Vector3.zero;
        public float SpeedMS => _rb.linearVelocity.magnitude;
        public Rigidbody Body => _rb;
        public BoxCollider HitCollider { get; private set; }
        public bool CanStep => CurrentPhase == Phase.Running;

        const float Tick = 1f / 120f;
        Rigidbody _rb;
        PhysxBody _body;
        CarConfig _cfg;
        Vector3 _prevPos, _currPos;
        Quaternion _prevRot = Quaternion.identity, _currRot = Quaternion.identity;
        BoostFx _boostFx;
        static bool _gyroKnown, _gyro;               // PhysX calibration steps the world: do it once

        void Awake()
        {
            PhysicsSetup.Apply();
            _cfg = CarConfig.Octane();
            gameObject.layer = PhysicsSetup.CarLayer;

            var inertia = _cfg.LocalInertia(RL.CarMassBt);
            var eff = _cfg.EffectiveHitboxSize();
            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.mass = RL.CarMassBt;
            _rb.automaticCenterOfMass = false; _rb.centerOfMass = Vector3.zero;              // CoM == body origin, hitbox is offset from it
            _rb.automaticInertiaTensor = false;
            _rb.inertiaTensor = new Vector3(inertia.y, inertia.z, inertia.x);                 // sim (X,Y,Z) -> Unity local (Z,X,Y)
            _rb.inertiaTensorRotation = Quaternion.identity;
            _rb.linearDamping = 0f; _rb.angularDamping = 0f;
            _rb.maxLinearVelocity = 1000f; _rb.maxAngularVelocity = 1000f;                   // RocketSim clamps itself (FinishTick)
            _rb.maxDepenetrationVelocity = 5f;
            _rb.interpolation = RigidbodyInterpolation.None;                                 // we interpolate the visual ourselves
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.sleepThreshold = 0f;
            _rb.solverIterations = 10; _rb.solverVelocityIterations = 1;
            _rb.useGravity = true;
            _rb.isKinematic = true;                                                           // until PlaceDirect

            var box = gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(eff.y, eff.z, eff.x);
            box.center = PhysicsSetup.ToUnity(_cfg.hitboxPosOffset * RL.UuToBt);
            box.sharedMaterial = PhysicsSetup.CarMaterial;
            HitCollider = box;
            gameObject.AddComponent<CarContactSensor>().car = this;

            _body = new PhysxBody(_rb, RL.CarMassBt, new Vec3(1f / inertia.x, 1f / inertia.y, 1f / inertia.z));
            if (!_gyroKnown)
            {
                _gyro = PhysxCalibration.Run(inertia, out float delta); _gyroKnown = true;
                Debug.Log($"[RocketWorld] PhysX gyroscopic torque detected: {_gyro} (dw {delta:0.000} rad/s over 0.25 s) -> compensation {(_gyro ? "ON" : "off")}");
            }
            _body.cancelGyroscopic = _gyro;
            All.Add(this);
            Vehicle = new RocketVehicle(_body, new PhysxRayCaster(), _cfg);
        }

        void Start() { if (visual != null) _boostFx = visual.GetComponent<BoostFx>(); }
        void OnDestroy() { All.Remove(this); }

        void Update()
        {
            if (input != null && input.ResetPressed && CurrentPhase == Phase.Running) Rescue();
        }

        /// <summary>Rescue (R): upright on the ground below the car, same heading, stopped.</summary>
        public void Rescue()
        {
            var fwd = Vector3.ProjectOnPlane(_rb.rotation * Vector3.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-3f) fwd = Vector3.forward;
            var rot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            var p = _rb.position;
            float y = 0.34f;                                                                   // rest height of the Octane CoM is 17 uu = 0.34 m
            if (Physics.Raycast(new Vector3(p.x, p.y + 50f, p.z), Vector3.down, out var hit, 200f, PhysicsSetup.TerrainMask, QueryTriggerInteraction.Ignore)) y = hit.point.y + 0.34f;
            PlaceDirect(new Vector3(p.x, y + 0.5f, p.z), rot);
        }

        public void ReportWorldContact(Vector3 unityNormal) { Vehicle.NotifyWorldContact(PhysicsSetup.ToSim(unityNormal)); }

        /// <summary>First half of a tick (RocketSim PreTick), called by <see cref="CarSimLoop"/>.</summary>
        public void PreStep()
        {
            var c = input != null ? input.controls : default;
            Vehicle.controls = new RocketWorld.Sim.CarControls
            {
                throttle = c.throttle, steer = c.steer, pitch = c.pitch, yaw = c.yaw, roll = c.roll,
                jump = c.jump, boost = c.boost, handbrake = c.handbrake,
            };
            UpdateHyper(c.hyper);
            if (infiniteBoost) Vehicle.state.boost = RL.BoostMax;

            _body.Pull();
            Vehicle.PreTick(Tick);                            // btVehicleRL + Car::_PreTickUpdate
            _body.Push();
        }

        /// <summary>Hyper Boost: lets the speed exceed RocketSim's 46 m/s limit (up to 6x), pushing along the nose and turning the velocity toward it.</summary>
        void ApplyCarHyper(Vector3 vPre)
        {
            float cap = RL.CarMaxSpeed * RL.UuToBt * HyperMul;
            Vector3 f = _rb.rotation * Vector3.forward, v = vPre;
            if (_hyperT > 0.02f)
            {
                float need = cap - Vector3.Dot(v, f);
                if (need > 0f) v += f * (Mathf.Min(need * 2.5f, 120f) * Tick);
                if (v.magnitude > 5f) v = Vector3.RotateTowards(v, f, 1.0f * Mathf.Clamp01(_hyperT) * Tick, 0f);
            }
            float sp = v.magnitude; if (sp > cap) v *= cap / sp;
            if (v.magnitude > _rb.linearVelocity.magnitude) _rb.linearVelocity = v;          // never slower than RocketSim's own result
        }

        /// <summary>Second half of a tick, after the shared Physics.Simulate.</summary>
        public void PostStep()
        {
            Vector3 vPre = _rb.linearVelocity;                // before RocketSim's speed limit: Hyper Boost keeps what the limit would remove
            _body.Pull();
            Vehicle.PostTick(Tick);
            Vehicle.FinishTick();                             // speed / angular speed limits
            _body.PushVelocity();
            if (_hyperT > 0.001f) ApplyCarHyper(vPre);

            _prevPos = _currPos; _prevRot = _currRot;
            _currPos = _rb.position; _currRot = _rb.rotation;
        }

        public void ApplyVisual(float alpha)
        {
            if (visual == null) return;
            var rot = Quaternion.Slerp(_prevRot, _currRot, alpha);
            var pos = Vector3.LerpUnclamped(_prevPos, _currPos, alpha);
            visual.SetPositionAndRotation(pos, rot);
            if (_boostFx != null) _boostFx.SetBoosting(IsBoosting);
        }

        /// <summary>Puts the car at an exact pose and starts driving immediately.</summary>
        public void PlaceDirect(Vector3 pos, Quaternion rot)
        {
            _rb.isKinematic = false;
            transform.SetPositionAndRotation(pos, rot);
            _rb.position = pos; _rb.rotation = rot;
            _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            _body.Pull();
            Vehicle.OnStateSet(true);
            _prevPos = _currPos = pos; _prevRot = _currRot = rot;
            CurrentPhase = Phase.Running;
            ApplyVisual(0f);
        }
    }

    /// <summary>Hyper Boost: +500 % speed (6x), smoothed in and out.</summary>
    public static class HyperBoost
    {
        public const float Extra = 5f;
        public static float Mul(float t01) => 1f + Extra * Mathf.Clamp01(t01);
    }
}
