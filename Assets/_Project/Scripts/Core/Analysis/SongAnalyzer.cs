using System;
using System.Collections.Generic;

namespace Rhythm.Core.Analysis
{
    /// <summary>음원 분석 결과: 박 위치(템포가 조금씩 흔들려도 따라간다), 강박, 마디 에너지.</summary>
    public sealed class AnalysisResult
    {
        /// <summary>박 시각(초, 오름차순). 박 간격은 곡 안에서 조금씩 달라질 수 있다.</summary>
        public double[] Beats;
        /// <summary>대표 템포(박 간격 중앙값 기준).</summary>
        public double Bpm;
        /// <summary>Beats에서 첫 강박(마디 시작)의 번호(0~3).</summary>
        public int DownbeatPhase;
        /// <summary>박 위치의 온셋 평균 ÷ 전체 온셋 평균. 1이면 우연 수준, 클수록 박이 뚜렷하다.</summary>
        public double Confidence;
        /// <summary>박 간격의 변동(표준편차 ÷ 평균). 0이면 완전히 일정한 템포.</summary>
        public double TempoWobble;
        public double Duration;

        /// <summary>온셋 강도(프레임 단위, 0 이상, 표준편차 1로 정규화).</summary>
        public float[] Onset;
        public double FrameRate;

        /// <summary>첫 강박부터 마디별 RMS.</summary>
        public double[] BarRms;

        public double FirstBeat => Beats[0];
        public double BeatPeriod => 60.0 / Bpm;
        public double BarPeriod => 4 * BeatPeriod;
        public double FirstDownbeat => BeatAt(DownbeatPhase);
        public int BarCount => BarRms?.Length ?? 0;

        /// <summary>k번째 박의 시각. 범위 밖은 양 끝 박 간격으로 늘린다.</summary>
        public double BeatAt(int k)
        {
            int n = Beats.Length;
            if (k < 0) return Beats[0] + k * (n > 1 ? Beats[1] - Beats[0] : BeatPeriod);
            if (k >= n) return Beats[n - 1] + (k - n + 1) * (n > 1 ? Beats[n - 1] - Beats[n - 2] : BeatPeriod);
            return Beats[k];
        }

        /// <summary>bar번째 마디의 시작 시각(첫 강박 기준).</summary>
        public double BarStart(int bar) => BeatAt(DownbeatPhase + 4 * bar);

        /// <summary>time 주변 ±radius초 안의 최대 온셋 강도.</summary>
        public double OnsetAt(double time, double radius = 0.035)
        {
            int a = Math.Max(0, (int)Math.Floor((time - radius) * FrameRate));
            int b = Math.Min(Onset.Length - 1, (int)Math.Ceiling((time + radius) * FrameRate));
            double m = 0;
            for (int i = a; i <= b; i++) if (Onset[i] > m) m = Onset[i];
            return m;
        }
    }

    /// <summary>
    /// 템포·박 분석기(박이 뚜렷한 전자음악 대상). AI로 만든 곡처럼 템포가 조금씩 흔들리는 곡도 따라가도록
    /// 고정 격자 대신 동적 계획법 박 추적(Ellis 2007 방식)을 쓴다.
    /// 1. 스펙트럼 플럭스로 온셋 강도를 구한다(창 1024, 10ms 간격).
    /// 2. 자기상관 봉우리와 그 2배·½·3/2·2/3·4/3·3/4배를 템포 후보로 삼는다
    ///    (드럼앤베이스처럼 1.5박 반복 패턴이 있으면 자기상관이 1.5박에 봉우리를 만들기 때문).
    /// 3. 후보마다 박을 추적해, 전 대역 박 강도 × 저음(킥) 박 강도가 가장 큰 후보를 고르고 80~160 BPM으로 접는다.
    /// 4. 박 시각을 이웃 박들과의 직선 맞춤으로 다듬어 떨림을 줄이고,
    ///    실제 소리가 커지는 지점과의 차이(중앙값)만큼 전체를 옮긴다.
    /// 결과는 자동 채보의 출발점이며, 사람이 채보 JSON에서 고칠 수 있다.
    /// </summary>
    public static class SongAnalyzer
    {
        const int Window = 1024;
        const double Tightness = 100;

