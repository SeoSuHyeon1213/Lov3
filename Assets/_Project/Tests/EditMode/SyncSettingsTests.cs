using System.Collections.Generic;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Settings;
using Rhythm.Songs;
using Rhythm.Timing;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>싱크 보정 추정, 설정 저장, 터치 효과음, 보정 후 판정, 대표곡(EDM) 채보 검수 결과.</summary>
    public sealed class SyncSettingsTests
    {
        static double[] Clicks(int n, double first = 1.0, double spb = 0.6)
        {
            var c = new double[n];
            for (int i = 0; i < n; i++) c[i] = first + i * spb;
            return c;
        }

        [Test]
        public void Calibration_RecoversConstantLag_FromNoisyTaps()
        {
            var clicks = Clicks(20);
            var cal = new SyncCalibration(clicks, 4);
            var rng = new System.Random(7);
            for (int i = 4; i < clicks.Length; i++)
            {
                double jitter = (rng.NextDouble() - 0.5) * 0.030; // ±15ms
                Assert.IsTrue(cal.Add(clicks[i] + 0.042 + jitter));
            }
            var e = cal.Estimate();
            Assert.AreEqual(16, e.Count);
            Assert.AreEqual(0.042, e.Offset, 0.006);
            Assert.IsTrue(e.Reliable);
            Assert.AreEqual(e.Offset, System.Math.Round(e.Offset * 1000) / 1000, 1e-12, "ms 단위로 반올림");
        }

        [Test]
        public void Calibration_IgnoresCountIn_DoubleTaps_AndFarTaps()
        {
            var clicks = Clicks(20);
            var cal = new SyncCalibration(clicks, 4);
            Assert.IsFalse(cal.Add(clicks[1] + 0.01), "준비 박은 받지 않는다");
            Assert.IsTrue(cal.Add(clicks[5] - 0.02));
            Assert.IsFalse(cal.Add(clicks[5] + 0.03), "같은 클릭의 두 번째 탭은 버린다");
            Assert.IsFalse(cal.Add(clicks[19] + 0.35), "어느 클릭과도 반 박(0.3초)보다 먼 탭은 버린다");
            Assert.AreEqual(1, cal.Count);
        }

        [Test]
        public void Calibration_MedianResistsOutliers_AndFlagsUnreliable()
        {
            var clicks = Clicks(20);
            var cal = new SyncCalibration(clicks, 4);
            for (int i = 4; i < 14; i++) cal.Add(clicks[i] + 0.020);
            cal.Add(clicks[14] + 0.250);
            cal.Add(clicks[15] - 0.250);
            var e = cal.Estimate();
            Assert.AreEqual(0.020, e.Offset, 1e-9, "가끔 크게 빗나간 탭에 끌려가지 않는다");
            Assert.IsTrue(e.Reliable);

            var few = new SyncCalibration(clicks, 4);
            for (int i = 4; i < 9; i++) few.Add(clicks[i]);
            Assert.IsFalse(few.Estimate().Reliable, "탭이 너무 적으면 적용하지 않는다");

            var messy = new SyncCalibration(clicks, 4);
            for (int i = 4; i < 20; i++) messy.Add(clicks[i] + (i % 2 == 0 ? 0.12 : -0.12));
            Assert.IsFalse(messy.Estimate().Reliable, "흩어짐이 크면 적용하지 않는다");
            Assert.AreEqual(0, new SyncCalibration(clicks, 4).Estimate().Count);
        }

        [Test]
        public void Calibration_ClampsToMaxOffset()
        {
            // 클릭 간격 0.8초 → 반 박 0.4초지만 오프셋은 ±0.3초로 제한된다
            var clicks = Clicks(20, spb: 0.8);
            var cal = new SyncCalibration(clicks, 4);
            for (int i = 4; i < 20; i++) Assert.IsFalse(cal.Add(clicks[i] + 0.35), "허용 범위 밖");
            Assert.AreEqual(SyncCalibration.MaxOffset, SyncCalibration.Clamp(0.5), 1e-12);
            Assert.AreEqual(-SyncCalibration.MaxOffset, SyncCalibration.Clamp(-0.5), 1e-12);
        }

        /// <summary>측정한 오프셋을 PlayController와 같은 식(t − offset)으로 적용하면 같은 사람이 Perfect를 받는다.</summary>
        [Test]
        public void AppliedOffset_TurnsLateTapsIntoPerfect_WithoutChangingWindows()
        {
            var clicks = Clicks(20);
            var cal = new SyncCalibration(clicks, 4);
            for (int i = 4; i < 20; i++) cal.Add(clicks[i] + 0.070);
            double offset = cal.Estimate().Offset;

            var taps = new List<TapNote>();
            for (int i = 0; i < 16; i++) taps.Add(new TapNote(2.0 + i * 0.5, 0));
            var chart = new Chart(taps);

            Grade Play(double off)
            {
                var s = new TapJudgeSession(chart, JudgeWindows.Default, 0.1);
                var grades = new List<Grade>();
                s.Judged += r => grades.Add(r.Grade);
                foreach (var n in taps) s.Press(n.Time + 0.070 - off);
                s.Finish();
                grades.Sort();
                return grades[grades.Count - 1]; // 가장 나쁜 등급
            }
            Assert.AreEqual(Grade.Great, Play(0), "보정 전: +70ms는 Great");
            Assert.AreEqual(Grade.Perfect, Play(offset), "보정 후: 모두 Perfect");
            Assert.AreEqual(0.045, JudgeWindows.Default.Perfect, 1e-12, "판정 범위는 그대로");
            Assert.AreEqual(0.090, JudgeWindows.Default.Great, 1e-12);
            Assert.AreEqual(0.130, JudgeWindows.Default.Good, 1e-12);
        }

        [Test]
        public void Settings_PersistThroughPlayerPrefs_AndRestore()
        {
            bool hadOffset = PlayerPrefs.HasKey(PlaySettings.OffsetKey), hadHit = PlayerPrefs.HasKey(PlaySettings.HitSoundKey);
            int oldOffset = PlayerPrefs.GetInt(PlaySettings.OffsetKey, 0), oldHit = PlayerPrefs.GetInt(PlaySettings.HitSoundKey, 1);
            try
            {
                PlayerPrefs.DeleteKey(PlaySettings.OffsetKey);
                PlayerPrefs.DeleteKey(PlaySettings.HitSoundKey);
                Assert.AreEqual(0, PlaySettings.InputOffsetMs, "기본 0ms");
                Assert.IsTrue(PlaySettings.HitSoundOn, "기본 켜짐");

                PlaySettings.InputOffsetMs = 37;
                PlaySettings.HitSoundOn = false;
                // 저장소에서 다시 읽는다(재실행과 같은 경로: 메모리 캐시 없음)
                Assert.AreEqual(37, PlayerPrefs.GetInt(PlaySettings.OffsetKey));
                Assert.AreEqual(37, PlaySettings.InputOffsetMs);
                Assert.AreEqual(0.037, PlaySettings.InputOffsetSeconds, 1e-12);
                Assert.IsFalse(PlaySettings.HitSoundOn);

                PlaySettings.InputOffsetMs = 900;
                Assert.AreEqual(300, PlaySettings.InputOffsetMs, "±300ms로 제한");
                PlaySettings.InputOffsetMs = -900;
                Assert.AreEqual(-300, PlaySettings.InputOffsetMs);
                Assert.AreEqual("+12ms", PlaySettings.Format(12));
                Assert.AreEqual("−8ms", PlaySettings.Format(-8));
                Assert.AreEqual("0ms", PlaySettings.Format(0));
            }
            finally
            {
                if (hadOffset) PlayerPrefs.SetInt(PlaySettings.OffsetKey, oldOffset); else PlayerPrefs.DeleteKey(PlaySettings.OffsetKey);
                if (hadHit) PlayerPrefs.SetInt(PlaySettings.HitSoundKey, oldHit); else PlayerPrefs.DeleteKey(PlaySettings.HitSoundKey);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void HitSound_HasNoLeadingSilence_AndIsShort()
        {
            foreach (int rate in new[] { 44100, 48000 })
            {
                var d = HitSoundAudio.Samples(rate);
                Assert.Less(HitSoundAudio.LeadingSilence(d, rate), 0.0005, "첫 0.5ms 안에 소리가 난다");
                Assert.LessOrEqual(d.Length / (double)rate, 0.04);
                float peak = 0; foreach (var v in d) peak = Mathf.Max(peak, Mathf.Abs(v));
                Assert.LessOrEqual(peak, 1f, "클리핑 없음");
                Assert.Less(Mathf.Abs(d[d.Length - 1]), 1e-3f, "끝은 0으로 페이드");
            }
        }

        /// <summary>대표곡 EDM 채보 검수(2026-12-03) 결과가 유지되는지: 드롭 강박·마지막 강박 노트, −20ms 보정, 판정 범위 안 노트 간격.</summary>
        [Test]
        public void EdmChart_ReviewedTimings()
        {
            var json = System.IO.File.ReadAllText("Assets/_Project/Songs/Charts/edm.json");
            var f = SongChartFile.FromJson(json);
            var easy = f.ToChart("쉬움");
            var hard = f.ToChart("어려움");

            bool Has(Chart c, double t) { foreach (var n in c.Taps) if (System.Math.Abs(n.Time - t) < 0.0015) return true; return false; }
            Assert.IsTrue(Has(easy, 148.7967) && Has(hard, 148.7967), "드롭 첫 강박");
            Assert.IsTrue(Has(hard, 149.1967), "드롭 둘째 박(어려움)");
            Assert.IsTrue(Has(easy, 180.8444) && Has(hard, 180.8444), "마지막 강박");
            Assert.IsFalse(Has(hard, 147.2167), "검수 전 시각(+20ms)이 남아 있지 않다");

            Section chorus = default;
            foreach (var s in easy.Sections) if (s.IsChorus) chorus = s;
            Assert.AreEqual(148.7967, chorus.Start, 0.0015, "후렴(드롭) 시작");

            foreach (var c in new[] { easy, hard })
            {
                Assert.GreaterOrEqual(c.Taps[0].Time, f.playStart + 1.0, "첫 노트 전 여유");
                Assert.Less(c.EndTime, f.playEnd, "마지막 노트는 재생 구간 안");
                for (int i = 1; i < c.Taps.Count; i++)
                {
                    double gap = c.Taps[i].Time - c.Taps[i - 1].Time;
                    Assert.IsTrue(gap == 0 || gap >= 0.18, $"노트 간격 {gap:0.000}s at {c.Taps[i].Time:0.000}");
                }
            }
            // 2026-12-04 후렴 난이도별 채보 개편(쉬움 킥·클랩 중심, 어려움 공통 4분 + 저역 8분 뒷박 + 화음 전환 동시치기):
            // 55 → 56, 91 → 128. 근거: Reviews/edm_chorus_evidence.txt, 이전 채보 Reviews/edm.before-chorus-rework.json
            // 2026-12-05 도입 익히기(쉬움·어려움 공통 정박 12개: 한 열 탭 → 인접 열 연속 탭 → 방향 전환): 56 → 68, 128 → 140.
            // 근거: Reviews/chart_tools/edm_chorus_chart.py INTRO, 이전 채보 Reviews/edm.before-intro-teach.json
            Assert.AreEqual(68, easy.Taps.Count);
            Assert.AreEqual(140, hard.Taps.Count);
        }
    }
}
