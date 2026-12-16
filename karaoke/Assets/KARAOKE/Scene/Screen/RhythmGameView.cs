using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Karaoke
{
    /// <summary>
    /// 音程バーに合わせた上下入力の音ゲー。音程が上がるノートの頭で W、下がるノートの頭で S を押す。
    /// 入力には PERFECT / GOOD / MISS の判定を出す。
    /// 音程バーと同じ親に置き、毎フレーム音程バーと同じ位置・大きさに合わせる。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class RhythmGameView : MonoBehaviour
    {
        [Header("判定（秒、ずれの絶対値）")]
        public float perfectWindow = 0.08f;
        public float goodWindow = 0.18f;
        [Tooltip("これより早い入力は無視する。good より大きく、この範囲内の入力は MISS")]
        public float missWindow = 0.3f;
        [Tooltip("入力の時刻に足す秒数。入力が遅れがちなら マイナス にする")]
        public float inputOffset;
        [Tooltip("普通モードで、この秒数以上ノートが空いたら新しいフレーズとして最初の切り替わりを入力対象にする。0 で区切らない")]
        public float phraseGap = 1f;

        [Header("アイコン")]
        [Tooltip("上下アイコンの大きさ（px、光彩を含む）")]
        public float markerSize = 72f;

        [Header("文字")]
        [Tooltip("未指定なら OS の日本語フォントを使う")]
        public Font font;
        public int judgementFontSize = 56;
        public float judgementDuration = 0.6f;
        public float judgementRise = 50f;

        [Header("色")]
        public Color upColor = new Color(1f, 0.62f, 0.2f, 1f);
        public Color downColor = new Color(0.3f, 0.8f, 1f, 1f);
        public Color perfectColor = new Color(1f, 0.88f, 0.25f, 1f);
        public Color goodColor = new Color(0.45f, 1f, 0.55f, 1f);
        public Color missColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        public Color outlineColor = new Color(0f, 0f, 0f, 0.85f);

        /// <summary>判定が出たときに呼ばれる。</summary>
        public event System.Action<RhythmTarget, RhythmJudgement> Judged;

        public KaraokeDifficulty Difficulty { get; private set; }
        public IReadOnlyList<RhythmTarget> Targets => targets;

        enum State { Pending, Judged, Skipped }

        class Popup
        {
            public Text text;
            public float age;
            public Vector2 origin;
        }

        /// <summary>上下アイコン1個（光の輪・矢印・きらめき）。動かさずに表示する。</summary>
        class Marker
        {
            public RectTransform root;
            public Image halo, arrow, sparkle;
            public Color color;
        }

        PitchBarView pitchBar;
        List<RhythmTarget> targets = new List<RhythmTarget>();
        State[] states = new State[0];
        Marker[] markers = new Marker[0];
        RectTransform markerLayer, popupLayer;
        readonly List<Popup> popups = new List<Popup>();
        int next;
        bool needsResync = true;

        Font Font => font != null ? font : KaraokeUIUtil.DefaultFont;

        public void Setup(KaraokeSongData song, KaraokeDifficulty difficulty, PitchBarView bar)
        {
            pitchBar = bar;
            Difficulty = difficulty;
            for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
            popups.Clear();

            markerLayer = KaraokeUIUtil.CreateRect("Markers", transform);
            KaraokeUIUtil.Stretch(markerLayer);
            popupLayer = KaraokeUIUtil.CreateRect("Judgements", transform);
            KaraokeUIUtil.Stretch(popupLayer);

            float autoPage = bar != null && bar.mode == PitchBarView.ScrollMode.Page ? bar.visibleSeconds : 0f;
            targets = RhythmChart.Build(song, difficulty, phraseGap, autoPage);
            states = new State[targets.Count];
            markers = new Marker[targets.Count];
            for (int i = 0; i < targets.Count; i++) markers[i] = CreateMarker(targets[i].direction);
            next = 0;
            needsResync = true;
        }

        Marker CreateMarker(int direction)
        {
            var m = new Marker { color = direction > 0 ? upColor : downColor };
            m.root = KaraokeUIUtil.CreateRect("Marker", markerLayer);
            m.root.anchorMin = m.root.anchorMax = Vector2.zero;
            m.root.pivot = new Vector2(0.5f, 0.5f);
            m.root.sizeDelta = new Vector2(markerSize, markerSize);
            var haloColor = m.color;
            haloColor.a = 0.4f;
            m.halo = KaraokeUIUtil.CreateImage("Halo", m.root, haloColor, RhythmIcons.Halo);
            m.halo.type = Image.Type.Simple;
            KaraokeUIUtil.Stretch(m.halo.rectTransform, -markerSize * 0.25f);

            m.arrow = KaraokeUIUtil.CreateImage("Arrow", m.root, Color.white, RhythmIcons.Arrow(direction, m.color));
            m.arrow.type = Image.Type.Simple;
            KaraokeUIUtil.Stretch(m.arrow.rectTransform);

            // 矢印の先の横にきらめき
            m.sparkle = KaraokeUIUtil.CreateImage("Sparkle", m.root, Color.white, RhythmIcons.Sparkle);
            m.sparkle.type = Image.Type.Simple;
            var srt = m.sparkle.rectTransform;
            float body = markerSize * RhythmIcons.ArrowBodyRatio;
            srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 0.5f);
            srt.sizeDelta = Vector2.one * markerSize * 0.34f;
            srt.anchoredPosition = new Vector2(body * 0.38f, body * 0.32f * direction);
            m.sparkle.color = new Color(1f, 1f, 1f, 0.9f);

            m.root.gameObject.SetActive(false);
            return m;
        }

        /// <summary>
        /// 再生位置（音程バーと同じ表示上の秒）を反映する。毎フレーム、音程バーの SetTime の後に呼ぶ。
        /// acceptInput が false（再生前・一時停止中など）の間は入力も見逃しの判定もしない。
        /// </summary>
        public void SetTime(float t, bool acceptInput)
        {
            if (pitchBar == null) return;
            FollowPitchBar();

            // 開始時とシーク（巻き戻し・早送り）の後は、過ぎた所を判定せずに飛ばす
            if (needsResync)
            {
                Resync(t);
                needsResync = false;
            }

            if (acceptInput)
            {
                // 見逃し
                while (next < targets.Count && (states[next] != State.Pending || t > targets[next].time + goodWindow))
                {
                    if (states[next] == State.Pending) Judge(next, RhythmJudgement.Miss);
                    next++;
                }
                int pressed = ReadInput();
                if (pressed != 0) OnPress(pressed, t + inputOffset);
            }

            UpdateMarkers();
            UpdatePopups();
        }

        /// <summary>再生位置を飛ばしたときに呼ぶ。次の SetTime で、その位置より前の入力対象を判定せずに飛ばす。</summary>
        public void OnSeek()
        {
            needsResync = true;
        }

        void Resync(float t)
        {
            foreach (var p in popups) Destroy(p.text.gameObject);
            popups.Clear();
            next = targets.Count;
            for (int i = 0; i < targets.Count; i++)
            {
                bool pending = targets[i].time >= t - goodWindow;
                states[i] = pending ? State.Pending : State.Skipped;
                if (pending && next == targets.Count) next = i;
            }
        }

        void OnPress(int direction, float t)
        {
            // まだ判定していない中で、いちばん近い（早い）入力対象
            for (int i = next; i < targets.Count; i++)
            {
                if (states[i] != State.Pending) continue;
                float dt = t - targets[i].time;
                if (dt < -missWindow) return; // 近くに入力対象がない
                if (dt > goodWindow) continue;
                float ad = Mathf.Abs(dt);
                RhythmJudgement j;
                if (direction != targets[i].direction || ad > goodWindow) j = RhythmJudgement.Miss;
                else if (ad <= perfectWindow) j = RhythmJudgement.Perfect;
                else j = RhythmJudgement.Good;
                Judge(i, j);
                return;
            }
        }

        static int ReadInput()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return 0;
            if (kb.wKey.wasPressedThisFrame) return 1;
            if (kb.sKey.wasPressedThisFrame) return -1;
#else
            if (Input.GetKeyDown(KeyCode.W)) return 1;
            if (Input.GetKeyDown(KeyCode.S)) return -1;
#endif
            return 0;
        }

        void Judge(int index, RhythmJudgement judgement)
        {
            states[index] = State.Judged;
            var target = targets[index];
            Vector2 pos = markers[index].root.anchoredPosition;
            if (pitchBar.TryGetNotePosition(target.note, out var notePos, out float barH))
                pos = notePos + new Vector2(0f, barH * 0.5f + judgementFontSize * 0.6f);
            ShowPopup(judgement, pos);
            Judged?.Invoke(target, judgement);
        }

        void ShowPopup(RhythmJudgement judgement, Vector2 pos)
        {
            Color c = judgement == RhythmJudgement.Perfect ? perfectColor
                : judgement == RhythmJudgement.Good ? goodColor : missColor;
            var t = KaraokeUIUtil.CreateText("Judgement", popupLayer, Font, judgementFontSize, FontStyle.Bold, c,
                TextAnchor.MiddleCenter);
            t.text = judgement == RhythmJudgement.Perfect ? "PERFECT"
                : judgement == RhythmJudgement.Good ? "GOOD" : "MISS";
            var rt = t.rectTransform;
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(judgementFontSize * 6f, judgementFontSize * 1.4f);
            rt.anchoredPosition = pos;
            KaraokeUIUtil.AddOutline(t, outlineColor, 3f);
            popups.Add(new Popup { text = t, origin = pos });
        }

        void UpdateMarkers()
        {
            // 上下は音程バーの枠からはみ出してよい（いちばん下・上のノートのアイコンが切れないように）。
            // 左右だけ、枠の外に出たノートのアイコンを隠す。
            float width = ((RectTransform)transform).rect.width;
            float body = markerSize * RhythmIcons.ArrowBodyRatio;
            for (int i = 0; i < targets.Count; i++)
            {
                var m = markers[i];
                Vector2 pos = default;
                float barH = 0f;
                bool show = states[i] == State.Pending &&
                            pitchBar.TryGetNotePosition(targets[i].note, out pos, out barH) &&
                            pos.x >= 0f && pos.x <= width;
                if (m.root.gameObject.activeSelf != show) m.root.gameObject.SetActive(show);
                if (!show) continue;

                float dy = (barH * 0.5f + body * 0.5f + 4f) * targets[i].direction;
                m.root.anchoredPosition = pos + new Vector2(0f, dy);
            }
        }

        void UpdatePopups()
        {
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                var p = popups[i];
                p.age += Time.deltaTime;
                float k = Mathf.Clamp01(p.age / judgementDuration);
                if (k >= 1f)
                {
                    Destroy(p.text.gameObject);
                    popups.RemoveAt(i);
                    continue;
                }
                p.text.rectTransform.anchoredPosition = p.origin + new Vector2(0f, judgementRise * k);
                var c = p.text.color;
                c.a = 1f - k * k;
                p.text.color = c;
                float s = k < 0.1f ? Mathf.Lerp(1.3f, 1f, k / 0.1f) : 1f;
                p.text.rectTransform.localScale = new Vector3(s, s, 1f);
            }
        }

        /// <summary>音程バーと同じ位置・大きさにする（座標をそろえるため）。</summary>
        void FollowPitchBar()
        {
            var src = (RectTransform)pitchBar.transform;
            var dst = (RectTransform)transform;
            if (dst.parent != src.parent) return;
            dst.anchorMin = src.anchorMin;
            dst.anchorMax = src.anchorMax;
            dst.pivot = src.pivot;
            dst.anchoredPosition = src.anchoredPosition;
            dst.sizeDelta = src.sizeDelta;
        }
    }
}
