using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.UI;
// 결과 화면 타이밍 안내(모드별 문구) 검수: 기본/서클 × 늦음 경향/빠름 경향. 앞 16노트를 치고 종료한 뒤 화면의 안내 글자를 읽고 캡처한다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 20000); }
await Wait.Until(() => Time.frameCount > 15, 10000);
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
var note = (Text)typeof(ResultScreen).GetField("timingNote", F).GetValue(hud.Result);
// 늦음 경향: +18ms 위주(중앙값 25ms 미만), 빠름 경향: 부호 반대
double[] lateSet = { 0.018, 0.022, -0.010, 0.015, 0.020, 0.0, 0.017, -0.012 };
foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
foreach (var lean in new[] { 1, -1 })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(lean > 0 ? "late" : "early")}";
    pc.OpenModeMenu();
    pc.SelectStyle(style);
    pc.StartFeatured("쉬움");
    await Wait.Until(() => State() == "Playing", 3000);
    var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
    for (int i = 0; i < 16; i++)
    {
        double target = chart.Taps[i].Time + lean * lateSet[i % lateSet.Length] + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target, 60000);
        Vector3 w = style == PlayStyle.Circle ? (Vector3)circles.WorldOf(i) : new Vector3(PlayfieldLayout.NormToWorldX(chart.Taps[i].X), PlayfieldLayout.LineY - 0.4f, 0);
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = cam.WorldToScreenPoint(w), FingerId = i % 2 });
    }
    await RealWait(0.3);
    typeof(PlayController).GetMethod("End", F).Invoke(pc, null);
    await Wait.Until(() => typeof(PlayController).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pc).ToString() == "Ended", 5000); // 고스트 판: 곡 종료 연출 뒤 결과
    await RealWait(0.2);
    var r = pc.LastReport;
    log.AppendLine($"[{tag}] 히트 {r.Hits} 빠름 {r.Early} 늦음 {r.Late} 정확 {r.Exact} 중앙값 {JudgeText.Signed(r.MedianDelta)} → 화면 안내: {note.text.Replace("\n", " / ")} | 글자 폭 {note.preferredWidth:0}/{note.rectTransform.rect.width:0} 들어감 {note.preferredWidth <= note.rectTransform.rect.width}");
    ScreenCapture.CaptureScreenshot($"Screenshots/ui_result_advice_{tag}.png");
    await RealWait(0.4);
}
pc.OpenModeMenu();
return log.ToString();
