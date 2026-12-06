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
// 고스트 대전 검수(Play Mode). 공연자는 플레이필드 배경 무대 위(노트·판정선·수축 링 뒤)에 있다.: 기본/서클 × 전체 화면/16:9.
// 진입(상대 줄) → 난이도 버튼(레이캐스트 확인 후 클릭) → 카운트다운(입력 무시) → 플레이(합성 입력, HUD 점수 차 = 플레이어 − 고스트)
// → 일시정지/재개(1초 되감기: 고스트 점수 유지) → 결과(승패·점수 차, 같은 상대와 다시 도전) → 재도전(고스트 0부터, 같은 곡 위치 = 같은 점수)
// 마지막에 무작위 곡(고스트·카운트다운 없음)과 설정 열기·닫기.
// 기록: BestRecordStore를 임시 폴더로 돌리고, 그 안에 감시 기록(이전 버전 파일 + 같은 버전 높은 점수)을 둔다. 실제 사용자 폴더는 건드리지 않는다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
string userDir = Application.persistentDataPath;
string[] userFilesBefore = Directory.GetFiles(userDir, "best_*");
string tmp = Path.Combine(Path.GetTempPath(), "lov3_ghost_check");
if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
Directory.CreateDirectory(tmp);
BestRecordStore.Directory = tmp;

string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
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

// ---- 무대 공연자 검사(우측 바깥 배치 가정을 대신하는 레이어·시인성 조건) ----
// 시인성: 노트·HUD·히트 효과를 잠깐 끄고 카메라를 직접 그려, 공연자 영역(춤 루프 전체 경계 ∩ 플레이필드)의 밝기 98번째 백분위를 잰다.
// 기준(WCAG 비텍스트 대비 3:1): 가장 어두운 전경색(동시 노트·서클 테두리 #b9a8ff, 수축 링 #3fd0c9보다 어두움)과의 대비 ≥ 3.
float Lin(float c) => c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
float Lum(Color c) => 0.2126f * Lin(c.r) + 0.7152f * Lin(c.g) + 0.0722f * Lin(c.b);
float fgMin = new[] { "#f4f1ff", "#b9a8ff", "#3fd0c9" }.Min(h => Lum(SpriteFactory.Hex(h)));
(float p98, float max, Color fieldPx) MeasurePerformer()
{
    var hide = new List<GameObject>();
    foreach (var n in new[] { "noteField", "circleField", "hitEffects" })
    {
        var c = (Component)typeof(PlayController).GetField(n, F).GetValue(pc);
        if (c != null && c.gameObject.activeSelf) { hide.Add(c.gameObject); c.gameObject.SetActive(false); }
    }
    var canvases = Object.FindObjectsByType<Canvas>().Where(c => c.enabled).ToList();
    foreach (var c in canvases) c.enabled = false;
    var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
    cam.targetTexture = rt;
    cam.Render();
    var b = pc.Avatar.PoseSweepBounds;
    Vector2 a0 = cam.WorldToScreenPoint(new Vector3(Mathf.Max(b.min.x, -PlayfieldLayout.HalfWidth), b.min.y, 0));
    Vector2 a1 = cam.WorldToScreenPoint(new Vector3(Mathf.Min(b.max.x, PlayfieldLayout.HalfWidth), Mathf.Min(b.max.y, PlayfieldLayout.OrthoSize), 0));
    Vector2 fp = cam.WorldToScreenPoint(new Vector3(-PlayfieldLayout.HalfWidth + 0.5f, 3.5f, 0));
    cam.targetTexture = null;
    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
    var prev = RenderTexture.active; RenderTexture.active = rt;
    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
    foreach (var g in hide) g.SetActive(true);
    foreach (var c in canvases) c.enabled = true;
    var ls = new List<float>();
    for (int y = Mathf.Max(0, (int)a0.y); y < Mathf.Min(tex.height, (int)a1.y); y += 2)
        for (int x = Mathf.Max(0, (int)a0.x); x < Mathf.Min(tex.width, (int)a1.x); x += 2) ls.Add(Lum(tex.GetPixel(x, y)));
    var field = tex.GetPixel((int)fp.x, (int)fp.y);
    Object.Destroy(tex);
    ls.Sort();
    return (ls[(int)(ls.Count * 0.98f)], ls[ls.Count - 1], field);
}

