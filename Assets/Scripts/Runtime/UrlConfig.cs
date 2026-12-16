using System;
using System.Globalization;
using UnityEngine;

namespace RocketWorld
{
    /// <summary>
    /// Reads tuning knobs from the page URL query string (WebGL) or from Application.absoluteURL.
    /// Example:
    ///   https://your-deploy/?hs=1&amp;speed=5&amp;turn=6&amp;accel=4&amp;bounce=1.5&amp;max=12
    /// </summary>
    public static class UrlConfig
    {
        static bool _parsed;

        /// <summary>Heatseeker on/off. Default true.</summary>
        public static bool Heatseeker = true;

        /// <summary>Multiplier on the base min speed (base = field-width / 10s). Default 4 → clearly faster than a car.</summary>
        public static float SpeedMul = 4f;

        /// <summary>Homing turn rate in rad/s. Default 5.</summary>
        public static float TurnRate = 5f;

        /// <summary>Extra acceleration while turning (multiplier on the internal base). Default 3.</summary>
        public static float AccelMul = 3f;

        /// <summary>World bounce multiplier on ball restitution (0.6 * bounce). Default 1.35.</summary>
        public static float BounceMul = 1.35f;

        /// <summary>Max speed as multiple of min speed. Default 10.</summary>
        public static float MaxMul = 10f;

        public static void EnsureParsed()
        {
            if (_parsed) return;
            _parsed = true;

            string url = Application.absoluteURL;
            if (string.IsNullOrEmpty(url))
            {
                Debug.Log("[UrlConfig] no absoluteURL – using defaults (hs on, speed=4, turn=5, accel=3, bounce=1.35, max=10)");
                return;
            }

            int q = url.IndexOf('?');
            if (q < 0 || q >= url.Length - 1)
            {
                Debug.Log("[UrlConfig] no query string – using defaults");
                return;
            }

            string query = url.Substring(q + 1);
            // strip hash fragment if present
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);

            foreach (var part in query.Split('&'))
            {
                if (string.IsNullOrEmpty(part)) continue;
                int eq = part.IndexOf('=');
                string key = eq >= 0 ? part.Substring(0, eq) : part;
                string val = eq >= 0 && eq < part.Length - 1 ? part.Substring(eq + 1) : "";
                key = Uri.UnescapeDataString(key).Trim().ToLowerInvariant();
                val = Uri.UnescapeDataString(val).Trim();

                switch (key)
                {
                    case "hs":
                    case "heatseeker":
                        Heatseeker = ParseBool(val, true);
                        break;
                    case "speed":
                    case "minspeed":
                    case "speedmul":
                        SpeedMul = Mathf.Clamp(ParseFloat(val, SpeedMul), 0.25f, 40f);
                        break;
                    case "turn":
                    case "turnrate":
                        TurnRate = Mathf.Clamp(ParseFloat(val, TurnRate), 0.5f, 30f);
                        break;
                    case "accel":
                    case "accelmul":
                        AccelMul = Mathf.Clamp(ParseFloat(val, AccelMul), 0.25f, 20f);
                        break;
                    case "bounce":
                    case "bouncemul":
                    case "restitution":
                        BounceMul = Mathf.Clamp(ParseFloat(val, BounceMul), 0.1f, 3f);
                        break;
                    case "max":
                    case "maxmul":
                        MaxMul = Mathf.Clamp(ParseFloat(val, MaxMul), 1.5f, 40f);
                        break;
                }
            }

            Debug.Log($"[UrlConfig] hs={Heatseeker} speed={SpeedMul} turn={TurnRate} accel={AccelMul} bounce={BounceMul} max={MaxMul}  (from {url})");
        }

        static bool ParseBool(string s, bool fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            s = s.ToLowerInvariant();
            if (s == "1" || s == "true" || s == "yes" || s == "on") return true;
            if (s == "0" || s == "false" || s == "no" || s == "off") return false;
            return fallback;
        }

        static float ParseFloat(string s, float fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return v;
            return fallback;
        }
    }
}
