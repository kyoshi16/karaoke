using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Video;

namespace Karaoke
{
    /// <summary>1本の音程バー（ノート）。時間は楽曲先頭からの秒。</summary>
    [Serializable]
    public class PitchNote
    {
        public float start;
        public float end;
        /// <summary>MIDI ノート番号（60 = C4）。</summary>
        public int pitch = 60;
        /// <summary>true のとき直前のノートと同じ音節（伸ばし・こぶし）として扱い、歌詞を割り当てない。</summary>
        public bool tie;

        public float Duration => end - start;

        public PitchNote() { }

        public PitchNote(float start, float end, int pitch, bool tie = false)
        {
            this.start = start;
            this.end = end;
            this.pitch = pitch;
            this.tie = tie;
        }
    }

    /// <summary>音程バー表示の1ページ（この時間範囲のバーを1画面に表示する）。</summary>
    [Serializable]
    public class PitchPage
    {
        public float start;
        public float end;

        public float Duration => end - start;

        public PitchPage() { }

        public PitchPage(float start, float end)
        {
            this.start = start;
            this.end = end;
        }
    }

    /// <summary>歌詞の表示単位（かな1音・ルビ付き漢字・記号など）。</summary>
    [Serializable]
    public class LyricUnit
    {
        public string text = "";
        public string ruby = "";
        /// <summary>この単位が消費する音節（＝タイ以外のノート）の数。0 は記号・空白。</summary>
        public int moraCount;
        /// <summary>各音節の開始/終了時刻（ワイプ用）。長さ = moraCount。</summary>
        public float[] moraStarts = Array.Empty<float>();
        public float[] moraEnds = Array.Empty<float>();
        /// <summary>moraCount = 0 の単位が色替えされる時刻。</summary>
        public float instantTime;

        public bool HasRuby => !string.IsNullOrEmpty(ruby);

        public float Start => moraCount > 0 && moraStarts.Length > 0 ? moraStarts[0] : instantTime;
        public float End => moraCount > 0 && moraEnds.Length > 0 ? moraEnds[moraEnds.Length - 1] : instantTime;

        /// <summary>時刻 t におけるワイプ進行度 0..1。音節ごとに均等幅で、休符中は止まる。</summary>
        public float Progress(float t)
        {
            if (moraCount <= 0 || moraStarts.Length == 0) return t >= instantTime ? 1f : 0f;
            float sum = 0f;
            int n = moraStarts.Length;
            for (int i = 0; i < n; i++)
            {
                float s = moraStarts[i], e = moraEnds[i];
                if (t >= e) sum += 1f;
                else if (t > s) sum += (t - s) / Mathf.Max(0.0001f, e - s);
            }
            return sum / n;
        }
    }

    [Serializable]
    public class LyricLine
    {
        /// <summary>ルビ記法を含む元の行テキスト。</summary>
        public string source = "";
        public List<LyricUnit> units = new List<LyricUnit>();

        public float Start => units.Count > 0 ? units[0].Start : 0f;
        public float End => units.Count > 0 ? units[units.Count - 1].End : 0f;

        public int MoraCount
        {
            get
            {
                int n = 0;
                foreach (var u in units) n += u.moraCount;
                return n;
            }
        }
    }

    /// <summary>1曲分のカラオケデータ（音源・音程バー・歌詞）。</summary>
    [CreateAssetMenu(menuName = "KARAOKE/Song Data", fileName = "NewKaraokeSong")]
    public class KaraokeSongData : ScriptableObject
    {
        public string title = "";
        public string artist = "";
        public AudioClip audioClip;

        [Tooltip("背景動画（音程バーと下の帯の間に表示）。未設定なら背景の既定の動画")]
        public VideoClip backgroundVideo;
        [Tooltip("背景動画のファイルパス/URL（backgroundVideo が無いとき）。相対パスは StreamingAssets から")]
        public string backgroundVideoUrl = "";

        [Tooltip("表示を音に対してずらす秒数。プラスで表示が早くなる。")]
        public float displayOffset;

        public List<PitchNote> notes = new List<PitchNote>();

        [Tooltip("音程バーのページ分け（空なら一定秒数ごとに自動で切り替え）。")]
        public List<PitchPage> pages = new List<PitchPage>();

        [Min(0f), Tooltip("ページの外（前奏・間奏）から、次のページの音程バーと歌詞を先に見せる秒数。0 なら歌い出しまで何も出さない。")]
        public float pagePreviewSeconds = 1.5f;

        [TextArea(5, 30)]
        [Tooltip("歌詞（1行 = 表示1行）。ルビは {漢字|かんじ}、音節数指定は {文字|ルビ|数}。")]
        public string lyricsSource = "";

        public List<LyricLine> lines = new List<LyricLine>();

        public float Length
        {
            get
            {
                float len = audioClip != null ? audioClip.length : 0f;
                foreach (var n in notes) len = Mathf.Max(len, n.end);
                return len;
            }
        }

        public void SortNotes()
        {
            notes.Sort((a, b) => a.start.CompareTo(b.start));
        }

        public void SortPages()
        {
            pages.Sort((a, b) => a.start.CompareTo(b.start));
        }

        /// <summary>
        /// 時刻 t に表示するページ。範囲内のページがなければ次に来るページ（最後を過ぎたら最後のページ）。
        /// inside は t がそのページの範囲内かどうか。ページが無ければ -1。
        /// </summary>
        public int FindPage(float t, out bool inside)
        {
            inside = false;
            if (pages.Count == 0) return -1;
            for (int i = 0; i < pages.Count; i++)
            {
                var p = pages[i];
                if (t < p.start) return i;
                if (t < p.end)
                {
                    inside = true;
                    return i;
                }
            }
            return pages.Count - 1;
        }

        /// <summary>
        /// 時刻 t が伴奏（どのページにも入らず、次のページの先見せ時間でもない）なら true。
        /// ページ設定が無い曲では常に false。伴奏中は音程バー・カーソル・歌詞を表示しない。
        /// </summary>
        public bool IsAccompaniment(float t)
        {
            int i = FindPage(t, out bool inside);
            if (i < 0 || inside) return false;
            var p = pages[i];
            return !(t < p.start && p.start - t <= pagePreviewSeconds);
        }

        public bool TryGetPitchRange(out int min, out int max)
        {
            min = int.MaxValue;
            max = int.MinValue;
            foreach (var n in notes)
            {
                if (n.pitch < min) min = n.pitch;
                if (n.pitch > max) max = n.pitch;
            }
            return notes.Count > 0;
        }
    }
}
