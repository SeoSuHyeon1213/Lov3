using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Rhythm.Core.Analysis;
using UnityEditor;
using UnityEngine;

public static class SongDiag
{
    public static string Run(string name)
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
            var data = new float[clip.samples * clip.channels]; clip.GetData(data, 0);
            var mono = new float[clip.samples];
            for (int i = 0; i < mono.Length; i++) mono[i] = (data[2 * i] + data[2 * i + 1]) / 2;
            var a = SongAnalyzer.Analyze(mono, clip.frequency);
            sb.AppendLine($"{name}: bpm {a.Bpm:0.00} conf {a.Confidence:0.00} wobble {a.TempoWobble*100:0.0}% beats {a.Beats.Length} first {a.FirstBeat:0.000} down {a.DownbeatPhase} bars {a.BarCount}");
            var ints = new System.Collections.Generic.List<double>();
            for (int i = 1; i < a.Beats.Length; i++) ints.Add(60 / (a.Beats[i] - a.Beats[i - 1]));
            var row0 = new StringBuilder("  local bpm/30s: ");
            for (double t = 0; t < a.Duration; t += 30) { var w = ints.Where((v, i) => a.Beats[i] >= t && a.Beats[i] < t + 30).ToList(); if (w.Count > 0) row0.Append($"{w.Average():0.0} "); }
            sb.AppendLine(row0.ToString());
            // 8마디 평균 RMS
            var rms = a.BarRms; var row = new StringBuilder("  RMS/8bars: ");
            for (int i = 0; i < rms.Length; i += 8) row.Append($"{a.BarStart(i):0}s={rms.Skip(i).Take(8).Average():0.000} ");
            sb.AppendLine(row.ToString());
        }
        finally { s.loadType = orig; importer.defaultSampleSettings = s; importer.SaveAndReimport(); }
        return sb.ToString();
    }
}
