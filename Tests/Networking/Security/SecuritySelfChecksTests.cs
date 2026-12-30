#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class SecuritySelfChecksTests
    {
        [Test]
        public void ResultsKeepTheirOrder_AndWorstWins()
        {
            var reg = new SelfCheckRegistry()
                .Add("a", () => CheckResult.Ok("a", "fine"))
                .Add("b", () => CheckResult.Warn("b", "meh", "fix it"))
                .Add("c", () => CheckResult.Ok("c"));
            var results = reg.RunAll();
            Assert.AreEqual(3, results.Count);
            Assert.AreEqual("b", results[1].Name);
            Assert.AreEqual(CheckLevel.Warn, SelfCheckRegistry.Worst(results));
        }

        [Test]
        public void ACheckThatThrowsOrReturnsNothingIsAFailureNotACrash()
        {
            var reg = new SelfCheckRegistry()
                .Add("boom", () => throw new System.InvalidOperationException("nope"))
                .Add("null", () => null);
            var results = reg.RunAll();
            Assert.AreEqual(CheckLevel.Fail, results[0].Level);
            StringAssert.Contains("InvalidOperationException", results[0].Message);
            Assert.AreEqual(CheckLevel.Fail, results[1].Level);
            Assert.AreEqual("null", results[1].Name);
        }

        [Test]
        public void TheFormatShowsTheRemedyOnlyForProblems()
        {
            string text = SelfCheckRegistry.Format(new SelfCheckRegistry()
                .Add("fine", () => CheckResult.Ok("fine", "all good"))
                .Add("bad", () => CheckResult.Fail("bad", "broken", "do this")).RunAll());
            StringAssert.Contains("OK    fine: all good", text);
            StringAssert.Contains("FAIL  bad: broken  ->  do this", text);
            StringAssert.DoesNotContain("->", text.Substring(0, text.IndexOf('\n')));
        }

        [Test]
        public void ANameIsRequired()
        {
            Assert.Throws<System.ArgumentException>(() => new SelfCheckRegistry().Add("", () => CheckResult.Ok("x")));
            Assert.Throws<System.ArgumentNullException>(() => new SelfCheckRegistry().Add("x", null));
        }
    }
}
#endif
