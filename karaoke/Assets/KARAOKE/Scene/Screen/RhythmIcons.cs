using System.Collections.Generic;
using UnityEngine;

namespace Karaoke
{
    /// <summary>
    /// 音ゲーのアイコン用スプライトをコードで作る（外部の画像ファイルは使わない）。
    /// 矢印は「色の光彩 → 白いフチ → 上が明るいグラデーションの塗り＋ツヤ」の順に重ねた絵にする。
    /// </summary>
    public static class RhythmIcons
    {
        const int ArrowSize = 128;
        /// <summary>矢印の本体がテクスチャに占める割合（残りは光彩の余白）。</summary>
        public const float ArrowBodyRatio = 0.62f;

        static readonly Dictionary<(int, Color), Sprite> arrows = new Dictionary<(int, Color), Sprite>();
        static Sprite halo, sparkle;

        // 上向き矢印の形（中心が原点、高さ・幅とも約 1）。下向きは y を反転して使う。
        static readonly Vector2[] ArrowShape =
        {
            new Vector2(0f, 0.5f),
            new Vector2(0.5f, 0.02f),
            new Vector2(0.19f, 0.02f),
            new Vector2(0.19f, -0.46f),
            new Vector2(-0.19f, -0.46f),
            new Vector2(-0.19f, 0.02f),
            new Vector2(-0.5f, 0.02f),
        };

        /// <summary>光る矢印。direction は +1 で上向き、-1 で下向き。色はテクスチャに焼き込む。</summary>
        public static Sprite Arrow(int direction, Color color)
        {
            var key = (direction > 0 ? 1 : -1, color);
            if (arrows.TryGetValue(key, out var cached) && cached != null) return cached;

            int n = ArrowSize;
            float body = n * ArrowBodyRatio;         // 矢印の大きさ（px）
            float round = n * 0.035f;                // 角の丸み
            float outline = n * 0.045f;              // 白いフチの太さ
            float glow = n * 0.17f;                  // 光彩の広がり
            Color light = Color.Lerp(color, Color.white, 0.45f);
            Color dark = Color.Lerp(color, Color.black, 0.2f);
            var shape = new Vector2[ArrowShape.Length];
            for (int i = 0; i < shape.Length; i++)
                shape[i] = new Vector2(ArrowShape[i].x, ArrowShape[i].y * key.Item1);

            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var u = new Vector2((x + 0.5f - n * 0.5f) / body, (y + 0.5f - n * 0.5f) / body);
                float d = SignedDistance(u, shape) * body - round; // px、内側がマイナス

                float cover = Mathf.Clamp01(0.5f - d);             // フチを含む形
                float inner = Mathf.Clamp01(0.5f - (d + outline)); // 塗りの部分
                // 塗り: 上が明るいグラデーション＋上半分にツヤ
                float v = Mathf.Clamp01(u.y + 0.5f);
                Color fill = Color.Lerp(dark, light, v);
                float gloss = Mathf.Clamp01((u.y - 0.02f) * 6f) * 0.35f;
                fill = Color.Lerp(fill, Color.white, gloss);
                Color shapeCol = Color.Lerp(Color.white, fill, inner);

                // 外側の光彩
                float g = d > 0f ? Mathf.Pow(1f - Mathf.Clamp01(d / glow), 2.2f) * 0.75f : 0f;
                float a = cover + g * (1f - cover);
                Color c = a > 0f
                    ? (shapeCol * cover + Color.Lerp(color, light, 0.3f) * g * (1f - cover)) / a
                    : Color.clear;
                c.a = a;
                px[y * n + x] = c;
            }
            var sprite = MakeSprite("RhythmArrow", n, px);
            arrows[key] = sprite;
            return sprite;
        }

        /// <summary>ぼんやり光る丸（白。Image の色で染める）。</summary>
        public static Sprite Halo
        {
            get
            {
                if (halo != null) return halo;
                const int n = 64;
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2f);
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
                halo = MakeSprite("RhythmHalo", n, px);
                return halo;
            }
        }

        /// <summary>4方向に光が伸びるきらめき（白）。</summary>
        public static Sprite Sparkle
        {
            get
            {
                if (sparkle != null) return sparkle;
                const int n = 64;
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Abs((x + 0.5f) / n * 2f - 1f), dy = Mathf.Abs((y + 0.5f) / n * 2f - 1f);
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ray = Mathf.Clamp01(0.035f / (dx * dy + 0.012f) - 0.4f);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r * 3f), 2f);
                    float a = Mathf.Clamp01(Mathf.Max(ray, core) * Mathf.Clamp01(1f - r));
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
                sparkle = MakeSprite("RhythmSparkle", n, px);
                return sparkle;
            }
        }

        static Sprite MakeSprite(string name, int n, Color[] px)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
            tex.SetPixels(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }

        /// <summary>多角形までの符号付き距離（内側がマイナス）。</summary>
        static float SignedDistance(Vector2 p, Vector2[] poly)
        {
            float best = float.MaxValue;
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                Vector2 a = poly[j], b = poly[i];
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (p - (a + ab * t)).sqrMagnitude);
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            float dist = Mathf.Sqrt(best);
            return inside ? -dist : dist;
        }
    }
}
