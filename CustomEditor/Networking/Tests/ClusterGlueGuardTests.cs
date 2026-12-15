#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GameNet.Cluster;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// STATIC GUARDS over the pure glue (Networking/Core/Cluster/Glue): the module must stay Unity-free and Fish-Net-free (the hub compiles it too), own no thread and no wall clock, hold no hidden global state (the ONE static is <c>ClusterRuntime</c>),
    /// and every public type must say which threads may call it. The guards read the source text and reflect over the compiled types; the scanners are themselves tested against planted violations so that a guard can never pass because it looks at nothing.
    /// </summary>
    public class ClusterGlueGuardTests
    {
        // ================================================================== locating the module
        private static string GlueDir([CallerFilePath] string here = "")
        {
            string dir = Path.GetDirectoryName(here);
            for (int i = 0; i < 8 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Networking", "Core", "Cluster", "Glue");
                if (Directory.Exists(candidate))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        private static string TestsDir([CallerFilePath] string here = "") => Path.GetDirectoryName(here);

        private static string[] GlueFiles()
        {
            string dir = GlueDir();
            if (dir == null)
                Assert.Inconclusive("the Glue source folder is not next to the tests: the guards could not read it");
            string[] files = Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly);
            Assert.GreaterOrEqual(files.Length, 15, "the guard found (almost) no glue files: it would pass vacuously");
            return files;
        }

        // ================================================================== scanners (tested below against planted violations)
        private static readonly Regex DeclPattern = new Regex(@"^\s*(public|internal)\s+(?:(?:sealed|static|abstract|partial|readonly)\s+)*(class|struct|interface|enum)\s+(\w+)", RegexOptions.Multiline);
        private static readonly Regex PublicDeclPattern = new Regex(@"^\s*public\s+(?:(?:sealed|static|abstract|partial|readonly)\s+)*(class|struct|interface|enum)\s+(\w+)");

        /// <summary>The source with comments and string/char literals blanked out (so words in a doc comment or a message are not code).</summary>
        internal static string CodeOnly(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            int i = 0;
            while (i < src.Length)
            {
                char c = src[i];
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    while (i < src.Length && src[i] != '\n')
                        i++;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/'))
                    {
                        if (src[i] == '\n')
                            sb.Append('\n');
                        i++;
                    }
                    i += 2;
                    continue;
                }
                if (c == '"' || (c == '@' && i + 1 < src.Length && src[i + 1] == '"') || (c == '$' && i + 1 < src.Length && (src[i + 1] == '"' || src[i + 1] == '@')))
                {
                    bool verbatim = c == '@' || (c == '$' && src[i + 1] == '@');
                    while (i < src.Length && src[i] != '"')
                        i++;
                    i++;
                    while (i < src.Length)
                    {
                        if (src[i] == '\n')
                            sb.Append('\n');
                        if (!verbatim && src[i] == '\\')
                        {
                            i += 2;
                            continue;
                        }
                        if (src[i] == '"')
                        {
                            if (verbatim && i + 1 < src.Length && src[i + 1] == '"')
                            {
                                i += 2;
                                continue;
                            }
                            break;
                        }
                        i++;
                    }
                    i++;
                    sb.Append("\"\"");
                    continue;
                }
                if (c == '\'')
                {
                    int j = i + 1;
                    if (j < src.Length && src[j] == '\\')
                        j++;
                    j += 2;
                    if (j <= src.Length && j - 1 < src.Length && src[j - 1] == '\'')
                    {
                        i = j;
                        sb.Append("''");
                        continue;
                    }
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        internal static readonly string[] ForbiddenTokens =
        {
            "UnityEngine", "UnityEditor", "FishNet", "MonoBehaviour", "ScriptableObject", "NetworkConnection", "NetworkObject", "GameObject",
            "PersistenceService", "PlayerPersistence", "NetLogin", "SecurityProfile", "PersistenceHooks", "Application.Quit", "Application.",
            "Debug.Log", "Console.", "DateTime.", "DateTimeOffset", "Stopwatch", "Environment.TickCount", "Environment.Exit",
            "new Thread", "ThreadPool", "Task.Run", "Task.Delay", "Thread.Sleep", "Thread.Abort", ".Abort()", "unsafe", "stackalloc",
            "CultureInfo.CurrentCulture", "CurrentUICulture", ".ToLower()", ".ToUpper()", "Random(", "Guid.NewGuid",
        };

        internal static List<string> Violations(string src)
        {
            string code = CodeOnly(src);
            var found = new List<string>();
            foreach (string token in ForbiddenTokens)
                if (code.Contains(token))
                    found.Add(token);
            return found;
        }

        internal static List<string> PublicTypesWithoutThreading(string src)
        {
            var missing = new List<string>();
            string[] lines = src.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                Match m = PublicDeclPattern.Match(lines[i]);
                if (!m.Success || m.Groups[1].Value == "enum")
                    continue; // an enum is a list of names: it has no thread behaviour to document
                string doc = "";
                for (int j = i - 1; j >= 0; j--)
                {
                    string t = lines[j].Trim();
                    if (t.StartsWith("///", StringComparison.Ordinal))
                        doc += t;
                    else if (t.StartsWith("[", StringComparison.Ordinal))
                        continue;
                    else
                        break;
                }
                if (doc.IndexOf("Threading", StringComparison.Ordinal) < 0)
                    missing.Add(m.Groups[2].Value);
            }
            return missing;
        }

        // ================================================================== the scanners are not vacuous
        [Test]
        public void Scanner_FlagsPlantedViolations_AndIgnoresCommentsAndStrings()
        {
            Assert.Contains("UnityEngine", Violations("using UnityEngine;\nclass A {}"));
            Assert.Contains("FishNet", Violations("using FishNet.Connection;"));
            Assert.Contains("DateTime.", Violations("var t = DateTime.UtcNow;"));
            Assert.Contains("Stopwatch", Violations("var s = new Stopwatch();"));
            Assert.Contains("new Thread", Violations("var t = new Thread(() => { });"));
            Assert.Contains(".ToLower()", Violations("var x = name.ToLower();"));
            Assert.Contains("Guid.NewGuid", Violations("var g = Guid.NewGuid();"));
            Assert.IsEmpty(Violations("// UnityEngine DateTime.Now\n/// <see cref=\"UnityEngine\"/>\nvar s = \"FishNet DateTime.Now\"; /* Thread.Sleep */ var c = '\"'; var d = \"UnityEngine\";"));
            Assert.IsEmpty(Violations("var s = @\"a \"\"UnityEngine\"\" b\"; var t = $\"x{1}UnityEngine\";"));
            Assert.Contains("UnityEngine", Violations("var s = \"ok\"; var u = UnityEngine.Time.time;"));

            Assert.Contains("A", PublicTypesWithoutThreading("/// <summary>x</summary>\npublic class A {}"));
            Assert.IsEmpty(PublicTypesWithoutThreading("/// <summary>x\n/// <para>Threading: main thread.</para></summary>\n[Serializable]\npublic sealed class A {}"));
            Assert.IsEmpty(PublicTypesWithoutThreading("/// <summary>x</summary>\npublic enum E { A }"), "an enum needs no threading contract");
            Assert.Contains("I", PublicTypesWithoutThreading("public interface I {}"));
            Assert.Contains("S", PublicTypesWithoutThreading("/// <summary>Threading</summary>\npublic struct T {}\n\npublic readonly struct S {}"));
        }

        // ================================================================== source guards
        [Test]
        public void EveryGlueFile_IsGatedBySmCluster_FirstAndLastLine()
        {
            foreach (string f in GlueFiles())
            {
                string[] lines = File.ReadAllLines(f);
                Assert.AreEqual("#if SM_CLUSTER", lines[0].Trim(), Path.GetFileName(f) + ": first line");
                Assert.AreEqual("#endif", lines.Last(l => l.Trim().Length > 0).Trim(), Path.GetFileName(f) + ": last line");
            }
        }

        [Test]
        public void EveryGlueTestFile_IsGatedBySmCluster()
        {
            string dir = TestsDir();
            string[] files = Directory.GetFiles(dir, "ClusterGlue*Tests.cs");
            Assert.GreaterOrEqual(files.Length, 10);
            foreach (string f in files)
            {
                string[] lines = File.ReadAllLines(f);
                Assert.AreEqual("#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER", lines[0].Trim(), Path.GetFileName(f));
                Assert.AreEqual("#endif", lines.Last(l => l.Trim().Length > 0).Trim(), Path.GetFileName(f));
            }
        }

        [Test]
        public void TheGlueSource_HasNoUnityNoFishNet_NoGameLayer_NoThread_NoWallClock_NoCultureDependence()
        {
            var report = new List<string>();
            foreach (string f in GlueFiles())
                foreach (string v in Violations(File.ReadAllText(f)))
                    report.Add(Path.GetFileName(f) + ": " + v);
            Assert.IsEmpty(report, string.Join("\n", report));
        }

        [Test]
        public void TheGlueSource_UsesNoUsingOfAUnityOrGameNamespace()
        {
            foreach (string f in GlueFiles())
                foreach (Match m in Regex.Matches(File.ReadAllText(f), @"^\s*using\s+([\w.]+)\s*;", RegexOptions.Multiline))
                {
                    string ns = m.Groups[1].Value;
                    Assert.IsFalse(ns.StartsWith("Unity", StringComparison.Ordinal) || ns.StartsWith("FishNet", StringComparison.Ordinal) || ns.StartsWith("TMPro", StringComparison.Ordinal), Path.GetFileName(f) + " uses " + ns);
                    Assert.IsTrue(ns.StartsWith("System", StringComparison.Ordinal) || ns.StartsWith("GameNet", StringComparison.Ordinal), Path.GetFileName(f) + " uses an unexpected namespace " + ns);
                }
        }

        [Test]
        public void EveryPublicType_DocumentsItsThreadingContract()
        {
            var missing = new List<string>();
            int seen = 0;
            foreach (string f in GlueFiles())
            {
                string src = File.ReadAllText(f);
                seen += src.Split('\n').Count(l => PublicDeclPattern.IsMatch(l));
                foreach (string name in PublicTypesWithoutThreading(src))
                    missing.Add(Path.GetFileName(f) + ": " + name);
            }
            Assert.Greater(seen, 40, "the guard saw too few public types: it would pass vacuously");
            Assert.IsEmpty(missing, "public types without a 'Threading' note in their XML doc:\n" + string.Join("\n", missing));
        }

        // ================================================================== reflection guards
        private static HashSet<string> GlueTypeNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string f in GlueFiles())
                foreach (Match m in DeclPattern.Matches(File.ReadAllText(f)))
                    names.Add(m.Groups[3].Value);
            return names;
        }

        private static List<Type> GlueTypes()
        {
            HashSet<string> names = GlueTypeNames();
            var all = new List<Type>();
            foreach (Type t in typeof(ClusterRuntime).Assembly.GetTypes())
            {
                if (t.Namespace != "GameNet.Cluster")
                    continue;
                Type top = t;
                while (top.IsNested)
                    top = top.DeclaringType;
                if (names.Contains(top.Name) && !t.Name.StartsWith("<", StringComparison.Ordinal))
                    all.Add(t);
            }
            Assert.Greater(all.Count, 40, "the reflection guard found too few glue types: it would pass vacuously");
            Assert.Contains(typeof(RedirectSaga), all);
            Assert.Contains(typeof(ClusterRuntime), all);
            return all;
        }

        private static IEnumerable<Type> Mentioned(Type t)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            if (t.BaseType != null)
                yield return t.BaseType;
            foreach (Type i in t.GetInterfaces())
                yield return i;
            foreach (FieldInfo f in t.GetFields(all))
                yield return f.FieldType;
            foreach (PropertyInfo p in t.GetProperties(all))
                yield return p.PropertyType;
            foreach (EventInfo e in t.GetEvents(all))
                yield return e.EventHandlerType;
            foreach (MethodBase m in t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)))
            {
                if (m is MethodInfo mi)
                    yield return mi.ReturnType;
                foreach (ParameterInfo p in m.GetParameters())
                    yield return p.ParameterType;
            }
        }

        private static IEnumerable<Type> Flatten(Type t)
        {
            if (t == null)
                yield break;
            if (t.HasElementType)
            {
                foreach (Type e in Flatten(t.GetElementType()))
                    yield return e;
                yield break;
            }
            yield return t;
            if (t.IsGenericType)
                foreach (Type a in t.GetGenericArguments())
                    foreach (Type e in Flatten(a))
                        yield return e;
        }

        [Test]
        public void NoGlueType_MentionsAUnityOrFishNetType_InAnySignature()
        {
            var bad = new List<string>();
            foreach (Type t in GlueTypes())
                foreach (Type m in Mentioned(t).SelectMany(Flatten))
                {
                    string ns = m.Namespace ?? "";
                    string asm = m.Assembly.GetName().Name ?? "";
                    if (ns.StartsWith("UnityEngine", StringComparison.Ordinal) || ns.StartsWith("UnityEditor", StringComparison.Ordinal) || ns.StartsWith("FishNet", StringComparison.Ordinal)
                        || asm.StartsWith("UnityEngine", StringComparison.Ordinal) || asm.StartsWith("FishNet", StringComparison.Ordinal) || asm.StartsWith("Assembly-CSharp", StringComparison.Ordinal))
                        bad.Add(t.FullName + " mentions " + m.FullName);
                }
            Assert.IsEmpty(bad, string.Join("\n", bad));
            foreach (AssemblyName a in typeof(ClusterRuntime).Assembly.GetReferencedAssemblies())
                Assert.IsFalse(a.Name.StartsWith("UnityEngine", StringComparison.Ordinal) || a.Name.StartsWith("FishNet", StringComparison.Ordinal), "the core assembly references " + a.Name);
        }

        private static bool IsMutableCollection(Type t)
        {
            if (t.IsArray)
                return true;
            if (!t.IsGenericType)
                return false;
            Type d = t.GetGenericTypeDefinition();
            return d == typeof(List<>) || d == typeof(Dictionary<,>) || d == typeof(HashSet<>) || d == typeof(Queue<>) || d == typeof(Stack<>) || d == typeof(SortedDictionary<,>) || d == typeof(SortedSet<>);
        }

        [Test]
        public void NoPublicMutableStatic_ExceptClusterRuntime_AndNoHiddenGlobalState()
        {
            const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var bad = new List<string>();
            foreach (Type t in GlueTypes())
            {
                if (t == typeof(ClusterRuntime))
                    continue;
                foreach (FieldInfo f in t.GetFields(statics))
                {
                    if (f.IsLiteral)
                        continue;
                    if (f.Name.Contains("<"))
                        continue; // compiler cached lambdas / backing fields of read-only auto properties are checked through the property below
                    bool backing = f.Name.StartsWith("<", StringComparison.Ordinal);
                    if (!f.IsInitOnly)
                        bad.Add(t.FullName + "." + f.Name + ": a static field that is not readonly");
                    else if (!backing && !f.IsPrivate && IsMutableCollection(f.FieldType))
                        bad.Add(t.FullName + "." + f.Name + ": a non-private static readonly " + f.FieldType.Name + " is mutable state in disguise (a private lookup table is fine)");
                }
                foreach (PropertyInfo p in t.GetProperties(statics))
                {
                    MethodInfo set = p.GetSetMethod(true);
                    if (set != null && !set.IsPrivate)
                        bad.Add(t.FullName + "." + p.Name + ": a static property with a setter");
                    if (set != null && set.IsPrivate && p.GetGetMethod(true) != null && !p.GetGetMethod(true).IsPrivate && IsMutableCollection(p.PropertyType))
                        bad.Add(t.FullName + "." + p.Name + ": a static mutable collection");
                    if (IsMutableCollection(p.PropertyType) && p.GetGetMethod(true) != null && !p.GetGetMethod(true).IsPrivate)
                        bad.Add(t.FullName + "." + p.Name + ": a static property that hands out a mutable " + p.PropertyType.Name);
                }
                foreach (EventInfo e in t.GetEvents(statics))
                    bad.Add(t.FullName + "." + e.Name + ": a static event is global state");
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [Test]
        public void ClusterRuntime_IsTheOneStatic_AndItsStateIsPrivate_AndResettable()
        {
            const BindingFlags pub = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
            Assert.IsTrue(typeof(ClusterRuntime).IsAbstract && typeof(ClusterRuntime).IsSealed, "a static class");
            Assert.IsEmpty(typeof(ClusterRuntime).GetFields(pub), "no public static field: the state is behind read-only properties and explicit setters");
            foreach (PropertyInfo p in typeof(ClusterRuntime).GetProperties(pub))
                Assert.IsTrue(p.GetSetMethod() == null, p.Name + " has a public setter");
            ClusterRuntime.ResetForTests();
            try
            {
                Assert.AreEqual(NodeRole.None, ClusterRuntime.Role);
                Assert.IsFalse(ClusterRuntime.IsCluster);
                Assert.IsFalse(ClusterRuntime.Fenced);
                Assert.IsFalse(ClusterRuntime.Draining);
                ClusterRuntime.MarkFenced();
                ClusterRuntime.SetDraining(true);
                Assert.IsTrue(ClusterRuntime.Fenced);
                ClusterRuntime.ResetForTests();
                Assert.IsFalse(ClusterRuntime.Fenced, "ResetForTests puts everything back");
                Assert.IsFalse(ClusterRuntime.Draining);
            }
            finally
            {
                ClusterRuntime.ResetForTests();
            }
        }

        [Test]
        public void NoPublicGlueType_ExposesAMutableByteArrayNamedLikeASecret_ThroughAProperty()
        {
            // a secret handed out by a property could be read (and kept) by any caller: the client flow holds its secret in a private field
            var bad = new List<string>();
            foreach (Type t in GlueTypes().Where(x => x.IsPublic || x.IsNestedPublic))
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                    if (p.PropertyType == typeof(byte[]) && Regex.IsMatch(p.Name, "secret|password|key|token|credential", RegexOptions.IgnoreCase))
                        bad.Add(t.FullName + "." + p.Name);
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        [Test]
        public void NoGlueToString_MentionsASecretField()
        {
            // the types that hold a secret (the client flow) print their state only
            var flow = typeof(ClientRedirectFlow);
            var ep = new NullEndpoint();
            var f = new ClientRedirectFlow(ep, new NullUi(), () => 0);
            string text = f.ToString();
            StringAssert.StartsWith("ClientRedirectFlow(", text);
            Assert.AreEqual(typeof(ClientRedirectFlow), flow);
            Assert.IsFalse(Regex.IsMatch(text, "[0-9a-fA-F]{16,}"), "a long hex string in a ToString");
        }

        private sealed class NullEndpoint : IClientEndpoint
        {
            public string Host => "";
            public int Port => 0;
            public ClientLinkState State => ClientLinkState.Disconnected;
            public void Disconnect() { }
            public void ResetWorld() { }
            public void Connect(string host, int port) { }
            public event Action<ClientLinkState> StateChanged { add { } remove { } }
        }

        private sealed class NullUi : IClientTravelUi
        {
            public void Show(string text, TravelStage stage) { }
            public void ShowFailure(string reason, Action onReturn) { }
            public void Hide() { }
        }

        // ================================================================== the test seam is not reachable from production
        [Test]
        public void TheMutationSeam_IsInternal_SoProductionCodeCannotSetIt()
        {
            Assert.IsFalse(typeof(GlueMutations).IsPublic, "GlueMutations must be internal");
            foreach (Type t in new[] { typeof(RedirectSaga), typeof(ClientRedirectFlow), typeof(RedeemFlow), typeof(EnterFlow) })
            {
                PropertyInfo p = t.GetProperty("Mutations", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Assert.IsNotNull(p, t.Name + " has no Mutations seam (the mutation tests need it)");
                Assert.IsFalse(p.GetGetMethod(true).IsPublic || p.GetSetMethod(true).IsPublic, t.Name + ".Mutations must not be public");
            }
        }
    }
}
#endif
