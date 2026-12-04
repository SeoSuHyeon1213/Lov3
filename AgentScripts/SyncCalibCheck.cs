using System.Reflection;
using UnityEngine;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Timing;
using Rhythm.Gameplay;
using Rhythm.Settings;
using Rhythm.UI;
// 싱크 보정 검수 1단계(Play Mode): 모드 선택 → 설정 → 클릭 트랙 측정 → 결과 → 적용.
// 탭은 PressInput.Inject(Synthetic)로 넣는다. 시각은 "클릭 + 지연 70ms ± 지터"에 해당하는 실시간으로 정확히 찍는다.
// 일부러 준비 박에 1번, 취소 버튼 위에 1번, 크게 빗나간 탭 1번을 섞는다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var clock = Object.FindAnyObjectByType<SongClock>();
var pc = Object.FindAnyObjectByType<PlayController>();
var pi = Object.FindAnyObjectByType<PressInput>();
var hud = Object.FindAnyObjectByType<PlayHud>();
var cam = Camera.main;
var log = new System.Text.StringBuilder();

await Wait.Until(() => Time.frameCount > 15, 10000);
log.AppendLine($"시작 InputOffset={pc.InputOffset * 1000:0}ms, 저장값={PlaySettings.InputOffsetMs}ms, 효과음={PlaySettings.HitSoundOn}");
ScreenCapture.CaptureScreenshot("Screenshots/sync_mode_menu.png");
await Wait.Until(() => Time.frameCount > 20, 5000);

pc.OpenSettings();
await Wait.Until(() => Time.frameCount > 26, 5000);
ScreenCapture.CaptureScreenshot("Screenshots/sync_settings.png");
await Wait.Until(() => Time.frameCount > 30, 5000);

pc.StartCalibration();
var cal = (SyncCalibration)typeof(PlayController).GetField("calibration", F).GetValue(pc);
double lag = 0.070;
double[] jitter = { 0.006, -0.011, 0.014, -0.004, 0.009, -0.013, 0.002, 0.011, -0.007, 0.0, 0.012, -0.009, 0.005, -0.002, 0.008, -0.006 };
var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.6f);
// 취소 버튼 중앙(화면 좌표)
var cancelRect = (RectTransform)typeof(SettingsPanel).GetField("cancelRect", F).GetValue(hud.Settings);
var cancelScreen = RectTransformUtility.WorldToScreenPoint(cam, cancelRect.TransformPoint(cancelRect.rect.center));

void TapAt(double songTime, Vector2 pos)
{
    double realtime = songTime - clock.RealtimeToSongTime(0); // RealtimeToSongTime(r) = r + 상수
    pi.Inject(new PressInput.Press { Realtime = realtime, ScreenPosition = pos, FingerId = 0 });
}

// 준비 박 탭(무시돼야 함)
await Wait.Until(() => clock.Now >= cal.Clicks[1] + lag, 10000);
TapAt(cal.Clicks[1] + lag, center);
await Wait.Until(() => clock.Now >= cal.Clicks[2] + 0.1, 10000);
ScreenCapture.CaptureScreenshot("Screenshots/sync_measuring.png");
for (int i = 0; i < 16; i++)
{
    double target = cal.Clicks[4 + i] + lag + jitter[i];
    if (i == 9) target = cal.Clicks[4 + i] + 0.240;          // 크게 빗나간 탭(중앙값이 끌려가지 않아야 함)
    await Wait.Until(() => clock.Now >= target, 10000);
    TapAt(target, center);
    if (i == 5) TapAt(target + 0.01, cancelScreen);              // 취소 버튼 위(세지 않아야 함)
}
await Wait.Until(() => hud.Settings.IsOpen && !hud.Settings.IsMeasuring, 10000);
await Wait.Until(() => Time.frameCount % 5 == 0, 2000);
ScreenCapture.CaptureScreenshot("Screenshots/sync_result.png");
var est = (SyncEstimate)typeof(PlayController).GetField("lastEstimate", F).GetValue(pc);
log.AppendLine($"측정: 탭 {est.Count}, 중앙값 {est.Offset * 1000:0}ms, 흩어짐 ±{est.Spread * 1000:0.0}ms, 적용 가능 {est.Reliable}, 오차 [{string.Join(" ", System.Linq.Enumerable.Select(cal.Errors, e => (e * 1000).ToString("0")))}]");
await Wait.Until(() => Time.frameCount % 7 == 0, 2000);
pc.ApplyCalibration();
await Wait.Until(() => Time.frameCount % 5 == 0, 2000);
ScreenCapture.CaptureScreenshot("Screenshots/sync_settings_applied.png");
log.AppendLine($"적용 후 InputOffset={pc.InputOffset * 1000:0}ms, PlayerPrefs={PlayerPrefs.GetInt(PlaySettings.OffsetKey, -9999)}ms");
return log.ToString();
