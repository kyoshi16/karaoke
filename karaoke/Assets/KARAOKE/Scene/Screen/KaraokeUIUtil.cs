using UnityEngine;
using UnityEngine.UI;

namespace Karaoke
{
    /// <summary>実行時に生成する UI 部品の共通処理。</summary>
    public static class KaraokeUIUtil
    {
        const int SpriteSize = 64;
        public const float SpriteBorder = 31f;

        static Sprite roundedSprite;
        static Font defaultFont;

        /// <summary>角丸（両端が半円）の 9-slice スプライト。テクスチャはコードで生成する。</summary>
        public static Sprite RoundedSprite
        {
            get
            {
                if (roundedSprite != null) return roundedSprite;
                var tex = new Texture2D(SpriteSize, SpriteSize, TextureFormat.RGBA32, false)
                {
                    name = "KaraokeRounded",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontSave
                };
                float r = SpriteSize * 0.5f;
                var px = new Color32[SpriteSize * SpriteSize];
                for (int y = 0; y < SpriteSize; y++)
                for (int x = 0; x < SpriteSize; x++)
                {
                    float dx = x + 0.5f - r, dy = y + 0.5f - r;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    byte a = (byte)(Mathf.Clamp01(r - d) * 255f);
                    px[y * SpriteSize + x] = new Color32(255, 255, 255, a);
                }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                var b = SpriteBorder;
                roundedSprite = Sprite.Create(tex, new Rect(0, 0, SpriteSize, SpriteSize), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect, new Vector4(b, b, b, b));
                roundedSprite.name = "KaraokeRounded";
                roundedSprite.hideFlags = HideFlags.DontSave;
                return roundedSprite;
            }
        }

        /// <summary>同梱の日本語フォント（Resources/KaraokeFont）。OS のフォントが使えない WebGL で使う。</summary>
        public const string BundledFontPath = "KaraokeFont";

        /// <summary>
        /// 日本語を表示できるフォント。通常は OS のフォント（Windows / macOS / Android の代表的なもの）、
        /// WebGL（ブラウザ）では OS のフォントを読めないので同梱のフォントを使う。
        /// </summary>
        public static Font DefaultFont
        {
            get
            {
                if (defaultFont != null) return defaultFont;
#if UNITY_WEBGL && !UNITY_EDITOR
                defaultFont = Resources.Load<Font>(BundledFontPath);
                if (defaultFont != null) return defaultFont;
#endif
                defaultFont = Font.CreateDynamicFontFromOSFont(new[]
                {
                    "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic",
                    "Hiragino Sans", "Hiragino Kaku Gothic ProN", "Noto Sans CJK JP", "Noto Sans JP"
                }, 64);
                return defaultFont;
            }
        }

        public static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent != null ? parent.gameObject.layer : 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        public static void Stretch(RectTransform rt, float inset = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        public static Image CreateImage(string name, Transform parent, Color color, Sprite sprite = null, float cornerRadius = 0f)
        {
            var rt = CreateRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                if (cornerRadius > 0f) img.pixelsPerUnitMultiplier = SpriteBorder / cornerRadius;
            }
            return img;
        }

        public static Text CreateText(string name, Transform parent, Font font, int size, FontStyle style, Color color,
            TextAnchor anchor)
        {
            var rt = CreateRect(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.supportRichText = false;
            return t;
        }

        public static void AddOutline(Graphic g, Color color, float distance)
        {
            if (distance <= 0f) return;
            // 4方向に影を重ねて太めの縁取りにする
            var o1 = g.gameObject.AddComponent<Outline>();
            o1.effectColor = color;
            o1.effectDistance = new Vector2(distance, -distance);
            var o2 = g.gameObject.AddComponent<Outline>();
            o2.effectColor = color;
            o2.effectDistance = new Vector2(distance * 0.7f, distance * 0.7f);
        }
    }
}
