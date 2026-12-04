using System;
using System.Collections.Generic;
using Rhythm.Core;
using Rhythm.Gameplay;
using Rhythm.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>
    /// 설정 화면(모드 선택에서 진입): 싱크 보정과 터치 효과음.
    ///
    /// 보기 3가지(한 카드 안에서 바뀐다)
    ///   설정   — 현재 입력 오프셋, −5/+5ms 미세 조정, 클릭 트랙으로 측정, 초기화, 효과음 켜기/끄기, 닫기
    ///   측정 중 — 안내문, 준비 박/탭 수, 취소 버튼만(박을 눈으로 보여 주지 않는다: 소리만 듣고 치게)
    ///   결과   — 측정값·흩어짐·탭 수, 탭 오차 분포(−150~+150ms 띠), 적용/다시 측정/취소
    /// 이 클래스는 표시만 한다. 측정과 저장은 PlayController가 한다.
    /// </summary>
    public sealed class SettingsPanel : MonoBehaviour
    {
        public event Action CloseRequested, MeasureRequested, ResetRequested, HitSoundToggled, ApplyRequested, CancelRequested;
        public event Action<int> NudgeRequested;

        const float StripHalfMs = 150f;
        const float StripWidth = 440f;

        GameObject root, settingsView, measureView, resultView;
        Text offsetValue, hitSoundValue, measureStatus, measureHint, resultValue, resultDetail;
        Image hitSoundChip;
        Button applyButton;
        RectTransform cancelRect, strip;
        Camera cam;
        readonly List<Image> marks = new List<Image>();

        public bool IsOpen => root.activeSelf;
        public bool IsMeasuring => root.activeSelf && measureView.activeSelf;

        public void Build(Transform canvas, Camera camera)
        {
            cam = camera;
            var bg = UiKit.Image(canvas, "SettingsOverlay", new Color(0.04f, 0.03f, 0.07f, 0.94f));
            bg.raycastTarget = true;
            bg.rectTransform.Stretch();
            root = bg.gameObject;

            var card = UiKit.Image(root.transform, "Card", SpriteFactory.Hex("#1e1b2a"), rounded: true).rectTransform
                .Place(new Vector2(0.5f, 0.5f), new Vector2(0, 0), new Vector2(560, 430));
            card.pivot = new Vector2(0.5f, 0.5f);

            BuildSettings(card);
            BuildMeasure(card);
            BuildResult(card);
            root.SetActive(false);
        }

        // ---------- 구성 ----------

        void BuildSettings(RectTransform card)
        {
            settingsView = UiKit.Rect(card, "Settings").Stretch().gameObject;
            var v = settingsView.transform;
            Title(v, "설정");

            Caption(v, "싱크 보정 (입력 오프셋)", -82);
            offsetValue = UiKit.Label(v, "OffsetValue", "0ms", 30, UiKit.Text, TextAnchor.MiddleRight, bold: true);
            offsetValue.rectTransform.Place(new Vector2(1, 1), new Vector2(-32, -74), new Vector2(200, 40));
            UiKit.Label(v, "OffsetHelp", "탭이 늦게 인식되면 +, 빠르면 −. 판정에만 적용되고 노트 표시와 음악은 그대로입니다.", 12, UiKit.Muted, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(32, -118), new Vector2(500, 18));

            Btn(v, "Minus5", "−5ms", UiKit.Panel, UiKit.Text, new Vector2(32, -150), new Vector2(88, 48), () => NudgeRequested?.Invoke(-5));
            Btn(v, "Measure", "클릭 트랙으로 측정", UiKit.Accent, UiKit.Ink, new Vector2(132, -150), new Vector2(200, 48), () => MeasureRequested?.Invoke());
            Btn(v, "Plus5", "+5ms", UiKit.Panel, UiKit.Text, new Vector2(344, -150), new Vector2(88, 48), () => NudgeRequested?.Invoke(5));
            Btn(v, "Reset", "초기화", UiKit.Panel, UiKit.Muted, new Vector2(444, -150), new Vector2(84, 48), () => ResetRequested?.Invoke());

            Divider(v, -226);
            Caption(v, "터치 효과음", -252);
            UiKit.Label(v, "HitHelp", "플레이 중 탭할 때 짧은 틱 소리. 음악과 따로 재생됩니다.", 12, UiKit.Muted, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(32, -280), new Vector2(380, 18));
            var hit = Btn(v, "HitSound", null, UiKit.Accent, UiKit.Ink, new Vector2(-32, -246), new Vector2(120, 44), () => HitSoundToggled?.Invoke(), anchorRight: true);
            hitSoundChip = hit.GetComponent<Image>();
            hitSoundValue = UiKit.Label(hit.transform, "Label", "켜짐", 16, UiKit.Ink, TextAnchor.MiddleCenter, bold: true);
            hitSoundValue.rectTransform.Stretch();

            Divider(v, -322);
            Btn(v, "Close", "닫기 (Esc)", UiKit.Panel, UiKit.Text, new Vector2(-32, -350), new Vector2(160, 52), () => CloseRequested?.Invoke(), anchorRight: true);
            UiKit.Label(v, "Keys", "키보드: C 측정 · H 효과음 · Esc 닫기", 12, UiKit.PanelLine, TextAnchor.MiddleLeft)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(32, -364), new Vector2(300, 24));
        }

        void BuildMeasure(RectTransform card)
        {
            measureView = UiKit.Rect(card, "Measure").Stretch().gameObject;
            var v = measureView.transform;
            Title(v, "싱크 보정 측정");
            measureHint = UiKit.Label(v, "Hint", "", 14, UiKit.Muted, TextAnchor.UpperCenter);
            measureHint.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -80), new Vector2(500, 44)).pivot = new Vector2(0.5f, 1);
            measureStatus = UiKit.Label(v, "Status", "", 40, UiKit.Text, TextAnchor.MiddleCenter, bold: true);
            measureStatus.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0, -6), new Vector2(500, 60)).pivot = new Vector2(0.5f, 0.5f);
            var cancel = Btn(v, "Cancel", "취소 (Esc)", UiKit.Panel, UiKit.Text, new Vector2(0, 28), new Vector2(160, 52), () => CancelRequested?.Invoke(), anchorBottom: true);
            cancelRect = (RectTransform)cancel.transform;
        }

        void BuildResult(RectTransform card)
        {
            resultView = UiKit.Rect(card, "Result").Stretch().gameObject;
            var v = resultView.transform;
            Title(v, "측정 결과");
            resultValue = UiKit.Label(v, "Value", "", 36, UiKit.Text, TextAnchor.MiddleCenter, bold: true);
            resultValue.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -78), new Vector2(500, 46)).pivot = new Vector2(0.5f, 1);
            resultDetail = UiKit.Label(v, "Detail", "", 13, UiKit.Muted, TextAnchor.UpperCenter);
            resultDetail.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -130), new Vector2(520, 40)).pivot = new Vector2(0.5f, 1);

            // 탭 오차 분포 띠: 가운데 = 클릭, 왼쪽 = 빠름, 오른쪽 = 늦음
            strip = UiKit.Image(v, "Strip", UiKit.Panel, rounded: true).rectTransform
                .Place(new Vector2(0.5f, 1), new Vector2(0, -196), new Vector2(StripWidth, 44));
            strip.pivot = new Vector2(0.5f, 1);
            UiKit.Image(strip, "Center", UiKit.Text).rectTransform.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(2, 44)).pivot = new Vector2(0.5f, 0.5f);
            UiKit.Label(strip, "Early", $"빠름 −{StripHalfMs:0}ms", 11, UiKit.EarlyText, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 0), new Vector2(0, -18), new Vector2(120, 14));
            UiKit.Label(strip, "Late", $"늦음 +{StripHalfMs:0}ms", 11, UiKit.LateText, TextAnchor.UpperRight)
                .rectTransform.Place(new Vector2(1, 0), new Vector2(0, -18), new Vector2(120, 14));

            applyButton = Btn(v, "Apply", "적용 (Enter)", UiKit.Accent, UiKit.Ink, new Vector2(-32, 28), new Vector2(150, 52), () => ApplyRequested?.Invoke(), anchorRight: true, anchorBottom: true);
            Btn(v, "Retry", "다시 측정 (C)", UiKit.Panel, UiKit.Text, new Vector2(-194, 28), new Vector2(140, 52), () => MeasureRequested?.Invoke(), anchorRight: true, anchorBottom: true);
            Btn(v, "Back", "취소", UiKit.Panel, UiKit.Muted, new Vector2(32, 28), new Vector2(110, 52), () => CancelRequested?.Invoke(), anchorBottom: true);
        }

        static void Title(Transform parent, string text)
            => UiKit.Label(parent, "Title", text, 24, UiKit.Text, TextAnchor.UpperLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(32, -26), new Vector2(400, 32));

        static void Caption(Transform parent, string text, float y)
            => UiKit.Label(parent, "Caption_" + text, text, 16, UiKit.Text, TextAnchor.MiddleLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(32, y + 10), new Vector2(300, 24));

        static void Divider(Transform parent, float y)
            => UiKit.Image(parent, "Divider", UiKit.PanelLine).rectTransform
                .Place(new Vector2(0.5f, 1), new Vector2(0, y), new Vector2(496, 1)).pivot = new Vector2(0.5f, 1);

        static Button Btn(Transform parent, string name, string text, Color bg, Color fg, Vector2 pos, Vector2 size, Action onClick,
                          bool anchorRight = false, bool anchorBottom = false)
        {
            var b = UiKit.Button(parent, name, text, bg, fg, size, 15, onClick);
            var anchor = new Vector2(anchorRight ? 1 : 0, anchorBottom ? 0 : 1);
            if (!anchorRight && anchorBottom && pos.x == 0) anchor.x = 0.5f;
            ((RectTransform)b.transform).Place(anchor, pos, size);
            return b;
        }

        // ---------- 표시 ----------

        public void ShowSettings(int offsetMs, bool hitSoundOn)
        {
            root.SetActive(true);
            settingsView.SetActive(true); measureView.SetActive(false); resultView.SetActive(false);
            offsetValue.text = PlaySettings.Format(offsetMs);
            hitSoundValue.text = hitSoundOn ? "켜짐" : "꺼짐";
            hitSoundValue.color = hitSoundOn ? UiKit.Ink : UiKit.Muted;
            hitSoundChip.color = hitSoundOn ? UiKit.Accent : UiKit.Panel;
        }

        public void ShowMeasuring(int measuredClicks, int countIn)
        {
            root.SetActive(true);
            settingsView.SetActive(false); measureView.SetActive(true); resultView.SetActive(false);
            measureHint.text = $"딸깍 소리에 맞춰 화면 아무 곳이나 탭하세요 (키보드 Space도 됩니다).\n처음 {countIn}번은 준비 박, 이어서 {measuredClicks}번을 잽니다. 화면은 보지 않아도 됩니다.";
            measureStatus.text = "";
        }

        /// <summary>측정 중 상태 글자: 준비 박 남은 수 또는 탭 수.</summary>
        public void SetMeasureStatus(string text) => measureStatus.text = text;

        public void ShowResult(SyncEstimate e, IReadOnlyList<double> errors, int currentOffsetMs)
        {
            root.SetActive(true);
            settingsView.SetActive(false); measureView.SetActive(false); resultView.SetActive(true);
            int ms = (int)Math.Round(e.Offset * 1000);
            resultValue.text = e.Count > 0 ? PlaySettings.Format(ms) : "탭 없음";
            resultValue.color = e.Reliable ? UiKit.Text : UiKit.Muted;
            string verdict = e.Count == 0 ? "탭이 들어오지 않았습니다. 다시 측정해 주세요."
                : !e.Reliable && e.Count < SyncCalibration.MinTaps ? $"탭이 {e.Count}번이라 부족합니다({SyncCalibration.MinTaps}번 이상 필요). 다시 측정해 주세요."
                : !e.Reliable ? $"흩어짐 ±{e.Spread * 1000:0}ms로 커서 적용하지 않습니다(±{SyncCalibration.MaxSpread * 1000:0}ms 이하 필요)."
                : $"적용하면 입력 오프셋이 {PlaySettings.Format(currentOffsetMs)} → {PlaySettings.Format(ms)}로 바뀝니다.";
            resultDetail.text = $"탭 {e.Count}번 · 흩어짐 ±{e.Spread * 1000:0}ms (사분위 범위의 절반)\n{verdict}";
            applyButton.interactable = e.Reliable;
            applyButton.GetComponent<Image>().color = e.Reliable ? UiKit.Accent : UiKit.Panel;

            foreach (var m in marks) Destroy(m.gameObject);
            marks.Clear();
            foreach (var err in errors)
            {
                float x = Mathf.Clamp((float)(err * 1000) / StripHalfMs, -1f, 1f) * (StripWidth / 2 - 4);
                var m = UiKit.Image(strip, "Tap", err < 0 ? UiKit.EarlyText : UiKit.LateText, rounded: true);
                m.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(x, 0), new Vector2(6, 28)).pivot = new Vector2(0.5f, 0.5f);
                var c = m.color; c.a = 0.7f; m.color = c;
                marks.Add(m);
            }
            if (e.Count > 0)
            {
                float x = Mathf.Clamp((float)(e.Offset * 1000) / StripHalfMs, -1f, 1f) * (StripWidth / 2 - 4);
                var med = UiKit.Image(strip, "Median", UiKit.Accent);
                med.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(x, 0), new Vector2(3, 44)).pivot = new Vector2(0.5f, 0.5f);
                marks.Add(med);
            }
        }

        public void Hide() => root.SetActive(false);

        /// <summary>측정 중 취소 버튼 위를 누른 입력은 탭으로 세지 않는다.</summary>
        public bool IsOverCancel(Vector2 screenPos)
            => IsMeasuring && RectTransformUtility.RectangleContainsScreenPoint(cancelRect, screenPos, cam);
    }
}