// ---- NOVA 클립 춤 일관성: 매 프레임 오른손·왼발가락 위치(아바타 기준 좌표 = 무대 카메라 확대와 무관)를 곡 시각과 함께 기록 ----
// pass: 0 첫 플레이(일시정지 전), 1 재개(1초 되감기) 뒤, 2 같은 상대 재도전, 3 카운트다운(키 = 남은 시간), 4 종료 연출
var samples = new List<(int pass, double t, Vector3 hand, Vector3 toe, float move, double rt, double song)>();
int recPass = -1;
System.Func<Animator> novaAnimator = () => pc.Avatar.GetComponentInChildren<Animator>();
UnityEngine.Events.UnityAction rec = () =>
{
    if (recPass < 0 || pc.Avatar == null || !pc.Avatar.HasModel || !pc.Avatar.gameObject.activeInHierarchy) return;
    var st = State();
    var an = novaAnimator();
    var at = pc.Avatar.transform;
    double key;
    int pass = recPass;
    if (st == "Countdown") { pass = recPass == 2 ? 5 : 3; key = (double)typeof(PlayController).GetField("countdownEnd", F).GetValue(pc) - Time.realtimeSinceStartupAsDouble; }
    else if (st == "Playing") key = clock.Now;
    else if (st == "Outro") { pass = 4; key = Time.realtimeSinceStartupAsDouble; }
    else return;
    if (st != "Outro") key = pc.Avatar.LastBeats; // 자세를 정한 박 그대로(렌더 시점 시계 읽기와 Tick 시점 차이를 없앤다)
    samples.Add((pass, key, at.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.RightHand).position), at.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftToes).position), pc.Avatar.ChorusMoveWeight, Time.realtimeSinceStartupAsDouble, clock.Now));
};
Application.onBeforeRender += rec;
// 기준 표본(ref)을 시각 t에서 선형 보간한 위치와 비교: 중앙값·최대 차이(아바타 좌표, 플레이필드 단위)
// 보간 오차를 줄이려고 기준 표본 간격이 한 프레임(≤ 20ms)인 곳만 쓴다
(int n, float med, float p95, float max) Compare(IEnumerable<int> refPasses, int pass, double lo = double.NegativeInfinity, double hi = double.PositiveInfinity)
{
    var R = samples.Where(x => refPasses.Contains(x.pass)).OrderBy(x => x.t).ToList();
    var d = new List<float>();
    foreach (var x in samples.Where(x => x.pass == pass && x.t >= lo && x.t <= hi))
    {
        int j = R.FindIndex(r => r.t >= x.t);
        if (j <= 0 || R[j].t - R[j - 1].t > 0.05) continue; // 박 단위(150 BPM 한 프레임 ≈ 0.04박)
        float w = (float)((x.t - R[j - 1].t) / (R[j].t - R[j - 1].t));
        d.Add(Mathf.Max(Vector3.Distance(x.hand, Vector3.Lerp(R[j - 1].hand, R[j].hand, w)), Vector3.Distance(x.toe, Vector3.Lerp(R[j - 1].toe, R[j].toe, w))));
    }
    d.Sort();
    return (d.Count, d.Count > 0 ? d[d.Count / 2] : -1, d.Count > 0 ? d[(int)(d.Count * 0.95f)] : -1, d.Count > 0 ? d[d.Count - 1] : -1);
}

await Wait.Until(() => Time.frameCount > 15, 10000);
double[] deltas = { 0.004, -0.021, 0.012, 0.058, -0.006, 0.0, 0.031, -0.067, 0.015, -0.002 };
var problems = new List<string>();