        public static AnalysisResult Analyze(float[] mono, int sampleRate, double minBpm = 70, double maxBpm = 190)
        {
            if (mono == null || mono.Length < sampleRate * 8) throw new ArgumentException("최소 8초 이상의 음원이 필요합니다.");

            int hop = sampleRate / 100;
            double frameRate = (double)sampleRate / hop;
            float[] onset = OnsetEnvelope(mono, sampleRate, hop);
            double onsetMean = 0;
            foreach (var v in onset) onsetMean += v;
            onsetMean /= onset.Length;

            // 2. 템포 후보
            var candidates = TempoCandidates(onset, frameRate, minBpm, maxBpm);

            // 3. 후보별 박 추적. 점수 = (전 대역 온셋으로 추적한 박의 온셋 평균) × (저음 대역 ≤200Hz로 추적한 박의 저음 온셋 평균).
            //    하이햇처럼 촘촘한 소리는 3/4·4/3배 템포도 그럴듯하게 만들기 때문에, 킥이 박에 오는지로 한 번 더 가린다.
            //    고른 뒤 2배·½배로 접어 플레이하기 좋은 80~160 BPM 안에 넣는다(엇박 칸이 있으므로 92 BPM = 184 BPM 8분음표).
            float[] low = OnsetEnvelope(mono, sampleRate, hop, 200);
            double lowMean = 0;
            foreach (var v in low) lowMean += v;
            lowMean /= low.Length;
            double Mean(float[] env, int[] beats, double m)
            {
                double sum = 0;
                foreach (int f in beats) sum += env[f];
                return sum / Math.Max(1, beats.Length) / Math.Max(1e-9, m);
            }

            int[] bestBeats = null; double bestScore = double.NegativeInfinity, bestBpm = 120;
            foreach (double bpm in candidates)
            {
                double period = 60.0 * frameRate / bpm;
                var beats = TrackBeats(onset, period);
                var lowBeats = TrackBeats(low, period);
                if (beats.Length < 8 || lowBeats.Length < 8) continue;
                double score = Mean(onset, beats, onsetMean) * Mean(low, lowBeats, lowMean);
                if (score > bestScore) { bestScore = score; bestBeats = beats; bestBpm = bpm; }
            }
            if (bestBeats == null) throw new InvalidOperationException("박을 찾지 못했습니다.");
            while (bestBpm < 80 || bestBpm > 160)
            {
                double target = bestBpm < 80 ? bestBpm * 2 : bestBpm / 2;
                var beats = TrackBeats(onset, 60.0 * frameRate / target);
                if (beats.Length < 8) break;
                bestBpm = target; bestBeats = beats;
            }
            // 박과 엇박 중 킥(저음)이 더 센 쪽을 박으로 한다. 하이햇이 엇박에 크게 들어가는 곡에서 반 박 밀리는 것을 막는다.
            bestBeats = PreferLowOnBeat(bestBeats, low);
            double bestConf = Mean(onset, bestBeats, onsetMean);

            // 4. 박 시각 다듬기
            var times = new double[bestBeats.Length];
            for (int i = 0; i < times.Length; i++) times[i] = FrameTime(bestBeats[i], frameRate, sampleRate);
            times = SmoothBeats(times, 4);
            double fine = FinePhaseOffset(mono, sampleRate, times);
            for (int i = 0; i < times.Length; i++) times[i] += fine;
            int firstValid = 0;
            while (firstValid < times.Length && times[firstValid] < 0) firstValid++;
            if (firstValid > 0) times = new List<double>(times).GetRange(firstValid, times.Length - firstValid).ToArray();

            var diffs = new List<double>();
            for (int i = 1; i < times.Length; i++) diffs.Add(times[i] - times[i - 1]);
            diffs.Sort();
            double median = diffs[diffs.Count / 2];
            double mean = 0; foreach (var d in diffs) mean += d; mean /= diffs.Count;
            double var_ = 0; foreach (var d in diffs) var_ += (d - mean) * (d - mean); var_ /= diffs.Count;

            var result = new AnalysisResult
            {
                Beats = times,
                Bpm = Math.Round(60.0 / median, 2),
                Confidence = bestConf,
                TempoWobble = Math.Sqrt(var_) / mean,
                Duration = (double)mono.Length / sampleRate,
                Onset = onset,
                FrameRate = frameRate,
            };
            result.DownbeatPhase = DownbeatPhase(result);
            result.BarRms = BarRms(mono, sampleRate, result);
            return result;
        }

