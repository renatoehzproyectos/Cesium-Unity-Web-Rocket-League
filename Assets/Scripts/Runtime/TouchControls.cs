using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;
#endif

namespace RocketWorld
{
    /// <summary>
    /// On-screen controls for phones / tablets: a floating joystick on the left half of the screen (up / down = throttle and pitch,
    /// left / right = steer, yaw and air roll direction) and two buttons on the right (JUMP and BOOST). Multi-touch: every control is
    /// tracked by its own finger. Shown on mobile platforms, or as soon as a touch is seen on any device.
    /// </summary>
    public class TouchControls : MonoBehaviour
    {
        /// <summary>Joystick deflection, each axis -1..1 (x right, y up), dead zone already removed.</summary>
        public Vector2 Stick { get; private set; }
        public bool Jump { get; private set; }
        public bool Boost { get; private set; }
        /// <summary>True while the touch UI is in use (it is visible).</summary>
        public bool Active => _visible;

        const float Dead = 0.10f;

        Canvas _canvas;
        RectTransform _joyBase, _joyKnob, _jumpBtn, _boostBtn;
        Image _jumpImg, _boostImg, _baseImg, _knobImg;
        bool _visible, _built;
        int _joyId = -1;
        Vector2 _joyCenter, _joyDefault;
        float _joyRadius, _jumpR, _boostR;
        Vector2 _jumpPos, _boostPos;
        int _lastW, _lastH;

        static Sprite _circle, _ring;

        void Awake()
        {
#if ENABLE_INPUT_SYSTEM
            EnhancedTouchSupport.Enable();
#endif
            _visible = Application.isMobilePlatform;
        }

        void OnDestroy()
        {
#if ENABLE_INPUT_SYSTEM
            EnhancedTouchSupport.Disable();
#endif
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            var touches = Touch.activeTouches;
            if (!_visible && touches.Count > 0) _visible = true;
            if (!_visible) { Stick = Vector2.zero; Jump = Boost = false; return; }
            EnsureBuilt();
            if (Screen.width != _lastW || Screen.height != _lastH) Layout();

            bool jump = false, boost = false, joyAlive = false;
            Vector2 stick = Vector2.zero;
            for (int i = 0; i < touches.Count; i++)
            {
                var t = touches[i];
                bool ended = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
                Vector2 p = t.screenPosition;
                if (t.touchId == _joyId)
                {
                    if (ended) continue;
                    joyAlive = true;
                    var d = (p - _joyCenter) / _joyRadius;
                    if (d.magnitude > 1f) d.Normalize();
                    stick = d;
                    continue;
                }
                if (ended) continue;
                if (_joyId < 0 && t.phase == TouchPhase.Began && p.x < Screen.width * 0.5f && !OnButton(p) && !MainMenu.Covers(p))
                {
                    _joyId = t.touchId; joyAlive = true;
                    var safe = Screen.safeArea;
                    _joyCenter = new Vector2(Mathf.Clamp(p.x, safe.xMin + _joyRadius, Screen.width * 0.5f), Mathf.Clamp(p.y, safe.yMin + _joyRadius, safe.yMax - _joyRadius));
                    continue;
                }
                if ((p - _jumpPos).sqrMagnitude <= _jumpR * _jumpR * 1.56f) jump = true;
                else if ((p - _boostPos).sqrMagnitude <= _boostR * _boostR * 1.56f) boost = true;
            }
            if (!joyAlive) _joyId = -1;

            // dead zone with the remaining range rescaled to 0..1
            float m = stick.magnitude;
            Stick = m < Dead ? Vector2.zero : stick / m * Mathf.Clamp01((m - Dead) / (1f - Dead));
            Jump = jump; Boost = boost;
            UpdateVisuals();
#endif
        }

        bool OnButton(Vector2 p)
        {
            return (p - _jumpPos).sqrMagnitude <= _jumpR * _jumpR * 1.56f || (p - _boostPos).sqrMagnitude <= _boostR * _boostR * 1.56f;
        }

        // ---------------------------------------------------------------------------------------------- UI

        void EnsureBuilt()
        {
            if (_built) return;
            _built = true;
            if (_circle == null) MakeSprites();

            var go = new GameObject("TouchUI");
            go.transform.SetParent(transform, false);
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; scaler.scaleFactor = 1f;   // positions below are in screen pixels

            _joyBase = Disc("JoystickBase", _ring, out _baseImg);
            _joyKnob = Disc("JoystickKnob", _circle, out _knobImg);
            _jumpBtn = Disc("Jump", _ring, out _jumpImg); Label(_jumpBtn, "JUMP");
            _boostBtn = Disc("Boost", _ring, out _boostImg); Label(_boostBtn, "BOOST");
            Layout();
        }

