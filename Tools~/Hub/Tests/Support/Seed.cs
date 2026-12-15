using System;
using System.Collections.Generic;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>Data and the steps a player's enter takes, for the tests that need a leased character.</summary>
    public static class Seed
    {
        private static long counter;

        public static string Nonce() => "n" + Interlocked.Increment(ref counter).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static AccountRecord Account(IHubDatabase db, string name = null)
        {
            DbResult<AccountRecord> a = db.CreateAccount(name ?? "acct" + Guid.NewGuid().ToString("N").Substring(0, 10), "hash", UnixTime.NowMs());
            Assert.IsTrue(a.IsOk, a.ToString());
            return a.Value;
        }

        public static CharacterRecord Character(IHubDatabase db, AccountRecord account, string name = null, Dictionary<string, string> sections = null)
        {
            var s = sections ?? new Dictionary<string, string> { { "profile", "{\"n\":1}" }, { "card", "level 1" } };
            DbResult<CharacterRecord> c = db.CreateCharacter(account.Id, name ?? "Hero" + Guid.NewGuid().ToString("N").Substring(0, 10), s, 20, UnixTime.NowMs());
            Assert.IsTrue(c.IsOk, c.ToString());
            return c.Value;
        }

        /// <summary>
        /// The bytes of a message a HOSTILE node could send with a section the game does not write. The honest encoder refuses such a section (an honest node cannot even build the message), so the message is encoded with <paramref name="stand"/> (a section the game writes)
        /// and that name is rewritten in the bytes: the hub's DECODER (which has no allow-list on purpose: it judges, counts and freezes instead of closing the link) is what meets the wild name.
        /// </summary>
        public static byte[] RenameSection(byte[] encoded, string stand, string wild)
        {
            byte[] from = Prefixed(stand);
            byte[] to = Prefixed(wild);
            int at = IndexOf(encoded, from);
            Assert.GreaterOrEqual(at, 0, "the stand-in section name is not in the message");
            var result = new byte[encoded.Length - from.Length + to.Length];
            Buffer.BlockCopy(encoded, 0, result, 0, at);
            Buffer.BlockCopy(to, 0, result, at, to.Length);
            Buffer.BlockCopy(encoded, at + from.Length, result, at + to.Length, encoded.Length - at - from.Length);
            return result;
        }

        private static byte[] Prefixed(string name)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(name);
            Assert.Less(utf8.Length, 128, "a section name is short: its length is one byte");
            var b = new byte[utf8.Length + 1];
            b[0] = (byte)utf8.Length;
            Buffer.BlockCopy(utf8, 0, b, 1, utf8.Length);
            return b;
        }

        private static int IndexOf(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return i;
            }
            return -1;
        }

        public static SaveSet Set(string section = "profile", string text = "{}", string nonce = null) => SaveSet.Of(nonce ?? Nonce(), new Dictionary<string, string> { { section, text } });

        public static LinkToken Token(LinkGrant g) => LinkToken.FromLeaseToken(g.Token);

        /// <summary>The account service's part of an enter: the client connection is open and the hub has made a grant for it. Returns the grant.</summary>
        public static HubGrant Grant(UnitHub hub, FakeNode node, AccountRecord account, CharacterRecord character, long ttlMs = 30_000)
        {
            long conn = node.NextConnKey();
            node.SendMessage(new LinkClientOpen(conn, "10.1.2.3"));
            GrantIssue g = hub.Core.Grants.Issue(node.Session, conn, account.Id, character.Id, ttlMs);
            Assert.IsTrue(g.Issued, g.Refusal.ToString());
            return g.Grant;
        }

        /// <summary>A grant, then AcquireLease: returns the grant the hub answered (the node's authority over the character).</summary>
        public static LinkGrant Enter(UnitHub hub, FakeNode node, AccountRecord account, CharacterRecord character)
        {
            Grant(hub, node, account, character);
            LinkResponse r = node.Call(new RpcAcquireLease(character.Id, RealmIds.City));
            return GrantOf(r);
        }

        public static LinkGrant GrantOf(LinkResponse r)
        {
            if (r == null || r.Outcome != RpcOutcome.Executed || r.Status != DbStatus.Ok || !(r.Body is RpcGrantResult g))
                throw new InvalidOperationException("not a successful grant response: " + Describe(r));
            return g.Grant;
        }

        public static string Describe(LinkResponse r) => r == null ? "(no response)" : r.Outcome + "/" + r.Status + "/" + r.Refuse;
    }
}
