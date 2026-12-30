#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The client core of the resume-token work (<see cref="AccountClient"/>, <see cref="IResumeTokenStore"/>): what it stores, when it resumes, what it never keeps, and what it does with a refusal.</summary>
    public class AccountsP3ClientTests
    {
        private const string Pw = "a-long-enough-pass-1";

        private static AccountPolicy Policy(Action<AccountPolicy> tweak = null)
        {
            var p = new AccountPolicy
            {
                PasswordIterations = PasswordHasher.MinIterations,
                RegistrationsPerAddressPerHour = 0,
                RegistrationsPerMinute = 0,
                HashAttemptsBurst = 0,
                ResumeAttemptsBurst = 0,
                TokenRandom = new DeterministicRandom("client-tests"),
            };
            tweak?.Invoke(p);
            return p;
        }

        /// <summary>A store that records what happens to it and can be told to throw.</summary>
        private sealed class SpyStore : IResumeTokenStore
        {
            public readonly Dictionary<string, byte[]> Tokens = new Dictionary<string, byte[]>();
            public readonly List<string> Log = new List<string>();
            public bool Throw;

            public byte[] Load(string fp)
            {
                Log.Add("load");
                if (Throw) throw new InvalidOperationException("disk on fire");
                return Tokens.TryGetValue(fp, out byte[] t) ? (byte[])t.Clone() : null;
            }

            public void Save(string fp, byte[] token)
            {
                Log.Add("save");
                if (Throw) throw new InvalidOperationException("disk on fire");
                Tokens[fp] = (byte[])token.Clone();
            }

            public void Clear(string fp)
            {
                Log.Add("clear");
                if (Throw) throw new InvalidOperationException("disk on fire");
                Tokens.Remove(fp);
            }
        }

        [Test]
        public void TheTokenIsSavedBeforeTheChangedEventTellsAnyoneTheLoginWorked()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new SpyStore();
                AccountClient c = rig.Connect(1, "10.0.0.5");
                c.TokenStore = store;
                bool savedWhenLoggedIn = false;
                c.Changed += () =>
                {
                    if (c.Phase == ClientPhase.LoggedIn && store.Tokens.Count == 1)
                        savedWhenLoggedIn = true;
                };
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                Assert.IsTrue(savedWhenLoggedIn, "a lost token is a player who types the password again; a late save could lose the rotation");
                Assert.AreEqual(16, store.Tokens.Values.Single().Length);
                Assert.AreEqual(c.ServerFingerprint, store.Tokens.Keys.Single(), "keyed by the verified server key's fingerprint");
            }
        }

        [Test]
        public void AStoreThatThrowsNeverBreaksALoginOrAResume()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new SpyStore { Throw = true };
                AccountClient c = rig.Connect(1, "10.0.0.5");
                c.TokenStore = store;
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.IsFalse(c.TryAutoResume(), "nothing to resume with a store that cannot load (and not at all once logged in)");
                c.Logout(true); // clearing throws too
                Assert.AreEqual(ClientPhase.Closed, c.Phase);
                AccountClient d = rig.Connect(2, "10.0.0.5");
                d.TokenStore = store;
                Assert.IsFalse(d.TryAutoResume(), "a failing load is a player who types the password");
                Assert.AreEqual(ClientPhase.Secure, d.Phase);
                Assert.IsFalse(d.NeedsPassword, "no resume was even sent");
            }
        }

        [Test]
        public void AWaitIsNotAVerdict_TheTokenIsKept_AndNeedPasswordClearsIt()
        {
            using (var rig = new GatewayRig(policy: Policy(p => { p.ResumeAttemptsBurst = 1; p.ResumeAttemptsPerSecond = 0.1; })))
            {
                var store = new SpyStore();
                AccountClient maker = rig.Connect(1, "10.0.0.5");
                maker.TokenStore = store;
                Assert.IsTrue(maker.Register("alice", Pw, "", true));
                byte[] token = store.Tokens.Values.Single();
                maker.Logout(false);
                rig.Gateway.CloseClient(1);
                // somebody else on this address used the one resume of the burst
                AccountClient other = rig.Connect(2, "10.0.0.6");
                var junk = new MemoryResumeTokenStore();
                junk.Save(other.ServerFingerprint, new byte[16]);
                other.TokenStore = junk;
                other.TryAutoResume();
                Assert.IsTrue(other.NeedsPassword);
                // now the owner from the same /24... the per-ADDRESS budget is keyed by the exact address: use the same one
                AccountClient c = rig.Connect(3, "10.0.0.6");
                c.TokenStore = store;
                Assert.IsTrue(c.TryAutoResume());
                Assert.AreEqual(LoginOutcome.Wait, c.Outcome, "the address's budget is spent: wait");
                Assert.IsFalse(c.NeedsPassword, "not a verdict on the token");
                Assert.IsNotEmpty(c.Message, "a wait is shown (it is not an error dialog loop: it is one message)");
                Assert.AreEqual(1, store.Tokens.Count, "the token is kept");
                CollectionAssert.AreEqual(token, store.Tokens.Values.Single());
                Assert.IsFalse(c.TryAutoResume(), "and the client does not retry by itself on this connection");
                // later, on a new connection, it works
                rig.Clock.Advance(30_000);
                AccountClient later = rig.Connect(4, "10.0.0.6");
                later.TokenStore = store;
                Assert.IsTrue(later.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, later.Phase, later.Message);
            }
        }

        [Test]
        public void TheClientKeepsNoCopyOfThePassword_TheCharArrayIsZeroedAndNoFieldHoldsIt()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                char[] secret = "very-secret-password-77".ToCharArray();
                Assert.IsTrue(c.Register("alice", secret, "", false));
                Assert.IsTrue(secret.All(ch => ch == '\0'), "zeroed when the call returned");
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                char[] other = "very-secret-password-77".ToCharArray();
                c.Logout(false);
                AccountClient d = rig.Connect(2, "10.0.0.5");
                rig.Clock.Advance(2_000);
                Assert.IsTrue(d.Login("alice", other, false));
                Assert.IsTrue(other.All(ch => ch == '\0'));
                // no instance field of the client (strings, arrays, lists) holds the text, in any encoding
                string needle = "very-secret-password-77";
                foreach (FieldInfo f in typeof(AccountClient).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    object v = f.GetValue(d);
                    if (v is string s)
                        StringAssert.DoesNotContain(needle, s, f.Name);
                    else if (v is byte[] bytes)
                        Assert.IsFalse(Encoding.UTF8.GetString(bytes).Contains(needle), f.Name);
                    else if (v is char[] chars)
                        Assert.IsFalse(new string(chars).Contains(needle), f.Name);
                }
                StringAssert.DoesNotContain(needle, d.Message);
                StringAssert.DoesNotContain(needle, d.FailureReason);
                // a password that is too long is refused before anything is sent, and still zeroed
                char[] huge = new string('x', AccountLimits.PasswordText + 5).ToCharArray();
                AccountClient e = rig.Connect(3, "10.0.0.5");
                Assert.Throws<ProtocolException>(() => e.Login("alice", huge, false));
                Assert.IsTrue(huge.All(ch => ch == '\0'));
            }
        }

        [Test]
        public void ResumeTakesTheTokenAndZeroesIt_AndRefusesWrongSizesWithoutSendingAnything()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                int framesBefore = rig.ToServer.Count;
                Assert.IsFalse(c.Resume(new byte[5]));
                Assert.IsFalse(c.Resume(null));
                Assert.AreEqual(framesBefore, rig.ToServer.Count, "nothing was sent");
                Assert.IsFalse(c.ResumeAttempted);
                byte[] token = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
                Assert.IsTrue(c.Resume(token));
                Assert.IsTrue(token.All(b => b == 0), "the caller's array is zeroed");
                Assert.IsTrue(c.NeedsPassword);
            }
        }

        [Test]
        public void LogoutForgetsTheDeviceByDefault_AndKeepsItWhenAskedTo()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new SpyStore();
                AccountClient a = rig.Connect(1, "10.0.0.5");
                a.TokenStore = store;
                Assert.IsTrue(a.Register("alice", Pw, "", true));
                byte[] token = store.Tokens.Values.Single();
                a.Logout(false);
                Assert.AreEqual(1, store.Tokens.Count, "kept");
                rig.Gateway.CloseClient(1);
                rig.Clock.Advance(2_000);
                AccountClient b = rig.Connect(2, "10.0.0.5");
                b.TokenStore = store;
                Assert.IsTrue(b.TryAutoResume());
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase);
                b.Logout(); // the default: forget this device
                Assert.AreEqual(0, store.Tokens.Count);
                rig.Gateway.CloseClient(2);
                AccountClient c = rig.Connect(3, "10.0.0.5");
                var again = new MemoryResumeTokenStore();
                again.Save(c.ServerFingerprint, token);
                c.TokenStore = again;
                Assert.IsTrue(c.TryAutoResume());
                Assert.IsTrue(c.NeedsPassword, "the server revoked it with the logout");
            }
        }

        [Test]
        public void ChangingThePasswordForgetsTheStoredTokenAtOnce_AndLogOutEverywhereDoesToo()
        {
            using (var rig = new GatewayRig(policy: Policy()))
            {
                var store = new SpyStore();
                AccountClient a = rig.Connect(1, "10.0.0.5");
                a.TokenStore = store;
                Assert.IsTrue(a.Register("alice", Pw, "", true));
                Assert.AreEqual(1, store.Tokens.Count);
                rig.Clock.Advance(3_000);
                Assert.IsTrue(a.ChangePassword(Pw, "another-long-pass-2"));
                Assert.AreEqual(0, store.Tokens.Count, "every token of the account died with the old password");
                rig.Clock.Advance(3_000);
                AccountClient b = rig.Connect(2, "10.0.0.5");
                b.TokenStore = store;
                Assert.IsTrue(b.Login("alice", "another-long-pass-2", true));
                Assert.AreEqual(1, store.Tokens.Count);
                rig.Clock.Advance(3_000);
                SimpleResultMessage heard = null;
                b.LoggedOutEverywhere += m => heard = m;
                Assert.IsTrue(b.LogOutEverywhere("another-long-pass-2".ToCharArray()));
                Assert.IsTrue(heard.Ok);
                Assert.AreEqual(0, store.Tokens.Count);
            }
        }

        [Test]
        public void TheOperationsThatNeedTokenSupportAreRefusedLocallyOnAServerWithoutIt()
        {
            using (var rig = new GatewayRig(policy: Policy(p => p.ResumeTokens = false)))
            {
                AccountClient c = rig.Connect(1, "10.0.0.5");
                Assert.IsFalse(c.Resume(new byte[16]));
                Assert.IsFalse(c.TryAutoResume());
                Assert.IsTrue(c.Register("alice", Pw, "", true));
                Assert.IsFalse(c.LogOutEverywhere(Pw), "the server does not know the operation: it is not sent");
                int frames = rig.ToServer.Count;
                c.Logout(true);
                Assert.AreEqual(ClientPhase.Closed, c.Phase);
                Assert.Greater(rig.ToServer.Count, frames, "the old logout frame");
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_violations_total{reason=\"malformed\"}"));
            }
        }

        [Test]
        public void TheMemoryStoreCopiesBothWays_IsBounded_AndForgets()
        {
            var store = new MemoryResumeTokenStore();
            byte[] t = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
            store.Save("a", t);
            t[0] = 99;
            Assert.AreEqual(1, store.Load("a")[0], "it kept its own copy");
            byte[] got = store.Load("a");
            got[0] = 77;
            Assert.AreEqual(1, store.Load("a")[0]);
            store.Save("a", new byte[3]);
            Assert.AreEqual(16, store.Load("a").Length, "a token of the wrong size is not stored");
            for (int i = 0; i < 100; i++)
                store.Save("server-" + i, new byte[16]);
            Assert.LessOrEqual(store.Count, MemoryResumeTokenStore.MaxServers);
            store.Clear("a");
            Assert.IsNull(store.Load("a"));
            Assert.IsNull(store.Load(null));
        }
    }
}
#endif