        RectTransform Disc(string name, Sprite sprite, out Image img)
        {
            var g = new GameObject(name);
            g.transform.SetParent(_canvas.transform, false);
            img = g.AddComponent<Image>();
            img.sprite = sprite; img.raycastTarget = false;
            var rt = (RectTransform)g.transform;
            rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = new Vector2(0.5f, 0.5f);
            return rt;
        }

        static void Label(RectTransform parent, string text)
        {
            var g = new GameObject("Label");
            g.transform.SetParent(parent, false);
            var t = g.AddComponent<Text>();
            t.text = text; t.alignment = TextAnchor.MiddleCenter; t.raycastTarget = false;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontStyle = FontStyle.Bold; t.color = new Color(1f, 1f, 1f, 0.95f);
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            t.resizeTextForBestFit = false;
            var rt = (RectTransform)g.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        void Layout()
        {
            _lastW = Screen.width; _lastH = Screen.height;
            float h = Screen.height;
            var safe = Screen.safeArea;
            float margin = 0.05f * h;
            _joyRadius = 0.13f * h;
            _joyDefault = new Vector2(safe.xMin + margin + _joyRadius * 1.1f, safe.yMin + margin + _joyRadius * 1.1f);
            if (_joyId < 0) _joyCenter = _joyDefault;
            _jumpR = 0.105f * h; _boostR = 0.085f * h;
            _jumpPos = new Vector2(safe.xMax - margin - _jumpR, safe.yMin + margin + _jumpR);
            _boostPos = new Vector2(_jumpPos.x - _jumpR - _boostR - 0.025f * h, safe.yMin + margin + _boostR + 0.07f * h);
            _joyBase.sizeDelta = Vector2.one * _joyRadius * 2f;
            _joyKnob.sizeDelta = Vector2.one * _joyRadius * 0.9f;
            _jumpBtn.sizeDelta = Vector2.one * _jumpR * 2f; _boostBtn.sizeDelta = Vector2.one * _boostR * 2f;
            _jumpBtn.anchoredPosition = _jumpPos; _boostBtn.anchoredPosition = _boostPos;
            int fs = Mathf.RoundToInt(_boostR * 0.42f);
            foreach (var t in _jumpBtn.GetComponentsInChildren<Text>()) t.fontSize = fs;
            foreach (var t in _boostBtn.GetComponentsInChildren<Text>()) t.fontSize = fs;
        }

        void UpdateVisuals()
        {
            bool held = _joyId >= 0;
            _joyBase.anchoredPosition = _joyCenter;
            _joyKnob.anchoredPosition = _joyCenter + Stick * _joyRadius;
            _baseImg.color = new Color(1f, 1f, 1f, held ? 0.45f : 0.25f);
            _knobImg.color = new Color(1f, 1f, 1f, held ? 0.65f : 0.3f);
            _jumpImg.color = Jump ? new Color(0.35f, 0.85f, 1f, 0.95f) : new Color(1f, 1f, 1f, 0.4f);
            _boostImg.color = Boost ? new Color(1f, 0.62f, 0.15f, 0.95f) : new Color(1f, 1f, 1f, 0.4f);
        }

        static void MakeSprites()
        {
            const int n = 128;
            var disc = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var ring = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var dp = new Color32[n * n]; var rp = new Color32[n * n];
            float c = (n - 1) * 0.5f, R = n * 0.5f - 1.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float edge = Mathf.Clamp01(R - d + 0.5f);                                   // 1 px anti-aliased edge
                    byte a = (byte)(edge * 255f);
                    dp[y * n + x] = new Color32(255, 255, 255, a);
                    float inner = Mathf.Clamp01(d - (R - 6f) + 0.5f);                           // 6 px ring
                    float fill = 0.22f;                                                          // faint fill inside the ring
                    float v = Mathf.Max(inner, fill);
                    rp[y * n + x] = new Color32(255, 255, 255, (byte)(edge * v * 255f));
                }
            disc.SetPixels32(dp); disc.Apply(false, true);
            ring.SetPixels32(rp); ring.Apply(false, true);
            _circle = Sprite.Create(disc, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            _ring = Sprite.Create(ring, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
