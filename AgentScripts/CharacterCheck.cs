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
// 캐릭터·상의/하의 색·3D 회전 검수(Play Mode) 1부:
//  1) 예전 단일 색 저장값(player_outfit_rio = gold)만 있을 때 상의·하의 초기값이 둘 다 골드인지
//  2) 진입·캐릭터 화면(전체·16:9): 부위 탭(상의 → 하의) 실제 레이캐스트 탭으로 RIO 크림슨/코발트, NOVA 골드/기본 조합
//  3) 미리보기 드래그 회전: 미리보기에서 눌러 끌고 색 칸 위에서 떼도 색이 안 바뀌는지, 색·캐릭터를 바꿔도 각도 유지, "정면" 버튼,
//     무대 공연자 방향 불변. 회전 전후 미리보기 RenderTexture(정면·뒤·좌·우)를 Reviews/outfit_parts/에 저장
//  4) 무대: 기본/서클 × 전체/16:9 후렴 캡처, 같은 합성 입력에서 NOVA 기본과 RIO 조합 판의 판정·점수·고스트 비교
//  마지막 선택(RIO 크림슨/코발트, NOVA 골드/기본)을 남긴다. 2부(CharacterRestoreCheck.cs)가 재실행 복원을 확인하고 사용자 원래 값으로 되돌린다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();
var problems = new List<string>();
Directory.CreateDirectory("Screenshots/character");
Directory.CreateDirectory("Reviews/outfit_parts");

// 사용자 원래 선택 보관(2부에서 되돌림). 이미 있으면(앞선 실행이 남긴 파일) 덮지 않는다.
if (!File.Exists("Temp/lov3_character_prefs.txt"))
    File.WriteAllLines("Temp/lov3_character_prefs.txt", PlayerLook.AllKeys().Select(k => PlayerPrefs.HasKey(k) ? $"{k}={PlayerPrefs.GetString(k)}" : k));
string userDir = Application.persistentDataPath;
var userBefore = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
string tmp = Path.Combine(Path.GetTempPath(), "lov3_character_check");
if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
Directory.CreateDirectory(tmp);
BestRecordStore.Directory = tmp;

