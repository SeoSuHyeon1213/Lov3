using UnityEngine;
var hud = GameObject.Find("Hud");
await Wait.Until(() => { var e = hud.transform.Find("EndOverlay"); return e != null && e.gameObject.activeSelf; }, 90000);
int f0 = Time.frameCount;
await Wait.Until(() => Time.frameCount >= f0 + 5, 5000);
ScreenCapture.CaptureScreenshot("Screenshots/song_end.png");
int f1 = Time.frameCount;
await Wait.Until(() => Time.frameCount >= f1 + 5, 5000);
return "end shown";
