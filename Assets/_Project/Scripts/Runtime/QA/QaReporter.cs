using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Rhythm.Core.QA;
using Rhythm.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;

namespace Rhythm.QA
{
    /// <summary>
    /// 게임 안 QA 신고. S-QATools 신고함 SDK(qa-report.js)와 같은 서버 API·규칙을 C#으로 옮긴 것.
    /// - 신고 창: 종류 + 한 줄 + 화면 사진(선택). 여는 순간 화면을 찍고, 게임은 Opening에서 멈춘다.
    /// - 최근 3분 기록: 오류·예외는 자동, 「[태그] …」로 시작하는 Debug.Log도 자동, 그 밖은 Note()로.
    /// - 인터넷이 끊기면 기기에 저장했다가 다음 실행 때 다시 보낸다.
    /// - 개인정보(이름·기기 고유 id)는 보내지 않는다.
    /// </summary>
    public sealed class QaReporter : MonoBehaviour
    {
        public static QaReporter Instance { get; private set; }
        /// <summary>신고 창이 떠 있는지(게임 단축키·입력을 막는 데 쓴다).</summary>
        public static bool IsOpen => Instance != null && Instance.open;
        /// <summary>게임 단축키·탭을 무시해야 하는지: 창이 떠 있거나, 여는 중이거나, 이번 프레임에 닫혔을 때(같은 Esc로 게임이 재개되지 않게).</summary>
        public static bool BlocksInput => Instance != null && (Instance.open || Instance.opening || Time.frameCount <= Instance.closedFrame + 1);

        /// <summary>창을 띄우기 직전(화면 사진을 찍은 뒤). 게임을 멈춘다.</summary>
        public event Action Opening;
        /// <summary>창을 닫은 뒤.</summary>
        public event Action Closed;
        /// <summary>지금 진행 상황(곡·모드·점수 등 작은 값만).</summary>
        public Func<Dictionary<string, object>> GetContext;

        readonly QaTrail trail = new QaTrail();
        QaReportPanel panel;
        bool open, opening, sending, buttonVisible = true;
        double startedAt;
        int closedFrame = -10;
        Texture2D shotTex;
        string shotDataUrl;

        public static QaReporter Create()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("QaReporter");
            DontDestroyOnLoad(go);
            return go.AddComponent<QaReporter>();
        }

        /// <summary>3분 기록에 한 줄. 예: Note("곡", "EDM 어려움 시작"). 매 프레임 부르지 말 것.</summary>
        public static void Note(string kind, string text) => Instance?.trail.Note(NowMs, kind, text);

