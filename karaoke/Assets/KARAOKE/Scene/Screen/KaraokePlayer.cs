using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Karaoke
{
    /// <summary>楽曲を再生し、再生位置を音程バーと歌詞の表示に伝える。</summary>
    [RequireComponent(typeof(AudioSource))]
    public class KaraokePlayer : MonoBehaviour
    {
        public KaraokeSongData song;
        public PitchBarView pitchBar;
        public LyricsView lyrics;
        [Tooltip("最初の伴奏中に曲名と歌手名を出す表示。未設定なら歌詞と同じキャンバスに自動で作る")]
        public TitleView titleView;
        public bool showTitle = true;
        [Tooltip("黒帯と背景動画。未設定なら歌詞と同じキャンバスのいちばん後ろに自動で作る")]
        public ScreenBackgroundView background;
        public bool showBackground = true;

        public bool playOnStart = true;
        [Tooltip("再生開始までの待ち時間（秒）")]
        public float startDelay = 1f;
        [Tooltip("Space: 一時停止/再開、←/→: 5秒戻る/進む")]
        public bool enableKeyboardControl = true;

        AudioSource source;
        bool paused;
        bool videoStarted;

        /// <summary>楽曲の再生位置（秒）。</summary>
        public float CurrentTime =>
            source != null && source.clip != null ? (float)source.timeSamples / source.clip.frequency : 0f;

        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
        }

        void Start()
        {
            if (song != null) Load(song);
            if (playOnStart) Play(startDelay);
        }

        public void Load(KaraokeSongData data)
        {
            song = data;
            source.Stop();
            source.clip = song.audioClip;
            if (source.clip != null && source.clip.loadState != AudioDataLoadState.Loaded) source.clip.LoadAudioData();
            if (pitchBar != null) pitchBar.Setup(song);
            if (lyrics != null) lyrics.Setup(song);
            if (showTitle && titleView == null) titleView = CreateTitleView();
            if (titleView != null) titleView.Setup(song);
            if (showBackground && background == null) background = CreateBackground();
            if (background != null) background.Setup(song);
            paused = false;
            videoStarted = false;
        }

        /// <summary>歌詞（または音程バー）のあるキャンバスに、全面に広がる UI を作る。</summary>
        RectTransform CreateFullScreen(string name)
        {
            Component anchor = lyrics != null ? lyrics : (Component)pitchBar;
            var canvas = anchor != null ? anchor.GetComponentInParent<Canvas>() : null;
            if (canvas == null) return null;
            var rt = KaraokeUIUtil.CreateRect(name, canvas.rootCanvas.transform);
            KaraokeUIUtil.Stretch(rt);
            return rt;
        }

        TitleView CreateTitleView()
        {
            var rt = CreateFullScreen("Title");
            if (rt == null) return null;
            rt.SetAsLastSibling();
            return rt.gameObject.AddComponent<TitleView>();
        }

        ScreenBackgroundView CreateBackground()
        {
            var rt = CreateFullScreen("Background");
            if (rt == null) return null;
            rt.SetAsFirstSibling();
            var bg = rt.gameObject.AddComponent<ScreenBackgroundView>();
            if (pitchBar != null) bg.pitchBar = (RectTransform)pitchBar.transform;
            return bg;
        }

        public void Play(float delay = 0f)
        {
            if (source.clip == null) return;
            source.PlayScheduled(AudioSettings.dspTime + Mathf.Max(0f, delay));
            paused = false;
        }

        public void TogglePause()
        {
            if (paused) source.UnPause();
            else source.Pause();
            paused = !paused;
        }

        public void Seek(float seconds)
        {
            if (source.clip == null) return;
            float t = Mathf.Clamp(seconds, 0f, source.clip.length - 0.05f);
            source.timeSamples = Mathf.Clamp((int)(t * source.clip.frequency), 0, source.clip.samples - 1);
            if (!source.isPlaying && !paused) source.Play();
        }

        void Update()
        {
            if (enableKeyboardControl) HandleKeyboard();
            if (song == null) return;
            float t = CurrentTime + song.displayOffset;
            if (pitchBar != null) pitchBar.SetTime(t);
            if (lyrics != null) lyrics.SetTime(t);
            if (titleView != null) titleView.SetTime(showTitle ? t : float.MaxValue);

            if (background != null)
            {
                // 曲の音が鳴り始めたら動画も流す（PlayScheduled の待ち時間に合わせる）
                if (!videoStarted && source.isPlaying && source.timeSamples > 0)
                {
                    background.Play();
                    videoStarted = true;
                }
                background.SetPaused(paused);
            }
        }

        void HandleKeyboard()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.spaceKey.wasPressedThisFrame) TogglePause();
            if (kb.rightArrowKey.wasPressedThisFrame) Seek(CurrentTime + 5f);
            if (kb.leftArrowKey.wasPressedThisFrame) Seek(CurrentTime - 5f);
#else
            if (Input.GetKeyDown(KeyCode.Space)) TogglePause();
            if (Input.GetKeyDown(KeyCode.RightArrow)) Seek(CurrentTime + 5f);
            if (Input.GetKeyDown(KeyCode.LeftArrow)) Seek(CurrentTime - 5f);
#endif
        }
    }
}
