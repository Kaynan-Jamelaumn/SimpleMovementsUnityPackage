#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using GameNet.AntiCheat;
using GameNet.Diagnostics;
using NUnit.Framework;

namespace GameNet.Tests
{
    // Shared helpers of the AntiCheat test files (they live in a file whose name ends in Tests.cs so that every harness that compiles "AntiCheat*Tests.cs" gets them).

    /// <summary>An enforcement that records every call (and can be told to throw, or to call back into the engine).</summary>
    internal sealed class AcEnforcement : IOriginAwareEnforcement
    {
        internal sealed class KickCall
        {
            public long ConnKey;
            public string Reason;
            public string Origin;
        }

        internal sealed class BanCall
        {
            public string Subject;
            public long DurationMs;
            public string BanId;
            public string Reason;
        }

        internal sealed class FlagCall
        {
            public string Subject;
            public string Reason;
        }

        private readonly object gate = new object();
        public readonly List<KickCall> Kicks = new List<KickCall>();
        public readonly List<BanCall> Bans = new List<BanCall>();
        public readonly List<FlagCall> Flags = new List<FlagCall>();
        public bool Throw;
        public Action OnCall;

        public int Total
        {
            get
            {
                lock (gate)
                    return Kicks.Count + Bans.Count + Flags.Count;
            }
        }

        public int KickCount
        {
            get
            {
                lock (gate)
                    return Kicks.Count;
            }
        }

        public int BanCount
        {
            get
            {
                lock (gate)
                    return Bans.Count;
            }
        }

        public int FlagCount
        {
            get
            {
                lock (gate)
                    return Flags.Count;
            }
        }

        private void Enter()
        {
            Action cb = OnCall;
            if (cb != null)
                cb();
            if (Throw)
                throw new InvalidOperationException("enforcement failed on purpose");
        }

        public void Kick(long connKey, string reason)
        {
            Enter();
            lock (gate)
                Kicks.Add(new KickCall { ConnKey = connKey, Reason = reason });
        }

        public void Kick(string origin, long connKey, string reason)
        {
            Enter();
            lock (gate)
                Kicks.Add(new KickCall { ConnKey = connKey, Reason = reason, Origin = origin });
        }

        public void TempBan(string subject, long durationMs, string banId, string reason)
        {
            Enter();
            lock (gate)
                Bans.Add(new BanCall { Subject = subject, DurationMs = durationMs, BanId = banId, Reason = reason });
        }

        public void Flag(string subject, string reason)
        {
            Enter();
            lock (gate)
                Flags.Add(new FlagCall { Subject = subject, Reason = reason });
        }
    }

    /// <summary>An enforcement with only the three methods of the contract (no origin).</summary>
    internal sealed class AcPlainEnforcement : IEnforcement
    {
        public int Kicks;
        public int Bans;
        public int Flags;

        public void Kick(long connKey, string reason) => Interlocked.Increment(ref Kicks);
        public void TempBan(string subject, long durationMs, string banId, string reason) => Interlocked.Increment(ref Bans);
        public void Flag(string subject, string reason) => Interlocked.Increment(ref Flags);
    }

    internal sealed class AcSink : IEvidenceSink
    {
        private readonly object gate = new object();
        public readonly List<EvidenceRecord> Records = new List<EvidenceRecord>();
        public bool Throw;

        public int Count
        {
            get
            {
                lock (gate)
                    return Records.Count;
            }
        }

        public List<EvidenceRecord> Snapshot()
        {
            lock (gate)
                return new List<EvidenceRecord>(Records);
        }

        public void Write(EvidenceRecord record)
        {
            if (Throw)
                throw new InvalidOperationException("sink failed on purpose");
            lock (gate)
                Records.Add(record);
        }
    }

    /// <summary>A metrics registry that remembers every name it was asked for and every value.</summary>
    internal sealed class AcMetrics : IMetrics
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, double> values = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly List<string> names = new List<string>();

        private sealed class Instrument : ICounter, IGauge, IHistogram
        {
            private readonly AcMetrics owner;
            private readonly string name;

            public Instrument(AcMetrics owner, string name)
            {
                this.owner = owner;
                this.name = name;
            }

