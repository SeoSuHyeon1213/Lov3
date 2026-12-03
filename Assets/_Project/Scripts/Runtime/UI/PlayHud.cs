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
    /// 플레이 화면 HUD (와이어프레임 기준):
    /// 좌상단 점수 + 최고 기록 대비 페이스, 상단 진행 막대(후렴 구간 표시), 우상단 일시정지,
    /// 좌하단 곡 정보, 플레이필드 중앙 상단의 옅은 콤보, 친 위치 바로 위의 판정 글자(빠름/늦음 + ms).
    /// 일시정지·종료 오버레이도 여기서 관리한다.
    /// </summary>
    public sealed class PlayHud : MonoBehaviour
    {
        const float RefHeight = 554f;
        const float FieldWidthPx = 640f;
        const float LabelLife = 0.45f;

        public event Action PauseRequested, ResumeRequested, RestartRequested, NextSongRequested, ScreenModeToggled, ModeMenuRequested;
        /// <summary>모드 선택 화면에서 모드를 골랐을 때.</summary>
        public event Action<PlayStyle> StyleChosen;

        Camera cam;
        Canvas canvas;
        RectTransform canvasRect, safe;
        Rect lastSafe, lastPixelRect;

        Text score, paceLabel, paceValue, combo, songTitle, songSub;
        Image paceChip, progressFill;
        RectTransform progressBar;
        GameObject pauseOverlay, endOverlay, modeOverlay;
        Image[] modeCards;
        Text endCaption;
        Text screenModeLabel, endScore, endBest, endCounts;
        Image endBestChip;

        struct JudgeLabel { public RectTransform root; public Text grade, delta; public float t0; public Vector2 basePos; }
        readonly List<JudgeLabel> labels = new List<JudgeLabel>();
        readonly Stack<JudgeLabel> labelPool = new Stack<JudgeLabel>();

        public RectTransform PauseButton { get; private set; }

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
            BuildPauseOverlay();
            BuildEndOverlay();
            BuildModeOverlay();
        }

        // ---------- 구성 ----------

        void BuildTopLeft()
        {
            var root = UiKit.Rect(safe, "Score").Place(new Vector2(0, 1), new Vector2(24, -18), new Vector2(320, 70));
            score = UiKit.Label(root, "Value", "0", 30, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            score.rectTransform.Place(new Vector2(0, 1), Vector2.zero, new Vector2(320, 36));

            paceLabel = UiKit.Label(root, "PaceLabel", "최고 기록 대비", 12, UiKit.Muted, TextAnchor.MiddleLeft);
            paceLabel.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -40), new Vector2(90, 22));
            paceChip = UiKit.Image(root, "PaceChip", UiKit.Accent, rounded: true);
            paceChip.rectTransform.Place(new Vector2(0, 1), new Vector2(92, -40), new Vector2(76, 22));
            paceValue = UiKit.Label(paceChip.transform, "Value", "+0", 14, UiKit.Ink, TextAnchor.MiddleCenter, bold: true);
            paceValue.rectTransform.Stretch();
        }

        void BuildProgress()
        {
            // 플레이필드 상단, 플레이필드 폭에 맞춘다(화면 중앙 기준이므로 두 화면 비율 모두 같은 자리)
            progressBar = UiKit.Image(transform, "Progress", UiKit.PanelLine).rectTransform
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
            var btn = UiKit.Button(safe, "Pause", null, UiKit.Panel, UiKit.Text, new Vector2(48, 48), 0, () => PauseRequested?.Invoke());
            PauseButton = (RectTransform)btn.transform;
            PauseButton.Place(new Vector2(1, 1), new Vector2(-20, -16), new Vector2(48, 48));
            UiKit.Image(PauseButton, "BarL", UiKit.Text).rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(-4, 0), new Vector2(4, 16)).pivot = new Vector2(1, 0.5f);
            UiKit.Image(PauseButton, "BarR", UiKit.Text).rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(4, 0), new Vector2(4, 16)).pivot = new Vector2(0, 0.5f);
        }

        void BuildSongInfo()
        {
            var root = UiKit.Rect(safe, "SongInfo").Place(new Vector2(0, 0), new Vector2(24, 18), new Vector2(240, 40));
            songTitle = UiKit.Label(root, "Title", "", 14, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            songTitle.rectTransform.Place(new Vector2(0, 1), Vector2.zero, new Vector2(240, 20));
            songSub = UiKit.Label(root, "Sub", "", 12, UiKit.Muted, TextAnchor.UpperLeft);
            songSub.rectTransform.Place(new Vector2(0, 1), new Vector2(0, -22), new Vector2(240, 18));
        }

        void BuildCombo()
        {
            combo = UiKit.Label(transform, "Combo", "", 64, new Color(1, 1, 1, 0.10f), TextAnchor.MiddleCenter, bold: true);
            combo.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -120), new Vector2(300, 80));
            combo.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        }

        void BuildPauseOverlay()
        {
            pauseOverlay = UiKit.Image(transform, "PauseOverlay", new Color(0.04f, 0.03f, 0.07f, 0.82f)).gameObject;
            var img = pauseOverlay.GetComponent<Image>();
            img.raycastTarget = true; // 뒤의 버튼이 눌리지 않게 막는다
            img.rectTransform.Stretch();

            UiKit.Label(pauseOverlay.transform, "Title", "일시정지", 28, UiKit.Text, TextAnchor.MiddleCenter, bold: true)
                .rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(300, 40)).pivot = new Vector2(0.5f, 0.5f);

            var col = UiKit.Rect(pauseOverlay.transform, "Buttons").Place(new Vector2(0.5f, 0.5f), new Vector2(0, -30), new Vector2(280, 260));
            col.pivot = new Vector2(0.5f, 0.5f);
            var layout = col.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12; layout.childControlHeight = false; layout.childControlWidth = true; layout.childForceExpandHeight = false;

            UiKit.Button(col, "Resume", "계속하기 (1초 되감기)", UiKit.Accent, UiKit.Ink, new Vector2(280, 56), 17, () => ResumeRequested?.Invoke());
            UiKit.Button(col, "Restart", "처음부터", UiKit.Panel, UiKit.Text, new Vector2(280, 48), 15, () => RestartRequested?.Invoke());
            var mode = UiKit.Button(col, "ScreenMode", "", UiKit.Panel, UiKit.Text, new Vector2(280, 48), 15, () => ScreenModeToggled?.Invoke());
            screenModeLabel = UiKit.Label(mode.transform, "Label", "", 15, UiKit.Text, TextAnchor.MiddleCenter, bold: true);
            screenModeLabel.rectTransform.Stretch();
            UiKit.Button(col, "Mode", "모드 선택", UiKit.Panel, UiKit.Text, new Vector2(280, 48), 15, () => ModeMenuRequested?.Invoke());
            pauseOverlay.SetActive(false);
        }

        void BuildEndOverlay()
        {
            endOverlay = UiKit.Image(transform, "EndOverlay", new Color(0.04f, 0.03f, 0.07f, 0.86f)).gameObject;
            var img = endOverlay.GetComponent<Image>();
            img.raycastTarget = true;
            img.rectTransform.Stretch();

            var card = UiKit.Image(endOverlay.transform, "Card", SpriteFactory.Hex("#1e1b2a"), rounded: true).rectTransform
                .Place(new Vector2(0.5f, 0.5f), new Vector2(0, 20), new Vector2(420, 250));
            card.pivot = new Vector2(0.5f, 0.5f);

            endCaption = UiKit.Label(card, "Caption", "후렴 클리어", 15, UiKit.Muted, TextAnchor.UpperCenter);
            endCaption.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(380, 22)).pivot = new Vector2(0.5f, 1);
            endScore = UiKit.Label(card, "Score", "0", 46, UiKit.Text, TextAnchor.UpperCenter, bold: true);
            endScore.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -54), new Vector2(380, 56)).pivot = new Vector2(0.5f, 1);

            endBestChip = UiKit.Image(card, "BestChip", UiKit.Accent, rounded: true);
            endBestChip.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -120), new Vector2(240, 28)).pivot = new Vector2(0.5f, 1);
            endBest = UiKit.Label(endBestChip.transform, "Text", "", 14, UiKit.Ink, TextAnchor.MiddleCenter, bold: true);
            endBest.rectTransform.Stretch();

            endCounts = UiKit.Label(card, "Counts", "", 14, UiKit.Muted, TextAnchor.UpperCenter);
            endCounts.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -164), new Vector2(380, 44)).pivot = new Vector2(0.5f, 1);

            var retry = UiKit.Button(endOverlay.transform, "Retry", "다시 도전", UiKit.Accent, UiKit.Ink, new Vector2(200, 56), 18, () => RestartRequested?.Invoke());
            ((RectTransform)retry.transform).Place(new Vector2(1, 0), new Vector2(-32, 24), new Vector2(200, 56));
            var next = UiKit.Button(endOverlay.transform, "NextSong", "다른 곡", UiKit.Panel, UiKit.Text, new Vector2(160, 56), 17, () => NextSongRequested?.Invoke());
            ((RectTransform)next.transform).Place(new Vector2(1, 0), new Vector2(-248, 24), new Vector2(160, 56));
            var mode = UiKit.Button(endOverlay.transform, "Mode", "모드 선택", UiKit.Panel, UiKit.Text, new Vector2(140, 56), 16, () => ModeMenuRequested?.Invoke());
            ((RectTransform)mode.transform).Place(new Vector2(1, 0), new Vector2(-424, 24), new Vector2(140, 56));
            UiKit.Label(card, "Note", "자세한 결과 화면은 다음 단계에서 연결", 12, UiKit.PanelLine, TextAnchor.LowerCenter)
                .rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0, 16), new Vector2(380, 18)).pivot = new Vector2(0.5f, 0);
            endOverlay.SetActive(false);
        }

        /// <summary>모드 선택: 두 장의 카드. 마지막으로 고른 모드가 강조된다. 키보드 1 / 2로도 고른다.</summary>
        void BuildModeOverlay()
        {
            modeOverlay = UiKit.Image(transform, "ModeOverlay", new Color(0.04f, 0.03f, 0.07f, 0.92f)).gameObject;
            var img = modeOverlay.GetComponent<Image>();
            img.raycastTarget = true;
            img.rectTransform.Stretch();

            UiKit.Label(modeOverlay.transform, "Title", "모드 선택", 28, UiKit.Text, TextAnchor.MiddleCenter, bold: true)
                .rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0, 170), new Vector2(400, 40)).pivot = new Vector2(0.5f, 0.5f);

            modeCards = new Image[2];
            modeCards[0] = ModeCard(PlayStyle.Lane, new Vector2(-170, -10), "1",
                "기본", "위에서 내려오는 노트를\n아래 판정선에서 터치", true);
            modeCards[1] = ModeCard(PlayStyle.Circle, new Vector2(170, -10), "2",
                "서클 (osu 스타일)", "화면에 나타나는 원을\n고리가 줄어들어 겹칠 때 터치", false);
            modeOverlay.SetActive(false);
        }

        Image ModeCard(PlayStyle style, Vector2 pos, string key, string title, string desc, bool lane)
        {
            var btn = UiKit.Button(modeOverlay.transform, "Card_" + style, null, UiKit.Panel, UiKit.Text, new Vector2(300, 260), 0, () => StyleChosen?.Invoke(style));
            var rt = ((RectTransform)btn.transform).Place(new Vector2(0.5f, 0.5f), pos, new Vector2(300, 260));
            rt.pivot = new Vector2(0.5f, 0.5f);

            // 미리보기 그림: 기본은 판정선과 노트, 서클은 원과 줄어드는 고리
            var pic = UiKit.Rect(rt, "Picture").Place(new Vector2(0.5f, 1), new Vector2(0, -20), new Vector2(200, 110));
            pic.pivot = new Vector2(0.5f, 1);
            if (lane)
            {
                UiKit.Image(pic, "Line", UiKit.Text).rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0, 14), new Vector2(200, 3)).pivot = new Vector2(0.5f, 0.5f);
                UiKit.Image(pic, "N1", UiKit.Text, rounded: true).rectTransform.Place(new Vector2(0.5f, 0), new Vector2(-50, 40), new Vector2(44, 12)).pivot = new Vector2(0.5f, 0.5f);
                UiKit.Image(pic, "N2", UiKit.Text, rounded: true).rectTransform.Place(new Vector2(0.5f, 0), new Vector2(30, 75), new Vector2(44, 12)).pivot = new Vector2(0.5f, 0.5f);
                UiKit.Image(pic, "N3", UiKit.Muted, rounded: true).rectTransform.Place(new Vector2(0.5f, 0), new Vector2(-10, 104), new Vector2(44, 12)).pivot = new Vector2(0.5f, 0.5f);
            }
            else
            {
                PreviewCircle(pic, new Vector2(-45, -62), 46, 84);
                PreviewCircle(pic, new Vector2(50, -40), 46, 0);
            }

            UiKit.Label(rt, "Key", key, 13, UiKit.Muted, TextAnchor.UpperLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(16, -12), new Vector2(30, 18));
            UiKit.Label(rt, "Title", title, 22, UiKit.Text, TextAnchor.UpperCenter, bold: true)
                .rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -146), new Vector2(280, 28)).pivot = new Vector2(0.5f, 1);
            UiKit.Label(rt, "Desc", desc, 13, UiKit.Muted, TextAnchor.UpperCenter)
                .rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -184), new Vector2(280, 44)).pivot = new Vector2(0.5f, 1);
            return btn.GetComponent<Image>();
        }

        static void PreviewCircle(RectTransform parent, Vector2 pos, float d, float approach)
        {
            var body = UiKit.Image(parent, "Circle", SpriteFactory.Hex("#2b2540"));
            body.sprite = SpriteFactory.Circle;
            body.rectTransform.Place(new Vector2(0.5f, 1), pos, new Vector2(d, d)).pivot = new Vector2(0.5f, 0.5f);
            var rim = UiKit.Image(parent, "Rim", UiKit.Text);
            rim.sprite = SpriteFactory.Ring;
            rim.rectTransform.Place(new Vector2(0.5f, 1), pos, new Vector2(d, d)).pivot = new Vector2(0.5f, 0.5f);
            if (approach > 0)
            {
                var ring = UiKit.Image(parent, "Approach", UiKit.Accent);
                ring.sprite = SpriteFactory.Ring;
                ring.rectTransform.Place(new Vector2(0.5f, 1), pos, new Vector2(approach, approach)).pivot = new Vector2(0.5f, 0.5f);
            }
        }

        public bool ModeMenuOpen => modeOverlay.activeSelf;

        public void ShowModeMenu(PlayStyle current)
        {
            for (int i = 0; i < modeCards.Length; i++)
            {
                bool on = (int)current == i;
                modeCards[i].color = on ? SpriteFactory.Hex("#2f2846") : UiKit.Panel;
                if (!modeCards[i].TryGetComponent<Outline>(out var outline)) outline = modeCards[i].gameObject.AddComponent<Outline>();
                outline.effectColor = on ? UiKit.Accent : new Color(0, 0, 0, 0);
                outline.effectDistance = new Vector2(2, -2);
            }
            modeOverlay.SetActive(true);
        }

        public void HideModeMenu() => modeOverlay.SetActive(false);

        static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            DontDestroyOnLoad(es);
        }

        // ---------- 갱신 ----------

        public void SetSong(string title, string sub) { songTitle.text = title; songSub.text = sub; }

        public void ResetForPlay()
        {
            foreach (var l in labels) { l.root.gameObject.SetActive(false); labelPool.Push(l); }
            labels.Clear();
            pauseOverlay.SetActive(false);
            endOverlay.SetActive(false);
            modeOverlay.SetActive(false);
            SetScore(0, 0, null, hasBest: false);
            SetProgress(0);
        }

        public void SetScore(int displayScore, int comboCount, int? pace, bool hasBest)
        {
            score.text = displayScore.ToString("N0");
            combo.text = comboCount >= 2 ? comboCount.ToString() : "";

            if (!hasBest)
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

        /// <summary>판정 글자를 친 위치 바로 위에 띄운다. Perfect는 등급만, 나머지는 빠름/늦음 + ms.</summary>
        public void ShowJudgement(JudgeRecord r, float normX)
            => ShowJudgementAt(r, new Vector2(PlayfieldLayout.NormToWorldX(normX), PlayfieldLayout.LineY + 0.62f)); // 판정선 바로 위: 다음 노트 경로를 덜 가리도록

        /// <summary>world 위치에 판정 글자(서클 모드: 원 바로 아래).</summary>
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
                int ms = Mathf.RoundToInt((float)(r.Delta * 1000));
                l.delta.text = r.IsEarly ? $"빠름 {ms}ms" : $"늦음 +{ms}ms";
                l.delta.color = r.IsEarly ? UiKit.EarlyText : UiKit.LateText;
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

        public void ShowEnd(int displayScore, int? previousBest, bool isNewBest, ScoreKeeper s, string caption = "후렴 클리어")
        {
            foreach (var l in labels) { l.root.gameObject.SetActive(false); labelPool.Push(l); }
            labels.Clear();
            endCaption.text = caption;
            endScore.text = displayScore.ToString("N0");
            if (isNewBest)
            {
                endBestChip.color = UiKit.Accent;
                endBest.color = UiKit.Ink;
                endBest.text = previousBest.HasValue ? $"최고 기록 갱신  +{displayScore - previousBest.Value:N0}" : "첫 기록 저장";
            }
            else
            {
                endBestChip.color = UiKit.Panel;
                endBest.color = UiKit.Muted;
                endBest.text = $"최고 기록 {previousBest.GetValueOrDefault():N0}";
            }
            endCounts.text =
                $"Perfect {s.CountOf(Grade.Perfect)}   Great {s.CountOf(Grade.Great)}   Good {s.CountOf(Grade.Good)}   Miss {s.CountOf(Grade.Miss)}\n" +
                $"최대 콤보 {s.MaxCombo}";
            endOverlay.SetActive(true);
        }

        void Update()
        {
            // 판정 글자: 0.45초 동안 살짝 떠오르며 사라진다
            for (int i = labels.Count - 1; i >= 0; i--)
            {
                var l = labels[i];
                float k = (Time.unscaledTime - l.t0) / LabelLife;
                if (k >= 1f) { l.root.gameObject.SetActive(false); labelPool.Push(l); labels.RemoveAt(i); continue; }
                l.root.anchoredPosition = l.basePos + new Vector2(0, 10f * k);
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
                safe.anchorMin = new Vector2((inter.xMin - pixelRect.xMin) / pixelRect.width, (inter.yMin - pixelRect.yMin) / pixelRect.height);
                safe.anchorMax = new Vector2((inter.xMax - pixelRect.xMin) / pixelRect.width, (inter.yMax - pixelRect.yMin) / pixelRect.height);
                safe.offsetMin = safe.offsetMax = Vector2.zero;
            }
        }
    }
}
