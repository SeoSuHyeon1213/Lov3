using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Rhythm.Songs;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 대표곡 채보 ↔ 최종 재생 음원(Unity가 가져온 Vorbis 디코딩 결과) 타이밍 대조.
/// SongAnalyzer와 독립된 방법(시간 영역 대역 필터 + 2ms 에너지 포락선)으로 노트마다 가장 가까운 어택을 찾는다.
///   low  = 40–140Hz (킥), mid = 150–400Hz 고역 통과 후 1.5–5kHz (스네어·클랩 어택), full = 전 대역.
/// 결과: 구간별(첫 박/후렴 중간/끝부분) 어택 오프셋 중앙값·산포, 시간에 따른 기울기(누적 밀림),
///       반 박 위상 점검(노트 자리 vs 반 박 옆 자리의 어택 세기), 청감 검수용 클릭 오버레이 WAV.
/// </summary>
public static class EdmSyncAudit
{
    const double Hop = 0.002;

    public static string Run(string name = "EDM", string chartId = "edm", bool writeWav = true)
    {
        string path = $"Assets/_Project/Music/{name}.mp3";
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var s = importer.defaultSampleSettings; var orig = s.loadType;
        s.loadType = AudioClipLoadType.DecompressOnLoad; importer.defaultSampleSettings = s; importer.SaveAndReimport();
        var sb = new StringBuilder();
        try
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            clip.LoadAudioData();
            int sr = clip.frequency, ch = clip.channels;
            var data = new float[clip.samples * ch]; clip.GetData(data, 0);
            var mono = new float[clip.samples];
            for (int i = 0; i < mono.Length; i++) { float v = 0; for (int c = 0; c < ch; c++) v += data[i * ch + c]; mono[i] = v / ch; }
            sb.AppendLine($"음원 {path}: {sr}Hz {ch}ch {clip.length:0.000}s (Vorbis 디코딩, Unity 재생과 같은 데이터)");

            var file = SongChartFile.FromJson(File.ReadAllText($"Assets/_Project/Songs/Charts/{chartId}.json"));
            var low = Envelope(Band(mono, sr, 40, 140), sr);
            var mid = Envelope(Band(mono, sr, 1500, 5000), sr);
            var full = Envelope(mono, sr);
            var oLow = Onset(low); var oMid = Onset(mid); var oFull = Onset(full);

            foreach (var d in file.difficulties)
            {
                var times = d.notes.Select(n => n.t).Distinct().OrderBy(t => t).ToArray();
                sb.AppendLine($"\n[{d.name}] 노트 시각 {times.Length}개 ({times[0]:0.000}–{times[times.Length - 1]:0.000}s)");
                var rows = new List<(double t, double off, string band, double str, double halfRatio)>();
                foreach (var t in times)
                {
                    var (oL, sL) = Peak(oLow, t, 0.07);
                    var (oM, sM) = Peak(oMid, t, 0.07);
                    // 노트 자리의 강한 대역 하나를 쓴다(구간 안 상대 세기)
                    double nL = sL / Ref(oLow, t), nM = sM / Ref(oMid, t);
                    bool useLow = nL >= nM;
                    double off = useLow ? oL : oM;
                    double str = useLow ? nL : nM;
                    double spb = 60.0 / file.bpm;
                    double here = Math.Max(Peak(oFull, t, 0.03).s, 1e-9);
                    double side = Math.Max(Peak(oFull, t - spb / 2, 0.03).s, Peak(oFull, t + spb / 2, 0.03).s);
                    rows.Add((t, off, useLow ? "킥" : "고역", str, side / here));
                }
                // 킥만으로 본 대조: 킥이 뚜렷한 노트(주변 중앙값의 3배 이상)
                var kick = new List<(double t, double off, string band, double str, double halfRatio)>();
                foreach (var t in times)
                {
                    var (oL, sL) = Peak(oLow, t, 0.05);
                    double nL = sL / Ref(oLow, t);
                    if (nL >= 3) kick.Add((t, oL, "킥", nL, 0));
                }
                sb.AppendLine($"  킥 기준({kick.Count}개)");
                Report(sb, "  킥 첫 박", kick.Take(8).ToList());
                Report(sb, "  킥 후렴 중간", kick.Skip(kick.Count / 2 - 4).Take(8).ToList());
                Report(sb, "  킥 끝부분", kick.Skip(kick.Count - 8).ToList());
                Report(sb, "  킥 전체", kick);
                {
                    double mt = kick.Average(r => r.t), mo = kick.Average(r => r.off);
                    double slope = kick.Sum(r => (r.t - mt) * (r.off - mo)) / kick.Sum(r => (r.t - mt) * (r.t - mt));
                    sb.AppendLine($"    킥 누적 밀림: {slope * 1000 * (kick.Last().t - kick.First().t):+0.0;-0.0}ms / {kick.Last().t - kick.First().t:0.0}s");
                }
                var noKick = times.Where(t => !kick.Any(k => k.t == t)).ToArray();
                sb.AppendLine($"  킥이 약한 노트 {noKick.Length}개: " + string.Join(" ", noKick.Select(t => { var (o, st) = Peak(oFull, t, 0.05); return $"{t:0.000}({o * 1000:+0;-0}ms ×{st / Ref(oFull, t):0.0})"; })));
                Report(sb, "첫 박(처음 8개)", rows.Take(8).ToList());
                int m = rows.Count / 2;
                Report(sb, "후렴 중간(가운데 8개)", rows.Skip(m - 4).Take(8).ToList());
                Report(sb, "끝부분(마지막 8개)", rows.Skip(rows.Count - 8).ToList());
                Report(sb, "전체", rows);
                // 누적 밀림: 오프셋을 시각에 대해 직선 맞춤
                var strong = rows.Where(r => r.str >= 1.5).ToList();
                if (strong.Count > 4)
                {
                    double mt = strong.Average(r => r.t), mo = strong.Average(r => r.off);
                    double slope = strong.Sum(r => (r.t - mt) * (r.off - mo)) / strong.Sum(r => (r.t - mt) * (r.t - mt));
                    double span = strong.Last().t - strong.First().t;
                    sb.AppendLine($"  누적 밀림(뚜렷한 어택 {strong.Count}개 직선 맞춤): {slope * 1000 * span:+0.0;-0.0}ms / {span:0.0}s");
                }
                var big = rows.Where(r => Math.Abs(r.off) > 0.025 && r.str >= 1.5).ToList();
                sb.AppendLine($"  ±25ms 넘게 어긋난 뚜렷한 어택: {big.Count}개" + (big.Count > 0 ? " → " + string.Join(", ", big.Select(r => $"{r.t:0.000}({r.off * 1000:+0;-0}ms {r.band})")) : ""));
                var half = rows.Where(r => r.halfRatio > 1.3).ToList();
                sb.AppendLine($"  반 박 옆 어택이 1.3배 넘게 센 노트: {half.Count}개" + (half.Count > 0 ? " → " + string.Join(", ", half.Select(r => $"{r.t:0.000}(×{r.halfRatio:0.0})")) : ""));
                var weak = rows.Where(r => r.str < 1.5).ToList();
                sb.AppendLine($"  노트 자리 어택이 약한 노트(주변 중앙값의 1.5배 미만): {weak.Count}개" + (weak.Count > 0 ? " → " + string.Join(", ", weak.Select(r => $"{r.t:0.000}")) : ""));
            }

            if (writeWav)
            {
                var hard = file.difficulties.First(d => d.name == "어려움").notes.Select(n => n.t).Distinct().ToArray();
                string outDir = Path.GetFullPath("Reviews");
                Directory.CreateDirectory(outDir);
                string wav = Path.Combine(outDir, $"{chartId}_hard_click_overlay.wav");
                WriteOverlay(wav, data, ch, sr, file.playStart, file.playEnd, hard);
                sb.AppendLine($"\n청감 검수용: {wav} (음원 {file.playStart:0.0}–{file.playEnd:0.0}s, 어려움 노트 자리에 1.6kHz 클릭, 0초 = 음원 {file.playStart:0.000}s)");
            }
        }
        finally { s.loadType = orig; importer.defaultSampleSettings = s; importer.SaveAndReimport(); }
        return sb.ToString();
    }

    static void Report(StringBuilder sb, string label, List<(double t, double off, string band, double str, double halfRatio)> rows)
    {
        var offs = rows.Where(r => r.str >= 1.5).Select(r => r.off * 1000).OrderBy(v => v).ToArray();
        if (offs.Length == 0) { sb.AppendLine($"  {label}: 뚜렷한 어택 없음"); return; }
        double med = offs[offs.Length / 2];
        double iqr = offs[offs.Length * 3 / 4] - offs[offs.Length / 4];
        sb.AppendLine($"  {label}: 어택−노트 중앙값 {med:+0.0;-0.0}ms, IQR {iqr:0.0}ms, 범위 {offs[0]:+0;-0}~{offs[offs.Length - 1]:+0;-0}ms (n={offs.Length}/{rows.Count})"
                      + (rows.Count <= 8 ? "  [" + string.Join(" ", rows.Select(r => $"{r.t:0.00}:{r.off * 1000:+0;-0}{(r.band == "킥" ? "k" : "h")}")) + "]" : ""));
    }

    // 2차 IIR(RBJ) 고역·저역 통과를 정방향·역방향으로 한 번씩(영위상: 필터 지연이 시각에 섞이지 않음)
    static float[] Band(float[] x, int sr, double lo, double hi)
    {
        var y = Biquad(x, sr, lo, highPass: true);
        y = Biquad(y, sr, hi, highPass: false);
        Array.Reverse(y);
        y = Biquad(y, sr, lo, highPass: true);
        y = Biquad(y, sr, hi, highPass: false);
        Array.Reverse(y);
        return y;
    }

    static float[] Biquad(float[] x, int sr, double f, bool highPass)
    {
        double w = 2 * Math.PI * f / sr, cw = Math.Cos(w), al = Math.Sin(w) / (2 * 0.7071);
        double b0, b1, b2, a0 = 1 + al, a1 = -2 * cw, a2 = 1 - al;
        if (highPass) { b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = b0; } else { b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = b0; }
        var y = new float[x.Length];
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double v = (b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
            x2 = x1; x1 = x[i]; y2 = y1; y1 = v; y[i] = (float)v;
        }
        return y;
    }

    /// <summary>Hop(2ms)마다 4ms 창 RMS.</summary>
    static double[] Envelope(float[] x, int sr)
    {
        int hop = (int)(Hop * sr), win = hop * 2;
        int n = x.Length / hop;
        var e = new double[n];
        for (int k = 0; k < n; k++)
        {
            double sum = 0; int a = k * hop, b = Math.Min(x.Length, a + win);
            for (int i = a; i < b; i++) sum += x[i] * x[i];
            e[k] = Math.Sqrt(sum / Math.Max(1, b - a));
        }
        return e;
    }

    /// <summary>로그 에너지의 10ms 상승분(양수만). 어택 시작 근처에서 최대.</summary>
    static double[] Onset(double[] e)
    {
        var o = new double[e.Length];
        const int lag = 5;
        for (int k = lag; k < e.Length; k++)
        {
            double d = Math.Log(e[k] + 1e-5) - Math.Log(e[k - lag] + 1e-5);
            o[k] = d > 0 ? d : 0;
        }
        return o;
    }

    static (double off, double s) Peak(double[] o, double t, double radius)
    {
        int c = (int)Math.Round(t / Hop), r = (int)(radius / Hop);
        int best = c; double bs = -1;
        for (int k = Math.Max(0, c - r); k <= Math.Min(o.Length - 1, c + r); k++) if (o[k] > bs) { bs = o[k]; best = k; }
        // 어택 상승 구간(lag 5칸 = 10ms)의 중심을 어택 시각으로 본다
        return ((best - 2.5) * Hop - t, bs);
    }

    /// <summary>주변 ±2초 온셋 중앙값(상대 세기 기준).</summary>
    static double Ref(double[] o, double t)
    {
        int c = (int)(t / Hop), r = (int)(2.0 / Hop);
        var w = new List<double>();
        for (int k = Math.Max(0, c - r); k < Math.Min(o.Length, c + r); k += 3) w.Add(o[k]);
        w.Sort();
        return Math.Max(w[w.Count / 2], 1e-4);
    }

    static void WriteOverlay(string path, float[] data, int ch, int sr, double from, double to, double[] notes)
    {
        int a = (int)(from * sr), b = Math.Min(data.Length / ch, (int)(to * sr));
        int n = b - a;
        var outp = new float[n * 2];
        for (int i = 0; i < n; i++)
        {
            float l = data[(a + i) * ch], r = data[(a + i) * ch + (ch > 1 ? 1 : 0)];
            outp[2 * i] = l * 0.7f; outp[2 * i + 1] = r * 0.7f;
        }
        int clickLen = (int)(0.03 * sr);
        foreach (var t in notes)
        {
            int s0 = (int)Math.Round((t - from) * sr);
            for (int i = 0; i < clickLen; i++)
            {
                int k = s0 + i; if (k < 0 || k >= n) continue;
                float v = (float)(Math.Sin(2 * Math.PI * 1600 * i / sr) * Math.Exp(-i / (0.006 * sr)) * 0.5);
                outp[2 * k] += v; outp[2 * k + 1] += v;
            }
        }
        using var fs = new FileStream(path, FileMode.Create);
        using var w = new BinaryWriter(fs);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 4); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(sr); w.Write(sr * 4); w.Write((short)4); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 4);
        foreach (var v in outp) w.Write((short)Mathf.Clamp(v * 32767f, -32768, 32767));
    }
}

