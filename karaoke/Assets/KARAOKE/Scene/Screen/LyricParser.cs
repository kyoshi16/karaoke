using System;
using System.Collections.Generic;
using System.Text;

namespace Karaoke
{
    /// <summary>
    /// 歌詞テキストを表示単位に分解する。
    /// 記法:
    ///   {引|ひ}き{返|かえ}す   … ルビ。音節数はルビの読みから自動計算
    ///   永遠(とわ) / 永遠（とわ） … 漢字の直後のかっこ（中身がかなのとき）もルビ。(とわ|1) で音節数指定
    ///   {瞬間|しゅんかん|3}     … 音節数を明示（3つの音程バーを割り当てる）
    ///   {Love||1}              … ルビなしで音節数だけ指定
    /// 自動ルール:
    ///   かな1文字 = 1音節（ゃゅょぁぃぅぇぉ・っ は直前の文字に含める）、ー・ん は1音節
    ///   ルビなし漢字 = 1文字1音節、英数字の連続 = 1音節、記号・空白 = 0音節
    /// </summary>
    public static class LyricParser
    {
        const string SmallKana = "ぁぃぅぇぉゃゅょゎゕゖァィゥェォャュョヮヵヶ";

        public static List<LyricLine> Parse(string source)
        {
            var lines = new List<LyricLine>();
            if (string.IsNullOrEmpty(source)) return lines;
            foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
            {
                var trimmed = raw.Trim();
                if (trimmed.Length == 0) continue;
                lines.Add(new LyricLine { source = trimmed, units = ParseLine(trimmed) });
            }
            return lines;
        }

        public static List<LyricUnit> ParseLine(string line)
        {
            var units = new List<LyricUnit>();
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (c == '{')
                {
                    int close = line.IndexOf('}', i + 1);
                    if (close > i)
                    {
                        var parts = line.Substring(i + 1, close - i - 1).Split('|');
                        var u = new LyricUnit { text = parts[0], ruby = parts.Length > 1 ? parts[1] : "" };
                        if (parts.Length > 2 && int.TryParse(parts[2].Trim(), out int n)) u.moraCount = Math.Max(0, n);
                        else u.moraCount = CountMorae(u.HasRuby ? u.ruby : u.text);
                        units.Add(u);
                        i = close + 1;
                        continue;
                    }
                }

                if (IsKana(c))
                {
                    bool attach = (IsSmallKana(c) || IsSokuon(c)) && units.Count > 0 && IsKanaUnit(units[units.Count - 1]);
                    if (attach) units[units.Count - 1].text += c;
                    else units.Add(new LyricUnit { text = c.ToString(), moraCount = 1 });
                    i++;
                }
                else if (IsKanji(c))
                {
                    // 漢字(よみ) / 漢字（よみ） の形ならルビ。直前に続く漢字すべてにルビがかかる
                    int j = i;
                    while (j < line.Length && IsKanji(line[j])) j++;
                    if (TryParenRuby(line, j, out string ruby, out int count, out int next))
                    {
                        units.Add(new LyricUnit { text = line.Substring(i, j - i), ruby = ruby, moraCount = count });
                        i = next;
                    }
                    else
                    {
                        units.Add(new LyricUnit { text = c.ToString(), moraCount = 1 });
                        i++;
                    }
                }
                else if (IsAlnum(c))
                {
                    int j = i;
                    while (j < line.Length && (IsAlnum(line[j]) || line[j] == '\'')) j++;
                    units.Add(new LyricUnit { text = line.Substring(i, j - i), moraCount = 1 });
                    i = j;
                }
                else
                {
                    // 記号・空白は 0 音節。連続する記号は1単位にまとめる
                    var last = units.Count > 0 ? units[units.Count - 1] : null;
                    if (last != null && last.moraCount == 0 && !last.HasRuby && !IsOpenBracket(c)) last.text += c;
                    else units.Add(new LyricUnit { text = c.ToString(), moraCount = 0 });
                    i++;
                }
            }
            return units;
        }

