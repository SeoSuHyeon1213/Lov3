using System.Collections.Generic;
using System.IO;
using System.Text;
using Rhythm.Core;
using Rhythm.Core.Analysis;
using Rhythm.Songs;
using UnityEditor;
using UnityEngine;

namespace Rhythm.EditorTools
{
    /// <summary>
    /// Music 폴더의 음원을 분석해 채보 JSON과 SongLibrary를 만든다.
    ///
    /// - 분석은 Unity가 디코딩한 PCM(재생과 같은 데이터)으로 한다. 그래서 MP3 인코더 지연이 있어도
    ///   분석과 재생의 기준이 같다.
    /// - PCM을 읽으려면 Decompress On Load여야 해서, 분석하는 동안만 바꿨다가
    ///   끝나면 Compressed In Memory(+미리 불러오기)로 돌려 놓는다(곡당 수십 MB → 수 MB).
    /// - 이미 있는 채보 JSON은 덮어쓰지 않는다(사람이 고친 채보 보호). 다시 만들려면 JSON을 지우고 실행.
    /// </summary>
    public static class SongChartBuilder
    {
        const string MusicDir = "Assets/_Project/Music";
        const string SongsDir = "Assets/_Project/Songs";
        const string ChartsDir = SongsDir + "/Charts";
        public const string LibraryPath = SongsDir + "/SongLibrary.asset";

        [MenuItem("Rhythm/곡 분석·채보 생성")]
        static void Menu() => Debug.Log(BuildAll(overwrite: false));

        [MenuItem("Rhythm/곡 분석·채보 다시 생성 (덮어쓰기)")]
        static void MenuOverwrite()
        {
            if (EditorUtility.DisplayDialog("채보 다시 생성", "기존 채보 JSON을 모두 덮어씁니다. 직접 고친 내용은 사라집니다.", "덮어쓰기", "취소"))
                Debug.Log(BuildAll(overwrite: true));
        }

        public static string BuildAll(bool overwrite)
        {
            Directory.CreateDirectory(ChartsDir);
            var report = new StringBuilder();
            var entries = new List<SongLibrary.Entry>();

            var guids = AssetDatabase.FindAssets("t:AudioClip", new[] { MusicDir });
            var paths = new List<string>();
            foreach (var g in guids) paths.Add(AssetDatabase.GUIDToAssetPath(g));
            paths.Sort(System.StringComparer.Ordinal);

            foreach (var path in paths)
            {
                string title = Path.GetFileNameWithoutExtension(path);
                string id = title.ToLowerInvariant().Replace(' ', '_');
                string chartPath = $"{ChartsDir}/{id}.json";

                if (overwrite || !File.Exists(chartPath))
                {
                    try
                    {
                        var file = Analyze(path, id, title, out string summary);
                        File.WriteAllText(chartPath, file.ToJson(), new UTF8Encoding(false));
                        report.AppendLine(summary);
                    }
                    catch (System.Exception e)
                    {
                        report.AppendLine($"{title}: 실패 — {e.Message}");
                        continue;
                    }
                }
                else report.AppendLine($"{title}: 기존 채보 유지");

                SetRuntimeImport(path);
                AssetDatabase.ImportAsset(chartPath);
                entries.Add(new SongLibrary.Entry
                {
                    id = id,
                    title = title,
                    clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path),
                    chart = AssetDatabase.LoadAssetAtPath<TextAsset>(chartPath),
                });
            }

            var lib = AssetDatabase.LoadAssetAtPath<SongLibrary>(LibraryPath);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<SongLibrary>();
                AssetDatabase.CreateAsset(lib, LibraryPath);
            }
            lib.songs = entries;
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            report.Append($"SongLibrary: {entries.Count}곡");
            return report.ToString();
        }

        static SongChartFile Analyze(string path, string id, string title, out string summary)
        {
            var importer = (AudioImporter)AssetImporter.GetAtPath(path);
            var s = importer.defaultSampleSettings;
            if (s.loadType != AudioClipLoadType.DecompressOnLoad)
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                importer.defaultSampleSettings = s;
                importer.SaveAndReimport();
            }

            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (!clip.preloadAudioData || clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            var data = new float[clip.samples * clip.channels];
            if (!clip.GetData(data, 0)) throw new IOException("PCM을 읽지 못했습니다.");

            var mono = new float[clip.samples];
            int ch = clip.channels;
            for (int i = 0; i < mono.Length; i++)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++) sum += data[i * ch + c];
                mono[i] = sum / ch;
            }

            var a = SongAnalyzer.Analyze(mono, clip.frequency);
            var g = ChartGenerator.Generate(a, id);

            var file = new SongChartFile
            {
                songId = id,
                title = title,
                bpm = a.Bpm,
                firstBeat = a.FirstBeat,
                beats = BeatsIn(a, g.PlayStart, g.PlayEnd),
                playStart = g.PlayStart,
                playEnd = g.PlayEnd,
                confidence = a.Confidence,
                sections = System.Array.ConvertAll(g.Sections, x => new SongChartFile.SectionDto { name = x.Name, start = x.Start, end = x.End, isChorus = x.IsChorus }),
                difficulties = new[]
                {
                    new SongChartFile.DifficultyDto { name = ChartGenerator.Easy, notes = ToDto(g.Easy) },
                    new SongChartFile.DifficultyDto { name = ChartGenerator.Hard, notes = ToDto(g.Hard) },
                },
            };
            var chorus = System.Array.Find(g.Sections, x => x.IsChorus);
            summary = $"{title}: {a.Bpm:0.##} BPM(흔들림 {a.TempoWobble * 100:0.0}%), 박 강도 {a.Confidence:0.0}, " +
                      $"후렴 {chorus.Start:0.0}–{chorus.End:0.0}s, 재생 {g.PlayStart:0.0}–{g.PlayEnd:0.0}s, " +
                      $"쉬움 {g.Easy.Length} / 어려움 {g.Hard.Length}노트";
            return file;
        }

        static double[] BeatsIn(AnalysisResult a, double from, double to)
        {
            var list = new List<double>();
            foreach (var t in a.Beats) if (t >= from - 1 && t <= to + 1) list.Add(System.Math.Round(t, 4));
            return list.ToArray();
        }

        static SongChartFile.NoteDto[] ToDto(TapNote[] notes)
            => System.Array.ConvertAll(notes, n => new SongChartFile.NoteDto { t = System.Math.Round(n.Time, 4), x = n.X });

        /// <summary>실행용 가져오기 설정: 압축한 채 메모리에 두고, 씬을 열 때 미리 불러온다(PlayScheduled 지연 방지).</summary>
        static void SetRuntimeImport(string path)
        {
            var importer = (AudioImporter)AssetImporter.GetAtPath(path);
            var s = importer.defaultSampleSettings;
            bool changed = s.loadType != AudioClipLoadType.CompressedInMemory
                           || s.compressionFormat != AudioCompressionFormat.Vorbis
                           || !s.preloadAudioData;
            s.loadType = AudioClipLoadType.CompressedInMemory;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.preloadAudioData = true;
            if (importer.loadInBackground) { importer.loadInBackground = false; changed = true; }
            if (!changed) return;
            importer.defaultSampleSettings = s;
            importer.SaveAndReimport();
        }
    }
}
