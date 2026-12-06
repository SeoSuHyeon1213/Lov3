using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.UI;
// 상의/하의 경계(옷 밑단) 검수(Play Mode): 실제 미리보기(팔 내린 자세)와 무대(춤)에서 조합별 앞·옆·뒤.
//  미리보기: Reviews/outfit_parts/hem_preview_{캐릭터}_{상의}_{하의}_{front|side|back}.png
//  무대: Screenshots/character/hem_stage_*.png (기본 전체 NOVA 골드/크림슨, 서클 16:9 NOVA 크림슨/골드, 기본 16:9 RIO 골드/코발트)
//  사용자 선택(PlayerPrefs 캐릭터·의상 키 전부)은 시작 때 보관해 끝에 그대로 되돌린다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var log = new System.Text.StringBuilder();
var saved = PlayerLook.AllKeys().ToDictionary(k => k, k => PlayerPrefs.HasKey(k) ? PlayerPrefs.GetString(k) : null);
Directory.CreateDirectory("Reviews/outfit_parts"); Directory.CreateDirectory("Screenshots/character");
string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
ScreenMode Mode() => (ScreenMode)typeof(PlayController).GetField("screenMode", F).GetValue(pc);
void SetMode(ScreenMode m) { if (Mode() != m) typeof(PlayController).GetMethod("ToggleScreenMode", F).Invoke(pc, null); }
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 60000); }
OutfitLook L(string t, string b) => new OutfitLook(PlayerLook.FindOutfit(t), PlayerLook.FindOutfit(b));
await Wait.Until(() => Time.frameCount > 15, 10000);
try
{
    pc.OpenModeMenu(); await RealWait(0.3);
    foreach (var (id, t, b) in new[] { ("nova", "gold", "crimson"), ("nova", "crimson", "gold"), ("nova", "gold", "original"), ("nova", "original", "crimson"), ("rio", "gold", "cobalt"), ("rio", "cobalt", "gold") })
    {
        var c = PlayerLook.Find(id);
        PlayerLook.Character = c; PlayerLook.SetOutfit(c, L(t, b));
        pc.OpenCharacter(); await RealWait(0.4);
        var pv = pc.CharacterPreview;
        foreach (var (dir, yaw) in new[] { ("front", 0f), ("side", 90f), ("back", 180f) })
        {
            pv.Yaw = yaw; pv.RenderNow();
            var rt = pv.Target; var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply(); RenderTexture.active = prev;
            File.WriteAllBytes($"Reviews/outfit_parts/hem_preview_{id}_{t}_{b}_{dir}.png", tex.EncodeToPNG()); Object.DestroyImmediate(tex);
        }
        pv.ResetYaw();
        log.AppendLine($"미리보기 {pv.Character.Id}/{pv.Outfit.Id} 구운 텍스처 {(pv.OutfitTexture != null)}");
        pc.CloseCharacter(); await RealWait(0.2);
    }
    foreach (var (id, t, b, style, mode, tag) in new[] {
        ("nova", "gold", "crimson", PlayStyle.Lane, ScreenMode.FullScreen, "lane_full_nova_gold_crimson"),
        ("nova", "crimson", "gold", PlayStyle.Circle, ScreenMode.SixteenNine, "circle_16x9_nova_crimson_gold"),
        ("rio", "gold", "cobalt", PlayStyle.Lane, ScreenMode.SixteenNine, "lane_16x9_rio_gold_cobalt") })
    {
        var c = PlayerLook.Find(id);
        PlayerLook.Character = c; PlayerLook.SetOutfit(c, L(t, b));
        pc.OpenModeMenu(); SetMode(mode); pc.SelectStyle(style);
        pc.OpenCharacter(); await RealWait(0.2); pc.CloseCharacter(); await RealWait(0.3);
        hud.Entry.HardButton.onClick.Invoke();
        await Wait.Until(() => State() == "Playing", 15000);
        double at = clock.Now + 6.0;
        await Wait.Until(() => clock.Now >= at || State() != "Playing", 30000);
        ScreenCapture.CaptureScreenshot($"Screenshots/character/hem_stage_{tag}.png"); await RealWait(0.4);
        var p = pc.PlayerAvatar; var g = pc.Avatar;
        log.AppendLine($"무대 {tag}: 플레이어 {p.Character.Id}/{p.Outfit.Id} 구운 {(p.OutfitTexture != null)} · 고스트 {g.Character.Id}/{g.Outfit.Id} 구운 {(g.OutfitTexture != null)}");
        pc.OpenModeMenu(); await RealWait(0.3);
    }
    SetMode(ScreenMode.FullScreen); pc.SelectStyle(PlayStyle.Lane);
}
finally
{
    PlayerLook.Clear();
    foreach (var kv in saved) if (kv.Value != null) PlayerPrefs.SetString(kv.Key, kv.Value);
    PlayerPrefs.Save();
    pc.OpenCharacter(); pc.CloseCharacter();
}
log.AppendLine($"사용자 선택 되돌림: {string.Join(", ", saved.Where(kv => kv.Value != null).Select(kv => $"{kv.Key}={kv.Value}").DefaultIfEmpty("키 없음"))} → {PlayerLook.Summary}");
return log.ToString();
