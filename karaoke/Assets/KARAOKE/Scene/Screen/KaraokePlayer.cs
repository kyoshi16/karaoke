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
        [Tooltip("選べる曲の一覧。2曲以上あると、難易度選択の前に曲選択画面を出す")]
        public KaraokeSongData[] songs;
        [Tooltip("曲選択画面。未設定なら歌詞と同じキャンバスのいちばん前に自動で作る")]
        public SongSelectView songSelect;
        public bool selectSong = true;
        public PitchBarView pitchBar;
        public LyricsView lyrics;
        [Tooltip("最初の伴奏中に曲名と歌手名を出す表示。未設定なら歌詞と同じキャンバスに自動で作る")]
        public TitleView titleView;
        public bool showTitle = true;
        [Tooltip("黒帯と背景動画。未設定なら歌詞と同じキャンバスのいちばん後ろに自動で作る")]
        public ScreenBackgroundView background;
        public bool showBackground = true;
        [Tooltip("再生前に難易度選択画面を出す。未設定なら歌詞と同じキャンバスのいちばん前に自動で作る")]
        public DifficultySelectView difficultySelect;
        public bool selectDifficulty = true;

        /// <summary>選ばれた難易度。</summary>
        public KaraokeDifficulty Difficulty { get; private set; } = KaraokeDifficulty.Normal;
        /// <summary>難易度が決まったときに呼ばれる。</summary>
        public event System.Action<KaraokeDifficulty> DifficultyDecided;

        [Tooltip("音程バーに合わせた上下入力（W/S）の音ゲー。未設定なら音程バーのすぐ前に自動で作る")]
        public RhythmGameView rhythmGame;
        public bool enableRhythmGame = true;
        bool difficultyChosen;

        public bool playOnStart = true;
        [Tooltip("再生開始までの待ち時間（秒）")]
        public float startDelay = 1f;
        [Tooltip("Space: 一時停止/再開、←/→: 5秒戻る/進む")]
        public bool enableKeyboardControl = true;

        AudioSource source;
        bool paused;
        bool videoStarted;

        // WebGL（ブラウザの Web Audio）では PlayScheduled / timeSamples が使えない環境があるので、
        // 秒単位の time と、待ってから Play する方式に切り替える
#if UNITY_WEBGL && !UNITY_EDITOR
        static readonly bool WebAudio = true;
#else
        static readonly bool WebAudio = false;
