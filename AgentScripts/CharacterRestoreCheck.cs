using System.IO;
using System.Linq;
using UnityEngine;
using Rhythm.Gameplay;
using Rhythm.UI;
// 캐릭터 선택 검수 2부(Play Mode를 껐다 다시 켠 뒤 = 재실행): CharacterCheck.cs가 남긴 선택(캐릭터별 상의·하의)이
// 진입 화면 버튼·무대 플레이어 공연자·캐릭터 화면 탭에 복원됐는지 확인하고 캡처한다. 고스트는 원본 NOVA인지,
// 미리보기는 정면(0°)에서 시작하는지도. 끝에 사용자의 원래 값(Temp/lov3_character_prefs.txt, 모든 키)으로 되돌린다.
var pc = Object.FindAnyObjectByType<PlayController>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var log = new System.Text.StringBuilder();
async System.Threading.Tasks.Task RealWait(double s) { double t0 = Time.realtimeSinceStartupAsDouble; await Wait.Until(() => Time.realtimeSinceStartupAsDouble > t0 + s, 60000); }
await Wait.Until(() => Time.frameCount > 15, 10000);
await RealWait(0.5);
var p = pc.PlayerAvatar; var g = pc.Avatar;
var nova = PlayerLook.Find("nova"); var rio = PlayerLook.Find("rio");
log.AppendLine($"저장값 {PlayerPrefs.GetString(PlayerLook.CharacterKey, "(없음)")}, RIO {PlayerLook.OutfitOf(rio).Id}, NOVA {PlayerLook.OutfitOf(nova).Id}, 진입 버튼 '{hud.Entry.CharacterLabelText}'");
log.AppendLine($"무대 플레이어 {p.Character.Id}/{p.Outfit.Id} 구운 텍스처 {(p.OutfitTexture != null)} 모델 {p.GetComponentInChildren<Animator>()?.name}");
log.AppendLine($"고스트 {g.Character.Id}/{g.Outfit.Id} 구운 텍스처 {(g.OutfitTexture != null)} 모델 {g.GetComponentInChildren<Animator>()?.name}");
bool ok = p.Character == PlayerLook.Character && p.Outfit.Id == PlayerLook.Outfit.Id && !PlayerLook.Outfit.Original == (p.OutfitTexture != null)
          && g.Character == PlayerLook.Default && g.OutfitTexture == null;
ScreenCapture.CaptureScreenshot("Screenshots/character/restore_entry.png");
await RealWait(0.4);
pc.OpenCharacter();
await RealWait(0.6);
ScreenCapture.CaptureScreenshot("Screenshots/character/restore_panel.png");
await RealWait(0.4);
var pv = pc.CharacterPreview;
log.AppendLine($"캐릭터 화면 미리보기 {pv.Character?.Id}/{pv.Outfit.Id}, 각도 {pv.Yaw:0.0}°, 탭 '{hud.Characters.PartText(OutfitPart.Top)}' / '{hud.Characters.PartText(OutfitPart.Bottom)}'");
ok &= pv.Character == PlayerLook.Character && pv.Outfit.Id == PlayerLook.Outfit.Id && Mathf.Abs(pv.Yaw) < 0.01f;
pc.CloseCharacter();

// 사용자 원래 값으로 되돌림(모든 키)
if (File.Exists("Temp/lov3_character_prefs.txt"))
{
    foreach (var line in File.ReadAllLines("Temp/lov3_character_prefs.txt"))
    {
        int eq = line.IndexOf('=');
        if (eq < 0) PlayerPrefs.DeleteKey(line); else PlayerPrefs.SetString(line.Substring(0, eq), line.Substring(eq + 1));
    }
    PlayerPrefs.Save();
    File.Delete("Temp/lov3_character_prefs.txt");
    log.AppendLine($"원래 값으로 되돌림: 키 {string.Join(", ", PlayerLook.AllKeys().Where(PlayerPrefs.HasKey).Select(k => $"{k}={PlayerPrefs.GetString(k)}").DefaultIfEmpty("없음"))} → {PlayerLook.Summary}");
}
else log.AppendLine("원래 값 파일 없음(되돌리지 않음)");
log.AppendLine(ok ? "복원 확인" : "문제: 복원 불일치");
return log.ToString();
