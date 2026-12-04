using System.Collections.Generic;
using Rhythm.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Rhythm.QA
{
    /// <summary>
    /// QA 신고 화면(uGUI, 코드 조립). 게임 HUD(정렬 100)보다 위(300)에 따로 캔버스를 둔다.
    /// - 떠 있는 「신고」 단추: 왼쪽 가장자리 가운데. 진입·일시정지·결과 화면에서 비어 있는 자리이고,
    ///   16:9 모드에서는 옆 여백에 들어간다. 플레이 중에는 숨긴다(QaReporter.ButtonVisible).
    /// - 창: 종류(7) → 재미일 때만 정도 3개 → 한 줄 입력 → 화면 사진 → 취소 / 보내기.
    /// </summary>
    public sealed class QaReportPanel : MonoBehaviour
    {
        const float RefHeight = 554f;
        const int SortOrder = 300;

        public struct Kind
        {
            public string Id, Label, Hint;
            public Kind(string id, string label, string hint) { Id = id; Label = label; Hint = hint; }
        }

        /// <summary>신고 종류. timing은 리듬 게임용으로 더한 종류(관리자 화면에는 id 그대로 보인다).</summary>
        public static readonly Kind[] Kinds =
        {
            new Kind("bug", "오류", "멈춤, 안 눌림, 화면이 이상해요"),
            new Kind("timing", "싱크·판정", "노트가 음악과 안 맞아요, 판정이 이상해요"),
            new Kind("stuck", "막힘", "무엇을 해야 할지 모르겠어요"),
            new Kind("art_sound", "그림·소리", "겹침, 잘림, 거슬리는 소리"),
            new Kind("fun", "재미", "이 곡·이 부분 어땠나요?"),
            new Kind("suggestion", "제안", "이렇게 되면 좋겠어요"),
            new Kind("other", "그 밖", "하고 싶은 말"),
        };
        static readonly (string id, string label)[] Ratings = { ("good", "재미있었다"), ("meh", "그저 그렇다"), ("bad", "지루했다") };

        QaReporter owner;
        RectTransform safe, window;
        Button floatButton, sendButton, cancelButton, shotToggle;
        readonly List<Button> kindButtons = new List<Button>();
        readonly List<Button> ratingButtons = new List<Button>();
        GameObject ratingRow, root;
        Text hint, status, shotLabel, sendLabel;
        InputField input;
        RawImage thumb;
        string kind = "bug", rating;
        bool withShot, hasShot;
        Rect lastSafe;

        public bool Visible => root != null && root.activeSelf;

        public void Build(QaReporter reporter)
        {
            owner = reporter;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortOrder;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1200, RefHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            gameObject.AddComponent<GraphicRaycaster>();

            safe = UiKit.Rect(transform, "SafeArea").Stretch();
            ApplySafeArea();

            // 떠 있는 단추
            floatButton = UiKit.Button(safe, "QaButton", "신고", UiKit.ButtonKind.Secondary, new Vector2(64, 44), () => owner.Open(), 14);
            ((RectTransform)floatButton.transform).Place(new Vector2(0, 0.5f), new Vector2(12, 0), new Vector2(64, 44));
            var fbImg = (Image)floatButton.targetGraphic;
            var c = fbImg.color; c.a = 0.85f; fbImg.color = c;

            BuildWindow();
            root.SetActive(false);
        }

        void BuildWindow()
        {
            var scrim = UiKit.Image(safe, "QaScrim", UiKit.Scrim);
            scrim.rectTransform.Stretch();
            scrim.raycastTarget = true;   // 뒤의 게임 화면 입력을 막는다
            root = scrim.gameObject;

            var box = UiKit.PanelBox(scrim.transform, "Window");
            window = box.rectTransform.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(620, 500));
            box.raycastTarget = true;

            UiKit.Label(window, "Title", "무엇을 알려 주실래요?", UiKit.Title, UiKit.Text, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(28, -24), new Vector2(560, 34));

            // 종류: 4 + 3
            const float kw = 132, kh = 44, gap = 8;
            for (int i = 0; i < Kinds.Length; i++)
            {
                int row = i / 4, col = i % 4;
                var k = Kinds[i];
                var b = UiKit.Button(window, "Kind_" + k.Id, k.Label, UiKit.ButtonKind.Secondary, new Vector2(kw, kh), () => SelectKind(k.Id), 15);
                ((RectTransform)b.transform).Place(new Vector2(0, 1), new Vector2(28 + col * (kw + gap), -72 - row * (kh + gap)), new Vector2(kw, kh));
                kindButtons.Add(b);
            }

            hint = UiKit.Label(window, "Hint", "", UiKit.Caption, UiKit.Muted);
            hint.rectTransform.Place(new Vector2(0, 1), new Vector2(30, -176), new Vector2(560, 18));

            // 재미: 정도(선택)
            ratingRow = UiKit.Rect(window, "Ratings").Place(new Vector2(0, 1), new Vector2(28, -200), new Vector2(560, 40)).gameObject;
            for (int i = 0; i < Ratings.Length; i++)
            {
                var (id, label) = Ratings[i];
                var b = UiKit.Button(ratingRow.transform, "Rating_" + id, label, UiKit.ButtonKind.Ghost, new Vector2(140, 40), () => SelectRating(id), 14);
                ((RectTransform)b.transform).Place(new Vector2(0, 1), new Vector2(i * 148, 0), new Vector2(140, 40));
                ratingButtons.Add(b);
            }

            input = BuildInput(window);
            ((RectTransform)input.transform).Place(new Vector2(0, 1), new Vector2(28, -248), new Vector2(564, 92));

            // 화면 사진
            var thumbBg = UiKit.Image(window, "ThumbBg", Color.black, rounded: false);
            thumbBg.rectTransform.Place(new Vector2(0, 1), new Vector2(28, -352), new Vector2(96, 44));
            thumb = UiKit.Rect(thumbBg.transform, "Thumb").Stretch().gameObject.AddComponent<RawImage>();
            thumb.raycastTarget = false;
            shotToggle = UiKit.Button(window, "ShotToggle", "", UiKit.ButtonKind.Ghost, new Vector2(240, 44), ToggleShot);
            ((RectTransform)shotToggle.transform).Place(new Vector2(0, 1), new Vector2(132, -352), new Vector2(240, 44));
            shotLabel = UiKit.Label(shotToggle.transform, "Label", "", UiKit.Body, UiKit.Text, TextAnchor.MiddleLeft);
            shotLabel.rectTransform.Stretch();

            UiKit.Label(window, "Disclose", "함께 가는 것: 화면 사진 · 최근 3분 기록 · 기기 정보 · 게임 버전. 이름이나 연락처는 보내지 않아요.",
                    UiKit.Caption, UiKit.Subtle)
                .rectTransform.Place(new Vector2(0, 0), new Vector2(28, 76), new Vector2(564, 18));

            status = UiKit.Label(window, "Status", "", UiKit.Caption, UiKit.Muted, TextAnchor.MiddleLeft);
            status.rectTransform.Place(new Vector2(0, 0), new Vector2(28, 20), new Vector2(300, 40));
            status.horizontalOverflow = HorizontalWrapMode.Wrap;

            cancelButton = UiKit.Button(window, "Cancel", "취소", UiKit.ButtonKind.Secondary, new Vector2(100, 48), () => owner.Close());
            ((RectTransform)cancelButton.transform).Place(new Vector2(1, 0), new Vector2(-160, 16), new Vector2(100, 48));
            sendButton = UiKit.Button(window, "Send", "보내기", UiKit.ButtonKind.Primary, new Vector2(124, 48), Send);
            ((RectTransform)sendButton.transform).Place(new Vector2(1, 0), new Vector2(-28, 16), new Vector2(124, 48));
            sendLabel = sendButton.GetComponentInChildren<Text>();
        }

        static InputField BuildInput(Transform parent)
        {
            var bg = UiKit.Image(parent, "Message", UiKit.Raised, rounded: true);
            bg.raycastTarget = true;
            UiKit.Outline(bg, UiKit.Line);
            var text = UiKit.Label(bg.transform, "Text", "", UiKit.Body + 1, UiKit.Text);
            text.rectTransform.Stretch();
            text.rectTransform.offsetMin = new Vector2(12, 8);
            text.rectTransform.offsetMax = new Vector2(-12, -8);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.supportRichText = false;
            var ph = UiKit.Label(bg.transform, "Placeholder", "무슨 일이 있었나요? 한 줄이면 충분해요.", UiKit.Body + 1, UiKit.Subtle);
            ph.rectTransform.Stretch();
            ph.rectTransform.offsetMin = new Vector2(12, 8);
            ph.rectTransform.offsetMax = new Vector2(-12, -8);
            var field = bg.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.placeholder = ph;
            field.lineType = InputField.LineType.MultiLineNewline;
            field.characterLimit = 500;
            field.caretColor = UiKit.Accent;
            field.selectionColor = new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, 0.35f);
            return field;
        }

        void Update()
        {
            if (Screen.safeArea != lastSafe) ApplySafeArea();
        }

        void ApplySafeArea()
        {
            lastSafe = Screen.safeArea;
            if (Screen.width <= 0 || Screen.height <= 0) return;
            safe.anchorMin = new Vector2(lastSafe.xMin / Screen.width, lastSafe.yMin / Screen.height);
            safe.anchorMax = new Vector2(lastSafe.xMax / Screen.width, lastSafe.yMax / Screen.height);
            safe.offsetMin = safe.offsetMax = Vector2.zero;
        }

        public void SetButtonVisible(bool v)
        {
            if (floatButton != null) floatButton.gameObject.SetActive(v && !Visible);
        }

        public void Show(string presetKind, Texture2D shot, bool shotUsable)
        {
            root.SetActive(true);
            floatButton.gameObject.SetActive(false);
            input.text = "";
            rating = null;
            hasShot = shot != null && shotUsable;
            withShot = hasShot;
            thumb.texture = shot;
            thumb.transform.parent.gameObject.SetActive(hasShot);
            shotToggle.gameObject.SetActive(hasShot);
            SelectKind(presetKind ?? "bug");
            ShowStatus("", error: false);
            SetSending(false);
            UpdateShotLabel();
            // 데스크톱은 바로 입력, 터치는 입력칸을 눌렀을 때 키보드(창이 뜨자마자 가리지 않게)
            if (!TouchScreenKeyboard.isSupported) input.ActivateInputField();
        }

        public void Hide()
        {
            input.DeactivateInputField();
            root.SetActive(false);
            thumb.texture = null;
        }

        void SelectKind(string id)
        {
            kind = id;
            for (int i = 0; i < Kinds.Length; i++)
            {
                bool on = Kinds[i].Id == id;
                UiKit.SetKind(kindButtons[i], on ? UiKit.ButtonKind.Primary : UiKit.ButtonKind.Secondary);
                if (on) hint.text = Kinds[i].Hint;
            }
            bool rated = id == "fun";
            ratingRow.SetActive(rated);
            if (!rated) rating = null;
            UpdateRatings();
            // 정도 줄이 없을 때는 입력칸을 위로
            ((RectTransform)input.transform).anchoredPosition = new Vector2(28, rated ? -248 : -204);
            ((RectTransform)input.transform).sizeDelta = new Vector2(564, rated ? 92 : 136);
        }

        void SelectRating(string id)
        {
            rating = rating == id ? null : id;
            UpdateRatings();
        }

        void UpdateRatings()
        {
            for (int i = 0; i < Ratings.Length; i++)
                UiKit.SetKind(ratingButtons[i], Ratings[i].id == rating ? UiKit.ButtonKind.Primary : UiKit.ButtonKind.Secondary);
        }

        void ToggleShot()
        {
            withShot = !withShot;
            UpdateShotLabel();
        }

        void UpdateShotLabel()
        {
            shotLabel.text = "화면 사진 같이 보내기 · " + (withShot ? "켬" : "끔");
            thumb.color = withShot ? Color.white : new Color(1, 1, 1, 0.25f);
        }

        void Send()
        {
            if (string.IsNullOrWhiteSpace(input.text) && rating == null)
            {
                ShowStatus("한 줄만 적어 주세요.", error: true);
                return;
            }
            owner.Submit(kind, rating, input.text, withShot && hasShot);
        }

        public void SetSending(bool on)
        {
            sendButton.interactable = !on;
            cancelButton.interactable = !on;
            sendLabel.text = on ? "보내는 중…" : "보내기";
        }

        public void ShowStatus(string text, bool error)
        {
            status.text = text;
            status.color = error ? UiKit.LateText : UiKit.Accent;
        }
    }
}