public static class EdmPeaks
{
    /// <summary>구간 안에서 대역별 온셋 극댓값(주변 중앙값의 k배 이상)을 나열한다.</summary>
    public static string Run(double from, double to, double lo, double hi, double k)
    {
        string path = "Assets/_Project/Music/EDM.mp3";
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var s = importer.defaultSampleSettings; var orig = s.loadType;
        s.loadType = AudioClipLoadType.DecompressOnLoad; importer.defaultSampleSettings = s; importer.SaveAndReimport();
        try
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            clip.LoadAudioData();
            int sr = clip.frequency, ch = clip.channels;
            int a = (int)((from - 1) * sr), b = (int)((to + 1) * sr);
            var data = new float[(b - a) * ch]; clip.GetData(data, a);
            var mono = new float[b - a];
            for (int i = 0; i < mono.Length; i++) mono[i] = (data[i * ch] + data[i * ch + 1]) / 2;
            var m = typeof(EdmSyncAudit);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var band = lo > 0 ? (float[])m.GetMethod("Band", flags).Invoke(null, new object[] { mono, sr, lo, hi }) : mono;
            var env = (double[])m.GetMethod("Envelope", flags).Invoke(null, new object[] { band, sr });
            var on = (double[])m.GetMethod("Onset", flags).Invoke(null, new object[] { env });
            var sorted = on.OrderBy(v => v).ToArray(); double med = Math.Max(sorted[sorted.Length / 2], 1e-4);
            var sb = new StringBuilder();
            for (int i = 10; i < on.Length - 10; i++)
            {
                double t = from - 1 + (i - 2.5) * 0.002;
                if (t < from || t > to) continue;
                bool max = true; for (int j = -10; j <= 10; j++) if (on[i + j] > on[i]) { max = false; break; }
                if (max && on[i] >= k * med) sb.Append($"{t:0.000}(×{on[i] / med:0}) ");
            }
            return sb.ToString();
        }
        finally { s.loadType = orig; importer.defaultSampleSettings = s; importer.SaveAndReimport(); }
    }
}

