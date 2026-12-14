using UnityEngine;

namespace RocketWorld
{
    /// <summary>The game's one font (Garage Display, a bold italic face already: use FontStyle.Normal so Unity does not fake another bold / italic on top).</summary>
    public static class GameFont
    {
        static Font _font;

        public static Font Get()
        {
            if (_font == null) _font = Resources.Load<Font>("Fonts/GarageDisplay");
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");   // fallback if the font asset is missing
            return _font;
        }
    }
}
