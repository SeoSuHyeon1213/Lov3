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
// 네온 라이브 무대 검수(Play Mode): 진입(전체·16:9, 데스크톱/모바일 키 안내) → 기본/서클 × 전체/16:9 대전 후렴 캡처
// (무대 그림·감광·양옆 조명·두 아바타 색 단서·노트 대비·카메라 연출 중 무대 덮임) → 결과(구간 연습 버튼) → 연습 결과.
// 기록: 임시 폴더로 돌린다(사용자 기록 폴더는 읽기만). 합성 입력이라 기록 저장 안 함.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var stage = Object.FindAnyObjectByType<StageView>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
var problems = new List<string>();
string userDir = Application.persistentDataPath;
var userBefore = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
string tmp = Path.Combine(Path.GetTempPath(), "lov3_neon_check");
if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
Directory.CreateDirectory(tmp);
BestRecordStore.Directory = tmp;
Directory.CreateDirectory("Screenshots/neon");

string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
Chart CurChart() => (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
void ToggleMode() => typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
var playerAv = (GhostAvatarView)typeof(PlayController).GetField("playerAvatar", F).GetValue(pc);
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
float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

await Wait.Until(() => Time.frameCount > 15, 10000);

// ---- 진입 ----
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    pc.OpenModeMenu();
    if (Mode() != mode) ToggleMode();
    pc.SelectStyle(PlayStyle.Lane);
    foreach (bool mobile in new[] { false, true })
    {
        EntryScreen.MobileOverride = mobile;
        pc.OpenModeMenu();
        await RealWait(0.3);
        string tag = $"{(mode == ScreenMode.FullScreen ? "full" : "16x9")}_{(mobile ? "mobile" : "desktop")}";
        await Shot($"Screenshots/neon/entry_{tag}.png");
        var e = hud.Entry;
        string line = $"진입 {tag}: 커버 {e.CoverShown}, 아트 위 글자 {e.ArtTextVisible}, 키 안내 {e.KeysHintVisible}, 대전 줄 '{e.GhostTargetText}'";
        log.AppendLine(line);
        if (!(e.CoverShown && !e.ArtTextVisible && e.KeysHintVisible == !mobile && e.GhostTargetText.StartsWith("목표"))) problems.Add(line);
    }
}
EntryScreen.MobileOverride = null;

