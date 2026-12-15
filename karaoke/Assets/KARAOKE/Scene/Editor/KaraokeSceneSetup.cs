using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Karaoke.EditorTools
{
    /// <summary>開いているシーンにカラオケ画面（Canvas・音程バー・歌詞・プレイヤー）を作る。</summary>
    public static class KaraokeSceneSetup
    {
        const string DefaultClipPath = "Assets/KARAOKE/Audio/Music/mammoth.mp3";

        [MenuItem("KARAOKE/開いているシーンにカラオケ画面を作成", priority = 20)]
        public static void CreateKaraokeUI()
        {
            var existing = Object.FindAnyObjectByType<KaraokePlayer>();
            if (existing != null &&
                !EditorUtility.DisplayDialog("カラオケ画面を作成", "シーンにはすでに KaraokePlayer があります。もう1つ作りますか？", "作成する", "やめる"))
                return;

            var song = FindOrCreateSong();

            // Canvas
            var canvasGo = new GameObject("KaraokeCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.layer = LayerMask.NameToLayer("UI");
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Undo.RegisterCreatedObjectUndo(canvasGo, "Create Karaoke UI");

            // 背景（黒帯と背景動画）。いちばん後ろ
            var bgRt = NewRect("Background", canvasGo.transform);
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var background = bgRt.gameObject.AddComponent<ScreenBackgroundView>();

            // 音程バー（画面上部）
            var pitchRt = NewRect("PitchBar", canvasGo.transform);
            pitchRt.anchorMin = new Vector2(0f, 1f);
            pitchRt.anchorMax = new Vector2(1f, 1f);
            pitchRt.pivot = new Vector2(0.5f, 1f);
            pitchRt.offsetMin = new Vector2(80f, -300f);
            pitchRt.offsetMax = new Vector2(-80f, -40f);
            var pitchBar = pitchRt.gameObject.AddComponent<PitchBarView>();
            background.pitchBar = pitchRt;

            // 歌詞（画面下部、2段。上段は左寄せ、下段は右寄せ）
            var lyricsRt = NewRect("Lyrics", canvasGo.transform);
            lyricsRt.anchorMin = new Vector2(0f, 0f);
            lyricsRt.anchorMax = new Vector2(1f, 0f);
            lyricsRt.pivot = new Vector2(0.5f, 0f);
            lyricsRt.offsetMin = new Vector2(120f, 60f);
            lyricsRt.offsetMax = new Vector2(-120f, 360f);
            var lyrics = lyricsRt.gameObject.AddComponent<LyricsView>();
            var upper = NewRow("Row1", lyricsRt, 1f, TextAnchor.LowerLeft);
            var lower = NewRow("Row2", lyricsRt, 0f, TextAnchor.LowerRight);
            lyrics.rows = new[] { upper, lower };

            // 曲名・歌手名（最初の伴奏中だけ表示）
            var titleRt = NewRect("Title", canvasGo.transform);
            titleRt.anchorMin = Vector2.zero;
            titleRt.anchorMax = Vector2.one;
            titleRt.offsetMin = Vector2.zero;
            titleRt.offsetMax = Vector2.zero;
            var titleView = titleRt.gameObject.AddComponent<TitleView>();

            // プレイヤー
            var playerGo = new GameObject("KaraokePlayer", typeof(AudioSource), typeof(KaraokePlayer));
            Undo.RegisterCreatedObjectUndo(playerGo, "Create Karaoke UI");
            var player = playerGo.GetComponent<KaraokePlayer>();
            player.song = song;
            player.pitchBar = pitchBar;
            player.lyrics = lyrics;
            player.titleView = titleView;
            player.background = background;
            var audio = playerGo.GetComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 0f;

            Selection.activeObject = playerGo;
            EditorSceneManager.MarkSceneDirty(canvasGo.scene);
            Debug.Log("[Karaoke] カラオケ画面を作成しました。シーンを保存してから Play してください。");
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static RectTransform NewRow(string name, RectTransform parent, float anchorY, TextAnchor align)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = new Vector2(0f, anchorY);
            rt.anchorMax = new Vector2(1f, anchorY);
            rt.pivot = new Vector2(0.5f, anchorY);
            rt.sizeDelta = new Vector2(0f, 140f);
            rt.anchoredPosition = Vector2.zero;
            var layout = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.childAlignment = align;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.spacing = 0f;
            return rt;
        }

        static KaraokeSongData FindOrCreateSong()
        {
            if (Selection.activeObject is KaraokeSongData selected) return selected;
            foreach (var guid in AssetDatabase.FindAssets("t:KaraokeSongData"))
            {
                var data = AssetDatabase.LoadAssetAtPath<KaraokeSongData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data != null) return data;
            }
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(DefaultClipPath);
            return clip != null ? KaraokeSongEditorWindow.CreateSongAsset(clip, null) : null;
        }
    }
}
