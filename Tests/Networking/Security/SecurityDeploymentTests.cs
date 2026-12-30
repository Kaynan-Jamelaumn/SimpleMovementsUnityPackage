#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System.Linq;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Which processes may start, and which conveniences stay on, for every way a game is run.</summary>
    public class SecurityDeploymentTests
    {
        private static DeploymentFacts Production() => new DeploymentFacts
        {
            IsDedicatedServer = true, AccountsConfigured = true, PepperPresent = true, ServerKeyProvided = true, TransportEncryptedAsserted = true,
        };

        [Test]
        public void AProperlyConfiguredProductionServerStartsWithNoRelaxation()
        {
            DeploymentDecision d = DeploymentPolicy.Evaluate(Production());
            Assert.IsTrue(d.CanStart, string.Join("; ", d.Violations));
            Assert.IsTrue(d.Production);
            Assert.AreEqual(0, d.Relaxations.Count);
        }

        [Test]
        public void ProductionRefusesEveryMissingPiece()
        {
            var f = Production(); f.PepperPresent = false;
            Assert.IsFalse(DeploymentPolicy.Evaluate(f).CanStart, "no pepper");
            f = Production(); f.ServerKeyProvided = false;
            Assert.IsFalse(DeploymentPolicy.Evaluate(f).CanStart, "no server key");
            f = Production(); f.AccountsConfigured = false;
            Assert.IsFalse(DeploymentPolicy.Evaluate(f).CanStart, "no accounts");
            f = Production(); f.TransportEncryptedAsserted = false;
            Assert.IsFalse(DeploymentPolicy.Evaluate(f).CanStart, "unencrypted gameplay traffic");
            f = Production(); f.DevLoginForAllRequested = true;
            Assert.IsFalse(DeploymentPolicy.Evaluate(f).CanStart, "dev login for all in production");
        }

        [Test]
        public void ExplicitAcknowledgementsLetAProductionServerStartButAreListed()
        {
            var f = Production(); f.TransportEncryptedAsserted = false; f.UnencryptedTransportAcknowledged = true;
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.Relaxations.Any(r => r.Contains("NOT encrypted")));
            f = Production(); f.AccountsConfigured = false; f.UnauthenticatedCharactersAcknowledged = true;
            d = DeploymentPolicy.Evaluate(f);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.Relaxations.Any(r => r.Contains("Accounts are OFF")));
        }

        [Test]
        public void AServerMayMakeItsOwnKeyOnlyWhenTheOperatorSaidSo()
        {
            var f = Production(); f.ServerKeyProvided = false; f.CreateServerKeyAllowed = true;
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.MayCreateServerKey);
        }

        [Test]
        public void TheEditorKeepsTheZeroSetupConveniences_AndListsThem()
        {
            var f = new DeploymentFacts { IsEditor = true, IsHost = true, AccountsConfigured = true, DevLoginForHostRequested = true, DevLoginForAllRequested = true };
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.InsecureDevActive);
            Assert.IsTrue(d.DevLoginForHostHonoured);
            Assert.IsTrue(d.DevLoginForAllHonoured);
            Assert.IsTrue(d.MayCreateServerKey);
            Assert.GreaterOrEqual(d.Relaxations.Count, 2);
        }

        [Test]
        public void ADevelopmentBuildAloneIsNotTrusted_ItNeedsTheExplicitFlag()
        {
            var f = new DeploymentFacts { IsDevelopmentBuild = true, IsDedicatedServer = true, AccountsConfigured = true, DevLoginForAllRequested = true, PepperPresent = true, ServerKeyProvided = true, TransportEncryptedAsserted = true };
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsFalse(d.DevLoginForAllHonoured, "a tester's dev build on the internet must not let anybody in without a password");
            Assert.IsFalse(d.InsecureDevActive);
            Assert.IsFalse(d.CanStart);
            f.InsecureDevRequested = true;
            d = DeploymentPolicy.Evaluate(f);
            Assert.IsTrue(d.DevLoginForAllHonoured);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.Relaxations.Any(r => r.Contains("WITHOUT a password")));
        }

        [Test]
        public void TheFlagMeansNothingInAReleaseBuild()
        {
            var f = Production(); f.InsecureDevRequested = true; f.DevLoginForAllRequested = true;
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsFalse(d.InsecureDevActive);
            Assert.IsFalse(d.DevLoginForAllHonoured);
        }

        [Test]
        public void ADedicatedServerHasNoHostPlayerToSkipThePasswordFor()
        {
            var f = Production(); f.DevLoginForHostRequested = true;
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsFalse(d.DevLoginForHostHonoured);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.Ignored.Count > 0);
        }

        [Test]
        public void APlayerHostedReleaseGameMayUseTheHostLogin()
        {
            var f = new DeploymentFacts { IsHost = true, AccountsConfigured = true, DevLoginForHostRequested = true };
            DeploymentDecision d = DeploymentPolicy.Evaluate(f);
            Assert.IsTrue(d.CanStart);
            Assert.IsTrue(d.DevLoginForHostHonoured);
            Assert.IsTrue(d.MayCreateServerKey);
            Assert.IsTrue(d.Production, "still not a relaxed profile for everything else");
        }
    }
}
#endif
