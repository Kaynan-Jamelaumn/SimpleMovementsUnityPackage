#if UNITY_INCLUDE_TESTS
using System;
using System.Linq;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The definitions of forged things inside a character's record (<see cref="DefinitionText"/>): long ones are packed, so that a crafter's bag fits; what was written before is read as it is; and a damaged one is
    /// "not there", never an exception and never a giant.
    /// </summary>
    public class PersistenceDefinitionTextTests
    {
        /// <summary>Text like that of a forged blade: the same few names again and again, numbers that differ.</summary>
        private static string Forged(int seed, int segments = 1500)
        {
            var random = new Random(seed);
            var sb = new StringBuilder("{\"version\":1,\"name\":\"Klinge \u00e4\u00f6\u00fc \u2726\",\"parts\":[");
            for (int i = 0; i < segments; i++)
                sb.Append("{\"thickness\":").Append(random.NextDouble().ToString("0.0000000", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"width\":30.0,\"hardness\":").Append(random.Next(400, 700)).Append(",\"cracks\":0.0,\"scale\":0.0},");
            return sb.Append("]}").ToString();
        }

        private static string Back(string stored)
        {
            int room = DefinitionText.MostOfAll;
            return DefinitionText.Unpack(stored, ref room);
        }

        [Test]
        public void WhatIsPacked_IsTheSameAgain_AndMuchShorter()
        {
            string blade = Forged(1);
            string stored = DefinitionText.Pack(blade);
            Assert.Less(stored.Length, blade.Length / 2, "it would not be worth it");
            Assert.AreEqual(blade, Back(stored));
            Assert.AreSame(stored, DefinitionText.Pack(new string(blade.ToCharArray())), "the same thing is packed once, not at every pickup");
            Assert.AreEqual(stored, DefinitionText.Pack(stored), "and not twice over");
            Assert.IsTrue(stored.All(c => c > 32 && c < 127 && c != '"' && c != '\\'), "nothing in it has to be escaped again");
        }

        [Test]
        public void WhatWasWrittenBefore_AndWhatIsShort_StaysAsItIs()
        {
            foreach (string s in new[] { null, "", "{\"version\":1}", "set 1\nbase crafted%3A12\n" })
            {
                Assert.AreEqual(s, DefinitionText.Pack(s));
                Assert.AreEqual(s, Back(s));
            }
            Assert.AreEqual(Forged(2), Back(Forged(2)), "a long one of an older version");
        }

        [Test]
        public void ADamagedOne_IsNotThere()
        {
            string stored = DefinitionText.Pack(Forged(3));
            foreach (string s in new[] { "packed:", "packed:!!!", "packed:AAAA", stored.Substring(0, stored.Length / 2), stored + "=" })
                Assert.IsTrue(Back(s) == null || Back(s) != Forged(3), "it is refused, or at least not taken for the thing itself");
        }

        [Test]
        public void ARecordCannotUnpackToAGiant()
        {
            string zeros = new string('0', DefinitionText.MostOfOne + 1), many = new string('1', DefinitionText.MostOfOne - 1);
            Assert.IsNull(Back(DefinitionText.Pack(zeros)));
            int room = DefinitionText.MostOfAll, back = 0;
            string stored = DefinitionText.Pack(many);
            Assert.Less(stored.Length, 20000);
            for (int i = 0; i < 100; i++)
                if (DefinitionText.Unpack(stored, ref room) != null)
                    back++;
            Assert.AreEqual(DefinitionText.MostOfAll / DefinitionText.MostOfOne, back, "so many of them, not a hundred");
        }

        [Test]
        public void ACraftersBagFitsIntoTheRecord()
        {
            string[] blades = Enumerable.Range(10, 6).Select(i => Forged(i, 1900)).ToArray();
            string Section(Func<string, string> each) => "{\"runtime\":[" + string.Join(",", blades.Select(b => "{\"definition\":\"" + each(b).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}")) + "]}";
            Assert.Greater(blades[0].Length, 100000);
            Assert.IsFalse(SectionLimits.Accepts(SectionNames.Inventory, Section(b => b), out _), "six forged blades did not");
            Assert.IsTrue(SectionLimits.Accepts(SectionNames.Inventory, Section(DefinitionText.Pack), out string problem), problem);
        }
    }
}
#endif
