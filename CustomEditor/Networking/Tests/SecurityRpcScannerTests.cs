#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The mechanical check that no client-callable handler can skip the shared gate.</summary>
    public class SecurityRpcScannerTests
    {
        private static List<RpcScanFinding> Scan(string source) => RpcSourceScanner.Scan("Test.cs", source);

        [Test]
        public void AGuardedHandlerPasses()
        {
            Assert.AreEqual(0, Scan(@"
class A {
    static readonly RpcId MoveRpc = NetRpcGuard.Define(""inventory.move"");
    [ServerRpc(RequireOwnership = false)]
    private void ServerMove(int slot, NetworkConnection conn = null)
    {
        if (!NetRpcGuard.Enter(conn, MoveRpc)) return;
        DoIt(slot);
    }
}").Count);
        }

        [Test]
        public void TheOwnerOverloadAndLeadingCommentsPass()
        {
            Assert.AreEqual(0, Scan(@"
class A {
    static readonly RpcId AimRpc = NetRpcGuard.Define(""weapon.aim"");
    [ServerRpc]
    void ServerAim(Vector3 d)
    {
        // the guard comes first
        /* really */
        if (!NetRpcGuard.Enter(this, null, AimRpc)) return;
    }
}").Count);
        }

        [Test]
        public void AnUnguardedHandlerIsFlagged_WithItsLine()
        {
            List<RpcScanFinding> f = Scan(@"class A {
    [ServerRpc(RequireOwnership = false)]
    private void ServerTrade(string json, NetworkConnection conn = null)
    {
        var offer = JsonUtility.FromJson<Offer>(json);
    }
}");
            Assert.AreEqual(1, f.Count);
            Assert.AreEqual(5, f[0].Line);
            StringAssert.Contains("JsonUtility", f[0].Message);
        }

        [Test]
        public void TheGuardMustBeTheFirstStatement_NotJustSomewhere()
        {
            Assert.AreEqual(1, Scan(@"
class A {
    static readonly RpcId R = NetRpcGuard.Define(""x"");
    [ServerRpc]
    void ServerX(NetworkConnection conn = null)
    {
        int x = Parse();
        if (!NetRpcGuard.Enter(conn, R)) return;
    }
}").Count);
        }

        [Test]
        public void AnExplicitExemptionIsHonouredOnlyAboveTheAttribute()
        {
            Assert.AreEqual(0, Scan(@"
class A {
    // rpc-guard-ok: a read-only ping with no work behind it
    [ServerRpc]
    void ServerPing() { }
}").Count);
            Assert.AreEqual(1, Scan(@"
class A {
    [ServerRpc]
    void ServerPing() { /* rpc-guard-ok */ }
}").Count);
        }

        [Test]
        public void MentionsInCommentsAndStringsAreIgnored()
        {
            Assert.AreEqual(0, Scan(@"
class A {
    /// <summary>every [ServerRpc] must start with the guard</summary>
    // [ServerRpc] example
    string s = ""[ServerRpc] handler"";
    char c = '""';
    void Other() { }
}").Count);
        }

        [Test]
        public void SeveralHandlersAreEachChecked()
        {
            List<RpcScanFinding> f = Scan(@"
class A {
    static readonly RpcId R1 = NetRpcGuard.Define(""a"");
    static readonly RpcId R3 = NetRpcGuard.Define(""c"");
    [ServerRpc] void One(NetworkConnection conn = null) { if (!NetRpcGuard.Enter(conn, R1)) return; }
    [ServerRpc] void Two(NetworkConnection conn = null) { Work(); }
    [ServerRpc(RequireOwnership = false)] void Three(NetworkConnection conn = null) { if (!NetRpcGuard.Enter(conn, R3)) return; }
    [ServerRpc] void Four(NetworkConnection conn = null) { return; }
}");
            Assert.AreEqual(2, f.Count);
        }

        [Test]
        public void ADeclarationWithoutABodyIsReported()
        {
            Assert.AreEqual(1, Scan(@"
interface I {
    [ServerRpc] void Nothing();
}").Count);
        }

        [Test]
        public void EverySpellingOfTheAttributeIsAHandler()
        {
            // a scanner that only knew "[ServerRpc" right after the bracket missed all of these
            foreach (string attribute in new[] { "[FishNet.Object.ServerRpc(RequireOwnership = false)]", "[UnityEngine.Scripting.Preserve, ServerRpc]", "[ServerRpcAttribute]", "[ ServerRpc ]", "[Preserve, FishNet.Object.ServerRpcAttribute(RequireOwnership = false)]" })
                Assert.AreEqual(1, Scan("class A {\n    " + attribute + "\n    void X(NetworkConnection conn = null) { Work(); }\n}").Count, attribute);
            Assert.AreEqual(0, Scan("class A {\n    [ServerRpcHelperMarker]\n    void X() { Work(); }\n}").Count, "a longer name is not the attribute");
        }

        [Test]
        public void TheGateMustLeaveTheHandler_AndBeTheWholeCondition_AndNameADefinedRpcId()
        {
            string head = "class A {\n    static readonly RpcId R = NetRpcGuard.Define(\"x\");\n    [ServerRpc]\n    void X(NetworkConnection conn = null)\n    {\n";
            Assert.AreEqual(1, Scan(head + "        if (!NetRpcGuard.Enter(conn, R)) { Log(); }\n        Work();\n    }\n}").Count, "a gate that does not return");
            Assert.AreEqual(0, Scan(head + "        if (!NetRpcGuard.Enter(conn, R)) { Log(); return; }\n        Work();\n    }\n}").Count);
            Assert.AreEqual(1, Scan(head + "        if (!NetRpcGuard.Enter(conn, R) && busy) return;\n        Work();\n    }\n}").Count, "mixed into a larger condition");
            Assert.AreEqual(1, Scan(head + "        if (!NetRpcGuard.Enter(conn, Other)) return;\n        Work();\n    }\n}").Count, "an RpcId nothing defines");
            Assert.AreEqual(0, Scan(head + "        if (!NetRpcGuard.Enter(conn, R, data != null ? data.Length : 0)) return;\n        Work();\n    }\n}").Count);
            // an id that another file of the folder (the other half of a partial class) defines is known when the folder is scanned
            string other = "class A {\n    [ServerRpc]\n    void X(NetworkConnection conn = null)\n    {\n        if (!NetRpcGuard.Enter(conn, Elsewhere)) return;\n    }\n}";
            Assert.AreEqual(1, RpcSourceScanner.Scan("Test.cs", other).Count);
            Assert.AreEqual(0, RpcSourceScanner.Scan("Test.cs", other, new[] { "Elsewhere" }).Count);
        }

        [Test]
        public void AnOpenHandlerMustIdentifyTheCallerByItsOwnConnection_NeverByThis()
        {
            string head = "class A {\n    static readonly RpcId R = NetRpcGuard.Define(\"x\");\n";
            Assert.AreEqual(1, Scan(head + "    [ServerRpc(RequireOwnership = false)]\n    void X() { if (!NetRpcGuard.Enter(this, null, R)) return; }\n}").Count);
            Assert.AreEqual(1, Scan(head + "    [ServerRpc(RequireOwnership = false)]\n    void X(int slot) { if (!NetRpcGuard.Enter(conn, R)) return; }\n}").Count);
            Assert.AreEqual(0, Scan(head + "    [ServerRpc(RequireOwnership = false)]\n    void X(int slot, NetworkConnection conn = null) { if (!NetRpcGuard.Enter(conn, R)) return; }\n}").Count);
            Assert.AreEqual(0, Scan(head + "    [ServerRpc]\n    void X() { if (!NetRpcGuard.Enter(this, null, R)) return; }\n}").Count, "an owner-only call may use the owner overload");
        }

        [Test]
        public void PredictionInputsAndBroadcastsMustBeAConsciousDecision()
        {
            Assert.AreEqual(1, Scan("class A {\n    [Replicate]\n    void P(MoveData md) { }\n}").Count);
            Assert.AreEqual(0, Scan("class A {\n    // rpc-guard-ok: the prediction queue bounds it\n    [Replicate]\n    void P(MoveData md) { }\n}").Count);
            Assert.AreEqual(1, Scan("class A {\n    void S() { manager.ServerManager.RegisterBroadcast<Hello>(OnHello); }\n}").Count);
            Assert.AreEqual(0, Scan("class A {\n    void S()\n    {\n        // rpc-guard-ok: gated by hand\n        manager.ServerManager.RegisterBroadcast<Hello>(OnHello);\n    }\n}").Count);
        }

        [Test]
        public void TheSharedCorpusGivesTheSameAnswersAsThePythonLint()
        {
            // Tools~/rpc_lint_corpus.txt is read by rpc_lint.py --corpus as well: one list of cases, so the two scanners cannot drift apart.
            string path = CorpusPath();
            if (path == null)
                Assert.Inconclusive("Tools~/rpc_lint_corpus.txt was not found next to the package (run `python3 Tools~/rpc_lint.py --corpus` instead).");
            int cases = 0;
            string name = null, contains = null, source = "";
            int expect = 0;
            var bad = new List<string>();
            Action finish = () =>
            {
                if (name == null)
                    return;
                cases++;
                List<RpcScanFinding> found = Scan(source.TrimEnd('\n'));
                bool ok = found.Count == expect;
                if (ok && contains != null)
                {
                    ok = false;
                    foreach (RpcScanFinding f in found)
                        if (f.Message.Contains(contains))
                            ok = true;
                }
                if (!ok)
                    bad.Add(name + ": expected " + expect + (contains != null ? " containing \"" + contains + "\"" : "") + ", got " + found.Count + (found.Count > 0 ? " (" + found[0].Message + ")" : ""));
            };
            foreach (string line in File.ReadAllText(path).Split('\n'))
            {
                if (line.StartsWith("###", StringComparison.Ordinal))
                {
                    finish();
                    string[] parts = line.Substring(3).Split('|');
                    name = parts[0].Trim();
                    expect = 0;
                    contains = null;
                    source = "";
                    for (int i = 1; i < parts.Length; i++)
                    {
                        string p = parts[i].Trim();
                        if (p.StartsWith("expect=", StringComparison.Ordinal))
                            expect = int.Parse(p.Substring(7));
                        else if (p.StartsWith("contains=", StringComparison.Ordinal))
                            contains = p.Substring(9);
                    }
                }
                else if (name != null)
                    source += line.TrimEnd('\r') + "\n";
            }
            finish();
            Assert.Greater(cases, 20, "the corpus has its cases");
            Assert.AreEqual(0, bad.Count, string.Join("\n", bad));
        }

        // the corpus sits in Tools~ next to the package's tests: <package>/CustomEditor/Networking/Tests/<this file> -> <package>/Tools~/rpc_lint_corpus.txt
        private static string CorpusPath([CallerFilePath] string here = "")
        {
            try
            {
                string dir = string.IsNullOrEmpty(here) ? null : Path.GetDirectoryName(Path.GetFullPath(here));
                for (int up = 0; dir != null && up < 6; up++, dir = Path.GetDirectoryName(dir))
                {
                    string candidate = Path.Combine(dir, "Tools~", "rpc_lint_corpus.txt");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            catch (Exception e) when (e is ArgumentException || e is IOException || e is NotSupportedException)
            {
            }
            return null;
        }

        [Test]
        public void AFolderIsScannedWithAllItsFilesRpcIds()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rpcscan-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "A.Ids.cs"), "partial class A {\n    static readonly RpcId Shared = NetRpcGuard.Define(\"a.shared\");\n}");
                File.WriteAllText(Path.Combine(dir, "A.cs"), "partial class A {\n    [ServerRpc]\n    void X(NetworkConnection conn = null)\n    {\n        if (!NetRpcGuard.Enter(conn, Shared)) return;\n    }\n}");
                File.WriteAllText(Path.Combine(dir, "B.cs"), "class B {\n    [ServerRpc]\n    void Y(NetworkConnection conn = null)\n    {\n        if (!NetRpcGuard.Enter(conn, Shared)) return;\n    }\n}");
                Directory.CreateDirectory(Path.Combine(dir, "Sub~"));
                File.WriteAllText(Path.Combine(dir, "Sub~", "C.cs"), "class C {\n    [ServerRpc] void Z() { Work(); }\n}");
                List<RpcScanFinding> found = RpcSourceScanner.ScanFolder(dir);
                Assert.AreEqual(0, found.Count, string.Join("\n", found));
                File.WriteAllText(Path.Combine(dir, "D.cs"), "class D {\n    [ServerRpc] void Z() { Work(); }\n}");
                Assert.AreEqual(1, RpcSourceScanner.ScanFolder(dir).Count);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void GarbageNeverThrows()
        {
            var rng = new Random(7);
            string alphabet = "[]{}();\"'/*@ ServerRpcNetRpcGuard.Enter!if\n\\,<>=?:Replicate RegisterBroadcast return";
            for (int round = 0; round < 600; round++)
            {
                var chars = new char[rng.Next(1, 400)];
                for (int i = 0; i < chars.Length; i++)
                    chars[i] = alphabet[rng.Next(alphabet.Length)];
                Assert.DoesNotThrow(() => Scan("[ServerRpc]" + new string(chars)));
                Assert.DoesNotThrow(() => Scan("[Replicate] RegisterBroadcast " + new string(chars)));
            }
        }
    }
}
#endif
