#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>FINAL VERIFY, LENS 1: what the SERVER writes to disk that holds password hashes, and with what permissions (Linux / macOS; skipped where the runtime cannot read modes).</summary>
    public class FinalVerifyL1Files
    {
        [DllImport("libc", EntryPoint = "umask")]
        private static extern uint Umask(uint mask);

        private static int ModeOf(string path)
        {
            MethodInfo m = typeof(File).GetMethod("GetUnixFileMode", new[] { typeof(string) });
            if (m == null)
                Assert.Inconclusive("File.GetUnixFileMode is not available on this runtime");
            return Convert.ToInt32(m.Invoke(null, new object[] { path }));
        }

        private static string NewTempFolder()
        {
            string dir = Path.Combine(Path.GetTempPath(), "smL1-" + Guid.NewGuid().ToString("N"));
            return dir;
        }

        [Test]
        public void Verify_L1F9_TheLocalFileDatabase_WhichHoldsEveryPasswordHash_IsNotReadableByOtherUsersOfTheMachine()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && !RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                Assert.Inconclusive("Unix permissions only");
            uint old = Umask(0x12); // 022: the umask of a typical service account / shell (the default that decides the mode of a new file)
            string dir = NewTempFolder();
            try
            {
                var pepper = new StaticPepper(new[] { Enumerable.Range(0, 32).Select(i => (byte)(i + 9)).ToArray() });
                using (LocalFileDatabase db = LocalFileDatabase.Open(dir))
                {
                    var svc = new AccountService(db, SystemClock.Instance, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, Pepper = pepper, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 });
                    Assert.IsTrue(svc.Register("alice", "violet-keyboard-orange-27", "10.0.0.1", null, null, false).Ok);
                }
                var loose = new List<string>();
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Concat(new[] { dir }))
                {
                    int mode = ModeOf(f);
                    if ((mode & 0x3F) != 0)
                        loose.Add(Path.GetFileName(f) + " " + Convert.ToString(mode, 8));
                }
                TestContext.Out.WriteLine("files readable by group/others (umask 022): " + string.Join(", ", loose));
                CollectionAssert.IsEmpty(loose, "the database folder and its WAL/snapshot (account names, password hashes, device-token hashes, bans, every character) are created with the default mode: any other user of the machine, " +
                    "any backup agent or container sidecar can read them. LocalFileDatabase never calls FilePermissions (only the identity key, the cluster secrets and the resume-token file do).");
            }
            finally
            {
                Umask(old);
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
    }
}
#endif
