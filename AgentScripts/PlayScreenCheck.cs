using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.UI;
// 2단계 검수(Play Mode): 기본/서클 × 전체 화면/16:9.
// 각 판: 대표곡 어려움 시작 → 합성 입력(위치 오차 포함) → 일시정지/재개 → 후렴 진입 후 캡처 → 조기 종료.
// 확인: 판정선·노트 보이는 시간, 터치 판정 폭, 입력 영역에 UI 없음, 콤보 위치, 판정 글자가 다음 노트 길을 가리지 않음,
//       후렴 조명이 플레이필드 바깥에만 있음, 일시정지 중 시계 멈춤·재개 후 판정 정상.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var stage = Object.FindAnyObjectByType<StageView>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();

async System.Threading.Tasks.Task RealWait(double sec)
{
    double t0 = Time.realtimeSinceStartupAsDouble;
    await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + sec, 20000);
}
async System.Threading.Tasks.Task Shot(string path) { await RealWait(0.05); ScreenCapture.CaptureScreenshot(path); await RealWait(0.35); }
string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
Rect ScreenRect(RectTransform rt)
{
    var c = new Vector3[4]; rt.GetWorldCorners(c);
    var a = RectTransformUtility.WorldToScreenPoint(cam, c[0]); var b = RectTransformUtility.WorldToScreenPoint(cam, c[2]);
    return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
}
Vector2 ScreenToWorld(Vector2 s) => cam.ScreenToWorldPoint(new Vector3(s.x, s.y, -cam.transform.position.z));
int UiHitsAt(Vector2 sp)
{
    var hits = new List<RaycastResult>();
    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = sp }, hits);
    return hits.Count;
}

await Wait.Until(() => Time.frameCount > 15, 10000);
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
var progressBar = (RectTransform)typeof(PlayHud).GetField("progressBar", F).GetValue(hud);
double[] deltas = { 0.0, 0.062, -0.058, 0.004, 0.101, -0.097, -0.012, 0.019 };

foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(mode == ScreenMode.FullScreen ? "full" : "16x9")}";
    pc.OpenModeMenu();
    if (Mode() != mode) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
    pc.SelectStyle(style);
    pc.StartFeatured("어려움");
    await Wait.Until(() => State() == "Playing", 3000);
    await RealWait(0.5);
    float chorusAtStart = stage.ChorusLevel; // 시작 직후(후렴 전, 카운트인)
    var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
    var line = new List<string>();
    line.Add($"[{tag}] 뷰포트 {cam.pixelRect.width:0}×{cam.pixelRect.height:0}, 직교 {cam.orthographicSize}, 판정선 화면 높이 {(cam.WorldToScreenPoint(new Vector3(0, PlayfieldLayout.LineY, 0)).y - cam.pixelRect.y) / cam.pixelRect.height:0.000}, " +
             $"노트 보이는 시간 {(style == PlayStyle.Lane ? PlayfieldLayout.ApproachTime * (PlayfieldLayout.OrthoSize - PlayfieldLayout.LineY) / (PlayfieldLayout.SpawnY - PlayfieldLayout.LineY) : CircleLayout.ApproachTime):0.000}s");

    // 입력 영역(판정선 근처·플레이필드 아래 70%)에 UI가 레이캐스트를 받지 않는지
    int blocked = 0, probes = 0;
    for (float nx = -0.95f; nx <= 0.951f; nx += 0.19f)
        for (float wy = -4.6f; wy <= 2.0f; wy += 0.6f)
        {
            probes++;
            var sp = (Vector2)cam.WorldToScreenPoint(new Vector3(PlayfieldLayout.NormToWorldX(nx), wy, 0));
            if (UiHitsAt(sp) > 0) blocked++;
        }
    line.Add($"  입력 영역 UI 레이캐스트 {blocked}/{probes}");

    // 콤보: 진행 막대·후렴 이름 아래
    var bar = ScreenRect(progressBar);
    var secLabel = progressBar.GetComponentsInChildren<RectTransform>().Where(r => r.name.EndsWith("_Label")).Select(ScreenRect).ToList();
    float barBottom = Mathf.Min(bar.yMin, secLabel.Count > 0 ? secLabel.Min(r => r.yMin) : bar.yMin);

    int labelChecks = 0, labelBad = 0, judged = 0, hits = 0, pausedOk = 0;
    double comboTop = 0; string comboText = "";
    bool shotTaken = false, paused = false;
    float chorusBefore = -1, chorusIn = -1; int lightsInside = 0, lightCount = 0;
    double chorusStart = chart.Sections.First(s => s.IsChorus).Start;
    int stopAt = chart.Taps.ToList().FindIndex(n => n.Time > chorusStart + 6.0);
    int touchOffsetHits = 0, touchOffsetTotal = 0;
    float maxFrameMs = 0;
    for (int i = 0; i < stopAt; i++)
    {
        double target = chart.Taps[i].Time + deltas[i % deltas.Length] + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target, 60000);
        Vector2 sp;
        bool offset = i % 3 == 1;
        if (style == PlayStyle.Circle)
        {
            var w = circles.WorldOf(i);
            if (offset) w += new Vector2(CircleLayout.Radius * 0.9f, 0); // 원 가장자리 근처 터치
            sp = cam.WorldToScreenPoint(new Vector3(w.x, w.y, 0));
        }
        else
        {
            float nx = chart.Taps[i].X + (offset ? (i % 2 == 0 ? 0.17f : -0.17f) : 0f); // 허용폭 0.22 안쪽 어긋남
            sp = cam.WorldToScreenPoint(new Vector3(PlayfieldLayout.NormToWorldX(nx), PlayfieldLayout.LineY - 0.4f, 0));
        }
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = sp, FingerId = i % 2 });
        maxFrameMs = Mathf.Max(maxFrameMs, Time.unscaledDeltaTime * 1000f);
        await Wait.Until(() => Time.frameCount % 1 == 0, 500);
        await RealWait(0.02);

        // 판정 글자 검사
        var next = i + 1 < chart.Taps.Count ? i + 1 : -1;
        foreach (var l in hud.LiveJudgementLabels.ToList())
        {
            if (!l.gameObject.activeInHierarchy) continue;
            var r = ScreenRect(l);
            var c = ScreenToWorld(r.center);
            labelChecks++;
            if (style == PlayStyle.Lane)
            {
                float lineScreen = cam.WorldToScreenPoint(new Vector3(0, PlayfieldLayout.LineY, 0)).y;
                if (r.yMax > lineScreen) labelBad++;
            }
            else if (next >= 0)
            {
                // 가장 최근 친 원(i)과 다음 원(i+1) 사이 길·다음 원
                if (l == hud.LiveJudgementLabels.Last() &&
                    JudgeLabelPlacement.LabelHitsPath(c, Vector2.Lerp(circles.WorldOf(i), circles.WorldOf(next), 0.5f), circles.WorldOf(next), CircleLayout.Radius * 0.98f)) labelBad++;
            }
        }
        if (offset) { touchOffsetTotal++; }

        // 콤보 자리
        if (hud.ComboText.text != "" && comboText == "")
        {
            var cr = ScreenRect((RectTransform)hud.ComboText.transform);
            comboTop = cr.yMax; comboText = $"콤보 위 {cr.yMax:0} < 진행 막대·구간 이름 아래 {barBottom:0}: {cr.yMax <= barBottom + 0.5f}";
        }

        // 후렴 전: 조명 꺼짐
        if (clock.Now < chorusStart - 0.5 && chorusBefore < 0 && i > 3) chorusBefore = stage.ChorusLevel;

        // 일시정지/재개(후렴 전 한 번): 시계가 멈추고, 재개 후 1초 되감기
        if (!paused && i == 6)
        {
            paused = true;
            var pauseBtn = hud.PauseButton.GetComponent<Button>();
            ExecuteEvents.Execute(pauseBtn.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            double tp = clock.Now;
            await RealWait(0.6);
            bool stopped = State() == "Paused" && System.Math.Abs(clock.Now - tp) < 0.02 && hud.PauseOpen;
            await Shot($"Screenshots/play_{tag}_pause.png");
            typeof(PlayController).GetMethod("Resume", F).Invoke(pc, null);
            await RealWait(0.05);
            bool rewound = State() == "Playing" && clock.Now < tp - 0.8;
            line.Add($"  일시정지: 시계 멈춤 {stopped}, 재개 후 되감기 {tp - clock.Now:0.00}s ({rewound})");
            if (stopped && rewound) pausedOk = 1;
        }

        if (chart.Taps[i].Time > chorusStart + 0.6 && !shotTaken)
        {
            shotTaken = true;
            chorusIn = stage.ChorusLevel;
            foreach (var sr in stage.StageLights)
            {
                lightCount++;
                var b = sr.bounds;
                if (b.max.x > -PlayfieldLayout.HalfWidth && b.min.x < PlayfieldLayout.HalfWidth) lightsInside++;
            }
            // 프레임 끝 캡처(기다리지 않음): 0.4초 기다리면 그사이 0.2초 간격 노트(어려움 개편 후)의 입력이 Miss 확정 뒤에 들어간다
            ScreenCapture.CaptureScreenshot($"Screenshots/play_{tag}_chorus.png");
        }
    }
    var rec = (List<JudgeRecord>)typeof(PlayController).GetField("records", F).GetValue(pc);
    judged = rec.Count; hits = rec.Count(r => r.IsHit);
    line.Add($"  판정 {judged}개 중 히트 {hits} (위치 어긋난 입력 {touchOffsetTotal}개 포함), Miss {rec.Count(r => !r.IsHit)}");
    foreach (var r in rec.Where(r => !r.IsHit)) line.Add($"    Miss: 노트 {r.NoteIndex} @{chart.Taps[r.NoteIndex].Time:0.000}s, 의도 오차 {deltas[r.NoteIndex % deltas.Length] * 1000:0}ms, 위치 어긋남 {r.NoteIndex % 3 == 1}");
    line.Add($"  최대 프레임 {maxFrameMs:0.0}ms");
    line.Add($"  판정 글자 검사 {labelChecks}회, 다음 노트 길과 겹침 {labelBad}");
    line.Add($"  {comboText}");
    line.Add($"  후렴 조명: 시작 직후 {chorusAtStart:0.00}, 후렴 중 {chorusIn:0.00}, 조명 {lightCount}개 중 플레이필드 안 {lightsInside}");
    typeof(PlayController).GetMethod("End", F).Invoke(pc, null);
    await Wait.Until(() => typeof(PlayController).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pc).ToString() == "Ended", 5000); // 고스트 판: 곡 종료 연출 뒤 결과
    line.Add($"  종료: 기록 건너뜀 {pc.LastRunSkippedRecord}");
    foreach (var s in line) log.AppendLine(s);
}
pc.OpenModeMenu();
if (Mode() != ScreenMode.FullScreen) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
return log.ToString();