public static class EdmBeatEnergy
{
    /// <summary>채보 박마다 킥 대역 포락선: 박 근처 최대(dB), 박 사이 최소(dB), 최대 위치(박 기준 ms), 고역 최대 위치.</summary>
    public static string Run(double from, double to)
    {
        string path = "Assets/_Project/Music/EDM.mp3";
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var s = importer.defaultSampleSettings; var orig = s.loadType;
        s.loadType = AudioClipLoadType.DecompressOnLoad; importer.defaultSampleSettings = s; importer.SaveAndReimport();
        try
        {
            var file = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            clip.LoadAudioData();
            int sr = clip.frequency, ch = clip.channels;
            double t0 = from - 1;
            int a = (int)(t0 * sr), b = (int)((to + 1) * sr);
            var data = new float[(b - a) * ch]; clip.GetData(data, a);
            var mono = new float[b - a];
            for (int i = 0; i < mono.Length; i++) mono[i] = (data[i * ch] + data[i * ch + 1]) / 2;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var m = typeof(EdmSyncAudit);
            var low = (double[])m.GetMethod("Envelope", flags).Invoke(null, new object[] { (float[])m.GetMethod("Band", flags).Invoke(null, new object[] { mono, sr, 40.0, 140.0 }), sr });
            var hiE = (double[])m.GetMethod("Envelope", flags).Invoke(null, new object[] { (float[])m.GetMethod("Band", flags).Invoke(null, new object[] { mono, sr, 1500.0, 5000.0 }), sr });
            var lowOn = (double[])m.GetMethod("Onset", flags).Invoke(null, new object[] { low });
            var hiOn = (double[])m.GetMethod("Onset", flags).Invoke(null, new object[] { hiE });
            Func<double, int> idx = t => (int)Math.Round((t - t0) / 0.002);
            var sb = new StringBuilder("beat  lowMax(dB) lowGap(dB) kickOnset@ms hiOnset@ms\n");
            foreach (var bt in file.beats)
            {
                if (bt < from || bt > to) continue;
                double mx = 0, mn = 1e9; int on = 0, hon = 0; double bo = -1, bh = -1;
                for (int k = idx(bt - 0.06); k <= idx(bt + 0.06); k++) { mx = Math.Max(mx, low[k]); if (lowOn[k] > bo) { bo = lowOn[k]; on = k; } if (hiOn[k] > bh) { bh = hiOn[k]; hon = k; } }
                for (int k = idx(bt + 0.15); k <= idx(bt + 0.25); k++) mn = Math.Min(mn, low[k]);
                sb.AppendLine($"{bt:0.000} {20 * Math.Log10(mx + 1e-6):0.0} {20 * Math.Log10((mx + 1e-6) / (mn + 1e-6)):0.0} {((on - 2.5) * 0.002 + t0 - bt) * 1000:+0;-0}({bo:0.00}) {((hon - 2.5) * 0.002 + t0 - bt) * 1000:+0;-0}({bh:0.00})");
            }
            return sb.ToString();
        }
        finally { s.loadType = orig; importer.defaultSampleSettings = s; importer.SaveAndReimport(); }
    }
}

