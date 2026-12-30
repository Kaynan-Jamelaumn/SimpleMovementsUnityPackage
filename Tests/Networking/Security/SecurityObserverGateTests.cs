#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System.Collections.Generic;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>What a connection that has not logged in may observe: the login relay and nothing else.</summary>
    public class SecurityObserverGateTests
    {
        private struct Thing
        {
            public string Name;
            public bool LoginRelay, Global;
            public int Owner;
        }

        // the objects of a running server: the login relay, the global relays, two players and a mob
        private static readonly Thing[] World =
        {
            new Thing { Name = "Network Login", LoginRelay = true },
            new Thing { Name = "Network World (NetSocial, NetDuels, NetHousing, ...)", Global = true },
            new Thing { Name = "player of connection 1", Owner = 1 },
            new Thing { Name = "player of connection 2", Owner = 2 },
            new Thing { Name = "mob" },
        };

        private static List<string> Observed(bool loggedIn, int connection, bool realmRuleSaysYes)
        {
            var seen = new List<string>();
            foreach (Thing t in World)
            {
                switch (ObserverGate.Decide(loggedIn, t.Owner == connection && connection != 0, t.LoginRelay, t.Global))
                {
                    case ObserverGate.Verdict.Show:
                        seen.Add(t.Name);
                        break;
                    case ObserverGate.Verdict.AskTheRealmRule:
                        if (realmRuleSaysYes)
                            seen.Add(t.Name);
                        break;
                }
            }
            return seen;
        }

        [Test]
        public void AConnectionThatHasNotLoggedInObservesExactlyOneObject_WhateverTheRealmRuleSays()
        {
            foreach (bool realmRule in new[] { false, true })
            {
                List<string> seen = Observed(loggedIn: false, connection: 7, realmRuleSaysYes: realmRule);
                Assert.AreEqual(1, seen.Count, string.Join(", ", seen));
                Assert.AreEqual("Network Login", seen[0]);
            }
        }

        [Test]
        public void EvenAnObjectItOwnsIsHiddenFromAStranger()
        {
            Assert.AreEqual(ObserverGate.Verdict.Hide, ObserverGate.Decide(loggedIn: false, isOwner: true, isLoginRelay: false, isGlobalObject: false));
            Assert.AreEqual(ObserverGate.Verdict.Hide, ObserverGate.Decide(loggedIn: false, isOwner: false, isLoginRelay: false, isGlobalObject: true), "the global relays are for logged-in connections only");
        }

        [Test]
        public void ALoggedInConnectionSeesTheLoginRelayTheGlobalRelaysAndItsOwn_AndTheRealmRuleDecidesTheRest()
        {
            List<string> seen = Observed(loggedIn: true, connection: 1, realmRuleSaysYes: false);
            CollectionAssert.AreEquivalent(new[] { "Network Login", "Network World (NetSocial, NetDuels, NetHousing, ...)", "player of connection 1" }, seen);
            Assert.AreEqual(5, Observed(loggedIn: true, connection: 1, realmRuleSaysYes: true).Count, "with the realm rule's yes it sees everything");
        }
    }
}
#endif
