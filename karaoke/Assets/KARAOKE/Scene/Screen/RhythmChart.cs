using System.Collections.Generic;
using UnityEngine;

namespace Karaoke
{
    public enum RhythmJudgement
    {
        Perfect,
        Good,
        Miss,
    }

    /// <summary>入力が必要な1か所（音程が切り替わるノートの頭）。</summary>
    public class RhythmTarget
    {
        /// <summary>入力すべき時刻（切り替わった先のノートの開始時刻）。</summary>
        public float time;
        /// <summary>+1 = 上（W）、-1 = 下（S）。</summary>
        public int direction;
        /// <summary>切り替わった先のノート。</summary>
        public PitchNote note;
    }

    /// <summary>音程バーから、上下入力の譜面を作る。</summary>
    public static class RhythmChart
    {
        /// <summary>
        /// 難しい: 音程が変わるたびに入力する。
        /// 普通: 音程の動く向き（上/下）が前回から変わったときだけ入力する。上がり続ける間は入力不要。
        /// ただし前のノートとの間が <paramref name="phraseGap"/> 秒以上空いたら新しいフレーズとして扱い、
        /// 最初の切り替わりは向きにかかわらず入力が必要になる。0 以下ならフレーズで区切らない。
        /// 音程バーのページが切り替わって最初のノートは入力不要（前のページのノートと比べない）。
        /// ページの区切りもフレーズの区切りと同じく扱い、普通モードの向きの記憶をリセットする。
        /// </summary>
        /// <param name="autoPageSeconds">
        /// 楽曲データにページ設定が無いときの1ページの秒数（音程バーの Page モードの表示秒数）。0 以下ならページで区切らない。
        /// </param>
        public static List<RhythmTarget> Build(KaraokeSongData song, KaraokeDifficulty difficulty, float phraseGap,
            float autoPageSeconds = 0f)
        {
            var result = new List<RhythmTarget>();
            if (song == null || song.notes.Count < 2) return result;

            var notes = new List<PitchNote>(song.notes);
            notes.Sort((a, b) => a.start.CompareTo(b.start));

            int lastDirection = 0;
            for (int i = 1; i < notes.Count; i++)
            {
                var prev = notes[i - 1];
                var cur = notes[i];
                if (PageKey(song, prev.start, autoPageSeconds) != PageKey(song, cur.start, autoPageSeconds))
                {
                    lastDirection = 0;
                    continue;
                }
                if (phraseGap > 0f && cur.start - prev.end >= phraseGap) lastDirection = 0;
                if (cur.pitch == prev.pitch) continue;

                int direction = cur.pitch > prev.pitch ? 1 : -1;
                bool need = difficulty == KaraokeDifficulty.Hard || direction != lastDirection;
                lastDirection = direction;
                if (need) result.Add(new RhythmTarget { time = cur.start, direction = direction, note = cur });
            }
            return result;
        }

        /// <summary>時刻 t のノートが表示されるページを表す値（同じページなら同じ値）。</summary>
        static int PageKey(KaraokeSongData song, float t, float autoPageSeconds)
        {
            if (song.pages.Count > 0)
            {
                int i = song.FindPage(t, out bool inside);
                return inside ? i : -(i + 1) - 1000000; // ページ外のノートはページ内のどれとも別扱い
            }
            if (autoPageSeconds > 0f) return Mathf.FloorToInt(t / autoPageSeconds);
            return 0;
        }
    }
}
