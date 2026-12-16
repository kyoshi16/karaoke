using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Karaoke
{
    /// <summary>
    /// 音程バー表示（UGUI）。この GameObject の RectTransform が表示領域になる。
    /// 子要素（五線・バー・カーソル）は Setup 時にコードで生成する。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class PitchBarView : MonoBehaviour
    {
        public enum ScrollMode
        {
            /// <summary>ページ単位で切り替わり、カーソルが左から右へ動く。楽曲データにページ設定があればそれに従う。</summary>
            Page,
            /// <summary>カーソル固定でバーが右から左へ流れる。</summary>
            Scroll
        }

        [Header("表示")]
        public ScrollMode mode = ScrollMode.Page;
        [Tooltip("画面に表示する秒数（Page モードでページ設定が無い曲では1ページの長さ）")]
        public float visibleSeconds = 8f;
        [Range(0f, 1f), Tooltip("Scroll モードでのカーソル位置（左端 0 〜 右端 1）")]
        public float cursorPosition = 0.5f;
        [Tooltip("曲の最低音/最高音の上下に空ける余白（半音）")]
        public float pitchPadding = 2f;
        public float minBarHeight = 24f;
        public float maxBarHeight = 30f;
        public float borderWidth = 2f;
        [Tooltip("横線の間隔（半音）。0 ならバーの太さに近い間隔を自動で選ぶ。線は音の高さに固定され、間隔ごとの音のバーが線と線の間にちょうど収まる")]
        public int staffStep = 0;

        [Header("色")]
        public Color staffColor = new Color(1f, 1f, 1f, 0.6f);
        public Color unsungFill = new Color(0.12f, 0.12f, 0.12f, 0.95f);
        public Color unsungBorder = new Color(0.85f, 0.85f, 0.85f, 1f);
        public Color sungFill = new Color(0.80f, 0.95f, 1f, 1f);
        public Color sungBorder = Color.white;
        public Color cursorColor = Color.white;
        public Color cursorGlowColor = new Color(0.6f, 0.85f, 1f, 0.45f);

        class Bar
        {
            public PitchNote note;
            public RectTransform root;
            public RectTransform fillMask;
            public RectTransform fillContent;
            public float lastProgress = -1f;
            public float lastWidth = -1f;
        }

        readonly List<Bar> bars = new List<Bar>();
        readonly Dictionary<PitchNote, Bar> barByNote = new Dictionary<PitchNote, Bar>();
        RectTransform area;
        RectTransform staffLayer;
        readonly List<RectTransform> staffLines = new List<RectTransform>();
        RectTransform barLayer;
        RectTransform cursor;
        KaraokeSongData songData;
        float pitchLow, pitchHigh;
        float lastHeight = -1f;

        public void Setup(KaraokeSongData song)
        {
            area = (RectTransform)transform;
            for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
            bars.Clear();
            barByNote.Clear();
            lastHeight = -1f;

            staffLayer = KaraokeUIUtil.CreateRect("Staff", transform);
            KaraokeUIUtil.Stretch(staffLayer);
            staffLines.Clear();

            barLayer = KaraokeUIUtil.CreateRect("Bars", transform);
            KaraokeUIUtil.Stretch(barLayer);
            barLayer.gameObject.AddComponent<RectMask2D>();

            if (song == null || !song.TryGetPitchRange(out int min, out int max))
            {
                min = 55;
                max = 72;
            }
            pitchLow = min - pitchPadding;
            pitchHigh = max + pitchPadding;
            if (pitchHigh - pitchLow < 12f)
            {
                float c = (pitchHigh + pitchLow) * 0.5f;
                pitchLow = c - 6f;
                pitchHigh = c + 6f;
            }

            songData = song;
            if (song != null)
                foreach (var n in song.notes)
                {
                    var bar = CreateBar(n);
                    bars.Add(bar);
                    barByNote[n] = bar;
                }

            cursor = KaraokeUIUtil.CreateRect("Cursor", transform);
            cursor.anchorMin = new Vector2(0f, 0f);
            cursor.anchorMax = new Vector2(0f, 1f);
            cursor.pivot = new Vector2(0.5f, 0.5f);
            cursor.sizeDelta = new Vector2(4f, 16f);
            var glow = KaraokeUIUtil.CreateImage("Glow", cursor, cursorGlowColor, KaraokeUIUtil.RoundedSprite, 6f).rectTransform;
            KaraokeUIUtil.Stretch(glow, -5f);
            var core = KaraokeUIUtil.CreateImage("Core", cursor, cursorColor).rectTransform;
            KaraokeUIUtil.Stretch(core);
        }

        /// <summary>
        /// 画面に出ているノートの左端中央の位置（この RectTransform の左下を原点とする座標）と、バーの太さ。
        /// ノートが表示されていなければ false。SetTime の後に呼ぶ。
        /// </summary>
        public bool TryGetNotePosition(PitchNote note, out Vector2 position, out float barHeight)
        {
            position = Vector2.zero;
            barHeight = 0f;
            if (note == null || !barByNote.TryGetValue(note, out var bar) || bar.root == null) return false;
            if (!bar.root.gameObject.activeInHierarchy) return false;
            position = bar.root.anchoredPosition;
            barHeight = bar.root.sizeDelta.y;
            return true;
        }

        Bar CreateBar(PitchNote note)
        {
            var bar = new Bar { note = note };
            bar.root = KaraokeUIUtil.CreateRect("Note", barLayer);
            bar.root.anchorMin = bar.root.anchorMax = Vector2.zero;
            bar.root.pivot = new Vector2(0f, 0.5f);

            var sprite = KaraokeUIUtil.RoundedSprite;
            float radius = maxBarHeight * 0.5f;
            KaraokeUIUtil.Stretch(KaraokeUIUtil.CreateImage("Border", bar.root, unsungBorder, sprite, radius).rectTransform);
            KaraokeUIUtil.Stretch(KaraokeUIUtil.CreateImage("Fill", bar.root, unsungFill, sprite, radius).rectTransform, borderWidth);

            bar.fillMask = KaraokeUIUtil.CreateRect("SungMask", bar.root);
            bar.fillMask.gameObject.AddComponent<RectMask2D>();
            bar.fillMask.anchorMin = new Vector2(0f, 0f);
            bar.fillMask.anchorMax = new Vector2(0f, 1f);
            bar.fillMask.pivot = new Vector2(0f, 0.5f);
            bar.fillMask.sizeDelta = Vector2.zero;
            // RectMask2D は縁取りの外側を切らないよう少し広げる
            bar.fillMask.offsetMin = new Vector2(0f, -2f);
            bar.fillMask.offsetMax = new Vector2(0f, 2f);

            bar.fillContent = KaraokeUIUtil.CreateRect("Sung", bar.fillMask);
            bar.fillContent.anchorMin = new Vector2(0f, 0f);
            bar.fillContent.anchorMax = new Vector2(0f, 1f);
            bar.fillContent.pivot = new Vector2(0f, 0.5f);
            bar.fillContent.offsetMin = new Vector2(0f, 2f);
            bar.fillContent.offsetMax = new Vector2(0f, -2f);
            KaraokeUIUtil.Stretch(KaraokeUIUtil.CreateImage("Border", bar.fillContent, sungBorder, sprite, radius).rectTransform);
            KaraokeUIUtil.Stretch(KaraokeUIUtil.CreateImage("Fill", bar.fillContent, sungFill, sprite, radius).rectTransform, borderWidth);

            bar.root.gameObject.SetActive(false);
            return bar;
        }

        /// <summary>現在の再生位置（秒）を反映する。毎フレーム呼ぶ。</summary>
        public void SetTime(float t)
        {
            if (area == null) return;
            var rect = area.rect;
            float w = rect.width, h = rect.height;
            if (w <= 0f || h <= 0f) return;

            float semitone = h / (pitchHigh - pitchLow);
            float barH = Mathf.Clamp(semitone, minBarHeight, maxBarHeight);
            bool heightChanged = !Mathf.Approximately(h, lastHeight);
            lastHeight = h;
            if (heightChanged) UpdateStaff(semitone, barH);

            float windowStart, cursorX, windowLength = visibleSeconds;
            bool cursorVisible = true;
            int pageIndex = -1;
            bool insidePage = false;
            if (mode == ScrollMode.Page && songData != null)
                pageIndex = songData.FindPage(t, out insidePage);

            if (pageIndex >= 0)
            {
                // 楽曲データのページ設定に従う。ページの外（前奏・間奏・後奏）はバーもカーソルも出さない。
                // ただし次のページの開始 pagePreviewSeconds 秒前からは、そのページのバーだけ先に見せる。
                var page = songData.pages[pageIndex];
                bool show = !songData.IsAccompaniment(t);
                if (barLayer.gameObject.activeSelf != show) barLayer.gameObject.SetActive(show);
                if (!show)
                {
                    if (cursor.gameObject.activeSelf) cursor.gameObject.SetActive(false);
                    return;
                }
                windowStart = page.start;
                windowLength = Mathf.Max(0.1f, page.Duration);
                cursorX = Mathf.Clamp01((t - windowStart) / windowLength) * w;
                cursorVisible = insidePage;
            }
            else if (mode == ScrollMode.Page)
            {
                if (!barLayer.gameObject.activeSelf) barLayer.gameObject.SetActive(true);
                windowStart = Mathf.Floor(t / visibleSeconds) * visibleSeconds;
                cursorX = (t - windowStart) / visibleSeconds * w;
            }
            else
            {
                if (!barLayer.gameObject.activeSelf) barLayer.gameObject.SetActive(true);
                windowStart = t - cursorPosition * visibleSeconds;
                cursorX = cursorPosition * w;
            }
            float windowEnd = windowStart + windowLength;
            float pxPerSec = w / windowLength;


            foreach (var bar in bars)
            {
                var n = bar.note;
                bool visible = n.end > windowStart && n.start < windowEnd;
                if (bar.root.gameObject.activeSelf != visible) bar.root.gameObject.SetActive(visible);
                if (!visible) continue;

                float x0 = (n.start - windowStart) * pxPerSec;
                float bw = Mathf.Max(barH * 0.5f, n.Duration * pxPerSec);
                float y = (n.pitch - pitchLow) * semitone;
                bar.root.anchoredPosition = new Vector2(x0, y);
                if (heightChanged || !Mathf.Approximately(bw, bar.lastWidth))
                {
                    bar.root.sizeDelta = new Vector2(bw, barH);
                    bar.fillContent.sizeDelta = new Vector2(bw, bar.fillContent.sizeDelta.y);
                    bar.lastWidth = bw;
                    bar.lastProgress = -1f;
                }

                float p = Mathf.Clamp01((t - n.start) / Mathf.Max(0.0001f, n.Duration));
                if (!Mathf.Approximately(p, bar.lastProgress))
                {
                    bar.fillMask.sizeDelta = new Vector2(p * bw, bar.fillMask.sizeDelta.y);
                    bar.lastProgress = p;
                }
            }

            if (cursor.gameObject.activeSelf != cursorVisible) cursor.gameObject.SetActive(cursorVisible);
            cursor.anchoredPosition = new Vector2(cursorX, 0f);
        }

        /// <summary>
        /// 横線を音の高さの目盛りに合わせて引く。間隔 step 半音で、音 step*k のバーが線と線の真ん中に来る位置
        /// （step*k ± step/2）に線を置く。バーと同じ式で y を出すので、同じ音は常に線と同じ関係で表示される。
        /// </summary>
        void UpdateStaff(float semitone, float barH)
        {
            int step = staffStep > 0 ? staffStep : Mathf.Max(1, Mathf.RoundToInt(barH / semitone));
            float half = step * 0.5f;
            int kMin = Mathf.CeilToInt((pitchLow + half) / step);
            int kMax = Mathf.FloorToInt((pitchHigh + half) / step);
            int count = 0;
            for (int k = kMin; k <= kMax; k++)
            {
                float y = (k * step - half - pitchLow) * semitone;
                if (count >= staffLines.Count)
                {
                    var line = KaraokeUIUtil.CreateImage("Line", staffLayer, staffColor).rectTransform;
                    line.anchorMin = new Vector2(0f, 0f);
                    line.anchorMax = new Vector2(1f, 0f);
                    line.pivot = new Vector2(0.5f, 0.5f);
                    line.sizeDelta = new Vector2(0f, 1.5f);
                    staffLines.Add(line);
                }
                var rt = staffLines[count++];
                rt.gameObject.SetActive(true);
                rt.anchoredPosition = new Vector2(0f, y);
            }
            for (int i = count; i < staffLines.Count; i++) staffLines[i].gameObject.SetActive(false);
        }
    }
}