#endif
        Coroutine delayedPlay;

        /// <summary>楽曲の再生位置（秒）。</summary>
        public float CurrentTime
        {
            get
            {
                if (source == null || source.clip == null) return 0f;
                return WebAudio ? source.time : (float)source.timeSamples / source.clip.frequency;
            }
        }

        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
        }

        void Start()
        {
            if (song == null && SongChoices.Count > 0) song = SongChoices[0];
            if (song != null) Load(song);
            if (CanSelectSong) OpenSongSelect();
            else OpenDifficultyOrPlay();
        }

        void OpenDifficultyOrPlay()
        {
            if (selectDifficulty) OpenDifficultySelect();
            else
            {
                SetDifficulty(Difficulty);
                if (playOnStart) Play(startDelay);
            }
        }

        /// <summary>曲選択に並べる曲（songs から重複と空を除いたもの。song が含まれていなければ先頭に足す）。</summary>
        System.Collections.Generic.List<KaraokeSongData> SongChoices
        {
            get
            {
                var list = new System.Collections.Generic.List<KaraokeSongData>();
                if (songs != null)
                    foreach (var s in songs)
                        if (s != null && !list.Contains(s)) list.Add(s);
                if (song != null && !list.Contains(song)) list.Insert(0, song);
                return list;
            }
        }

        bool CanSelectSong => selectSong && SongChoices.Count > 1;

        bool SelectingSong => songSelect != null && songSelect.IsOpen;

        /// <summary>曲選択画面を出す。決定したら難易度選択へ進む。</summary>
        public void OpenSongSelect()
        {
            if (songSelect == null) songSelect = CreateSongSelect();
            if (songSelect == null)
            {
                OpenDifficultyOrPlay();
                return;
            }
            Stop();
            songSelect.Open(SongChoices, song, s =>
            {
                if (s != song) Load(s);
                OpenDifficultyOrPlay();
            });
        }

        SongSelectView CreateSongSelect()
        {
            var rt = CreateFullScreen("SongSelect");
            if (rt == null) return null;
            rt.SetAsLastSibling();
            return rt.gameObject.AddComponent<SongSelectView>();
        }

        /// <summary>再生を止めて曲の頭に戻す。</summary>
        public void Stop()
        {
            if (delayedPlay != null) { StopCoroutine(delayedPlay); delayedPlay = null; }
            source.Stop();
            paused = false;
            // 流れ始めた動画だけ頭に戻す（まだなら準備済みのまま使う）
            if (background != null && videoStarted) background.Setup(song);
            videoStarted = false;
            if (rhythmGame != null) rhythmGame.OnSeek();
        }

        /// <summary>難易度を決めて音ゲーの譜面を作り直す。</summary>
        public void SetDifficulty(KaraokeDifficulty difficulty)
        {
            Difficulty = difficulty;
            difficultyChosen = true;
            SetupRhythmGame();
            DifficultyDecided?.Invoke(difficulty);
        }

        void SetupRhythmGame()
        {
            if (!enableRhythmGame || pitchBar == null || !difficultyChosen) return;
            if (rhythmGame == null) rhythmGame = CreateRhythmGame();
            rhythmGame.Setup(song, Difficulty, pitchBar);
        }

        RhythmGameView CreateRhythmGame()
        {
            var src = (RectTransform)pitchBar.transform;
            var rt = KaraokeUIUtil.CreateRect("RhythmGame", src.parent);
            rt.SetSiblingIndex(src.GetSiblingIndex() + 1);
            return rt.gameObject.AddComponent<RhythmGameView>();
        }

        bool SelectingDifficulty => difficultySelect != null && difficultySelect.IsOpen;

        /// <summary>難易度選択画面を出す。決定したら（playOnStart なら）再生を始める。</summary>
        public void OpenDifficultySelect()
        {
            if (difficultySelect == null) difficultySelect = CreateDifficultySelect();
            if (difficultySelect == null)
            {
                SetDifficulty(Difficulty);
                if (playOnStart) Play(startDelay);
                return;
            }
            difficultySelect.Open(song, Difficulty, d =>
            {
                SetDifficulty(d);
                if (playOnStart) Play(startDelay);
            }, CanSelectSong ? OpenSongSelect : (System.Action)null);
        }

        DifficultySelectView CreateDifficultySelect()
        {
            var rt = CreateFullScreen("DifficultySelect");
            if (rt == null) return null;
            rt.SetAsLastSibling();
            return rt.gameObject.AddComponent<DifficultySelectView>();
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
            SetupRhythmGame();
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
            paused = false;
            if (WebAudio)
            {
                if (delayedPlay != null) StopCoroutine(delayedPlay);
                delayedPlay = StartCoroutine(PlayAfter(Mathf.Max(0f, delay)));
                return;
            }
            source.PlayScheduled(AudioSettings.dspTime + Mathf.Max(0f, delay));
        }

        System.Collections.IEnumerator PlayAfter(float delay)
        {
            if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
            delayedPlay = null;
            if (!paused) source.Play();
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
            if (WebAudio) source.time = t;
            else source.timeSamples = Mathf.Clamp((int)(t * source.clip.frequency), 0, source.clip.samples - 1);
            if (rhythmGame != null) rhythmGame.OnSeek();
            if (!source.isPlaying && !paused) source.Play();
        }

        void Update()
        {
            // 曲・難易度の選択中と、決定したキーと同じフレームは再生操作を受け付けない
            bool selecting = SelectingSong || SelectingDifficulty;
            if (enableKeyboardControl && !selecting &&
                (difficultySelect == null || difficultySelect.ClosedFrame != Time.frameCount) &&
                (songSelect == null || songSelect.ClosedFrame != Time.frameCount))
                HandleKeyboard();
            if (song == null) return;
            float t = CurrentTime + song.displayOffset;
            if (pitchBar != null) pitchBar.SetTime(t);
            if (rhythmGame != null) rhythmGame.SetTime(t, source.isPlaying && !paused && !selecting);
            if (lyrics != null) lyrics.SetTime(t);
            if (titleView != null) titleView.SetTime(showTitle && !selecting ? t : float.MaxValue);

            if (background != null)
            {
                // 曲の音が鳴り始めたら動画も流す（PlayScheduled の待ち時間に合わせる）
                if (!videoStarted && source.isPlaying && CurrentTime > 0f)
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