bool SwapDiff = File.Exists("Temp/ghost_check_swap");
foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    string tag = $"{(style == PlayStyle.Lane ? "lane" : "circle")}_{(mode == ScreenMode.FullScreen ? "full" : "16x9")}";
    string diff = (style == PlayStyle.Lane) != SwapDiff ? "어려움" : "쉬움"; // A = 기본 어려움·서클 쉬움, B(SwapDiff) = 기본 쉬움·서클 어려움
    pc.OpenModeMenu();
    if (Mode() != mode) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
    pc.SelectStyle(style);

    // 감시 기록(임시 폴더): 이전 버전 파일 + 같은 버전 높은 점수
    var file = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));
    string ver = ChartVersion.Of(file.ToChart(diff));
    string key = BestRecordStore.KeyOf("edm", diff) + PlayStyles.RecordSuffix(style);
    File.WriteAllText(BestRecordStore.LegacyPathOf(key), "{\"key\":\"" + key + "\",\"score\":999999}");
    BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 990_000, cumulative = new long[0], chartVersion = ver });
    // 바로 전 채보 버전(도입 익히기 추가 전, 2026-12-05)의 최고 기록(높은 점수): 그대로 남고, 새 채보와 비교되지 않아야 한다
    var rework = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText("Reviews/edm.before-intro-teach.json"));
    string oldVer = ChartVersion.Of(rework.ToChart(diff));
    BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 999_000, cumulative = new long[0], chartVersion = oldVer });
    string oldBefore = File.ReadAllText(BestRecordStore.PathOf(key, oldVer));
    string legacyBefore = File.ReadAllText(BestRecordStore.LegacyPathOf(key));
    string bestBefore = File.ReadAllText(BestRecordStore.PathOf(key, ver));
    pc.OpenModeMenu();
    await RealWait(0.3);
    string entryGhost = hud.Entry.GhostStrip.gameObject.activeInHierarchy ? hud.Entry.GhostTargetText : "(상대 줄 없음)";
    if (style == PlayStyle.Lane || mode == ScreenMode.SixteenNine) await Shot($"Screenshots/ghost_entry_{tag}.png");

    // 시작: 난이도 버튼 1탭 → 카운트다운
    samples.Clear(); recPass = 0;
    Tap(diff == "쉬움" ? hud.Entry.EasyButton : hud.Entry.HardButton, diff);
    await RealWait(0.15);
    string s0 = State();
    var g = pc.Ghost;
    if (s0 != "Countdown" || g == null) problems.Add($"{tag}: 시작 후 상태 {s0}, 고스트 {(g == null ? "없음" : g.Record.name)}");
    var chart = (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
    var cdNumbers = new HashSet<string> { hud.CountdownText };
    // 카운트다운 중 입력: 무시돼야 한다
    pi.Inject(new PressInput.Press { Realtime = Time.realtimeSinceStartupAsDouble, ScreenPosition = ScreenOf(chart, 0, style), FingerId = 0 });
    if (style == PlayStyle.Lane || mode == ScreenMode.SixteenNine) await Shot($"Screenshots/ghost_countdown_{tag}.png");
    while (State() == "Countdown") { cdNumbers.Add(hud.CountdownText); await Wait.Until(() => true, 100); await RealWait(0.05); }
    var recs = (List<JudgeRecord>)typeof(PlayController).GetField("records", F).GetValue(pc);
    int judgedAtStart = recs.Count;
    bool avatarOn = pc.Avatar.gameObject.activeInHierarchy;

    // 플레이: 합성 입력. 점수 차 글자와 고스트 위치 점수를 확인
    int diffChecks = 0, diffBad = 0, avatarOut = 0, avatarChecks = 0, footBad = 0;
    float hudRight = 0, fieldLeftPx = 0; int hudOverflow = 0;
    float minAvatarY = float.MaxValue, maxFootGap = 0, worstP98 = 0, worstMax = 0; Color fieldPx = default;
    var skip = new HashSet<int> { 9, 10, 11 };
    bool novaFrozen = false;
    double introShotAt = chart.Sections.First().Start + 2.0;
    bool introShot = false;
    string pauseLine = "";
    int ghostAt20 = -1; double t20 = chart.Taps[Mathf.Min(20, chart.Taps.Count - 1)].Time + 0.05;
    bool shot = false;
    for (int i = 0; i < chart.Taps.Count; i++)
    {
        if (skip.Contains(i)) continue;
        double target = chart.Taps[i].Time + deltas[i % deltas.Length] + pc.InputOffset;
        await Wait.Until(() => clock.Now >= target || State() != "Playing", 120000);
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = ScreenOf(chart, i, style), FingerId = i % 2 });
        await RealWait(0.02);
        var sk = (ScoreKeeper)typeof(PlayController).GetField("score", F).GetValue(pc);
        string expect = Versus.DiffText(sk.DisplayScore - g.Score);
        diffChecks++; if (hud.GhostDiffText != expect || g.Score != g.ScoreAt(g.Reached)) diffBad++;
        avatarChecks++;
        // 무대 안(좌우 플레이필드 안, 판정선 위): 실제 메시 경계로 매 입력마다
        var vb = pc.Avatar.VisibleBounds;
        if (vb.min.y < PlayfieldLayout.LineY + 0.15f || vb.min.x < -PlayfieldLayout.HalfWidth || vb.max.x > PlayfieldLayout.HalfWidth || vb.min.z <= 0) avatarOut++;
        minAvatarY = Mathf.Min(minAvatarY, vb.min.y);
        float gap = Mathf.Abs(pc.Avatar.FootGap); maxFootGap = Mathf.Max(maxFootGap, gap); if (gap > 0.02f) footBad++;
        if (ghostAt20 < 0 && clock.Now >= t20) ghostAt20 = g.ScoreAt(t20);
        if (!introShot && clock.Now >= introShotAt) { introShot = true; await Shot($"Screenshots/nova_clip/intro_{tag}.png"); }

        if (i == 14)
        {
            // 일시정지 → 0.5초 → 재개(1초 되감기): 고스트·플레이어 점수가 그대로여야 한다
            ExecuteEvents.Execute(hud.PauseButton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
            double tp = clock.Now; int gp = g.Score, gj = g.JudgedCount, pp = sk.DisplayScore;
            await RealWait(0.05);
            var handPaused = novaAnimator().GetBoneTransform(HumanBodyBones.RightHand).position;
            await RealWait(0.45);
            novaFrozen = Vector3.Distance(handPaused, novaAnimator().GetBoneTransform(HumanBodyBones.RightHand).position) < 1e-5f;
            bool frozen = State() == "Paused" && System.Math.Abs(clock.Now - tp) < 0.02 && g.Score == gp && novaFrozen;
            recPass = 1;
            typeof(PlayController).GetMethod("Resume", F).Invoke(pc, null);
            await RealWait(0.1);
            double back = tp - clock.Now;
            int gAfter = g.Score, jAfter = g.JudgedCount;
            bool kept = g.Score == gp && g.JudgedCount == gj && sk.DisplayScore == pp;
            await Wait.Until(() => clock.Now >= tp + 0.6, 5000);
            bool resumed = g.Reached >= tp + 0.5 && g.Score >= gp;
            pauseLine = $"일시정지: 멈춤 {frozen}, 되감기 {back:0.00}s, 재개 직후 고스트 {gp:N0}→{gAfter:N0}·판정 수 {gj}→{jAfter}·플레이어 {pp:N0} 유지 {kept}, 이후 진행 {resumed}";
            if (!(frozen && kept && resumed && back > 0.8)) problems.Add($"{tag}: {pauseLine}");
        }
        if (!shot && chart.Taps[i].Time > chart.Sections.First(s => s.IsChorus).Start + 1.0 && (style == PlayStyle.Lane || mode == ScreenMode.SixteenNine || true))
        {
            shot = true;
            await Shot($"Screenshots/ghost_stage_chorus_{tag}.png");
            // HUD 고스트 줄이 플레이필드 왼쪽 경계를 넘지 않는지(글자가 칸보다 넓지 않은지 포함)
            {
                var rr = hud.GhostRowRect; var corners = new Vector3[4];
                float right = float.MinValue;
                foreach (var rt in rr.GetComponentsInChildren<RectTransform>())
                {
                    rt.GetWorldCorners(corners);
                    right = Mathf.Max(right, RectTransformUtility.WorldToScreenPoint(cam, corners[2]).x);
                    var tx = rt.GetComponent<Text>();
                    if (tx != null && tx.preferredWidth > rt.rect.width + 0.5f) hudOverflow++;
                }
                hudRight = right; fieldLeftPx = cam.WorldToScreenPoint(new Vector3(-PlayfieldLayout.HalfWidth, 0, 0)).x;
            }
            for (int k = 0; k < 3; k++)
            {
                var mres = MeasurePerformer();
                if (mres.p98 > worstP98) worstP98 = mres.p98;
                worstMax = Mathf.Max(worstMax, mres.max); fieldPx = mres.fieldPx;
                await RealWait(0.13); // 박 안의 다른 위치(150BPM 한 박 0.4초)
            }
        }
    }
    await Wait.Until(() => State() == "Outro" || State() == "Ended", 30000);
    if (State() == "Outro") await Shot($"Screenshots/nova_clip/outro_{tag}.png");
    await Wait.Until(() => State() == "Ended", 30000);
    var sc = (ScoreKeeper)typeof(PlayController).GetField("score", F).GetValue(pc);
    int player = sc.DisplayScore, ghostFinal = g.FinalScore;
    string novaLine = "";
    var expectedGhost = new GhostRun(GhostFactory.Sample(chart, "edm", diff, PlayStyles.StyleName(style), ver), chart).FinalScore;
    string vs = hud.Result.VersusText, retry = hud.Result.RetryText;
    bool outcomeOk = vs.StartsWith(Versus.Outcome(player, ghostFinal) == VersusOutcome.Win ? "승리" : Versus.Outcome(player, ghostFinal) == VersusOutcome.Lose ? "패배" : "무승부")
                     && vs.Contains(Versus.DiffText(player - ghostFinal)) && ghostFinal == expectedGhost && g.Score == ghostFinal;
    if (!outcomeOk) problems.Add($"{tag}: 결과 글자 {vs} / 플레이어 {player} 고스트 {ghostFinal} 기대 {expectedGhost}");
    if (style == PlayStyle.Lane || mode == ScreenMode.SixteenNine) await Shot($"Screenshots/ghost_result_{tag}.png");

    // 같은 상대와 다시 도전(결과 화면이 뜬 뒤)
    await RealWait(0.4);
    recPass = 2;
    Tap(hud.Result.RetryButton, "같은 상대와 다시 도전");
    await RealWait(0.15);
    var g2 = pc.Ghost;
    string retryState = State();
    bool reset = g2 != null && g2.Score == 0 && g2.Record.name == g.Record.name && pc.CurrentSongId == "edm" && pc.CurrentDifficulty == diff && pc.CurrentStyle == style;
    await Wait.Until(() => State() == "Playing", 5000);
    await Wait.Until(() => clock.Now >= t20 + 0.05, 30000);
    bool sameAt20 = g2.ScoreAt(t20) == ghostAt20 && g2.Score == g2.ScoreAt(g2.Reached);
    recPass = -1;
    // NOVA 일관성: 되감기 뒤·재도전의 같은 곡 시각 자세 = 첫 플레이 자세, 재도전 카운트다운 = 첫 카운트다운(남은 시간 기준)
    var chorusSec = chart.Sections.First(s => s.IsChorus);
    var cRewind = Compare(new[] { 0 }, 1);
    var cRetry = Compare(new[] { 0, 1 }, 2);
    var cCount = Compare(new[] { 3 }, 5);
    var moves = samples.Where(x => x.pass == 0 || x.pass == 1).ToList();
    float moveIntro = moves.Where(x => x.song < chorusSec.Start - 0.5).Select(x => x.move).DefaultIfEmpty(-1).Max();
    float moveChorus = moves.Where(x => x.song > chorusSec.Start + 0.5 && x.song < chorusSec.End - 0.1).Select(x => x.move).DefaultIfEmpty(-1).Min();
    float moveOutro = samples.Where(x => x.pass == 4).Select(x => x.move).DefaultIfEmpty(-1).Max();
    // 끊김 검사(손 속도 = 프레임 간 이동 ÷ 실시간 간격, 긴 프레임에 덜 민감): 전환 지점의 속도가 판 전체 99번째 백분위의 1.5배 이하
    var seq = samples.Where(x => x.pass == 3 || x.pass == 0 || x.pass == 1 || x.pass == 4).OrderBy(x => x.rt).ToList();
    var speeds = new List<(float v, double rt)>();
    for (int k = 1; k < seq.Count; k++) { double dt = seq[k].rt - seq[k - 1].rt; if (dt > 1e-4 && dt < 0.1) speeds.Add(((float)(Vector3.Distance(seq[k].hand, seq[k - 1].hand) / dt), seq[k].rt)); }
    var sortedV = speeds.Select(x => x.v).OrderBy(x => x).ToList();
    float p99 = sortedV.Count > 0 ? sortedV[(int)(sortedV.Count * 0.99f)] : 0;
    float SpeedNear(System.Func<(int pass, double t, Vector3 hand, Vector3 toe, float move, double rt, double song), bool> at, double win)
    {
        var hit = seq.FirstOrDefault(at);
        if (hit.rt == 0) return -1;
        return speeds.Where(x => System.Math.Abs(x.rt - hit.rt) <= win).Select(x => x.v).DefaultIfEmpty(0).Max();
    }
    float vStart = SpeedNear(x => x.pass == 0, 0.1);                                   // 카운트다운 → 음악
    float vChorus = SpeedNear(x => (x.pass == 0 || x.pass == 1) && x.song >= chorusSec.Start - 0.4, 0.5); // 도입 → 후렴 섞기
    float vChorusOut = SpeedNear(x => (x.pass == 0 || x.pass == 1) && x.song >= chorusSec.End, 0.5);       // 후렴 → 마무리
    float vOutro = SpeedNear(x => x.pass == 4, 0.1);                                   // 종료 연출 진입
    bool smooth = new[] { vStart, vChorus, vChorusOut, vOutro }.All(v => v >= 0 && v <= p99 * 1.5f);
    novaLine = $"NOVA 클립 춤 {pc.Avatar.UsesClips}(도입 {pc.Avatar.IntroDance?.Name} 곡 {pc.Avatar.IntroStride}박/클립 박, 후렴 {pc.Avatar.ChorusDance?.Name} {pc.Avatar.ChorusStride}박/클립 박): " +
               $"일시정지 중 정지 {novaFrozen}; 같은 곡 시각 자세 차이(손·발끝, 플레이필드 단위) 되감기 뒤 중앙 {cRewind.med:0.0000}·95% {cRewind.p95:0.000}·최대 {cRewind.max:0.000}(n {cRewind.n}), 재도전 {cRetry.med:0.0000}·{cRetry.p95:0.000}·{cRetry.max:0.000}(n {cRetry.n}), 카운트다운 {cCount.med:0.0000}·{cCount.p95:0.000}·{cCount.max:0.000}(n {cCount.n}); " +
               $"큰 동작 비율 도입 최대 {moveIntro:0.00}·후렴 최소 {moveChorus:0.00}·종료 연출 최대 {moveOutro:0.00}; 손 속도(/s) 판 99% {p99:0.00}, 음악 시작 {vStart:0.00}, 후렴 진입 {vChorus:0.00}, 후렴 끝 {vChorusOut:0.00}, 종료 연출 진입 {vOutro:0.00} → 매끄러움 {smooth}";
    // 기준: 같은 곡 시각 자세 차이 중앙 ≤ 0.005·95% ≤ 0.05(보간 오차 여유), 전환 속도 ≤ 판 99% × 1.5
    if (!pc.Avatar.UsesClips || !novaFrozen || cRewind.n < 10 || cRewind.med > 0.005f || cRewind.p95 > 0.05f || cRetry.n < 10 || cRetry.med > 0.005f || cRetry.p95 > 0.05f
        || cCount.n < 10 || cCount.med > 0.005f || cCount.p95 > 0.05f || moveIntro > 0.01f || moveChorus < 0.99f || moveOutro > 0.01f || !smooth)
        problems.Add($"{tag}: {novaLine}");
    if (!(retryState == "Countdown" && reset && sameAt20)) problems.Add($"{tag}: 재도전 상태 {retryState}, 초기화 {reset}, 같은 위치 같은 점수 {sameAt20}");
    pc.OpenModeMenu();

    bool legacyKept = File.ReadAllText(BestRecordStore.LegacyPathOf(key)) == legacyBefore;
    bool bestKept = File.ReadAllText(BestRecordStore.PathOf(key, ver)) == bestBefore;
    bool oldKept = oldVer != ver && File.ReadAllText(BestRecordStore.PathOf(key, oldVer)) == oldBefore;
    int loadedBest = BestRecordStore.Load(key, ver)?.score ?? -1;
    if (!(legacyKept && bestKept && oldKept && loadedBest == 990_000 && pc.LastRunSkippedRecord)) problems.Add($"{tag}: 기록 보호 이전 {legacyKept} 같은 버전 {bestKept} 개편 전 {oldKept} 불러온 최고 {loadedBest} 건너뜀 {pc.LastRunSkippedRecord}");

    log.AppendLine($"[{tag}] {diff} · 채보 {ver} · 진입 '{entryGhost}'");
    log.AppendLine($"  시작 1탭 → {s0}, 카운트다운 {string.Join("→", cdNumbers.OrderByDescending(x => x))}, 그동안 입력 무시 {judgedAtStart == 0}, 아바타 {(pc.Avatar.HasModel ? "모델" : "실루엣")} 표시 {avatarOn}");
    var av = pc.Avatar; var sb = av.PoseSweepBounds;
    // 레이어: 공연자 묶음은 배경(1) 위, 전경(가이드 7·판정선 8~9·노트 10·서클 12~) 아래. 실제 렌더러에서 읽는다.
    var stageR = Object.FindAnyObjectByType<StageView>().GetComponentsInChildren<SpriteRenderer>(true);
    int fgMinOrder = stageR.Where(r => r.name is "Guide" or "Line" or "LineGlow").Select(r => r.sortingOrder).DefaultIfEmpty(99).Min();
    var nf = (Component)typeof(PlayController).GetField(style == PlayStyle.Lane ? "noteField" : "circleField", F).GetValue(pc);
    int noteMinOrder = nf.GetComponentsInChildren<SpriteRenderer>(true).Select(r => r.sortingOrder).DefaultIfEmpty(99).Min();
    int stageMaxOrder = av.StageSprites.Where(r => r != null).Select(r => r.sortingOrder).Max();
    bool layersOk = av.SortingOrder > StageLayers.FieldShade && av.SortingOrder < StageLayers.ForegroundMin && av.RenderQueue == 3000
                    && stageMaxOrder < StageLayers.ForegroundMin && fgMinOrder >= StageLayers.ForegroundMin && noteMinOrder >= StageLayers.ForegroundMin;
    float contrast = (fgMin + 0.05f) / (worstP98 + 0.05f), contrastWhite = (Lum(Color.white * 0.96f) + 0.05f) / (worstMax + 0.05f);
    log.AppendLine($"  HUD 점수 차 확인 {diffChecks}회 중 불일치 {diffBad}, 고스트 줄 오른쪽 끝 {hudRight:0}px < 플레이필드 왼쪽 {fieldLeftPx:0}px: {hudRight < fieldLeftPx}, 글자 넘침 {hudOverflow}");
    log.AppendLine($"  공연자: {(av.HasModel ? "모델" : "실루엣")}, 무대 x {GhostAvatarView.StageX:0.00}(정규화 {GhostAvatarView.StageXNorm}) 바닥 y {GhostAvatarView.FloorY:0.00}(판정선 {PlayfieldLayout.LineY:0.00}), 루프 경계 x {sb.min.x:0.00}~{sb.max.x:0.00} y {sb.min.y:0.00}~{sb.max.y:0.00} 무대 안 {av.InsideStage}");
    log.AppendLine($"    매 입력 {avatarChecks}회: 무대 밖·판정선 침범·깊이 앞 {avatarOut}, 가장 낮은 메시 y {minAvatarY:0.00}(≥ {PlayfieldLayout.LineY + 0.15f:0.00}), 발 접지 오차 최대 {maxFootGap * 100:0.0}cm(>2cm {footBad}회)");
    log.AppendLine($"    레이어: 공연자 {av.SortingOrder}(대기열 {av.RenderQueue}, 깊이 z {av.VisibleBounds.min.z:0.0}~{av.VisibleBounds.max.z:0.0} > 0) · 무대 스프라이트 최대 {stageMaxOrder} < 가이드·판정선 {fgMinOrder} · 노트 {noteMinOrder} → {layersOk}");
    log.AppendLine($"    시인성(후렴, 노트·HUD 끄고 3회): 공연자 영역 밝기 98% {worstP98:0.000} 최대 {worstMax:0.000}, 필드 픽셀 {(Color32)fieldPx} → 가장 어두운 전경색 대비 {contrast:0.0}:1(≥3), 흰 노트 대비(최대 밝기 기준) {contrastWhite:0.0}:1");
    log.AppendLine($"  {pauseLine}");
    log.AppendLine($"  {novaLine}");
    log.AppendLine($"  결과: 플레이어 {player:N0} / 고스트 {ghostFinal:N0}(재현값 {expectedGhost:N0}) → '{vs}', 버튼 '{retry}'");
    log.AppendLine($"  재도전: {retryState}, 고스트 0부터 {reset}, 곡 위치 {t20:0.00}s 고스트 점수 {ghostAt20:N0} = 재도전 {g2.ScoreAt(t20):N0}");
    log.AppendLine($"  기록: 이전 버전 파일 그대로 {legacyKept}, 같은 버전 최고 기록 그대로 {bestKept}, 이전 채보({oldVer}) 999,000 그대로 {oldKept}·새 채보({ver}) 최고로 불러온 값 {loadedBest:N0}, 합성 입력이라 저장 건너뜀 {pc.LastRunSkippedRecord}");
    if (hudRight >= fieldLeftPx || hudOverflow > 0) problems.Add($"{tag}: HUD 고스트 줄 {hudRight:0} ≥ {fieldLeftPx:0} 또는 넘침 {hudOverflow}");
    if (diffBad > 0 || avatarOut > 0 || footBad > 0 || !av.InsideStage || !layersOk || contrast < 3f || !avatarOn || judgedAtStart != 0 || cdNumbers.Count < 3)
        problems.Add($"{tag}: 점수 차 {diffBad}, 무대 밖 {avatarOut}, 접지 {footBad}, 무대 안 {av.InsideStage}, 레이어 {layersOk}, 대비 {contrast:0.0}, 표시 {avatarOn}, 카운트다운 입력 {judgedAtStart}, 숫자 {cdNumbers.Count}");
}

