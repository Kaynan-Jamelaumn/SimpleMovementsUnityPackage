#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class SecuritySelfTestTests
    {
        [Test]
        public void TheSelfTestPassesOnThisRuntime_AndMeasures()
        {
            SelfTestResult r = SelfTest.Run(measure: true);
            Assert.IsTrue(r.Ok, r.Summary());
            Assert.GreaterOrEqual(r.Passed.Count, 10);
            Assert.Greater(r.X25519Ms, 0);
            Assert.Greater(r.Pbkdf2Ms80000, 0);
            Assert.Greater(r.HandshakeMs, 0);
            Assert.Greater(r.EstimatePasswordHashMs(600_000), r.Pbkdf2Ms80000);
            TestContext.WriteLine(r.Summary());
        }

        [Test]
        public void TheQuickVariantSkipsTheTimings()
        {
            SelfTestResult r = SelfTest.Run(measure: false);
            Assert.IsTrue(r.Ok, r.Summary());
            Assert.AreEqual(0, r.Pbkdf2Ms80000);
        }
    }
}
#endif
