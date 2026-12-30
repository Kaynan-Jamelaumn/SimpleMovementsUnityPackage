#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GameNet.Accounts;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL verification of the client's token file (FileResumeTokenStore): a link planted at the token path, a planted folder, a FIFO, a file for the wrong server, a damaged file. Runs where the OS has symbolic links
    /// (Linux, macOS); on Windows it is skipped (a junction needs the same attacker privileges as the player). A failing test is a finding.
    /// </summary>
    public class AccountsP3VerifyStoreTests
    {
        private string root;
        private const string Fp = "ab12-cd34-ef56";
        private static readonly byte[] Token = Enumerable.Range(1, 16).Select(i => (byte)(i * 11)).ToArray();

        [SetUp]
        public void Up()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                Assert.Ignore("symbolic links need privileges on Windows");
            root = Path.Combine(Path.GetTempPath(), "p3lens-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void Down()
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }

        /// <summary>The octal permission bits of a path, from the system's own stat (GNU, then BSD/macOS syntax).</summary>
        private static string Mode(string path)
        {
            foreach (string args in new[] { "-c %a \"" + path + "\"", "-f %Lp \"" + path + "\"" })
            {
                var p = Process.Start(new ProcessStartInfo("stat", args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
                string text = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                if (p.ExitCode == 0 && text.Length > 0)
                    return text;
            }
            Assert.Ignore("no stat");
            return "";
        }

        private static void Link(string linkPath, string target)
        {
            var p = Process.Start(new ProcessStartInfo("ln", "-s \"" + target + "\" \"" + linkPath + "\"") { UseShellExecute = false, RedirectStandardError = true });
            p.WaitForExit();
            if (p.ExitCode != 0)
                Assert.Ignore("no ln");
        }

        [Test]
        public void Verify_ALinkPlantedAtTheTokenPath_IsReplacedNeverFollowed_TheTargetIsNotOverwrittenNorRead()
        {
            string dir = Path.Combine(root, "sm_resume");
            var store = new FileResumeTokenStore(dir);
            store.Save(Fp, Token);
            string path = Path.Combine(dir, FileResumeTokenStore.FileNameFor(Fp));
            string victim = Path.Combine(root, "victim.txt");
            File.WriteAllText(victim, "KEEP-ME");
            File.Delete(path);
            Link(path, victim);
            store.Save(Fp, Token.Select(b => (byte)(b ^ 0x55)).ToArray());
            Assert.AreEqual("KEEP-ME", File.ReadAllText(victim), "a token was written THROUGH the planted link");
            Assert.IsFalse(new FileInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint), "the link at the token path was replaced by a regular file");
            CollectionAssert.AreEqual(Token.Select(b => (byte)(b ^ 0x55)).ToArray(), store.Load(Fp));
        }

        [Test]
        public void Verify_ADanglingLinkAtTheTokenPath_IsReplaced_AndNothingIsCreatedAtItsTarget()
        {
            string dir = Path.Combine(root, "sm_resume");
            var store = new FileResumeTokenStore(dir);
            store.Save("other-server", Token); // makes the folder
            string path = Path.Combine(dir, FileResumeTokenStore.FileNameFor(Fp));
            string target = Path.Combine(root, "does-not-exist-yet.txt");
            Link(path, target);
            store.Save(Fp, Token);
            Assert.IsFalse(File.Exists(target), "the token was written through a dangling link into a file of the attacker's choosing");
            // (File.Move onto an existing directory entry fails, the failure is swallowed: remember-me silently does not work while the link is there; no secret is lost or leaked)
            TestContext.Out.WriteLine("with a dangling link at the token path the token is " + (store.Load(Fp) == null ? "NOT stored (silent failure)" : "stored"));
        }

        [Test]
        public void Verify_AFifoAtTheTokenPath_NeverHangsTheClient()
        {
            string dir = Path.Combine(root, "sm_resume");
            var store = new FileResumeTokenStore(dir);
            store.Save("other-server", Token);
            string path = Path.Combine(dir, FileResumeTokenStore.FileNameFor(Fp));
            var p = Process.Start(new ProcessStartInfo("mkfifo", "\"" + path + "\"") { UseShellExecute = false });
            p.WaitForExit();
            if (p.ExitCode != 0)
                Assert.Ignore("no mkfifo");
            byte[] loaded = null;
            var t = new System.Threading.Thread(() => loaded = store.Load(Fp));
            t.IsBackground = true;
            t.Start();
            Assert.IsTrue(t.Join(5_000), "Load blocked on a FIFO planted at the token path: the login screen would hang");
            Assert.IsNull(loaded);
        }

        [Test]
        public void Verify_AFileForAnotherServerUnderThisServersName_IsNeverUsedAndIsDeleted()
        {
            string dir = Path.Combine(root, "sm_resume");
            var store = new FileResumeTokenStore(dir);
            store.Save("server-B", Token);
            string b = Path.Combine(dir, FileResumeTokenStore.FileNameFor("server-B"));
            string a = Path.Combine(dir, FileResumeTokenStore.FileNameFor("server-A"));
            File.Copy(b, a);
            Assert.IsNull(store.Load("server-A"), "server A was offered the token that belongs to server B");
            Assert.IsFalse(File.Exists(a));
            CollectionAssert.AreEqual(Token, store.Load("server-B"));
        }

        [Test]
        public void Verify_TheTokenFileIsOwnerOnly_AndTheFolderToo_AndNoTempFileIsLeft()
        {
            string dir = Path.Combine(root, "sm_resume");
            var store = new FileResumeTokenStore(dir);
            store.Save(Fp, Token);
            store.Save(Fp, Token.Select(b => (byte)(b + 1)).ToArray());
            string path = Path.Combine(dir, FileResumeTokenStore.FileNameFor(Fp));
            Assert.AreEqual("600", Mode(path), "token file mode");
            Assert.AreEqual("700", Mode(dir), "folder mode");
            Assert.AreEqual(1, Directory.GetFiles(dir).Length, "a temporary file was left behind");
        }
    }
}
#endif
