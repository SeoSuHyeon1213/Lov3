using System.Linq;
using System.Reflection;
using UnityEngine;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.UI;
// 빠름/늦음 판정 글자 캡처(기본 16:9, 서클 전체 화면). 의도적으로 Great/Good 범위로 친다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 20000); }
await Wait.Until(() => Time.frameCount > 15, 10000);
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
foreach (var (style, mode, tag) in new[] { (PlayStyle.Lane, ScreenMode.SixteenNine, "lane_16x9"), (PlayStyle.Circle, ScreenMode.FullScreen, "circle_full") })
{
    pc.OpenModeMenu();
    if (Mode() != mode) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
    pc.SelectStyle(style);
    pc.StartFeatured("어려움");
    await Wait.Until(() => State() == "Playing", 3000);
    var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
    double[] d = { -0.068, 0.072, -0.11, 0.105, 0.0, 0.064 };
    for (int i = 0; i < 6; i++)
    {
        double target = chart.Taps[i].Time + d[i] + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target, 60000);
        Vector3 w = style == PlayStyle.Circle ? (Vector3)circles.WorldOf(i) : new Vector3(PlayfieldLayout.NormToWorldX(chart.Taps[i].X), PlayfieldLayout.LineY - 0.4f, 0);
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = cam.WorldToScreenPoint(w), FingerId = i % 2 });
        if (i >= 2 && i <= 3) { await RealWait(0.06); ScreenCapture.CaptureScreenshot($"Screenshots/play_{tag}_judge{i}.png"); }
    }
    await RealWait(0.1);
    var labels = hud.LiveJudgementLabels.Where(l => l.gameObject.activeInHierarchy).Select(l => l.GetComponentsInChildren<UnityEngine.UI.Text>().Select(t => t.text).Where(t => t != "")).Select(t => string.Join("/", t));
    var rec = (System.Collections.Generic.List<JudgeRecord>)typeof(PlayController).GetField("records", F).GetValue(pc);
    log.AppendLine($"[{tag}] 판정 " + string.Join(", ", rec.Select(r => $"{r.Grade} {JudgeText.Delta(r.Delta)}")));
    typeof(PlayController).GetMethod("End", F).Invoke(pc, null);
    await Wait.Until(() => typeof(PlayController).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pc).ToString() == "Ended", 5000); // 고스트 판: 곡 종료 연출 뒤 결과
}
pc.OpenModeMenu();
if (Mode() != ScreenMode.FullScreen) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
return log.ToString();
