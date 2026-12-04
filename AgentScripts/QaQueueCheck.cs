using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using Rhythm.QA;
// QA 신고 끊김 검수: 닿지 않는 주소(qa_endpoint=http://localhost:8799)에서 보내면 기기에 저장되고 창이 닫히는지.
// 다시 보내는 것은 qa_endpoint를 원래대로 돌린 뒤 Play Mode를 다시 시작해 확인한다.
var F = BindingFlags.NonPublic | BindingFlags.Instance;
var qa = QaReporter.Instance;
var panel = qa.GetComponentInChildren<QaReportPanel>();
qa.Open("bug");
await Wait.Until(() => QaReporter.IsOpen, 5000);
((InputField)typeof(QaReportPanel).GetField("input", F).GetValue(panel)).text = "끊김 시험 신고 (검수용)";
typeof(QaReportPanel).GetMethod("Send", F).Invoke(panel, null);
var status = (Text)typeof(QaReportPanel).GetField("status", F).GetValue(panel);
await Wait.Until(() => status.text.Length > 0, 30000);
string s = status.text;
await Wait.Until(() => !QaReporter.IsOpen, 5000);
var dir = System.IO.Path.Combine(Application.persistentDataPath, "qa_queue");
int n = System.IO.Directory.Exists(dir) ? System.IO.Directory.GetFiles(dir, "*.json").Length : 0;
return $"status: {s}\nqueued files: {n}";
