using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// Keyboard / gamepad to RocketSim controls (steer &gt; 0 = right, yaw &gt; 0 = nose right, pitch &lt; 0 = nose down, roll &gt; 0 = roll right).
    /// </summary>
    public class CarInput : MonoBehaviour
    {
        public struct Controls
        {
            public float throttle, steer, pitch, yaw, roll;
            public bool jump, boost, handbrake;
            /// <summary>Hyper Boost: +500 % speed (key held).</summary>
            public bool hyper;
        }
        public Controls controls;
        public bool ResetPressed { get; private set; }
        public bool BallPressed { get; private set; }

        InputBindings _bindings;
        TouchControls _touch;
        Edge _eReset, _eBall;

        float Axis(CarAction a)
        {
            var b = _bindings.Get(a);
            return Mathf.Max(InputDevices.KeyValue(b.key0), InputDevices.KeyValue(b.key1), InputDevices.PadValue(b.pad));
        }

        void Awake() { _bindings = InputBindings.Load(); _touch = gameObject.AddComponent<TouchControls>(); }

        void Update()
        {
            ResetPressed = _eReset.Update(Axis(CarAction.Reset) > 0.5f);
            BallPressed = _eBall.Update(Axis(CarAction.Ball) > 0.5f);

            float th = Axis(CarAction.Accelerate) - Axis(CarAction.Brake);
            float st = Axis(CarAction.SteerRight) - Axis(CarAction.SteerLeft);
            float roll = Axis(CarAction.RollRight) - Axis(CarAction.RollLeft);
            bool jump = Axis(CarAction.Jump) > 0.5f, boost = Axis(CarAction.Boost) > 0.5f, hb = Axis(CarAction.Handbrake) > 0.5f;
            bool hyper = Axis(CarAction.HyperBoost) > 0.5f;
            // Left stick up/down also pitches the car in the air (up = nose down, like Rocket League); it does nothing on the ground.
            float stickPitch = InputDevices.LeftStick().y;
            if (_touch != null && _touch.Active)
            {
                th += _touch.Stick.y; st += _touch.Stick.x;                   // joystick: up/down = throttle (pitch in the air), left/right = steer
                jump |= _touch.Jump; boost |= _touch.Boost;
            }
            th = Mathf.Clamp(th, -1, 1); st = Mathf.Clamp(st, -1, 1);
            controls = new Controls
            {
                throttle = th, steer = st, yaw = st, pitch = -Mathf.Clamp(th + stickPitch, -1, 1), roll = Mathf.Clamp(roll, -1, 1),
                jump = jump, boost = boost, handbrake = hb, hyper = hyper,
            };
        }
    }
}
