using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Karaoke.EditorTools
{
    /// <summary>
    /// 音声ファイル（WAV など）から Spotify Basic Pitch でノートを推定し、manmos.json と同じ形式の JSON を作る。
    /// Python は uv（https://docs.astral.sh/uv/）が自動で用意する。初回は依存パッケージのダウンロードで数分かかる。
    /// </summary>
    public class WavToJsonWindow : EditorWindow
    {
        const string DefaultOutputDir = "Assets/KARAOKE/Audio/Mid";
        const string UvPathPrefKey = "Karaoke.WavToJson.UvPath";

        [SerializeField] string audioPath = "";
        [SerializeField] float onsetThreshold = 0.5f;
        [SerializeField] float frameThreshold = 0.3f;
        [SerializeField] float minNoteMs = 127.7f;
        [SerializeField] bool limitFrequency;
        [SerializeField] float minHz = 80f;
        [SerializeField] float maxHz = 1200f;
        [SerializeField] bool showAdvanced;

        string uvPath;
        Process process;
        string pendingOutput; // 実行中の出力先（Assets/...）
        readonly StringBuilder log = new StringBuilder();
        readonly object logLock = new object();
        bool logDirty;
        Vector2 logScroll;
        DateTime startedAt;

        [MenuItem("KARAOKE/WAV → ノート JSON 変換（Basic Pitch）", priority = 11)]
        static void Open()
        {
            var w = GetWindow<WavToJsonWindow>("WAV → JSON");
            w.minSize = new Vector2(480, 380);
        }

        [MenuItem("Assets/KARAOKE/この音源からノート JSON を作成（Basic Pitch）", false, 2001)]
        static void OpenFromSelection()
        {
            Open();
            var w = GetWindow<WavToJsonWindow>();
            w.audioPath = Path.GetFullPath(AssetDatabase.GetAssetPath(Selection.activeObject));
        }

        [MenuItem("Assets/KARAOKE/この音源からノート JSON を作成（Basic Pitch）", true)]
        static bool OpenFromSelectionValidate() => Selection.activeObject is AudioClip;

        void OnEnable()
        {
            uvPath = EditorPrefs.GetString(UvPathPrefKey, "");
            if (string.IsNullOrEmpty(uvPath) || !File.Exists(uvPath)) uvPath = FindUv() ?? "";
            EditorApplication.update += OnUpdate;
        }

        void OnDisable()
        {
            EditorApplication.update -= OnUpdate;
            KillProcess();
        }

        bool Running => process != null;

        void OnGUI()
        {
            using (new EditorGUI.DisabledScope(Running))
            {
                EditorGUILayout.LabelField("音声ファイル", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    audioPath = EditorGUILayout.TextField(audioPath);
                    if (GUILayout.Button("参照…", GUILayout.Width(60)))
                    {
                        string dir = string.IsNullOrEmpty(audioPath) ? "" : Path.GetDirectoryName(audioPath);
                        string p = EditorUtility.OpenFilePanelWithFilters("音声ファイルを選択", dir,
                            new[] { "Audio", "wav,mp3,ogg,flac,m4a,aiff,mid", "All", "*" });
                        if (!string.IsNullOrEmpty(p)) { audioPath = p; GUI.FocusControl(null); }
                    }
                }
                HandleDragAndDrop(GUILayoutUtility.GetLastRect());
                EditorGUILayout.HelpBox("メロディ（ボーカル）だけの音源を使うと精度が上がります。伴奏入りだと和音や倍音も拾います。", MessageType.None);

                EditorGUILayout.Space();
                showAdvanced = EditorGUILayout.Foldout(showAdvanced, "推定パラメータ", true);
                if (showAdvanced)
                {
                    EditorGUI.indentLevel++;
                    onsetThreshold = EditorGUILayout.Slider(new GUIContent("Onset しきい値", "大きいほど音の出だしの検出が厳しくなり、ノートが減る（既定 0.5）"), onsetThreshold, 0.05f, 0.95f);
                    frameThreshold = EditorGUILayout.Slider(new GUIContent("Frame しきい値", "大きいほど弱い音を無視する（既定 0.3）"), frameThreshold, 0.05f, 0.95f);
                    minNoteMs = EditorGUILayout.FloatField(new GUIContent("最短ノート長（ms）", "これより短いノートは捨てる（既定 127.7）"), minNoteMs);
                    limitFrequency = EditorGUILayout.Toggle(new GUIContent("周波数を制限", "倍音や低音の誤検出を減らす"), limitFrequency);
                    if (limitFrequency)
                    {
                        EditorGUI.indentLevel++;
                        minHz = EditorGUILayout.FloatField("最低周波数（Hz）", minHz);
                        maxHz = EditorGUILayout.FloatField("最高周波数（Hz）", maxHz);
                        EditorGUI.indentLevel--;
                    }
                    if (GUILayout.Button("既定値に戻す", GUILayout.Width(100)))
                    {
                        onsetThreshold = 0.5f; frameThreshold = 0.3f; minNoteMs = 127.7f; limitFrequency = false;
                    }
                    EditorGUI.indentLevel--;
                }

                EditorGUILayout.Space();
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    uvPath = EditorGUILayout.TextField(new GUIContent("uv.exe", "Python 環境を自動で用意するツール"), uvPath);
                    if (EditorGUI.EndChangeCheck()) EditorPrefs.SetString(UvPathPrefKey, uvPath);
                    if (GUILayout.Button("参照…", GUILayout.Width(60)))
                    {
                        string p = EditorUtility.OpenFilePanel("uv.exe を選択", "", "exe");
                        if (!string.IsNullOrEmpty(p)) { uvPath = p; EditorPrefs.SetString(UvPathPrefKey, p); GUI.FocusControl(null); }
                    }
                }
                if (string.IsNullOrEmpty(uvPath) || !File.Exists(uvPath))
                    EditorGUILayout.HelpBox("uv が見つかりません。PowerShell で `winget install astral-sh.uv` を実行してインストールするか、uv.exe の場所を指定してください。", MessageType.Warning);
            }

            EditorGUILayout.Space();
            if (Running)
            {
                var elapsed = DateTime.Now - startedAt;
                EditorGUILayout.HelpBox($"変換中… {elapsed:mm\\:ss}（初回は Basic Pitch のダウンロードで数分かかります）", MessageType.Info);
                if (GUILayout.Button("キャンセル", GUILayout.Height(28))) { KillProcess(); AppendLog("キャンセルしました。"); }
            }
            else
            {
                bool ready = File.Exists(audioPath) && File.Exists(uvPath) && File.Exists(ScriptPath());
                using (new EditorGUI.DisabledScope(!ready))
                {
                    if (GUILayout.Button("変換して JSON を保存…", GUILayout.Height(28))) StartConvert();
                }
                if (!File.Exists(ScriptPath()))
                    EditorGUILayout.HelpBox("wav2json.py が見つかりません: " + ScriptPath(), MessageType.Error);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("ログ", EditorStyles.boldLabel);
            string text;
            lock (logLock) text = log.ToString();
            logScroll = EditorGUILayout.BeginScrollView(logScroll, GUILayout.ExpandHeight(true));
            EditorGUILayout.TextArea(text, EditorStyles.wordWrappedMiniLabel, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        void HandleDragAndDrop(Rect rect)
        {
            var e = Event.current;
            if (Running || (e.type != EventType.DragUpdated && e.type != EventType.DragPerform)) return;
            var path = DragAndDrop.paths.FirstOrDefault();
            if (path == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                audioPath = Path.GetFullPath(path);
                GUI.FocusControl(null);
            }
            e.Use();
        }

        string ScriptPath()
        {
            var script = MonoScript.FromScriptableObject(this);
            string dir = Path.GetDirectoryName(Path.GetFullPath(AssetDatabase.GetAssetPath(script)));
            return Path.Combine(dir, "BasicPitch~", "wav2json.py");
        }

        void StartConvert()
        {
            string name = Path.GetFileNameWithoutExtension(audioPath);
            string outAsset = EditorUtility.SaveFilePanelInProject("ノート JSON を保存", name, "json", "保存先を選んでください", DefaultOutputDir);
            if (string.IsNullOrEmpty(outAsset)) return;
            StartConvert(outAsset);
        }

        void StartConvert(string outAsset)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("run --no-project --python 3.11");
            sb.Append(" --with \"basic-pitch[onnx]\" --with \"setuptools<81\" --with \"numpy<2\"");
            sb.Append(" python -I -X utf8 ").Append(Quote(ScriptPath()));
            sb.Append(' ').Append(Quote(Path.GetFullPath(audioPath)));
            sb.Append(' ').Append(Quote(Path.GetFullPath(outAsset)));
            sb.Append(" --source ").Append(Quote(Path.GetFileName(audioPath)));
            sb.Append(" --onset ").Append(onsetThreshold.ToString(ci));
            sb.Append(" --frame ").Append(frameThreshold.ToString(ci));
            sb.Append(" --min-note-ms ").Append(minNoteMs.ToString(ci));
            if (limitFrequency)
            {
                sb.Append(" --min-hz ").Append(minHz.ToString(ci));
                sb.Append(" --max-hz ").Append(maxHz.ToString(ci));
            }

            var psi = new ProcessStartInfo(uvPath, sb.ToString())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetTempPath(),
            };
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["TF_CPP_MIN_LOG_LEVEL"] = "2";

            lock (logLock) log.Clear();
            AppendLog($"入力: {audioPath}\n出力: {outAsset}");
            try
            {
                process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                process.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null && !IsNoise(e.Data)) AppendLog(e.Data); };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                pendingOutput = outAsset;
                startedAt = DateTime.Now;
            }
            catch (Exception ex)
            {
                AppendLog("起動に失敗しました: " + ex.Message);
                process = null;
            }
        }

        // TensorFlow などが大量に出す警告はログから省く
        static bool IsNoise(string line) =>
            line.Contains("WARNING:tensorflow") || line.StartsWith("WARNING:root:") || string.IsNullOrWhiteSpace(line) || line.Contains("pkg_resources") || line.Contains("cpu_feature_guard")
            || line.StartsWith("To enable the following instructions") || line.TrimStart().StartsWith("import pkg_resources")
            || line.Contains("is deprecated");

        void OnUpdate()
        {
            if (logDirty) { logDirty = false; logScroll.y = float.MaxValue; Repaint(); }
            if (process == null) return;
            if (!process.HasExited) { Repaint(); return; }

            process.WaitForExit(); // 非同期読み取りの残りを流し切る
            int code = process.ExitCode;
            process.Dispose();
            process = null;

            string outAsset = pendingOutput;
            pendingOutput = null;
            if (code == 0 && File.Exists(outAsset))
            {
                AssetDatabase.ImportAsset(outAsset);
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(outAsset);
                EditorGUIUtility.PingObject(asset);
                Selection.activeObject = asset;
                AppendLog("保存しました: " + outAsset);
                Debug.Log("[WAV→JSON] 保存しました: " + outAsset);
            }
            else
            {
                AppendLog($"変換に失敗しました（終了コード {code}）。");
                Debug.LogError($"[WAV→JSON] 変換に失敗しました（終了コード {code}）。ウィンドウのログを確認してください。");
            }
            Repaint();
        }

        void AppendLog(string line)
        {
            lock (logLock) log.AppendLine(line);
            logDirty = true;
        }

        void KillProcess()
        {
            if (process == null) return;
            try { if (!process.HasExited) process.Kill(); } catch (Exception) { }
            process.Dispose();
            process = null;
            pendingOutput = null;
        }

        static string Quote(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";

        static string FindUv()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator)
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Select(d => Path.Combine(d.Trim(), "uv.exe"))
                .Concat(new[]
                {
                    Path.Combine(home, ".local", "bin", "uv.exe"),
                    Path.Combine(home, ".cargo", "bin", "uv.exe"),
                });
            foreach (var c in candidates)
            {
                try { if (File.Exists(c)) return c; } catch (ArgumentException) { }
            }
            return null;
        }
    }
}
