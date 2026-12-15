using System;
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Karaoke.EditorTools
{
    /// <summary>
    /// 楽曲データの編集ウィンドウ。
    /// ① JSON から音程バーを読み込み → ② タイムライン上で修正 → ③ 歌詞を入力して音程バーへ割り当て。
    /// </summary>
    public class KaraokeSongEditorWindow : EditorWindow
    {
        const string SongFolder = "Assets/KARAOKE/Songs";
        const float KeyWidth = 44f;
        const float RulerHeight = 18f;
        const float EdgeGrab = 6f;
        const float PageLaneHeight = 18f;
        const float MinPageLength = 0.2f;
        const float PageMargin = 0.4f;

        [SerializeField] KaraokeSongData song;
        [SerializeField] TextAsset notesJson;
        [SerializeField] NoteJsonImporter.Settings jsonSettings = new NoteJsonImporter.Settings();
        [SerializeField] int tab;
        [SerializeField] float pxPerSec = 150f;
        [SerializeField] float scrollTime;
        [SerializeField] float playhead;
        [SerializeField] bool follow = true;
        [SerializeField] float autoPageGap = 1.0f;
        [SerializeField] float autoPageMaxLength = 10f;


        PitchNote selected;
        int selectedPage = -1;
        LyricTimingAssigner.Result assign;
        bool assignValid;
        AudioSource preview;
        Vector2 lyricsScroll;
        Vector2 pagesScroll;
        float timelineWidth = 600f;

        enum DragMode { None, Seek, Move, ResizeLeft, ResizeRight, PageStart, PageEnd }
        DragMode drag;
        float dragMouseTime, dragStart, dragEnd;
        int dragMousePitch, dragPitch;
        bool dragPageLinked;

        // ───────────────────────────── 起動

        [MenuItem("KARAOKE/Song Editor（音程バー・歌詞）", priority = 0)]
        public static void Open() => GetWindow<KaraokeSongEditorWindow>("Karaoke Song Editor");

        public static void Open(KaraokeSongData data)
        {
            var w = GetWindow<KaraokeSongEditorWindow>("Karaoke Song Editor");
            w.SetSong(data);
        }

        [OnOpenAsset]
        static bool OnOpenAsset(EntityId entityId, int line)
        {
            if (EditorUtility.EntityIdToObject(entityId) is KaraokeSongData data)
            {
                Open(data);
                return true;
            }
            return false;
        }

        [MenuItem("Assets/KARAOKE/この音源から楽曲データを作成", false, 2000)]
        static void CreateFromSelectedClip()
        {
            var clip = Selection.activeObject as AudioClip;
            var data = CreateSongAsset(clip, null);
            if (data != null) Open(data);
        }

        [MenuItem("Assets/KARAOKE/この音源から楽曲データを作成", true)]
        static bool CreateFromSelectedClipValidate() => Selection.activeObject is AudioClip;

        /// <summary>音源から楽曲データを作成する。path が null なら Assets/KARAOKE/Songs/音源名.asset。</summary>
        public static KaraokeSongData CreateSongAsset(AudioClip clip, string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                if (!AssetDatabase.IsValidFolder(SongFolder))
                {
                    Directory.CreateDirectory(SongFolder);
                    AssetDatabase.Refresh();
                }
                string name = clip != null ? clip.name : "NewSong";
                path = AssetDatabase.GenerateUniqueAssetPath($"{SongFolder}/{name}.asset");
            }
            var data = CreateInstance<KaraokeSongData>();
            data.audioClip = clip;
            data.title = clip != null ? clip.name : "";
            AssetDatabase.CreateAsset(data, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = data;
            return data;
        }

        void SetSong(KaraokeSongData data)
        {
            StopPreview();
            song = data;
            selected = null;
            selectedPage = -1;
            playhead = 0f;
            scrollTime = 0f;
            RefreshAssign(false);
            Repaint();
        }

        void OnEnable()
        {
            Undo.undoRedoPerformed += OnUndoRedo;
            RefreshAssign(false);
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            if (preview != null) DestroyImmediate(preview.gameObject);
        }

        void OnUndoRedo()
        {
            selected = null;
            selectedPage = -1;
            RefreshAssign(false);
            Repaint();
        }

        void OnSelectionChange()
        {
            if (song == null && Selection.activeObject is KaraokeSongData data) SetSong(data);
        }

        void RefreshAssign(bool markDirty)
        {
            assignValid = false;
            if (song == null) return;
            assign = LyricTimingAssigner.Assign(song);
            assignValid = true;
            if (markDirty) EditorUtility.SetDirty(song);
        }

        // ───────────────────────────── 更新

        void Update()
        {
            if (preview != null && preview.isPlaying)
            {
                playhead = preview.time;
                float visible = timelineWidth / pxPerSec;
                if (follow && (playhead > scrollTime + visible * 0.85f || playhead < scrollTime))
                    scrollTime = Mathf.Max(0f, playhead - visible * 0.15f);
                Repaint();
            }
        }

        // ───────────────────────────── GUI

        void OnGUI()
        {
            DrawHeader();
            if (song == null)
            {
                EditorGUILayout.HelpBox(
                    "楽曲データを選ぶか「新規作成」を押してください。\n" +
                    "Project ウィンドウで音源を右クリック →「KARAOKE/この音源から楽曲データを作成」でも作れます。",
                    MessageType.Info);
                return;
            }

            var so = new SerializedObject(song);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("title"), new GUIContent("曲名"));
            EditorGUILayout.PropertyField(so.FindProperty("artist"), new GUIContent("歌手"));
            EditorGUILayout.PropertyField(so.FindProperty("audioClip"), new GUIContent("再生する音源"));
            EditorGUILayout.PropertyField(so.FindProperty("displayOffset"), new GUIContent("表示オフセット（秒）"));
            EditorGUILayout.PropertyField(so.FindProperty("backgroundVideo"), new GUIContent("背景動画"));
            EditorGUILayout.PropertyField(so.FindProperty("backgroundVideoUrl"), new GUIContent("背景動画のパス/URL"));
            so.ApplyModifiedProperties();

            EditorGUILayout.Space(4);
            tab = GUILayout.Toolbar(tab, new[] { "① 音程バー（JSON読込）", "② 歌詞", "③ ページ" });
            if (tab == 0) DrawJsonTab();
            else if (tab == 1) DrawLyricsTab();
            else DrawPagesTab();

            EditorGUILayout.Space(4);
            DrawTransport();

            var rect = GUILayoutUtility.GetRect(100f, 100000f, 220f, 100000f,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint) timelineWidth = Mathf.Max(50f, rect.width - KeyWidth);
            DrawTimeline(rect);

            float visible = timelineWidth / pxPerSec;
            scrollTime = GUILayout.HorizontalScrollbar(scrollTime, visible, 0f, Mathf.Max(song.Length + 2f, visible));

            EditorGUILayout.LabelField(
                "クリック: 選択/再生位置  ドラッグ: 移動・端で長さ変更  ダブルクリック: 追加  Ctrl+ホイール: ズーム\n" +
                "Space: 再生/停止  Delete: 削除  T: 伸ばし（歌詞を割り当てない）切替  S: 再生位置で分割  M: 次と結合  ↑↓: 半音（Shift で1オクターブ）  ←→: 前後のバー\n" +
                "ページ段: クリックで選択・端をドラッグで範囲変更・空きをダブルクリックで追加  P: 再生位置でページを区切る（ページ外なら追加）",
                EditorStyles.miniLabel, GUILayout.Height(40));
        }

        void DrawHeader()
        {
            EditorGUILayout.BeginHorizontal();
            var picked = (KaraokeSongData)EditorGUILayout.ObjectField("楽曲データ", song, typeof(KaraokeSongData), false);
            if (picked != song) SetSong(picked);
            if (GUILayout.Button("新規作成", GUILayout.Width(80f)))
            {
                if (!AssetDatabase.IsValidFolder(SongFolder))
                {
                    Directory.CreateDirectory(SongFolder);
                    AssetDatabase.Refresh();
                }
                string path = EditorUtility.SaveFilePanelInProject("楽曲データを作成", "NewSong", "asset", "保存先を選んでください", SongFolder);
                if (!string.IsNullOrEmpty(path)) SetSong(CreateSongAsset(Selection.activeObject as AudioClip, path));
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }

        void DrawJsonTab()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            notesJson = (TextAsset)EditorGUILayout.ObjectField(
                new GUIContent("ノートJSON", "\"notes\" 配列（start / end / pitch / velocity）を持つ JSON"), notesJson, typeof(TextAsset), false);
            EditorGUILayout.HelpBox(
                "\"notes\" の各要素が音程バー1本になります。音域外のノート（倍音・ベースなど）は除外し、時間が重なるノートは velocity の大きい方を残します。",
                MessageType.None);

            var s = jsonSettings;
            EditorGUILayout.BeginHorizontal();
            s.minMidi = EditorGUILayout.IntField(new GUIContent("音域（下）"), s.minMidi);
            GUILayout.Label(NoteName(s.minMidi), GUILayout.Width(36f));
            s.maxMidi = EditorGUILayout.IntField(new GUIContent("音域（上）"), s.maxMidi);
            GUILayout.Label(NoteName(s.maxMidi), GUILayout.Width(36f));
            EditorGUILayout.EndHorizontal();
            s.maxMidi = Mathf.Max(s.minMidi, s.maxMidi);
            s.minVelocity = EditorGUILayout.IntSlider(new GUIContent("最小 velocity", "これ未満の弱いノートは除外"), s.minVelocity, 0, 127);
            s.minLength = EditorGUILayout.Slider(new GUIContent("最短のバー（秒）"), s.minLength, 0f, 0.4f);
            s.monophonic = EditorGUILayout.Toggle(new GUIContent("重なりを除く（単旋律にする）"), s.monophonic);

            using (new EditorGUI.DisabledScope(notesJson == null))
            {
                if (GUILayout.Button("JSON から音程バーを生成（今のバーは置き換え）", GUILayout.Height(26f)))
                {
                    ImportJson();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndVertical();
        }

        void ImportJson()
        {
            if (song == null || notesJson == null) return;
            NoteJsonImporter.Result result;
            try
            {
                result = NoteJsonImporter.Import(notesJson.text, jsonSettings);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog("JSON 読込", "JSON の読み込みに失敗しました: " + e.Message, "OK");
                return;
            }
            if (song.notes.Count > 0 &&
                !EditorUtility.DisplayDialog("JSON 読込", "今ある音程バーは JSON の内容で置き換えられます（Undo で戻せます）。続けますか？", "読み込む", "キャンセル"))
                return;

            StopPreview();
            Undo.RecordObject(song, "Import Pitch JSON");
            song.notes = result.notes;
            song.SortNotes();
            selected = null;
            RefreshAssign(true);
            if (song.notes.Count > 0) scrollTime = Mathf.Max(0f, song.notes[0].start - 1f);
            Debug.Log($"[Karaoke] JSON から音程バーを {song.notes.Count} 本生成しました: {song.name}" +
                      $"（全 {result.total} 本中 除外: 音域外 {result.droppedRange} / 弱い {result.droppedVelocity} / 短い {result.droppedShort} / 重なり {result.droppedOverlap}）");
        }

        void DrawLyricsTab()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.HelpBox(
                "1行 = 画面の1行。ルビ: 永遠(とわ) または {引|ひ}き{返|かえ}す   音節数の指定: {瞬間|しゅんかん|3} / {Love||1}\n" +
                "かな1文字が音程バー1本に対応します（ゃゅょ・っ は前の文字とまとめて1本）。記号と空白はバーを使いません。\n" +
                "1音を複数のバーで伸ばす箇所は、後ろのバーを選んで T キーで「伸ばし」にしてください。",
                MessageType.None);

            lyricsScroll = EditorGUILayout.BeginScrollView(lyricsScroll, GUILayout.Height(140f));
            EditorGUI.BeginChangeCheck();
            string text = EditorGUILayout.TextArea(song.lyricsSource ?? "", GUILayout.ExpandHeight(true));
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(song, "Edit Lyrics");
                song.lyricsSource = text;
                EditorUtility.SetDirty(song);
            }
            EditorGUILayout.EndScrollView();

            if (GUILayout.Button("歌詞を反映して音程バーに割り当て", GUILayout.Height(26f)))
            {
                Undo.RecordObject(song, "Apply Lyrics");
                song.lines = LyricParser.Parse(song.lyricsSource);
                RefreshAssign(true);
                GUI.FocusControl(null);
            }

            if (assignValid && song.lines.Count > 0)
            {
                string info = $"{song.lines.Count} 行 / 音節 {assign.moraCount} / 音程バー（伸ばし除く） {assign.headNoteCount}";
                if (assign.unassignedMora > 0)
                    EditorGUILayout.HelpBox(info + $"\n音程バーが {assign.unassignedMora} 本足りません。バーを追加するか、歌詞の音節数を調整してください。", MessageType.Warning);
                else if (assign.headNoteCount > assign.moraCount)
                    EditorGUILayout.HelpBox(info + $"\n音程バーが {assign.headNoteCount - assign.moraCount} 本余っています。不要なバーを削除するか T キーで「伸ばし」にしてください。", MessageType.Warning);
                else
                    EditorGUILayout.HelpBox(info + "\n音節と音程バーの数が一致しています。", MessageType.Info);
            }
            if (!LyricsApplied())
                EditorGUILayout.HelpBox("歌詞の変更がまだ反映されていません。", MessageType.Warning);
            EditorGUILayout.EndVertical();
        }

        // ───────────────────────────── ページ

        void DrawPagesTab()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.HelpBox(
                "ゲーム画面の音程バーを、ここで決めた範囲ごとに1画面ずつ表示します（PitchBarView が Page モードのとき）。\n" +
                "ページの外（前奏・間奏・後奏）は「伴奏」となり、音程バー・カーソル・歌詞を表示しません。\n" +
                "どのページにも入らないバーは表示されません。\n" +
                "ページが1つも無い場合は、PitchBarView の「visibleSeconds」秒ごとに自動で切り替わります。",
                MessageType.None);

            EditorGUI.BeginChangeCheck();
            float previewSec = EditorGUILayout.FloatField(
                new GUIContent("伴奏明けの先見せ（秒）", "次のページが始まる何秒前から音程バーと歌詞を表示するか。0 なら歌い出しまで何も出さない"),
                song.pagePreviewSeconds);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(song, "Edit Page Preview");
                song.pagePreviewSeconds = Mathf.Max(0f, previewSec);
                EditorUtility.SetDirty(song);
            }

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!assignValid || song.lines.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("歌詞の1行 = 1ページで作成", "② 歌詞で割り当てた行のタイミングからページを作ります")))
                    ReplacePages(PagesFromLyrics(), "Pages From Lyrics");
            }
            using (new EditorGUI.DisabledScope(song.notes.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("休符で自動分割", "下の秒数以上の休符でページを区切ります")))
                    ReplacePages(PagesFromRests(), "Pages From Rests");
            }
            using (new EditorGUI.DisabledScope(song.pages.Count == 0))
            {
                if (GUILayout.Button("全ページ削除", GUILayout.Width(90f)))
                    ReplacePages(new System.Collections.Generic.List<PitchPage>(), "Clear Pages");
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            autoPageGap = EditorGUILayout.FloatField(new GUIContent("区切る休符（秒）"), Mathf.Max(0.05f, autoPageGap));
            autoPageMaxLength = EditorGUILayout.FloatField(new GUIContent("1ページ最大（秒）"), Mathf.Max(1f, autoPageMaxLength));
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("再生位置でページを区切る / 追加（P）")) SplitOrAddPageAt(playhead);

            pagesScroll = EditorGUILayout.BeginScrollView(pagesScroll, GUILayout.Height(120f));
            var pages = song.pages;
            int remove = -1;
            for (int i = 0; i < pages.Count; i++)
            {
                var p = pages[i];
                var bg = GUI.backgroundColor;
                if (i == selectedPage) GUI.backgroundColor = new Color(1f, 0.75f, 0.4f);
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUI.backgroundColor = bg;
                if (GUILayout.Button($"P{i + 1}", EditorStyles.miniButton, GUILayout.Width(36f))) SelectPage(i, true);
                EditorGUI.BeginChangeCheck();
                GUILayout.Label("開始", GUILayout.Width(28f));
                float s = EditorGUILayout.FloatField(p.start, GUILayout.Width(70f));
                GUILayout.Label("終了", GUILayout.Width(28f));
                float e = EditorGUILayout.FloatField(p.end, GUILayout.Width(70f));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(song, "Edit Page");
                    float lo = i > 0 ? pages[i - 1].end : 0f;
                    float hi = i + 1 < pages.Count ? pages[i + 1].start : float.MaxValue;
                    p.start = Mathf.Clamp(s, lo, hi - MinPageLength);
                    p.end = Mathf.Clamp(e, p.start + MinPageLength, hi);
                    EditorUtility.SetDirty(song);
                }
                GUILayout.Label($"{FormatTime(p.start)} 〜 {FormatTime(p.end)}（{p.Duration:0.0} 秒 / バー {CountNotesIn(p)} 本）", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f))) remove = i;
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            if (remove >= 0) DeletePage(remove);

            if (pages.Count > 0)
            {
                int outside = 0;
                foreach (var n in song.notes)
                {
                    bool inAny = false;
                    foreach (var p in pages)
                        if (n.end > p.start && n.start < p.end) { inAny = true; break; }
                    if (!inAny) outside++;
                }
                if (outside > 0)
                    EditorGUILayout.HelpBox($"どのページにも入っていない音程バーが {outside} 本あります（表示されません）。", MessageType.Warning);
            }
            EditorGUILayout.EndVertical();
        }

        int CountNotesIn(PitchPage p)
        {
            int c = 0;
            foreach (var n in song.notes)
                if (n.start >= p.start && n.start < p.end) c++;
            return c;
        }

        void SelectPage(int index, bool scroll)
        {
            selectedPage = index;
            selected = null;
            if (scroll && index >= 0 && index < song.pages.Count)
            {
                var p = song.pages[index];
                float visible = timelineWidth / pxPerSec;
                // ページ全体が見えるようにズームを合わせる
                if (p.Duration + 1f > visible) pxPerSec = Mathf.Clamp(timelineWidth / (p.Duration + 1f), 20f, 800f);
                scrollTime = Mathf.Max(0f, p.start - 0.5f);
                SetPlayhead(p.start);
            }
            Repaint();
        }

        void ReplacePages(System.Collections.Generic.List<PitchPage> pages, string undoName)
        {
            if (song.pages.Count > 0 && pages.Count > 0 &&
                !EditorUtility.DisplayDialog("ページ", "今のページ設定は置き換えられます（Undo で戻せます）。続けますか？", "置き換える", "キャンセル"))
                return;
            Undo.RecordObject(song, undoName);
            song.pages = pages;
            selectedPage = -1;
            EditorUtility.SetDirty(song);
            Repaint();
        }

        void DeletePage(int index)
        {
            if (index < 0 || index >= song.pages.Count) return;
            Undo.RecordObject(song, "Delete Page");
            song.pages.RemoveAt(index);
            selectedPage = song.pages.Count > 0 ? Mathf.Min(index, song.pages.Count - 1) : -1;
            EditorUtility.SetDirty(song);
            Repaint();
        }

        /// <summary>t がページ内ならそこで2つに分ける。ページ外なら t から次のページまで（最大8秒）のページを追加。</summary>
        void SplitOrAddPageAt(float t)
        {
            var pages = song.pages;
            for (int i = 0; i < pages.Count; i++)
            {
                var p = pages[i];
                if (t < p.start || t >= p.end) continue;
                if (t - p.start < MinPageLength || p.end - t < MinPageLength) return;
                Undo.RecordObject(song, "Split Page");
                pages.Insert(i + 1, new PitchPage(t, p.end));
                p.end = t;
                selectedPage = i + 1;
                selected = null;
                EditorUtility.SetDirty(song);
                Repaint();
                return;
            }

            float next = float.MaxValue;
            foreach (var p in pages)
                if (p.start > t) next = Mathf.Min(next, p.start);
            float end = Mathf.Min(t + 8f, next);
            if (end - t < MinPageLength) return;
            Undo.RecordObject(song, "Add Page");
            var page = new PitchPage(Mathf.Max(0f, t), end);
            pages.Add(page);
            song.SortPages();
            selectedPage = pages.IndexOf(page);
            selected = null;
            EditorUtility.SetDirty(song);
            Repaint();
        }

        System.Collections.Generic.List<PitchPage> PagesFromLyrics()
        {
            var groups = new System.Collections.Generic.List<PitchPage>();
            foreach (var line in song.lines)
                if (line.MoraCount > 0 && line.End > line.Start)
                    groups.Add(new PitchPage(line.Start, line.End));
            return FinishPages(groups);
        }

        System.Collections.Generic.List<PitchPage> PagesFromRests()
        {
            var notes = new System.Collections.Generic.List<PitchNote>(song.notes);
            notes.Sort((a, b) => a.start.CompareTo(b.start));
            var groups = new System.Collections.Generic.List<PitchPage>();
            PitchPage cur = null;
            foreach (var n in notes)
            {
                if (cur != null && (n.start - cur.end >= autoPageGap || n.end - cur.start > autoPageMaxLength))
                {
                    groups.Add(cur);
                    cur = null;
                }
                if (cur == null) cur = new PitchPage(n.start, n.end);
                else cur.end = Mathf.Max(cur.end, n.end);
            }
            if (cur != null) groups.Add(cur);
            return FinishPages(groups);
        }

        /// <summary>歌う範囲の前後に余白を付け、隣と重なる所は中間で区切る。</summary>
        static System.Collections.Generic.List<PitchPage> FinishPages(System.Collections.Generic.List<PitchPage> groups)
        {
            groups.Sort((a, b) => a.start.CompareTo(b.start));
            var result = new System.Collections.Generic.List<PitchPage>();
            foreach (var g in groups)
                result.Add(new PitchPage(Mathf.Max(0f, g.start - PageMargin), g.end + PageMargin));
            for (int i = 0; i + 1 < result.Count; i++)
            {
                if (result[i].end <= result[i + 1].start) continue;
                float mid = (groups[i].end + groups[i + 1].start) * 0.5f;
                mid = Mathf.Max(mid, result[i].start + MinPageLength);
                result[i].end = mid;
                result[i + 1].start = mid;
            }
            result.RemoveAll(p => p.Duration < MinPageLength);
            return result;
        }

        bool LyricsApplied()
        {
            var parsed = LyricParser.Parse(song.lyricsSource);
            if (parsed.Count != song.lines.Count) return false;
            for (int i = 0; i < parsed.Count; i++)
                if (parsed[i].source != song.lines[i].source) return false;
            return true;
        }

        void DrawTransport()
        {
            EditorGUILayout.BeginHorizontal();
            bool playing = preview != null && preview.isPlaying;
            if (GUILayout.Button(playing ? "■ 停止" : "▶ 再生", GUILayout.Width(70f))) TogglePreview();
            if (GUILayout.Button("|◀", GUILayout.Width(32f))) SetPlayhead(0f);
            GUILayout.Label(FormatTime(playhead), GUILayout.Width(70f));
            follow = GUILayout.Toggle(follow, "再生位置を追う", GUILayout.Width(100f));
            GUILayout.FlexibleSpace();
            GUILayout.Label("ズーム", GUILayout.Width(40f));
            pxPerSec = GUILayout.HorizontalSlider(pxPerSec, 20f, 800f, GUILayout.Width(160f));
            GUILayout.Label($"バー {song.notes.Count} 本", GUILayout.Width(80f));
            EditorGUILayout.EndHorizontal();
        }

        // ───────────────────────────── タイムライン

        void GetPitchRange(out int lo, out int hi)
        {
            if (song.TryGetPitchRange(out int min, out int max))
            {
                lo = min - 3;
                hi = max + 3;
            }
            else
            {
                lo = jsonSettings.minMidi;
                hi = jsonSettings.maxMidi;
            }
            if (hi - lo < 18)
            {
                int c = (hi + lo) / 2;
                lo = c - 9;
                hi = c + 9;
            }
        }

        void DrawTimeline(Rect rect)
        {
            var ruler = new Rect(rect.x + KeyWidth, rect.y, rect.width - KeyWidth, RulerHeight);
            var lane = new Rect(rect.x + KeyWidth, rect.y + RulerHeight, rect.width - KeyWidth, PageLaneHeight);
            float top = RulerHeight + PageLaneHeight;
            var keys = new Rect(rect.x, rect.y + top, KeyWidth, rect.height - top);
            var area = new Rect(rect.x + KeyWidth, rect.y + top, rect.width - KeyWidth, rect.height - top);
            GetPitchRange(out int lo, out int hi);
            float rowH = area.height / (hi - lo + 1);

            float X(float t) => area.x + (t - scrollTime) * pxPerSec;
            float T(float x) => scrollTime + (x - area.x) / pxPerSec;
            float RowTop(float p) => area.yMax - (p - lo + 1) * rowH;
            int P(float y) => lo + Mathf.FloorToInt((area.yMax - y) / rowH);

            int id = GUIUtility.GetControlID(FocusType.Keyboard);
            var e = Event.current;

            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, new Color(0.13f, 0.13f, 0.14f));
                // 鍵盤と行
                for (int p = lo; p <= hi; p++)
                {
                    float y = RowTop(p);
                    bool black = IsBlackKey(p);
                    EditorGUI.DrawRect(new Rect(area.x, y, area.width, rowH), black ? new Color(0.15f, 0.15f, 0.16f) : new Color(0.19f, 0.19f, 0.2f));
                    EditorGUI.DrawRect(new Rect(keys.x, y, keys.width, rowH - 1f), black ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.85f, 0.85f, 0.85f));
                    if (p % 12 == 0)
                    {
                        EditorGUI.DrawRect(new Rect(area.x, y + rowH - 1f, area.width, 1f), new Color(0.35f, 0.35f, 0.38f));
                        if (rowH >= 8f) GUI.Label(new Rect(keys.x + 2f, y + rowH * 0.5f - 7f, keys.width, 14f), NoteName(p), Styles.KeyLabel);
                    }
                }

                // 秒の目盛り
                EditorGUI.DrawRect(ruler, new Color(0.22f, 0.22f, 0.24f));
                float step = pxPerSec >= 100f ? 1f : pxPerSec >= 40f ? 2f : 5f;
                float tStart = Mathf.Floor(scrollTime / step) * step;
                for (float t = tStart; X(t) < area.xMax; t += step)
                {
                    float x = X(t);
                    if (x < area.x) continue;
                    EditorGUI.DrawRect(new Rect(x, area.y, 1f, area.height), new Color(1f, 1f, 1f, 0.06f));
                    EditorGUI.DrawRect(new Rect(x, ruler.yMax - 6f, 1f, 6f), Color.gray);
                    GUI.Label(new Rect(x + 2f, ruler.y, 60f, ruler.height), FormatTime(t, false), EditorStyles.miniLabel);
                }

                DrawPageLane(lane, X);

                GUI.BeginClip(area);
                var off = new Vector2(-area.x, -area.y);

                // ページ外を暗くし、ページの境目に線を引く
                var pages = song.pages;
                if (pages.Count > 0)
                {
                    float prevEnd = 0f;
                    for (int i = 0; i <= pages.Count; i++)
                    {
                        float gapEnd = i < pages.Count ? pages[i].start : Mathf.Max(song.Length + 10f, scrollTime + 10000f);
                        float gx0 = Mathf.Max(area.x, X(prevEnd)), gx1 = Mathf.Min(area.xMax, X(gapEnd));
                        if (gx1 > gx0) EditorGUI.DrawRect(new Rect(gx0 + off.x, 0f, gx1 - gx0, area.height), new Color(0f, 0f, 0f, 0.35f));
                        if (i < pages.Count)
                        {
                            var pc = i == selectedPage ? new Color(1f, 0.6f, 0.1f, 0.9f) : new Color(0.4f, 0.9f, 0.5f, 0.6f);
                            EditorGUI.DrawRect(new Rect(X(pages[i].start) + off.x, 0f, 1f, area.height), pc);
                            EditorGUI.DrawRect(new Rect(X(pages[i].end) - 1f + off.x, 0f, 1f, area.height), pc);
                            prevEnd = pages[i].end;
                        }
                    }
                }

                // 音程バー
                var notes = song.notes;
                for (int i = 0; i < notes.Count; i++)
                {
                    var n = notes[i];
                    float x0 = X(n.start), x1 = X(n.end);
                    if (x1 < area.x || x0 > area.xMax) continue;
                    var r = new Rect(x0 + off.x, RowTop(n.pitch) + 1f + off.y, Mathf.Max(2f, x1 - x0), rowH - 2f);
                    bool sel = n == selected;
                    if (sel) EditorGUI.DrawRect(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), new Color(1f, 0.6f, 0.1f));
                    EditorGUI.DrawRect(r, n.tie ? new Color(0.55f, 0.45f, 0.9f) : new Color(0.25f, 0.65f, 1f));
                    if (assignValid && i < assign.noteLabels.Length && !string.IsNullOrEmpty(assign.noteLabels[i]))
                        GUI.Label(new Rect(r.x, r.y - 15f, Mathf.Max(40f, r.width + 20f), 15f), assign.noteLabels[i], Styles.NoteLabel);
                }

                // 再生位置
                float px = X(playhead);
                if (px >= area.x && px <= area.xMax)
                    EditorGUI.DrawRect(new Rect(px + off.x, 0f, 2f, area.height), new Color(1f, 0.25f, 0.25f));
                GUI.EndClip();

                float rx = X(playhead);
                if (rx >= ruler.x && rx <= ruler.xMax) EditorGUI.DrawRect(new Rect(rx - 1f, ruler.y, 3f, ruler.height), new Color(1f, 0.25f, 0.25f));
            }

            HandleTimelineInput(e, id, ruler, lane, area, T, P, X, rowH);
        }

        void DrawPageLane(Rect lane, Func<float, float> X)
        {
            EditorGUI.DrawRect(lane, new Color(0.17f, 0.17f, 0.19f));
            GUI.Label(new Rect(lane.x - KeyWidth + 2f, lane.y + 1f, KeyWidth, lane.height), "ページ", EditorStyles.miniLabel);
            var pages = song.pages;
            // ページの外は伴奏（ゲーム画面では音程バーもカーソルも出さない）
            if (pages.Count > 0)
            {
                float prevEnd = 0f;
                for (int i = 0; i <= pages.Count; i++)
                {
                    float gapEnd = i < pages.Count ? pages[i].start : Mathf.Max(song.Length, prevEnd + 1f);
                    float gx0 = Mathf.Max(lane.x, X(prevEnd)), gx1 = Mathf.Min(lane.xMax, X(gapEnd));
                    if (gx1 - gx0 > 30f)
                        GUI.Label(new Rect(gx0 + 3f, lane.y + 1f, gx1 - gx0 - 3f, lane.height), "伴奏", EditorStyles.miniLabel);
                    if (i < pages.Count) prevEnd = pages[i].end;
                }
            }
            for (int i = 0; i < pages.Count; i++)
            {
                float x0 = Mathf.Max(lane.x, X(pages[i].start)), x1 = Mathf.Min(lane.xMax, X(pages[i].end));
                if (x1 <= x0) continue;
                var r = new Rect(x0, lane.y + 2f, x1 - x0, lane.height - 4f);
                bool sel = i == selectedPage;
                if (sel) EditorGUI.DrawRect(new Rect(r.x, r.y - 2f, r.width, r.height + 4f), new Color(1f, 0.6f, 0.1f));
                EditorGUI.DrawRect(sel ? new Rect(r.x + 1f, r.y, r.width - 2f, r.height) : r,
                    i % 2 == 0 ? new Color(0.25f, 0.55f, 0.35f) : new Color(0.2f, 0.45f, 0.5f));
                if (r.width > 24f) GUI.Label(new Rect(r.x + 3f, lane.y + 1f, r.width - 3f, lane.height), $"P{i + 1}", Styles.NoteLabel);
            }
        }

        /// <summary>ページ段でマウス位置に近いページの端。見つからなければ -1。</summary>
        int PageEdgeHit(float mouseX, Func<float, float> X, out bool isStart)
        {
            isStart = false;
            int best = -1;
            float bestScore = float.MaxValue;
            var pages = song.pages;
            for (int i = 0; i < pages.Count; i++)
            {
                for (int k = 0; k < 2; k++)
                {
                    bool start = k == 0;
                    float x = X(start ? pages[i].start : pages[i].end);
                    float dist = Mathf.Abs(mouseX - x);
                    if (dist >= EdgeGrab) continue;
                    // 隣接するページの境目では、マウスがある側のページを優先する
                    bool inside = start ? mouseX >= x : mouseX < x;
                    float score = dist - (inside ? 0.5f : 0f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = i;
                        isStart = start;
                    }
                }
            }
            return best;
        }

        int PageAt(float t)
        {
            for (int i = 0; i < song.pages.Count; i++)
                if (t >= song.pages[i].start && t < song.pages[i].end) return i;
            return -1;
        }

        void HandleTimelineInput(Event e, int id, Rect ruler, Rect lane, Rect area, Func<float, float> T, Func<float, int> P,
            Func<float, float> X, float rowH)
        {
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                {
                    if (e.button != 0 || !(area.Contains(e.mousePosition) || ruler.Contains(e.mousePosition) || lane.Contains(e.mousePosition))) break;
                    GUIUtility.hotControl = id;
                    GUIUtility.keyboardControl = id;
                    float t = T(e.mousePosition.x);
                    if (ruler.Contains(e.mousePosition))
                    {
                        drag = DragMode.Seek;
                        SetPlayhead(t);
                        e.Use();
                        break;
                    }

                    if (lane.Contains(e.mousePosition))
                    {
                        selected = null;
                        int edge = PageEdgeHit(e.mousePosition.x, X, out bool isStart);
                        int inside = PageAt(t);
                        if (edge >= 0)
                        {
                            Undo.RecordObject(song, "Edit Page");
                            selectedPage = edge;
                            drag = isStart ? DragMode.PageStart : DragMode.PageEnd;
                            // 隣のページとくっついている境目は一緒に動かす
                            var pg = song.pages;
                            dragPageLinked = isStart
                                ? edge > 0 && Mathf.Abs(pg[edge - 1].end - pg[edge].start) < 0.001f
                                : edge + 1 < pg.Count && Mathf.Abs(pg[edge + 1].start - pg[edge].end) < 0.001f;
                        }
                        else if (inside >= 0)
                        {
                            selectedPage = inside;
                            drag = DragMode.Seek;
                            SetPlayhead(t);
                        }
                        else if (e.clickCount == 2)
                        {
                            SplitOrAddPageAt(t);
                            drag = DragMode.None;
                        }
                        else
                        {
                            selectedPage = -1;
                            drag = DragMode.Seek;
                            SetPlayhead(t);
                        }
                        e.Use();
                        Repaint();
                        break;
                    }

                    var hit = HitTest(e.mousePosition, area, X, rowH);
                    if (hit != null)
                    {
                        Undo.RecordObject(song, "Edit Pitch Bar");
                        selected = hit;
                        selectedPage = -1;
                        float x0 = X(hit.start), x1 = X(hit.end);
                        bool wide = x1 - x0 > EdgeGrab * 3f;
                        if (wide && e.mousePosition.x - x0 < EdgeGrab) drag = DragMode.ResizeLeft;
                        else if (wide && x1 - e.mousePosition.x < EdgeGrab) drag = DragMode.ResizeRight;
                        else drag = DragMode.Move;
                        dragMouseTime = t;
                        dragMousePitch = P(e.mousePosition.y);
                        dragStart = hit.start;
                        dragEnd = hit.end;
                        dragPitch = hit.pitch;
                    }
                    else if (e.clickCount == 2)
                    {
                        Undo.RecordObject(song, "Add Pitch Bar");
                        var n = new PitchNote(Mathf.Max(0f, t), Mathf.Max(0f, t) + 0.3f, P(e.mousePosition.y));
                        song.notes.Add(n);
                        selected = n;
                        RefreshAssign(true);
                        drag = DragMode.None;
                    }
                    else
                    {
                        selected = null;
                        selectedPage = -1;
                        drag = DragMode.Seek;
                        SetPlayhead(t);
                    }
                    e.Use();
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (GUIUtility.hotControl != id) break;
                    float t = T(e.mousePosition.x);
                    switch (drag)
                    {
                        case DragMode.Seek:
                            SetPlayhead(t);
                            break;
                        case DragMode.Move when selected != null:
                        {
                            float dt = t - dragMouseTime;
                            float start = Mathf.Max(0f, dragStart + dt);
                            selected.start = start;
                            selected.end = start + (dragEnd - dragStart);
                            selected.pitch = dragPitch + P(e.mousePosition.y) - dragMousePitch;
                            EditorUtility.SetDirty(song);
                            break;
                        }
                        case DragMode.ResizeLeft when selected != null:
                            selected.start = Mathf.Clamp(t, 0f, selected.end - 0.02f);
                            EditorUtility.SetDirty(song);
                            break;
                        case DragMode.ResizeRight when selected != null:
                            selected.end = Mathf.Max(t, selected.start + 0.02f);
                            EditorUtility.SetDirty(song);
                            break;
                        case DragMode.PageStart when selectedPage >= 0 && selectedPage < song.pages.Count:
                        {
                            var pg = song.pages;
                            var p = pg[selectedPage];
                            float lo = selectedPage > 0 ? (dragPageLinked ? pg[selectedPage - 1].start + MinPageLength : pg[selectedPage - 1].end) : 0f;
                            p.start = Mathf.Clamp(t, lo, p.end - MinPageLength);
                            if (dragPageLinked) pg[selectedPage - 1].end = p.start;
                            EditorUtility.SetDirty(song);
                            break;
                        }
                        case DragMode.PageEnd when selectedPage >= 0 && selectedPage < song.pages.Count:
                        {
                            var pg = song.pages;
                            var p = pg[selectedPage];
                            float hi = selectedPage + 1 < pg.Count
                                ? (dragPageLinked ? pg[selectedPage + 1].end - MinPageLength : pg[selectedPage + 1].start)
                                : float.MaxValue;
                            p.end = Mathf.Clamp(t, p.start + MinPageLength, hi);
                            if (dragPageLinked) pg[selectedPage + 1].start = p.end;
                            EditorUtility.SetDirty(song);
                            break;
                        }
                    }
                    e.Use();
                    Repaint();
                    break;
                }
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    if (drag == DragMode.Move || drag == DragMode.ResizeLeft || drag == DragMode.ResizeRight) RefreshAssign(true);
                    drag = DragMode.None;
                    e.Use();
                    break;
                case EventType.ScrollWheel:
                {
                    if (!area.Contains(e.mousePosition) && !ruler.Contains(e.mousePosition) && !lane.Contains(e.mousePosition)) break;
                    if (e.control || e.command)
                    {
                        float tm = T(e.mousePosition.x);
                        pxPerSec = Mathf.Clamp(pxPerSec * (e.delta.y > 0 ? 1f / 1.15f : 1.15f), 20f, 800f);
                        scrollTime = Mathf.Max(0f, tm - (e.mousePosition.x - area.x) / pxPerSec);
                    }
                    else
                    {
                        float d = Mathf.Abs(e.delta.x) > Mathf.Abs(e.delta.y) ? e.delta.x : e.delta.y;
                        scrollTime = Mathf.Max(0f, scrollTime + d * 30f / pxPerSec);
                    }
                    e.Use();
                    Repaint();
                    break;
                }
                case EventType.KeyDown:
                    if (GUIUtility.keyboardControl != id && GUIUtility.keyboardControl != 0) break;
                    if (HandleKey(e)) e.Use();
                    break;
            }
        }

        PitchNote HitTest(Vector2 mouse, Rect area, Func<float, float> X, float rowH)
        {
            GetPitchRange(out int lo, out _);
            for (int i = song.notes.Count - 1; i >= 0; i--)
            {
                var n = song.notes[i];
                float top = area.yMax - (n.pitch - lo + 1) * rowH;
                var r = new Rect(X(n.start) - 2f, top, Mathf.Max(6f, X(n.end) - X(n.start) + 4f), rowH);
                if (r.Contains(mouse)) return n;
            }
            return null;
        }

        bool HandleKey(Event e)
        {
            var notes = song.notes;
            int index = selected != null ? notes.IndexOf(selected) : -1;
            switch (e.keyCode)
            {
                case KeyCode.Space:
                    TogglePreview();
                    return true;
                case KeyCode.Home:
                    SetPlayhead(0f);
                    return true;
                case KeyCode.LeftArrow:
                case KeyCode.RightArrow:
                {
                    if (notes.Count == 0) return true;
                    int next = index < 0 ? FirstNoteAfter(playhead) : index + (e.keyCode == KeyCode.RightArrow ? 1 : -1);
                    next = Mathf.Clamp(next, 0, notes.Count - 1);
                    selected = notes[next];
                    EnsureVisible(selected.start);
                    Repaint();
                    return true;
                }
                case KeyCode.P:
                    SplitOrAddPageAt(playhead);
                    return true;
                case KeyCode.Delete:
                case KeyCode.Backspace:
                    if (index < 0 && selectedPage >= 0)
                    {
                        DeletePage(selectedPage);
                        return true;
                    }
                    break;
            }
            if (index < 0) return false;

            switch (e.keyCode)
            {
                case KeyCode.Delete:
                case KeyCode.Backspace:
                    Undo.RecordObject(song, "Delete Pitch Bar");
                    notes.RemoveAt(index);
                    selected = notes.Count > 0 ? notes[Mathf.Min(index, notes.Count - 1)] : null;
                    break;
                case KeyCode.T:
                    Undo.RecordObject(song, "Toggle Tie");
                    selected.tie = !selected.tie;
                    break;
                case KeyCode.S:
                    if (playhead <= selected.start + 0.01f || playhead >= selected.end - 0.01f) return true;
                    Undo.RecordObject(song, "Split Pitch Bar");
                    var right = new PitchNote(playhead, selected.end, selected.pitch);
                    selected.end = playhead;
                    notes.Insert(index + 1, right);
                    break;
                case KeyCode.M:
                    if (index + 1 >= notes.Count) return true;
                    Undo.RecordObject(song, "Merge Pitch Bars");
                    selected.end = Mathf.Max(selected.end, notes[index + 1].end);
                    notes.RemoveAt(index + 1);
                    break;
                case KeyCode.UpArrow:
                case KeyCode.DownArrow:
                    Undo.RecordObject(song, "Change Pitch");
                    selected.pitch += (e.keyCode == KeyCode.UpArrow ? 1 : -1) * (e.shift ? 12 : 1);
                    break;
                default:
                    return false;
            }
            RefreshAssign(true);
            Repaint();
            return true;
        }

        int FirstNoteAfter(float t)
        {
            for (int i = 0; i < song.notes.Count; i++)
                if (song.notes[i].end >= t) return i;
            return song.notes.Count - 1;
        }

        void EnsureVisible(float t)
        {
            float visible = timelineWidth / pxPerSec;
            if (t < scrollTime || t > scrollTime + visible) scrollTime = Mathf.Max(0f, t - visible * 0.3f);
        }

        // ───────────────────────────── 試聴

        void TogglePreview()
        {
            if (preview != null && preview.isPlaying)
            {
                StopPreview();
                return;
            }
            var clip = song != null ? song.audioClip : null;
            if (clip == null) return;
            if (preview == null)
            {
                var go = EditorUtility.CreateGameObjectWithHideFlags("KaraokePreviewAudio", HideFlags.HideAndDontSave, typeof(AudioSource));
                preview = go.GetComponent<AudioSource>();
                preview.playOnAwake = false;
                preview.spatialBlend = 0f;
            }
            if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            preview.clip = clip;
            preview.time = Mathf.Clamp(playhead, 0f, clip.length - 0.05f);
            preview.Play();
        }

        void StopPreview()
        {
            if (preview != null) preview.Stop();
        }

        void SetPlayhead(float t)
        {
            playhead = Mathf.Max(0f, t);
            if (preview != null && preview.isPlaying && preview.clip != null)
                preview.time = Mathf.Clamp(playhead, 0f, preview.clip.length - 0.05f);
            Repaint();
        }

        // ───────────────────────────── 補助

        static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

        static string NoteName(int midi) => NoteNames[((midi % 12) + 12) % 12] + (Mathf.FloorToInt(midi / 12f) - 1);

        static bool IsBlackKey(int midi)
        {
            int k = ((midi % 12) + 12) % 12;
            return k == 1 || k == 3 || k == 6 || k == 8 || k == 10;
        }

        static string FormatTime(float t, bool fraction = true)
        {
            t = Mathf.Max(0f, t);
            int m = (int)(t / 60f);
            float s = t - m * 60f;
            return fraction ? $"{m}:{s:00.00}" : $"{m}:{(int)s:00}";
        }

        static class Styles
        {
            public static readonly GUIStyle KeyLabel = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.2f, 0.2f, 0.2f) },
                fontStyle = FontStyle.Bold
            };

            public static readonly GUIStyle NoteLabel = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = Color.white },
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Overflow
            };
        }
    }
}
