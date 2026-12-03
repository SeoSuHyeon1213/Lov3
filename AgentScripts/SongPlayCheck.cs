using System.Text;
using UnityEngine;
using Rhythm.Gameplay;
using Rhythm.Timing;

var pc = Object.FindAnyObjectByType<PlayController>();
var clock = Object.FindAnyObjectByType<SongClock>();
var sb = new StringBuilder();
var seen = new System.Collections.Generic.List<string>();
for (int i = 0; i < 6; i++)
{
    if (i > 0) pc.NextSong();
    double t0 = Time.realtimeSinceStartupAsDouble;
    await Wait.Until(() => Time.realtimeSinceStartupAsDouble - t0 > 6.0, 15000);
    var src = clock.Music;
    string song = src.clip != null ? src.clip.name : "?";
    seen.Add(song);
    double audioPos = src.timeSamples / (double)src.clip.frequency;
    sb.Append($"{song}: now={clock.Now:0.000} audio={audioPos:0.000} diff={(audioPos - clock.Now - clock.AudioOffset) * 1000:0}ms playing={src.isPlaying} vol={src.volume:0.00}\n");
    if (i < 2) ScreenCapture.CaptureScreenshot($"Screenshots/song_{i}_{song}.png");
    await Wait.Until(() => Time.frameCount > 0 && Time.realtimeSinceStartupAsDouble - t0 > 6.3, 5000);
}
sb.Append("order: " + string.Join(" > ", seen));
return sb.ToString();
