using System;
using Rhythm.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>
    /// 진입 화면: 대표곡 카드 하나에서 모드(기본/서클)를 고르고 난이도 버튼으로 바로 시작한다.
    ///
    /// 동선(기본 선택 기준): 화면이 열리면 마지막 모드·난이도가 선택돼 있다 → 난이도 버튼 1번 = 시작.
    /// 모드를 바꾸면 2번. 무작위 곡과 설정은 보조 동작(Ghost/Secondary).
    /// 카드 왼쪽 정사각형은 곡 커버(SongArt). 커버 파일이 없으면 색 그라데이션과 곡 이름으로 대신한다.
    /// 위계: 곡(커버·제목) → 모드 → 난이도=시작 → 대전 상대(보라, 선택 난이도의 상대 점수 강조) → 보조 동작.
    /// </summary>
    public sealed class EntryScreen : MonoBehaviour
    {
        public struct Info
        {
            public string Title, Meta;
            public PlayStyle Style;
            public string Difficulty;          // 마지막으로 고른 난이도(주 동작으로 강조)
            public string BestEasy, BestHard;  // 선택한 모드의 최고 기록 글자("—" = 없음)
            public string SettingsSummary;
            public string GhostName;            // null이면 상대 줄 숨김
            public string GhostEasy, GhostHard; // 선택한 모드에서 고스트의 최종 점수
            public Sprite Cover;                 // 곡 커버(없으면 그라데이션 + 곡 이름)
            public string CharacterSummary;      // "NOVA · 코발트"(내 캐릭터 버튼)
            public Color CharacterColor;         // 버튼 점 색(상의)
            public Color CharacterColorBottom;   // 버튼 둘째 점 색(하의)
        }

        /// <summary>키보드 안내를 보일지: 모바일에서는 숨긴다. 검수용으로 강제할 수 있다(null = 실제 플랫폼).</summary>
        public static bool? MobileOverride;
        static bool IsMobile => MobileOverride ?? Application.isMobilePlatform;

        public const string Easy = "쉬움", Hard = "어려움";

        public event Action<PlayStyle> StyleSelected;
        public event Action<string> DifficultyChosen;
        public event Action RandomRequested, SettingsRequested, CharacterRequested;

        GameObject root;
        Text title, meta, bestEasy, bestHard, settingsLabel, artTitle, keysHint;
        Image artImage, artGlow, coverImage;
        /// <summary>커버 그림이 적용됐는지(검수용).</summary>
        public bool CoverShown => coverImage != null && coverImage.gameObject.activeSelf && coverImage.sprite != null && coverImage.sprite == shownCover;
        /// <summary>커버 대신 그리는 곡 이름이 보이는지(검수용: 커버가 있으면 아트 위 글자 없음).</summary>
        public bool ArtTextVisible => artTitle != null && artTitle.gameObject.activeSelf;
        Sprite shownCover;
        public bool KeysHintVisible => keysHint != null && keysHint.gameObject.activeSelf;
        public RectTransform ArtRect => artImage.rectTransform;
        Button lane, circle;
        GameObject ghostStrip;
        Text ghostName, ghostTarget, ghostInitial;
        public RectTransform GhostStrip => ghostStrip != null ? (RectTransform)ghostStrip.transform : null;
        public string GhostTargetText => ghostTarget.text;
        public Button EasyButton { get; private set; }
        public Button HardButton { get; private set; }
        public Button LaneButton => lane;
        public Button CircleButton => circle;
        public Button RandomButton { get; private set; }
        public Button SettingsButton { get; private set; }
        public Button CharacterButton { get; private set; }
        Text characterLabel;
        Image characterDot, characterDotBottom;
        public string CharacterLabelText => characterLabel.text;
        public RectTransform Content { get; private set; }

        public bool IsOpen => root != null && root.activeSelf;

        public void Build(Transform canvas)
        {
            var bg = UiKit.Image(canvas, "EntryOverlay", UiKit.Scrim);
            bg.raycastTarget = true;
            bg.rectTransform.Stretch();
            root = bg.gameObject;
            Content = UiKit.Rect(root.transform, "Content").Stretch();

            // 상단: 게임 이름(왼쪽), 설정(오른쪽)
            UiKit.Label(Content, "Brand", "LOV3", UiKit.Heading, UiKit.Text, TextAnchor.MiddleLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(28, -22), new Vector2(120, 36));
            SettingsButton = UiKit.Button(Content, "Settings", null, UiKit.ButtonKind.Secondary, new Vector2(300, 44), () => SettingsRequested?.Invoke());
            ((RectTransform)SettingsButton.transform).Place(new Vector2(1, 1), new Vector2(-24, -18), new Vector2(300, 44));
            settingsLabel = UiKit.Label(SettingsButton.transform, "Label", "", UiKit.Body, UiKit.Text, TextAnchor.MiddleCenter, bold: true);
            settingsLabel.rectTransform.Stretch();
            // 내 캐릭터(설정 왼쪽): 의상 색 점 + "내 캐릭터 · NOVA · 코발트"
            CharacterButton = UiKit.Button(Content, "Character", null, UiKit.ButtonKind.Secondary, new Vector2(250, 44), () => CharacterRequested?.Invoke());
            ((RectTransform)CharacterButton.transform).Place(new Vector2(1, 1), new Vector2(-336, -18), new Vector2(250, 44));
            characterDot = UiKit.Image(CharacterButton.transform, "Dot", Color.white);
            characterDot.sprite = SpriteFactory.Circle;
            characterDot.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(12, 5), new Vector2(12, 12)).pivot = new Vector2(0, 0.5f);
            characterDotBottom = UiKit.Image(CharacterButton.transform, "DotBottom", Color.white); // 상의(위)·하의(아래) 두 점
            characterDotBottom.sprite = SpriteFactory.Circle;
            characterDotBottom.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(20, -5), new Vector2(12, 12)).pivot = new Vector2(0, 0.5f);
            characterLabel = UiKit.Label(CharacterButton.transform, "Label", "", UiKit.Body, UiKit.Text, TextAnchor.MiddleLeft, bold: true);
            characterLabel.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(40, 0), new Vector2(200, 24)).pivot = new Vector2(0, 0.5f);

            // 곡 카드
            var card = UiKit.PanelBox(Content, "SongCard").rectTransform
                .Place(new Vector2(0.5f, 0.5f), new Vector2(0, 22), new Vector2(760, 312));
            card.pivot = new Vector2(0.5f, 0.5f);

            // 곡 아트 자리(정사각형)
            artImage = UiKit.Image(card, "Art", UiKit.Raised, rounded: true);
            var art = artImage.rectTransform.Place(new Vector2(0, 1), new Vector2(24, -24), new Vector2(264, 264));
            artGlow = UiKit.Image(art, "Glow", new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, 0.35f));
            artGlow.sprite = SpriteFactory.FadeUp;
            artGlow.rectTransform.Stretch();
            artTitle = UiKit.Label(art, "ArtTitle", "", 54, new Color(1, 1, 1, 0.92f), TextAnchor.MiddleCenter, bold: true);
            artTitle.rectTransform.Stretch();
            // 커버: 둥근 아트 칸으로 잘라 보인다(카드 모서리와 같은 둥글기)
            artImage.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            coverImage = UiKit.Image(art, "Cover", Color.white);
            coverImage.rectTransform.Stretch();
            coverImage.preserveAspect = false;
            coverImage.gameObject.SetActive(false);

            // 오른쪽 정보 열
            const float X = 316;
            UiKit.Label(card, "Kicker", "대표곡", UiKit.Caption, UiKit.Accent, TextAnchor.UpperLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(X, -28), new Vector2(200, 16));
            title = UiKit.Label(card, "Title", "", 34, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            title.rectTransform.Place(new Vector2(0, 1), new Vector2(X, -46), new Vector2(420, 42));
            meta = UiKit.Label(card, "Meta", "", UiKit.Body, UiKit.Muted, TextAnchor.UpperLeft);
            meta.rectTransform.Place(new Vector2(0, 1), new Vector2(X, -92), new Vector2(420, 20));

            // 모드: 두 칸짜리 선택 버튼
            UiKit.Label(card, "ModeCaption", "모드", UiKit.Caption, UiKit.Muted, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(X, -124), new Vector2(200, 16));
            lane = Segment(card, "Lane", "기본  · 1", new Vector2(X, -144), () => StyleSelected?.Invoke(PlayStyle.Lane));
            circle = Segment(card, "Circle", "서클  · 2", new Vector2(X + 212, -144), () => StyleSelected?.Invoke(PlayStyle.Circle));

            // 난이도 = 시작 버튼. 각 버튼 아래에 그 난이도의 최고 기록.
            EasyButton = UiKit.Button(card, "Easy", "쉬움  ▶", UiKit.ButtonKind.Secondary, new Vector2(204, UiKit.PrimaryH), () => DifficultyChosen?.Invoke(Easy), 18);
            ((RectTransform)EasyButton.transform).Place(new Vector2(0, 0), new Vector2(X, 50), new Vector2(204, UiKit.PrimaryH));
            HardButton = UiKit.Button(card, "Hard", "어려움  ▶", UiKit.ButtonKind.Primary, new Vector2(204, UiKit.PrimaryH), () => DifficultyChosen?.Invoke(Hard), 18);
            ((RectTransform)HardButton.transform).Place(new Vector2(0, 0), new Vector2(X + 212, 50), new Vector2(204, UiKit.PrimaryH));
            bestEasy = UiKit.Label(card, "BestEasy", "", UiKit.Caption, UiKit.Muted, TextAnchor.UpperCenter);
            bestEasy.rectTransform.Place(new Vector2(0, 0), new Vector2(X, 24), new Vector2(204, 18));
            bestHard = UiKit.Label(card, "BestHard", "", UiKit.Caption, UiKit.Muted, TextAnchor.UpperCenter);
            bestHard.rectTransform.Place(new Vector2(0, 0), new Vector2(X + 212, 24), new Vector2(204, 18));

            // 상대(고스트) 줄: 카드 아래. 아바타 자리 + 이름 + "고스트(미리 만든 연습 상대)" 표시 + 난이도별 목표 점수
            var strip = UiKit.PanelBox(Content, "GhostStrip", UiKit.Surface).rectTransform
                .Place(new Vector2(0.5f, 0.5f), new Vector2(0, -168), new Vector2(760, 52));
            strip.pivot = new Vector2(0.5f, 0.5f);
            ghostStrip = strip.gameObject;
            var avatar = UiKit.Image(strip, "AvatarSlot", UiKit.Raised, rounded: true).rectTransform
                .Place(new Vector2(0, 0.5f), new Vector2(12, 0), new Vector2(36, 36));
            avatar.pivot = new Vector2(0, 0.5f);
            // 고스트 정체성 = 보라(무대 오른쪽 조명과 같은 색). 주황은 늦음·뒤짐 의미로만 남긴다.
            UiKit.Outline(avatar.GetComponent<Image>(), UiKit.Ghost);
            ghostInitial = UiKit.Label(avatar, "Initial", "G", UiKit.Heading, UiKit.Ghost, TextAnchor.MiddleCenter, bold: true);
            ghostInitial.rectTransform.Stretch();
            UiKit.Label(strip, "Vs", "대전 상대", UiKit.Caption, UiKit.Ghost, TextAnchor.MiddleLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 0.5f), new Vector2(58, 0), new Vector2(64, 20)).pivot = new Vector2(0, 0.5f);
            ghostName = UiKit.Label(strip, "Name", "", UiKit.Heading, UiKit.Text, TextAnchor.MiddleLeft, bold: true);
            ghostName.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(124, 0), new Vector2(300, 24)).pivot = new Vector2(0, 0.5f);
            ghostTarget = UiKit.Label(strip, "Target", "", UiKit.Body, UiKit.Muted, TextAnchor.MiddleRight);
            ghostTarget.rectTransform.Place(new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(380, 24)).pivot = new Vector2(1, 0.5f);

            // 아래: 보조 동작과 키 안내
            RandomButton = UiKit.Button(Content, "Random", "무작위 곡으로 시작  (N)", UiKit.ButtonKind.Ghost, new Vector2(260, UiKit.GhostH), () => RandomRequested?.Invoke());
            ((RectTransform)RandomButton.transform).Place(new Vector2(0.5f, 0), new Vector2(0, 26), new Vector2(260, UiKit.GhostH));
            keysHint = UiKit.Label(Content, "Keys", "키보드  1·2 모드 · E 쉬움 · H 어려움 · C 캐릭터 · S 설정", UiKit.Caption, UiKit.Subtle, TextAnchor.LowerRight);
            keysHint.rectTransform.Place(new Vector2(1, 0), new Vector2(-28, 20), new Vector2(420, 18));

            root.SetActive(false);
        }

        static Button Segment(RectTransform parent, string name, string text, Vector2 pos, Action onClick)
        {
            var b = UiKit.Button(parent, "Mode_" + name, text, UiKit.ButtonKind.Secondary, new Vector2(204, 44), onClick, 15);
            ((RectTransform)b.transform).Place(new Vector2(0, 1), pos, new Vector2(204, 44));
            return b;
        }

        public void Show(Info info)
        {
            title.text = info.Title;
            artTitle.text = info.Title;
            // 커버가 있으면 그림만(글자 없음), 없으면 그라데이션 + 곡 이름
            shownCover = info.Cover;
            coverImage.sprite = info.Cover;
            coverImage.gameObject.SetActive(info.Cover != null);
            artGlow.gameObject.SetActive(info.Cover == null);
            artTitle.gameObject.SetActive(info.Cover == null);
            keysHint.gameObject.SetActive(!IsMobile);
            meta.text = info.Meta;
            bestEasy.text = $"최고 {info.BestEasy}";
            bestHard.text = $"최고 {info.BestHard}";
            settingsLabel.text = info.SettingsSummary;
            characterLabel.text = $"내 캐릭터  <color=#a49dbd>{info.CharacterSummary}</color>";
            characterDot.color = info.CharacterColor.a > 0 ? info.CharacterColor : UiKit.Accent;
            characterDotBottom.color = info.CharacterColorBottom.a > 0 ? info.CharacterColorBottom : characterDot.color;
            ghostStrip.SetActive(!string.IsNullOrEmpty(info.GhostName));
            if (!string.IsNullOrEmpty(info.GhostName))
            {
                ghostName.text = $"{info.GhostName}  <size=12><color=#a49dbd>고스트 · 미리 만든 연습 상대</color></size>";
                ghostInitial.text = info.GhostName.Substring(0, 1);
                // 선택한 난이도의 상대 점수를 앞에 굵게(지금 누르면 붙는 상대), 다른 난이도는 흐리게
                bool hardSel = info.Difficulty != Easy;
                string sel = hardSel ? $"어려움 {info.GhostHard ?? "—"}" : $"쉬움 {info.GhostEasy ?? "—"}";
                string other = hardSel ? $"쉬움 {info.GhostEasy ?? "—"}" : $"어려움 {info.GhostHard ?? "—"}";
                ghostTarget.text = $"목표  <b><color=#ece9f4>{sel}</color></b>   <size=12>{other}</size>";
            }
            SetSelected(lane, info.Style == PlayStyle.Lane);
            SetSelected(circle, info.Style == PlayStyle.Circle);
            bool hard = info.Difficulty != Easy;
            UiKit.SetKind(HardButton, hard ? UiKit.ButtonKind.Primary : UiKit.ButtonKind.Secondary);
            UiKit.SetKind(EasyButton, hard ? UiKit.ButtonKind.Secondary : UiKit.ButtonKind.Primary);
            root.SetActive(true);
        }

        /// <summary>선택된 모드 칸: 청록 테두리 + 밝은 표면(색만이 아니라 테두리 굵기로도 구분).</summary>
        static void SetSelected(Button b, bool on)
        {
            var img = (Image)b.targetGraphic;
            img.color = on ? UiKit.Raised : UiKit.Panel;
            var o = img.GetComponent<Outline>();
            o.enabled = true;
            o.effectColor = on ? UiKit.Accent : UiKit.Line;
            o.effectDistance = on ? new Vector2(2, -2) : new Vector2(1, -1);
            var label = b.GetComponentInChildren<Text>();
            label.color = on ? UiKit.Text : UiKit.Muted;
        }

        public void Hide() { if (root != null) root.SetActive(false); }
    }
}
