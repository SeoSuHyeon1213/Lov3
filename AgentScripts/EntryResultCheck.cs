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
using Rhythm.Save;
using Rhythm.UI;
// 1단계 검수(Play Mode): 진입 → (서클 칸, 쉬움 버튼) 2탭 → 플레이(합성 입력) → 결과 → 16:9 → 다시 도전(같은 곡·난이도·모드)
// → 입력 없이 종료(표본 없음) → 곡 선택 → (기본 칸, 어려움 버튼) → 선택 반영 확인.
// 버튼은 실제 EventSystem 레이캐스트로 버튼 중앙에 닿는지 확인한 뒤 포인터 클릭 이벤트로 누른다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
int taps = 0;

async System.Threading.Tasks.Task Shot(string path)
{
    double t0 = Time.realtimeSinceStartupAsDouble;
    await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + 0.35, 5000);
    ScreenCapture.CaptureScreenshot(path);
    double t1 = Time.realtimeSinceStartupAsDouble;
    await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t1 + 0.35, 5000);
}

// 버튼 중앙을 실제로 레이캐스트해 맨 위가 그 버튼인지 확인하고 클릭
void Tap(Button b, string name)
{
    var rt = (RectTransform)b.transform;
    var sp = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
    var ped = new PointerEventData(EventSystem.current) { position = sp, button = PointerEventData.InputButton.Left };
    var hits = new List<RaycastResult>();
    EventSystem.current.RaycastAll(ped, hits);
    var top = hits.Count > 0 ? hits[0].gameObject : null;
    bool ok = top != null && (top == b.gameObject || top.transform.IsChildOf(b.transform));
    if (!ok) throw new System.Exception($"{name}: 레이캐스트 맨 위가 {(top ? top.name : "없음")}");
    ExecuteEvents.Execute(b.gameObject, ped, ExecuteEvents.pointerClickHandler);
    taps++;
    log.AppendLine($"  탭 {name} @({sp.x:0},{sp.y:0})");
}
void ToggleAspect() => typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();

// 감시용 최고 기록(쉬움·기본): 임시 폴더의 같은 채보·규칙 버전 파일(실제 사용자 기록 폴더는 건드리지 않음)
string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lov3_entry_check");
System.IO.Directory.CreateDirectory(dir);
BestRecordStore.Directory = dir;
string sentinelKey = BestRecordStore.KeyOf("edm", "쉬움");
string sentinelVer = Rhythm.Core.ChartVersion.Of(Rhythm.Songs.SongChartFile.FromJson(System.IO.File.ReadAllText("Assets/_Project/Songs/Charts/edm.json")).ToChart("쉬움"));
string sentinelPath = BestRecordStore.PathOf(sentinelKey, sentinelVer);
System.IO.File.WriteAllText(sentinelPath, JsonUtility.ToJson(new BestRecord { key = sentinelKey, score = 123456, maxCombo = 3, cumulative = new long[0], savedAtUtc = "sentinel", chartVersion = sentinelVer, ruleVersion = Rhythm.Core.ScoreRules.Version }));
string sentinelBefore = System.IO.File.ReadAllText(sentinelPath);

await Wait.Until(() => Time.frameCount > 15, 10000);
pc.OpenModeMenu(); // 감시 기록을 읽도록 진입 화면 갱신
await Shot("Screenshots/ui_entry_full.png");
ToggleAspect();
await Shot("Screenshots/ui_entry_16x9.png");
ToggleAspect();
log.AppendLine($"진입: 저장된 모드 {pc.CurrentStyle}, 난이도 {pc.CurrentDifficulty}, 글꼴 {UiKit.Font.name}/{UiKit.BoldFont.name}");

// ---- 2탭: 서클 칸 → 쉬움 ----
taps = 0;
Tap(hud.Entry.CircleButton, "서클 칸");
await Wait.Until(() => Time.frameCount % 3 == 0, 1000);
Tap(hud.Entry.EasyButton, "쉬움 버튼");
await Wait.Until(() => State() == "Playing", 3000);
log.AppendLine($"시작까지 탭 {taps}번 → 곡 {pc.CurrentSongId}, 난이도 {pc.CurrentDifficulty}, 모드 {pc.CurrentStyle}, 상태 {State()}");

