using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using Rhythm.Gameplay;
using Rhythm.QA;
// QA 신고 검수(로컬 신고함 http://localhost:8787 로 보냄 — PlayerPrefs qa_endpoint 를 미리 넣어 둘 것):
// 진입 화면 단추 캡처 → 대표곡 시작 → 플레이 중 단추 숨김 확인 → 신고 창(게임 멈춤) 캡처 → 글 쓰고 보내기 → 결과.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var pc = Object.FindAnyObjectByType<PlayController>();
var sb = new System.Text.StringBuilder();
string Shot(string name) { ScreenCapture.CaptureScreenshot("Screenshots/" + name); return name; }
async System.Threading.Tasks.Task Frames(int n) { int f = Time.frameCount; await Wait.Until(() => Time.frameCount > f + n, 10000); }

await Frames(10);
var qa = QaReporter.Instance;
var panel = qa.GetComponentInChildren<QaReportPanel>();
var fb = (Button)typeof(QaReportPanel).GetField("floatButton", F).GetValue(panel);
sb.Append($"entry: button={fb.gameObject.activeInHierarchy}\n");
Shot("qa_button_entry.png");
await Frames(4);

Debug.Log("[Play] QA 검수: 오류 기록 시험용 로그");
Debug.LogError("QA 검수용 가짜 오류(무시)");
pc.StartFeatured(pc.CurrentDifficulty);
string State() => typeof(PlayController).GetField("state", F).GetValue(pc).ToString();
await Wait.Until(() => State() == "Playing", 20000);
await Wait.Until(() => Time.frameCount % 120 == 0, 10000);
sb.Append($"playing: state={State()} button={fb.gameObject.activeInHierarchy}\n");

qa.Open("timing");
await Wait.Until(() => QaReporter.IsOpen, 5000);
await Frames(3);
sb.Append($"opened: state={State()} button={fb.gameObject.activeInHierarchy} blocks={QaReporter.BlocksInput}\n");
var input = (InputField)typeof(QaReportPanel).GetField("input", F).GetValue(panel);
input.text = "후렴 들어가는 부분에서 노트가 음악보다 조금 늦게 오는 것 같아요 (검수용 시험 신고)";
await Frames(3);
Shot("qa_panel_play.png");
await Frames(4);

typeof(QaReportPanel).GetMethod("Send", F).Invoke(panel, null);
var status = (Text)typeof(QaReportPanel).GetField("status", F).GetValue(panel);
await Wait.Until(() => status.text.Length > 0, 25000);
await Frames(2);
Shot("qa_panel_sent.png");
sb.Append($"status: {status.text}\n");
await Wait.Until(() => !QaReporter.IsOpen, 5000);
await Frames(3);
sb.Append($"closed: state={State()} button={fb.gameObject.activeInHierarchy}\n");
return sb.ToString();
