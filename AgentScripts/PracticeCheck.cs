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
// 놓친 구간 연습 검수(Play Mode): 기본/서클 × 전체 화면/16:9.
// 대전 판(합성 입력, 일부러 한 묶음을 놓침) → 결과 '이 구간 연습'(레이캐스트 확인 후 클릭) → 연습 판:
//   같은 음원·곡 시각·난이도·모드·싱크 보정, 대상 노트만, 원래 배치 그대로, 약 2박 전 준비, 고스트·카운트다운·무대 연출 없음, 연습 표시.
//   일시정지 중 화면 비율 전환 → 재개(되감기), 마지막 노트는 늦게(+0.12초) 쳐서 마지막 판정 유예 확인.
//   연습 판을 "사람 입력"으로 바꿔(syntheticRun=false) 끝내도 기록이 저장되지 않는지.
// → 연습 결과(다시 연습 / 같은 상대와 전체 대전) → 다시 연습 → 일시정지 '연습 그만' → 원래 대전 결과 그대로
// → 다시 연습 → 끝 → '같은 상대와 전체 대전' → 같은 NOVA·곡·난이도·모드 카운트다운. 마지막에 무작위 곡(솔로) 연습 → '전체 곡 다시' = 솔로.
// 기록: BestRecordStore를 임시 폴더로 돌리고 감시 기록(이전 버전·같은 버전 990,000)을 둔다. 사용자 기록 폴더는 건드리지 않는다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
var problems = new List<string>();
string userDir = Application.persistentDataPath;
var userFilesBefore = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
string tmp = Path.Combine(Path.GetTempPath(), "lov3_practice_check");
if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
Directory.CreateDirectory(tmp);
BestRecordStore.Directory = tmp;
Directory.CreateDirectory("Screenshots/practice");
Directory.CreateDirectory("Screenshots/practice_compare");

string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
Chart CurChart() => (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
void ToggleMode() => typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 60000); }
async System.Threading.Tasks.Task Shot(string path) { await RealWait(0.05); ScreenCapture.CaptureScreenshot(path); await RealWait(0.35); }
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
// 노트를 친다(skip에 든 번호는 치지 않음). delta(i): 판정 오차. 끝나면 결과까지 기다린다.
async System.Threading.Tasks.Task PlayNotes(PlayStyle style, HashSet<int> skip, System.Func<int, double> delta, System.Func<int, System.Threading.Tasks.Task> each = null)
{
    var chart = CurChart();
    for (int i = 0; i < chart.Taps.Count; i++)
    {
        if (skip.Contains(i)) continue;
        double target = chart.Taps[i].Time + delta(i) + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target || State() != "Playing", 120000);
        if (State() != "Playing") break;
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = ScreenOf(chart, i, style), FingerId = i % 2 });
        await RealWait(0.02);
        if (each != null) await each(i);
    }
}

await Wait.Until(() => Time.frameCount > 15, 10000);
double[] deltas = { 0.004, -0.021, 0.012, 0.031, -0.006, 0.0, 0.018, -0.03 };

foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(mode == ScreenMode.FullScreen ? "full" : "16x9")}";
    string diff = style == PlayStyle.Lane ? "어려움" : "쉬움";
    pc.OpenModeMenu();
    if (Mode() != mode) ToggleMode();
    pc.SelectStyle(style);

    // 감시 기록(임시 폴더)
    var file = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));
    string ver = ChartVersion.Of(file.ToChart(diff));
    string key = BestRecordStore.KeyOf("edm", diff) + PlayStyles.RecordSuffix(style);
    File.WriteAllText(BestRecordStore.LegacyPathOf(key), "{\"key\":\"" + key + "\",\"score\":999999}");
    BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 990_000, cumulative = new long[0], chartVersion = ver });
    var tmpBefore = Directory.GetFiles(tmp).ToDictionary(p => p, p => File.ReadAllText(p));
    double offset = pc.InputOffset;

    // ---- 1) 대전 판: 일부러 한 묶음(5노트 중 3)과 동떨어진 1노트를 놓친다 ----
    pc.OpenModeMenu();
    await RealWait(0.3);
    Tap(diff == "쉬움" ? hud.Entry.EasyButton : hud.Entry.HardButton, diff);
    await Wait.Until(() => State() == "Playing", 10000);
    var battle = CurChart();
    var ghostName = pc.Ghost?.Record.name;
    int c0 = battle.Taps.Count / 2;
    var miss = new HashSet<int> { 5, c0, c0 + 1, c0 + 3 };
    await PlayNotes(style, miss, i => deltas[i % deltas.Length]);
    await Wait.Until(() => State() == "Ended", 30000);
    string battleVs = hud.Result.VersusText;
    var mm = pc.LastReport.MostMissed;
    bool offered = hud.Result.PracticeOffered;
    bool windowOk = mm.HasValue && System.Math.Abs(mm.Value.Start - battle.Taps[c0].Time) < 1e-6 && System.Math.Abs(mm.Value.End - battle.Taps[c0 + 3].Time) < 1e-6;
    await Shot($"Screenshots/practice/result_battle_{tag}.png");
    if (!(offered && windowOk && ghostName != null && battleVs != "")) problems.Add($"{tag}: 대전 결과 연습 버튼 {offered}, 구간 {mm?.Start:0.00}–{mm?.End:0.00} 기대 {battle.Taps[c0].Time:0.00}–{battle.Taps[c0 + 3].Time:0.00}, 고스트 {ghostName}, 승패 '{battleVs}'");

    // ---- 2) 이 구간 연습 ----
    await RealWait(0.3);
    Tap(hud.Result.PracticeButton, "이 구간 연습");
    await RealWait(0.05);
    var p = pc.Practice;
    var pch = CurChart();
    string st = State();
    double startNow = clock.Now;
    bool sameLayout = p != null && Enumerable.Range(0, p.NoteCount).All(k => battle.Taps[p.SourceIndices[k]].Time == pch.Taps[k].Time && battle.Taps[p.SourceIndices[k]].X == pch.Taps[k].X && battle.Taps[p.SourceIndices[k]].Y == pch.Taps[k].Y);
    int expectNotes = mm.Value.Notes;
    bool noStage = pc.Ghost == null && !pc.Avatar.gameObject.activeInHierarchy && Mathf.Abs(pc.StageCam.Zoom - 1f) < 1e-4 && !hud.GhostVisible;
    bool same = pc.CurrentSongId == "edm" && pc.CurrentDifficulty == diff && pc.CurrentStyle == style && pc.InputOffset == offset;
    double prepBeats = p != null ? PracticePlan.BeatAt(p.Chart.Taps[0].Time, file.beats, file.bpm, file.firstBeat) - PracticePlan.BeatAt(p.PrepStart, file.beats, file.bpm, file.firstBeat) : -1;
    string practiceLine = $"연습 시작: 상태 {st}, 대상 {p?.NoteCount}노트(기대 {expectNotes}, 원래 번호 {p?.SourceIndices.First()}–{p?.SourceIndices.Last()}), 배치·시각 그대로 {sameLayout}, " +
                          $"준비 {prepBeats:0.00}박 = {(p != null ? p.Chart.Taps[0].Time - p.PrepStart : 0):0.00}s(시작 직후 곡 시각 {startNow:0.00} ≤ 준비 {p?.PrepStart:0.00}), 판정 끝 {p?.JudgeEnd:0.00}, " +
                          $"고스트·NOVA·카운트다운·확대 없음 {noStage}, 곡·난이도·모드·싱크 같음 {same}, 연습 표시 {hud.PracticeVisible} '{hud.PracticeDetailText.Replace("\n", " / ")}'";
    if (!(st == "Playing" && p != null && p.NoteCount == expectNotes && sameLayout && System.Math.Abs(prepBeats - 2) < 1e-3 && startNow <= p.PrepStart + 1e-3 && noStage && same && hud.PracticeVisible))
        problems.Add($"{tag}: {practiceLine}");

    // 일시정지 → 화면 비율 바꿨다 되돌림 → 재개(되감기). 마지막 노트는 +0.12초(Good 끝자락)로 친다.
    string pauseLine = "";
    int shotsTaken = 0;
    await PlayNotes(style, new HashSet<int>(), i => i == pch.Taps.Count - 1 ? 0.12 : deltas[i % deltas.Length], async i =>
    {
        if (i == 0 && shotsTaken++ == 0)
        {
            await Shot($"Screenshots/practice/practice_play_{tag}.png");
            ExecuteEvents.Execute(hud.PauseButton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            double tp = clock.Now;
            await RealWait(0.1);
            string restartText = hud.PauseRestartText, menuText = hud.PauseMenuText;
            await Shot($"Screenshots/practice/practice_pause_{tag}.png");
            ToggleMode(); await RealWait(0.1); ToggleMode(); await RealWait(0.1);
            bool frozen = State() == "Paused" && System.Math.Abs(clock.Now - tp) < 0.02;
            typeof(PlayController).GetMethod("Resume", F).Invoke(pc, null);
            await RealWait(0.1);
            double back = tp - clock.Now;
            pauseLine = $"일시정지: 멈춤 {frozen}, 버튼 '{restartText}'·'{menuText}', 비율 왕복 뒤 {Mode()}, 되감기 {back:0.00}s, 연습 유지 {pc.IsPracticing}·표시 {hud.PracticeVisible}";
            if (!(frozen && restartText == "구간 처음부터" && menuText.StartsWith("연습 그만") && Mode() == mode && back > 0.8 && pc.IsPracticing && hud.PracticeVisible)) problems.Add($"{tag}: {pauseLine}");
        }
        // 사람 입력으로 간주(합성 입력 표시 지움): 연습 판은 그래도 기록을 저장하면 안 된다
        typeof(PlayController).GetField("syntheticRun", F).SetValue(pc, false);
    });
    await Wait.Until(() => State() == "Ended", 30000);
    var recs = (List<JudgeRecord>)typeof(PlayController).GetField("records", F).GetValue(pc);
    var last = recs.FirstOrDefault(r => r.NoteIndex == pch.Taps.Count - 1);
    int hitsP = recs.Count(r => r.IsHit);
    bool practiceRes = !hud.Result.PracticeOffered && hud.Result.FullRunOffered && hud.Result.RetryText.Contains("다시 연습") && hud.Result.BestChipText.Contains("저장 안 함");
    // 같은 대상 노트 비교(기준 = 원래 판): 원래 Miss = 대상 안 Miss(c0·c0+1·c0+3), 이번 0 → 개선
    int origInWindow = mm.Value.Misses;
    var cmp1 = pc.LastPracticeComparison;
    string vs1 = hud.Result.VersusText, note1 = hud.Result.MissNoteText;
    bool cmpOk1 = cmp1.HasValue && cmp1.Value.Targets == expectNotes && cmp1.Value.OriginalMisses == origInWindow && cmp1.Value.PracticeMisses == 0
                  && vs1.StartsWith($"개선 | Miss {origInWindow} → 0") && vs1.Contains($"같은 노트 {expectNotes}개 · {origInWindow}개 줄임") && !vs1.Contains("승리") && !vs1.Contains("패배") && !note1.Contains("다시 놓침");
    bool notSaved = pc.LastRunSkippedRecord && Directory.GetFiles(tmp).Length == tmpBefore.Count && tmpBefore.All(kv => File.Exists(kv.Key) && File.ReadAllText(kv.Key) == kv.Value);
    string resultLine = $"연습 결과: 판정 {recs.Count}/{pch.Taps.Count}(히트 {hitsP}), 마지막 노트 +0.12s → {last.Grade}, '{hud.Result.CaptionText}', 칩 '{hud.Result.BestChipText}', 버튼 '{hud.Result.RetryText}'·'{hud.Result.FullRunText}', " +
                        $"사람 입력으로 끝내도 기록 파일 그대로 {notSaved}";
    resultLine += $", 비교 '{vs1}' {cmpOk1}";
    await Shot($"Screenshots/practice_compare/result_practice_better_{tag}.png");
    if (!(recs.Count == pch.Taps.Count && hitsP == pch.Taps.Count && last.Grade == Grade.Good && practiceRes && cmpOk1 && notSaved && hud.Result.FullRunText.Contains("같은 상대")))
        problems.Add($"{tag}: {resultLine}");

    // ---- 3) 다시 연습 → 일시정지 '연습 그만' → 원래 대전 결과 ----
    await RealWait(0.3);
    Tap(hud.Result.RetryButton, "이 구간 다시 연습");
    await RealWait(0.1);
    bool again = State() == "Playing" && pc.IsPracticing && pc.Practice.NoteCount == expectNotes;
    ExecuteEvents.Execute(hud.PauseButton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
    await RealWait(0.1);
    // 일시정지 창의 '연습 그만 · 원래 결과로' 버튼(레이캐스트 확인 후 클릭)
    var stopBtn = hud.GetComponentsInChildren<Button>(true).First(x => x.name == "Menu" && x.gameObject.activeInHierarchy && x.GetComponentInChildren<Text>().text.StartsWith("연습 그만"));
    Tap(stopBtn, "연습 그만");
    await RealWait(0.2);
    bool backToBattle = State() == "Ended" && hud.Result.VersusText == battleVs && hud.Result.PracticeOffered && !hud.Result.FullRunOffered && !pc.IsPracticing && !hud.PracticeVisible && !hud.PauseOpen;
    string cancelLine = $"다시 연습 {again} → 연습 그만 → 원래 결과 '{hud.Result.VersusText}' 그대로 {backToBattle}";
    if (!(again && backToBattle)) problems.Add($"{tag}: {cancelLine}");

    // ---- 4) 다시 연습(원래 결과에서) → 끝 → 같은 상대와 전체 대전 ----
    await RealWait(0.3);
    Tap(hud.Result.PracticeButton, "이 구간 연습(다시)");
    await Wait.Until(() => State() == "Playing", 5000);
    // 악화: 대상 노트를 모두 놓친다(원래 판에서 친 c0+2 = 원래 Miss 0개인 노트도 놓침 → 새로 놓침)
    var srcIdx = pc.Practice.SourceIndices.ToList();
    await PlayNotes(style, new HashSet<int>(Enumerable.Range(0, srcIdx.Count)), i => 0.0);
    await Wait.Until(() => State() == "Ended", 30000);
    var cmp2 = pc.LastPracticeComparison.Value;
    int newly2 = srcIdx.Count(si => !miss.Contains(si));
    string vs2 = hud.Result.VersusText, note2 = hud.Result.MissNoteText;
    bool cmpOk2 = cmp2.OriginalMisses == origInWindow && cmp2.PracticeMisses == expectNotes && cmp2.NewlyMissed == newly2 && cmp2.StillMissed == origInWindow
                  && vs2.StartsWith($"악화 | Miss {origInWindow} → {expectNotes}") && note2.Contains($"다시 놓침 {origInWindow} · 새로 놓침 {newly2}");
    await Shot($"Screenshots/practice_compare/result_practice_worse_{tag}.png");
    // 동일: 다시 연습(결과의 주 버튼) — 원래 놓친 c0는 치고, 원래 친 c0+2를 놓쳐 수는 같게(기준은 그대로 원래 판)
    await RealWait(0.3);
    Tap(hud.Result.RetryButton, "이 구간 다시 연습(동일)");
    await Wait.Until(() => State() == "Playing", 5000);
    var skipSame = new HashSet<int>(new[] { c0 + 1, c0 + 2, c0 + 3 }.Select(si => srcIdx.IndexOf(si)).Where(k => k >= 0));
    await PlayNotes(style, skipSame, i => deltas[i % deltas.Length]);
    await Wait.Until(() => State() == "Ended", 30000);
    var cmp3 = pc.LastPracticeComparison.Value;
    string vs3 = hud.Result.VersusText, note3 = hud.Result.MissNoteText;
    bool cmpOk3 = cmp3.OriginalMisses == origInWindow && cmp3.PracticeMisses == origInWindow && cmp3.Change == 0 && cmp3.NewlyMissed == 1 && cmp3.Recovered == 1
                  && vs3.StartsWith($"동일 | Miss {origInWindow} → {origInWindow}") && vs3.Contains("변화 없음") && note3.Contains("다시 놓침 2 · 새로 놓침 1");
    await Shot($"Screenshots/practice_compare/result_practice_same_{tag}.png");
    string cmpLine = $"비교(기준 원래 판 Miss {origInWindow}/{expectNotes}노트): 개선 '{vs1}' {cmpOk1} → 악화 '{vs2}' / '{note2.Replace("\n", " / ")}' {cmpOk2} → 동일 '{vs3}' / '{note3.Replace("\n", " / ")}' {cmpOk3}";
    if (!(cmpOk2 && cmpOk3)) problems.Add($"{tag}: {cmpLine}");
    await RealWait(0.3);
    Tap(hud.Result.FullRunButton, "같은 상대와 전체 대전");
    await RealWait(0.1);
    string fullState = State();
    bool full = fullState == "Countdown" && pc.Ghost != null && pc.Ghost.Record.name == ghostName && pc.Ghost.Score == 0 && !pc.IsPracticing && !hud.PracticeVisible
                && pc.CurrentSongId == "edm" && pc.CurrentDifficulty == diff && pc.CurrentStyle == style && CurChart().Taps.Count == battle.Taps.Count && pc.InputOffset == offset;
    string fullLine = $"전체 대전 다시: {fullState}, 상대 {pc.Ghost?.Record.name}(같음 {pc.Ghost?.Record.name == ghostName}), 노트 {CurChart().Taps.Count}/{battle.Taps.Count}, 연습 해제 {!pc.IsPracticing}";
    if (!full) problems.Add($"{tag}: {fullLine}");
    await Wait.Until(() => State() == "Playing", 5000);
    pc.OpenModeMenu();

    bool kept = tmpBefore.All(kv => File.Exists(kv.Key) && File.ReadAllText(kv.Key) == kv.Value) && BestRecordStore.Load(key, ver)?.score == 990_000;
    if (!kept) problems.Add($"{tag}: 임시 기록 변경됨");
    log.AppendLine($"[{tag}] {diff} · 고스트 {ghostName}");
    log.AppendLine($"  대전 결과: '{battleVs}', 가장 많이 놓친 구간 {mm?.Start:0.00}–{mm?.End:0.00}s(Miss {mm?.Misses}/노트 {mm?.Notes}), 연습 버튼 {offered}");
    log.AppendLine($"  {practiceLine}");
    log.AppendLine($"  {pauseLine}");
    log.AppendLine($"  {resultLine}");
    log.AppendLine($"  {cancelLine}");
    log.AppendLine($"  {cmpLine}");
    log.AppendLine($"  {fullLine}");
    log.AppendLine($"  기록(임시): 이전 버전·같은 버전 990,000 그대로 {kept}");
}

// ---- 무작위 곡(솔로): 연습 → '전체 곡 다시' = 솔로(고스트 없음) ----
pc.OpenModeMenu();
if (Mode() != ScreenMode.FullScreen) ToggleMode();
pc.SelectStyle(PlayStyle.Lane);
await RealWait(0.3);
Tap(hud.Entry.RandomButton, "무작위 곡");
await Wait.Until(() => State() == "Playing", 10000);
string soloSong = pc.CurrentSongId;
var soloChart = CurChart();
// 앞 6노트만 치고 나머지는 놓친 채 곡을 끝낸다(남은 노트 Miss)
await PlayNotes(PlayStyle.Lane, new HashSet<int>(Enumerable.Range(6, soloChart.Taps.Count)), i => 0.0);
await Wait.Until(() => clock.Now > soloChart.Taps[8].Time + 0.5, 30000);
typeof(PlayController).GetMethod("End", F).Invoke(pc, null);
await RealWait(0.3);
bool soloOffered = hud.Result.PracticeOffered && hud.Result.VersusText == "";
Tap(hud.Result.PracticeButton, "무작위 곡 구간 연습");
await Wait.Until(() => State() == "Playing", 5000);
bool soloPractice = pc.IsPracticing && pc.Ghost == null && pc.CurrentSongId == soloSong;
await PlayNotes(PlayStyle.Lane, new HashSet<int>(), i => 0.0);
await Wait.Until(() => State() == "Ended", 60000);
string soloFull = hud.Result.FullRunText;
await RealWait(0.3);
try { Tap(hud.Result.FullRunButton, "전체 곡 다시"); } catch (System.Exception e) { problems.Add($"무작위 곡: {e.Message}, 상태 {State()}, 결과 열림 {hud.Result.IsOpen}"); }
await RealWait(0.1);
string soloLine = $"무작위 곡 {soloSong}: 결과 연습 버튼 {soloOffered}, 연습 판 고스트 없음 {soloPractice}, 연습 결과 버튼 '{soloFull}' → 상태 {State()}, 고스트 {(pc.Ghost == null ? "없음" : pc.Ghost.Record.name)}, 곡 {pc.CurrentSongId}, 연습 해제 {!pc.IsPracticing}";
if (!(soloOffered && soloPractice && soloFull.Contains("전체 곡") && State() == "Playing" && pc.Ghost == null && pc.CurrentSongId == soloSong && !pc.IsPracticing)) problems.Add(soloLine);
pc.OpenModeMenu();

BestRecordStore.Directory = null;
var userFilesAfter = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
bool userSame = userFilesAfter.Count == userFilesBefore.Count && userFilesBefore.All(kv => userFilesAfter.TryGetValue(kv.Key, out var v) && v == kv.Value);
if (!userSame) problems.Add("사용자 기록 폴더 변경");
log.AppendLine(soloLine);
log.AppendLine($"사용자 기록 폴더 best_* {userFilesBefore.Count}개 → {userFilesAfter.Count}개, 내용 그대로 {userSame}");
log.AppendLine(problems.Count == 0 ? "문제 없음" : "문제:\n  " + string.Join("\n  ", problems));
Directory.Delete(tmp, true);
return log.ToString();
