using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Karaoke
{
    /// <summary>
    /// 難易度選択の前に、歌う曲を選ばせる画面。
    /// マウスのクリック（ホイールでスクロール）、または ↑↓ で選んで Enter / Space で決定する。
    /// UI は実行時に自分の子として作る（この RectTransform はキャンバス全体に広げておく）。
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class SongSelectView : MonoBehaviour
    {
        [Header("文字")]
        [Tooltip("未指定なら OS の日本語フォントを使う")]
        public Font font;
        public string heading = "曲を選択";
        public int headingFontSize = 72;
        public int titleFontSize = 64;
        public int artistFontSize = 36;

        [Header("リスト")]
        public Vector2 itemSize = new Vector2(1200f, 170f);
        public float itemSpacing = 28f;
        [Tooltip("一度に見える曲の数。これより多いとスクロールする")]
        public int visibleCount = 4;
        public float selectedScale = 1.05f;
        public Color itemColor = new Color(0.98f, 0.62f, 0.18f, 1f);
        [Range(0f, 1f)] public float unselectedBrightness = 0.35f;
        public float scrollSpeed = 14f;

        [Header("背景")]
        public Color backdropColor = new Color(0f, 0f, 0f, 0.85f);
        public float fadeOut = 0.25f;

        /// <summary>選択中なら true。</summary>
        public bool IsOpen { get; private set; }

        /// <summary>決定した最後のフレーム（同じキー入力が他の操作に流れないようにするため）。</summary>
        public int ClosedFrame { get; private set; } = -1;

        CanvasGroup group;
        RectTransform viewport;
        RectTransform content;
        readonly List<Image> items = new List<Image>();
        readonly List<Text> titleTexts = new List<Text>();
        readonly List<Text> artistTexts = new List<Text>();
        IReadOnlyList<KaraokeSongData> songs = Array.Empty<KaraokeSongData>();
        int selected;
        float fadeTimer;
        Action<KaraokeSongData> onDecided;
        int openedFrame = -1;

        Font Font => font != null ? font : KaraokeUIUtil.DefaultFont;
        float Step => itemSize.y + itemSpacing;

        /// <summary>選択画面を出す。決定すると <paramref name="decided"/> が呼ばれる。</summary>
        public void Open(IReadOnlyList<KaraokeSongData> list, KaraokeSongData initial, Action<KaraokeSongData> decided)
        {
            Build();
            DifficultySelectView.EnsureEventSystem();
            songs = list ?? Array.Empty<KaraokeSongData>();
            onDecided = decided;
            openedFrame = Time.frameCount;
            RebuildItems();
            selected = 0;
            for (int i = 0; i < songs.Count; i++) if (songs[i] == initial) selected = i;
            fadeTimer = 0f;
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            IsOpen = true;
            content.anchoredPosition = new Vector2(0f, TargetScroll());
            Refresh();
        }

        void Decide(int index)
        {
            if (!IsOpen || index < 0 || index >= songs.Count) return;
            selected = index;
            Refresh();
            IsOpen = false;
            ClosedFrame = Time.frameCount;
            group.interactable = false;
            group.blocksRaycasts = false;
            fadeTimer = fadeOut;
            if (fadeTimer <= 0f) group.alpha = 0f;
            onDecided?.Invoke(songs[index]);
        }

        void Select(int index)
        {
            if (!IsOpen || songs.Count == 0) return;
            index = Mathf.Clamp(index, 0, songs.Count - 1);
            if (index == selected) return;
            selected = index;
            Refresh();
        }

        void Update()
        {
            if (IsOpen)
            {
                HandleInput();
                var p = content.anchoredPosition;
                p.y = Mathf.Lerp(p.y, TargetScroll(), 1f - Mathf.Exp(-scrollSpeed * Time.unscaledDeltaTime));
                content.anchoredPosition = p;
                return;
            }
            if (fadeTimer > 0f)
            {
                fadeTimer -= Time.unscaledDeltaTime;
                group.alpha = Mathf.Clamp01(fadeTimer / fadeOut);
                if (fadeTimer <= 0f) gameObject.SetActive(false);
            }
        }

        /// <summary>選択中の曲が見える位置までリストをずらす量。</summary>
        float TargetScroll()
        {
            int visible = Mathf.Max(1, visibleCount);
            if (songs.Count <= visible) return 0f;
            float y = (selected - (visible - 1) * 0.5f) * Step;
            return Mathf.Clamp(y, 0f, (songs.Count - visible) * Step);
        }

        void HandleInput()
        {
            // 難易度選択から戻ってきたキーと同じフレームの入力は拾わない
            if (Time.frameCount == openedFrame) return;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.upArrowKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame) Select(selected - 1);
                if (kb.downArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame) Select(selected + 1);
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                    Decide(selected);
            }
            var mouse = Mouse.current;
            float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
#else
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.LeftArrow)) Select(selected - 1);
            if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.RightArrow)) Select(selected + 1);
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                Decide(selected);
            float wheel = Input.mouseScrollDelta.y;
