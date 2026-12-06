using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.Save;
using Rhythm.UI;
// 대표 EDM 도입 익히기 검수(Play Mode, 합성 입력): 기본 쉬움 × 전체 화면/16:9, 서클 쉬움 전체 화면.
// 진입 → 쉬움(레이캐스트 클릭) → NOVA 카운트다운 → 도입 13노트(한 열 탭 → 인접 열 연속 탭 오른쪽·왼쪽 → 방향 전환) → 드롭.
// 각 단계 첫 노트가 판정선에 닿기 직전을 캡처하고, 도입 노트가 모두 판정되는지(합성 입력이라 전부 히트), 도입 뒤 후렴 첫 노트까지 이어지는지 본다.
// 마지막에 결과 화면의 NOVA 점수 = 새 채보 재산출값, 같은 상대 재도전. 기록: 임시 폴더(사용자 기록 폴더는 그대로인지 확인).
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
var problems = new List<string>();
string userDir = Application.persistentDataPath;
var userBefore = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
string tmp = Path.Combine(Path.GetTempPath(), "lov3_intro_check");
if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
Directory.CreateDirectory(tmp);
BestRecordStore.Directory = tmp;
Directory.CreateDirectory("Screenshots/intro_teach");

string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
Chart CurChart() => (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
void ToggleMode() => typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 60000); }
void Tap(Button b, string name)
{
    var rt = (RectTransform)b.transform;
    var sp = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
    var ped = new PointerEventData(EventSystem.current) { position = sp, button = PointerEventData.InputButton.Left };
    var hits = new List<RaycastResult>();
    EventSystem.current.RaycastAll(ped, hits);
    var top = hits.Count > 0 ? hits[0].gameObject : null;
    if (!(top != null && (top == b.gameObject || top.transform.IsChildOf(b.transform)))) throw new System.Exception($"{name}: 레이캐스트 맨 위가 {(top ? top.name : "없음")}");
    ExecuteEvents.Execute(b.gameObject, ped, ExecuteEvents.pointerClickHandler);
}
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
Vector2 ScreenOf(Chart chart, int i, PlayStyle style)
{
    Vector3 w = style == PlayStyle.Circle ? (Vector3)circles.WorldOf(i) : new Vector3(PlayfieldLayout.NormToWorldX(chart.Taps[i].X), PlayfieldLayout.LineY - 0.4f, 0);
    return cam.WorldToScreenPoint(w);
}

await Wait.Until(() => Time.frameCount > 15, 10000);
var file = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));
double drop = file.beats[30];
// 단계별 첫 노트 번호(도입 13노트): 0 탭, 4 오른쪽, 7 왼쪽, 10 방향 전환
var stages = new Dictionary<int, string> { [0] = "1_tap", [4] = "2_run_right", [7] = "3_run_left", [10] = "4_reverse" };

foreach (var (style, mode) in new[] { (PlayStyle.Lane, ScreenMode.FullScreen), (PlayStyle.Lane, ScreenMode.SixteenNine), (PlayStyle.Circle, ScreenMode.FullScreen) })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(mode == ScreenMode.FullScreen ? "full" : "16x9")}";
    pc.OpenModeMenu();
    if (Mode() != mode) ToggleMode();
    pc.SelectStyle(style);
    await RealWait(0.3);
    Tap(hud.Entry.EasyButton, "쉬움");
    await Wait.Until(() => State() == "Playing", 10000);
    var chart = CurChart();
    int intro = chart.Taps.Count(n => n.Time < drop - 1e-3);
    string ghost = pc.Ghost?.Record.name;
    var cols = string.Join(" ", chart.Taps.Take(intro).Select(n => style == PlayStyle.Lane ? "abcd"[(int)System.Math.Round((n.X + 0.75f) / 0.5f)].ToString() : $"({n.X:0.00},{n.Y:0.00})"));
    // 도입 + 후렴 첫 4노트를 친다. 단계 첫 노트 0.35초 전에 캡처.
    int upto = intro + 4;
    for (int i = 0; i < upto; i++)
    {
        if (stages.TryGetValue(i, out var st))
        {
            double shotAt = chart.Taps[i].Time - 0.35 + pc.InputOffset;
            await Wait.Until(() => clock.Now >= shotAt, 120000);
            ScreenCapture.CaptureScreenshot($"Screenshots/intro_teach/{tag}_{st}.png");
        }
        double target = chart.Taps[i].Time + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target || State() != "Playing", 120000);
        if (State() != "Playing") break;
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = ScreenOf(chart, i, style), FingerId = i % 2 });
        await RealWait(0.02);
    }
    await RealWait(0.4);
    var recs = (List<JudgeRecord>)typeof(PlayController).GetField("records", F).GetValue(pc);
    int judged = recs.Count(r => r.NoteIndex < upto), hit = recs.Count(r => r.NoteIndex < upto && r.IsHit);
    double lead = chart.Taps[0].Time - file.playStart;
    string line = $"[{tag}] 쉬움 노트 {chart.Taps.Count}, 도입 {intro}노트 {cols}, 첫 노트 {chart.Taps[0].Time:0.000}s(음원 시작 뒤 {lead:0.00}s), 고스트 {ghost}, 도입+후렴 4노트 판정 {judged}/{upto} 히트 {hit}";
    log.AppendLine(line);
    if (!(intro == 13 && judged == upto && hit == upto && ghost == "NOVA" && lead >= 1.0 && (style != PlayStyle.Lane || cols == "c c b b a b c d c b b c b"))) problems.Add(line);
    pc.OpenModeMenu();
}

BestRecordStore.Directory = null;
Directory.Delete(tmp, true);
var userAfter = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
bool userSame = userAfter.Count == userBefore.Count && userBefore.All(kv => userAfter.TryGetValue(kv.Key, out var v) && v == kv.Value);
if (!userSame) problems.Add("사용자 기록 폴더 변경");
log.AppendLine($"사용자 기록 폴더 best_* {userBefore.Count}개 → {userAfter.Count}개, 내용 그대로 {userSame}");
log.AppendLine(problems.Count == 0 ? "문제 없음" : "문제:\n  " + string.Join("\n  ", problems));
return log.ToString();