string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
Chart CurChart() => (Chart)typeof(PlayController).GetField("chart", F).GetValue(pc);
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
void SetMode(ScreenMode m) { if (Mode() != m) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null); }
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 60000); }
async System.Threading.Tasks.Task Shot(string path) { await RealWait(0.08); ScreenCapture.CaptureScreenshot(path); await RealWait(0.35); }
Vector2 Center(RectTransform rt) => RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
void Tap(Button b, string name)
{
    var sp = Center((RectTransform)b.transform);
    var ped = new PointerEventData(EventSystem.current) { position = sp, button = PointerEventData.InputButton.Left };
    var hits = new List<RaycastResult>();
    EventSystem.current.RaycastAll(ped, hits);
    var top = hits.Count > 0 ? hits[0].gameObject : null;
    if (!(top != null && (top == b.gameObject || top.transform.IsChildOf(b.transform)))) throw new System.Exception($"{name}: 레이캐스트 맨 위가 {(top ? top.name : "없음")}");
    ExecuteEvents.Execute(b.gameObject, ped, ExecuteEvents.pointerClickHandler);
}
// EventSystem 입력 모듈과 같은 규칙: 누른 곳의 맨 위 대상이 누름·드래그 대상이고, 뗀 곳의 클릭 대상이 누름 대상과 같고
// 끌지 않았을 때만 클릭된다. 뗀 곳의 클릭 대상을 돌려준다(그 버튼이 눌리지 않았는지 확인용).
async System.Threading.Tasks.Task<(GameObject press, GameObject releasedOn, bool clicked)> Drag(Vector2 from, Vector2 to, int steps)
{
    var ped = new PointerEventData(EventSystem.current) { position = from, pressPosition = from, button = PointerEventData.InputButton.Left };
    var hits = new List<RaycastResult>();
    EventSystem.current.RaycastAll(ped, hits);
    var down = hits.Count > 0 ? hits[0].gameObject : null;
    var press = ExecuteEvents.ExecuteHierarchy(down, ped, ExecuteEvents.pointerDownHandler) ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(down);
    ped.pointerPress = press; ped.rawPointerPress = down;
    var dragTarget = ExecuteEvents.GetEventHandler<IDragHandler>(down);
    ped.pointerDrag = dragTarget;
    ped.dragging = true;
    ExecuteEvents.Execute(dragTarget, ped, ExecuteEvents.beginDragHandler);
    for (int i = 1; i <= steps; i++)
    {
        var p = Vector2.Lerp(from, to, i / (float)steps);
        ped.delta = p - ped.position; ped.position = p;
        ExecuteEvents.Execute(dragTarget, ped, ExecuteEvents.dragHandler);
        await RealWait(0.016);
    }
    ExecuteEvents.Execute(press, ped, ExecuteEvents.pointerUpHandler);
    hits.Clear(); EventSystem.current.RaycastAll(ped, hits);
    var up = hits.Count > 0 ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) : null;
    bool clicked = false;
    if (up != null && up == press && !ped.dragging) { ExecuteEvents.Execute(press, ped, ExecuteEvents.pointerClickHandler); clicked = true; }
    ExecuteEvents.Execute(dragTarget, ped, ExecuteEvents.endDragHandler);
    return (press, up, clicked);
}
var circles = (CircleField)typeof(PlayController).GetField("circleField", F).GetValue(pc);
Vector2 ScreenOf(Chart chart, int i, PlayStyle style)
{
    Vector3 w = style == PlayStyle.Circle ? (Vector3)circles.WorldOf(i) : new Vector3(PlayfieldLayout.NormToWorldX(chart.Taps[i].X), PlayfieldLayout.LineY - 0.4f, 0);
    return cam.WorldToScreenPoint(w);
}
bool RectInside(RectTransform r)
{
    var c = new Vector3[4]; r.GetWorldCorners(c);
    return c.Select(w => RectTransformUtility.WorldToScreenPoint(cam, w)).All(p => p.x >= -0.5f && p.y >= -0.5f && p.x <= Screen.width + 0.5f && p.y <= Screen.height + 0.5f);
}
void SavePreview(string name)
{
    var pv = pc.CharacterPreview;
    pv.RenderNow();
    var rt = pv.Target; var prev = RenderTexture.active; RenderTexture.active = rt;
    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(); RenderTexture.active = prev;
    File.WriteAllBytes($"Reviews/outfit_parts/{name}.png", tex.EncodeToPNG()); Object.DestroyImmediate(tex);
}
string Look(CharacterDef c) => PlayerLook.OutfitOf(c).Id;

await Wait.Until(() => Time.frameCount > 15, 10000);
var rio = PlayerLook.Find("rio"); var nova = PlayerLook.Find("nova");
if (!rio.Available) problems.Add("RIO 에셋 없음");

// ---- 1) 예전 단일 색 저장값 → 상의·하의 초기값 ----
PlayerLook.Clear();
PlayerPrefs.SetString(PlayerLook.OutfitKeyPrefix + "rio", "gold"); PlayerPrefs.Save();
PlayerLook.Character = rio;
pc.OpenModeMenu(); SetMode(ScreenMode.FullScreen); pc.SelectStyle(PlayStyle.Lane); pc.OpenModeMenu();
await RealWait(0.4);
string ghostTargetsBefore = hud.Entry.GhostTargetText;
Tap(hud.Entry.CharacterButton, "내 캐릭터");
await Wait.Until(() => State() == "Character", 3000);
await RealWait(0.6);
await Shot("Screenshots/character/parts_legacy_rio_gold.png");
string legacy = $"예전 값 gold → 상의 '{hud.Characters.PartText(OutfitPart.Top)}', 하의 '{hud.Characters.PartText(OutfitPart.Bottom)}', 저장 {Look(rio)}";
log.AppendLine(legacy);
if (Look(rio) != "gold") problems.Add(legacy);
Tap(hud.Characters.DoneButton, "완료");
await Wait.Until(() => State() == "Choosing", 3000);

