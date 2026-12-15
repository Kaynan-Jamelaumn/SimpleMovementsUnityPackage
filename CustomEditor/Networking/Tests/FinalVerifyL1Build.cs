#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, LENS 1: what the EDITOR tools and the BUILD guard do with secrets. The editor code itself cannot be run here (it needs UnityEditor), so each test either copies the production expression VERBATIM and
    /// checks that the production file still contains it (the test is Inconclusive if the code moved), or runs the pure production class the tool calls with exactly the arguments the tool passes.
    /// </summary>
    public class FinalVerifyL1Build
    {
        private static string RepoRoot()
        {
            string env = Environment.GetEnvironmentVariable("SM_REPO_ROOT");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "Networking", "Core")))
                return env;
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory, "/home/user/SimpleMovementsUnityPackage" })
            {
                string d = start;
                for (int i = 0; i < 12 && !string.IsNullOrEmpty(d); i++)
                {
                    if (Directory.Exists(Path.Combine(d, "Networking", "Core", "Security")))
                        return d;
                    d = Path.GetDirectoryName(d);
                }
            }
            Assert.Inconclusive("repository root not found (set SM_REPO_ROOT)");
            return null;
        }

        // ------------------------------------------------------------------ L1-F8: the build guard that must stop a database password from being built into the game
        // (The first version of this test copied the OLD SecurityMenu.HasPassword character for character and checked that the production file still held it: a fix could never pass it. The guard now delegates to the pure
        // ConnectionStrings.HasPassword, which the Editor code cannot be run without Unity to call, so the test checks the delegation in the source and runs the real parser.)

        private static string NpgsqlPassword(string connectionString)
        {
            Type t = Type.GetType("Npgsql.NpgsqlConnectionStringBuilder, Npgsql");
            if (t == null)
                return null;
            object b = Activator.CreateInstance(t, connectionString);
            return (string)t.GetProperty("Password").GetValue(b);
        }

        [Test]
        public void Verify_L1F8_TheBuildGuardRecognisesEverySpellingOfAPasswordThatTheDatabaseDriverAccepts()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "CustomEditor", "Networking", "SecurityMenu.cs"));
            Assert.IsTrue(source.Contains("internal static bool HasPassword(string connectionString) => ConnectionStrings.HasPassword(connectionString);"),
                "SecurityMenu.HasPassword (the build guard and Check Setup) must be the one parser, ConnectionStrings.HasPassword, and not a substring search of its own");
            var slipped = new List<string>();
            foreach (string spelling in new[]
            {
                "Host=db;Username=sm;Password=hunter2",          // the one the guard knows
                "Host=db;Username=sm;Pwd=hunter2",               // ... and this one
                "Host=db;Username=sm;Password = hunter2",        // spaces around '=' (Npgsql trims them)
                "Host=db;Username=sm;PASSWORD =hunter2",
                "Host=db;Username=sm;PSW=hunter2",               // Npgsql's other synonym
                "Host=db;Username=sm;Psw = hunter2",
                "Host=db;Username=sm;Pwd = hunter2",
                "Host=db;Username=sm;Password\t=hunter2",
            })
            {
                string known = NpgsqlPassword(spelling);
                if (known == null)
                    Assert.Inconclusive("Npgsql is not referenced by this test assembly");
                Assert.AreEqual("hunter2", known, "the driver itself reads '" + spelling + "' as a password: " + known);
                if (!ConnectionStrings.HasPassword(spelling))
                    slipped.Add(spelling);
            }
            TestContext.Out.WriteLine("spellings of a password the build guard does not see: " + string.Join(" | ", slipped));
            CollectionAssert.IsEmpty(slipped, "the build (SecurityBuildGuard) and Check Setup let a database password into a release client build when it is spelled one of these ways; ConsoleLine knows 'pwd' and 'psw', the build guard does not");
        }

        // ------------------------------------------------------------------ L1-F7: the operator's Create Account window hashes without the pepper
        [Test]
        public void Verify_L1F7_AnAccountMadeByTheOperatorsEditorTool_IsHashedWithThePepperAndTheIterationFloorLikeEveryOther()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "CustomEditor", "Networking", "PersistenceMenu.cs"));
            // (The first version of this test checked that the tool still built its own bare policy and then ran that bare policy: a fix could never pass it. The tool now takes its policy from the one place the server takes it from.)
            Assert.IsFalse(source.Contains("new AccountPolicy { PasswordIterations = s.passwordIterations }"), "the tool builds its own bare policy again");
            Assert.IsTrue(source.Contains("AccountPolicyDefaults.TryForOperatorTool(s.passwordIterations, Environment.GetEnvironmentVariable"), "the tool must get its policy (pepper, iteration floor) from AccountPolicyDefaults, like the server");
            // the tool, with the settings asset an older project may still hold (the field is [Min(1000)]) and the pepper set in the environment, exactly as in production
            string pepperFile = Path.Combine(Path.GetTempPath(), "smL1-tool-pepper-" + Guid.NewGuid().ToString("N") + ".key");
            try
            {
                FilePermissions.WriteSecretFile(pepperFile, Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i + 41)).ToArray()) + "\n");
                Assert.IsTrue(AccountPolicyDefaults.TryForOperatorTool(1000, n => n == "SM_PASSWORD_PEPPER_FILE" ? pepperFile : null, out AccountPolicy policy, out string problem), problem);
                using (var db = LocalFileDatabase.OpenInMemory())
                {
                    var svc = new AccountService(db, SystemClock.Instance, policy);
                    AccountResult r = svc.CreateByOperator("gamemaster", "an-admin-passphrase-for-gm-93");
                    Assert.IsTrue(r.Ok, r.Message);
                    string stored = db.FindAccountByName("gamemaster").PasswordHash;
                    TestContext.Out.WriteLine("stored by the tool: " + stored.Substring(0, stored.IndexOf('$', stored.IndexOf('$') + 1) + 1) + "...");
                    StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", stored, "operator-made accounts (the admin and test accounts) are the peppered hash");
                    Assert.GreaterOrEqual(int.Parse(stored.Split('$')[1]), PasswordHasher.DefaultIterations, "the tool has the iteration floor of the server");
                }
            }
            finally
            {
                try { File.Delete(pepperFile); } catch (Exception) { }
            }
        }
    }
}
#endif