// ---- 대전 플레이 후렴 · 결과 · 연습 결과 ----
double[] deltas = { 0.004, -0.021, 0.012, 0.031, -0.006, 0.0, 0.018, -0.03 };
foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(mode == ScreenMode.FullScreen ? "full" : "16x9")}";
    pc.OpenModeMenu();
    if (Mode() != mode) ToggleMode();
    pc.SelectStyle(style);
    pc.OpenModeMenu();
    await RealWait(0.3);
    Tap(hud.Entry.HardButton, "어려움");
    await Wait.Until(() => State() == "Playing", 15000);
    var chart = CurChart();
    var chorusList = chart.Sections.Where(s => s.IsChorus).ToList();
    double shotAt = chorusList.Count > 0 ? chorusList[0].Start + 2.0 : chart.Taps[chart.Taps.Count / 2].Time;
    bool shot = false, coverOk = true; float minCover = float.MaxValue;
    int miss0 = chart.Taps.Count / 2;
    for (int i = 0; i < chart.Taps.Count; i++)
    {
        double target = chart.Taps[i].Time + deltas[i % deltas.Length] + pc.InputOffset;
        if (!shot && target > shotAt)
        {
            await Wait.Until(() => clock.Now >= shotAt || State() != "Playing", 60000);
            await Shot($"Screenshots/neon/play_{tag}_chorus.png");
            shot = true;
        }
        await Wait.Until(() => clock.Now >= target || State() != "Playing", 120000);
        if (State() != "Playing") break;
        // 무대 카메라 연출 중에도 무대 그림이 화면을 덮는지(확대·이동)
        if (stage.Backdrop != null)
        {
            var b = stage.Backdrop.bounds; float vh = PlayfieldLayout.OrthoSize * cam.aspect;
            bool cov = b.min.x <= -vh + 1e-3f && b.max.x >= vh - 1e-3f && b.min.y <= -PlayfieldLayout.OrthoSize + 1e-3f && b.max.y >= PlayfieldLayout.OrthoSize - 1e-3f;
            coverOk &= cov; minCover = Mathf.Min(minCover, Mathf.Min(b.max.x - vh, -vh - b.min.x));
        }
        if (i == miss0 || i == miss0 + 1) continue; // 결과 화면에 놓친 구간이 생기게
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = ScreenOf(chart, i, style), FingerId = i % 2 });
        await RealWait(0.01);
    }
    var ghostAv = pc.Avatar;
    string colors = $"플레이어 {(playerAv != null ? ColorUtility.ToHtmlStringRGB(playerAv.Signature) : "-")}(고스트 모양 {playerAv?.IsGhostAppearance}) · 고스트 {ColorUtility.ToHtmlStringRGB(ghostAv.Signature)}(고스트 모양 {ghostAv.IsGhostAppearance})";
    bool colorOk = playerAv != null && playerAv.Signature == StageView.BeamA && ghostAv.Signature == StageView.BeamB && ghostAv.IsGhostAppearance && !playerAv.IsGhostAppearance;
    await Wait.Until(() => State() == "Ended", 60000);
    await RealWait(0.4);
    await Shot($"Screenshots/neon/result_{tag}.png");
    bool practice = hud.Result.PracticeOffered;
    Tap(hud.Result.PracticeButton, "이 구간 연습");
    await Wait.Until(() => State() == "Playing", 5000);
    var pch = CurChart();
    for (int i = 0; i < pch.Taps.Count; i++)
    {
        double target = pch.Taps[i].Time + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target || State() != "Playing", 30000);
        if (i == 0) await Shot($"Screenshots/neon/practice_{tag}.png");
        if (State() != "Playing") break;
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = ScreenOf(pch, i, style), FingerId = i % 2 });
        await RealWait(0.01);
    }
    await Wait.Until(() => State() == "Ended", 30000);
    await RealWait(0.4);
    await Shot($"Screenshots/neon/result_practice_{tag}.png");
    string line = $"[{tag}] 무대 그림 {(stage.Backdrop != null ? stage.Backdrop.sprite.name : "없음")} 색 {ColorUtility.ToHtmlStringRGB(StageView.BackdropTint)}, 카메라 연출 중 화면 덮음 {coverOk}(여유 최소 {minCover:0.00}), {colors}, 결과 연습 버튼 {practice}, 연습 결과 '{hud.Result.FullRunText}'";
    log.AppendLine(line);
    if (!(stage.Backdrop != null && coverOk && colorOk && practice && hud.Result.FullRunOffered)) problems.Add(line);
    pc.OpenModeMenu();
}

// ---- 그림 없을 때(에셋 미도착)도 기존 동작 ----
var keepSrc = StageView.BackdropSource;
StageView.BackdropSource = () => null;
typeof(StageView).GetField("builtForHalfWidth", F).SetValue(stage, -1f);
await RealWait(0.2);
string noArt = $"그림 없음: 무대 그림 {(stage.Backdrop == null ? "없음" : "있음")}, 관객 바닥 덮음 {stage.BackdropCovers(PlayfieldLayout.OrthoSize * cam.aspect)}";
await Shot("Screenshots/neon/entry_no_stage_art.png");
StageView.BackdropSource = keepSrc;
typeof(StageView).GetField("builtForHalfWidth", F).SetValue(stage, -1f);
await RealWait(0.2);
log.AppendLine(noArt);
if (stage.Backdrop == null) problems.Add("그림 복원 실패");

if (Mode() != ScreenMode.FullScreen) ToggleMode();
pc.SelectStyle(PlayStyle.Circle);
BestRecordStore.Directory = null;
var userAfter = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
bool userSame = userAfter.Count == userBefore.Count && userBefore.All(kv => userAfter.TryGetValue(kv.Key, out var v) && v == kv.Value);
if (!userSame) problems.Add("사용자 기록 변경");
Directory.Delete(tmp, true);
log.AppendLine($"사용자 best_* {userBefore.Count} → {userAfter.Count}, 내용 그대로 {userSame}");
log.AppendLine(problems.Count == 0 ? "문제 없음" : "문제:\n  " + string.Join("\n  ", problems));
return log.ToString();
