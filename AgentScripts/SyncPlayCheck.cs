using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.Settings;
using Rhythm.Songs;
using Rhythm.Save;
using Rhythm.UI;
// 싱크 보정 검수 2단계(Play Mode 재시작 후):
//  1) 저장된 오프셋이 재실행 뒤에도 적용됐는지, 화면 캡처(모드 선택·설정, 전체 화면과 16:9)
//  2) EDM 기본 모드 어려움: 같은 "70ms 늦게 치는" 입력을 보정 전(0ms)·보정 후(저장값)로 판정 비교
//  3) 끝까지 진행 → 테스트 입력이라 최고 기록(감시용 파일)을 덮어쓰지 않는지
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();

async System.Threading.Tasks.Task Shot(string path)
{
    double t0 = Time.realtimeSinceStartupAsDouble;
    await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + 0.4, 5000);
    ScreenCapture.CaptureScreenshot(path);
    double t1 = Time.realtimeSinceStartupAsDouble;
    await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t1 + 0.4, 5000);
}

await Wait.Until(() => Time.frameCount > 15, 10000);
int saved = PlaySettings.InputOffsetMs;
log.AppendLine($"재시작 후 InputOffset={pc.InputOffset * 1000:0}ms (저장값 {saved}ms), 효과음 {PlaySettings.HitSoundOn}");

await Shot("Screenshots/sync_mode_menu.png");
pc.OpenSettings();
await Shot("Screenshots/sync_settings.png");
typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
await Shot("Screenshots/sync_settings_16x9.png");
pc.CloseSettings();
await Shot("Screenshots/sync_mode_menu_16x9.png");
typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null); // 전체 화면으로 되돌림

// EDM 고정
var library = (SongLibrary)typeof(PlayController).GetField("library", F).GetValue(pc);
SongLibrary.Entry edm = null;
foreach (var e in library.Playable()) if (e.id == "edm") edm = e;
typeof(PlayController).GetField("current", F).SetValue(pc, edm);

double lag = 0.070;
double[] jitter = { 0.004, -0.008, 0.010, -0.003, 0.007, -0.010, 0.001, 0.009, -0.005, 0.0 };

async System.Threading.Tasks.Task<(List<JudgeRecord> recs, Chart chart)> Run(int maxNotes)
{
    var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
    var session = (TapJudgeSession)typeof(PlayController).GetField("session", F).GetValue(pc);
    var recs = new List<JudgeRecord>();
    session.Judged += r => recs.Add(r);
    int n = System.Math.Min(maxNotes, chart.Taps.Count);
    for (int i = 0; i < n; i++)
    {
        var note = chart.Taps[i];
        double target = note.Time + lag + jitter[i % jitter.Length];
        await Wait.Until(() => clock.Now >= target - InputOffsetNow(), 120000);
        // 실제 손가락이 "곡 시간 target"에 닿은 것처럼: 입력 이벤트 실시간을 정확히 찍는다
        double realtime = target - clock.RealtimeToSongTime(0);
        var sp = cam.WorldToScreenPoint(new Vector3(PlayfieldLayout.NormToWorldX(note.X), PlayfieldLayout.LineY, 0));
        pi.Inject(new PressInput.Press { Realtime = realtime, ScreenPosition = sp, FingerId = i % 2 });
    }
    return (recs, chart);
}
double InputOffsetNow() => 0; // 대기는 곡 시간 기준(오프셋은 PlayController가 판정에서 뺀다)

string Summ(List<JudgeRecord> recs)
{
    int p = 0, g = 0, gd = 0, m = 0; var d = new List<double>();
    foreach (var r in recs) { if (r.Grade == Grade.Perfect) p++; else if (r.Grade == Grade.Great) g++; else if (r.Grade == Grade.Good) gd++; else m++; if (r.IsHit) d.Add(r.Delta * 1000); }
    d.Sort();
    return $"P{p} G{g} g{gd} M{m}, 판정 오차 중앙값 {(d.Count > 0 ? d[d.Count / 2] : 0):+0;-0;0}ms (범위 {(d.Count > 0 ? d[0] : 0):0}~{(d.Count > 0 ? d[d.Count - 1] : 0):0})";
}

// 감시용 최고 기록: 낮은 점수라 저장 경로가 열려 있으면 반드시 덮어써진다
// (임시 폴더의 같은 채보·규칙 버전 파일. 실제 사용자 기록 폴더는 건드리지 않음)
string guardDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lov3_sync_check");
System.IO.Directory.CreateDirectory(guardDir);
BestRecordStore.Directory = guardDir;
var guardKey = BestRecordStore.KeyOf("edm", "어려움");
string guardVer = Rhythm.Core.ChartVersion.Of(Rhythm.Songs.SongChartFile.FromJson(System.IO.File.ReadAllText("Assets/_Project/Songs/Charts/edm.json")).ToChart("어려움"));
string guardPath = BestRecordStore.PathOf(guardKey, guardVer);
System.IO.File.WriteAllText(guardPath, JsonUtility.ToJson(new BestRecord { key = guardKey, score = 1, maxCombo = 1, cumulative = new long[0], savedAtUtc = "sentinel", chartVersion = guardVer, ruleVersion = Rhythm.Core.ScoreRules.Version }));
string guardBefore = System.IO.File.ReadAllText(guardPath);

// 보정 전(0ms): 처음 24노트
pc.SetOffsetMs(0);
pc.ChooseStyle(PlayStyle.Lane);
var before = await Run(24);
await Wait.Until(() => clock.Now >= before.chart.Taps[23].Time + 0.3, 30000);
log.AppendLine($"보정 전(0ms) 처음 24노트: {Summ(before.recs)}");

// 보정 후(저장값): 같은 입력으로 끝까지
pc.SetOffsetMs(saved);
pc.Begin();
var after = await Run(int.MaxValue);
await Shot("Screenshots/sync_play_after.png");
await Wait.Until(() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString() == "Ended", 20000);
await Shot("Screenshots/sync_end_skip_record.png");
log.AppendLine($"보정 후({saved}ms) 전체 {after.chart.Taps.Count}노트: {Summ(after.recs)}");
log.AppendLine($"기록 저장 건너뜀={pc.LastRunSkippedRecord}, 감시 파일 그대로={System.IO.File.ReadAllText(guardPath) == guardBefore}");
BestRecordStore.Directory = null;
System.IO.Directory.Delete(guardDir, true);
log.AppendLine($"임시 감시 폴더 삭제, 사용자 기록 폴더 best_* {System.IO.Directory.GetFiles(Application.persistentDataPath, "best_*").Length}개");
return log.ToString();
