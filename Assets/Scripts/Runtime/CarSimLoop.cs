using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// The fixed-tick (120 Hz) loop. Tick order is RocketSim's Arena::Step: car PreTick -> ball pre-tick -> ONE Physics.Simulate -> car PostTick.
    /// </summary>
    [DefaultExecutionOrder(-45)]
    public class CarSimLoop : MonoBehaviour
    {
        RocketCar car;
        RocketBall ball;
        public void Init(RocketCar c, RocketBall b) { car = c; ball = b; }
        const float Tick = 1f / 120f;
        float _acc;

        void Update()
        {
            if (car == null || !car.CanStep) { _acc = 0f; return; }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            _acc += dt;
            int ticks = Mathf.Min((int)(_acc / Tick), 8);
            _acc -= ticks * Tick;
            if (_acc > Tick) _acc = 0f;                                   // spiral-of-death guard
            for (int i = 0; i < ticks; i++)
            {
                car.PreStep();
                if (ball != null)
                {
                    ball.BeginTick();
                    ball.CarPreTick(car);                                 // RocketSim's extra car-ball impulse goes in before the contact solve
                }
                Physics.Simulate(Tick);
                car.PostStep();
                if (ball != null) ball.PostTick();
            }
            float a = _acc / Tick;
            car.ApplyVisual(a);
            if (ball != null) ball.ApplyVisual(a);
        }
    }
}