        /// <summary>
        /// line[pos] から始まる (よみ) / （よみ） / (よみ|数) を読む。中身がかなでなければルビとみなさない。
        /// </summary>
        static bool TryParenRuby(string line, int pos, out string ruby, out int count, out int next)
        {
            ruby = "";
            count = 0;
            next = pos;
            if (pos >= line.Length) return false;
            char open = line[pos];
            char closeChar = open == '(' ? ')' : open == '（' ? '）' : '\0';
            if (closeChar == '\0') return false;
            int close = line.IndexOf(closeChar, pos + 1);
            if (close <= pos + 1) return false;

            var parts = line.Substring(pos + 1, close - pos - 1).Split('|');
            string reading = parts[0].Trim();
            if (reading.Length == 0) return false;
            foreach (char k in reading)
                if (!IsKana(k)) return false;

            ruby = reading;
            if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int n)) count = Math.Max(0, n);
            else count = CountMorae(reading);
            next = close + 1;
            return true;
        }

        /// <summary>かな文字列を音節に分割する（例: しゅんかん → しゅ/ん/か/ん）。</summary>
        public static List<string> SplitMorae(string kana)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(kana)) return list;
            var sb = new StringBuilder();
            foreach (char c in kana)
            {
                if ((IsSmallKana(c) || IsSokuon(c)) && sb.Length > 0)
                {
                    sb.Append(c);
                    continue;
                }
                if (char.IsWhiteSpace(c)) continue;
                if (sb.Length > 0) list.Add(sb.ToString());
                sb.Clear();
                sb.Append(c);
            }
            if (sb.Length > 0) list.Add(sb.ToString());
            return list;
        }

        public static int CountMorae(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int count = 0;
            foreach (var u in ParseLine(s)) count += u.moraCount;
            return count;
        }

        static bool IsKanaUnit(LyricUnit u) => !u.HasRuby && u.text.Length > 0 && IsKana(u.text[0]);
        static bool IsSmallKana(char c) => SmallKana.IndexOf(c) >= 0;
        static bool IsSokuon(char c) => c == 'っ' || c == 'ッ';
        static bool IsKana(char c) => (c >= 'ぁ' && c <= 'ゖ') || (c >= 'ァ' && c <= 'ヺ') || c == 'ー' || c == 'ゔ';
        static bool IsKanji(char c) => (c >= '一' && c <= '鿿') || (c >= '㐀' && c <= '䶿') || c == '々' || c == '〆';
        static bool IsAlnum(char c) => char.IsLetterOrDigit(c) && c < '　' || (c >= '０' && c <= 'ｚ');
        static bool IsOpenBracket(char c) => "「『（(【〈《[“‘".IndexOf(c) >= 0;
    }

    /// <summary>音程バー（ノート）の並びに歌詞の音節を先頭から順に割り当て、タイミングを確定させる。</summary>
    public static class LyricTimingAssigner
    {
        public struct Result
        {
            public int moraCount;      // 歌詞の総音節数
            public int headNoteCount;  // タイ以外のノート数
            public int unassignedMora; // ノートが足りず割り当てられなかった音節
            /// <summary>ノートごとの表示ラベル（エディタ用）。notes と同じ並び。</summary>
            public string[] noteLabels;
        }

        public static Result Assign(KaraokeSongData song)
        {
            song.SortNotes();
            return Assign(song.notes, song.lines);
        }

        /// <param name="notes">開始時刻順に並んだノート</param>
        public static Result Assign(List<PitchNote> notes, List<LyricLine> lines)
        {
            var result = new Result { noteLabels = new string[notes.Count] };
            foreach (var n in notes) if (!n.tie) result.headNoteCount++;

            int ni = 0;
            float lastTime = 0f;
            foreach (var line in lines)
            {
                foreach (var unit in line.units)
                {
                    int m = unit.moraCount;
                    result.moraCount += m;
                    unit.moraStarts = new float[m];
                    unit.moraEnds = new float[m];
                    var labels = MoraLabels(unit);
                    for (int k = 0; k < m; k++)
                    {
                        if (ni < notes.Count)
                        {
                            result.noteLabels[ni] = labels[k];
                            float s = notes[ni].start, e = notes[ni].end;
                            ni++;
                            while (ni < notes.Count && notes[ni].tie)
                            {
                                result.noteLabels[ni] = "〜";
                                e = notes[ni].end;
                                ni++;
                            }
                            unit.moraStarts[k] = s;
                            unit.moraEnds[k] = e;
                            lastTime = e;
                        }
                        else
                        {
                            unit.moraStarts[k] = lastTime;
                            unit.moraEnds[k] = lastTime;
                            result.unassignedMora++;
                        }
                    }
                }
            }

            // 0 音節の単位（記号・空白）: 行頭側は次の音節の開始、それ以外は直前の音節の終了で色替え
            float prevLineEnd = 0f;
            foreach (var line in lines)
            {
                var units = line.units;
                for (int i = 0; i < units.Count; i++)
                {
                    if (units[i].moraCount > 0) continue;
                    float t = float.NaN;
                    for (int j = i - 1; j >= 0 && float.IsNaN(t); j--)
                        if (units[j].moraCount > 0) t = units[j].End;
                    for (int j = i + 1; j < units.Count && float.IsNaN(t); j++)
                        if (units[j].moraCount > 0) t = units[j].Start;
                    units[i].instantTime = float.IsNaN(t) ? prevLineEnd : t;
                }
                if (units.Count > 0) prevLineEnd = line.End;
            }
            return result;
        }

        static string[] MoraLabels(LyricUnit unit)
        {
            int m = unit.moraCount;
            var labels = new string[m];
            if (m == 0) return labels;
            var split = LyricParser.SplitMorae(unit.HasRuby ? unit.ruby : unit.text);
            if (split.Count == m && (unit.HasRuby || m > 1))
            {
                for (int k = 0; k < m; k++) labels[k] = split[k];
            }
            else
            {
                labels[0] = unit.HasRuby ? unit.ruby : unit.text;
                for (int k = 1; k < m; k++) labels[k] = "・";
            }
            return labels;
        }
    }
}
