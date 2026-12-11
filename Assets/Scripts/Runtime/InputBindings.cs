using UnityEngine;

namespace RocketWorld
{
    public enum CarAction { Accelerate, Brake, SteerLeft, SteerRight, RollLeft, RollRight, Jump, Boost, Handbrake, Reset, Ball, HyperBoost }

    /// <summary>Gamepad inputs a car action can be bound to (buttons, triggers, d-pad and the four directions of each stick).</summary>
    public enum PadInput
    {
        None = 0,
        ButtonSouth, ButtonEast, ButtonWest, ButtonNorth,
        LeftShoulder, RightShoulder, LeftTrigger, RightTrigger,
        LeftStickPress, RightStickPress, Start, Select,
        DpadUp, DpadDown, DpadLeft, DpadRight,
        LeftStickUp, LeftStickDown, LeftStickLeft, LeftStickRight,
        RightStickUp, RightStickDown, RightStickLeft, RightStickRight,
    }

    /// <summary>Fixed control map (keyboard: two keys per action, plus one gamepad input). No rebinding UI in this minimal build.</summary>
    public class InputBindings
    {
        public struct Binding { public string key0, key1; public PadInput pad; }

        public static Binding Default(CarAction a)
        {
            switch (a)
            {
                case CarAction.Accelerate: return new Binding { key0 = "W", key1 = "UpArrow", pad = PadInput.RightTrigger };
                case CarAction.Brake: return new Binding { key0 = "S", key1 = "DownArrow", pad = PadInput.LeftTrigger };
                case CarAction.SteerLeft: return new Binding { key0 = "A", key1 = "LeftArrow", pad = PadInput.LeftStickLeft };
                case CarAction.SteerRight: return new Binding { key0 = "D", key1 = "RightArrow", pad = PadInput.LeftStickRight };
                case CarAction.RollLeft: return new Binding { key0 = "Q", pad = PadInput.LeftShoulder };
                case CarAction.RollRight: return new Binding { key0 = "E", pad = PadInput.RightShoulder };
                case CarAction.Jump: return new Binding { key0 = "Space", pad = PadInput.ButtonSouth };
                case CarAction.Boost: return new Binding { key0 = "LeftShift", key1 = "RightShift", pad = PadInput.ButtonEast };
                case CarAction.Handbrake: return new Binding { key0 = "LeftCtrl", key1 = "X", pad = PadInput.ButtonWest };
                case CarAction.Reset: return new Binding { key0 = "R", pad = PadInput.Select };
                case CarAction.Ball: return new Binding { key0 = "B", pad = PadInput.RightStickPress };
                default: return new Binding { key0 = "H", pad = PadInput.DpadUp };   // HyperBoost
            }
        }

        public static InputBindings Load() => new InputBindings();
        public Binding Get(CarAction a) => Default(a);
    }
}