public static class EdmWave
{
    /// <summary>박마다 전 대역 1ms 최대 진폭(dB)을 박 −60~+20ms 동안 나열한다. 어택 시작 위치를 눈으로 본다.</summary>
    public static string Run(double from, double to)
    {
        string path = "Assets/_Project/Music/EDM.mp3";
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var s = importer.defaultSampleSettings; var orig = s.loadType;
        s.loadType = AudioClipLoadType.DecompressOnLoad; importer.defaultSampleSettings = s; importer.SaveAndReimport();
        try
        {
            var file = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            clip.LoadAudioData();
            int sr = clip.frequency, ch = clip.channels;
            var sb = new StringBuilder("ms: -60 .. +20 (5ms 칸마다 최대 진폭 dB)\n");
            var onsets = new List<double>();
            foreach (var bt in file.beats)
            {
                if (bt < from || bt > to) continue;
                int a = (int)((bt - 0.1) * sr), n = (int)(0.14 * sr);
                var d = new float[n * ch]; clip.GetData(d, a);
                var env = new double[140];
                for (int ms = 0; ms < 140; ms++) { double mx = 0; for (int i = ms * sr / 1000; i < (ms + 1) * sr / 1000; i++) mx = Math.Max(mx, Math.Abs(d[i * ch]) + Math.Abs(d[i * ch + 1])); env[ms] = 20 * Math.Log10(mx / 2 + 1e-6); }
                // 어택 시작: 직전 20ms 최대보다 6dB 이상 커진 첫 ms(박 −80~+30ms)
                int start = -1;
                for (int ms = 30; ms < 130; ms++) { double pre = env.Skip(ms - 20).Take(20).Max(); if (env[ms] >= pre + 6) { start = ms; break; } }
                double startMs = start < 0 ? double.NaN : start - 100;
                if (!double.IsNaN(startMs)) onsets.Add(startMs);
                sb.Append($"{bt:0.000} start {startMs,4}ms |");
                for (int ms = 40; ms < 120; ms += 5) sb.Append($" {env.Skip(ms).Take(5).Max(),5:0}");
                sb.AppendLine();
            }
            var o = onsets.OrderBy(v => v).ToArray();
            if (o.Length > 0) sb.AppendLine($"어택 시작(박 기준) 중앙값 {o[o.Length / 2]}ms, n={o.Length}, 사분위 {o[o.Length / 4]}~{o[o.Length * 3 / 4]}ms");
            return sb.ToString();
        }
        finally { s.loadType = orig; importer.defaultSampleSettings = s; importer.SaveAndReimport(); }
    }
}

