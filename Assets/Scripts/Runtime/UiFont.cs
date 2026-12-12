using UnityEngine;

namespace RocketWorld
{
    /// <summary>The game-wide UI font (Garage Display, already Bold Italic). Use with FontStyle.Normal so Unity doesn't fake-bold it.</summary>
    public static class UiFont
    {
        static Font _font;
        public static Font Get()
        {
            if (_font == null) _font = Resources.Load<Font>("Fonts/GarageDisplay");
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");   // fallback
            return _font;
        }
    }
}
