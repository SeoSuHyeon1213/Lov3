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
// 무대 카메라 연출 검수(Play Mode): 기본/서클 × 전체 화면/16:9.
// 1) 카운트다운: 무대 전체(1) → NOVA(CountdownZoom), 카운트다운이 끝나기 전에 멈춤, 플레이 중 배율 고정, 카운트다운 길이·음악 시작 유지.
// 2) 곡 종료: 모든 판정 확정 → 연출(Outro, CountdownZoom → OutroZoom) → 결과 화면. 기록·승패·결과 각 1회.
// 고정: 카메라 투영·뷰·뷰포트, 화면→판정 좌표 변환, 노트 화면 좌표, 플레이필드 판·판정선, 노트·서클·히트 효과 루트, HUD.
// 함께 움직임: NOVA·무대 바닥·접지 그림자·위 조명 스프라이트(= 확대 중심 기준 같은 변환), 발은 바닥에.
// 가장자리: 관객 바닥(+ 네온 무대 그림이 있으면 그림 네 변)이 확대 후에도 화면을 덮음. 그림이 없을 때만 화면 아래 줄 픽셀이 확대 전과 같은 색인지도 본다(그림은 시차로 의도적으로 움직임).
// 흐름: 카운트다운 중 일시정지·백그라운드(멈춤, 재개 후 이어서), 플레이 중 백그라운드, 종료 연출 중 백그라운드·End 재호출(무시),
//       재도전(배율 1부터), 종료 연출 중 메뉴(초기화·결과 없음), 무작위 곡(배율 1·NOVA 없음).
// 기록: 임시 폴더 + 합성 입력(저장 안 함). 사용자 기록 폴더는 건드리지 않는다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var stage = Object.FindAnyObjectByType<StageView>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
string userDir = Application.persistentDataPath;
string[] userFilesBefore = Directory.GetFiles(userDir, "best_*");
string tmp = Path.Combine(Path.GetTempPath(), "lov3_stagecam_check");
if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
Directory.CreateDirectory(tmp);
BestRecordStore.Directory = tmp;
Directory.CreateDirectory("Screenshots/stagecam");

string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 60000); }
async System.Threading.Tasks.Task NextFrame() { int f0 = Time.frameCount; await Wait.Until(() => Time.frameCount > f0, 5000); }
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
void AppPause(bool p) => typeof(PlayController).GetMethod("OnApplicationPause", F).Invoke(pc, new object[] { p });
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
var notes = (NoteField)typeof(PlayController).GetField("noteField", F).GetValue(pc);
var hits0 = (Component)typeof(PlayController).GetField("hitEffects", F).GetValue(pc);
var sc = pc.StageCam;
var av = pc.Avatar;

