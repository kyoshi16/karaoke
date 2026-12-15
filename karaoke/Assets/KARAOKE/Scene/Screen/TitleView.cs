using UnityEngine;
using UnityEngine.UI;

namespace Karaoke
{
    /// <summary>
    /// 曲の最初の伴奏中に、曲名（画面中央）と歌手名（画面下）を大きく表示する。
    /// UI は実行時に自分の子として作る（この RectTransform はキャンバス全体に広げておく）。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class TitleView : MonoBehaviour
    {
        [Header("表示時間")]
        [Tooltip("曲の先頭から表示する秒数（最大）")]
        public float duration = 6f;
        [Tooltip("歌い出し（音程バー・歌詞が出始める時刻）の何秒前には消すか")]
        public float hideBeforeSinging = 0.5f;
        public float fadeIn = 0.4f;
        public float fadeOut = 0.6f;

        [Header("文字")]
        [Tooltip("未指定なら OS の日本語フォントを使う")]
        public Font font;
        public int titleFontSize = 220;
        public int artistFontSize = 130;
        public FontStyle fontStyle = FontStyle.Bold;
        [Tooltip("歌手名の前に付ける文字")]
        public string artistPrefix = "♪";

        [Header("位置（キャンバスに対する割合）")]
        [Range(0f, 1f)] public float titleY = 0.5f;
        [Range(0f, 1f)] public float artistY = 0.1f;
        [Tooltip("左右の余白（px）。長い曲名はこの幅に収まるよう縮める")]
        public float sideMargin = 80f;

        [Header("色")]
        public Color textColor = new Color(0.96f, 0.96f, 0.96f, 1f);
        public Color outlineColor = new Color(0.08f, 0.08f, 0.08f, 1f);
        public float outlineWidth = 7f;
        [Tooltip("縁取りの外側の光。0 で無し")]
        public Color glowColor = new Color(1f, 1f, 1f, 0.5f);
        public float glowWidth = 0f;

        KaraokeSongData song;
        CanvasGroup group;
        Text titleText, artistText;
        float hideTime;

        Font Font => font != null ? font : KaraokeUIUtil.DefaultFont;

        public void Setup(KaraokeSongData data)
        {
            song = data;
            Build();
            titleText.text = song != null ? song.title : "";
            string artist = song != null ? song.artist : "";
            artistText.text = string.IsNullOrEmpty(artist) ? "" : artistPrefix + artist;
            hideTime = Mathf.Min(duration, FirstSingingTime() - hideBeforeSinging);
            FitWidth();
            group.alpha = 0f;
        }

        /// <summary>歌い出しの時刻（音程バーや歌詞が見え始める時刻）。</summary>
        float FirstSingingTime()
        {
            if (song == null) return 0f;
            float t = float.MaxValue;
            if (song.pages.Count > 0) t = song.pages[0].start - song.pagePreviewSeconds;
            foreach (var n in song.notes) t = Mathf.Min(t, n.start);
            foreach (var line in song.lines)
                if (line.MoraCount > 0)
                {
                    t = Mathf.Min(t, line.Start);
                    break;
                }
            return t;
        }

        /// <summary>現在の再生位置（秒）を反映する。毎フレーム呼ぶ。</summary>
        public void SetTime(float t)
        {
            if (group == null) return;
            bool empty = string.IsNullOrEmpty(titleText.text) && string.IsNullOrEmpty(artistText.text);
            float a = 0f;
            if (!empty && t < hideTime)
            {
                a = fadeIn > 0f ? Mathf.Clamp01(t / fadeIn) : 1f;
                if (fadeOut > 0f) a = Mathf.Min(a, Mathf.Clamp01((hideTime - t) / fadeOut));
                // 再生開始待ちの間（t = 0）も表示しておく
                if (t <= 0f) a = 1f;
            }
            if (!Mathf.Approximately(group.alpha, a)) group.alpha = a;
        }

        void Build()
        {
            if (group != null) return;
            group = gameObject.GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            titleText = MakeText("Title", titleFontSize, titleY);
            artistText = MakeText("Artist", artistFontSize, artistY);
        }

        Text MakeText(string name, int size, float y)
        {
            var t = KaraokeUIUtil.CreateText(name, transform, Font, size, fontStyle, textColor, TextAnchor.MiddleCenter);
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(0.5f, y);
            rt.anchorMax = new Vector2(0.5f, y);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(100f, size * 1.3f);
            // 濃い縁取り（＋必要なら外側に光）
            var outline = t.gameObject.AddComponent<ThickOutline>();
            outline.color = outlineColor;
            outline.width = outlineWidth;
            outline.glowColor = glowColor;
            outline.glowWidth = glowWidth;
            return t;
        }

        /// <summary>文字列の幅に合わせて枠を広げ、画面に収まらなければ縮める。</summary>
        void FitWidth()
        {
            float avail = ((RectTransform)transform).rect.width - sideMargin * 2f;
            foreach (var t in new[] { titleText, artistText })
            {
                var rt = t.rectTransform;
                rt.localScale = Vector3.one;
                float w = Mathf.Max(1f, t.preferredWidth);
                rt.sizeDelta = new Vector2(w, rt.sizeDelta.y);
                if (avail > 0f && w > avail)
                {
                    float s = avail / w;
                    rt.localScale = new Vector3(s, s, 1f);
                }
            }
        }

        void OnRectTransformDimensionsChange()
        {
            if (titleText != null) FitWidth();
        }
    }
}
