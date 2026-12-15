using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Karaoke
{
    /// <summary>
    /// 歌詞表示（UGUI）。rows に並べた行枠へ歌詞行を交互に表示し、歌った部分を左から色替え（ワイプ）する。
    /// 行枠には HorizontalLayoutGroup を付けておく（左寄せ/右寄せは childAlignment で指定）。
    /// </summary>
    public class LyricsView : MonoBehaviour
    {
        [Tooltip("歌詞を表示する行枠。歌詞の行は上から順に交互に割り振られる。")]
        public RectTransform[] rows;

        [Header("文字")]
        [Tooltip("未指定なら OS の日本語フォントを使う")]
        public Font font;
        public int fontSize = 76;
        public int rubyFontSize = 28;
        public FontStyle fontStyle = FontStyle.Bold;
        public float outlineWidth = 3f;
        public float rubyOutlineWidth = 2f;
        [Tooltip("行が枠の幅に収まらないときは縮めて表示する")]
        public bool shrinkToFit = true;

        [Header("ページ表示（楽曲データにページ設定があるとき）")]
        [Tooltip("歌詞を左右中央に表示する")]
        public bool centerInPages = true;
        public int pageFontSize = 100;
        public int pageRubyFontSize = 36;

        [Header("色")]
        public Color baseColor = Color.white;
        public Color baseOutline = new Color(0f, 0f, 0f, 0.9f);
        public Color sungColor = new Color(0.12f, 0.25f, 0.9f, 1f);
        public Color sungOutline = Color.white;

        [Header("タイミング")]
        [Tooltip("楽曲データにページ設定があるとき、今のページに入っている行だけを表示する（ページが切り替わると歌詞も切り替わる）")]
        public bool followPages = true;
        [Tooltip("行が歌い出しの何秒前から表示されるか（最大）")]
        public float showLead = 6f;
        [Tooltip("歌い終わってから行を消すまでの秒数（同じ枠の次の行がそれより先に来たら入れ替わる）")]
        public float hideDelay = 1.5f;
        [Tooltip("同じ枠の前の行が歌い終わってから次の行が出るまでの秒数")]
        public float rowSwitchDelay = 0.3f;

        class UnitView
        {
            public LyricUnit unit;
            public RectTransform wipe;
            public float width;
            public float lastProgress = -1f;
        }

        /// <summary>段に出している内容: 歌詞の行 line の units[from..to)。</summary>
        class RowState
        {
            public int lineIndex = -1;
            public int from, to;
            public readonly List<UnitView> units = new List<UnitView>();
        }

        struct Segment
        {
            public int line, from, to;
        }

        KaraokeSongData song;
        float[] showTimes, hideTimes;
        int[] linePages;
        RowState[] rowStates;
        readonly List<int> pageLines = new List<int>();
        readonly List<Segment> segments = new List<Segment>();
        readonly Dictionary<int, Segment[]> wrapCache = new Dictionary<int, Segment[]>();
        float wrapCacheWidth = -1f;

        TextAnchor[] originalAlignments;
        Text measureMain, measureRuby;

        Font Font => font != null ? font : KaraokeUIUtil.DefaultFont;
        int FontSize => UsePages ? pageFontSize : fontSize;
        int RubyFontSize => UsePages ? pageRubyFontSize : rubyFontSize;

        public void Setup(KaraokeSongData data)
        {
            song = data;
            rowStates = new RowState[rows != null ? rows.Length : 0];
            for (int r = 0; r < rowStates.Length; r++)
            {
                rowStates[r] = new RowState();
                ClearRow(r);
            }
            wrapCache.Clear();
            ComputeVisibility();
            ApplyAlignment();
        }

        /// <summary>ページ表示のときは各段を左右中央寄せにする（上下の寄せ方は元の設定のまま）。</summary>
        void ApplyAlignment()
        {
            if (rows == null) return;
            if (originalAlignments == null || originalAlignments.Length != rows.Length)
            {
                originalAlignments = new TextAnchor[rows.Length];
                for (int r = 0; r < rows.Length; r++)
                {
                    var g = rows[r] != null ? rows[r].GetComponent<HorizontalOrVerticalLayoutGroup>() : null;
                    originalAlignments[r] = g != null ? g.childAlignment : TextAnchor.LowerCenter;
                }
            }
            for (int r = 0; r < rows.Length; r++)
            {
                var g = rows[r] != null ? rows[r].GetComponent<HorizontalOrVerticalLayoutGroup>() : null;
                if (g == null) continue;
                var a = originalAlignments[r];
                if (UsePages && centerInPages)
                {
                    int v = (int)a / 3; // 0: Upper, 1: Middle, 2: Lower
                    a = (TextAnchor)(v * 3 + 1);
                }
                g.childAlignment = a;
            }
        }

        void ComputeVisibility()
        {
            int count = song != null ? song.lines.Count : 0;
            int rowCount = Mathf.Max(1, rowStates.Length);
            showTimes = new float[count];
            hideTimes = new float[count];
            for (int i = 0; i < count; i++)
            {
                var line = song.lines[i];
                float show = line.Start - showLead;
                if (i >= rowCount) show = Mathf.Max(show, song.lines[i - rowCount].End + rowSwitchDelay);
                showTimes[i] = Mathf.Min(show, line.Start);
            }
            for (int i = 0; i < count; i++)
            {
                float hide = song.lines[i].End + hideDelay;
                if (i + rowCount < count) hide = Mathf.Min(hide, showTimes[i + rowCount]);
                hideTimes[i] = Mathf.Max(hide, song.lines[i].End);
            }

            // 各行がどのページに属するか（歌い出しの時刻で判定。ページの間なら次のページ）
            linePages = new int[count];
            for (int i = 0; i < count; i++)
            {
                var line = song.lines[i];
                linePages[i] = line.MoraCount > 0 ? song.FindPage(line.Start + 0.001f, out _) : -1;
            }
        }

        bool UsePages => followPages && song != null && song.pages.Count > 0;

        // ───────────────────────────── 折り返し

        float RowWidth
        {
            get
            {
                foreach (var row in rows)
                    if (row != null) return row.rect.width;
                return 0f;
            }
        }

        float MeasureUnit(LyricUnit unit)
        {
            if (measureMain == null)
            {
                var go = new GameObject("LyricMeasure", typeof(RectTransform));
                go.transform.SetParent(transform, false);
                go.SetActive(false);
                measureMain = go.AddComponent<Text>();
                var go2 = new GameObject("LyricMeasureRuby", typeof(RectTransform));
                go2.transform.SetParent(go.transform, false);
                measureRuby = go2.AddComponent<Text>();
                foreach (var m in new[] { measureMain, measureRuby })
                {
                    m.horizontalOverflow = HorizontalWrapMode.Overflow;
                    m.verticalOverflow = VerticalWrapMode.Overflow;
                    m.supportRichText = false;
                }
            }
            measureMain.font = measureRuby.font = Font;
            measureMain.fontStyle = measureRuby.fontStyle = fontStyle;
            measureMain.fontSize = FontSize;
            measureRuby.fontSize = RubyFontSize;
            measureMain.text = unit.text;
            float w = measureMain.preferredWidth;
            if (unit.HasRuby)
            {
                measureRuby.text = unit.ruby;
                w = Mathf.Max(w, measureRuby.preferredWidth);
            }
            return Mathf.Max(1f, w);
        }

        static bool IsBlank(LyricUnit u) => u.moraCount == 0 && !u.HasRuby && string.IsNullOrWhiteSpace(u.text);

        /// <summary>
        /// 行を段に分ける。幅に収まれば1段、収まらなければ2段（空白・記号の所で、なるべく左右の長さが揃う位置で切る）。
        /// </summary>
        Segment[] Wrap(int lineIndex)
        {
            float avail = RowWidth;
            if (!Mathf.Approximately(avail, wrapCacheWidth))
            {
                wrapCache.Clear();
                wrapCacheWidth = avail;
            }
            if (wrapCache.TryGetValue(lineIndex, out var cached)) return cached;

            var units = song.lines[lineIndex].units;
            int n = units.Count;
            var w = new float[n];
            float total = 0f;
            for (int i = 0; i < n; i++) total += w[i] = MeasureUnit(units[i]);

            Segment[] result;
            if (total <= avail || n < 2 || avail <= 0f)
            {
                result = new[] { new Segment { line = lineIndex, from = 0, to = n } };
            }
            else
            {
                int bestK = -1;
                float bestScore = float.MaxValue;
                float left = 0f;
                for (int k = 1; k < n; k++)
                {
                    left += w[k - 1];
                    // 区切り前後の空白は表示しない
                    int leftEnd = IsBlank(units[k - 1]) ? k - 1 : k;
                    int rightStart = IsBlank(units[k]) ? k + 1 : k;
                    if (leftEnd <= 0 || rightStart >= n) continue;
                    float lw = left - (leftEnd < k ? w[k - 1] : 0f);
                    float rw = total - left - (rightStart > k ? w[k] : 0f);
                    bool atBreak = units[k - 1].moraCount == 0 || units[k].moraCount == 0;
                    float score = Mathf.Max(lw, rw) + (atBreak ? 0f : avail * 0.25f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestK = k;
                    }
                }
                if (bestK < 0)
                {
                    result = new[] { new Segment { line = lineIndex, from = 0, to = n } };
                }
                else
                {
                    int leftEnd = IsBlank(units[bestK - 1]) ? bestK - 1 : bestK;
                    int rightStart = IsBlank(units[bestK]) ? bestK + 1 : bestK;
                    result = new[]
                    {
                        new Segment { line = lineIndex, from = 0, to = leftEnd },
                        new Segment { line = lineIndex, from = rightStart, to = n }
                    };
                }
            }
            wrapCache[lineIndex] = result;
            return result;
        }

        /// <summary>
        /// ページ表示: 今のページの行を上の段から順に並べる。長い行は2段に折り返す。
        /// 段が足りないときは歌い終わった行から押し出す。
        /// </summary>
        void CollectPageSegments(float t)
        {
            segments.Clear();
            int page = song.FindPage(t, out _);
            pageLines.Clear();
            for (int i = 0; i < linePages.Length; i++)
                if (linePages[i] == page) pageLines.Add(i);

            int rowCount = rowStates.Length;
            int first = 0;
            while (first < pageLines.Count - 1 && RowsNeeded(first) > rowCount && t >= song.lines[pageLines[first]].End)
                first++;

            for (int i = first; i < pageLines.Count; i++)
            {
                var segs = Wrap(pageLines[i]);
                int remaining = rowCount - segments.Count;
                if (remaining <= 0) break;
                if (segs.Length <= remaining) segments.AddRange(segs);
                else if (segments.Count == 0) segments.Add(new Segment { line = pageLines[i], from = 0, to = song.lines[pageLines[i]].units.Count });
                else break;
            }
        }

        int RowsNeeded(int first)
        {
            int n = 0;
            for (int i = first; i < pageLines.Count; i++) n += Wrap(pageLines[i]).Length;
            return n;
        }

        // ───────────────────────────── 更新

        /// <summary>現在の再生位置（秒）を反映する。毎フレーム呼ぶ。</summary>
        public void SetTime(float t)
        {
            if (song == null || rowStates == null) return;
            int rowCount = rowStates.Length;
            // 伴奏中（楽曲データのページ設定の外）は歌詞を出さない
            bool accompaniment = song.IsAccompaniment(t);
            bool pages = UsePages;
            if (pages && !accompaniment) CollectPageSegments(t);

            for (int r = 0; r < rowCount; r++)
            {
                var target = new Segment { line = -1 };
                if (accompaniment) { }
                else if (pages)
                {
                    if (r < segments.Count) target = segments[r];
                }
                else
                {
                    for (int i = r; i < song.lines.Count; i += rowCount)
                    {
                        if (showTimes[i] > t) break;
                        if (t < hideTimes[i]) target = new Segment { line = i, from = 0, to = song.lines[i].units.Count };
                    }
                }

                var state = rowStates[r];
                if (state.lineIndex != target.line || state.from != target.from || state.to != target.to)
                {
                    ClearRow(r);
                    state.lineIndex = target.line;
                    state.from = target.from;
                    state.to = target.to;
                    if (target.line >= 0) BuildRow(r, song.lines[target.line], target.from, target.to);
                }

                foreach (var uv in state.units)
                {
                    float p = uv.unit.Progress(t);
                    if (Mathf.Approximately(p, uv.lastProgress)) continue;
                    uv.lastProgress = p;
                    bool active = p > 0f;
                    if (uv.wipe.gameObject.activeSelf != active) uv.wipe.gameObject.SetActive(active);
                    // 歌い終わった単位は右側の縁取りまで色替えする
                    float extra = p >= 1f ? outlineWidth * 2f + FontSize * 0.15f : 0f;
                    uv.wipe.sizeDelta = new Vector2(uv.width * p + extra, 0f);
                }
            }
        }

        void ClearRow(int r)
        {
            rowStates[r].units.Clear();
            var row = rows[r];
            if (row == null) return;
            for (int i = row.childCount - 1; i >= 0; i--)
            {
                var child = row.GetChild(i).gameObject;
                child.SetActive(false); // Destroy はフレーム末なので、先にレイアウトから外す
                Destroy(child);
            }
        }

        void BuildRow(int r, LyricLine line, int from, int to)
        {
            var row = rows[r];
            if (row == null) return;
            float total = 0f;
            for (int i = from; i < to && i < line.units.Count; i++)
            {
                var uv = BuildUnit(row, line.units[i]);
                rowStates[r].units.Add(uv);
                total += uv.width;
            }
            // 枠に収まらない長い行は段ごと縮める（段の pivot を中心に縮む）
            float avail = row.rect.width;
            float s = shrinkToFit && total > avail && avail > 0f ? avail / total : 1f;
            row.localScale = new Vector3(s, s, 1f);
            LayoutRebuilder.MarkLayoutForRebuild(row);
        }

        UnitView BuildUnit(RectTransform row, LyricUnit unit)
        {
            float mainH = FontSize * 1.25f;
            float rubyH = RubyFontSize * 1.3f;

            var root = KaraokeUIUtil.CreateRect(unit.text, row);
            var baseMain = MakeMain(root, baseColor, baseOutline, unit.text);
            Text baseRuby = unit.HasRuby ? MakeRuby(root, baseColor, baseOutline, unit.ruby, mainH, rubyH) : null;

            float width = baseMain.preferredWidth;
            if (baseRuby != null) width = Mathf.Max(width, baseRuby.preferredWidth);
            width = Mathf.Max(1f, width);

            var le = root.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = mainH + rubyH;

            // 色替え用: 幅を伸ばしていくマスクの中に、歌唱済みの色の文字を重ねる
            var wipe = KaraokeUIUtil.CreateRect("Wipe", root);
            wipe.anchorMin = new Vector2(0f, 0f);
            wipe.anchorMax = new Vector2(0f, 1f);
            wipe.pivot = new Vector2(0f, 0.5f);
            wipe.anchoredPosition = Vector2.zero;
            wipe.sizeDelta = Vector2.zero;
            wipe.gameObject.SetActive(false);
            var mask = wipe.gameObject.AddComponent<RectMask2D>();
            mask.padding = new Vector4(-outlineWidth * 2f, -outlineWidth * 2f, 0f, -outlineWidth * 2f);

            var overlay = KaraokeUIUtil.CreateRect("Sung", wipe);
            overlay.anchorMin = new Vector2(0f, 0f);
            overlay.anchorMax = new Vector2(0f, 1f);
            overlay.pivot = new Vector2(0f, 0.5f);
            overlay.anchoredPosition = Vector2.zero;
            overlay.sizeDelta = new Vector2(width, 0f);
            MakeMain(overlay, sungColor, sungOutline, unit.text);
            if (unit.HasRuby) MakeRuby(overlay, sungColor, sungOutline, unit.ruby, mainH, rubyH);

            return new UnitView { unit = unit, wipe = wipe, width = width };
        }

        Text MakeMain(RectTransform parent, Color color, Color outline, string text)
        {
            var t = KaraokeUIUtil.CreateText("Text", parent, Font, FontSize, fontStyle, color, TextAnchor.MiddleCenter);
            t.text = text;
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0f, FontSize * 1.25f);
            KaraokeUIUtil.AddOutline(t, outline, outlineWidth);
            return t;
        }

        Text MakeRuby(RectTransform parent, Color color, Color outline, string ruby, float mainH, float rubyH)
        {
            var t = KaraokeUIUtil.CreateText("Ruby", parent, Font, RubyFontSize, fontStyle, color, TextAnchor.LowerCenter);
            t.text = ruby;
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, mainH - FontSize * 0.08f);
            rt.sizeDelta = new Vector2(0f, rubyH);
            KaraokeUIUtil.AddOutline(t, outline, rubyOutlineWidth);
            return t;
        }
    }
}