        /// <summary>자기상관 봉우리(상위 4개)와 그 배수 관계에서 템포 후보를 만든다.</summary>
        static List<double> TempoCandidates(float[] onset, double frameRate, double minBpm, double maxBpm)
        {
            int lagMin = (int)Math.Floor(60.0 * frameRate / (maxBpm * 1.5));
            int lagMax = (int)Math.Ceiling(60.0 * frameRate / (minBpm / 1.5));
            var ac = new double[lagMax + 2];
            for (int lag = lagMin; lag <= lagMax + 1; lag++)
            {
                double sum = 0;
                for (int i = 0; i + lag < onset.Length; i++) sum += onset[i] * onset[i + lag];
                ac[lag] = sum / (onset.Length - lag);
            }
            var peaks = new List<(double lag, double v)>();
            for (int lag = lagMin + 1; lag <= lagMax; lag++)
                if (ac[lag] > ac[lag - 1] && ac[lag] >= ac[lag + 1])
                {
                    // 포물선 보간으로 봉우리 위치를 프레임 이하로
                    double a = ac[lag - 1], b = ac[lag], c = ac[lag + 1];
                    double den = a - 2 * b + c;
                    double off = Math.Abs(den) > 1e-12 ? 0.5 * (a - c) / den : 0;
                    peaks.Add((lag + off, b));
                }
            peaks.Sort((x, y) => y.v.CompareTo(x.v));

            var list = new List<double>();
            double[] ratios = { 1, 2, 0.5, 1.5, 2.0 / 3, 4.0 / 3, 0.75 };
            for (int i = 0; i < Math.Min(4, peaks.Count); i++)
            {
                double bpm0 = 60.0 * frameRate / peaks[i].lag;
                foreach (double r in ratios)
                {
                    double bpm = bpm0 * r;
                    if (bpm < minBpm || bpm > maxBpm) continue;
                    bool dup = false;
                    foreach (double e in list) if (Math.Abs(e - bpm) / bpm < 0.01) { dup = true; break; }
                    if (!dup) list.Add(bpm);
                }
            }
            if (list.Count == 0) list.Add(120);
            return list;
        }

        /// <summary>
        /// 동적 계획법 박 추적. score(t) = 온셋(t) + max_p [score(p) − Tightness·ln((t−p)/period)²],
        /// p는 t − 2·period ~ t − period/2. 끝에서 거꾸로 따라가 박 프레임 목록을 얻는다.
        /// </summary>
        static int[] TrackBeats(float[] onset, double period)
        {
            int n = onset.Length;
            // 박 간격 정도의 가우시안으로 살짝 번지게(가까운 온셋이 박을 끌어당기도록)
            var local = new double[n];
            int half = Math.Max(1, (int)Math.Round(period / 32));
            for (int t = 0; t < n; t++)
            {
                double s = 0, w = 0;
                for (int k = -2 * half; k <= 2 * half; k++)
                {
                    int i = t + k; if (i < 0 || i >= n) continue;
                    double g = Math.Exp(-0.5 * (k / (double)half) * (k / (double)half));
                    s += onset[i] * g; w += g;
                }
                local[t] = s / w;
            }

            var score = new double[n];
            var back = new int[n];
            int pMin = (int)Math.Round(period / 2), pMax = (int)Math.Round(period * 2);
            var cost = new double[pMax + 1];
            for (int d = pMin; d <= pMax; d++) { double l = Math.Log(d / period); cost[d] = -Tightness * l * l; }

            bool started = false;
            for (int t = 0; t < n; t++)
            {
                double best = double.NegativeInfinity; int arg = -1;
                for (int d = pMin; d <= pMax && t - d >= 0; d++)
                {
                    double v = score[t - d] + cost[d];
                    if (v > best) { best = v; arg = t - d; }
                }
                if (arg < 0 || !started) { score[t] = local[t]; back[t] = -1; }
                else { score[t] = local[t] + best; back[t] = arg; }
                if (!started && local[t] > 0.01) started = true;
            }

            // 마지막 박: 끝 2박 안에서 점수가 가장 큰 프레임
            int last = n - 1;
            double lastBest = double.NegativeInfinity;
            for (int t = Math.Max(0, n - 1 - (int)(period * 2)); t < n; t++)
                if (score[t] > lastBest) { lastBest = score[t]; last = t; }

            var beats = new List<int>();
            for (int t = last; t >= 0; t = back[t]) { beats.Add(t); if (back[t] < 0) break; }
            beats.Reverse();

            // 앞뒤의 소리 없는 구간 박 제거(무음 인트로·아웃트로에서 추적이 흘러가지 않게)
            double mean = 0; foreach (int f in beats) mean += local[f]; mean /= Math.Max(1, beats.Count);
            int a = 0, b = beats.Count - 1;
            while (a < b && local[beats[a]] < 0.1 * mean) a++;
            while (b > a && local[beats[b]] < 0.1 * mean) b--;
            return beats.GetRange(a, b - a + 1).ToArray();
        }