        static long NowMs => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            startedAt = Time.realtimeSinceStartupAsDouble;
            Application.logMessageReceivedThreaded += OnLog;
            panel = new GameObject("QaReportPanel").AddComponent<QaReportPanel>();
            panel.transform.SetParent(transform, false);
            panel.Build(this);
            panel.SetButtonVisible(buttonVisible);
            Note("app", $"시작 v{Application.version} ({QaConfig.Channel})");
        }

        void Start() => StartCoroutine(FlushQueue());

        void OnDestroy()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            if (Instance == this) Instance = null;
            if (shotTex != null) Destroy(shotTex);
        }

        void OnApplicationPause(bool paused) => Note("app", paused ? "백그라운드" : "돌아옴");

        void OnLog(string condition, string stack, LogType type)
        {
            switch (type)
            {
                case LogType.Exception:
                    trail.Note(NowMs, "error", condition + "\n" + FirstLines(stack, 3));
                    break;
                case LogType.Error:
                case LogType.Assert:
                    trail.Note(NowMs, "error", condition);
                    break;
                case LogType.Log:
                    // 게임이 남기는 「[Play] …」「[Sync] …」 같은 사건 로그만(엔진 잡음 제외)
                    if (condition.Length > 2 && condition[0] == '[' && !condition.StartsWith("[QA]"))
                        trail.Note(NowMs, "log", condition);
                    break;
            }
        }

        static string FirstLines(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var lines = s.Split('\n');
            return string.Join("\n", lines, 0, Math.Min(n, lines.Length)).Trim();
        }

        /// <summary>떠 있는 「신고」 단추. 플레이 중에는 숨긴다(입력 영역과 겹치지 않게).</summary>
        public bool ButtonVisible
        {
            get => buttonVisible;
            set { if (buttonVisible == value) return; buttonVisible = value; panel?.SetButtonVisible(value); }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (!open && kb.f8Key.wasPressedThisFrame) Open();
            else if (open && kb.escapeKey.wasPressedThisFrame && !sending) Close();
        }

        /// <summary>신고 창 열기. 화면을 먼저 찍고 → Opening(게임 멈춤) → 창.</summary>
        public void Open(string kind = null)
        {
            if (open || opening) return;
            StartCoroutine(OpenRoutine(kind));
        }

        IEnumerator OpenRoutine(string kind)
        {
            opening = true;
            panel.SetButtonVisible(false);         // 단추가 사진에 찍히지 않게
            yield return new WaitForEndOfFrame();
            CaptureShot();
            try { Opening?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
            open = true;
            opening = false;
            Note("qa", "신고 창 열림");
            panel.Show(kind ?? (trail.HasKindSince("error", NowMs) ? "bug" : null), shotTex, shotDataUrl != null);
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            closedFrame = Time.frameCount;
            panel.Hide();
            panel.SetButtonVisible(buttonVisible);
            try { Closed?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        }

        void CaptureShot()
        {
            if (shotTex != null) { Destroy(shotTex); shotTex = null; }
            shotDataUrl = null;
            Texture2D full = null;
            try
            {
                full = ScreenCapture.CaptureScreenshotAsTexture();
                if (full == null || full.width == 0) return;
                float s = Mathf.Min(1f, (float)QaConfig.ShotMaxEdge / Mathf.Max(full.width, full.height));
                int w = Mathf.Max(1, Mathf.RoundToInt(full.width * s)), h = Mathf.Max(1, Mathf.RoundToInt(full.height * s));
                // 화면 캡처는 sRGB 값을 그대로 담은 텍스처 → 변환 없이(Linear) 옮겨야 색이 뿌옇게 되지 않는다
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Graphics.Blit(full, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                shotTex = new Texture2D(w, h, TextureFormat.RGB24, false);
                shotTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                shotTex.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);

                // 한도 안에 들 때까지 품질을 낮춘다(SDK와 같은 0.75 → 0.15씩)
                for (int q = 75; q >= 30; q -= 15)
                {
                    var jpg = shotTex.EncodeToJPG(q);
                    if (jpg.Length <= QaConfig.MaxShotBytes)
                    {
                        shotDataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpg);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                Note("qa", "화면 사진 실패: " + e.Message);
            }
            finally
            {
                if (full != null) Destroy(full);
            }
        }

        /// <summary>창에서 보내기. 결과는 panel에 알린다.</summary>
        public void Submit(string kind, string rating, string message, bool withShot)
        {
            if (sending) return;
            var report = new QaPayload.Report
            {
                Project = QaConfig.Project,
                Kind = kind,
                Rating = rating,
                Message = message,
                Version = Application.version,
                Channel = QaConfig.Channel,
                Platform = QaConfig.Platform,
                Shot = withShot ? shotDataUrl : null,
                Context = ContextInfo(),
                Env = EnvInfo(),
                Trail = trail.Snapshot(NowMs),
            };
            string problem = QaPayload.Validate(report);
            if (problem != null) { panel.ShowStatus(problem, error: true); return; }
            StartCoroutine(SendRoutine(QaPayload.ToJson(report), kind));
        }

        IEnumerator SendRoutine(string json, string kind)
        {
            sending = true;
            panel.SetSending(true);
            Result res = default;
            yield return Post(json, r => res = r);
            sending = false;
            panel.SetSending(false);

            if (res.Ok)
            {
                Note("qa", $"신고 보냄 #{res.Id} ({kind})");
                Debug.Log($"[QA] 신고 보냄 #{res.Id} ({kind})");
                panel.ShowStatus($"보냈어요. 고마워요! (#{res.Id})", error: false);
                yield return new WaitForSecondsRealtime(1.4f);
                Close();
            }
            else if (res.Network && Enqueue(json))
            {
                Debug.Log("[QA] 인터넷 오류 → 기기에 저장: " + res.Error);
                panel.ShowStatus("인터넷이 불안해서 저장해 뒀어요. 다음에 켜면 다시 보낼게요.", error: false);
                yield return new WaitForSecondsRealtime(2.0f);
                Close();
            }
            else
            {
                Debug.LogWarning($"[QA] 신고 실패 ({res.Status}): {res.Error}");
                panel.ShowStatus("보내지 못했어요: " + (res.Error ?? "알 수 없는 오류"), error: true);
            }
        }

        struct Result
        {
            public bool Ok, Network;
            public long Status;
            public int Id;
            public string Error;
        }

        static IEnumerator Post(string json, Action<Result> done)
        {
            using var req = new UnityWebRequest(QaConfig.Endpoint + "/api/reports", UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)) { contentType = "application/json" },
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 20,
            };
            req.SetRequestHeader("Content-Type", "application/json");
            yield return req.SendWebRequest();
            string body = req.downloadHandler?.text;
            var r = new Result { Status = req.responseCode };
            if (req.result == UnityWebRequest.Result.Success)
            {
                r.Ok = true;
                r.Id = QaPayload.ParseId(body);
            }
            else
            {
                // 응답 코드가 없으면(0) 연결 자체가 안 된 것 → 저장 후 다시
                r.Network = req.result == UnityWebRequest.Result.ConnectionError || req.responseCode == 0;
                r.Error = QaPayload.ParseError(body) ?? req.error;
            }
            done(r);
        }

        // ---------- 끊겼을 때 저장 ----------

        static string QueueDir => Path.Combine(Application.persistentDataPath, "qa_queue");

        static bool Enqueue(string json)
        {
            try
            {
                Directory.CreateDirectory(QueueDir);
                File.WriteAllText(Path.Combine(QueueDir, $"{DateTime.UtcNow.Ticks}.json"), json, new UTF8Encoding(false));
                var files = Directory.GetFiles(QueueDir, "*.json");
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = 0; i < files.Length - QaConfig.QueueMax; i++) File.Delete(files[i]);
                return true;
            }
            catch { return false; }
        }

        IEnumerator FlushQueue()
        {
            string[] files;
            try
            {
                if (!Directory.Exists(QueueDir)) yield break;
                files = Directory.GetFiles(QueueDir, "*.json");
            }
            catch { yield break; }
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var f in files)
            {
                string json;
                try { json = File.ReadAllText(f, Encoding.UTF8); } catch { continue; }
                Result res = default;
                yield return Post(json, r => res = r);
                if (res.Network) yield break;               // 아직 끊김 → 다음 실행 때
                try { File.Delete(f); } catch { /* 다음에 다시 */ }
                Debug.Log(res.Ok ? $"[QA] 저장해 둔 신고 보냄 #{res.Id}" : $"[QA] 저장해 둔 신고 버림 ({res.Status}): {res.Error}");
            }
        }

        // ---------- 함께 보내는 정보 ----------

        Dictionary<string, object> ContextInfo()
        {
            Dictionary<string, object> ctx = null;
            try { ctx = GetContext?.Invoke(); }
            catch (Exception e) { ctx = new Dictionary<string, object> { ["contextError"] = e.Message }; }
            ctx ??= new Dictionary<string, object>();
            ctx["playSec"] = Mathf.RoundToInt((float)(Time.realtimeSinceStartupAsDouble - startedAt));
            ctx["build"] = Application.isEditor ? "editor" : Application.buildGUID is { Length: > 0 } g ? g.Substring(0, Math.Min(8, g.Length)) : "";
            return ctx;
        }

        static Dictionary<string, object> EnvInfo()
        {
            return new Dictionary<string, object>
            {
                ["screen"] = $"{Screen.width}x{Screen.height}",
                ["safeArea"] = $"{Screen.safeArea.x:0},{Screen.safeArea.y:0},{Screen.safeArea.width:0}x{Screen.safeArea.height:0}",
                ["dpi"] = Mathf.RoundToInt(Screen.dpi),
                ["refresh"] = Math.Round(Screen.currentResolution.refreshRateRatio.value, 1),
                ["orientation"] = Screen.width >= Screen.height ? "landscape" : "portrait",
                ["input"] = Application.isMobilePlatform ? "touch" : "mouse",
                ["os"] = SystemInfo.operatingSystem,
                ["device"] = SystemInfo.deviceModel,
                ["gpu"] = SystemInfo.graphicsDeviceName,
                ["api"] = SystemInfo.graphicsDeviceType.ToString(),
                ["memMB"] = SystemInfo.systemMemorySize,
                ["unity"] = Application.unityVersion,
                ["lang"] = Application.systemLanguage.ToString(),
                ["fps"] = Mathf.RoundToInt(1f / Mathf.Max(0.0001f, Time.smoothDeltaTime)),
                ["dspBuffer"] = AudioSettings.GetConfiguration().dspBufferSize,
                ["sampleRate"] = AudioSettings.outputSampleRate,
            };
        }
    }
}