var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
double[] deltas = { -0.031, 0.018, 0.042, -0.009, 0.067, 0.0003, 0.024, -0.052, 0.011, 0.036 };
var skip = new HashSet<int> { 30, 31, 32, 33, 45 };
for (int i = 0; i < chart.Taps.Count; i++)
{
    if (skip.Contains(i)) continue;
    double target = chart.Taps[i].Time + deltas[i % deltas.Length] + pc.InputOffset;
    await Wait.Until(() => clock.Now >= target, 120000);
    var w = circles.WorldOf(i);
    var sp = cam.WorldToScreenPoint(new Vector3(w.x, w.y, 0));
    pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = sp, FingerId = i % 2 });
}
await Wait.Until(() => State() == "Ended", 20000);
var rep = pc.LastReport;
log.AppendLine($"결과1: 히트 {rep.Hits} Miss {rep.Misses} 빠름 {rep.Early} 늦음 {rep.Late} 정확 {rep.Exact} 평균 {rep.MeanDelta * 1000:0.0}ms 중앙값 {rep.MedianDelta * 1000:0.0}ms, " +
              $"최다 Miss {(rep.MostMissed.HasValue ? $"{rep.MostMissed.Value.Start:0.00}-{rep.MostMissed.Value.End:0.00} ×{rep.MostMissed.Value.Misses} {rep.MostMissed.Value.Section}" : "없음")}, 기록 건너뜀 {pc.LastRunSkippedRecord}");
log.AppendLine($"  놓친 노트 시각(의도 30~33, 45): {string.Join(", ", skip.Select(i => chart.Taps[i].Time.ToString("0.00")))}");
await Shot("Screenshots/ui_result_full.png");
ToggleAspect();
await Shot("Screenshots/ui_result_16x9.png");
ToggleAspect();

// ---- 다시 도전: 같은 곡·난이도·모드 ----
Tap(hud.Result.RetryButton, "다시 도전");
await Wait.Until(() => State() == "Playing", 3000);
log.AppendLine($"다시 도전 → 곡 {pc.CurrentSongId}, 난이도 {pc.CurrentDifficulty}, 모드 {pc.CurrentStyle}");
await Wait.Until(() => clock.Now >= chart.Taps[2].Time + 0.3, 30000);
// 노트 없는 자리의 빈 입력 1회(합성 입력 → 기록 저장 안 함), 히트 0
var field = cam.WorldToScreenPoint(new Vector3(PlayfieldLayout.HalfWidth * 0.95f, 3.5f, 0));
pi.Inject(new PressInput.Press { Realtime = Time.realtimeSinceStartupAsDouble, ScreenPosition = field, FingerId = 0 });
await Wait.Until(() => Time.frameCount % 4 == 0, 1000);
typeof(PlayController).GetMethod("End", F).Invoke(pc, null); // 입력 없이 종료 → 히트 표본 없음
await Wait.Until(() => typeof(PlayController).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pc).ToString() == "Ended", 5000); // 고스트 판: 곡 종료 연출 뒤 결과
var rep2 = pc.LastReport;
log.AppendLine($"결과2(입력 없음): 히트 {rep2.Hits}, 표본 {rep2.HasTimingSample}, 기록 건너뜀 {pc.LastRunSkippedRecord}");
await Shot("Screenshots/ui_result_empty.png");

// ---- 곡 선택 → 기본 칸 → 어려움 ----
Tap(hud.Result.MenuButton, "곡 선택");
await Wait.Until(() => State() == "Choosing", 3000);
await Shot("Screenshots/ui_entry_after.png");
taps = 0;
Tap(hud.Entry.LaneButton, "기본 칸");
Tap(hud.Entry.HardButton, "어려움 버튼");
await Wait.Until(() => State() == "Playing", 3000);
log.AppendLine($"시작까지 탭 {taps}번 → 곡 {pc.CurrentSongId}, 난이도 {pc.CurrentDifficulty}, 모드 {pc.CurrentStyle}");
pc.OpenModeMenu();
log.AppendLine($"진입 재표시: 어려움 버튼이 주 동작 {((Image)hud.Entry.HardButton.targetGraphic).color == UiKit.Accent}, 쉬움 보조 {((Image)hud.Entry.EasyButton.targetGraphic).color == UiKit.Panel}");
log.AppendLine($"PlayerPrefs: play_style={PlayerPrefs.GetInt("play_style")}, difficulty={PlayerPrefs.GetString("difficulty")}");
log.AppendLine($"감시 기록 그대로 {System.IO.File.ReadAllText(sentinelPath) == sentinelBefore}, 기록 파일 {string.Join(",", System.IO.Directory.GetFiles(dir, "best_*").Select(System.IO.Path.GetFileName))}");
log.AppendLine($"사용자 기록 폴더 best_* {System.IO.Directory.GetFiles(Application.persistentDataPath, "best_*").Length}개");
BestRecordStore.Directory = null;
System.IO.Directory.Delete(dir, true);
return log.ToString();
