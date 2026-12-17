using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Karaoke.EditorTools
{
    /// <summary>
    /// Standard MIDI File (.mid, format 0/1) を読み、ノートを秒単位に変換する最小限のパーサ。
    /// テンポ変更（全トラックのテンポイベントを合算）と SMPTE タイムベースに対応。
    /// </summary>
    public static class MidiFileParser
    {
        public class Note
        {
            public int track;
            public int channel;
            public int pitch;
            public int velocity;
            public double start;
            public double end;
        }

        public class TrackInfo
        {
            public int index;
            public string name = "";
            public int noteCount;
            public int minPitch = int.MaxValue;
            public int maxPitch = int.MinValue;
            public readonly HashSet<int> channels = new HashSet<int>();
        }

        public class Result
        {
            public int format;
            public int division;
            public double initialTempoBpm = 120;
            public List<TrackInfo> tracks = new List<TrackInfo>();
            public List<Note> notes = new List<Note>();
        }

        struct TempoEvent { public long tick; public int usPerQuarter; }

        struct RawNote
        {
            public int track, channel, pitch, velocity;
            public long startTick, endTick;
        }

        public static Result Parse(string path) => Parse(File.ReadAllBytes(path));

        public static Result Parse(byte[] data)
        {
            var r = new Reader(data);
            string magic = r.ReadAscii(4);
            if (magic == "RIFF" && data.Length >= 12)
            {
                string form = Encoding.ASCII.GetString(data, 8, 4);
                if (form == "WAVE")
                    throw new FormatException("このファイルは拡張子が .mid ですが、中身は WAV 音声です。MIDI データ（ノート情報）は含まれていません。DAW などから MIDI として書き出し直してください。");
                if (form != "RMID") throw new FormatException($"MIDI ファイルではありません（RIFF/{form}）。");
                // RIFF MIDI: "data" チャンクの中身が SMF
                r.pos = 12;
                while (true)
                {
                    string id = r.ReadAscii(4);
                    int len = r.ReadByte() | (r.ReadByte() << 8) | (r.ReadByte() << 16) | (r.ReadByte() << 24);
                    if (id == "data") break;
                    r.pos += len + (len & 1);
                }
                magic = r.ReadAscii(4);
            }
            if (magic != "MThd") throw new FormatException("MIDI ファイルではありません（MThd が見つかりません）。");
            int headerLen = r.ReadInt32();
            int format = r.ReadUInt16();
            int ntrks = r.ReadUInt16();
            int division = r.ReadUInt16();
            r.pos += headerLen - 6;

            var result = new Result { format = format, division = division };
            var tempos = new List<TempoEvent>();
            var raw = new List<RawNote>();

            for (int t = 0; t < ntrks && r.pos < data.Length; t++)
            {
                // 未知のチャンクは読み飛ばす
                string id = r.ReadAscii(4);
                int len = r.ReadInt32();
                if (id != "MTrk") { r.pos += len; t--; continue; }

                int end = Math.Min(r.pos + len, data.Length);
                var info = new TrackInfo { index = t };
                result.tracks.Add(info);
                ParseTrack(r, end, t, info, tempos, raw);
                r.pos = end;
            }

            // tick → 秒
            tempos.Sort((a, b) => a.tick.CompareTo(b.tick));
            if (tempos.Count > 0) result.initialTempoBpm = 60000000.0 / tempos[0].usPerQuarter;
            Func<long, double> toSec = BuildTickToSeconds(division, tempos);

            foreach (var n in raw)
            {
                result.notes.Add(new Note
                {
                    track = n.track, channel = n.channel, pitch = n.pitch, velocity = n.velocity,
                    start = toSec(n.startTick), end = toSec(n.endTick),
                });
                var info = result.tracks.Find(x => x.index == n.track);
                info.noteCount++;
                info.channels.Add(n.channel);
                info.minPitch = Math.Min(info.minPitch, n.pitch);
                info.maxPitch = Math.Max(info.maxPitch, n.pitch);
            }
            result.notes.Sort((a, b) => a.start != b.start ? a.start.CompareTo(b.start) : a.pitch.CompareTo(b.pitch));
            return result;
        }

        static void ParseTrack(Reader r, int end, int trackIndex, TrackInfo info, List<TempoEvent> tempos, List<RawNote> raw)
        {
            long tick = 0;
            int status = 0;
            // (channel, pitch) ごとに開いているノート（同音の重複は FIFO で閉じる）
            var open = new Dictionary<int, Queue<RawNote>>();

            while (r.pos < end)
            {
                tick += r.ReadVarLen();
                int b = r.data[r.pos];
                if (b >= 0x80) { status = b; r.pos++; }
                else if (status == 0) throw new FormatException($"トラック {trackIndex}: ランニングステータスが不正です。");

                if (status == 0xFF)
                {
                    int type = r.ReadByte();
                    int len = (int)r.ReadVarLen();
                    int dataStart = r.pos;
                    if (type == 0x51 && len >= 3)
                        tempos.Add(new TempoEvent { tick = tick, usPerQuarter = (r.data[r.pos] << 16) | (r.data[r.pos + 1] << 8) | r.data[r.pos + 2] });
                    else if (type == 0x03 && string.IsNullOrEmpty(info.name))
                        info.name = DecodeText(r.data, r.pos, len);
                    r.pos = dataStart + len;
                    status = 0; // メタイベントはランニングステータスを解除
                    if (type == 0x2F) break;
                    continue;
                }
                if (status == 0xF0 || status == 0xF7)
                {
                    r.pos += (int)r.ReadVarLen();
                    status = 0;
                    continue;
                }

                int kind = status & 0xF0;
                int ch = status & 0x0F;
                int d1 = r.ReadByte();
                int d2 = (kind == 0xC0 || kind == 0xD0) ? 0 : r.ReadByte();

                if (kind == 0x90 && d2 > 0)
                {
                    int key = ch * 128 + d1;
                    if (!open.TryGetValue(key, out var q)) open[key] = q = new Queue<RawNote>();
                    q.Enqueue(new RawNote { track = trackIndex, channel = ch, pitch = d1, velocity = d2, startTick = tick });
                }
                else if (kind == 0x80 || kind == 0x90)
                {
                    int key = ch * 128 + d1;
                    if (open.TryGetValue(key, out var q) && q.Count > 0)
                    {
                        var n = q.Dequeue();
                        n.endTick = tick;
                        if (n.endTick > n.startTick) raw.Add(n);
                    }
                }
            }

            // Note Off が無いまま終わったノートはトラック末尾で閉じる
            foreach (var q in open.Values)
                foreach (var n in q)
                {
                    var c = n;
                    c.endTick = tick;
                    if (c.endTick > c.startTick) raw.Add(c);
                }
        }

        static Func<long, double> BuildTickToSeconds(int division, List<TempoEvent> tempos)
        {
            if ((division & 0x8000) != 0)
            {
                int fps = -(sbyte)(division >> 8);
                if (fps == 29) fps = 30; // 29.97 drop-frame は近似
                int tpf = division & 0xFF;
                double perTick = 1.0 / (fps * tpf);
                return tick => tick * perTick;
            }

            int ppq = division;
            // テンポ区間の開始 tick と開始秒を前計算
            var ticks = new List<long> { 0 };
            var secs = new List<double> { 0 };
            var uspq = new List<int> { 500000 };
            foreach (var t in tempos)
            {
                int last = ticks.Count - 1;
                if (t.tick == ticks[last]) { uspq[last] = t.usPerQuarter; continue; }
                secs.Add(secs[last] + (t.tick - ticks[last]) * uspq[last] / 1e6 / ppq);
                ticks.Add(t.tick);
                uspq.Add(t.usPerQuarter);
            }
            return tick =>
            {
                int i = ticks.BinarySearch(tick);
                if (i < 0) i = ~i - 1;
                return secs[i] + (tick - ticks[i]) * uspq[i] / 1e6 / ppq;
            };
        }

        static string DecodeText(byte[] data, int start, int len)
        {
            // UTF-8 として不正なら Shift_JIS を試す（日本語の MIDI に多い）
            try { return new UTF8Encoding(false, true).GetString(data, start, len); }
            catch (DecoderFallbackException) { }
            try { return Encoding.GetEncoding(932).GetString(data, start, len); }
            catch (Exception) { return Encoding.ASCII.GetString(data, start, len); }
        }

        class Reader
        {
            public readonly byte[] data;
            public int pos;
            public Reader(byte[] d) { data = d; }

            public int ReadByte()
            {
                if (pos >= data.Length) throw new FormatException("MIDI データが途中で終わっています。");
                return data[pos++];
            }
            public int ReadUInt16() => (ReadByte() << 8) | ReadByte();
            public int ReadInt32() => (ReadByte() << 24) | (ReadByte() << 16) | (ReadByte() << 8) | ReadByte();
            public string ReadAscii(int n)
            {
                if (pos + n > data.Length) throw new FormatException("MIDI データが途中で終わっています。");
                var s = Encoding.ASCII.GetString(data, pos, n);
                pos += n;
                return s;
            }
            public long ReadVarLen()
            {
                long v = 0;
                for (int i = 0; i < 4; i++)
                {
                    int b = ReadByte();
                    v = (v << 7) | (uint)(b & 0x7F);
                    if ((b & 0x80) == 0) break;
                }
                return v;
            }
        }
    }
}
