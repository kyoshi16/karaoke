using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

namespace Karaoke
{
    public enum KaraokeDifficulty
    {
        Normal,
        Hard,
    }

    /// <summary>
    /// 楽曲の再生前に難易度（普通 / 難しい）を選ばせる画面。
    /// マウスのクリック、または ←→↑↓ で選んで Enter / Space で決定する。
    /// UI は実行時に自分の子として作る（この RectTransform はキャンバス全体に広げておく）。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class DifficultySelectView : MonoBehaviour
    {
        [Header("文字")]
        [Tooltip("未指定なら OS の日本語フォントを使う")]
        public Font font;
        public string heading = "難易度を選択";
        public int headingFontSize = 72;
        public int songFontSize = 44;
        public int buttonFontSize = 96;

        [Header("ボタン")]
        public Vector2 buttonSize = new Vector2(560f, 260f);
        public float buttonSpacing = 120f;
        public float selectedScale = 1.08f;
        public Color normalColor = new Color(0.18f, 0.62f, 0.95f, 1f);
        public Color hardColor = new Color(0.93f, 0.28f, 0.33f, 1f);
        [Range(0f, 1f)] public float unselectedBrightness = 0.45f;

        [Header("背景")]
        public Color backdropColor = new Color(0f, 0f, 0f, 0.85f);
        public float fadeOut = 0.25f;

        /// <summary>選択中なら true。</summary>
        public bool IsOpen { get; private set; }

        /// <summary>決定した最後のフレーム（同じキー入力が再生操作に流れないようにするため）。</summary>
        public int ClosedFrame { get; private set; } = -1;

        static readonly KaraokeDifficulty[] Choices = { KaraokeDifficulty.Normal, KaraokeDifficulty.Hard };
        static readonly string[] Labels = { "普通", "難しい" };

        CanvasGroup group;
        Text songText;
        Image[] buttons;
        Text[] buttonTexts;
        int selected;
        float fadeTimer;
        Action<KaraokeDifficulty> onDecided;
        Action onBack;
        Text hint;
        int openedFrame = -1;

        Font Font => font != null ? font : KaraokeUIUtil.DefaultFont;

        /// <summary>
        /// 選択画面を出す。決定すると <paramref name="decided"/> が呼ばれる。
        /// <paramref name="back"/> を渡すと Esc / Backspace で閉じてそれを呼ぶ（曲選択に戻る用）。
        /// </summary>
        public void Open(KaraokeSongData song, KaraokeDifficulty initial, Action<KaraokeDifficulty> decided, Action back = null)
        {
            Build();
            EnsureEventSystem();
            onDecided = decided;
            onBack = back;
            openedFrame = Time.frameCount;
            hint.text = back != null
                ? "クリック　または　← → で選んで Enter　　　Esc：曲選択に戻る"
                : "クリック　または　← → で選んで Enter";
            string title = song != null ? song.title : "";
            if (song != null && !string.IsNullOrEmpty(song.artist)) title += " / " + song.artist;
            songText.text = title;
            selected = Mathf.Max(0, Array.IndexOf(Choices, initial));
            fadeTimer = 0f;
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            IsOpen = true;
            Refresh();
        }

        void Decide(int index)
        {
            if (!IsOpen) return;
            selected = index;
            Refresh();
            Close();
            onDecided?.Invoke(Choices[index]);
        }

        void Back()
        {
            if (!IsOpen || onBack == null) return;
            Close();
            onBack();
        }

        void Close()
        {
            IsOpen = false;
            ClosedFrame = Time.frameCount;
            group.interactable = false;
            group.blocksRaycasts = false;
            fadeTimer = fadeOut;
            if (fadeTimer <= 0f) group.alpha = 0f;
        }

        void Select(int index)
        {
            if (!IsOpen || index == selected) return;
            selected = index;
            Refresh();
        }

        void Update()
        {
            if (IsOpen)
            {
                HandleKeyboard();
                return;
            }
            if (fadeTimer > 0f)
            {
                fadeTimer -= Time.unscaledDeltaTime;
                group.alpha = Mathf.Clamp01(fadeTimer / fadeOut);
                if (fadeTimer <= 0f) gameObject.SetActive(false);
            }
        }

        void HandleKeyboard()
        {
            // 曲選択で決定したキーと同じフレームの入力は拾わない
            if (Time.frameCount == openedFrame) return;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.leftArrowKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame) Select(0);
            if (kb.rightArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame) Select(1);
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                Decide(selected);
            if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) Back();
#else
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.UpArrow)) Select(0);
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.DownArrow)) Select(1);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                Decide(selected);
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace)) Back();
#endif
        }

        void Refresh()
        {
            if (buttons == null) return;
            for (int i = 0; i < buttons.Length; i++)
            {
                bool on = i == selected;
                var c = i == 0 ? normalColor : hardColor;
                buttons[i].color = on ? c : Color.Lerp(Color.black, c, unselectedBrightness);
                buttons[i].rectTransform.localScale = Vector3.one * (on ? selectedScale : 1f);
                buttonTexts[i].color = on ? Color.white : new Color(1f, 1f, 1f, 0.6f);
            }
        }

        void Build()
        {
            if (group != null) return;
            group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();

            // 後ろの画面を暗くし、クリックが下に抜けないようにする
            var backdrop = KaraokeUIUtil.CreateImage("Backdrop", transform, backdropColor);
            backdrop.raycastTarget = true;
            KaraokeUIUtil.Stretch(backdrop.rectTransform);

            var headingText = KaraokeUIUtil.CreateText("Heading", transform, Font, headingFontSize, FontStyle.Bold,
                Color.white, TextAnchor.MiddleCenter);
            Place(headingText.rectTransform, new Vector2(0.5f, 0.74f), new Vector2(1600f, headingFontSize * 1.4f));

            songText = KaraokeUIUtil.CreateText("Song", transform, Font, songFontSize, FontStyle.Normal,
                new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleCenter);
            Place(songText.rectTransform, new Vector2(0.5f, 0.64f), new Vector2(1600f, songFontSize * 1.4f));
            headingText.text = heading;

            buttons = new Image[Choices.Length];
            buttonTexts = new Text[Choices.Length];
            float total = buttonSize.x * Choices.Length + buttonSpacing * (Choices.Length - 1);
            for (int i = 0; i < Choices.Length; i++)
            {
                int index = i;
                var img = KaraokeUIUtil.CreateImage("Button_" + Choices[i], transform, Color.white,
                    KaraokeUIUtil.RoundedSprite, 48f);
                img.raycastTarget = true;
                var rt = img.rectTransform;
                Place(rt, new Vector2(0.5f, 0.38f), buttonSize);
                rt.anchoredPosition = new Vector2(-total * 0.5f + buttonSize.x * 0.5f + i * (buttonSize.x + buttonSpacing), 0f);

                var button = img.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => Decide(index));

                var trigger = img.gameObject.AddComponent<EventTrigger>();
                var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
                enter.callback.AddListener(_ => Select(index));
                trigger.triggers.Add(enter);

                var label = KaraokeUIUtil.CreateText("Label", rt, Font, buttonFontSize, FontStyle.Bold, Color.white,
                    TextAnchor.MiddleCenter);
                KaraokeUIUtil.Stretch(label.rectTransform);
                label.text = Labels[i];
                KaraokeUIUtil.AddOutline(label, new Color(0f, 0f, 0f, 0.5f), 3f);

                buttons[i] = img;
                buttonTexts[i] = label;
            }

            hint = KaraokeUIUtil.CreateText("Hint", transform, Font, 32, FontStyle.Normal,
                new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleCenter);
            Place(hint.rectTransform, new Vector2(0.5f, 0.16f), new Vector2(1600f, 50f));
        }

        static void Place(RectTransform rt, Vector2 anchor, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
        }

        /// <summary>ボタンのクリックに必要な EventSystem がシーンに無ければ作る。</summary>
        internal static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }
    }
}