        static int[] PreferLowOnBeat(int[] beats, float[] low)
        {
            if (beats.Length < 4) return beats;
            double LowAt(int f)
            {
                double m = 0;
                for (int i = Math.Max(0, f - 3); i <= Math.Min(low.Length - 1, f + 3); i++) m = Math.Max(m, low[i]);
                return m;
            }
            double on = 0, off = 0;
            var mids = new int[beats.Length - 1];
            for (int i = 0; i < beats.Length - 1; i++)
            {
                mids[i] = (beats[i] + beats[i + 1]) / 2;
                on += LowAt(beats[i]);
                off += LowAt(mids[i]);
            }
            return off > on * 1.15 ? mids : beats;
        }

        /// <summary>각 박을 앞뒤 radius박과의 직선 맞춤 값으로 바꾼다(템포 흐름은 남기고 떨림만 줄임).</summary>
        static double[] SmoothBeats(double[] t, int radius)
        {
            var o = new double[t.Length];
            for (int i = 0; i < t.Length; i++)
            {
                int a = Math.Max(0, i - radius), b = Math.Min(t.Length - 1, i + radius);
                double sx = 0, sy = 0, sxx = 0, sxy = 0; int n = b - a + 1;
                for (int k = a; k <= b; k++) { sx += k; sy += t[k]; sxx += (double)k * k; sxy += k * t[k]; }
                double den = n * sxx - sx * sx;
                o[i] = Math.Abs(den) < 1e-12 ? t[i] : ((sy * sxx - sx * sxy) + (n * sxy - sx * sy) * i) / den;
                // 직선 맞춤이 원래 박에서 너무 멀면(템포가 급히 바뀌는 곳) 원래 값을 쓴다
                if (Math.Abs(o[i] - t[i]) > 0.03) o[i] = t[i];
            }
            return o;
        }

        /// <summary>프레임 f의 온셋이 가리키는 시각. 창 가운데보다 약간 앞(소리가 창에 들어오는 지점).</summary>
        static double FrameTime(double frame, double frameRate, int sampleRate)
            => frame / frameRate + (Window * 0.5) / sampleRate;

        static float[] OnsetEnvelope(float[] x, int sampleRate, int hop, double maxHz = 8000)
        {
            int frames = (x.Length - Window) / hop + 1;
            int maxBin = Math.Max(2, Math.Min(Window / 2, (int)Math.Ceiling(maxHz * Window / sampleRate)));
            var hann = new double[Window];
            for (int i = 0; i < Window; i++) hann[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Window - 1));

            var re = new double[Window];
            var im = new double[Window];
            var prev = new double[maxBin];
            var flux = new float[frames];
            var fft = new Fft(Window);

            for (int f = 0; f < frames; f++)
            {
                int s = f * hop;
                for (int i = 0; i < Window; i++) { re[i] = x[s + i] * hann[i]; im[i] = 0; }
                fft.Forward(re, im);
                double sum = 0;
                for (int k = 1; k < maxBin; k++)
                {
                    double mag = Math.Log(1 + 100 * Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
                    double d = mag - prev[k];
                    if (d > 0) sum += d;
                    prev[k] = mag;
                }
                flux[f] = (float)sum;
            }

            // 지역 평균을 빼고 양수만 남긴 뒤 표준편차로 정규화
            const int half = 25;
            var outp = new float[frames];
            double acc = 0; int count = 0;
            int lo = 0, hi = -1;
            for (int f = 0; f < frames; f++)
            {
                while (hi < Math.Min(frames - 1, f + half)) { hi++; acc += flux[hi]; count++; }
                while (lo < f - half) { acc -= flux[lo]; lo++; count--; }
                double v = flux[f] - acc / count;
                outp[f] = v > 0 ? (float)v : 0f;
            }
            double sq = 0;
            for (int f = 0; f < frames; f++) sq += outp[f] * outp[f];
            double std = Math.Sqrt(sq / Math.Max(1, frames));
            if (std > 0) for (int f = 0; f < frames; f++) outp[f] = (float)(outp[f] / std);
            return outp;
        }