// ---- 2) 부위별 색: 전체·16:9 ----
foreach (var mode in new[] { ScreenMode.FullScreen, ScreenMode.SixteenNine })
{
    string tag = mode == ScreenMode.FullScreen ? "full" : "16x9";
    pc.OpenModeMenu(); SetMode(mode); pc.OpenModeMenu();
    await RealWait(0.3);
    bool btnInside = RectInside((RectTransform)hud.Entry.CharacterButton.transform);
    Tap(hud.Entry.CharacterButton, "내 캐릭터");
    await Wait.Until(() => State() == "Character", 3000);
    await RealWait(0.4);
    bool cardInside = RectInside(hud.Characters.Card);
    Tap(hud.Characters.CardButton("rio"), "RIO");
    Tap(hud.Characters.PartButton(OutfitPart.Top), "상의 탭");
    Tap(hud.Characters.SwatchButton("crimson"), "크림슨");
    Tap(hud.Characters.PartButton(OutfitPart.Bottom), "하의 탭");
    Tap(hud.Characters.SwatchButton("cobalt"), "코발트");
    await RealWait(0.5);
    await Shot($"Screenshots/character/parts_{tag}_rio_crimson_cobalt.png");
    string rioLook = Look(rio);
    Tap(hud.Characters.CardButton("nova"), "NOVA");
    Tap(hud.Characters.PartButton(OutfitPart.Top), "상의 탭");
    Tap(hud.Characters.SwatchButton("gold"), "골드");
    Tap(hud.Characters.PartButton(OutfitPart.Bottom), "하의 탭");
    Tap(hud.Characters.SwatchButton(PlayerLook.OriginalOutfit), "기본");
    await RealWait(0.5);
    await Shot($"Screenshots/character/parts_{tag}_nova_gold_original.png");
    string line = $"[{tag}] 버튼 화면 안 {btnInside}, 카드 화면 안 {cardInside}, RIO {rioLook}, NOVA {Look(nova)}, 탭 '{hud.Characters.PartText(OutfitPart.Top)}' / '{hud.Characters.PartText(OutfitPart.Bottom)}'";
    log.AppendLine(line);
    if (!btnInside || !cardInside || rioLook != "crimson/cobalt" || Look(nova) != "gold/original") problems.Add(line);
    Tap(hud.Characters.DoneButton, "완료");
    await Wait.Until(() => State() == "Choosing", 3000);
    log.AppendLine($"  진입 버튼 '{hud.Entry.CharacterLabelText}'");
}
SetMode(ScreenMode.FullScreen);