public static class EdmNoteAttack
{
    /// <summary>
    /// 노트마다 전 대역 1ms 최대 진폭 포락선에서 가장 큰 상승(직전 10ms 최대 대비 dB)이 일어난 시각과 크기.
    /// 시각 = 노트 기준 ms. 상승이 작으면(&lt;6dB) 노트 자리에 뚜렷한 어택이 없다.
    /// times가 비면 채보 어려움+쉬움 노트 시각 전체, 아니면 주어진 시각.
    /// </summary>
    public static string Run(string chartPath, double shiftMs)
    {
        string path = "Assets/_Project/Music/EDM.mp3";
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var s = importer.defaultSampleSettings; var orig = s.loadType;
        s.loadType = AudioClipLoadType.DecompressOnLoad; importer.defaultSampleSettings = s; importer.SaveAndReimport();
        try
        {
            var file = Rhythm.Songs.SongChartFile.FromJson(File.ReadAllText(chartPath));
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            clip.LoadAudioData();
            int sr = clip.frequency, ch = clip.channels;
            var sb = new StringBuilder();
            var all = new SortedSet<double>();
            var rows = new Dictionary<double, (int at, double jump, double level)>();
            foreach (var d in file.difficulties) foreach (var n in d.notes) all.Add(Math.Round(n.t, 4));
            foreach (var t0 in all)
            {
                double t = t0 + shiftMs / 1000;
                int a = (int)((t - 0.1) * sr), n = (int)(0.15 * sr);
                var d = new float[n * ch]; clip.GetData(d, a);
                var env = new double[150];
                for (int ms = 0; ms < 150; ms++) { double mx = 0; for (int i = ms * sr / 1000; i < (ms + 1) * sr / 1000; i++) mx = Math.Max(mx, Math.Abs(d[i * ch]) + Math.Abs(d[i * ch + ch - 1])); env[ms] = 20 * Math.Log10(mx / 2 + 1e-6); }
                int best = -1; double bj = double.NegativeInfinity;
                for (int ms = 60; ms <= 125; ms++) { double pre = env.Skip(ms - 10).Take(10).Max(); double j = env.Skip(ms).Take(3).Max() - pre; if (j > bj) { bj = j; best = ms; } }
                rows[t0] = (best - 100, bj, env.Skip(best).Take(15).Max());
            }
            foreach (var d in file.difficulties)
            {
                var ts = d.notes.Select(x => Math.Round(x.t, 4)).Distinct().OrderBy(x => x).ToList();
                var strong = ts.Where(x => rows[x].jump >= 6).ToList();
                Func<IEnumerable<double>, string> stat = xs =>
                {
                    var v = xs.Where(x => rows[x].jump >= 6).Select(x => (double)rows[x].at).OrderBy(x => x).ToArray();
                    return v.Length == 0 ? "없음" : $"중앙값 {v[v.Length / 2]:+0;-0}ms 사분위 {v[v.Length / 4]:+0;-0}~{v[v.Length * 3 / 4]:+0;-0} (n={v.Length})";
                };
                sb.AppendLine($"[{d.name}] 노트 {ts.Count}개 (이동 {shiftMs:+0;-0}ms) 어택 시작−노트: 처음 8개 {stat(ts.Take(8))} | 가운데 8개 {stat(ts.Skip(ts.Count / 2 - 4).Take(8))} | 마지막 8개 {stat(ts.Skip(ts.Count - 8))} | 전체 {stat(ts)}");
                var weak = ts.Where(x => rows[x].jump < 6).ToList();
                sb.AppendLine($"  어택 약함(<6dB) {weak.Count}개: " + string.Join(" ", weak.Select(x => $"{x:0.000}({rows[x].jump:0.0}dB {rows[x].level:0}dBFS)")));
            }
            return sb.ToString();
        }
        finally { s.loadType = orig; importer.defaultSampleSettings = s; importer.SaveAndReimport(); }
    }
}