            public void Inc(double by = 1.0) => owner.Add(name, by);
            public void Set(double value) => owner.Put(name, value);
            public void Add(double delta) => owner.Add(name, delta);
            public void Observe(double value) => owner.Add(name, 1);
        }

        private void Add(string name, double by)
        {
            lock (gate)
            {
                values.TryGetValue(name, out double v);
                values[name] = v + by;
            }
        }

        private void Put(string name, double value)
        {
            lock (gate)
                values[name] = value;
        }

        private Instrument Register(string name)
        {
            lock (gate)
            {
                if (!names.Contains(name))
                    names.Add(name);
            }
            return new Instrument(this, name);
        }

        public ICounter Counter(string name, string help = "") => Register(name);
        public IGauge Gauge(string name, string help = "") => Register(name);
        public IHistogram Histogram(string name, string help = "", double[] bounds = null) => Register(name);

        public List<string> Names
        {
            get
            {
                lock (gate)
                    return new List<string>(names);
            }
        }

        public double Value(string name)
        {
            lock (gate)
                return values.TryGetValue(name, out double v) ? v : 0.0;
        }

        /// <summary>The sum of every series whose name starts with <paramref name="prefix"/> and contains every fragment.</summary>
        public double Sum(string prefix, params string[] fragments)
        {
            double total = 0;
            lock (gate)
            {
                foreach (KeyValuePair<string, double> kv in values)
                {
                    if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                        continue;
                    bool all = true;
                    foreach (string f in fragments)
                        if (kv.Key.IndexOf(f, StringComparison.Ordinal) < 0)
                            all = false;
                    if (all)
                        total += kv.Value;
                }
            }
            return total;
        }
    }

    /// <summary>A log sink that keeps what it is given.</summary>
    internal sealed class AcLog : ILogSink
    {
        private readonly object gate = new object();
        public readonly List<string> Lines = new List<string>();
        public readonly List<LogLevel> Levels = new List<LogLevel>();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            var sb = new StringBuilder();
            sb.Append(category).Append(' ').Append(message);
            for (int i = 0; i < fields.Count; i++)
                sb.Append(' ').Append(fields[i].Key).Append('=').Append(fields[i].Value);
            lock (gate)
            {
                Lines.Add(sb.ToString());
                Levels.Add(level);
            }
        }

        public List<string> Snapshot()
        {
            lock (gate)
                return new List<string>(Lines);
        }

        public bool Contains(string fragment)
        {
            lock (gate)
                foreach (string l in Lines)
                    if (l.IndexOf(fragment, StringComparison.Ordinal) >= 0)
                        return true;
            return false;
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return Lines.Count;
            }
        }
    }

    /// <summary>A strict JSON reader for the tests: it accepts only what RFC 8259 accepts, so an evidence line that parses here is valid JSON.</summary>
    internal static class AcJson
    {
        public static bool TryParse(string text, out object value, out string error)
        {
            value = null;
            error = null;
            try
            {
                int i = 0;
                value = ReadValue(text, ref i, 0);
                SkipWs(text, ref i);
                if (i != text.Length)
                    throw new FormatException("trailing characters at " + i);
                return true;
            }
            catch (FormatException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static object Parse(string text)
        {
            if (!TryParse(text, out object v, out string err))
                throw new FormatException(err + " in: " + (text.Length > 200 ? text.Substring(0, 200) : text));
            return v;
        }

        public static Dictionary<string, object> Object(string text) => (Dictionary<string, object>)Parse(text);

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r'))
                i++;
        }

        private static object ReadValue(string s, ref int i, int depth)
        {
            if (depth > 32)
                throw new FormatException("too deep");
            SkipWs(s, ref i);
            if (i >= s.Length)
                throw new FormatException("unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == '}')
                {
                    i++;
                    return d;
                }
                while (true)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != '"')
                        throw new FormatException("object key expected at " + i);
                    string k = ReadString(s, ref i);
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != ':')
                        throw new FormatException("colon expected at " + i);
                    i++;
                    if (d.ContainsKey(k))
                        throw new FormatException("duplicate key " + k);
                    d[k] = ReadValue(s, ref i, depth + 1);
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (i < s.Length && s[i] == '}')
                    {
                        i++;
                        return d;
                    }
                    throw new FormatException("comma or brace expected at " + i);
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ']')
                {
                    i++;
                    return l;
                }
                while (true)
                {
                    l.Add(ReadValue(s, ref i, depth + 1));
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (i < s.Length && s[i] == ']')
                    {
                        i++;
                        return l;
                    }
                    throw new FormatException("comma or bracket expected at " + i);
                }
            }
            if (c == '"')
                return ReadString(s, ref i);
            if (c == 't' && string.CompareOrdinal(s, i, "true", 0, 4) == 0)
            {
                i += 4;
                return true;
            }
            if (c == 'f' && string.CompareOrdinal(s, i, "false", 0, 5) == 0)
            {
                i += 5;
                return false;
            }
            if (c == 'n' && string.CompareOrdinal(s, i, "null", 0, 4) == 0)
            {
                i += 4;
                return null;
            }
            return ReadNumber(s, ref i);
        }

        private static object ReadNumber(string s, ref int i)
        {
            int start = i;
            if (i < s.Length && s[i] == '-')
                i++;
            if (i >= s.Length)
                throw new FormatException("bad number");
            if (s[i] == '0')
            {
                i++;
            }
            else if (s[i] >= '1' && s[i] <= '9')
            {
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                    i++;
            }
            else
            {
                throw new FormatException("bad number at " + start);
            }
            if (i < s.Length && s[i] == '.')
            {
                i++;
                int digits = 0;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    i++;
                    digits++;
                }
                if (digits == 0)
                    throw new FormatException("bad fraction at " + start);
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-'))
                    i++;
                int digits = 0;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    i++;
                    digits++;
                }
                if (digits == 0)
                    throw new FormatException("bad exponent at " + start);
            }
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static string ReadString(string s, ref int i)
        {
            i++; // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length)
                    throw new FormatException("unterminated string");
                char c = s[i++];
                if (c == '"')
                    break;
                if (c < 0x20)
                    throw new FormatException("raw control character in a string");
                if (c == (char)92)
                {
                    if (i >= s.Length)
                        throw new FormatException("bad escape");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append((char)8); break;
                        case 'f': sb.Append((char)12); break;
                        case 'n': sb.Append((char)10); break;
                        case 'r': sb.Append((char)13); break;
                        case 't': sb.Append((char)9); break;
                        case 'u':
                            if (i + 4 > s.Length)
                                throw new FormatException("bad unicode escape");
                            int code = 0;
                            for (int k = 0; k < 4; k++)
                            {
                                char h = s[i + k];
                                int v = h >= '0' && h <= '9' ? h - '0' : h >= 'a' && h <= 'f' ? h - 'a' + 10 : h >= 'A' && h <= 'F' ? h - 'A' + 10 : -1;
                                if (v < 0)
                                    throw new FormatException("bad hex digit");
                                code = code * 16 + v;
                            }
                            i += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            if (e == (char)92)
                            {
                                sb.Append((char)92);
                                break;
                            }
                            throw new FormatException("bad escape \\" + e);
                    }
                    continue;
                }
                sb.Append(c);
            }
            string result = sb.ToString();
            for (int k = 0; k < result.Length; k++)
            {
                if (char.IsHighSurrogate(result[k]) && k + 1 < result.Length && char.IsLowSurrogate(result[k + 1]))
                {
                    k++;
                    continue;
                }
                if (char.IsSurrogate(result[k]))
                    throw new FormatException("lone surrogate in a string (not valid UTF-8 text)");
            }
            return result;
        }

        /// <summary>True when the raw line has no control characters, no newline and no lone surrogate (what a line-oriented log file needs).</summary>
        public static bool IsCleanLine(string line)
        {
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0) || c == 0x2028 || c == 0x2029)
                    return false;
                if (char.IsHighSurrogate(c) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1]))
                {
                    i++;
                    continue;
                }
                if (char.IsSurrogate(c))
                    return false;
            }
            return true;
        }
    }

    /// <summary>Builders and constants the tests share.</summary>
    internal static class AcKit
    {
        public const long Hour = 3_600_000;

        public static AntiCheatSettings Settings(AntiCheatMode mode = AntiCheatMode.Shadow) => new AntiCheatSettings { Mode = mode };

        public static AntiCheatEngine Engine(AntiCheatClock clock, AntiCheatSettings settings = null, IEnforcement enforcement = null, IEvidenceSink sink = null, IMetrics metrics = null, ILogSink log = null)
            => new AntiCheatEngine(settings ?? Settings(), enforcement, sink, metrics, log, clock.Source, () => 1_700_000_000_000L + clock.NowMs);

        /// <summary>An impossible-tier request of the server's own version (what a modified client sends).</summary>
        public static InvalidRequestEvent Impossible(string subject, long conn = 7, string rpc = "inventory.move") => new InvalidRequestEvent(subject, rpc, InvalidRequestTier.Impossible, 1, 1, conn);

        public static InvalidRequestEvent Possible(string subject, long conn = 7) => new InvalidRequestEvent(subject, "inventory.move", InvalidRequestTier.PossibleUnderLagOrRace, 1, 1, conn);

        /// <summary>Feeds impossible requests one minute apart until the target returns a decision of at least <paramref name="until"/> (or the budget runs out); returns the decision.</summary>
        public static AntiCheatDecision DriveUntil(AntiCheatEngine engine, AntiCheatClock clock, string subject, long conn, AntiCheatAction until, int maxEvents = 200, long gapMs = 6_000)
        {
            AntiCheatDecision last = AntiCheatDecision.None;
            for (int i = 0; i < maxEvents; i++)
            {
                clock.Advance(gapMs);
                last = engine.Report(Impossible(subject, conn));
                if (last.Suggested >= until)
                    return last;
            }
            return last;
        }

        /// <summary>Runs the body with the current culture set to <paramref name="cultureName"/> (and restores it). Skips the test when the runtime has no such culture.</summary>
        public static void WithCulture(string cultureName, Action body)
        {
            CultureInfo old = CultureInfo.CurrentCulture;
            CultureInfo oldUi = CultureInfo.CurrentUICulture;
            CultureInfo c;
            try
            {
                c = new CultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
                Assert.Ignore("culture " + cultureName + " is not available on this runtime");
                return;
            }
            try
            {
                CultureInfo.CurrentCulture = c;
                CultureInfo.CurrentUICulture = c;
                body();
            }
            finally
            {
                CultureInfo.CurrentCulture = old;
                CultureInfo.CurrentUICulture = oldUi;
            }
        }

        /// <summary>Bytes the current thread allocated (exact on the runtimes that can say; -1 elsewhere).</summary>
        public static long AllocatedBytes()
        {
#if NET5_0_OR_GREATER
            return GC.GetAllocatedBytesForCurrentThread(); // lint-ok: guarded by NET5_0_OR_GREATER, the Unity profile never compiles it
#else
            return -1;
#endif
        }
    }

    /// <summary>The helpers have their own tests (a test double that lies would make every other test lie).</summary>
    public class AntiCheatSupportTests
    {
        [Test]
        public void StrictJsonReader_AcceptsValidAndRejectsInvalid()
        {
            Assert.IsTrue(AcJson.TryParse("{\"a\":[1,2.5,-3e2,true,false,null],\"b\":\"x\"}", out _, out _));
            foreach (string bad in new[] { "{\"a\":01}", "{\"a\":1,}", "{'a':1}", "[1 2]", "\"abc", "{\"a\":\"\t\"}", "{\"a\":1}x", "{\"a\":\"\\x\"}", "{\"a\":\"\\ud800\"}", "{\"a\":1,\"a\":2}", "nul", "-", "1.", "{\"a\":.5}" })
                Assert.IsFalse(AcJson.TryParse(bad, out _, out _), bad);
            Dictionary<string, object> o = AcJson.Object("{\"s\":\"a\\\"b\\u0041\",\"n\":1.5}");
            Assert.AreEqual("a\"bA", o["s"]);
            Assert.AreEqual(1.5, o["n"]);
        }

        [Test]
        public void CleanLineCheck_FindsControlCharactersAndLoneSurrogates()
        {
            Assert.IsTrue(AcJson.IsCleanLine("{\"a\":\"plain\"}"));
            Assert.IsFalse(AcJson.IsCleanLine("a" + (char)10 + "b"));
            Assert.IsFalse(AcJson.IsCleanLine("a" + (char)27 + "b"));
            Assert.IsFalse(AcJson.IsCleanLine("a" + (char)0xD800 + "b"));
            Assert.IsTrue(AcJson.IsCleanLine("a" + char.ConvertFromUtf32(0x1F600) + "b"));
        }
    }
}
#endif
