using UnityEngine;

namespace Rhythm.Timing
{
    /// <summary>
    /// 곡 시간의 단일 기준. 음악 재생, 노트 위치, 입력 판정이 모두 이 시계를 쓴다.
    ///
    /// - 재생은 AudioSource.PlayScheduled로 DSP 시각에 예약한다.
    /// - AudioSettings.dspTime은 오디오 버퍼 단위로 띄엄띄엄 갱신되므로,
    ///   실시간 시계(realtimeSinceStartup)와의 차이를 천천히 따라가는 방식으로 부드럽게 만든다.
    /// - 입력 이벤트 시각(Input System, realtimeSinceStartup 기준)은 RealtimeToSongTime으로 변환한다.
    /// </summary>
    public sealed class SongClock : MonoBehaviour
    {
        [SerializeField] AudioSource music;

        [Tooltip("오디오 출력 지연 보정(초). 양수면 소리가 늦게 들리는 기기. M1 캘리브레이션에서 채운다.")]
        public double AudioOffset;

        [Tooltip("dspTime-실시간 차이를 따라가는 비율. 작을수록 부드럽고 느리게 따라간다.")]
        [Range(0.001f, 1f)] [SerializeField] float driftFollow = 0.05f;

        double dspStart;
        double realToDsp;
        double lastDspSample = -1;

        double pausedSongTime;

        public AudioSource Music => music;
        public bool IsScheduled { get; private set; }
        public bool IsPaused { get; private set; }

        /// <summary>현재 곡 시간(초). 곡 시작 전이면 음수. 일시정지 중에는 멈춘 시각.</summary>
        public double Now => IsPaused ? pausedSongTime : RealtimeToSongTime(Time.realtimeSinceStartupAsDouble);

        /// <summary>realtimeSinceStartup 기준 시각을 곡 시간으로 변환한다.</summary>
        public double RealtimeToSongTime(double realtime) => realtime + realToDsp - dspStart - AudioOffset;

        /// <summary>leadIn초 뒤에 곡 시간 0이 오도록 재생을 예약한다.</summary>
        public void Play(AudioClip clip, double leadIn = 1.0)
        {
            music.Stop();
            music.clip = clip;
            IsPaused = false;
            StartAt(-leadIn, 0.0);
        }

        /// <summary>음원의 songTime초 지점부터 delay초 뒤에 재생한다(곡 중간의 하이라이트 구간 재생).</summary>
        public void PlayFrom(AudioClip clip, double songTime, double delay = 0.15)
        {
            music.Stop();
            music.clip = clip;
            IsPaused = false;
            StartAt(songTime, delay);
        }

        public void Stop()
        {
            music.Stop();
            IsScheduled = false;
            IsPaused = false;
        }

        /// <summary>곡 시간을 멈춘다. 음악도 멈춘다.</summary>
        public void Pause()
        {
            if (!IsScheduled || IsPaused) return;
            pausedSongTime = Now;
            music.Stop();
            IsPaused = true;
        }

        /// <summary>
        /// 멈춘 지점에서 rewind초 앞으로 되감아 다시 재생한다. 다시 시작하는 노트를 미리 볼 수 있게 한다.
        /// delay는 오디오 예약에 필요한 여유(초).
        /// </summary>
        public void Resume(double rewind = 1.0, double delay = 0.1)
        {
            if (!IsPaused) return;
            IsPaused = false;
            StartAt(pausedSongTime - rewind + delay, delay);
        }

        /// <summary>지금부터 delay초 뒤에 곡 시간이 정확히 songTime이 되도록 음악을 예약한다.</summary>
        void StartAt(double songTime, double delay)
        {
            double dspNow = AudioSettings.dspTime;
            double startDsp = dspNow + delay;
            dspStart = startDsp - songTime - AudioOffset;  // Now = dsp - dspStart - AudioOffset
            realToDsp = dspNow - Time.realtimeSinceStartupAsDouble;
            lastDspSample = dspNow;

            var clip = music.clip;
            double clipTime = songTime + AudioOffset;      // startDsp 시점에 재생돼야 할 음원 위치
            if (clipTime >= 0)
            {
                int sample = (int)(clipTime * clip.frequency);
                if (sample < clip.samples)
                {
                    music.timeSamples = sample;
                    music.PlayScheduled(startDsp);
                }
            }
            else
            {
                music.timeSamples = 0;
                music.PlayScheduled(dspStart);              // 음원 0초 = 곡 시간 -AudioOffset
            }
            IsScheduled = true;
        }

        void Update()
        {
            if (!IsScheduled) return;

            double dsp = AudioSettings.dspTime;
            if (dsp == lastDspSample) return; // 이번 프레임에 DSP 시계가 갱신되지 않았다
            lastDspSample = dsp;

            double measured = dsp - Time.realtimeSinceStartupAsDouble;
            double error = measured - realToDsp;

            // 오디오 장치 재시작 등으로 크게 어긋나면 즉시 맞추고, 평소에는 천천히 따라간다.
            if (System.Math.Abs(error) > 0.1) realToDsp = measured;
            else realToDsp += error * driftFollow;
        }
    }
}
