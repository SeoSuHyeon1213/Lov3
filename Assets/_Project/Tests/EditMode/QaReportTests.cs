using System.Collections.Generic;
using NUnit.Framework;
using Rhythm.Core.QA;

namespace Rhythm.Tests
{
    /// <summary>QA 신고: 3분 기록 규칙과 신고함(S-QATools) 서버 규칙에 맞는 JSON.</summary>
    public class QaReportTests
    {
        [Test]
        public void Trail_MergesRepeats_AndDropsOldEntries()
        {
            var t = new QaTrail(keepMs: 180_000);
            t.Note(0, "log", "[Play] 시작");
            t.Note(1_000, "error", "NullReference");
            t.Note(2_000, "error", "NullReference");
            t.Note(3_000, "error", "NullReference");
            var s = t.Snapshot(4_000);
            Assert.AreEqual(2, s.Count);
            Assert.AreEqual(3, s[1].n);              // 같은 내용이 이어지면 ×3
            Assert.AreEqual(1_000, s[1].ago);        // 마지막으로 일어난 때 기준

            var later = t.Snapshot(182_500);         // 첫 줄(0ms)은 3분이 지나 사라진다
            Assert.AreEqual(1, later.Count);
            Assert.AreEqual("error", later[0].kind);
        }

        [Test]
        public void Trail_KeepsAtMost400_AndClipsText()
        {
            var t = new QaTrail();
            for (int i = 0; i < 450; i++) t.Note(i, "tap", "n" + i);
            t.Note(500, "x", new string('가', 900));
            var s = t.Snapshot(600);
            Assert.AreEqual(QaTrail.MaxEntries, s.Count);
            Assert.AreEqual(QaTrail.MaxText, s[s.Count - 1].text.Length);
        }

        [Test]
        public void Kind_FollowsServerPattern()
        {
            Assert.IsTrue(QaPayload.IsValidKind("bug"));
            Assert.IsTrue(QaPayload.IsValidKind("art_sound"));
            Assert.IsTrue(QaPayload.IsValidKind("timing"));
            Assert.IsFalse(QaPayload.IsValidKind("Bug"));
            Assert.IsFalse(QaPayload.IsValidKind("1bug"));
            Assert.IsFalse(QaPayload.IsValidKind("sync-judge"));
            Assert.IsFalse(QaPayload.IsValidKind(""));
        }

        [Test]
        public void Validate_NeedsTextRatingOrShot()
        {
            var r = new QaPayload.Report { Project = "lov3", Kind = "bug", Message = "  " };
            Assert.IsNotNull(QaPayload.Validate(r));
            r.Message = "판정선 아래에서 노트가 사라져요";
            Assert.IsNull(QaPayload.Validate(r));
            Assert.IsNull(QaPayload.Validate(new QaPayload.Report { Project = "lov3", Kind = "fun", Rating = "good" }));
            Assert.IsNotNull(QaPayload.Validate(new QaPayload.Report { Project = "lov3", Kind = "fun", Rating = "great" }));
        }

        [Test]
        public void ToJson_EscapesText_AndWritesAllFields()
        {
            var r = new QaPayload.Report
            {
                Project = "lov3", Kind = "timing", Message = "\"늦게\" 판정\n두 줄\\끝", Version = "0.1.0", Channel = "test", Platform = "other",
                Context = new Dictionary<string, object> { ["song"] = "edm", ["songTime"] = 12.3456789, ["combo"] = 7, ["hitSound"] = true },
                Env = new Dictionary<string, object> { ["screen"] = "2340x1080" },
                Trail = new List<(long, string, string, int)> { (1500, "log", "[Play] 시작", 1) },
            };
            string json = QaPayload.ToJson(r);
            StringAssert.Contains("\"message\":\"\\\"늦게\\\" 판정\\n두 줄\\\\끝\"", json);
            StringAssert.Contains("\"kind\":\"timing\"", json);
            StringAssert.Contains("\"context\":{\"song\":\"edm\",\"songTime\":12.3457,\"combo\":7,\"hitSound\":true}", json);
            StringAssert.Contains("\"trail\":[{\"ago\":1500,\"kind\":\"log\",\"text\":\"[Play] 시작\",\"n\":1}]", json);
            StringAssert.DoesNotContain("\"shot\"", json);   // 사진이 없으면 보내지 않는다
            StringAssert.DoesNotContain("\"rating\"", json);
        }

        [Test]
        public void SmallObject_CutsToServerLimit()
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < 100; i++) d["key" + i] = new string('x', 100);
            string s = QaPayload.SmallObject(d, QaPayload.MaxEnvChars);
            Assert.LessOrEqual(s.Length, QaPayload.MaxEnvChars);
            StringAssert.EndsWith("\"_cut\":true}", s);
            StringAssert.StartsWith("{\"key0\":", s);
        }

        [Test]
        public void ParsesServerResponses()
        {
            Assert.AreEqual(42, QaPayload.ParseId("{\"ok\":true,\"id\":42}"));
            Assert.AreEqual(0, QaPayload.ParseId("{\"ok\":false}"));
            Assert.AreEqual("등록되지 않은 프로젝트예요", QaPayload.ParseError("{\"ok\":false,\"error\":\"등록되지 않은 프로젝트예요\"}"));
            Assert.IsNull(QaPayload.ParseError("<html>"));
        }
    }
}
