using System;
using System.Collections.Generic;
using UnityEngine;

namespace Karaoke.EditorTools
{
    /// <summary>
    /// ノート一覧の JSON（{"notes":[{"start","end","pitch","velocity"}, ...]}）を音程バーに変換する。
    /// start/end は秒、pitch は MIDI ノート番号。
    /// </summary>
    public static class NoteJsonImporter
    {
        [Serializable]
        class JsonNote
        {
            public float start;
            public float end;
            public int pitch;
            public int velocity = 100;
        }

        [Serializable]
        class JsonRoot
        {
            public List<JsonNote> notes;
        }

        [Serializable]
        public class Settings
        {
            public int minMidi = 48;      // C3
            public int maxMidi = 84;      // C6
            public int minVelocity = 0;
            public float minLength = 0.03f;
            /// <summary>時間が重なるノートは velocity の大きい方だけ残す（主旋律を1本にする）。</summary>
            public bool monophonic = true;
        }

        public class Result
        {
            public List<PitchNote> notes = new List<PitchNote>();
            public int total;
            public int droppedRange;
            public int droppedVelocity;
            public int droppedShort;
            public int droppedOverlap;
        }

        public static Result Import(string json, Settings s)
        {
            var root = JsonUtility.FromJson<JsonRoot>(json);
            if (root == null || root.notes == null) throw new FormatException("\"notes\" 配列が見つかりません。");

            var r = new Result { total = root.notes.Count };
            var kept = new List<JsonNote>();
            foreach (var n in root.notes)
            {
                if (n.pitch < s.minMidi || n.pitch > s.maxMidi) { r.droppedRange++; continue; }
                if (n.velocity < s.minVelocity) { r.droppedVelocity++; continue; }
                if (n.end - n.start < s.minLength) { r.droppedShort++; continue; }
                kept.Add(n);
            }
            kept.Sort((a, b) => a.start != b.start ? a.start.CompareTo(b.start) : b.velocity.CompareTo(a.velocity));

            if (s.monophonic)
            {
                var mono = new List<JsonNote>();
                foreach (var n in kept)
                {
                    var prev = mono.Count > 0 ? mono[mono.Count - 1] : null;
                    if (prev == null || n.start >= prev.end - 0.005f) { mono.Add(n); continue; }

                    // 重なり: 強い方を残し、弱い方ははみ出した部分だけ残す
                    if (n.velocity > prev.velocity)
                    {
                        prev.end = n.start;
                        if (prev.end - prev.start < s.minLength) { mono.RemoveAt(mono.Count - 1); r.droppedOverlap++; }
                        mono.Add(n);
                    }
                    else if (n.end - prev.end >= s.minLength)
                    {
                        n.start = prev.end;
                        mono.Add(n);
                    }
                    else r.droppedOverlap++;
                }
                kept = mono;
            }

            foreach (var n in kept) r.notes.Add(new PitchNote(n.start, n.end, n.pitch));
            return r;
        }
    }
}
