using System.Collections.Generic;
using RocketWorld.Sim;
using Unity.Collections;
using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// The Rocket League ball, as a PhysX Rigidbody that reproduces RocketSim's ball:
    ///  - mass 30, solid-sphere inertia, gravity -650 uu/s^2, linear damping (1-0.03)^t, no angular damping, max speed 6000 uu/s, max spin 6 rad/s;
    ///  - ball vs world: friction 0.35, restitution 0.6 (a "Maximum" physics material, so it wins over the world's 0.3 / 0.3);
    ///  - ball vs car: friction 2.0, restitution 0 (overridden per contact with Physics.ContactModifyEvent), plus RocketSim's extra hit impulse
    ///    (<see cref="RLBall.ExtraHitVelocity"/>) which is added to the ball's velocity just BEFORE the PhysX step of the tick in which the car
    ///    touches it, exactly where RocketSim's contact callback adds it before Bullet solves.
    /// RocketSim never updates the ball's orientation; PhysX integrates it from the angular velocity, so the ball spins and rolls on all three
    /// axes (pitch / yaw / roll) with the same spin-up as RocketSim (alpha = 2.5 mu g / r) and the same 6 rad/s cap.
    /// The ball is summoned in front of the car at start; pressing the Ball button (default B) brings it back in front of the car.
    ///
    /// Hyper Heatseeker (enabled by default):
    ///  - Minimum speed is derived from Arena.Scale so the ball takes ~10 seconds to cross the field side-to-side
    ///    (width = 2 * 81.92 * Arena.Scale metres).
    ///  - Strong continuous homing toward the car, zero linear drag, higher max speed.
    ///  - Result: super chaotic but still playable freeplay heatseeker.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class RocketBall : MonoBehaviour
    {
        /// <summary>The car the ball is summoned in front of (and that keeps it from getting lost).</summary>
        public RocketCar car;

        /// <summary>When true, the ball runs in Hyper Heatseeker mode (high min speed + aggressive homing on the car).</summary>
        public bool hyperHeatseeker = true;

        public const float VisualRadius = RLBall.RadiusUu * RL.UuToBt;                  // 1.825 m
        public const float ColliderRadius = RLBall.CollisionRadiusUu * RL.UuToBt;       // 1.863 m (rest height 93.15 uu)
        const float SummonDistance = 8f;                                                // m in front of the car
        const float LostDistance = 2000f;                                                // m from the car: the ball is brought back
        const float Tick = 1f / 120f;

        // ------------------------------------------------------------------------------------------------ Hyper Heatseeker constants
        // Field width (side wall to side wall) = 2 * 81.92 * Arena.Scale metres.
        // Min speed so that crossing that distance takes 10 seconds.
        // uu/s = (width_m / 10) * 50
        public static float HyperMinSpeedUu => (2f * 81.92f * Arena.Scale / 10f) * RL.BtToUu;
        public static float HyperMaxSpeedUu => HyperMinSpeedUu * 8f;                     // ~8x min peak
        public const float HyperHomingTurnRate = 2.8f;                                  // rad/s maximum turn toward target
        public const float HyperHomingAccelUu = 18000f;                                 // extra accel while turning (uu/s^2)

        public bool Exists => _go != null && _go.activeSelf;
        public Vector3 Position => _rb != null ? _rb.position : Vector3.zero;
        public Quaternion Rotation => _rb != null ? _rb.rotation : Quaternion.identity;
        public Vector3 Velocity => _rb != null ? _rb.linearVelocity : Vector3.zero;

        GameObject _go;
        Rigidbody _rb;
        SphereCollider _col;
        Transform _model;
        Material _mat;
        BallSparks _sparks;
        Vector3 _prevPos, _currPos;
        Quaternion _prevRot = Quaternion.identity, _currRot = Quaternion.identity;
        int _tick;
        float _hitCooldown;
        Vector3 _velBefore;
        bool _touchedCar, _hitFlag;
        Vector3 _contactPoint, _predictedContact;
        int _ballColId;
        readonly HashSet<int> _carCols = new HashSet<int>();
        RocketCar _hitCar, _touchCar;
        bool _subscribed;

        // ------------------------------------------------------------------------------------------------ public API

        /// <summary>Put the ball (back) in front of the car, at rest on the ground (or with a hard initial kick in Hyper mode).</summary>
        public void Summon()
        {
            if (car == null || car.CurrentPhase != RocketCar.Phase.Running) return;
            if (!EnsureBuilt()) return;

            var t = car.transform;
            var vis = car.visual;
            var fwd = Vector3.ProjectOnPlane(vis != null ? vis.forward : t.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-3f) fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-3f) fwd = Vector3.forward;
            fwd.Normalize();

            var p = t.position + fwd * SummonDistance;
            float y = t.position.y + 1f;
            var o = new Vector3(p.x, t.position.y + 6f, p.z);
            if (Physics.Raycast(o, Vector3.down, out var hit, 60f, PhysicsSetup.WorldMask, QueryTriggerInteraction.Ignore)) y = hit.point.y + ColliderRadius + 0.05f;
            p.y = y;

            _go.SetActive(true);
            _rb.isKinematic = false;
            _go.transform.SetPositionAndRotation(p, Quaternion.identity);
            _rb.position = p; _rb.rotation = Quaternion.identity;

            if (hyperHeatseeker)
            {
                // Launch it hard toward the car so the chaos starts immediately.
                var toCar = (t.position - p).normalized;
                if (toCar.sqrMagnitude < 1e-4f) toCar = -fwd;
                float launch = HyperMinSpeedUu * RL.UuToBt * 1.15f;
                _rb.linearVelocity = toCar * launch;
                _rb.angularVelocity = Random.onUnitSphere * 4f;
            }
            else
            {
                _rb.linearVelocity = Vector3.zero; _rb.angularVelocity = Vector3.zero;
            }

            Physics.SyncTransforms();
            _prevPos = _currPos = p; _prevRot = _currRot = Quaternion.identity;
            car.ballExtraTick = _tick - 10;
            _hitCooldown = 0f;
            ApplyVisual(1f);
            // one soft puff so it is obvious where it appeared
            if (_sparks != null) _sparks.Spawn(p, hyperHeatseeker ? 0.7f : 0.35f);
        }

        public void Despawn()
        {
            if (_go != null) _go.SetActive(false);
        }

        // ------------------------------------------------------------------------------------------------ build

        bool EnsureBuilt()
        {
            if (_go != null) return true;
            if (car == null || car.HitCollider == null) return false;

            _go = new GameObject("Ball") { layer = PhysicsSetup.BallLayer };

            float inertia = 0.4f * RLBall.MassBt * VisualRadius * VisualRadius;                    // solid sphere, as Bullet's btSphereShape
            _rb = _go.AddComponent<Rigidbody>();
            _rb.mass = RLBall.MassBt;
            _rb.automaticCenterOfMass = false; _rb.centerOfMass = Vector3.zero;
            _rb.automaticInertiaTensor = false; _rb.inertiaTensor = new Vector3(inertia, inertia, inertia); _rb.inertiaTensorRotation = Quaternion.identity;

            if (hyperHeatseeker)
            {
                _rb.linearDamping = 0f;                                                           // no drag: keeps the hyper speeds
                _rb.maxLinearVelocity = HyperMaxSpeedUu * RL.UuToBt;
            }
            else
            {
                _rb.linearDamping = -Mathf.Log(1f - RLBall.Drag);                                  // Bullet: v *= (1 - 0.03)^dt
                _rb.maxLinearVelocity = RLBall.MaxSpeedUu * RL.UuToBt;                             // 120 m/s
            }

            _rb.angularDamping = 0f;                                                               // measured: the spin never decays in the air
            _rb.maxAngularVelocity = RLBall.MaxAngSpeed;                                           // 6 rad/s: friction can spin it up to this and no further
            _rb.maxDepenetrationVelocity = 10f;
            _rb.interpolation = RigidbodyInterpolation.None;                                       // visual is interpolated by hand, like the car
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;                 // high speed needs CCD
            _rb.sleepThreshold = 0f;
            _rb.solverIterations = 10; _rb.solverVelocityIterations = 1;
            _rb.useGravity = true;

            _col = _go.AddComponent<SphereCollider>();
            _col.radius = ColliderRadius;
            _col.sharedMaterial = PhysicsSetup.BallMaterial;
            _col.hasModifiableContacts = true;
            _ballColId = _col.GetInstanceID();
            RegisterCar(car);
            _go.AddComponent<BallContactSensor>().ball = this;

            BuildVisual();
            _sparks = new GameObject("BallSparks").AddComponent<BallSparks>();
            _sparks.transform.SetParent(transform, false);

            if (!_subscribed)
            {
                Physics.ContactModifyEvent += OnContactModify;
                Physics.ContactModifyEventCCD += OnContactModify;
                _subscribed = true;
            }
            return true;
        }

        void RegisterCar(RocketCar car)
        {
            if (car == null || car.HitCollider == null) return;
            if (_carCols.Add(car.HitCollider.GetInstanceID())) car.HitCollider.hasModifiableContacts = true;
        }

        void OnDestroy()
        {
            if (_subscribed) { Physics.ContactModifyEvent -= OnContactModify; Physics.ContactModifyEventCCD -= OnContactModify; }
        }

        static readonly Color GlowColorNormal = new Color(0.35f, 1f, 0.95f);
        static readonly Color GlowColorHyper  = new Color(1.0f, 0.25f, 0.05f);   // fiery orange-red

        /// <summary>The ball's little light: steady glow plus a flash once a second (HDR, so it blooms). Hyper mode uses a hot red/orange.</summary>
        void UpdateGlow()
        {
            if (_mat == null) return;
            float pulse = Mathf.Clamp01((Time.time % 1f - 0.875f) * 8f);
            var baseCol = hyperHeatseeker ? GlowColorHyper : GlowColorNormal;
            float intensity = hyperHeatseeker ? (2.4f + 6f * pulse) : (1.6f + 4f * pulse);
            _mat.SetColor("_EmissionColor", baseCol * intensity);
        }

        void BuildVisual()
        {
            _model = new GameObject("BallModel").transform;
            _model.SetParent(_go.transform, false);
            // The exact RocketGym ball: Ball_DefaultBall00 mesh with its diffuse + normal maps and the cyan glow mask (baked from the
            // original RGB map: smoothstep(.3,.55,min(g,b))), metallic 0.6 / glossy, reflecting the sky, with the glow pulsing once a second.
            var prefab = Resources.Load<GameObject>("Ball/Ball_DefaultBall00");
            var baseMat = Resources.Load<Material>("Materials/Ball");
            Material mat = null;
            if (baseMat != null)
            {
                mat = new Material(baseMat) { name = "RW_Ball" };                 // instance of the asset: its shader variants are in the build
                var d = Resources.Load<Texture2D>("Ball/Ball_D");
                var nrm = Resources.Load<Texture2D>("Ball/Ball_N");
                var glow = Resources.Load<Texture2D>("Ball/Ball_Glow");
                var msk = Resources.Load<Texture2D>("Ball/Ball_Mask");
                if (msk != null && mat.HasProperty("_MetallicGlossMap")) { mat.SetTexture("_MetallicGlossMap", msk); mat.SetFloat("_Smoothness", 1f); }
                if (d != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", d);
                if (nrm != null && mat.HasProperty("_BumpMap")) { mat.SetTexture("_BumpMap", nrm); mat.SetFloat("_BumpScale", 1f); }
                if (glow != null && mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", glow);
                mat.EnableKeyword("_EMISSION");
                _mat = mat;
                UpdateGlow();
            }

            GameObject inst;
            if (prefab != null)
            {
                inst = Instantiate(prefab, Vector3.zero, Quaternion.identity);
                var rs = inst.GetComponentsInChildren<Renderer>(true);
                if (rs.Length > 0)
                {
                    var b = rs[0].bounds;
                    foreach (var r in rs) b.Encapsulate(r.bounds);
                    float k = VisualRadius * 2f / Mathf.Max(b.size.x, b.size.y, b.size.z, 1e-4f);
                    inst.transform.localScale = Vector3.one * k;
                    inst.transform.position = -b.center * k;                       // centre the model on the rigid body
                }
                foreach (var r in rs)
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; r.receiveShadows = true;
                    if (mat != null) { var ms = new Material[r.sharedMaterials.Length]; for (int i = 0; i < ms.Length; i++) ms[i] = mat; r.sharedMaterials = ms; }
                }
            }
            else
            {
                inst = GameObject.CreatePrimitive(PrimitiveType.Sphere);            // fallback if the model is missing
                Destroy(inst.GetComponent<Collider>());
                inst.transform.localScale = Vector3.one * VisualRadius * 2f;
                var r = inst.GetComponent<Renderer>();
                if (mat != null) { mat.color = new Color(0.95f, 0.65f, 0.12f); r.sharedMaterial = mat; }
            }
            inst.transform.SetParent(_model, true);
            SetLayerRecursive(inst, 0);
        }

        static void SetLayerRecursive(GameObject go, int layer) { foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer; }

        // ------------------------------------------------------------------------------------------------ per frame

        void Update()
        {
            if (car == null) return;
            UpdateGlow();
            if (car.input != null && car.input.BallPressed) Summon();
            if (!Exists) return;
            // Far from the car (or fell out of the world): bring it back in front of the car.
            var d = _rb.position - car.transform.position;
            if (d.sqrMagnitude > LostDistance * LostDistance || _rb.position.y < -50f) Summon();
        }

        /// <summary>Called by RocketCar every frame after its own visual: interpolated pose between the last two physics ticks.</summary>
        public void ApplyVisual(float alpha)
        {
            if (!Exists || _model == null) return;
            _model.SetPositionAndRotation(Vector3.LerpUnclamped(_prevPos, _currPos, alpha), Quaternion.Slerp(_prevRot, _currRot, alpha));
        }

        // ------------------------------------------------------------------------------------------------ physics ticks (called by CarSimLoop)

        /// <summary>Once per tick, before the cars: bookkeeping + Hyper Heatseeker velocity enforcement / homing.</summary>
        public void BeginTick()
        {
            if (!Exists) return;
            _tick++;
            _hitCooldown = Mathf.Max(0f, _hitCooldown - Tick);
            _velBefore = _rb.linearVelocity;
            _hitFlag = false;

            if (hyperHeatseeker)
                ApplyHyperHeatseeker();
        }

        /// <summary>
        /// Enforce minimum speed and steer aggressively toward the car.
        /// Called every physics tick while Hyper Heatseeker is active.
        /// </summary>
        void ApplyHyperHeatseeker()
        {
            float minSpeed = HyperMinSpeedUu * RL.UuToBt;
            var v = _rb.linearVelocity;
            float speed = v.magnitude;

            // Target = car position (a little above ground so it doesn't dig into the floor as often)
            Vector3 target = car != null ? car.transform.position + Vector3.up * 1.2f : _rb.position + Vector3.forward * 50f;
            Vector3 toTarget = target - _rb.position;
            float dist = toTarget.magnitude;
            Vector3 desiredDir = dist > 0.5f ? toTarget / dist : (speed > 1e-3f ? v.normalized : Vector3.forward);

            if (speed < 1e-3f)
            {
                // Completely stopped: kick it hard toward the target
                _rb.linearVelocity = desiredDir * minSpeed;
                return;
            }

            Vector3 currentDir = v / speed;

            // Turn rate (rad/s) – stronger when close so it can still catch you, a bit softer far away for readability
            float turnScale = Mathf.Lerp(1.35f, 0.75f, Mathf.Clamp01(dist / 200f));
            float maxRadians = HyperHomingTurnRate * turnScale * Tick;
            Vector3 newDir = Vector3.RotateTowards(currentDir, desiredDir, maxRadians, 0f);

            // Keep at least min speed; allow natural speed increases from hits / gravity / walls
            float newSpeed = Mathf.Max(speed, minSpeed);

            // Small continuous acceleration while not perfectly aligned (adds chaos without making it unhittable)
            float align = Vector3.Dot(currentDir, desiredDir);
            if (align < 0.98f)
            {
                float accel = HyperHomingAccelUu * RL.UuToBt * Tick;
                newSpeed = Mathf.Min(newSpeed + accel, HyperMaxSpeedUu * RL.UuToBt);
            }

            _rb.linearVelocity = newDir * newSpeed;
        }

        /// <summary>Before Physics.Simulate, once per car: RocketSim's extra hit impulse, if that car will touch the ball during this tick.</summary>
        public void CarPreTick(RocketCar car)
        {
            if (!Exists) return;
            RegisterCar(car);
            if (_tick <= car.ballExtraTick + RLBall.ExtraImpulseMinTickGap - 1) return;       // RocketSim: skip if last + 1 >= tick

            var hb = car.HitCollider;
            var ht = hb.transform;
            var center = ht.TransformPoint(hb.center);
            var half = hb.size * 0.5f;
            var inv = Quaternion.Inverse(ht.rotation);
            var p = _rb.position;
            var local = inv * (p - center);
            var cl = new Vector3(Mathf.Clamp(local.x, -half.x, half.x), Mathf.Clamp(local.y, -half.y, half.y), Mathf.Clamp(local.z, -half.z, half.z));
            var closest = center + ht.rotation * cl;
            var away = p - closest;
            float dist = away.magnitude - ColliderRadius;                                   // gap between the sphere and the hitbox
            var n = away.sqrMagnitude > 1e-8f ? away.normalized : (p - center).normalized;
            var relV = _rb.linearVelocity - car.PhysVelocity;
            float closing = Mathf.Max(0f, -Vector3.Dot(relV, n)) * Tick;                    // how far they approach during this tick
            if (dist - closing > 0.04f) return;                                             // not touching in this tick

            var carRot = car.Body.rotation;
            var relPos = (PhysicsSetup.ToSim(p) - PhysicsSetup.ToSim(car.Body.position)) * RL.BtToUu;
            var relVel = PhysicsSetup.ToSim(relV) * RL.BtToUu;
            var fwd = PhysicsSetup.ToSim(carRot * Vector3.forward);
            var dv = RLBall.ExtraHitVelocity(relPos, relVel, fwd);
            if (dv.IsZero()) return;
            _rb.linearVelocity += PhysicsSetup.ToUnity(dv * RL.UuToBt);
            car.ballExtraTick = _tick;
            _hitFlag = true; _hitCar = car;
            _predictedContact = closest;
        }

        /// <summary>After Physics.Simulate: remember the pose for interpolation and fire the sparks on a real touch.</summary>
        public void PostTick()
        {
            if (!Exists) return;
            _prevPos = _currPos; _prevRot = _currRot;
            _currPos = _rb.position; _currRot = _rb.rotation;

            if ((_touchedCar || _hitFlag) && _hitCooldown <= 0f)
            {
                float dBall = (_rb.linearVelocity - _velBefore).magnitude * RL.BtToUu;      // uu/s change of the ball's velocity in this tick
                float threshold = hyperHeatseeker ? 800f : 260f;
                if (dBall > threshold)
                {
                    float intensity = Mathf.Min(1f, 0.18f + dBall / (hyperHeatseeker ? 12000f : 3200f));
                    var at = _touchedCar ? _contactPoint : _predictedContact;
                    if (_sparks != null) _sparks.Spawn(at, intensity);
                    _hitCooldown = hyperHeatseeker ? 0.12f : 0.3f;
                }
            }
            _touchedCar = false; _touchCar = null; _hitCar = null;
        }

        public void ReportCarContact(RocketCar car, Vector3 point) { _touchedCar = true; _touchCar = car; _contactPoint = point; }

        // ------------------------------------------------------------------------------------------------ contact modification

        /// <summary>RocketSim: car-ball contacts use friction 2.0 and restitution 0 (the bounce comes from the extra impulse instead).</summary>
        void OnContactModify(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs)
        {
            for (int i = 0; i < pairs.Length; i++)
            {
                var pair = pairs[i];
                int a = pair.colliderInstanceID, b = pair.otherColliderInstanceID;
                if (!((a == _ballColId && _carCols.Contains(b)) || (b == _ballColId && _carCols.Contains(a)))) continue;
                for (int c = 0; c < pair.contactCount; c++)
                {
                    pair.SetBounciness(c, RLBall.CarBallRestitution);
                    pair.SetStaticFriction(c, RLBall.CarBallFriction);
                    pair.SetDynamicFriction(c, RLBall.CarBallFriction);
                }
            }
        }
    }

    /// <summary>Reports contacts between the ball and the car (for the touch sparks).</summary>
    public sealed class BallContactSensor : MonoBehaviour
    {
        public RocketBall ball;
        void OnCollisionEnter(Collision c) { Report(c); }
        void OnCollisionStay(Collision c) { Report(c); }
        void Report(Collision c)
        {
            if (ball == null || c.contactCount == 0 || c.rigidbody == null) return;
            var car = c.rigidbody.GetComponent<RocketCar>();
            if (car != null) ball.ReportCarContact(car, c.GetContact(0).point);
        }
    }
}
