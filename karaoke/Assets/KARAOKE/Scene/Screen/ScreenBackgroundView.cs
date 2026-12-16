using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Karaoke
{
    /// <summary>
    /// 画面の背景。音程バーの後ろ（少しはみ出す）と画面の下に黒い帯を出し、その間に背景動画を表示する。
    /// UI は実行時に自分の子として作る（この RectTransform はキャンバス全体に広げ、いちばん後ろに置く）。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class ScreenBackgroundView : MonoBehaviour
    {
        [Header("帯")]
        [Tooltip("上の黒帯の下端を合わせる音程バー（未設定なら topBandHeight を使う）")]
        public RectTransform pitchBar;
        [Tooltip("上の黒帯が音程バーの下端からはみ出す量（px）")]
        public float topBandOverhang = 24f;
        [Tooltip("音程バーが無いときの上の黒帯の高さ（px）")]
        public float topBandHeight = 340f;
        [Tooltip("下の黒帯の高さ（px）。0 で無し")]
        public float bottomBandHeight = 0f;
        public Color bandColor = Color.black;
        [Tooltip("動画が無いときに帯の間に出す色")]
        public Color emptyColor = Color.black;

        [Header("動画")]
        [Tooltip("曲データに動画が無いときに流す動画")]
        public VideoClip defaultVideo;
        [Tooltip("曲データに動画が無いときに流す動画のパス/URL（defaultVideo より後）")]
        public string defaultVideoUrl = "";
        public bool loop = true;
        [Tooltip("true: 表示領域いっぱいに広げてはみ出た部分を切る / false: 全体が収まるように表示")]
        public bool cover = true;

        /// <summary>WebGL ビルドで VideoClip のファイルを置く StreamingAssets 内のフォルダ（ビルド時にコピーする）。</summary>
        public const string WebGLVideoFolder = "Videos";
        public const string WebGLVideoExtension = ".mp4";

        RectTransform area, topBand, bottomBand, videoRect;
        RawImage videoImage;
        Image emptyImage;
        VideoPlayer video;
        RenderTexture renderTexture;
        bool built, hasVideo, paused, playRequested;

        public void Setup(KaraokeSongData song)
        {
            Build();
            StopVideo();

            VideoClip clip = song != null ? song.backgroundVideo : null;
            string url = song != null ? song.backgroundVideoUrl : "";
            if (clip == null && string.IsNullOrEmpty(url))
            {
                clip = defaultVideo;
                url = defaultVideoUrl;
            }

            hasVideo = clip != null || !string.IsNullOrEmpty(url);
            videoImage.enabled = false;
            if (!hasVideo) return;

#if UNITY_WEBGL && !UNITY_EDITOR
            // WebGL は VideoClip を再生できない。ビルド時に StreamingAssets/Videos へコピーしたファイルを URL で読む
            if (clip != null)
            {
                url = WebGLVideoFolder + "/" + clip.name + WebGLVideoExtension;
                clip = null;
            }
#endif

            if (clip != null)
            {
                video.source = VideoSource.VideoClip;
                video.clip = clip;
            }
            else
            {
                video.source = VideoSource.Url;
                video.url = ToUrl(url);
            }
            video.isLooping = loop;
            video.Prepare();
        }

        /// <summary>パス（絶対パス、または StreamingAssets からの相対パス）を VideoPlayer の URL にする。</summary>
        static string ToUrl(string path)
        {
            if (path.Contains("://")) return path;
            if (System.IO.Path.IsPathRooted(path)) return "file://" + path.Replace('\\', '/');
            return System.IO.Path.Combine(Application.streamingAssetsPath, path).Replace('\\', '/');
        }

        /// <summary>楽曲の再生開始に合わせて動画を流す。</summary>
        public void Play()
        {
            paused = false;
            playRequested = true;
            if (hasVideo && video.isPrepared) video.Play();
        }

        public void SetPaused(bool value)
        {
            if (paused == value) return;
            paused = value;
            if (!hasVideo || !video.isPrepared) return;
            if (paused) video.Pause();
            else if (playRequested) video.Play();
        }

        void Build()
        {
            if (built) return;
            built = true;
            area = (RectTransform)transform;

            var bg = KaraokeUIUtil.CreateImage("Empty", transform, emptyColor);
            emptyImage = bg;
            KaraokeUIUtil.Stretch(bg.rectTransform);

            // 動画は帯の間の領域にマスクして表示する
            videoRect = KaraokeUIUtil.CreateRect("VideoArea", transform);
            videoRect.gameObject.AddComponent<RectMask2D>();
            videoImage = KaraokeUIUtil.CreateRect("Video", videoRect).gameObject.AddComponent<RawImage>();
            videoImage.raycastTarget = false;
            videoImage.enabled = false;
            var vr = videoImage.rectTransform;
            vr.anchorMin = vr.anchorMax = new Vector2(0.5f, 0.5f);
            vr.pivot = new Vector2(0.5f, 0.5f);

            topBand = KaraokeUIUtil.CreateImage("TopBand", transform, bandColor).rectTransform;
            topBand.anchorMin = new Vector2(0f, 1f);
            topBand.anchorMax = new Vector2(1f, 1f);
            topBand.pivot = new Vector2(0.5f, 1f);
            topBand.anchoredPosition = Vector2.zero;

            bottomBand = KaraokeUIUtil.CreateImage("BottomBand", transform, bandColor).rectTransform;
            bottomBand.anchorMin = new Vector2(0f, 0f);
            bottomBand.anchorMax = new Vector2(1f, 0f);
            bottomBand.pivot = new Vector2(0.5f, 0f);
            bottomBand.anchoredPosition = Vector2.zero;

            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.audioOutputMode = VideoAudioOutputMode.None;
            video.skipOnDrop = true;
            video.prepareCompleted += OnPrepared;
            video.errorReceived += (_, message) => Debug.LogWarning("[Karaoke] 背景動画を再生できません: " + message);
        }

        void OnPrepared(VideoPlayer vp)
        {
            int w = Mathf.Max(1, (int)vp.width), h = Mathf.Max(1, (int)vp.height);
            if (renderTexture == null || renderTexture.width != w || renderTexture.height != h)
            {
                ReleaseTexture();
                renderTexture = new RenderTexture(w, h, 0) { name = "KaraokeBackgroundVideo" };
                renderTexture.Create();
            }
            vp.targetTexture = renderTexture;
            videoImage.texture = renderTexture;
            videoImage.enabled = true;
            if (playRequested && !paused) vp.Play();
            else vp.StepForward(); // 再生前も最初の絵を出しておく
        }

        void LateUpdate()
        {
            if (!built) return;
            float canvasH = area.rect.height, canvasW = area.rect.width;

            // 上の帯: 画面上端から音程バーの下端 + はみ出し分まで
            float topH = topBandHeight;
            if (pitchBar != null)
            {
                var corners = new Vector3[4];
                pitchBar.GetWorldCorners(corners);
                float bottomY = area.InverseTransformPoint(corners[0]).y; // area の pivot 基準
                float areaTop = (1f - area.pivot.y) * canvasH;
                topH = areaTop - bottomY + topBandOverhang;
            }
            topH = Mathf.Clamp(topH, 0f, canvasH);
            float bottomH = Mathf.Clamp(bottomBandHeight, 0f, canvasH - topH);
            SetHeight(topBand, topH);
            SetHeight(bottomBand, bottomH);

            // 動画の領域: 帯の間
            videoRect.anchorMin = Vector2.zero;
            videoRect.anchorMax = Vector2.one;
            videoRect.offsetMin = new Vector2(0f, bottomH);
            videoRect.offsetMax = new Vector2(0f, -topH);

            if (videoImage.enabled && renderTexture != null)
            {
                float aw = canvasW, ah = Mathf.Max(1f, canvasH - topH - bottomH);
                float vAspect = (float)renderTexture.width / renderTexture.height;
                float scale = cover ? Mathf.Max(aw / vAspect, ah) : Mathf.Min(aw / vAspect, ah);
                videoImage.rectTransform.sizeDelta = new Vector2(scale * vAspect, scale);
            }
        }

        static void SetHeight(RectTransform rt, float h)
        {
            rt.gameObject.SetActive(h > 0f);
            rt.sizeDelta = new Vector2(0f, h);
        }

        void StopVideo()
        {
            playRequested = false;
            if (video == null) return;
            video.Stop();
            video.clip = null;
            video.url = "";
        }

        void ReleaseTexture()
        {
            if (renderTexture == null) return;
            if (video != null && video.targetTexture == renderTexture) video.targetTexture = null;
            renderTexture.Release();
            Destroy(renderTexture);
            renderTexture = null;
        }

        void OnValidate()
        {
            if (emptyImage != null) emptyImage.color = emptyColor;
            if (topBand != null) topBand.GetComponent<Image>().color = bandColor;
            if (bottomBand != null) bottomBand.GetComponent<Image>().color = bandColor;
            if (video != null) video.isLooping = loop;
        }

        void OnDestroy()
        {
            ReleaseTexture();
        }
    }
}
