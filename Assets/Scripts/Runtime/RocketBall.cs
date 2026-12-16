using System.Collections.Generic;
using RocketWorld.Sim;
using Unity.Collections;
using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// Rocket League ball + optional Hyper Heatseeker.
    ///
    /// URL tuning (WebGL), append to the page URL:
    ///   ?hs=1&amp;speed=5&amp;turn=6&amp;accel=4&amp;bounce=1.5&amp;max=12
    ///
    ///   hs       – 1/0 heatseeker on/off (default 1)
    ///   speed    – min-speed multiplier vs field-width/10s (default 4)
    ///   turn     – homing turn rate rad/s (default 5)
    ///   accel    – extra accel while turning multiplier (default 3)
    ///   bounce   – world restitution multiplier on 0.6 (default 1.35)
    ///   max      – max speed as multiple of min (default 10)
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class RocketBall : MonoBehaviour
    {
        public RocketCar car;

        /// <summary>When true, Hyper Heatseeker is active. Overridden by URL ?hs=</summary>
        public bool hyperHeatseeker = true;

        public const float VisualRadius = RLBall.RadiusUu * RL.UuToBt;
        public const float ColliderRadius = RLBall.CollisionRadiusUu * RL.UuToBt;
        const float SummonDistance = 8f;
        const float LostDistance = 2000f;
        const float Tick = 1f / 120f;

        // Base min speed = field width / 10 seconds (uu/s). Multiplied by UrlConfig.SpeedMul.
        static float BaseMinSpeedUu => (2f * 81.92f * Arena.Scale / 10f) * RL.BtToUu;
        public static float HyperMinSpeedUu => BaseMinSpeedUu * UrlConfig.SpeedMul;
        public static float HyperMaxSpeedUu => HyperMinSpeedUu * UrlConfig.MaxMul;
        public static float HyperHomingTurnRate => UrlConfig.TurnRate;
        public static float HyperHomingAccelUu => 12000f * UrlConfig.AccelMul;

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

        void Awake()
        {
            UrlConfig.EnsureParsed();
            hyperHeatseeker = UrlConfig.Heatseeker;
        }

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
            if (Physics.Raycast(o, Vector3.down, out var hit, 60f, PhysicsSetup.WorldMask, QueryTriggerInteraction.Ignore))
                y = hit.point.y + ColliderRadius + 0.05f;
            p.y = y;

            _go.SetActive(true);
            _rb.isKinematic = false;
            _go.transform.SetPositionAndRotation(p, Quaternion.identity);
            _rb.position = p; _rb.rotation = Quaternion.identity;

            if (hyperHeatseeker)
            {
                var toCar = (t.position - p).normalized;
                if (toCar.sqrMagnitude < 1e-4f) toCar = -fwd;
                float launch = HyperMinSpeedUu * RL.UuToBt * 1.2f;
                _rb.linearVelocity = toCar * launch;
                _rb.angularVelocity = Random.onUnitSphere * 5f;
            }
            else
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }

            Physics.SyncTransforms();
            _prevPos = _currPos = p; _prevRot = _currRot = Quaternion.identity;
            car.ballExtraTick = _tick - 10;
            _hitCooldown = 0f;
            ApplyVisual(1f);
            if (_sparks != null) _sparks.Spawn(p, hyperHeatseeker ? 0.85f : 0.35f);
        }

        public void Despawn()
        {
            if (_go != null) _go.SetActive(false);
        }

        bool EnsureBuilt()
        {
            if (_go != null) return true;
            if (car == null || car.HitCollider == null) return false;

            UrlConfig.EnsureParsed();
            hyperHeatseeker = UrlConfig.Heatseeker;

            _go = new GameObject("Ball") { layer = PhysicsSetup.BallLayer };

            float inertia = 0.4f * RLBall.MassBt * VisualRadius * VisualRadius;
            _rb = _go.AddComponent<Rigidbody>();
            _rb.mass = RLBall.MassBt;
            _rb.automaticCenterOfMass = false; _rb.centerOfMass = Vector3.zero;
            _rb.automaticInertiaTensor = false;
            _rb.inertiaTensor = new Vector3(inertia, inertia, inertia);
            _rb.inertiaTensorRotation = Quaternion.identity;

            if (hyperHeatseeker)
            {
                _rb.linearDamping = 0f;
                _rb.maxLinearVelocity = HyperMaxSpeedUu * RL.UuToBt;
            }
            else
            {
                _rb.linearDamping = -Mathf.Log(1f - RLBall.Drag);
                _rb.maxLinearVelocity = RLBall.MaxSpeedUu * RL.UuToBt;
            }

            _rb.angularDamping = 0f;
            _rb.maxAngularVelocity = RLBall.MaxAngSpeed;
            _rb.maxDepenetrationVelocity = 10f;
            _rb.interpolation = RigidbodyInterpolation.None;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.sleepThreshold = 0f;
            _rb.solverIterations = 10;
            _rb.solverVelocityIterations = 1;
            _rb.useGravity = true;

            _col = _go.AddComponent<SphereCollider>();
            _col.radius = ColliderRadius;

            // Bounce: scale world restitution when heatseeker is on
            if (hyperHeatseeker && UrlConfig.BounceMul != 1f)
            {
                var mat = new PhysicsMaterial("rw-ball-hs")
                {
                    dynamicFriction = RLBall.Friction,
                    staticFriction = RLBall.Friction,
                    bounciness = Mathf.Clamp01(RLBall.Restitution * UrlConfig.BounceMul),
                    frictionCombine = PhysicsMaterialCombine.Maximum,
                    bounceCombine = PhysicsMaterialCombine.Maximum,
                };
                _col.sharedMaterial = mat;
            }
            else
            {
                _col.sharedMaterial = PhysicsSetup.BallMaterial;
            }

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

            Debug.Log($"[RocketBall] hyper={hyperHeatseeker} minSpeedUu={HyperMinSpeedUu:F0} maxSpeedUu={HyperMaxSpeedUu:F0} turn={HyperHomingTurnRate} bounceMul={UrlConfig.BounceMul}");
            return true;
        }

        void RegisterCar(RocketCar c)
        {
            if (c == null || c.HitCollider == null) return;
            if (_carCols.Add(c.HitCollider.GetInstanceID())) c.HitCollider.hasModifiableContacts = true;
        }

        void OnDestroy()
        {
            if (_subscribed)
            {
                Physics.ContactModifyEvent -= OnContactModify;
                Physics.ContactModifyEventCCD -= OnContactModify;
            }
        }

        static readonly Color GlowColorNormal = new Color(0.35f, 1f, 0.95f);
        static readonly Color GlowColorHyper = new Color(1.0f, 0.22f, 0.04f);

        void UpdateGlow()
        {
            if (_mat == null) return;
            float pulse = Mathf.Clamp01((Time.time % 0.7f - 0.55f) * 10f);
            var baseCol = hyperHeatseeker ? GlowColorHyper : GlowColorNormal;
            float intensity = hyperHeatseeker ? (3.2f + 8f * pulse) : (1.6f + 4f * pulse);
            _mat.SetColor("_EmissionColor", baseCol * intensity);
        }

        void BuildVisual()
        {
            _model = new GameObject("BallModel").transform;
            _model.SetParent(_go.transform, false);
            var prefab = Resources.Load<GameObject>("Ball/Ball_DefaultBall00");
            var baseMat = Resources.Load<Material>("Materials/Ball");
            Material mat = null;
            if (baseMat != null)
            {
                mat = new Material(baseMat) { name = "RW_Ball" };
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
                    inst.transform.position = -b.center * k;
                }
                foreach (var r in rs)
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    r.receiveShadows = true;
                    if (mat != null)
                    {
                        var ms = new Material[r.sharedMaterials.Length];
                        for (int i = 0; i < ms.Length; i++) ms[i] = mat;
                        r.sharedMaterials = ms;
                    }
                }
            }
            else
            {
                inst = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(inst.GetComponent<Collider>());
                inst.transform.localScale = Vector3.one * VisualRadius * 2f;
                var r = inst.GetComponent<Renderer>();
                if (mat != null) { mat.color = new Color(0.95f, 0.65f, 0.12f); r.sharedMaterial = mat; }
            }
            inst.transform.SetParent(_model, true);
            SetLayerRecursive(inst, 0);
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        void Update()
        {
            if (car == null) return;
            UpdateGlow();
            if (car.input != null && car.input.BallPressed) Summon();
            if (!Exists) return;
            var d = _rb.position - car.transform.position;
            if (d.sqrMagnitude > LostDistance * LostDistance || _rb.position.y < -50f) Summon();
        }

        public void ApplyVisual(float alpha)
        {
            if (!Exists || _model == null) return;
            _model.SetPositionAndRotation(
                Vector3.LerpUnclamped(_prevPos, _currPos, alpha),
                Quaternion.Slerp(_prevRot, _currRot, alpha));
        }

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

        void ApplyHyperHeatseeker()
        {
            float minSpeed = HyperMinSpeedUu * RL.UuToBt;
            float maxSpeed = HyperMaxSpeedUu * RL.UuToBt;
            var v = _rb.linearVelocity;
            float speed = v.magnitude;

            Vector3 target = car != null ? car.transform.position + Vector3.up * 1.2f : _rb.position + Vector3.forward * 50f;
            Vector3 toTarget = target - _rb.position;
            float dist = toTarget.magnitude;
            Vector3 desiredDir = dist > 0.5f ? toTarget / dist : (speed > 1e-3f ? v.normalized : Vector3.forward);

            if (speed < 1e-3f)
            {
                _rb.linearVelocity = desiredDir * minSpeed;
                return;
            }

            Vector3 currentDir = v / speed;

            // Aggressive turn: stronger up close
            float turnScale = Mathf.Lerp(1.6f, 0.9f, Mathf.Clamp01(dist / 120f));
            float maxRadians = HyperHomingTurnRate * turnScale * Tick;
            Vector3 newDir = Vector3.RotateTowards(currentDir, desiredDir, maxRadians, 0f);

            float newSpeed = Mathf.Max(speed, minSpeed);

            float align = Vector3.Dot(currentDir, desiredDir);
            if (align < 0.995f)
            {
                float accel = HyperHomingAccelUu * RL.UuToBt * Tick;
                newSpeed = Mathf.Min(newSpeed + accel, maxSpeed);
            }

            // Soft speed floor every tick so it never “feels normal”
            if (newSpeed < minSpeed * 0.98f) newSpeed = minSpeed;

            _rb.linearVelocity = newDir * newSpeed;
        }

        public void CarPreTick(RocketCar car)
        {
            if (!Exists) return;
            RegisterCar(car);
            if (_tick <= car.ballExtraTick + RLBall.ExtraImpulseMinTickGap - 1) return;

            var hb = car.HitCollider;
            var ht = hb.transform;
            var center = ht.TransformPoint(hb.center);
            var half = hb.size * 0.5f;
            var inv = Quaternion.Inverse(ht.rotation);
            var p = _rb.position;
            var local = inv * (p - center);
            var cl = new Vector3(
                Mathf.Clamp(local.x, -half.x, half.x),
                Mathf.Clamp(local.y, -half.y, half.y),
                Mathf.Clamp(local.z, -half.z, half.z));
            var closest = center + ht.rotation * cl;
            var away = p - closest;
            float dist = away.magnitude - ColliderRadius;
            var n = away.sqrMagnitude > 1e-8f ? away.normalized : (p - center).normalized;
            var relV = _rb.linearVelocity - car.PhysVelocity;
            float closing = Mathf.Max(0f, -Vector3.Dot(relV, n)) * Tick;
            if (dist - closing > 0.04f) return;

            var carRot = car.Body.rotation;
            var relPos = (PhysicsSetup.ToSim(p) - PhysicsSetup.ToSim(car.Body.position)) * RL.BtToUu;
            var relVel = PhysicsSetup.ToSim(relV) * RL.BtToUu;
            var fwd = PhysicsSetup.ToSim(carRot * Vector3.forward);
            var dv = RLBall.ExtraHitVelocity(relPos, relVel, fwd);
            if (dv.IsZero()) return;
            _rb.linearVelocity += PhysicsSetup.ToUnity(dv * RL.UuToBt);
            car.ballExtraTick = _tick;
            _hitFlag = true;
            _hitCar = car;
            _predictedContact = closest;
        }

        public void PostTick()
        {
            if (!Exists) return;
            _prevPos = _currPos; _prevRot = _currRot;
            _currPos = _rb.position; _currRot = _rb.rotation;

            if ((_touchedCar || _hitFlag) && _hitCooldown <= 0f)
            {
                float dBall = (_rb.linearVelocity - _velBefore).magnitude * RL.BtToUu;
                float threshold = hyperHeatseeker ? 600f : 260f;
                if (dBall > threshold)
                {
                    float intensity = Mathf.Min(1f, 0.2f + dBall / (hyperHeatseeker ? 10000f : 3200f));
                    var at = _touchedCar ? _contactPoint : _predictedContact;
                    if (_sparks != null) _sparks.Spawn(at, intensity);
                    _hitCooldown = hyperHeatseeker ? 0.1f : 0.3f;
                }
            }
            _touchedCar = false; _touchCar = null; _hitCar = null;
        }

        public void ReportCarContact(RocketCar car, Vector3 point)
        {
            _touchedCar = true;
            _touchCar = car;
            _contactPoint = point;
        }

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
