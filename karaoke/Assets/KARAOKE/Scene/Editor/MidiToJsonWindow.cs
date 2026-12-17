using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Karaoke.EditorTools
{
    /// <summary>
    /// PC 上の .mid ファイルを、NoteJsonImporter が読めるノート JSON（manmos.json と同じ形式）に変換する。
    /// </summary>
    public class MidiToJsonWindow : EditorWindow
    {
        const string DefaultOutputDir = "Assets/KARAOKE/Audio/Mid";
        static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

        [SerializeField] string midiPath = "";
        [SerializeField] int transpose;
        [SerializeField] float timeOffset;
        [SerializeField] bool skipDrums = true;

        MidiFileParser.Result parsed;
        string parseError;
        readonly Dictionary<int, bool> trackEnabled = new Dictionary<int, bool>();
        Vector2 scroll;

        [MenuItem("KARAOKE/MIDI → ノート JSON 変換", priority = 10)]
        static void Open()
        {
            var w = GetWindow<MidiToJsonWindow>("MIDI → JSON");
            w.minSize = new Vector2(460, 320);
        }

        void OnEnable()
        {
            if (!string.IsNullOrEmpty(midiPath)) Load(midiPath);
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("MIDI ファイル", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                midiPath = EditorGUILayout.TextField(midiPath);
                if (EditorGUI.EndChangeCheck()) Load(midiPath);
                if (GUILayout.Button("参照…", GUILayout.Width(60)))
                {
                    string dir = string.IsNullOrEmpty(midiPath) ? "" : Path.GetDirectoryName(midiPath);
                    string p = EditorUtility.OpenFilePanelWithFilters("MIDI ファイルを選択", dir, new[] { "MIDI", "mid,midi", "All", "*" });
                    if (!string.IsNullOrEmpty(p)) { midiPath = p; Load(p); GUI.FocusControl(null); }
                }
            }
            HandleDragAndDrop(GUILayoutUtility.GetLastRect());

            if (!string.IsNullOrEmpty(parseError))
            {
                EditorGUILayout.HelpBox(parseError, MessageType.Error);
                return;
            }
            if (parsed == null)
            {
                EditorGUILayout.HelpBox(".mid ファイルを選択するか、ここにドラッグ＆ドロップしてください。", MessageType.Info);
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Format {parsed.format} / トラック {parsed.tracks.Count} / 初期テンポ {parsed.initialTempoBpm:0.#} BPM / ノート {parsed.notes.Count}");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("出力するトラック", EditorStyles.boldLabel);
            skipDrums = EditorGUILayout.ToggleLeft("ドラム（チャンネル 10）を除外", skipDrums);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(200));
            foreach (var t in parsed.tracks.Where(t => t.noteCount > 0))
            {
                string ch = string.Join(",", t.channels.OrderBy(c => c).Select(c => (c + 1).ToString()));
                string label = $"#{t.index} {(string.IsNullOrEmpty(t.name) ? "(無名)" : t.name)}  —  {t.noteCount} ノート, ch {ch}, {NoteName(t.minPitch)}〜{NoteName(t.maxPitch)}";
                trackEnabled[t.index] = EditorGUILayout.ToggleLeft(label, IsEnabled(t.index));
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("調整", EditorStyles.boldLabel);
            transpose = EditorGUILayout.IntSlider(new GUIContent("移調（半音）"), transpose, -24, 24);
            timeOffset = EditorGUILayout.FloatField(new GUIContent("時間オフセット（秒）", "全ノートの時刻にこの値を足す。音源とのズレ補正用。"), timeOffset);

            var notes = CollectNotes();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"出力ノート数: {notes.Count}");

            using (new EditorGUI.DisabledScope(notes.Count == 0))
            {
                if (GUILayout.Button("JSON として保存…", GUILayout.Height(28))) Save(notes);
            }
        }

        bool IsEnabled(int track) => !trackEnabled.TryGetValue(track, out var on) || on;

        void HandleDragAndDrop(Rect rect)
        {
            var e = Event.current;
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;
            var path = DragAndDrop.paths.FirstOrDefault(p => p.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".midi", StringComparison.OrdinalIgnoreCase));
            if (path == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                midiPath = Path.GetFullPath(path);
                Load(midiPath);
                GUI.FocusControl(null);
            }
            e.Use();
        }

        void Load(string path)
        {
            parsed = null;
            parseError = null;
            trackEnabled.Clear();
            if (string.IsNullOrEmpty(path)) return;
            if (!File.Exists(path)) { parseError = "ファイルが見つかりません: " + path; return; }
            try { parsed = MidiFileParser.Parse(path); }
            catch (Exception ex) { parseError = "MIDI の読み込みに失敗しました: " + ex.Message; }
        }

        List<MidiFileParser.Note> CollectNotes()
        {
            var list = new List<MidiFileParser.Note>();
            foreach (var n in parsed.notes)
            {
                if (!IsEnabled(n.track)) continue;
                if (skipDrums && n.channel == 9) continue;
                int pitch = n.pitch + transpose;
                if (pitch < 0 || pitch > 127) continue;
                double start = n.start + timeOffset;
                double end = n.end + timeOffset;
                if (end <= 0) continue;
                list.Add(new MidiFileParser.Note
                {
                    track = n.track, channel = n.channel, velocity = n.velocity, pitch = pitch,
                    start = Math.Max(0, start), end = end,
                });
            }
            return list;
        }

        void Save(List<MidiFileParser.Note> notes)
        {
            string defaultName = Path.GetFileNameWithoutExtension(midiPath);
            string outPath = EditorUtility.SaveFilePanelInProject("ノート JSON を保存", defaultName, "json", "保存先を選んでください", DefaultOutputDir);
            if (string.IsNullOrEmpty(outPath)) return;

            File.WriteAllText(outPath, BuildJson(Path.GetFileName(midiPath), notes), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(outPath);
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(outPath);
            EditorGUIUtility.PingObject(asset);
            Selection.activeObject = asset;
            Debug.Log($"[MIDI→JSON] {notes.Count} ノートを書き出しました: {outPath}");
        }

        string BuildJson(string source, List<MidiFileParser.Note> notes)
        {
            var ci = CultureInfo.InvariantCulture;
            string F(double v) => Math.Round(v, 3).ToString("0.###", ci);
            string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

            double duration = notes.Count > 0 ? notes.Max(n => n.end) : 0;
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"source\": ").Append(Q(source)).Append(",\n");
            sb.Append("  \"format_note\": \"Notes converted from a MIDI file. Times in seconds; pitch is MIDI note number (60 = C4).\",\n");
            sb.Append("  \"duration_seconds\": ").Append(F(duration)).Append(",\n");
            sb.Append("  \"estimated_tempo_bpm\": ").Append(Math.Round(parsed.initialTempoBpm, 1).ToString("0.0", ci)).Append(",\n");
            sb.Append("  \"note_count\": ").Append(notes.Count).Append(",\n");
            if (notes.Count > 0)
            {
                sb.Append("  \"pitch_range\": {\n");
                sb.Append("    \"lowest\": ").Append(Q(NoteName(notes.Min(n => n.pitch)))).Append(",\n");
                sb.Append("    \"highest\": ").Append(Q(NoteName(notes.Max(n => n.pitch)))).Append("\n");
                sb.Append("  },\n");
            }
            sb.Append("  \"notes\": [");
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                double hz = 440.0 * Math.Pow(2, (n.pitch - 69) / 12.0);
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    {\n");
                sb.Append("      \"start\": ").Append(F(n.start)).Append(",\n");
                sb.Append("      \"end\": ").Append(F(n.end)).Append(",\n");
                sb.Append("      \"duration\": ").Append(F(n.end - n.start)).Append(",\n");
                sb.Append("      \"pitch\": ").Append(n.pitch).Append(",\n");
                sb.Append("      \"name\": ").Append(Q(NoteName(n.pitch))).Append(",\n");
                sb.Append("      \"frequency_hz\": ").Append(Math.Round(hz, 2).ToString("0.0#", ci)).Append(",\n");
                sb.Append("      \"velocity\": ").Append(n.velocity).Append("\n");
                sb.Append("    }");
            }
            sb.Append(notes.Count > 0 ? "\n  ]\n" : "]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        static string NoteName(int pitch) => NoteNames[((pitch % 12) + 12) % 12] + (pitch / 12 - 1);
    }
}
