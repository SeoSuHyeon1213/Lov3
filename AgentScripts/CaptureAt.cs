using System.Collections;
using System.Reflection;
using UnityEngine;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
// 화면 검수용 자동 진행: 처음부터 다시 시작해 노트마다 그 위치에 누름을 넣고, 정해진 순간에 스크린샷을 찍는다.
// 누름은 PressInput의 대기열에 직접 넣는다(에디터가 포커스를 잃으면 가상 입력 장치 이벤트가 버려지기 때문).
// 그 뒤 경로(시각 변환 → 플레이필드 X → 판정 → 표시)는 실제 코드 그대로다.
var clock = Object.FindAnyObjectByType<SongClock>();
var cam = Camera.main;
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var pending = (IList)typeof(PressInput).GetField("pending", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pi);
var toggle = typeof(PlayController).GetMethod("ToggleScreenMode", BindingFlags.NonPublic | BindingFlags.Instance);
var pause = typeof(PlayController).GetMethod("Pause", BindingFlags.NonPublic | BindingFlags.Instance);
var resume = typeof(PlayController).GetMethod("Resume", BindingFlags.NonPublic | BindingFlags.Instance);
var mode = AspectMode.Saved;
if (mode != ScreenMode.FullScreen) toggle.Invoke(pc, null);

var chart = ChartFactory.Demo(120, 2.0);
pc.Begin();
await Wait.Until(() => clock.Now > -0.6 && clock.Now < 0.5);
double[] offsets = { 0.004, 0.058, -0.031, 0.012, -0.072, 0.025, 0.0, 0.041, -0.015, 0.066 };
var shots = new (double t, string name, int action)[] {
    (11.31, "play_full", 1), (13.81, "play_16x9", 0), (15.2, "pause_16x9", 2) };
int k = 0, s = 0;
var log = new System.Text.StringBuilder();
foreach (var n in chart.Taps)
{
    double tPress = n.Time + offsets[k++ % offsets.Length];
    while (s < shots.Length && shots[s].t <= tPress)
    {
        var shot = shots[s++];
        var st = shot.t;
        await Wait.Until(() => clock.Now >= st, 10000);
        ScreenCapture.CaptureScreenshot($"Screenshots/{shot.name}.png");
        log.Append($"{shot.name}@{clock.Now:0.00} ");
        await Wait.Until(() => clock.Now >= st + 0.05, 10000);
        if (shot.action == 1) { toggle.Invoke(pc, null); }  // 다음 촬영 전에 16:9로 전환
        if (shot.action == 2)
        {
            pause.Invoke(pc, null);
            await Wait.Until(() => Time.frameCount > 0, 1000);
            var f0 = Time.frameCount; await Wait.Until(() => Time.frameCount >= f0 + 3, 2000);
            ScreenCapture.CaptureScreenshot("Screenshots/pause_16x9.png");
            f0 = Time.frameCount; await Wait.Until(() => Time.frameCount >= f0 + 3, 2000);
            resume.Invoke(pc, null);
            log.Append("paused+resumed ");
        }
    }
    await Wait.Until(() => clock.Now >= tPress, 10000);
    double real = Time.realtimeSinceStartupAsDouble - (clock.Now - tPress);
    Vector2 sp = cam.WorldToScreenPoint(new Vector3(PlayfieldLayout.NormToWorldX(n.X + 0.05f), PlayfieldLayout.LineY - 0.6f, 0));
    pending.Add(new PressInput.Press { Realtime = real, ScreenPosition = sp, FingerId = k % 2 });
}
await Wait.Until(() => clock.Now >= chart.EndTime + 1.6, 10000);
var f1 = Time.frameCount; await Wait.Until(() => Time.frameCount >= f1 + 5, 2000);
ScreenCapture.CaptureScreenshot("Screenshots/end_16x9.png");
f1 = Time.frameCount; await Wait.Until(() => Time.frameCount >= f1 + 3, 2000);
toggle.Invoke(pc, null); // 전체 화면으로 되돌린다
return log.ToString();