        /// <summary>박마다 ±30ms 안에서 소리가 가장 크게 커지는 지점을 찾아, 예측 위치와의 차이의 중앙값.</summary>
        static double FinePhaseOffset(float[] x, int sampleRate, double[] beats)
        {
            const int block = 64;
            int blocks = x.Length / block;
            var energy = new double[blocks];
            for (int b = 0; b < blocks; b++)
            {
                double e = 0;
                for (int i = 0; i < block; i++) { double v = x[b * block + i]; e += v * v; }
                energy[b] = e;
            }

            var offsets = new List<(double off, double strength)>();
            int radius = (int)(0.03 * sampleRate / block);
            foreach (double t in beats)
            {
                int c = (int)(t * sampleRate / block);
                double bestRise = 0; int bestB = -1;
                for (int b = Math.Max(1, c - radius); b <= Math.Min(blocks - 1, c + radius); b++)
                {
                    double rise = energy[b] - energy[b - 1];
                    if (rise > bestRise) { bestRise = rise; bestB = b; }
                }
                if (bestB >= 0) offsets.Add(((bestB * block) / (double)sampleRate - t, bestRise));
            }
            if (offsets.Count == 0) return 0;

            // 강한 박의 절반만 쓴다
            offsets.Sort((a, b) => b.strength.CompareTo(a.strength));
            var strong = offsets.GetRange(0, Math.Max(1, offsets.Count / 2)).ConvertAll(o => o.off);
            strong.Sort();
            return strong[strong.Count / 2];
        }

        /// <summary>박 번호를 4로 나눈 나머지별 평균 온셋이 가장 큰 쪽을 강박으로 본다.</summary>
        static int DownbeatPhase(AnalysisResult a)
        {
            var sum = new double[4]; var cnt = new int[4];
            for (int k = 0; k < a.Beats.Length; k++)
            {
                sum[k % 4] += a.OnsetAt(a.Beats[k]);
                cnt[k % 4]++;
            }
            int best = 0;
            for (int p = 1; p < 4; p++)
                if (sum[p] / Math.Max(1, cnt[p]) > sum[best] / Math.Max(1, cnt[best])) best = p;
            return best;
        }

        static double[] BarRms(float[] x, int sampleRate, AnalysisResult a)
        {
            var bars = new List<double>();
            for (int bar = 0; ; bar++)
            {
                double t0 = a.BarStart(bar), t1 = a.BarStart(bar + 1);
                long s0 = (long)(t0 * sampleRate), s1 = (long)(t1 * sampleRate);
                if (s1 > x.Length || bar + 1 > (a.Beats.Length - a.DownbeatPhase) / 4) break;
                double e = 0;
                for (long i = s0; i < s1; i++) e += x[i] * x[i];
                bars.Add(Math.Sqrt(e / Math.Max(1, s1 - s0)));
            }
            return bars.ToArray();
        }

        /// <summary>제자리 기수-2 FFT.</summary>
        sealed class Fft
        {
            readonly int n;
            readonly double[] cos, sin;
            readonly int[] rev;

            public Fft(int n)
            {
                this.n = n;
                cos = new double[n / 2]; sin = new double[n / 2];
                for (int i = 0; i < n / 2; i++) { cos[i] = Math.Cos(-2 * Math.PI * i / n); sin[i] = Math.Sin(-2 * Math.PI * i / n); }
                rev = new int[n];
                int bits = (int)Math.Round(Math.Log(n, 2));
                for (int i = 0; i < n; i++)
                {
                    int r = 0;
                    for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                    rev[i] = r;
                }
            }

            public void Forward(double[] re, double[] im)
            {
                for (int i = 0; i < n; i++)
                {
                    int j = rev[i];
                    if (j > i) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
                }
                for (int size = 2; size <= n; size <<= 1)
                {
                    int halfSize = size / 2, step = n / size;
                    for (int i = 0; i < n; i += size)
                        for (int j = 0; j < halfSize; j++)
                        {
                            int k = j * step;
                            double tr = re[i + j + halfSize] * cos[k] - im[i + j + halfSize] * sin[k];
                            double ti = re[i + j + halfSize] * sin[k] + im[i + j + halfSize] * cos[k];
                            re[i + j + halfSize] = re[i + j] - tr; im[i + j + halfSize] = im[i + j] - ti;
                            re[i + j] += tr; im[i + j] += ti;
                        }
                }
            }
        }
    }
}
