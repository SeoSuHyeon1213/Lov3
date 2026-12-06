using System;
using System.Collections.Generic;
using Rhythm.Core;
using Rhythm.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>
    /// 결과 화면: 왼쪽 = 점수·기록·판정 총계·최대 콤보, 오른쪽 = 다음 판에 고칠 것(빠름·늦음 분포, 가장 많이 놓친 구간).
    /// 주 동작은 오른쪽 아래(엄지 자리) "다시 도전" — 같은 곡·난이도·모드. 보조: 곡 선택, 무작위 곡.
    /// 표본이 없으면(히트 0 → 분포 없음, Miss 0 → 놓친 구간 없음) 막대 대신 문장으로 알린다.
    /// </summary>
    public sealed class ResultScreen : MonoBehaviour
    {
        public struct Info
        {
            public string Caption;              // "EDM · 기본 · 어려움"
            public int Score;
            public int? PreviousBest;
            public bool IsNewBest, RecordSkipped;
            public int Perfect, Great, Good, Miss, MaxCombo, NoteCount;
            public RunReport Report;
            public PlayStyle Style;             // 타이밍 안내 문구(판정선 / 수축 링)
            public string GhostName;            // 고스트 대전이 아니면 null
            public int GhostScore;
            public bool GhostIsSample;
            public double SongStart, SongEnd;   // 놓친 위치 막대의 시간축(곡 시간)
            public bool CanPractice;            // 놓친 구간이 있으면 '이 구간 연습' 버튼(연습 판 결과에서는 쓰지 않음)
            public bool IsPractice;             // 구간 연습 판의 결과: 기록·승패 없음, 다시 연습 / 전체 판 다시
            public string FullRunLabel;         // 연습 결과의 전체 판 버튼 글자(같은 상대 대전 / 솔로)
            public PracticeComparison? Comparison; // 연습 결과: 같은 대상 노트의 원래 판 → 이번 연습 Miss(기준 = 원래 판)
        }

        public event Action RetryRequested, MenuRequested, RandomRequested, PracticeRequested, FullRunRequested;

        const float ColW = 372;
        GameObject root;
        RectTransform vsBox;
        Text vsOutcome, vsLine, vsSub;
        public RectTransform VersusBox => vsBox;
        public string VersusText => vsBox.gameObject.activeSelf ? $"{vsOutcome.text} | {vsLine.text} | {vsSub.text}" : "";
        Text caption, score, bestText, maxCombo, earlyLabel, exactLabel, lateLabel, timingNote, missTitle, missNote;
        Image bestChip;
        readonly Text[] tileValues = new Text[4];
        RectTransform splitBar, histogram, missBar;
        readonly List<GameObject> timingParts = new List<GameObject>(); // 표본이 없으면 숨김
        readonly List<GameObject> dynamic = new List<GameObject>();
        public Button RetryButton { get; private set; }
        Text retryLabel;
        public string RetryText => retryLabel.text;
        public Button MenuButton { get; private set; }
        public Button RandomButton { get; private set; }
        /// <summary>가장 많이 놓친 구간 연습(놓친 노트가 있을 때만 보임).</summary>
        public Button PracticeButton { get; private set; }
        /// <summary>연습 결과에서 같은 곡·난이도·모드(·같은 상대)의 전체 판을 다시 시작.</summary>
        public Button FullRunButton { get; private set; }
        Text fullRunLabel;
        public string FullRunText => fullRunLabel.text;
        public bool PracticeOffered => PracticeButton != null && PracticeButton.gameObject.activeSelf;
        public bool FullRunOffered => FullRunButton != null && FullRunButton.gameObject.activeSelf;
        public string BestChipText => bestText.text;
        public string MissNoteText => missNote.text;
        public string CaptionText => caption.text;
        public RectTransform Content { get; private set; }
        public bool IsOpen => root != null && root.activeSelf;

        public void Build(Transform canvas)
        {
            var bg = UiKit.Image(canvas, "ResultOverlay", UiKit.Scrim);
            bg.raycastTarget = true;
            bg.rectTransform.Stretch();
            root = bg.gameObject;
            Content = UiKit.Rect(root.transform, "Content").Stretch();

            var card = UiKit.PanelBox(Content, "Card").rectTransform
                .Place(new Vector2(0.5f, 0.5f), new Vector2(0, 30), new Vector2(820, 360));
            card.pivot = new Vector2(0.5f, 0.5f);

            caption = UiKit.Label(card, "Caption", "", UiKit.Body, UiKit.Muted, TextAnchor.UpperLeft, bold: true);
            caption.rectTransform.Place(new Vector2(0, 1), new Vector2(28, -22), new Vector2(380, 20));

            // ---- 왼쪽: 점수와 기록 ----
            score = UiKit.Label(card, "Score", "0", UiKit.Display + 4, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            score.rectTransform.Place(new Vector2(0, 1), new Vector2(26, -46), new Vector2(380, 56));
            bestChip = UiKit.Image(card, "BestChip", UiKit.Accent, rounded: true);
            bestChip.rectTransform.Place(new Vector2(0, 1), new Vector2(28, -110), new Vector2(250, 28));
            bestText = UiKit.Label(bestChip.transform, "Text", "", 13, UiKit.Ink, TextAnchor.MiddleCenter, bold: true);
            bestText.rectTransform.Stretch();

            string[] names = { "PERFECT", "GREAT", "GOOD", "MISS" };
            for (int i = 0; i < 4; i++)
            {
                var tile = UiKit.Image(card, "Tile_" + names[i], UiKit.Raised, rounded: true).rectTransform
                    .Place(new Vector2(0, 1), new Vector2(28 + i * 88, -158), new Vector2(80, 70));
                tileValues[i] = UiKit.Label(tile, "Value", "0", 24, i == 3 ? UiKit.Muted : UiKit.Text, TextAnchor.UpperCenter, bold: true);
                tileValues[i].rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -10), new Vector2(80, 30)).pivot = new Vector2(0.5f, 1);
                UiKit.Label(tile, "Name", names[i], 11, UiKit.Muted, TextAnchor.LowerCenter, bold: true)
                    .rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0, 10), new Vector2(80, 14)).pivot = new Vector2(0.5f, 0);
            }
            maxCombo = UiKit.Label(card, "MaxCombo", "", UiKit.Body, UiKit.Muted, TextAnchor.UpperLeft);
            maxCombo.rectTransform.Place(new Vector2(0, 1), new Vector2(28, -244), new Vector2(340, 20));

            // 고스트 대전 결과: 승패(글자+색) · 상대 점수 · 점수 차. 개인 최고 기록 칩과 따로 둔다.
            vsBox = UiKit.PanelBox(card, "Versus", UiKit.Raised).rectTransform.Place(new Vector2(0, 1), new Vector2(28, -276), new Vector2(344, 60));
            vsOutcome = UiKit.Label(vsBox, "Outcome", "", 24, UiKit.Text, TextAnchor.MiddleLeft, bold: true);
            vsOutcome.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(84, 32)).pivot = new Vector2(0, 0.5f);
            vsLine = UiKit.Label(vsBox, "Line", "", UiKit.Body, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            vsLine.rectTransform.Place(new Vector2(0, 1), new Vector2(100, -10), new Vector2(236, 20));
            vsSub = UiKit.Label(vsBox, "Sub", "", UiKit.Caption, UiKit.Muted, TextAnchor.UpperLeft);
            vsSub.rectTransform.Place(new Vector2(0, 1), new Vector2(100, -32), new Vector2(236, 18));
            vsBox.gameObject.SetActive(false);
            UiKit.Image(card, "Divider", UiKit.Line).rectTransform.Place(new Vector2(0, 1), new Vector2(410, -24), new Vector2(1, 312));

            // ---- 오른쪽: 타이밍 ----
            const float X = 428;
            UiKit.Label(card, "TimingTitle", "타이밍", UiKit.Heading, UiKit.Text, TextAnchor.UpperLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(X, -20), new Vector2(200, 22));
            splitBar = UiKit.Image(card, "Split", UiKit.Raised, rounded: true).rectTransform
                .Place(new Vector2(0, 1), new Vector2(X, -50), new Vector2(ColW, 12));
            earlyLabel = UiKit.Label(card, "Early", "", 13, UiKit.EarlyText, TextAnchor.UpperLeft, bold: true);
            earlyLabel.rectTransform.Place(new Vector2(0, 1), new Vector2(X, -66), new Vector2(140, 18));
            exactLabel = UiKit.Label(card, "Exact", "", 13, UiKit.Muted, TextAnchor.UpperCenter, bold: true);
            exactLabel.rectTransform.Place(new Vector2(0, 1), new Vector2(X + ColW / 2 - 70, -66), new Vector2(140, 18));
            lateLabel = UiKit.Label(card, "Late", "", 13, UiKit.LateText, TextAnchor.UpperRight, bold: true);
            lateLabel.rectTransform.Place(new Vector2(0, 1), new Vector2(X + ColW - 140, -66), new Vector2(140, 18));

            histogram = UiKit.Rect(card, "Histogram").Place(new Vector2(0, 1), new Vector2(X, -92), new Vector2(ColW, 54));
            timingParts.Add(UiKit.Label(card, "HistMin", "−130ms", 11, UiKit.Subtle, TextAnchor.UpperLeft).rectTransform.Place(new Vector2(0, 1), new Vector2(X, -148), new Vector2(80, 14)).gameObject);
            timingParts.Add(UiKit.Label(card, "HistZero", "0", 11, UiKit.Subtle, TextAnchor.UpperCenter).rectTransform.Place(new Vector2(0, 1), new Vector2(X + ColW / 2 - 20, -148), new Vector2(40, 14)).gameObject);
            timingParts.Add(UiKit.Label(card, "HistMax", "+130ms", 11, UiKit.Subtle, TextAnchor.UpperRight).rectTransform.Place(new Vector2(0, 1), new Vector2(X + ColW - 80, -148), new Vector2(80, 14)).gameObject);
            timingParts.Add(splitBar.gameObject);
            timingParts.Add(histogram.gameObject);
            timingNote = UiKit.Label(card, "TimingNote", "", 13, UiKit.Text, TextAnchor.UpperLeft);
            timingNote.rectTransform.Place(new Vector2(0, 1), new Vector2(X, -170), new Vector2(ColW, 36));

            missTitle = UiKit.Label(card, "MissTitle", "가장 많이 놓친 구간", UiKit.Heading, UiKit.Text, TextAnchor.UpperLeft, bold: true);
            missTitle.rectTransform.Place(new Vector2(0, 1), new Vector2(X, -222), new Vector2(ColW, 22));
            missBar = UiKit.Image(card, "MissBar", UiKit.Raised, rounded: true).rectTransform
                .Place(new Vector2(0, 1), new Vector2(X, -254), new Vector2(ColW, 10));
            missNote = UiKit.Label(card, "MissNote", "", 13, UiKit.Text, TextAnchor.UpperLeft);
            missNote.rectTransform.Place(new Vector2(0, 1), new Vector2(X, -274), new Vector2(ColW, 40));
            // 놓친 구간 바로 아래(카드 안): 그 구간만 연습
            PracticeButton = UiKit.Button(card, "Practice", "이 구간 연습  (P)", UiKit.ButtonKind.Secondary, new Vector2(176, 34), () => PracticeRequested?.Invoke(), 14);
            ((RectTransform)PracticeButton.transform).Place(new Vector2(0, 1), new Vector2(X + ColW - 176, -318), new Vector2(176, 34));
            PracticeButton.gameObject.SetActive(false);

            // ---- 동작: 다시 도전(주), 곡 선택, 무작위 곡 ----
            RetryButton = UiKit.Button(Content, "Retry", "다시 도전  (R)", UiKit.ButtonKind.Primary, new Vector2(230, 60), () => RetryRequested?.Invoke(), 18);
            ((RectTransform)RetryButton.transform).Place(new Vector2(1, 0), new Vector2(-28, 22), new Vector2(230, 60));
            retryLabel = RetryButton.GetComponentInChildren<Text>();
            MenuButton = UiKit.Button(Content, "Menu", "곡 선택  (M)", UiKit.ButtonKind.Secondary, new Vector2(170, UiKit.SecondaryH), () => MenuRequested?.Invoke());
            ((RectTransform)MenuButton.transform).Place(new Vector2(1, 0), new Vector2(-274, 28), new Vector2(170, UiKit.SecondaryH));
            RandomButton = UiKit.Button(Content, "Random", "무작위 곡  (N)", UiKit.ButtonKind.Ghost, new Vector2(150, UiKit.GhostH), () => RandomRequested?.Invoke());
            ((RectTransform)RandomButton.transform).Place(new Vector2(0, 0), new Vector2(28, 30), new Vector2(150, UiKit.GhostH));
            // 연습 결과에서만: 원래 판(같은 곡·난이도·모드, 대전이면 같은 상대)으로 복귀
            FullRunButton = UiKit.Button(Content, "FullRun", "전체 판 다시  (F)", UiKit.ButtonKind.Secondary, new Vector2(230, UiKit.SecondaryH), () => FullRunRequested?.Invoke());
            ((RectTransform)FullRunButton.transform).Place(new Vector2(1, 0), new Vector2(-458, 28), new Vector2(230, UiKit.SecondaryH));
            fullRunLabel = FullRunButton.GetComponentInChildren<Text>();
            FullRunButton.gameObject.SetActive(false);

            root.SetActive(false);
        }

        public void Show(Info info)
        {
            foreach (var g in dynamic) { if (Application.isPlaying) Destroy(g); else DestroyImmediate(g); } // 편집 모드 검사에서도
            dynamic.Clear();

            caption.text = info.Caption;
            score.text = info.Score.ToString("N0");
            if (info.IsPractice)
            {
                bestChip.color = UiKit.Raised; bestText.color = UiKit.Text;
                bestText.text = "구간 연습 · 기록·승패 저장 안 함";
            }
            else if (info.RecordSkipped)
            {
                bestChip.color = UiKit.Raised; bestText.color = UiKit.Muted;
                bestText.text = "테스트 입력 · 기록 저장 안 함";
            }
            else if (info.IsNewBest)
            {
                bestChip.color = UiKit.Accent; bestText.color = UiKit.Ink;
                bestText.text = info.PreviousBest.HasValue ? $"최고 기록 갱신  +{info.Score - info.PreviousBest.Value:N0}" : "첫 기록 저장";
            }
            else
            {
                bestChip.color = UiKit.Raised; bestText.color = UiKit.Muted;
                bestText.text = $"최고 기록 {info.PreviousBest.GetValueOrDefault():N0}";
            }
            tileValues[0].text = info.Perfect.ToString();
            tileValues[1].text = info.Great.ToString();
            tileValues[2].text = info.Good.ToString();
            tileValues[3].text = info.Miss.ToString();
            bool versus = !string.IsNullOrEmpty(info.GhostName);
            bool compare = info.IsPractice && info.Comparison.HasValue;
            vsBox.gameObject.SetActive(versus || compare); // 연습 판은 상대가 없어 같은 자리에 Miss 비교를 둔다
            if (compare)
            {
                var c = info.Comparison.Value;
                vsOutcome.text = CompareWord(c);
                vsOutcome.color = c.Change < 0 ? UiKit.Accent : c.Change > 0 ? UiKit.LateText : UiKit.Text;
                vsLine.text = $"Miss {c.OriginalMisses} → {c.PracticeMisses}  (원래 판 → 이번)";
                vsSub.text = $"같은 노트 {c.Targets}개 · " + (c.Change < 0 ? $"{-c.Change}개 줄임" : c.Change > 0 ? $"{c.Change}개 늘어남" : "변화 없음");
            }
            else if (versus)
            {
                var o = Versus.Outcome(info.Score, info.GhostScore);
                vsOutcome.text = o == VersusOutcome.Win ? "승리" : o == VersusOutcome.Lose ? "패배" : "무승부";
                vsOutcome.color = o == VersusOutcome.Win ? UiKit.Accent : o == VersusOutcome.Lose ? UiKit.LateText : UiKit.Text;
                vsLine.text = $"VS {info.GhostName} {info.GhostScore:N0} · {Versus.DiffText(info.Score - info.GhostScore)}";
                vsSub.text = info.GhostIsSample ? "샘플 고스트 · 개인 기록과 따로 비교" : "고스트 · 개인 기록과 따로 비교";
            }
            retryLabel.text = info.IsPractice ? "이 구간 다시 연습  (R)" : versus ? "같은 상대와 다시 도전  (R)" : "다시 도전  (R)";
            FullRunButton.gameObject.SetActive(info.IsPractice);
            fullRunLabel.text = string.IsNullOrEmpty(info.FullRunLabel) ? "전체 판 다시  (F)" : info.FullRunLabel;
            PracticeButton.gameObject.SetActive(!info.IsPractice && info.CanPractice && info.Report != null && info.Report.MostMissed.HasValue);
            missTitle.text = info.IsPractice ? "이번 연습에서 놓친 노트" : "가장 많이 놓친 구간";
            maxCombo.text = $"최대 콤보 {info.MaxCombo} / {info.NoteCount}" + (info.Miss == 0 && info.NoteCount > 0 ? "  · 풀 콤보" : "");

            var r = info.Report;
            bool sample = r != null && r.HasTimingSample;
            foreach (var g in timingParts) g.SetActive(sample);
            // 표본이 없으면 안내문을 제목 바로 아래로 올린다
            timingNote.rectTransform.anchoredPosition = new Vector2(timingNote.rectTransform.anchoredPosition.x, sample ? -170 : -54);
            if (sample)
            {
                float total = r.Hits;
                Segment(splitBar, 0, r.Early / total, UiKit.EarlyText);
                Segment(splitBar, r.Early / total, (r.Early + r.Exact) / total, UiKit.Text);
                Segment(splitBar, (r.Early + r.Exact) / total, 1, UiKit.LateText);
                earlyLabel.text = $"빠름 {r.Early}";
                exactLabel.text = r.Exact > 0 ? $"정확 {r.Exact}" : "";
                lateLabel.text = $"늦음 {r.Late}";
                DrawHistogram(r);
                timingNote.text = $"평균 {JudgeText.Signed(r.MeanDelta)} · 중앙값 {JudgeText.Signed(r.MedianDelta)}  ({r.Hits}개 히트)\n" + Advice(r, info.Style);
            }
            else
            {
                earlyLabel.text = exactLabel.text = lateLabel.text = "";
                timingNote.text = "히트한 노트가 없어 빠름·늦음을 계산할 수 없습니다.";
            }

            if (r != null && r.MostMissed.HasValue)
            {
                var w = r.MostMissed.Value;
                double len = Math.Max(1e-3, info.SongEnd - info.SongStart);
                foreach (var t in r.MissTimes)
                {
                    float x = Mathf.Clamp01((float)((t - info.SongStart) / len));
                    var tick = UiKit.Image(missBar, "Miss", UiKit.Subtle);
                    tick.rectTransform.anchorMin = tick.rectTransform.anchorMax = new Vector2(x, 0.5f);
                    tick.rectTransform.sizeDelta = new Vector2(2, 10);
                    dynamic.Add(tick.gameObject);
                }
                float a = Mathf.Clamp01((float)((w.Start - info.SongStart) / len)), b = Mathf.Clamp01((float)((w.End - info.SongStart) / len));
                var band = UiKit.Image(missBar, "Worst", UiKit.LateText, rounded: true).rectTransform;
                band.anchorMin = new Vector2(a, 0.5f); band.anchorMax = new Vector2(b, 0.5f);
                band.sizeDelta = new Vector2(8, 14);
                dynamic.Add(band.gameObject);
                string where = string.IsNullOrEmpty(w.Section) ? "" : $"{w.Section} ";
                missNote.text = $"{where}{UiKit.Clock(w.Start - info.SongStart)}–{UiKit.Clock(w.End - info.SongStart)} 사이 Miss {w.Misses}개 (그 구간 노트 {w.Notes}개)";
            }
            else missNote.text = info.NoteCount > 0 ? "놓친 노트가 없습니다." : "판정한 노트가 없습니다.";
            // 연습: 놓친 노트가 있으면 둘째 줄(카드 안 여유 자리)에 원래 판과의 노트별 비교
            if (info.IsPractice && info.Comparison.HasValue && info.Comparison.Value.PracticeMisses > 0)
            {
                var c = info.Comparison.Value;
                missNote.text += $"\n다시 놓침 {c.StillMissed} · 새로 놓침 {c.NewlyMissed} (원래 판에서 친 노트)";
            }

            root.SetActive(true);
        }

        /// <summary>원래 판 → 이번 연습 Miss 변화 한 단어: 개선 / 악화 / 동일.</summary>
        public static string CompareWord(PracticeComparison c) => c.Change < 0 ? "개선" : c.Change > 0 ? "악화" : "동일";

        /// <summary>
        /// 타이밍 안내. 기본 모드는 판정선, 서클 모드는 수축 링(판정 시각에 원 테두리와 겹침)을 기준으로 말한다.
        /// 음악과 채보를 맞추는 게임이므로 "소리보다 화면을 보라"는 식의 문구는 쓰지 않는다.
        /// </summary>
        public static string Advice(RunReport r, PlayStyle style)
        {
            if (r.Hits < 8) return "표본이 적어 경향을 판단하지 않습니다.";
            double m = r.MedianDelta * 1000;
            if (m >= 25) return "대체로 늦게 칩니다. 설정의 싱크 보정을 측정해 보세요.";
            if (m <= -25) return "대체로 빠르게 칩니다. 설정의 싱크 보정을 측정해 보세요.";
            bool circle = style == PlayStyle.Circle;
            if (r.Late >= 2 * Math.Max(1, r.Early))
                return circle ? "조금 늦게 치는 편입니다. 수축 링이 원에 겹치는 박자에 쳐 보세요."
                              : "조금 늦게 치는 편입니다. 노트가 판정선에 닿는 박자에 쳐 보세요.";
            if (r.Early >= 2 * Math.Max(1, r.Late))
                return circle ? "조금 빠르게 치는 편입니다. 수축 링이 원에 겹칠 때까지 기다려 보세요."
                              : "조금 빠르게 치는 편입니다. 노트가 판정선에 닿을 때까지 기다려 보세요.";
            return "빠름·늦음이 고르게 섞였습니다.";
        }

        void Segment(RectTransform bar, float from, float to, Color c)
        {
            if (to - from <= 0) return;
            var seg = UiKit.Image(bar, "Seg", c).rectTransform;
            seg.anchorMin = new Vector2(from, 0); seg.anchorMax = new Vector2(to, 1);
            seg.offsetMin = seg.offsetMax = Vector2.zero;
            dynamic.Add(seg.gameObject);
        }

        void DrawHistogram(RunReport r)
        {
            int max = 1; foreach (var v in r.Histogram) max = Math.Max(max, v);
            int n = r.Histogram.Length, mid = n / 2;
            float w = ColW / n;
            for (int i = 0; i < n; i++)
            {
                float h = r.Histogram[i] == 0 ? 2 : Mathf.Max(4, 54f * r.Histogram[i] / max);
                Color c = i < mid ? UiKit.EarlyText : i > mid ? UiKit.LateText : UiKit.Text;
                if (r.Histogram[i] == 0) c = UiKit.Line;
                var bar = UiKit.Image(histogram, "Bin", c).rectTransform.Place(new Vector2(0, 0), new Vector2(i * w + 2, 0), new Vector2(w - 4, h));
                dynamic.Add(bar.gameObject);
            }
            var zero = UiKit.Image(histogram, "Zero", UiKit.Muted).rectTransform.Place(new Vector2(0.5f, 0), Vector2.zero, new Vector2(1, 58));
            zero.pivot = new Vector2(0.5f, 0);
            dynamic.Add(zero.gameObject);
        }

        public void Hide() { if (root != null) root.SetActive(false); }
    }
}
