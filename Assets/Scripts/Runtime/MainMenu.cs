using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace RocketWorld
{
    /// <summary>
    /// Five plain buttons (PLAY, GARAGE, TRAINING, SHOP, ROCKET PASS) laid out pixel for pixel on a 1344 x 756 reference image:
    /// same size and position as the reference, scaled with the screen height (so on a 16:9 screen it matches the image exactly).
    /// They do nothing yet: listen to <see cref="Clicked"/> to hook an action to each one.
    /// Hover: the hovered button gets a dark grey block joining it to the left edge of the screen and the orange block slides in left to
    /// right, with a white brick at its leading edge that shrinks away; then two thin yellow streaks sweep along its top and bottom edges,
    /// pause 1 s and repeat. The buttons above the hovered one turn white, the ones below stay dim.
    /// </summary>
    public class MainMenu : MonoBehaviour
    {
        /// <summary>Fired with the button's label when it is pressed.</summary>
        public static event System.Action<string> Clicked;

        // Reference image: 1344 x 756 px, origin top-left.
        const float RefW = 1344f, RefH = 756f;
        const float X = 20f, W = 298f, H = 62f;                                   // every button: left edge, width, height
        static readonly string[] Labels = { "PLAY", "GARAGE", "TRAINING", "SHOP", "ROCKET PASS" };
        static readonly float[] CenterY = { 270f, 332.5f, 395f, 457.5f, 520f };   // vertical centre of each row, from the top
        const float TextLeft = 32f;                                               // text starts at x = 52 in the reference
        const int FontSize = 43;                                                  // Garage Display caps are ~0.69 em tall: 43 -> ~30 px caps as in the reference
        const float BlockH = 65f;                                                 // orange block height (298 x 65 in the reference)
        const float StreakThickness = 3.5f;                                        // the thin yellow lines on the block's top / bottom edges
        const float TopStreakLen = 64f, BottomStreakLen = 72f;                      // measured on the reference (about 0.215 / 0.24 of the block)
        static readonly Color BandColor = new Color(0.227f, 0.204f, 0.27f, 0.96f); // dark grey-violet, sampled from the reference

        static readonly List<RectTransform> Rects = new List<RectTransform>();
        /// <summary>Index of the button under the pointer, or -1.</summary>
        public static int Hovered = -1;

        /// <summary>True when a screen position (pixels, origin bottom-left) is over one of the buttons.</summary>
        public static bool Covers(Vector2 screenPos)
        {
            for (int i = 0; i < Rects.Count; i++)
                if (Rects[i] != null && RectTransformUtility.RectangleContainsScreenPoint(Rects[i], screenPos, null)) return true;
            return false;
        }

        void Awake()
        {
            EnsureEventSystem();
            Build();
        }

        static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindFirstObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
#endif
        }

        void Build()
        {
            Rects.Clear();
            var cgo = new GameObject("MainMenu");
            cgo.transform.SetParent(transform, false);
            var canvas = cgo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 90;
            var scaler = cgo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RefW, RefH);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;                                       // scale = screen height / 756
            cgo.AddComponent<GraphicRaycaster>();

            var font = GameFont.Get();
            var orange = MakeSprite("UI/menu_highlight_selected");
            var streak = MakeStreakSprite();
            Hovered = -1;
            for (int i = 0; i < Labels.Length; i++)
            {
                string label = Labels[i];
                var go = new GameObject("Button " + label);
                go.transform.SetParent(cgo.transform, false);
                var rt = go.AddComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(W, H);
                rt.anchoredPosition = new Vector2(X, -(CenterY[i] - H * 0.5f));

                var hit = go.AddComponent<Image>();                               // invisible hit area (the whole button rectangle)
                hit.color = new Color(1f, 1f, 1f, 0f);
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = hit;
                btn.transition = Selectable.Transition.None;
                var nav = btn.navigation; nav.mode = Navigation.Mode.None; btn.navigation = nav;
                btn.onClick.AddListener(() => Clicked?.Invoke(label));

                var fx = go.AddComponent<MenuButton>();
                fx.index = i;
                // back to front: dark band to the screen edge, orange block, white brick at the block's leading edge
                fx.band = RectImage(go.transform, "Band", BandColor, -X, X + 14f);   // from the left edge of the screen to just under the block
                fx.fill = BlockImage(go.transform, "Orange", orange, Color.white);
                fx.brick = RectImage(go.transform, "Brick", Color.white, 0f, 0f);

                var tgo = new GameObject("Label");
                tgo.transform.SetParent(go.transform, false);
                var t = tgo.AddComponent<Text>();
                t.text = label; t.font = font; t.fontSize = FontSize; t.fontStyle = FontStyle.Normal;
                t.alignment = TextAnchor.MiddleLeft; t.color = Color.white; t.raycastTarget = false;
                t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
                var trt = (RectTransform)tgo.transform;
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(TextLeft, 0f); trt.offsetMax = Vector2.zero;
                fx.label = t;

                // two thin pale-yellow streaks lying on the block's top and bottom edges (as in the reference)
                fx.noodleTop = Streak(go.transform, "StreakTop", streak, TopStreakLen, out fx.noodleTopImg);
                fx.noodleBottom = Streak(go.transform, "StreakBottom", streak, BottomStreakLen, out fx.noodleBottomImg);

                Rects.Add(rt);
            }
        }

        // ------------------------------------------------------------------------------------------------ pieces

        /// <summary>The orange block (or its white silhouette) placed over the button: 298 x 65 px in the reference, centred on the row.</summary>
        static Image BlockImage(Transform parent, string name, Sprite sprite, Color color)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            var img = g.AddComponent<Image>();
            img.sprite = sprite; img.color = color; img.raycastTarget = false;
            img.type = Image.Type.Filled; img.fillMethod = Image.FillMethod.Horizontal; img.fillOrigin = (int)Image.OriginHorizontal.Left;
            img.fillAmount = 0f; img.enabled = false;
            var rt = (RectTransform)g.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(W, BlockH);
            rt.anchoredPosition = new Vector2(0f, (BlockH - H) * 0.5f);
            return img;
        }

        /// <summary>A plain coloured rectangle as tall as the block, x / width in button-local reference pixels.</summary>
        static Image RectImage(Transform parent, string name, Color color, float x, float width)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            var img = g.AddComponent<Image>();
            img.color = color; img.raycastTarget = false; img.enabled = false;
            var rt = (RectTransform)g.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, BlockH);
            rt.anchoredPosition = new Vector2(x, (BlockH - H) * 0.5f);
            return img;
        }

        static RectTransform Streak(Transform parent, string name, Sprite sprite, float length, out Image img)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            img = g.AddComponent<Image>();
            img.sprite = sprite; img.color = new Color(1f, 0.86f, 0.32f, 0f); img.raycastTarget = false; img.enabled = false;
            var rt = (RectTransform)g.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(length, StreakThickness);
            return rt;
        }

        static Sprite MakeSprite(string resource)
        {
            var tex = Resources.Load<Texture2D>(resource);
            if (tex == null) { Debug.LogWarning("[RocketWorld] missing menu texture: " + resource); return null; }
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        /// <summary>Thin horizontal line, bright in the middle and fading out at both ends (white; tinted yellow by the Image).</summary>
        static Sprite MakeStreakSprite()
        {
            const int w = 128, h = 8;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float vy = 1f - Mathf.Abs((y + 0.5f) / h * 2f - 1f);                   // soft top / bottom edge
                vy = Mathf.Clamp01(vy * 1.6f);
                for (int x = 0; x < w; x++)
                {
                    float ux = 1f - Mathf.Abs((x + 0.5f) / w * 2f - 1f);              // 0 at the ends, 1 in the middle
                    float a = Mathf.Clamp01(ux * 3f) * vy;
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }
    }

    /// <summary>Hover behaviour of one menu button: orange block entry, shrinking white brick, travelling yellow streaks, text colours.</summary>
    public class MenuButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public int index;
        public Text label;
        public Image fill, brick, band;
        public RectTransform noodleTop, noodleBottom;
        public Image noodleTopImg, noodleBottomImg;

        const float EnterTime = 0.30f, ExitTime = 0.12f;       // block entry / exit, seconds
        const float BrickWidth = 26f;                          // white brick width at the start of the entry (px)
        const float BandAlpha = 0.96f;
        const float StreakTravel = 0.85f, StreakGap = 1.0f;    // one left-to-right pass, then 1 s of nothing
        const float W = 298f, H = 62f, BlockH = 65f;
        const float TopLen = 64f, BotLen = 72f;
        static readonly Color White = Color.white;
        static readonly Color Dark = new Color(0.17f, 0.10f, 0.07f, 1f);   // text on the orange block
        static readonly Color Dim = new Color(0.42f, 0.42f, 0.42f, 0.55f); // buttons below the hovered one: off and dark

        float _t, _loop;
        Color _col = Color.white;

        public void OnPointerEnter(PointerEventData e) { MainMenu.Hovered = index; }
        public void OnPointerExit(PointerEventData e) { if (MainMenu.Hovered == index) MainMenu.Hovered = -1; }

        static float Smooth(float v) { v = Mathf.Clamp01(v); return v * v * (3f - 2f * v); }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            bool hov = MainMenu.Hovered == index;
            _t = Mathf.MoveTowards(_t, hov ? 1f : 0f, dt / (hov ? EnterTime : ExitTime));
            float e = Smooth(_t);

            // orange block slides in from the left; the white brick at its left end shrinks to nothing as the block reaches full size
            fill.fillAmount = e; fill.enabled = e > 0.001f;
            // dark band joining the button to the left edge of the screen, fading in with the block
            float ba = Mathf.Clamp01(e * 2.5f);
            var bc = band.color; bc.a = BandAlpha * ba; band.color = bc; band.enabled = ba > 0.001f;
            // white brick at the block's leading edge: starts as a vertical slab, narrows as the block advances, gone when the block is complete
            float bw = hov ? BrickWidth * (1f - e) : 0f;
            brick.enabled = bw > 0.3f;
            if (brick.enabled) { var brt = brick.rectTransform; brt.anchoredPosition = new Vector2(e * W, brt.anchoredPosition.y); brt.sizeDelta = new Vector2(bw, brt.sizeDelta.y); }

            // text: dark on the orange block, white above the hovered button, dim below it
            if (hov) { label.color = Color.Lerp(White, Dark, Mathf.InverseLerp(0.15f, 0.55f, e)); _col = label.color; }
            else
            {
                Color target = MainMenu.Hovered < 0 || index < MainMenu.Hovered ? White : Dim;
                _col = Color.Lerp(_col, target, 1f - Mathf.Exp(-14f * dt));
                label.color = _col;
            }

            // yellow streaks on the top and bottom edges: start once the block is complete, sweep left to right, vanish for 1 s, repeat
            bool show = hov && _t >= 1f;
            if (show) _loop += dt; else _loop = 0f;
            float c = _loop % (StreakTravel + StreakGap);
            if (show && c < StreakTravel)
            {
                float u = Smooth(c / StreakTravel);
                float a = Mathf.Clamp01(c / StreakTravel / 0.12f) * Mathf.Clamp01((1f - c / StreakTravel) / 0.12f);
                float xt = Mathf.Lerp(TopLen * 0.5f + 10f, W - TopLen * 0.5f - 14f, u);
                float xb = Mathf.Lerp(BotLen * 0.5f - 6f, W - BotLen * 0.5f - 22f, u);   // the lower one trails a little, as in the reference
                noodleTop.anchoredPosition = new Vector2(xt, (BlockH - H) * 0.5f - 2f);             // on the block's top edge
                noodleBottom.anchoredPosition = new Vector2(xb, -(H + (BlockH - H) * 0.5f) + 2f);   // on the block's bottom edge
                SetAlpha(noodleTopImg, a); SetAlpha(noodleBottomImg, a);
            }
            else { SetAlpha(noodleTopImg, 0f); SetAlpha(noodleBottomImg, 0f); }
        }

        static void SetAlpha(Image img, float a)
        {
            var c = img.color; c.a = a; img.color = c; img.enabled = a > 0.001f;
        }
    }
}
