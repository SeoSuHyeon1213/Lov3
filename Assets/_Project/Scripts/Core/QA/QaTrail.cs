using System;
using System.Collections.Generic;

namespace Rhythm.Core.QA
{
    /// <summary>
    /// 최근 몇 분(기본 3분)의 사건 기록. QA 신고에 함께 보낸다(S-QATools SDK의 3분 기록과 같은 규칙).
    /// - 같은 종류·내용이 이어지면 새 줄 대신 n을 올린다(×n).
    /// - 오래된 줄과 넘치는 줄은 버린다. 시각은 밀리초(호출하는 쪽이 정한 시계).
    /// </summary>
    public sealed class QaTrail
    {
        public struct Entry
        {
            public long T;
            public string Kind;
            public string Text;
            public int N;
        }

        public const int MaxEntries = 400;
        public const int MaxKind = 24, MaxText = 500;

        readonly List<Entry> log = new List<Entry>();
        readonly long keepMs;
        readonly object gate = new object();

        public QaTrail(long keepMs = 180_000) { this.keepMs = keepMs; }

        public int Count { get { lock (gate) return log.Count; } }

        public void Note(long nowMs, string kind, string text)
        {
            kind = Clip(kind ?? "", MaxKind);
            text = Clip(text ?? "", MaxText);
            lock (gate)
            {
                int last = log.Count - 1;
                if (last >= 0 && log[last].Kind == kind && log[last].Text == text)
                {
                    var e = log[last];
                    e.N = Math.Min(9999, e.N + 1);
                    e.T = nowMs;
                    log[last] = e;
                }
                else log.Add(new Entry { T = nowMs, Kind = kind, Text = text, N = 1 });
                Prune(nowMs);
            }
        }

        public bool HasKindSince(string kind, long nowMs)
        {
            lock (gate)
            {
                Prune(nowMs);
                foreach (var e in log) if (e.Kind == kind) return true;
                return false;
            }
        }

        /// <summary>보낼 모양: 지금으로부터 몇 ms 전인지(ago).</summary>
        public List<(long ago, string kind, string text, int n)> Snapshot(long nowMs)
        {
            lock (gate)
            {
                Prune(nowMs);
                var list = new List<(long, string, string, int)>(log.Count);
                foreach (var e in log) list.Add((Math.Max(0, nowMs - e.T), e.Kind, e.Text, e.N));
                return list;
            }
        }

        void Prune(long nowMs)
        {
            int drop = 0;
            while (drop < log.Count && nowMs - log[drop].T > keepMs) drop++;
            if (log.Count - drop > MaxEntries) drop = log.Count - MaxEntries;
            if (drop > 0) log.RemoveRange(0, drop);
        }

        static string Clip(string s, int max) => s.Length <= max ? s : s.Substring(0, max);
    }
}
