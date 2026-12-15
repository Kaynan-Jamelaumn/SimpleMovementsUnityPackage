using System;
using System.Collections.Generic;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// How this process was started and what it is allowed to relax. A development build is NOT trusted by itself (testers get one, and a development-build server is often reachable from the internet): the
    /// zero-setup conveniences (dev login for everyone, trusting the first server key seen, private redirects, making a server key on the spot) are on in the editor, and in a development build ONLY when it was
    /// started with <c>-allowinsecuredev</c> (or <c>SM_ALLOW_INSECURE_DEV=1</c>). The decision itself is <see cref="DeploymentPolicy"/> (pure, tested); this class only reads the facts.
    /// </summary>
    public static class SecurityProfile
    {
        public static bool HasFlag(string flag)
        {
            try
            {
                foreach (string a in Environment.GetCommandLineArgs())
                    if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            catch (NotSupportedException)
            {
            }
            return false;
        }

        public static bool EnvIsTrue(string name)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The operator asked for the insecure development conveniences (only a development build looks at it).</summary>
        public static bool InsecureDevRequested => HasFlag("-allowinsecuredev") || EnvIsTrue("SM_ALLOW_INSECURE_DEV");

        /// <summary>The editor, or a development build started with the flag.</summary>
        public static bool InsecureDevActive => Application.isEditor || (Debug.isDebugBuild && InsecureDevRequested);

        /// <summary>The facts of this process (a server's side of the decision; the persistence service fills in what only it knows).</summary>
        public static DeploymentFacts Facts(NetMode mode, bool accountsConfigured, bool pepperPresent, bool serverKeyProvided, SecuritySettings security, PersistenceSettings persistence)
        {
            return new DeploymentFacts
            {
                IsEditor = Application.isEditor,
                IsDevelopmentBuild = Debug.isDebugBuild,
                IsDedicatedServer = mode == NetMode.Server,
                IsHost = mode == NetMode.Host,
                InsecureDevRequested = InsecureDevRequested,
                AccountsConfigured = accountsConfigured,
                UnauthenticatedCharactersAcknowledged = HasFlag("-allowunauthenticatedcharacters"),
                PepperPresent = pepperPresent,
                RequirePepperSetting = security.requirePepperOnDedicatedServers,
                DevLoginForAllRequested = persistence != null && persistence.devLoginForAllConnections,
                DevLoginForHostRequested = persistence != null && persistence.devLoginForHost,
                ServerKeyProvided = serverKeyProvided,
                CreateServerKeyAllowed = EnvIsTrue("SM_CREATE_SERVER_KEY"),
                TransportEncryptedAsserted = security.transportIsEncrypted,
                UnencryptedTransportAcknowledged = HasFlag("-allowunencryptedtransport"),
            };
        }

        /// <summary>Writes what is relaxed and what was ignored to the log (red, so an operator cannot miss it). Returns the decision.</summary>
        public static void Report(DeploymentDecision d, Action<string> warn, Action<string> error)
        {
            foreach (string line in d.Relaxations)
                warn("[Security] RELAXED: " + line);
            foreach (string line in d.Ignored)
                warn("[Security] " + line);
            foreach (string line in d.Violations)
                error("[Security] REFUSED TO START: " + line);
        }

        /// <summary>A batch-mode server that cannot start safely exits with this code instead of sitting there refusing everybody (a supervisor can see it and alert).</summary>
        public const int ExitConfiguration = 2;

        public static void ExitIfBatch(string why)
        {
            if (Application.isBatchMode && !Application.isEditor)
            {
                Debug.LogError("[Security] Exiting (" + ExitConfiguration + "): " + why);
                Application.Quit(ExitConfiguration);
            }
        }
    }
}