// ---- 3) 미리보기 회전 ----
pc.OpenModeMenu();
await RealWait(0.4);
var stageModelRot = pc.PlayerAvatar.GetComponentInChildren<Animator>().transform.localRotation;
Tap(hud.Entry.CharacterButton, "내 캐릭터");
await Wait.Until(() => State() == "Character", 3000);
await RealWait(0.4);
Tap(hud.Characters.CardButton("rio"), "RIO");
await RealWait(0.4);
var pv = pc.CharacterPreview;
SavePreview("rio_crimson_cobalt_front_before");
await Shot("Screenshots/character/rotate_before.png");
var area = (RectTransform)hud.Characters.Preview.transform.parent;
var a0 = Center(area);
var swatch = Center((RectTransform)hud.Characters.SwatchButton("gold").transform);
string lookBefore = Look(rio);
// 미리보기에서 눌러 오른쪽(색 칸 쪽)으로 끌고 골드 칸 위에서 뗀다
var (press, releasedOn, clicked) = await Drag(a0, swatch, 24);
await RealWait(0.3);
float yawAfterDrag = pv.Yaw;
await Shot("Screenshots/character/rotate_after_drag.png");
string dragLine = $"드래그: 누름 대상 {(press ? press.name : "-")}, 각도 0 → {yawAfterDrag:0.0}°, 뗀 곳 {(releasedOn ? releasedOn.name : "-")}, 클릭 {clicked}, 색 {lookBefore} → {Look(rio)}(바뀌면 안 됨)";
log.AppendLine(dragLine);
if (Mathf.Abs(yawAfterDrag) < 20f || Look(rio) != lookBefore || clicked || press == null || press.name != "DragArea") problems.Add(dragLine);
// 색을 바꿔도 각도 유지
Tap(hud.Characters.PartButton(OutfitPart.Top), "상의 탭");
Tap(hud.Characters.SwatchButton("gold"), "골드");
await RealWait(0.3);
string keepLine = $"색 바꿈 후 각도 {pv.Yaw:0.0}°(실제 {pv.AppliedYaw:0.0}°), 색 {Look(rio)}";
log.AppendLine(keepLine);
if (Mathf.Abs(Mathf.DeltaAngle(pv.Yaw, yawAfterDrag)) > 0.01f || Look(rio) != "gold/cobalt") problems.Add(keepLine);
await Shot("Screenshots/character/rotate_after_color.png");
// 회전 전후 미리보기(정면·뒤·좌·우)
foreach (var (n, y) in new[] { ("front", 0f), ("back", 180f), ("left", -70f), ("right", 70f) }) { pv.Yaw = y; SavePreview($"rio_gold_cobalt_{n}"); }
Tap(hud.Characters.CardButton("nova"), "NOVA");
await RealWait(0.3);
foreach (var (n, y) in new[] { ("front", 0f), ("back", 180f), ("left", -70f), ("right", 70f) }) { pv.Yaw = y; SavePreview($"nova_gold_original_{n}"); }
pv.Yaw = yawAfterDrag;
Tap(hud.Characters.CardButton("rio"), "RIO");
await RealWait(0.2);
string charKeep = $"캐릭터 바꿈 후 각도 {pv.Yaw:0.0}°";
if (Mathf.Abs(Mathf.DeltaAngle(pv.Yaw, yawAfterDrag)) > 0.01f) problems.Add(charKeep);
Tap(hud.Characters.FrontButton, "정면");
await RealWait(0.3);
await Shot("Screenshots/character/rotate_front_reset.png");
string frontLine = $"{charKeep}, 정면 버튼 → {pv.Yaw:0.0}°(실제 {pv.AppliedYaw:0.0}°)";
log.AppendLine(frontLine);
if (Mathf.Abs(pv.Yaw) > 0.01f || Mathf.Abs(pv.AppliedYaw) > 0.5f) problems.Add(frontLine);
// 미리보기 각도는 무대 공연자와 무관
pv.Yaw = 120f;
Tap(hud.Characters.PartButton(OutfitPart.Top), "상의 탭");
Tap(hud.Characters.SwatchButton("crimson"), "크림슨");
Tap(hud.Characters.DoneButton, "완료");
await Wait.Until(() => State() == "Choosing", 3000);
var stageRotAfter = pc.PlayerAvatar.GetComponentInChildren<Animator>().transform.localRotation;
log.AppendLine($"무대 플레이어 {pc.PlayerAvatar.Character.Id}/{pc.PlayerAvatar.Outfit.Id}, 모델 방향 {stageRotAfter.eulerAngles.y:0.0}°(미리보기 120°와 무관)");
if (Mathf.Abs(Mathf.DeltaAngle(stageRotAfter.eulerAngles.y, 120f)) < 1f) problems.Add("무대 방향이 미리보기 각도를 따라감");
if (hud.Entry.GhostTargetText != ghostTargetsBefore) problems.Add($"고스트 목표 바뀜 '{ghostTargetsBefore}' → '{hud.Entry.GhostTargetText}'");

