using System.Collections;
using System.Reflection;
using UnityEngine;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
// 서클 모드 검수: 모드 선택 화면 캡처 → 서클 선택 → 노트마다 원 위치에 누름(시각 오차를 섞음),
// 일부러 한 번은 엉뚱한 곳을, 한 번은 아예 안 누른다 → 화면 캡처 → 판정 집계.
// 누름은 PressInput 대기열에 직접 넣는다(이후 경로는 실제 코드 그대로).
var clock = Object.FindAnyObjectByType<SongClock>();
var cam = Camera.main;
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var pending = (IList)typeof(PressInput).GetField("pending", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pi);
var F = BindingFlags.NonPublic | BindingFlags.Instance;

int f0 = Time.frameCount;
await Wait.Until(() => Time.frameCount > f0 + 10, 5000);
ScreenCapture.CaptureScreenshot("Screenshots/mode_menu.png");
int f1 = Time.frameCount;
await Wait.Until(() => Time.frameCount > f1 + 4, 5000);

pc.ChooseStyle(PlayStyle.Circle);
var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
double[] offsets = { 0.004, 0.038, -0.021, 0.012, -0.052, 0.025, 0.0, 0.031, -0.015, 0.046 };
var log = new System.Text.StringBuilder();
int n = System.Math.Min(40, chart.Taps.Count);
bool shot = false;
for (int i = 0; i < n; i++)
{
    var note = chart.Taps[i];
    double target = note.Time + offsets[i % offsets.Length];
    if (!shot && i == 14)
    {
        await Wait.Until(() => clock.Now >= note.Time - 0.35, 60000);
        ScreenCapture.CaptureScreenshot("Screenshots/circle_play.png");
        shot = true;
    }
    if (i == 20) continue; // 일부러 놓친다 → Miss
    await Wait.Until(() => clock.Now >= target, 60000);
    var w = CircleLayout.ToWorld(note.X, note.Y);
    if (i == 25) w += new Vector2(2.5f, 0);  // 엉뚱한 곳 → 빈 입력, 그 노트는 Miss
    var sp = cam.WorldToScreenPoint(new Vector3(w.x, w.y, 0));
    pending.Add(new PressInput.Press { Realtime = Time.realtimeSinceStartupAsDouble, ScreenPosition = sp, FingerId = 0 });
}
await Wait.Until(() => clock.Now >= chart.Taps[n - 1].Time + 0.4, 10000);
ScreenCapture.CaptureScreenshot("Screenshots/circle_after.png");
var score = (ScoreKeeper)typeof(PlayController).GetField("score", F).GetValue(pc);
var session = (TapJudgeSession)typeof(PlayController).GetField("session", F).GetValue(pc);
log.Append($"notes={chart.Taps.Count}, first{n}: P{score.CountOf(Grade.Perfect)} G{score.CountOf(Grade.Great)} g{score.CountOf(Grade.Good)} M{score.CountOf(Grade.Miss)} stray={session.StrayPresses} combo={score.Combo}");
pc.GetType().GetMethod("End", F).Invoke(pc, null);
int f2 = Time.frameCount;
await Wait.Until(() => Time.frameCount > f2 + 5, 5000);
ScreenCapture.CaptureScreenshot("Screenshots/circle_end.png");
int f3 = Time.frameCount;
await Wait.Until(() => Time.frameCount > f3 + 5, 5000);
foreach (var f in System.IO.Directory.GetFiles(Application.persistentDataPath, "best_*__circle.json")) System.IO.File.Delete(f); // 검수용 기록은 지운다
return log.ToString();