// ---- 고정 요소 지문: 카메라·입력 변환·노트 좌표·판정 기하·HUD ----
string Fingerprint(Chart chart, PlayStyle style)
{
    var sb = new System.Text.StringBuilder();
    sb.Append(cam.projectionMatrix.ToString("F5")).Append(cam.worldToCameraMatrix.ToString("F5")).Append(cam.pixelRect.ToString("F2"));
    // 화면 → 판정 좌표(입력 변환): 화면 격자 35점
    var mi = typeof(PlayController).GetMethod("TryToPlayfield", F);
    var r = cam.pixelRect;
    for (int ix = 0; ix < 7; ix++) for (int iy = 0; iy < 5; iy++)
    {
        var sp = new Vector2(r.x + r.width * (ix + 0.5f) / 7f, r.y + r.height * (iy + 0.5f) / 5f);
        var args = new object[] { sp, null };
        bool ok = (bool)mi.Invoke(pc, args);
        sb.Append(ok ? ((Vector2)args[1]).ToString("F5") : "-");
    }
    // 노트 판정 화면 좌표(처음 12개)
    for (int i = 0; i < Mathf.Min(12, chart.Taps.Count); i++)
    {
        Vector3 w = style == PlayStyle.Circle ? (Vector3)circles.WorldOf(i) : new Vector3(PlayfieldLayout.NormToWorldX(chart.Taps[i].X), PlayfieldLayout.LineY, 0);
        sb.Append(((Vector2)cam.WorldToScreenPoint(w)).ToString("F2"));
    }
    // 플레이필드 판·판정선·가이드(무대 배경 그룹 밖)
    foreach (var sr in stage.GetComponentsInChildren<SpriteRenderer>(true))
        if (!sr.transform.IsChildOf(stage.BackdropRoot) && (stage.ParallaxRoot == null || !sr.transform.IsChildOf(stage.ParallaxRoot))) sb.Append(sr.name).Append(sr.transform.position.ToString("F4")).Append(sr.transform.lossyScale.ToString("F4"));
    // 노트·서클·히트 효과 루트
    foreach (var t in new[] { notes.transform, circles.transform, hits0.transform })
        sb.Append(t.position.ToString("F4")).Append(t.lossyScale.ToString("F4"));
    // HUD
    var corners = new Vector3[4];
    foreach (var rt in new[] { hud.PauseButton, hud.GhostRowRect })
    {
        rt.GetWorldCorners(corners);
        sb.Append(((Vector2)RectTransformUtility.WorldToScreenPoint(cam, corners[0])).ToString("F2"))
          .Append(((Vector2)RectTransformUtility.WorldToScreenPoint(cam, corners[2])).ToString("F2"));
    }
    return sb.ToString();
}

// 화면 아래 줄(플레이필드 바깥 양옆) 픽셀: 가장자리 노출 검사용
List<Color> BottomEdge()
{
    var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
    var canvases = Object.FindObjectsByType<Canvas>().Where(c => c.enabled).ToList();
    foreach (var c in canvases) c.enabled = false;
    cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
    foreach (var c in canvases) c.enabled = true;
    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
    var prev = RenderTexture.active; RenderTexture.active = rt;
    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
    var px = new List<Color>();
    var pr = cam.pixelRect;
    float fieldL = cam.WorldToScreenPoint(new Vector3(-PlayfieldLayout.HalfWidth, 0, 0)).x, fieldR = cam.WorldToScreenPoint(new Vector3(PlayfieldLayout.HalfWidth, 0, 0)).x;
    foreach (int y in new[] { (int)pr.y + 1, (int)pr.y + 6 })
        for (float x = pr.x + 2; x < pr.xMax - 2; x += 4)
            if (x < fieldL - 6 || x > fieldR + 6) px.Add(tex.GetPixel((int)x, y));
    Object.Destroy(tex);
    return px;
}
float MaxDiff(List<Color> a, List<Color> b) { float m = 0; for (int i = 0; i < Mathf.Min(a.Count, b.Count); i++) m = Mathf.Max(m, Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b)); return m; }
float VisibleHalf() => PlayfieldLayout.OrthoSize * cam.aspect;

// 함께 움직임: 무대 바닥·그림자·조명 스프라이트가 확대 중심 기준 같은 변환인지(배율 1 위치를 기억해 비교)
Dictionary<SpriteRenderer, Vector3> stageAt1 = null;
float TogetherErr()
{
    float e = 0;
    foreach (var kv in stageAt1) if (kv.Key != null) e = Mathf.Max(e, Vector2.Distance(kv.Key.transform.position, sc.Map(kv.Value)));
    e = Mathf.Max(e, Mathf.Abs(av.FootWorldY - GhostAvatarView.FloorY));
    return e;
}

await Wait.Until(() => Time.frameCount > 15, 10000);
var problems = new List<string>();
double cdSeconds = (double)typeof(PlayController).GetField("countdownSeconds", F).GetValue(pc);

foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(mode == ScreenMode.FullScreen ? "full" : "16x9")}";
    string diff = style == PlayStyle.Lane ? "어려움" : "쉬움";
    pc.OpenModeMenu();
    if (Mode() != mode) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
    pc.SelectStyle(style);
    pc.OpenModeMenu();
    await RealWait(0.4);
    bool menuWide = sc.Zoom == 1f && stage.BackdropRoot.localScale == Vector3.one && av.transform.localScale == Vector3.one;
    var edgeWide = BottomEdge();
    await RealWait(0.2); // 캔버스를 다시 켠 뒤 레이캐스트 갱신

    // ---- 카운트다운 ----
    Tap(diff == "쉬움" ? hud.Entry.EasyButton : hud.Entry.HardButton, diff);
    double tapAt = Time.realtimeSinceStartupAsDouble;
    var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
    string fpBefore = Fingerprint(chart, style); // 카운트다운 직전(배율 1)
    float zoomAtStart = sc.Zoom;
    if (stageAt1 == null || stageAt1.Keys.Any(k => k == null))
        stageAt1 = av.StageSprites.Where(s => s != null).ToDictionary(s => s, s => s.transform.position);
    var cdZoom = new List<(double t, float z)>();
    int shotN = 0; double nextShot = tapAt;
    bool pausedTested = false; string cdPauseLine = "";
    double settledAt = double.NaN;
    float maxStep = 0, prevZ = sc.Zoom; bool mono = true; double prevT = 0;
    while (State() == "Countdown" || State() == "Paused")
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (State() == "Countdown")
        {
            cdZoom.Add((now, sc.Zoom));
            if (sc.Zoom < prevZ - 1e-5f) mono = false;
            if (sc.LastStepAt > prevT && prevT > 0) maxStep = Mathf.Max(maxStep, (float)((sc.Zoom - prevZ) / (sc.LastStepAt - prevT))); if (sc.LastStepAt > prevT) { prevZ = sc.Zoom; prevT = sc.LastStepAt; }
            if (double.IsNaN(settledAt) && !sc.Moving && sc.Zoom >= StageCamera.CountdownZoom - 1e-4f) settledAt = now;
            if (pausedTested && now >= nextShot && shotN < 4 && (mode == ScreenMode.FullScreen || style == PlayStyle.Circle || true))
            { ScreenCapture.CaptureScreenshot($"Screenshots/stagecam/countdown_{tag}_{shotN}.png"); shotN++; nextShot = now + 0.5; }
        }
        // 카운트다운 중간에 일시정지(버튼) → 0.4초 → 백그라운드 → 복귀 → 재개: 배율 고정, 재개 뒤 카운트다운부터 이어서
        if (!pausedTested && State() == "Countdown" && sc.Zoom > 1.03f)
        {
            pausedTested = true;
            ExecuteEvents.Execute(hud.PauseButton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            float zp = sc.Zoom;
            await RealWait(0.4);
            AppPause(true); await RealWait(0.2); AppPause(false);
            float zAfter = sc.Zoom;
            string st = State();
            typeof(PlayController).GetMethod("Resume", F).Invoke(pc, null);
            await NextFrame();
            cdPauseLine = $"카운트다운 일시정지·백그라운드: 상태 {st}, 배율 {zp:0.000}→{zAfter:0.000}(멈춤), 재개 → {State()}";
            if (!(st == "Paused" && Mathf.Abs(zAfter - zp) < 1e-4f && State() == "Countdown")) problems.Add($"{tag}: {cdPauseLine}");
            cdZoom.Clear(); prevZ = sc.Zoom; prevT = 0; settledAt = double.NaN;
            tapAt = Time.realtimeSinceStartupAsDouble; nextShot = tapAt;
            continue;
        }
        await NextFrame();
    }
    double playAt = Time.realtimeSinceStartupAsDouble;
    ScreenCapture.CaptureScreenshot($"Screenshots/stagecam/countdown_{tag}_play.png");
    double cdLen = playAt - tapAt;
    double margin = playAt - settledAt;
    // 첫 노트가 화면에 보이기 시작하는 곡 시각(노트·서클 중 첫 활성 스프라이트)
    double firstNoteVisibleSong = double.NaN; float zoomAtFirstNote = float.NaN;
    var nfRoot = style == PlayStyle.Circle ? circles.transform : notes.transform;
    double t0Wait = Time.realtimeSinceStartupAsDouble;
    while (Time.realtimeSinceStartupAsDouble - t0Wait < 20 && double.IsNaN(firstNoteVisibleSong))
    {
        if (nfRoot.GetComponentsInChildren<SpriteRenderer>(false).Any(r => r.enabled && cam.pixelRect.Contains(cam.WorldToScreenPoint(r.bounds.center))))
        { firstNoteVisibleSong = clock.Now; zoomAtFirstNote = sc.Zoom; }
        await NextFrame();
    }
    string fpAfter = Fingerprint(chart, style); // 카운트다운 직후(배율 CountdownZoom)
    float zPlay = sc.Zoom;
    bool coversCd = stage.BackdropCovers(VisibleHalf());
    var edgeCd = BottomEdge();
    float togetherCd = TogetherErr();

    // 플레이: 첫 노트 하나만 합성 입력(기록 저장 안 함). 중간에 백그라운드 → 복귀 → 재개
    pi.Inject(new PressInput.Press { Realtime = Time.realtimeSinceStartupAsDouble, ScreenPosition = cam.pixelRect.center, FingerId = 0 });
    await RealWait(1.5);
    AppPause(true);
    string bgState = State(); float bgZoom = sc.Zoom;
    await RealWait(0.3);
    AppPause(false);
    typeof(PlayController).GetMethod("Resume", F).Invoke(pc, null);
    await NextFrame();
    string playBgLine = $"플레이 중 백그라운드: {bgState}, 배율 {bgZoom:0.000} → 재개 {State()} {sc.Zoom:0.000}";
    if (!(bgState == "Paused" && State() == "Playing" && sc.Zoom == bgZoom)) problems.Add($"{tag}: {playBgLine}");

    // 플레이 중 배율 고정(후렴 무브 없음)
    float playMin = float.MaxValue, playMax = 0;
    while (State() == "Playing") { playMin = Mathf.Min(playMin, sc.Zoom); playMax = Mathf.Max(playMax, sc.Zoom); await NextFrame(); }

    // ---- 곡 종료 연출 ----
    var recs = (List<JudgeRecord>)typeof(PlayController).GetField("records", F).GetValue(pc);
    string outroState = State();
    int judgedAtOutro = recs.Count;
    int finalizeAtOutro = pc.RunFinalizeCount, showAtOutro = pc.RunResultShowCount;
    bool resultHiddenAtOutro = !hud.Result.IsOpen;
    double outroAt = Time.realtimeSinceStartupAsDouble;
    var outroZ = new List<float>();
    int oShot = 0; double nextO = outroAt;
    bool outroBgTested = false, outroMono = true; float oPrev = sc.Zoom, oMaxStep = 0; double oPrevT = 0;
    bool coversOutro = true; float togetherOutro = 0; bool insideOutro = true;
    string fpOutro = null; List<Color> edgeOutro = null;
    while (State() == "Outro")
    {
        double now = Time.realtimeSinceStartupAsDouble;
        outroZ.Add(sc.Zoom);
        if (sc.Zoom < oPrev - 1e-5f) outroMono = false;
        if (sc.LastStepAt > oPrevT) { if (oPrevT > 0) oMaxStep = Mathf.Max(oMaxStep, (float)((sc.Zoom - oPrev) / (sc.LastStepAt - oPrevT))); oPrev = sc.Zoom; oPrevT = sc.LastStepAt; }
        coversOutro &= stage.BackdropCovers(VisibleHalf());
        insideOutro &= av.InsideStage;
        togetherOutro = Mathf.Max(togetherOutro, TogetherErr());
        if (now >= nextO && oShot < 4) { ScreenCapture.CaptureScreenshot($"Screenshots/stagecam/outro_{tag}_{oShot}.png"); oShot++; nextO = now + 0.3; }
        if (!outroBgTested && now - outroAt > 0.3)
        {
            outroBgTested = true;
            typeof(PlayController).GetMethod("End", F).Invoke(pc, null); // 중복 호출: 무시돼야
            AppPause(true); AppPause(false);                             // 백그라운드: 종료 연출은 그대로 이어짐
        }
        if (!sc.Moving && sc.Zoom >= StageCamera.OutroZoom - 1e-4f && fpOutro == null) { fpOutro = Fingerprint(chart, style); edgeOutro = BottomEdge(); }
        await NextFrame();
    }
    double outroLen = Time.realtimeSinceStartupAsDouble - outroAt;
    await NextFrame();
    string fpResult = Fingerprint(chart, style);
    ScreenCapture.CaptureScreenshot($"Screenshots/stagecam/result_{tag}.png");
    await RealWait(0.5);
    bool resultOpen = hud.Result.IsOpen && State() == "Ended";
    int finalizeCount = pc.RunFinalizeCount, showCount = pc.RunResultShowCount;
    bool resultWide = sc.Zoom == 1f && !av.gameObject.activeSelf;
    string outcome = pc.LastOutcome;
    var g = pc.Ghost;
    var sk = (ScoreKeeper)typeof(PlayController).GetField("score", F).GetValue(pc);
    string expectOutcome = Versus.Outcome(sk.DisplayScore, g.FinalScore).ToString();
    string vs = hud.Result.VersusText;

    // ---- 재도전: 배율 1부터 다시, 카운트다운 중 메뉴 → 초기화 ----
    await RealWait(0.4);
    Tap(hud.Result.RetryButton, "같은 상대와 다시 도전");
    await NextFrame();
    string retryState = State(); float retryZoom0 = sc.Zoom;
    bool retryReset = pc.RunFinalizeCount == 0 && pc.RunResultShowCount == 0 && pc.LastOutcome == null;
    await RealWait(0.7);
    float retryMid = sc.Zoom;
    pc.OpenModeMenu();
    await NextFrame();
    bool menuReset = sc.Zoom == 1f && stage.BackdropRoot.localScale == Vector3.one && av.transform.localScale == Vector3.one && State() == "Choosing";

    // ---- 종료 연출 중 메뉴(한 조합만, End로 바로 종료) ----
    string outroMenuLine = "";
    if (tag == "lane_full" || tag == "circle_16x9")
    {
        await RealWait(0.4);
        Tap(diff == "쉬움" ? hud.Entry.EasyButton : hud.Entry.HardButton, diff);
        await Wait.Until(() => State() == "Playing", 6000);
        pi.Inject(new PressInput.Press { Realtime = Time.realtimeSinceStartupAsDouble, ScreenPosition = cam.pixelRect.center, FingerId = 0 });
        await RealWait(0.3);
        typeof(PlayController).GetMethod("End", F).Invoke(pc, null);
        string st1 = State(); int fin1 = pc.RunFinalizeCount;
        await RealWait(0.4);
        float zMid = sc.Zoom;
        pc.OpenModeMenu();
        await RealWait(1.6); // 연출이 계속됐다면 결과가 떴을 시간
        outroMenuLine = $"종료 연출 중 메뉴: {st1}(확정 {fin1}회) 배율 {zMid:0.000} → {State()} 배율 {sc.Zoom:0.000}, 결과 화면 {hud.Result.IsOpen}·표시 {pc.RunResultShowCount}회, 진입 화면 {hud.Entry.IsOpen}";
        if (!(st1 == "Outro" && fin1 == 1 && zMid > StageCamera.CountdownZoom && State() == "Choosing" && sc.Zoom == 1f && !hud.Result.IsOpen && pc.RunResultShowCount == 0 && hud.Entry.IsOpen))
            problems.Add($"{tag}: {outroMenuLine}");
    }

    float zMaxCd = cdZoom.Count > 0 ? cdZoom.Max(x => x.z) : 0;
    double cdMove = System.Math.Max(0.2, cdSeconds - (double)typeof(PlayController).GetField("countdownSettle", F).GetValue(pc));
    double oMove = (double)typeof(PlayController).GetField("outroMoveSeconds", F).GetValue(pc);
    float cdPeak = (float)(1.875 * (StageCamera.CountdownZoom - 1f) / cdMove), outroPeak = (float)(1.875 * (StageCamera.OutroZoom - StageCamera.CountdownZoom) / oMove);
    bool cdOk = menuWide && zoomAtStart == 1f && mono && System.Math.Abs(zMaxCd - StageCamera.CountdownZoom) < 1e-4f && margin >= 0.2 && maxStep <= cdPeak * 1.1f
                && System.Math.Abs(cdLen - cdSeconds) < 0.1 && zoomAtFirstNote == StageCamera.CountdownZoom && zPlay == StageCamera.CountdownZoom;
    bool fixedOk = fpBefore == fpAfter && fpAfter == fpOutro && fpOutro == fpResult;
    // 무대 그림(시차로 일부만 확대·이동)이 있으면 아래 줄 색은 의도적으로 조금 바뀐다 → 덮임(BackdropCovers: 관객 바닥 + 그림 네 변)만 본다
    bool pixelsSame = MaxDiff(edgeWide, edgeCd) < 0.03f && edgeOutro != null && MaxDiff(edgeWide, edgeOutro) < 0.03f;
    bool edgeOk = coversCd && coversOutro && (stage.Backdrop != null ? edgeOutro != null : pixelsSame);
    bool outroOk = outroState == "Outro" && judgedAtOutro == chart.Taps.Count && finalizeAtOutro == 1 && showAtOutro == 0 && resultHiddenAtOutro
                   && outroMono && oMaxStep <= outroPeak * 1.1f && outroZ.Max() >= StageCamera.OutroZoom - 1e-4f && insideOutro && togetherOutro < 0.01f
                   && resultOpen && finalizeCount == 1 && showCount == 1 && resultWide && outcome == expectOutcome && pc.LastRunSkippedRecord
                   && outroLen > 1.0 && outroLen < 1.6;
    bool playOk = playMin == StageCamera.CountdownZoom && playMax == StageCamera.CountdownZoom && togetherCd < 0.01f;
    bool flowOk = retryState == "Countdown" && retryZoom0 < 1.01f && retryReset && retryMid > 1f && menuReset;

    log.AppendLine($"[{tag}] {diff}");
    log.AppendLine($"  카운트다운: 메뉴 배율 1 {menuWide}, 시작 {zoomAtStart:0.000} → 최대 {zMaxCd:0.000}(단조 {mono}, 최대 속도 {maxStep:0.000}/s ≤ 이론 최대 {cdPeak:0.000}/s), 멈춘 뒤 플레이까지 {margin:0.00}s, 카운트다운 {cdLen:0.00}s(설정 {cdSeconds:0.00}s)");
    log.AppendLine($"    첫 노트 노출: 플레이 시작 뒤 곡 시각 {firstNoteVisibleSong:0.00}s(첫 노트 {chart.Taps[0].Time:0.00}s), 그때 배율 {zoomAtFirstNote:0.000}; 플레이 중 배율 {playMin:0.000}~{playMax:0.000}");
    log.AppendLine($"  {cdPauseLine}");
    log.AppendLine($"  {playBgLine}");
    log.AppendLine($"  고정 요소(카메라·입력 변환 35점·노트 화면 좌표 12개·플레이필드 판·노트/서클/히트 루트·HUD) 직전=직후=종료 연출=결과: {fpBefore == fpAfter}/{fpAfter == fpOutro}/{fpOutro == fpResult}");
    log.AppendLine($"  가장자리: 관객 바닥 덮음 카운트다운 {coversCd}·종료 {coversOutro}, 화면 아래 줄 색 차이(배율 1 대비) {MaxDiff(edgeWide, edgeCd):0.000}/{(edgeOutro == null ? -1 : MaxDiff(edgeWide, edgeOutro)):0.000}, 픽셀 {edgeWide.Count}");
    log.AppendLine($"  함께 움직임(바닥·그림자·조명 스프라이트 위치, 발 높이) 오차 카운트다운 {togetherCd * 100:0.00}cm, 종료 연출 최대 {togetherOutro * 100:0.00}cm, 종료 중 무대 안 {insideOutro}");
    log.AppendLine($"  종료: 진입 상태 {outroState}, 그때 판정 {judgedAtOutro}/{chart.Taps.Count}, 확정 {finalizeAtOutro}회·결과 {showAtOutro}회·결과 화면 숨김 {resultHiddenAtOutro}; 연출 {outroLen:0.00}s, 배율 최대 {outroZ.Max():0.000}(단조 {outroMono}, 최대 속도 {oMaxStep:0.000}/s ≤ 이론 최대 {outroPeak:0.000}/s), End 재호출·백그라운드 {outroBgTested}");
    log.AppendLine($"    → 결과 화면 {resultOpen}, 확정 {finalizeCount}회·결과 표시 {showCount}회, 결과 뒤 배율 1·NOVA 숨김 {resultWide}, 승패 {outcome}(기대 {expectOutcome}) '{vs}', 기록 건너뜀 {pc.LastRunSkippedRecord}");
    log.AppendLine($"  재도전: {retryState}, 시작 배율 {retryZoom0:0.000}, 확정·표시 횟수 초기화 {retryReset}, 0.7s 뒤 {retryMid:0.000} → 메뉴로 초기화 {menuReset}");
    if (outroMenuLine != "") log.AppendLine($"  {outroMenuLine}");
    if (!cdOk) problems.Add($"{tag}: 카운트다운 연출");
    if (!fixedOk) problems.Add($"{tag}: 고정 요소가 바뀜");
    if (!edgeOk) problems.Add($"{tag}: 가장자리");
    if (!outroOk) problems.Add($"{tag}: 종료 연출");
    if (!playOk) problems.Add($"{tag}: 플레이 중 배율/함께 움직임");
    if (!flowOk) problems.Add($"{tag}: 재도전·메뉴 초기화");
}