// 무작위 곡: 고스트·카운트다운 없이 기존대로
pc.OpenModeMenu();
if (Mode() != ScreenMode.FullScreen) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null);
await RealWait(0.4);
Tap(hud.Entry.RandomButton, "무작위 곡");
await RealWait(0.15);
string randomLine = $"무작위 곡: {pc.CurrentSongId}, 상태 {State()}, 고스트 {(pc.Ghost == null ? "없음" : pc.Ghost.Record.name)}, HUD 고스트 줄 {hud.GhostVisible}, 아바타 {pc.Avatar.gameObject.activeInHierarchy}";
if (State() != "Playing" || pc.Ghost != null || hud.GhostVisible || pc.Avatar.gameObject.activeInHierarchy) problems.Add(randomLine);
await RealWait(1.0);
await Shot("Screenshots/ghost_random_song.png");
// 설정(싱크) 흐름: 진입 → 설정 → 닫기
pc.OpenModeMenu();
await RealWait(0.4);
Tap(hud.Entry.SettingsButton, "설정");
await RealWait(0.2);
string settingsLine = $"설정: 열림 {hud.Settings.IsOpen}, 상태 {State()}";
pc.CloseSettings();
await RealWait(0.2);
settingsLine += $" → 닫은 뒤 {State()}, 진입 화면 {hud.Entry.IsOpen}";
if (!hud.Entry.IsOpen) problems.Add(settingsLine);

pc.OpenModeMenu();
Application.onBeforeRender -= rec;
BestRecordStore.Directory = null;
var userFilesAfter = Directory.GetFiles(userDir, "best_*");
log.AppendLine(randomLine);
log.AppendLine(settingsLine);
log.AppendLine($"사용자 기록 폴더 best_* 전 {userFilesBefore.Length}개 → 후 {userFilesAfter.Length}개");
log.AppendLine(problems.Count == 0 ? "문제 없음" : "문제:\n  " + string.Join("\n  ", problems));
Directory.Delete(tmp, true);
return log.ToString();