// ---- 4) 무대 ----
double[] deltas = { 0.004, -0.021, 0.012, 0.031, -0.006, 0.0, 0.018, -0.03 };
async System.Threading.Tasks.Task<string> Run(string tag, CharacterDef c, OutfitLook look, PlayStyle style, ScreenMode mode, bool full)
{
    PlayerLook.Character = c; PlayerLook.SetOutfit(c, look);
    pc.OpenModeMenu(); SetMode(mode); pc.SelectStyle(style);
    pc.OpenCharacter(); await RealWait(0.2); pc.CloseCharacter();
    await RealWait(0.3);
    Tap(hud.Entry.HardButton, "어려움");
    await Wait.Until(() => State() == "Playing", 15000);
    var p = pc.PlayerAvatar; var g = pc.Avatar;
    string desc = $"플레이어 {p.Character.Id}/{p.Outfit.Id}(구운 텍스처 {(p.OutfitTexture != null)}) · 고스트 {g.Character.Id}/{g.Outfit.Id}(구운 텍스처 {(g.OutfitTexture != null)})";
    if (p.Character != c || p.Outfit.Id != look.Id || g.Character != nova || !g.Outfit.Original || g.OutfitTexture != null) problems.Add($"{tag}: {desc}");
    var chart = CurChart();
    var chorus = chart.Sections.Where(s => s.IsChorus).ToList();
    double shotAt = chorus.Count > 0 ? chorus[0].Start + 2.0 : chart.Taps[chart.Taps.Count / 2].Time;
    bool shot = false;
    for (int i = 0; i < chart.Taps.Count; i++)
    {
        double target = chart.Taps[i].Time + deltas[i % deltas.Length] + pc.InputOffset;
        if (!shot && target > shotAt)
        {
            await Wait.Until(() => clock.Now >= shotAt || State() != "Playing", 60000);
            await Shot($"Screenshots/character/stage_{tag}.png");
            shot = true;
            if (!full) break;
        }
        await Wait.Until(() => clock.Now >= target || State() != "Playing", 120000);
        if (State() != "Playing") break;
        pi.Inject(new PressInput.Press { Realtime = target - clock.RealtimeToSongTime(0), ScreenPosition = ScreenOf(chart, i, style), FingerId = i % 2 });
        await RealWait(0.01);
    }
    if (!full) { pc.OpenModeMenu(); return $"[{tag}] {desc}"; }
    await Wait.Until(() => State() == "Ended", 60000);
    var r = pc.LastReport;
    string judge = $"히트 {r.Hits} Miss {r.Misses} 빠름 {r.Early} 늦음 {r.Late} 정확 {r.Exact} 평균 {r.MeanDelta * 1000:0.000}ms, 대전 '{hud.Result.VersusText}'";
    pc.OpenModeMenu();
    return $"[{tag}] {desc} | {judge}";
}
var rioLookStage = new OutfitLook(PlayerLook.FindOutfit("crimson"), PlayerLook.FindOutfit("cobalt"));
var novaLookStage = new OutfitLook(PlayerLook.FindOutfit("gold"), PlayerLook.FindOutfit(PlayerLook.OriginalOutfit));
var a = await Run("parts_lane_full_nova_original", nova, PlayerLook.FindOutfit(PlayerLook.OriginalOutfit), PlayStyle.Lane, ScreenMode.FullScreen, true);
var b = await Run("parts_lane_full_rio_crimson_cobalt", rio, rioLookStage, PlayStyle.Lane, ScreenMode.FullScreen, true);
log.AppendLine(a); log.AppendLine(b);
if (a.Split('|')[1] != b.Split('|')[1]) log.AppendLine("  주의: 같은 합성 입력인데 판정 문자열이 다름(입력 주입 타이밍 지터 여부 확인 필요)");
log.AppendLine(await Run("parts_lane_full_nova_gold_original", nova, novaLookStage, PlayStyle.Lane, ScreenMode.FullScreen, false));
log.AppendLine(await Run("parts_lane_16x9_rio_crimson_cobalt", rio, rioLookStage, PlayStyle.Lane, ScreenMode.SixteenNine, false));
log.AppendLine(await Run("parts_circle_full_rio_crimson_cobalt", rio, rioLookStage, PlayStyle.Circle, ScreenMode.FullScreen, false));
log.AppendLine(await Run("parts_circle_16x9_nova_gold_original", nova, novaLookStage, PlayStyle.Circle, ScreenMode.SixteenNine, false));

// 마지막 선택을 남긴다(2부에서 재실행 복원 확인)
SetMode(ScreenMode.FullScreen); pc.SelectStyle(PlayStyle.Lane);
PlayerLook.SetOutfit(nova, novaLookStage);
PlayerLook.Character = rio; PlayerLook.SetOutfit(rio, rioLookStage);
pc.OpenCharacter(); pc.CloseCharacter();
log.AppendLine($"남긴 선택: {PlayerLook.Summary} (NOVA {Look(nova)})");

BestRecordStore.Directory = null;
var userAfter = Directory.GetFiles(userDir, "best_*").ToDictionary(p => p, p => File.ReadAllText(p));
bool userSame = userAfter.Count == userBefore.Count && userBefore.All(kv => userAfter.TryGetValue(kv.Key, out var v) && v == kv.Value);
if (!userSame) problems.Add("사용자 기록 변경");
Directory.Delete(tmp, true);
log.AppendLine($"사용자 best_* {userBefore.Count} → {userAfter.Count}, 내용 그대로 {userSame}");
log.AppendLine(problems.Count == 0 ? "문제 없음" : "문제:\n  " + string.Join("\n  ", problems));
return log.ToString();