// 무작위 곡: 연출 없음(배율 1, NOVA 없음, 카운트다운 없음)
pc.OpenModeMenu();
if (Mode() != ScreenMode.FullScreen) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
await RealWait(0.4);
Tap(hud.Entry.RandomButton, "무작위 곡");
await RealWait(0.5);
string randomLine = $"무작위 곡: {pc.CurrentSongId}, 상태 {State()}, 고스트 {(pc.Ghost == null ? "없음" : "있음")}, 배율 {sc.Zoom:0.000}, NOVA {av.gameObject.activeInHierarchy}";
if (State() != "Playing" || pc.Ghost != null || sc.Zoom != 1f || av.gameObject.activeInHierarchy) problems.Add(randomLine);
typeof(PlayController).GetMethod("End", F).Invoke(pc, null); // 무작위 곡은 연출 없이 바로 결과
string randomEnd = $"무작위 곡 종료: {State()}, 결과 화면 {hud.Result.IsOpen}, 배율 {sc.Zoom:0.000}, 결과 표시 {pc.RunResultShowCount}회";
if (!(State() == "Ended" && hud.Result.IsOpen && sc.Zoom == 1f && pc.RunResultShowCount == 1)) problems.Add(randomEnd);

pc.OpenModeMenu();
BestRecordStore.Directory = null;
var userFilesAfter = Directory.GetFiles(userDir, "best_*");
log.AppendLine(randomLine);
log.AppendLine(randomEnd);
log.AppendLine($"사용자 기록 폴더 best_* 전 {userFilesBefore.Length}개 → 후 {userFilesAfter.Length}개");
log.AppendLine(problems.Count == 0 ? "문제 없음" : "문제:\n  " + string.Join("\n  ", problems));
Directory.Delete(tmp, true);
return log.ToString();