#endif
            if (wheel > 0.01f) Select(selected - 1);
            else if (wheel < -0.01f) Select(selected + 1);
        }

        void Refresh()
        {
            for (int i = 0; i < items.Count; i++)
            {
                bool on = i == selected;
                items[i].color = on ? itemColor : Color.Lerp(Color.black, itemColor, unselectedBrightness);
                items[i].rectTransform.localScale = Vector3.one * (on ? selectedScale : 1f);
                titleTexts[i].color = on ? Color.white : new Color(1f, 1f, 1f, 0.6f);
                artistTexts[i].color = on ? new Color(1f, 1f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.45f);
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
            Place(headingText.rectTransform, new Vector2(0.5f, 0.84f), new Vector2(1600f, headingFontSize * 1.4f));
            headingText.text = heading;

            // 見える範囲だけ表示する窓。選択中の拡大ぶんだけ横に余裕を持たせる
            int visible = Mathf.Max(1, visibleCount);
            viewport = KaraokeUIUtil.CreateRect("Viewport", transform);
            Place(viewport, new Vector2(0.5f, 0.46f), new Vector2(itemSize.x * selectedScale + 40f, visible * Step - itemSpacing + itemSize.y * (selectedScale - 1f) + 20f));
            viewport.gameObject.AddComponent<RectMask2D>();

            content = KaraokeUIUtil.CreateRect("Content", viewport);
            content.anchorMin = content.anchorMax = new Vector2(0.5f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(itemSize.x, 0f);

            var hint = KaraokeUIUtil.CreateText("Hint", transform, Font, 32, FontStyle.Normal,
                new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleCenter);
            Place(hint.rectTransform, new Vector2(0.5f, 0.08f), new Vector2(1600f, 50f));
            hint.text = "クリック　または　↑ ↓ で選んで Enter";
        }

        void RebuildItems()
        {
            foreach (var img in items) Destroy(img.gameObject);
            items.Clear();
            titleTexts.Clear();
            artistTexts.Clear();

            int visible = Mathf.Max(1, visibleCount);
            // 曲が少ないときはリストを窓の縦中央に寄せる
            float pad = songs.Count < visible ? (visible - songs.Count) * Step * 0.5f : 0f;
            float top = 10f + itemSize.y * (selectedScale - 1f) * 0.5f + pad;

            for (int i = 0; i < songs.Count; i++)
            {
                int index = i;
                var song = songs[i];
                var img = KaraokeUIUtil.CreateImage("Song_" + i, content, Color.white, KaraokeUIUtil.RoundedSprite, 40f);
                img.raycastTarget = true;
                var rt = img.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = itemSize;
                rt.anchoredPosition = new Vector2(0f, -(top + itemSize.y * 0.5f + i * Step));

                var button = img.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => Decide(index));

                var trigger = img.gameObject.AddComponent<EventTrigger>();
                var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
                enter.callback.AddListener(_ => Select(index));
                trigger.triggers.Add(enter);

                bool hasArtist = song != null && !string.IsNullOrEmpty(song.artist);
                var title = KaraokeUIUtil.CreateText("Title", rt, Font, titleFontSize, FontStyle.Bold, Color.white,
                    TextAnchor.MiddleCenter);
                KaraokeUIUtil.Stretch(title.rectTransform);
                if (hasArtist) title.rectTransform.offsetMin = new Vector2(0f, itemSize.y * 0.32f);
                title.text = song != null && !string.IsNullOrEmpty(song.title) ? song.title : (song != null ? song.name : "");
                KaraokeUIUtil.AddOutline(title, new Color(0f, 0f, 0f, 0.5f), 3f);

                var artist = KaraokeUIUtil.CreateText("Artist", rt, Font, artistFontSize, FontStyle.Normal, Color.white,
                    TextAnchor.MiddleCenter);
                KaraokeUIUtil.Stretch(artist.rectTransform);
                artist.rectTransform.offsetMax = new Vector2(0f, -itemSize.y * 0.66f);
                artist.text = hasArtist ? song.artist : "";

                items.Add(img);
                titleTexts.Add(title);
                artistTexts.Add(artist);
            }
            content.sizeDelta = new Vector2(itemSize.x, top * 2f + songs.Count * Step);
        }

        static void Place(RectTransform rt, Vector2 anchor, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
        }
    }
}
