using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Rhythm.Core.QA
{
    /// <summary>
    /// S-QATools 신고함(POST /api/reports)에 보내는 JSON을 만든다. 서버 규칙에 맞춰 미리 자르고 거른다.
    /// - kind: 영어 소문자로 시작, 소문자·숫자·_ (서버 정규식과 같음)
    /// - rating: good / meh / bad 또는 없음
    /// - 내용(message)·rating·사진 중 하나는 있어야 한다
    /// - context는 4000자, env는 2000자 이하(JSON 길이)
    /// </summary>
    public static class QaPayload
    {
        public const int MaxMessage = 4000, MaxContextChars = 4000, MaxEnvChars = 2000;
        static readonly string[] Ratings = { "good", "meh", "bad" };

        public sealed class Report
        {
            public string Project, Kind, Rating, Message, Version, Channel, Platform;
            /// <summary>data:image/jpeg;base64,... 또는 null</summary>
            public string Shot;
            public IDictionary<string, object> Context, Env;
            public IList<(long ago, string kind, string text, int n)> Trail;
        }

        public static bool IsValidKind(string kind)
        {
            if (string.IsNullOrEmpty(kind) || kind.Length > 24 || kind[0] < 'a' || kind[0] > 'z') return false;
            foreach (char c in kind)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return false;
            return true;
        }

        /// <summary>보낼 수 있는지. 안 되면 이유(사람이 읽을 말).</summary>
        public static string Validate(Report r)
        {
            if (string.IsNullOrWhiteSpace(r.Project)) return "project 가 없어요";
            if (!IsValidKind(r.Kind)) return "kind 값이 올바르지 않아요";
            if (r.Rating != null && Array.IndexOf(Ratings, r.Rating) < 0) return "rating 값이 올바르지 않아요";
            if (string.IsNullOrWhiteSpace(r.Message) && r.Rating == null && string.IsNullOrEmpty(r.Shot)) return "한 줄만 적어 주세요.";
            return null;
        }

        public static string ToJson(Report r)
        {
            var sb = new StringBuilder(512 + (r.Shot?.Length ?? 0));
            sb.Append('{');
            bool first = true;
            Field(sb, ref first, "project", r.Project);
            Field(sb, ref first, "kind", r.Kind);
            if (r.Rating != null) Field(sb, ref first, "rating", r.Rating);
            Field(sb, ref first, "message", Clip((r.Message ?? "").Trim(), MaxMessage));
            if (r.Version != null) Field(sb, ref first, "version", Clip(r.Version, 40));
            if (r.Channel != null) Field(sb, ref first, "channel", Clip(r.Channel, 20));
            if (r.Platform != null) Field(sb, ref first, "platform", Clip(r.Platform, 20));
            if (r.Context != null) Raw(sb, ref first, "context", SmallObject(r.Context, MaxContextChars));
            if (r.Env != null) Raw(sb, ref first, "env", SmallObject(r.Env, MaxEnvChars));
            if (r.Trail != null)
            {
                var t = new StringBuilder("[");
                for (int i = 0; i < r.Trail.Count; i++)
                {
                    var e = r.Trail[i];
                    if (i > 0) t.Append(',');
                    t.Append("{\"ago\":").Append(e.ago.ToString(CultureInfo.InvariantCulture))
                     .Append(",\"kind\":"); Str(t, e.kind);
                    t.Append(",\"text\":"); Str(t, e.text);
                    t.Append(",\"n\":").Append(e.n.ToString(CultureInfo.InvariantCulture)).Append('}');
                }
                t.Append(']');
                Raw(sb, ref first, "trail", t.ToString());
            }
            if (!string.IsNullOrEmpty(r.Shot)) Field(sb, ref first, "shot", r.Shot);
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// 작은 객체(문자열·수·bool 값만). 너무 길면 뒤쪽 키부터 빼고 "_cut": true 를 단다(서버는 길면 413으로 거절하므로).
        /// </summary>
        public static string SmallObject(IDictionary<string, object> d, int maxChars)
        {
            var keys = new List<string>(d.Keys);
            for (int take = keys.Count; take >= 0; take--)
            {
                var sb = new StringBuilder("{");
                for (int i = 0; i < take; i++)
                {
                    if (i > 0) sb.Append(',');
                    Str(sb, keys[i]);
                    sb.Append(':');
                    Value(sb, d[keys[i]]);
                }
                if (take < keys.Count) sb.Append(take > 0 ? "," : "").Append("\"_cut\":true");
                sb.Append('}');
                if (sb.Length <= maxChars) return sb.ToString();
            }
            return "{}";
        }

        static void Value(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int or long or short or byte: sb.Append(Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture)); break;
                case float or double:
                    double x = Convert.ToDouble(v);
                    if (double.IsNaN(x) || double.IsInfinity(x)) sb.Append("null");
                    else sb.Append(Math.Round(x, 4).ToString("R", CultureInfo.InvariantCulture));
                    break;
                default: Str(sb, Clip(Convert.ToString(v, CultureInfo.InvariantCulture), 300)); break;
            }
        }

        static void Field(StringBuilder sb, ref bool first, string key, string value)
        {
            if (!first) sb.Append(',');
            first = false;
            Str(sb, key);
            sb.Append(':');
            Str(sb, value ?? "");
        }

        static void Raw(StringBuilder sb, ref bool first, string key, string json)
        {
            if (!first) sb.Append(',');
            first = false;
            Str(sb, key);
            sb.Append(':').Append(json);
        }

        public static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        static string Clip(string s, int max)
        {
            if (s == null || s.Length <= max) return s;
            // 서로게이트 쌍 가운데서 자르지 않는다
            int n = max;
            if (char.IsHighSurrogate(s[n - 1])) n--;
            return s.Substring(0, n);
        }

        /// <summary>서버 응답 {"ok":true,"id":12} 에서 id. 못 읽으면 0.</summary>
        public static int ParseId(string body)
        {
            if (string.IsNullOrEmpty(body)) return 0;
            int k = body.IndexOf("\"id\"", StringComparison.Ordinal);
            if (k < 0) return 0;
            k = body.IndexOf(':', k);
            if (k < 0) return 0;
            int i = k + 1, v = 0;
            while (i < body.Length && body[i] == ' ') i++;
            bool any = false;
            while (i < body.Length && char.IsDigit(body[i])) { v = v * 10 + (body[i] - '0'); i++; any = true; }
            return any ? v : 0;
        }

        /// <summary>서버 오류 응답 {"error":"..."} 에서 메시지. 없으면 null.</summary>
        public static string ParseError(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            int k = body.IndexOf("\"error\"", StringComparison.Ordinal);
            if (k < 0) return null;
            int q1 = body.IndexOf('"', body.IndexOf(':', k) + 1);
            if (q1 < 0) return null;
            var sb = new StringBuilder();
            for (int i = q1 + 1; i < body.Length; i++)
            {
                char c = body[i];
                if (c == '\\' && i + 1 < body.Length) { sb.Append(body[++i]); continue; }
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
