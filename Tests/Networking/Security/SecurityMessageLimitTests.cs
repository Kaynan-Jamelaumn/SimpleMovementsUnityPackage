#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The cap on the size of ONE client message: big enough for honest traffic, no bigger than the game allows, never "unknown means fine".</summary>
    public class SecurityMessageLimitTests
    {
        private const long Needed = 16_800;   // two secure frames
        private const long Allowed = 65_536;  // the default, 64 KiB

        [Test]
        public void ALimitBetweenWhatIsNeededAndWhatIsAllowedIsFine()
        {
            Assert.AreEqual(CheckLevel.Ok, MessageLimit.Judge(Allowed, Needed, Allowed).Level);
            Assert.AreEqual(CheckLevel.Ok, MessageLimit.Judge(Needed, Needed, Allowed).Level);
            Assert.AreEqual(CheckLevel.Ok, MessageLimit.Judge(20_480, Needed, Allowed).Level, "Fish-Net's own default of 20 KiB");
        }

        [Test]
        public void NoLimitAtAll_OrOneAboveWhatTheGameAllows_IsAFailure()
        {
            Assert.AreEqual(CheckLevel.Fail, MessageLimit.Judge(0, Needed, Allowed).Level, "zero = the library accepts any size");
            Assert.AreEqual(CheckLevel.Fail, MessageLimit.Judge(-1, Needed, Allowed).Level);
            Assert.AreEqual(CheckLevel.Fail, MessageLimit.Judge(Allowed + 1, Needed, Allowed).Level);
            Assert.AreEqual(CheckLevel.Fail, MessageLimit.Judge(64L * 1024 * 1024, Needed, Allowed).Level);
        }

        [Test]
        public void ALimitBelowHonestTrafficIsAFailure()
        {
            CheckResult r = MessageLimit.Judge(Needed - 1, Needed, Allowed);
            Assert.AreEqual(CheckLevel.Fail, r.Level);
            StringAssert.Contains("honest traffic needs", r.Message);
        }

        [Test]
        public void ALimitThatCannotBeReadIsAWarning_NeverOk()
        {
            CheckResult r = MessageLimit.Judge(null, Needed, Allowed);
            Assert.AreEqual(CheckLevel.Warn, r.Level);
            StringAssert.Contains("by hand", r.Remedy);
        }

        [Test]
        public void SettingsThatAllowLessThanHonestTrafficNeedsAreAFailureWhateverTheLibrarySays()
        {
            Assert.AreEqual(CheckLevel.Fail, MessageLimit.Judge(Needed, Needed, Needed - 1).Level);
            Assert.AreEqual(CheckLevel.Fail, MessageLimit.Judge(null, Needed, 1024).Level);
        }

        [Test]
        public void NeededIsTwoSecureFrames()
        {
            Assert.AreEqual(16_800, MessageLimit.Needed(8_400));
            Assert.AreEqual(0, MessageLimit.Needed(-5), "a negative size is nothing");
        }
    }
}
#endif
