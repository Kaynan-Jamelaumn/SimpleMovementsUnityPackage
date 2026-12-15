using System;
using System.Collections.Generic;
using GameNet.Persistence;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The setup self-check: the first-run problems that otherwise show up as a login screen stuck on "Connecting" or a server that starts and refuses everybody, each answered with OK / WARN / FAIL and a one-line remedy.
    /// Runs when a server starts (a FAIL in a batch-mode server exits with <see cref="SecurityProfile.ExitConfiguration"/>) and from Tools &gt; SimpleMovements &gt; Network &gt; Security &gt; Run Self Checks.
    /// The checks that need only this runtime (cryptography) run on a client before it shows the login screen.
    /// </summary>
    public static class NetSelfChecks
    {
        public static SelfCheckRegistry Build(bool server)
        {
            var reg = new SelfCheckRegistry();
            reg.Add("Cryptography", Crypto);
            reg.Add("Security Settings", SettingsCheck);
            if (server)
            {
                reg.Add("Database", DatabaseCheck);
                reg.Add("Login relay", RelayCheck);
                reg.Add("Server identity", IdentityCheck);
#if FISHNET
                reg.Add("Network packet limit", PacketLimitCheck);
                reg.Add("Client addresses", AddressCheck);
#endif
            }
            return reg;
        }

        /// <summary>Runs the server checks, logs them, and (batch mode) exits when one FAILED. Returns the worst level.</summary>
        public static CheckLevel RunForServer()
        {
            List<CheckResult> results = Build(true).RunAll();
            CheckLevel worst = SelfCheckRegistry.Worst(results);
            string text = SelfCheckRegistry.Format(results);
            if (worst == CheckLevel.Fail)
            {
                Debug.LogError("[Security] Setup self-check FAILED:\n" + text);
                SecurityProfile.ExitIfBatch("the setup self-check failed");
            }
            else if (worst == CheckLevel.Warn)
                Debug.LogWarning("[Security] Setup self-check (warnings):\n" + text);
            else
                Debug.Log("[Security] Setup self-check passed:\n" + text);
            return worst;
        }

        private static CheckResult Crypto()
        {
            SelfTestResult r = SelfTest.Run(false);
            return r.Ok ? CheckResult.Ok("Cryptography", r.Passed.Count + " known-answer checks pass on this runtime")
                : CheckResult.Fail("Cryptography", string.Join("; ", r.Failures), "This build cannot log in securely: rebuild with another scripting backend or stripping level (see link.xml).");
        }

        private static CheckResult SettingsCheck()
        {
            SecuritySettings asset = SecuritySettings.Instance;
            if (asset == null)
                return CheckResult.Warn("Security Settings", "no Security Settings asset: strict defaults apply (a build trusts no server it has not pinned)", "Tools > SimpleMovements > Network > Security > Create Security Settings, then Generate Server Identity.");
            List<string> problems = asset.Problems();
            foreach (string p in problems)
                if (p.Contains("PRIVATE"))
                    return CheckResult.Fail("Security Settings", p, "Remove the private key from the asset and make a new server identity.");
            if (problems.Count > 0)
                return CheckResult.Warn("Security Settings", problems[0], "Fix before publishing (see Check Setup).");
            return CheckResult.Ok("Security Settings", asset.pinnedServerKeys.Count + " server key(s) pinned");
        }

        private static CheckResult DatabaseCheck()
        {
            if (!PersistenceSettings.IsConfigured)
                return CheckResult.Ok("Database", "accounts are off (no Persistence Settings, or -nodb)");
            return PersistenceService.IsActive ? CheckResult.Ok("Database", PersistenceService.BackendName + " is open")
                : CheckResult.Fail("Database", string.IsNullOrEmpty(PersistenceService.Problem) ? "the database is not open" : PersistenceService.Problem, "Fix the database settings; nobody can log in until it opens.");
        }

        private static CheckResult RelayCheck()
        {
            if (!PersistenceSettings.IsConfigured)
                return CheckResult.Ok("Login relay", "not needed without accounts");
            Func<bool> present = PersistenceHooks.LoginRelayPresent;
            if (present == null || !present())
                return CheckResult.Fail("Login relay", "the Bootstrap scene has no Net Login relay (on the \"Network Login\" object), so nobody could log in", "Tools > SimpleMovements > Network > Add Missing Relays To Network World (with the Bootstrap scene open), then save it.");
            // the relay is the one object a stranger observes: it must not share its NetworkObject with a game relay
            Func<string> placement = PersistenceHooks.LoginRelayPlacementProblem;
            string problem = placement != null ? placement() : null;
            return problem == null ? CheckResult.Ok("Login relay", "present, on an object of its own")
                : CheckResult.Fail("Login relay", problem, "Tools > SimpleMovements > Network > Add Missing Relays To Network World (with the Bootstrap scene open) gives it an object of its own; save the scene.");
        }

        private static CheckResult IdentityCheck()
        {
            if (!PersistenceSettings.IsConfigured)
                return CheckResult.Ok("Server identity", "not needed without accounts");
            ServerIdentity id = PersistenceService.Identity;
            return id != null ? CheckResult.Ok("Server identity", "fingerprint " + id.Fingerprint)
                : CheckResult.Fail("Server identity", "this server has no identity key, so clients cannot verify it", "Tools > SimpleMovements > Network > Security > Generate Server Identity, then SM_SERVER_KEY_FILE.");
        }

#if FISHNET
        private static CheckResult PacketLimitCheck()
        {
            // honest traffic from a client: two secure channel frames (a frame is at most half of the library's cap, so the rest of a tick's messages fit beside it); the most the game allows is the Security Settings' Max Client Message
            long needed = MessageLimit.Needed(SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead);
            long allowed = SecuritySettings.Active.maxClientMessageKiB * 1024L;
            try
            {
                long? effective = NetSession.Instance != null && NetTransportLimits.TryRead(NetSession.Instance.Manager, out long read) ? read : (long?)null;
                return MessageLimit.Judge(effective, needed, allowed);
            }
            catch (Exception e)
            {
                return CheckResult.Warn("Network packet limit", "could not be checked (" + e.GetType().Name + ")", "Verify by hand that the client packet limit is between " + needed + " and " + allowed + " bytes.");
            }
        }

        private static CheckResult AddressCheck()
        {
            long unknown = ConnectionAddress.UnknownCount;
            return unknown == 0 ? CheckResult.Ok("Client addresses", "readable (checked as clients connect)")
                : CheckResult.Warn("Client addresses", unknown + " connection(s) had an unreadable address, so per-address limits and bans cannot work for them", "Check that the network library reports client addresses (and add Networking/link.xml to your project for stripped builds).");
        }
#endif
    }
}
