using System;
using System.Collections.Generic;
using Rhythm.Core;
using Rhythm.Gameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>
    /// 플레이 화면 HUD와 화면 전환(진입 · 일시정지 · 결과 · 설정). 모든 부품은 UiKit 토큰을 쓴다.
    ///
    /// 플레이 중(입력 영역 위에는 패널 없음): 좌상단 점수 + 최고 기록 대비 페이스, 상단 진행 막대(후렴 구간),
    /// 진행 막대 아래 콤보, 우상단 일시정지, 좌하단 곡 정보, 친 자리 근처 판정 글자(빠름/늦음 = 색 + 문구 + ms).
    /// 화면: EntryScreen(대표곡 카드) → 플레이 → ResultScreen. 설정은 SettingsPanel.
    /// 각 화면의 내용은 Safe Area(노치) 안에 둔다. 배경 막은 화면 전체.
    /// </summary>
    public sealed class PlayHud : MonoBehaviour
    {
        const float RefHeight = 554f;
        const float FieldWidthPx = 640f;
        const float LabelLife = 0.45f;

        public event Action PauseRequested, ResumeRequested, RestartRequested, NextSongRequested, ScreenModeToggled, ModeMenuRequested;
        /// <summary>진입 화면에서 모드 칸을 눌렀을 때(시작하지 않음).</summary>
        public event Action<PlayStyle> StyleChosen;
        /// <summary>진입 화면에서 난이도 버튼(= 시작)을 눌렀을 때.</summary>
        public event Action<string> DifficultyChosen;
        /// <summary>진입 화면에서 설정(싱크 보정·효과음)을 열 때.</summary>
        public event Action SettingsRequested;
        /// <summary>진입 화면에서 내 캐릭터(캐릭터·의상 색)를 열 때.</summary>
        public event Action CharacterRequested;
        /// <summary>결과 화면: 가장 많이 놓친 구간 연습 / 연습 결과에서 전체 판 다시.</summary>
        public event Action PracticeRequested, FullRunRequested;

        public SettingsPanel Settings { get; private set; }
        public CharacterPanel Characters { get; private set; }
        public EntryScreen Entry { get; private set; }
        public ResultScreen Result { get; private set; }

        Camera cam;
        Canvas canvas;
        RectTransform canvasRect, safe;
        Rect lastSafe, lastPixelRect;
        readonly List<RectTransform> safeContents = new List<RectTransform>();
        readonly List<GameObject> playHud = new List<GameObject>(); // 진입·결과 화면에서는 숨기는 플레이 HUD

        Text score, paceLabel, paceValue, combo, comboCaption, songTitle, songSub;
        Image paceChip, progressFill;
        RectTransform progressBar, comboRoot;
        GameObject pauseOverlay;
        Text screenModeLabel;

        struct JudgeLabel { public RectTransform root; public Text grade, delta; public float t0; public Vector2 basePos; }
        readonly List<JudgeLabel> labels = new List<JudgeLabel>();
        readonly Stack<JudgeLabel> labelPool = new Stack<JudgeLabel>();

        public RectTransform PauseButton { get; private set; }
        /// <summary>판정 글자(검수용): 현재 떠 있는 글자의 화면 사각형.</summary>
        public IEnumerable<RectTransform> LiveJudgementLabels { get { foreach (var l in labels) yield return l.root; } }
        public RectTransform ComboRect => comboRoot;
        public Text ComboText => combo;

        public void Build(Camera camera)
        {
            cam = camera;
            EnsureEventSystem();

            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 5f;
            canvas.sortingOrder = 100;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1200, RefHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f; // 높이 기준 → 플레이필드(높이 기준)와 같은 비율로 커진다
            gameObject.AddComponent<GraphicRaycaster>();
            canvasRect = (RectTransform)transform;

            safe = UiKit.Rect(transform, "SafeArea").Stretch();

            BuildTopLeft();
            BuildProgress();
            BuildPauseButton();
            BuildSongInfo();
            BuildCombo();
            BuildCountdown();
            BuildPauseOverlay();

            Result = UiKit.Rect(transform, "Result").Stretch().gameObject.AddComponent<ResultScreen>();
            Result.Build(Result.transform);
            safeContents.Add(Result.Content);
            Result.RetryRequested += () => RestartRequested?.Invoke();
            Result.MenuRequested += () => ModeMenuRequested?.Invoke();
            Result.RandomRequested += () => NextSongRequested?.Invoke();
            Result.PracticeRequested += () => PracticeRequested?.Invoke();
            Result.FullRunRequested += () => FullRunRequested?.Invoke();

            Entry = UiKit.Rect(transform, "Entry").Stretch().gameObject.AddComponent<EntryScreen>();
            Entry.Build(Entry.transform);
            safeContents.Add(Entry.Content);
            Entry.StyleSelected += s => StyleChosen?.Invoke(s);
            Entry.DifficultyChosen += d => DifficultyChosen?.Invoke(d);
            Entry.RandomRequested += () => NextSongRequested?.Invoke();
            Entry.SettingsRequested += () => SettingsRequested?.Invoke();
            Entry.CharacterRequested += () => CharacterRequested?.Invoke();

            Settings = UiKit.Rect(transform, "Settings").Stretch().gameObject.AddComponent<SettingsPanel>();
            Settings.Build(Settings.transform, cam);

            Characters = UiKit.Rect(transform, "Characters").Stretch().gameObject.AddComponent<CharacterPanel>();
            Characters.Build(Characters.transform);

            playHud.Add(score.transform.parent.gameObject);
            playHud.Add(progressBar.gameObject);
            playHud.Add(PauseButton.gameObject);
            playHud.Add(songTitle.transform.parent.gameObject);
            playHud.Add(comboRoot.gameObject);
        }

        /// <summary>플레이 HUD(점수·진행·일시정지·곡 정보·콤보)를 보이거나 숨긴다. 메뉴 화면 뒤로 비치지 않게.</summary>
        public void SetPlayHudVisible(bool on) { foreach (var g in playHud) g.SetActive(on); }

        // ---------- 구성 ----------

        void BuildTopLeft()
        {
            var root = UiKit.Rect(safe, "Score").Place(new Vector2(0, 1), new Vector2(24, -18), new Vector2(320, 100));
            score = UiKit.Label(root, "Value", "0", 30, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            score.rectTransform.Place(new Vector2(0, 1), Vector2.zero, new Vector2(320, 36));

            paceLabel = UiKit.Label(root, "PaceLabel", "최고 기록 대비", UiKit.Caption, UiKit.Muted, TextAnchor.MiddleLeft);
            paceLabel.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -40), new Vector2(90, 22));
            paceChip = UiKit.Image(root, "PaceChip", UiKit.Accent, rounded: true);
            paceChip.rectTransform.Place(new Vector2(0, 1), new Vector2(92, -40), new Vector2(76, 22));
            paceValue = UiKit.Label(paceChip.transform, "Value", "+0", UiKit.Body, UiKit.Ink, TextAnchor.MiddleCenter, bold: true);
            paceValue.rectTransform.Stretch();

            // 고스트 대전 줄: 세로로 쌓는다("VS NOVA" / 점수 차 칩(앞섬·뒤짐 글자 + 색) / 고스트 현재 점수). 16:9의 좁은 왼쪽 칸(약 149)에서도 플레이필드 경계를 넘지 않게 폭 124.
            ghostRow = UiKit.Rect(root, "Ghost").Place(new Vector2(0, 1), new Vector2(0, -66), new Vector2(124, 80));
            ghostLabel = UiKit.Label(ghostRow, "Label", "", UiKit.Caption, UiKit.Ghost, TextAnchor.MiddleLeft, bold: true); // 고스트 = 보라(무대 오른쪽 조명)
            ghostLabel.rectTransform.Place(new Vector2(0, 1), Vector2.zero, new Vector2(124, 20));
            ghostChip = UiKit.Image(ghostRow, "DiffChip", UiKit.Accent, rounded: true);
            ghostChip.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -22), new Vector2(124, 28));
            ghostDiff = UiKit.Label(ghostChip.transform, "Value", "", 15, UiKit.Ink, TextAnchor.MiddleCenter, bold: true);
            ghostDiff.rectTransform.Stretch();
            ghostScore = UiKit.Label(ghostRow, "GhostScore", "", UiKit.Caption, UiKit.Muted, TextAnchor.MiddleLeft);
            ghostScore.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -54), new Vector2(124, 22));
            ghostRow.gameObject.SetActive(false);

            // 구간 연습 표시(고스트 줄 자리): "구간 연습" 칩 + 대상·저장 안 함 안내. 연습 판에는 고스트가 없다.
            practiceRow = UiKit.Rect(root, "Practice").Place(new Vector2(0, 1), new Vector2(0, -40), new Vector2(124, 104));
            var chip = UiKit.Image(practiceRow, "Chip", UiKit.EarlyText, rounded: true); // 앞섬(청록)·뒤짐(주황)과 다른 색
            chip.rectTransform.Place(new Vector2(0, 1), Vector2.zero, new Vector2(124, 28));
            UiKit.Label(chip.transform, "Value", "구간 연습", 15, UiKit.Ink, TextAnchor.MiddleCenter, bold: true).rectTransform.Stretch();
            practiceDetail = UiKit.Label(practiceRow, "Detail", "", UiKit.Caption, UiKit.Muted, TextAnchor.UpperLeft);
            practiceDetail.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -32), new Vector2(124, 70));
            practiceRow.gameObject.SetActive(false);
        }

        RectTransform practiceRow;
        Text practiceDetail, pauseRestartLabel, pauseMenuLabel;
        /// <summary>일시정지 창의 처음부터·곡 선택 버튼 글자(검수용).</summary>
        public string PauseRestartText => pauseRestartLabel.text;
        public string PauseMenuText => pauseMenuLabel.text;
        bool practicing;
        /// <summary>구간 연습 표시가 보이는지(검수용).</summary>
        public bool PracticeVisible => practiceRow.gameObject.activeInHierarchy;
        public string PracticeDetailText => practiceDetail.text;
        public RectTransform PracticeRowRect => practiceRow;

        /// <summary>구간 연습 판이면 연습 표시를 켜고 최고 기록 대비(페이스)를 숨긴다. null이면 끈다.</summary>
        public void SetPractice(string detail)
        {
            practicing = detail != null;
            practiceRow.gameObject.SetActive(practicing);
            practiceDetail.text = detail ?? "";
            paceLabel.gameObject.SetActive(!practicing);
            if (practicing) paceChip.gameObject.SetActive(false);
            // 일시정지 창: 연습 판은 구간 처음부터 / 연습 그만(원래 판 결과로)
            pauseRestartLabel.text = practicing ? "구간 처음부터" : "처음부터";
            pauseMenuLabel.text = practicing ? "연습 그만 · 원래 결과로" : "곡 선택";
        }

        // ---------- 고스트 대전 ----------

        RectTransform ghostRow;
        Text ghostLabel, ghostDiff, ghostScore, countdownNumber, countdownCaption;
        Image ghostChip;
        GameObject countdownRoot;
        int lastGhostScore = int.MinValue, lastGhostDiff = int.MinValue;

        /// <summary>점수 차(플레이어 − 고스트, 표시 점수). 0이면 "동점".</summary>
        public void SetGhost(string name, int ghostScoreValue, int diff)
        {
            ghostRow.gameObject.SetActive(true);
            if (ghostScoreValue == lastGhostScore && diff == lastGhostDiff) return;
            lastGhostScore = ghostScoreValue; lastGhostDiff = diff;
            ghostLabel.text = $"VS {name}";
            ghostDiff.text = Versus.DiffText(diff);
            ghostChip.color = diff > 0 ? UiKit.Accent : diff < 0 ? UiKit.LateChip : UiKit.Raised;
            ghostDiff.color = diff == 0 ? UiKit.Text : UiKit.Ink;
            ghostScore.text = $"고스트 {ghostScoreValue:N0}";
        }

        public void HideGhost() { ghostRow.gameObject.SetActive(false); lastGhostScore = lastGhostDiff = int.MinValue; }
        public bool GhostVisible => ghostRow.gameObject.activeInHierarchy;
        public string GhostDiffText => ghostDiff.text;
        public RectTransform GhostRowRect => ghostRow;

        void BuildCountdown()
        {
            // 패널 없이 글자만(입력을 받지 않음). 플레이필드 위쪽 가운데.
            var root = UiKit.Rect(transform, "Countdown").Place(new Vector2(0.5f, 0.5f), new Vector2(0, 60), new Vector2(300, 170));
            root.pivot = new Vector2(0.5f, 0.5f);
            countdownRoot = root.gameObject;
            countdownCaption = UiKit.Label(root, "Caption", "", UiKit.Heading, UiKit.Muted, TextAnchor.UpperCenter, bold: true);
            countdownCaption.rectTransform.Place(new Vector2(0.5f, 1), Vector2.zero, new Vector2(300, 24)).pivot = new Vector2(0.5f, 1);
            countdownNumber = UiKit.Label(root, "Number", "", 96, UiKit.Text, TextAnchor.UpperCenter, bold: true);
            countdownNumber.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -28), new Vector2(300, 120)).pivot = new Vector2(0.5f, 1);
            countdownRoot.SetActive(false);
        }

        public void ShowCountdown(string opponent, int number)
        {
            countdownCaption.text = $"VS {opponent} · 고스트";
            countdownNumber.text = number.ToString();
            countdownRoot.SetActive(true);
        }

        public void HideCountdown() { if (countdownRoot != null) countdownRoot.SetActive(false); }
        public bool CountdownOpen => countdownRoot.activeSelf;
        public string CountdownText => countdownNumber.text;

        void BuildProgress()
        {
            // 플레이필드 상단, 플레이필드 폭에 맞춘다(화면 중앙 기준이므로 두 화면 비율 모두 같은 자리)
            progressBar = UiKit.Image(transform, "Progress", UiKit.Line).rectTransform
                .Place(new Vector2(0.5f, 1), new Vector2(0, -14), new Vector2(FieldWidthPx - 48, 4));
            progressBar.pivot = new Vector2(0.5f, 1);
            progressFill = UiKit.Image(progressBar, "Fill", SpriteFactory.Hex("#8d86a8"));
            progressFill.rectTransform.anchorMin = Vector2.zero;
            progressFill.rectTransform.anchorMax = new Vector2(0, 1);
            progressFill.rectTransform.offsetMin = progressFill.rectTransform.offsetMax = Vector2.zero;
        }

        /// <summary>구간 표시: 후렴은 강조색 띠와 이름.</summary>
        public void SetSections(IReadOnlyList<Section> sections, double songStart, double songEnd)
        {
            for (int i = progressBar.childCount - 1; i >= 0; i--)
                if (progressBar.GetChild(i).name.StartsWith("Section")) Destroy(progressBar.GetChild(i).gameObject);

            double len = Math.Max(1e-3, songEnd - songStart);
            foreach (var s in sections)
            {
                if (!s.IsChorus) continue;
                float a = (float)((s.Start - songStart) / len), b = (float)((s.End - songStart) / len);
                var band = UiKit.Image(progressBar, "Section_" + s.Name, new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, 0.35f)).rectTransform;
                band.anchorMin = new Vector2(Mathf.Clamp01(a), 0.5f);
                band.anchorMax = new Vector2(Mathf.Clamp01(b), 0.5f);
                band.sizeDelta = new Vector2(0, 10);
                var name = UiKit.Label(progressBar, "Section_" + s.Name + "_Label", s.Name, 11, UiKit.Accent, TextAnchor.UpperLeft);
                name.rectTransform.anchorMin = name.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(a), 0);
                name.rectTransform.pivot = new Vector2(0, 1);
                name.rectTransform.anchoredPosition = new Vector2(0, -6);
                name.rectTransform.sizeDelta = new Vector2(60, 14);
            }
        }

        void BuildPauseButton()
        {
            var btn = UiKit.Button(safe, "Pause", null, UiKit.ButtonKind.Secondary, new Vector2(48, 48), () => PauseRequested?.Invoke());
            PauseButton = (RectTransform)btn.transform;
            PauseButton.Place(new Vector2(1, 1), new Vector2(-20, -16), new Vector2(48, 48));
            UiKit.Image(PauseButton, "BarL", UiKit.Text).rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(-4, 0), new Vector2(4, 16)).pivot = new Vector2(1, 0.5f);
            UiKit.Image(PauseButton, "BarR", UiKit.Text).rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(4, 0), new Vector2(4, 16)).pivot = new Vector2(0, 0.5f);
        }

        void BuildSongInfo()
        {
            var root = UiKit.Rect(safe, "SongInfo").Place(new Vector2(0, 0), new Vector2(24, 18), new Vector2(240, 40));
            songTitle = UiKit.Label(root, "Title", "", UiKit.Body, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            songTitle.rectTransform.Place(new Vector2(0, 1), Vector2.zero, new Vector2(240, 20));
            songSub = UiKit.Label(root, "Sub", "", UiKit.Caption, UiKit.Muted, TextAnchor.UpperLeft);
            songSub.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -22), new Vector2(240, 18));
        }

        void BuildCombo()
        {
            // 진행 막대(위 14px, 후렴 이름 ~38px) 바로 아래. 노트가 막 나타나는 자리라 반투명·작게.
            comboRoot = UiKit.Rect(transform, "Combo").Place(new Vector2(0.5f, 1), new Vector2(0, -42), new Vector2(200, 44));
            comboRoot.pivot = new Vector2(0.5f, 1);
            combo = UiKit.Label(comboRoot, "Value", "", 30, new Color(1, 1, 1, 0.55f), TextAnchor.UpperCenter, bold: true);
            combo.rectTransform.Place(new Vector2(0.5f, 1), Vector2.zero, new Vector2(200, 32)).pivot = new Vector2(0.5f, 1);
            comboCaption = UiKit.Label(comboRoot, "Caption", "COMBO", 10, new Color(1, 1, 1, 0.35f), TextAnchor.UpperCenter, bold: true);
            comboCaption.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -31), new Vector2(200, 12)).pivot = new Vector2(0.5f, 1);
        }

        void BuildPauseOverlay()
        {
            pauseOverlay = UiKit.Image(transform, "PauseOverlay", UiKit.Scrim).gameObject;
            var img = pauseOverlay.GetComponent<Image>();
            img.raycastTarget = true; // 뒤의 버튼이 눌리지 않게 막는다
            img.rectTransform.Stretch();

            var card = UiKit.PanelBox(pauseOverlay.transform, "Card").rectTransform
                .Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(340, 332)); // 제목 78 + 버튼 230 + 아래 여백 24
            card.pivot = new Vector2(0.5f, 0.5f);
            UiKit.Label(card, "Title", "일시정지", UiKit.Title, UiKit.Text, TextAnchor.UpperCenter, bold: true)
                .rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(300, 34)).pivot = new Vector2(0.5f, 1);

            var col = UiKit.Rect(card, "Buttons").Place(new Vector2(0.5f, 1), new Vector2(0, -78), new Vector2(284, 280));
            col.pivot = new Vector2(0.5f, 1);
            var layout = col.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10; layout.childControlHeight = false; layout.childControlWidth = true; layout.childForceExpandHeight = false;

            UiKit.Button(col, "Resume", "계속하기 (1초 되감기)", UiKit.ButtonKind.Primary, new Vector2(284, UiKit.PrimaryH), () => ResumeRequested?.Invoke());
            pauseRestartLabel = UiKit.Button(col, "Restart", "처음부터", UiKit.ButtonKind.Secondary, new Vector2(284, UiKit.SecondaryH), () => RestartRequested?.Invoke()).GetComponentInChildren<Text>();
            var mode = UiKit.Button(col, "ScreenMode", "", UiKit.ButtonKind.Secondary, new Vector2(284, UiKit.SecondaryH), () => ScreenModeToggled?.Invoke());
            screenModeLabel = UiKit.Label(mode.transform, "Label", "", 15, UiKit.Text, TextAnchor.MiddleCenter, bold: true);
            screenModeLabel.rectTransform.Stretch();
            pauseMenuLabel = UiKit.Button(col, "Menu", "곡 선택", UiKit.ButtonKind.Secondary, new Vector2(284, UiKit.SecondaryH), () => ModeMenuRequested?.Invoke()).GetComponentInChildren<Text>();
            pauseOverlay.SetActive(false);
        }

        static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            DontDestroyOnLoad(es);
        }

        // ---------- 진입 ----------

        public bool ModeMenuOpen => Entry.IsOpen;
        public void ShowEntry(EntryScreen.Info info) { Result.Hide(); HideCountdown(); SetPlayHudVisible(false); Entry.Show(info); }
        public void HideModeMenu() => Entry.Hide();

        // ---------- 갱신 ----------

        public void SetSong(string title, string sub) { songTitle.text = title; songSub.text = sub; }

        public void ResetForPlay()
        {
            foreach (var l in labels) { l.root.gameObject.SetActive(false); labelPool.Push(l); }
            labels.Clear();
            pauseOverlay.SetActive(false);
            Result.Hide();
            Entry.Hide();
            Settings.Hide();
            Characters.Hide();
            SetPlayHudVisible(true);
            SetScore(0, 0, null, hasBest: false);
            SetProgress(0);
        }

        public void SetScore(int displayScore, int comboCount, int? pace, bool hasBest)
        {
            score.text = displayScore.ToString("N0");
            combo.text = comboCount >= 2 ? comboCount.ToString() : "";
            comboCaption.enabled = comboCount >= 2;

            if (practicing) paceChip.gameObject.SetActive(false); // 연습 판은 기록과 비교하지 않는다
            else if (!hasBest)
            {
                paceLabel.text = "첫 기록 도전";
                paceChip.gameObject.SetActive(false);
            }
            else
            {
                paceLabel.text = "최고 기록 대비";
                paceChip.gameObject.SetActive(pace.HasValue);
                if (pace.HasValue)
                {
                    paceValue.text = pace.Value >= 0 ? $"+{pace.Value:N0}" : $"−{-pace.Value:N0}";
                    paceChip.color = pace.Value >= 0 ? UiKit.Accent : UiKit.LateChip;
                }
            }
        }

        public void SetProgress(float t)
        {
            progressFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(t), 1);
        }

        /// <summary>판정 글자를 친 위치의 판정선 아래에 띄운다. Perfect는 등급만, 나머지는 빠름/늦음 + ms(0ms는 방향 없음).</summary>
        public void ShowJudgement(JudgeRecord r, float normX)
            => ShowJudgementAt(r, JudgeLabelPlacement.Lane(normX)); // 판정선 아래: 다음 노트가 내려오는 길을 가리지 않는다

        /// <summary>world 위치에 판정 글자.</summary>
        public void ShowJudgementAt(JudgeRecord r, Vector2 world)
        {
            var l = labelPool.Count > 0 ? labelPool.Pop() : CreateLabel();
            l.root.gameObject.SetActive(true);

            var sp = RectTransformUtility.WorldToScreenPoint(cam, world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, cam, out var local);
            l.basePos = local;
            l.root.anchoredPosition = local;
            l.t0 = Time.unscaledTime;

            switch (r.Grade)
            {
                case Grade.Perfect: l.grade.text = "PERFECT"; break;
                case Grade.Great: l.grade.text = "GREAT"; break;
                case Grade.Good: l.grade.text = "GOOD"; break;
                default: l.grade.text = "MISS"; break;
            }
            l.grade.color = r.IsHit ? UiKit.Text : UiKit.Muted;

            if (r.IsHit && r.Grade != Grade.Perfect)
            {
                l.delta.text = JudgeText.Delta(r.Delta);
                int dir = JudgeText.Direction(r.Delta);
                l.delta.color = dir < 0 ? UiKit.EarlyText : dir > 0 ? UiKit.LateText : UiKit.Muted;
            }
            else l.delta.text = "";
            labels.Add(l);
        }

        JudgeLabel CreateLabel()
        {
            var root = UiKit.Rect(transform, "Judge");
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(140, 44);
            var grade = UiKit.Label(root, "Grade", "", 20, UiKit.Text, TextAnchor.UpperCenter, bold: true);
            grade.rectTransform.Place(new Vector2(0.5f, 1), Vector2.zero, new Vector2(140, 24)).pivot = new Vector2(0.5f, 1);
            var delta = UiKit.Label(root, "Delta", "", 13, UiKit.LateText, TextAnchor.UpperCenter, bold: true);
            delta.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(140, 18)).pivot = new Vector2(0.5f, 1);
            return new JudgeLabel { root = root, grade = grade, delta = delta };
        }

        public void ShowPause(ScreenMode mode)
        {
            screenModeLabel.text = mode == ScreenMode.FullScreen ? "화면: 전체 화면  →  16:9" : "화면: 16:9  →  전체 화면";
            pauseOverlay.SetActive(true);
        }

        public void HidePause() => pauseOverlay.SetActive(false);
        public bool PauseOpen => pauseOverlay.activeSelf;

        public void ShowEnd(ResultScreen.Info info)
        {
            foreach (var l in labels) { l.root.gameObject.SetActive(false); labelPool.Push(l); }
            labels.Clear();
            HideCountdown();
            SetPlayHudVisible(false);
            Result.Show(info);
        }

        void Update()
        {
            // 판정 글자: 0.45초 동안 살짝 떠오르며 사라진다
            for (int i = labels.Count - 1; i >= 0; i--)
            {
                var l = labels[i];
                float k = (Time.unscaledTime - l.t0) / LabelLife;
                if (k >= 1f) { l.root.gameObject.SetActive(false); labelPool.Push(l); labels.RemoveAt(i); continue; }
                l.root.anchoredPosition = l.basePos + new Vector2(0, -6f * k); // 아래로 살짝: 노트 쪽으로 번지지 않게
                float a = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;
                var g = l.grade.color; g.a = a; l.grade.color = g;
                var d = l.delta.color; d.a = a; l.delta.color = d;
            }

            // 노치 등 안전 영역: 카메라 뷰포트 안에서만 계산한다(16:9 모드 대응)
            var pixelRect = cam.pixelRect;
            var sa = Screen.safeArea;
            if (sa != lastSafe || pixelRect != lastPixelRect)
            {
                lastSafe = sa; lastPixelRect = pixelRect;
                var inter = Rect.MinMaxRect(Mathf.Max(sa.xMin, pixelRect.xMin), Mathf.Max(sa.yMin, pixelRect.yMin),
                                            Mathf.Min(sa.xMax, pixelRect.xMax), Mathf.Min(sa.yMax, pixelRect.yMax));
                var min = new Vector2((inter.xMin - pixelRect.xMin) / pixelRect.width, (inter.yMin - pixelRect.yMin) / pixelRect.height);
                var max = new Vector2((inter.xMax - pixelRect.xMin) / pixelRect.width, (inter.yMax - pixelRect.yMin) / pixelRect.height);
                foreach (var rt in safeContents) { rt.anchorMin = min; rt.anchorMax = max; rt.offsetMin = rt.offsetMax = Vector2.zero; }
                safe.anchorMin = min; safe.anchorMax = max;
                safe.offsetMin = safe.offsetMax = Vector2.zero;
            }
        }
    }
}
