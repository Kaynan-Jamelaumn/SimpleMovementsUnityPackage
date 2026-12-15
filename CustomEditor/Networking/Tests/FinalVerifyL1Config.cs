#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>FINAL VERIFY, LENS 1: where the server's secrets (pepper, database password) are allowed to come from.</summary>
    public class FinalVerifyL1Config
    {
        [Test]
        public void Verify_L1F10_ThePasswordPepperCanBeReadFromAProtectedFile_NotOnlyFromTheEnvironment()
        {
            // The hub's own configuration loader refuses every secret in the environment ("readable by every process of the same user", HubConfigLoader) and has no key for a pepper;
            // the account service's only loader is StaticPepper.TryFromEnvironment(SM_PASSWORD_PEPPER). A hub that serves accounts can therefore not be given its pepper under the hub's own secret rules.
            MethodInfo[] loaders = typeof(StaticPepper).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name.StartsWith("TryFrom", StringComparison.Ordinal)).ToArray();
            TestContext.Out.WriteLine("StaticPepper loaders: " + string.Join(", ", loaders.Select(m => m.Name)));
            Assert.IsTrue(loaders.Any(m => m.Name.IndexOf("File", StringComparison.Ordinal) >= 0),
                "the pepper (the key that makes a stolen database useless) can only come from an environment variable (visible in /proc/<pid>/environ, docker inspect, crash reports, inherited by every child process); there is no owner-only-file loader like the identity key, cluster secrets and node credentials have");
        }

        [Test]
        public void Verify_L1F14_TheConsoleGateScrubsEverySpellingOfASecretThatThisCodebaseOrItsDriversWrite()
        {
            var slipped = new System.Collections.Generic.List<string>();
            foreach (string text in new[]
            {
                "failed with password=hunter2zz",
                "Host=db;Pwd = hunter2zz;Database=x",
                "Host=db;PSW=hunter2zz",
                "{\"password\":\"hunter2zz\"}",
                "Authorization: Bearer hunter2zz",
                "private_key=hunter2zz",
                "api_key=hunter2zz",
                "smprv1:aGVsbG8taHVudGVyMnp6LWhlbGxvLWh1bnRlcjJ6eg==",
                "node credentials smnode1:node-1:city:1:k1:00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff",
            })
            {
                string line = GameNet.Diagnostics.ConsoleLine.Format(GameNet.Diagnostics.LogLevel.Error, "x", text, new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>());
                if (line.Contains("hunter2zz") || line.Contains("aGVsbG8taHVudGVy") || line.Contains("00112233445566778899aabbccddeeff"))
                    slipped.Add(text);
            }
            TestContext.Out.WriteLine("not scrubbed: " + string.Join(" | ", slipped));
            CollectionAssert.IsEmpty(slipped, "ConsoleLine is 'the final gate' for the console and the log file, but does not normalise names in free text the way it does for field keys (IsSecretKey knows api_key and private_key, Scrub does not) and does not know the typed secret formats this package defines itself (smprv1:..., smnode1:...): such a value reaches the file");
        }

        [Test]
        public void Verify_L1F15_TheRedirectSecretTheHubMakes_FitsTheAccountProtocolsRedirectAndRedeemFrames()
        {
            // Tools~/Hub/Src/Core/DatabaseService.Ops.cs:13  private const int SecretBytes = 32;  (the hub's BeginTransfer makes 32 random bytes and stores their hash; the hub's tests assert 32)
            // Networking/Core/Accounts/AccountProtocol.cs:67  public const int SecretBytes = 16;  (the Redirect frame the client is sent, and the Redeem frame it answers with, are exactly 16)
            string root = null;
            foreach (string start in new[] { Environment.GetEnvironmentVariable("SM_REPO_ROOT"), "/home/user/SimpleMovementsUnityPackage" })
                if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(System.IO.Path.Combine(start, "Tools~", "Hub")))
                    root = start;
            if (root == null)
                Assert.Inconclusive("hub sources not found (set SM_REPO_ROOT)");
            string ops = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Tools~", "Hub", "Src", "Core", "DatabaseService.Ops.cs"));
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(ops, @"private const int SecretBytes = (\d+);");
            Assert.IsTrue(m.Success, "the hub constant moved");
            int hubBytes = int.Parse(m.Groups[1].Value);
            TestContext.Out.WriteLine("hub secret bytes " + hubBytes + ", account protocol secret bytes " + GameNet.Accounts.AccountLimits.SecretBytes);
            byte[] secret = new byte[hubBytes];
            Assert.DoesNotThrow(() => GameNet.Accounts.AccountCodec.Redirect(new GameNet.Accounts.RedirectMessage { Host = "node.example", Port = 7770, TransferId = new string('a', 32), Secret = secret }),
                "the hub's secret cannot be put in the Redirect frame: the account front (not built yet) must either fail every redirect or shorten the secret, after which the hash the hub stored (over all " + hubBytes + " bytes) can never match what the client presents");
            Assert.DoesNotThrow(() => GameNet.Accounts.AccountCodec.Redeem(new string('a', 32), secret), "nor can the client present it in a Redeem frame");
        }

        [Test]
        public void Verify_L1F19_ADatabaseLinkToAnotherMachine_IsNotLeftOnTheDriversDefaultOfTryTlsAndFallBackToPlainText()
        {
            // Npgsql's default SSL Mode is Prefer: it asks for TLS, does not check the certificate and carries on in plain text when the server (or a man in the middle) says no.
            // Every password hash, device-token hash and transfer hash of the game crosses that link, and a writer on it can set any password hash.
            Type builder = Type.GetType("Npgsql.NpgsqlConnectionStringBuilder, Npgsql");
            if (builder == null)
                Assert.Inconclusive("Npgsql is not referenced by this test assembly");
            object b = Activator.CreateInstance(builder, "Host=db.example;Port=5432;Database=simplemovements;Username=sm");
            string mode = Convert.ToString(builder.GetProperty("SslMode").GetValue(b));
            TestContext.Out.WriteLine("the driver's default SslMode for the documented connection string: " + mode);
            string root = null;
            foreach (string start in new[] { Environment.GetEnvironmentVariable("SM_REPO_ROOT"), "/home/user/SimpleMovementsUnityPackage" })
                if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(System.IO.Path.Combine(start, "Networking", "Core")))
                    root = start;
            if (root == null)
                Assert.Inconclusive("sources not found (set SM_REPO_ROOT)");
            var mentions = new System.Collections.Generic.List<string>();
            foreach (string f in System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "Networking"), "*.cs", System.IO.SearchOption.AllDirectories).Concat(System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "CustomEditor", "Networking"), "*.cs")))
                if (f.Replace('\\', '/').Contains("/Tests/") == false && System.IO.File.ReadAllText(f).IndexOf("SslMode", StringComparison.OrdinalIgnoreCase) >= 0 || (f.Replace('\\', '/').Contains("/Tests/") == false && System.IO.File.ReadAllText(f).IndexOf("SSL Mode", StringComparison.OrdinalIgnoreCase) >= 0))
                    mentions.Add(System.IO.Path.GetFileName(f));
            // (The driver's own default cannot be changed by this package: the first version of this test asserted that the BUILDER's default is not Prefer. What the package can do, and what is asserted now, is refuse a link to another machine
            // that does not say verified TLS, whatever the driver would have done.)
            Assert.AreEqual("Prefer", mode.Trim(), "the driver default is Prefer (no certificate check, silent plain-text fallback): the premise of the finding");
            Assert.IsNotNull(GameNet.Persistence.ConnectionStrings.TlsProblem("Host=db.example;Port=5432;Database=simplemovements;Username=sm"), "the package refuses that link");
            Assert.IsNull(GameNet.Persistence.ConnectionStrings.TlsProblem("Host=db.example;Port=5432;Database=simplemovements;Username=sm;SSL Mode=VerifyFull"));
            CollectionAssert.IsNotEmpty(mentions, "nothing in the package (the database open path, Check Setup, the self-checks, the documentation's example connection string) mentions TLS to the database: a remote PostgreSQL is reached with the driver default");
        }

        [Test]
        public void Verify_L1F11_ADatabasePasswordOnTheCommandLine_IsRefusedLikeEveryOtherSecretOnTheCommandLine()
        {
            // ClusterLaunchOptions turns "-dbpassword", "-nodesecret"... into a Problem ("secrets are never taken from arguments (name a file)"); the single-process launch options accept the whole connection string, password included.
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(new[] { "-db", "postgres", "-dbconn", "Host=db;Port=5432;Database=sm;Username=sm;Password=hunter2" });
            Assert.AreEqual("Host=db;Port=5432;Database=sm;Username=sm;Password=hunter2", o.Connection, "the password is taken from argv (visible to every user of the machine in /proc/<pid>/cmdline and in shell history)");
            CollectionAssert.IsNotEmpty(o.Problems, "a database password given as a command-line argument must be a startup problem that says to use SM_DB_CONNECTION or a file");
        }
    }
}
#endif
