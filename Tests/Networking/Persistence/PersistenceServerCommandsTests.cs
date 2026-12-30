#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The operator's commands on a running server (console and staff): parsing, who may do what, what is sent, and the restart countdown.</summary>
    public class PersistenceServerCommandsTests
    {
        private sealed class FakeHost : IServerCommandHost
        {
            public long Now = 1_765_500_000_000;
            public bool Accounts = true;
            public readonly List<OnlinePlayer> Players = new List<OnlinePlayer>();
            public readonly List<string> Broadcasts = new List<string>();
            public readonly List<string> Logs = new List<string>();
            public readonly List<(int id, string reason)> Kicks = new List<(int, string)>();
            public readonly List<(string account, long until, string reason, string by)> Bans = new List<(string, long, string, string)>();
            public readonly List<string> Unbans = new List<string>();
            public readonly List<string> Ended = new List<string>();
            public StaffList Staff = StaffList.From(new[] { "mod1", "mod2" }, new[] { "boss" });
            public int Saves, Shutdowns;
            public string ShutdownReason = "";

            public long NowMs => Now;
            public bool HasAccounts => Accounts;
            public IReadOnlyList<OnlinePlayer> Online() => Players;
            public StaffRole RoleOf(string account) => Staff.RoleOf(account);
            public bool Kick(OnlinePlayer target, string reason)
            {
                Kicks.Add((target.ClientId, reason));
                return true;
            }
            public AccountResult Ban(string account, long untilMs, string reason, string operatorName)
            {
                Bans.Add((account, untilMs, reason, operatorName));
                return new AccountResult { Ok = true, Message = "Banned (ref X1)." };
            }
            public AccountResult Unban(string account, string operatorName)
            {
                Unbans.Add(account + "|" + operatorName);
                return new AccountResult { Ok = true, Message = "Ban lifted." };
            }
            public AccountResult EndSessions(string account, string reason)
            {
                Ended.Add(account + "|" + reason);
                return new AccountResult { Ok = true, Message = "All sessions ended." };
            }
            public void Broadcast(string text) => Broadcasts.Add(text);
            public int SaveAll() => ++Saves > 0 ? 3 : 0;
            public void Shutdown(string reason)
            {
                Shutdowns++;
                ShutdownReason = reason;
            }
            public void Log(string line) => Logs.Add(line);
        }

        private static FakeHost Host()
        {
            var h = new FakeHost();
            h.Players.Add(new OnlinePlayer { ClientId = 3, Account = "alice", Character = "Aria", InWorld = true, IdleSeconds = 5 });
            h.Players.Add(new OnlinePlayer { ClientId = 7, Account = "Bob_99", Character = "Brann", InWorld = true, IdleSeconds = 900 });
            h.Players.Add(new OnlinePlayer { ClientId = 9, Account = "", Character = "", InWorld = false });
            h.Players.Add(new OnlinePlayer { ClientId = 11, Account = "boss", Character = "Overseer", InWorld = true });
            h.Players.Add(new OnlinePlayer { ClientId = 12, Account = "mod2", Character = "Warden", InWorld = true });
            return h;
        }

        private static string Text(List<string> lines) => string.Join("\n", lines);

        // ------------------------------------------------------------------ text and words
        [Test]
        public void Lines_AreSplitIntoAVerbAndFreeText()
        {
            Assert.IsTrue(ServerCommandRunner.Split("  /kick  Bob_99   spamming the market  ", out string verb, out string rest));
            Assert.AreEqual("kick", verb);
            Assert.AreEqual("Bob_99   spamming the market", rest);
            Assert.IsFalse(ServerCommandRunner.Split("   ", out _, out _));
            Assert.AreEqual("Bob_99", ServerCommandRunner.NextWord(rest, out string after));
            Assert.AreEqual("spamming the market", after);
            Assert.AreEqual("", ServerCommandRunner.NextWord("", out after));
        }

        [Test]
        public void BanLengths_AreDaysOrPermanent()
        {
            Assert.IsTrue(ServerCommandRunner.TryBanDays("7", out int d)); Assert.AreEqual(7, d);
            Assert.IsTrue(ServerCommandRunner.TryBanDays("30d", out d)); Assert.AreEqual(30, d);
            Assert.IsTrue(ServerCommandRunner.TryBanDays("PERM", out d)); Assert.AreEqual(0, d);
            Assert.IsTrue(ServerCommandRunner.TryBanDays("forever", out d)); Assert.AreEqual(0, d);
            Assert.IsTrue(ServerCommandRunner.TryBanDays("0", out d)); Assert.AreEqual(0, d);
            Assert.IsTrue(ServerCommandRunner.TryBanDays(OperatorTools.MaxBanDays.ToString(), out d));
            Assert.IsFalse(ServerCommandRunner.TryBanDays((OperatorTools.MaxBanDays + 1).ToString(), out _));
            Assert.IsFalse(ServerCommandRunner.TryBanDays("-1", out _));
            Assert.IsFalse(ServerCommandRunner.TryBanDays("1.5", out _));
            Assert.IsFalse(ServerCommandRunner.TryBanDays("\uff11\uff12", out _), "full-width digits are not digits here");
            Assert.IsFalse(ServerCommandRunner.TryBanDays("", out _));
            Assert.IsFalse(ServerCommandRunner.TryBanDays("9999999999", out _));
        }

        [Test]
        public void TextSentToPlayers_HasNoControlCharacters_AndIsCutCleanly()
        {
            Assert.AreEqual("Server restart soon", ServerCommandRunner.CleanText("  Server\r\n restart\t\u0007soon ", 200));
            Assert.AreEqual("abc", ServerCommandRunner.CleanText("a\u202eb\u2066c", 200), "direction overrides cannot reorder what others read");
            Assert.AreEqual("ab", ServerCommandRunner.CleanText("a\ud83db", 200), "a lone half of a character is dropped");
            Assert.AreEqual("x\ud83d\udc0d", ServerCommandRunner.CleanText("x\ud83d\udc0d", 200));
            Assert.AreEqual("x", ServerCommandRunner.CleanText("x\ud83d\udc0d", 2), "never cut between the two halves");
            Assert.AreEqual(new string('a', 10), ServerCommandRunner.CleanText(new string('a', 50), 10));
            Assert.AreEqual("", ServerCommandRunner.CleanText(null, 10));
            Assert.AreEqual("1 second", ServerCommandRunner.Words(1));
            Assert.AreEqual("45 seconds", ServerCommandRunner.Words(45));
            Assert.AreEqual("1 minute", ServerCommandRunner.Words(60));
            Assert.AreEqual("1 minute 30 seconds", ServerCommandRunner.Words(90));
            Assert.AreEqual("5 minutes 1 second", ServerCommandRunner.Words(301));
        }

        // ------------------------------------------------------------------ who may do what
        [Test]
        public void APlayerWithoutARole_LearnsNothing()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            foreach (string line in new[] { "help", "players", "kick alice", "stop", "say hi", "ban alice 3 x" })
                Assert.AreEqual("Unknown command.", Text(r.Run(line, CommandSource.Staff, StaffRole.None, "alice")), line);
            CollectionAssert.IsEmpty(h.Kicks);
            CollectionAssert.IsEmpty(h.Broadcasts);
            Assert.AreEqual(0, h.Shutdowns);
        }

        [Test]
        public void AModerator_SeesOnlyTheModeratorCommands()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            string help = Text(r.Run("help", CommandSource.Staff, StaffRole.Moderator, "mod1"));
            StringAssert.Contains("kick <player>", help);
            StringAssert.Contains("ban <account>", help);
            StringAssert.DoesNotContain("stop", help);
            StringAssert.DoesNotContain("unban", help);
            StringAssert.StartsWith("Unknown command", Text(r.Run("stop 10", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            StringAssert.StartsWith("Unknown command", Text(r.Run("unban alice", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            StringAssert.StartsWith("Unknown command", Text(r.Run("save", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            Assert.AreEqual(0, h.Saves);
            string adminHelp = Text(r.Run("help", CommandSource.Staff, StaffRole.Admin, "boss"));
            StringAssert.Contains("stop [seconds]", adminHelp);
            string consoleHelp = Text(r.Run("help", CommandSource.Console, StaffRole.None, ""));
            StringAssert.Contains("endsessions", consoleHelp);
        }

        [Test]
        public void Players_ListsEveryConnection()
        {
            var r = new ServerCommandRunner(Host());
            string t = Text(r.Run("who", CommandSource.Console, StaffRole.None, ""));
            StringAssert.Contains("5 connected, 4 in the world.", t);
            StringAssert.Contains("#3 alice - playing Aria", t);
            StringAssert.Contains("#7 Bob_99 - playing Brann, idle 15 min", t);
            StringAssert.Contains("#9 (not logged in) - outside the world", t);
        }

        // ------------------------------------------------------------------ kick
        [Test]
        public void Kick_FindsAPlayerByAccountCharacterOrId()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            StringAssert.StartsWith("Kicked 1", Text(r.Run("kick BOB_99 spamming", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            Assert.AreEqual((7, "spamming"), h.Kicks.Last());
            r.Run("kick aria", CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual(3, h.Kicks.Last().id, "by character, case-insensitive");
            StringAssert.Contains("the server", h.Kicks.Last().reason, "no reason given: a plain one");
            r.Run("kick #9", CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual(9, h.Kicks.Last().id);
            Assert.AreEqual("No player 'nobody' is online.", Text(r.Run("kick nobody", CommandSource.Console, StaffRole.None, "")));
            Assert.AreEqual("Usage: kick <player> [reason]", Text(r.Run("kick", CommandSource.Console, StaffRole.None, "")));
            Assert.AreEqual(3, h.Kicks.Count);

            // an account named like another player's character: the account is meant, the other player is left alone
            h.Players.Add(new OnlinePlayer { ClientId = 20, Account = "brann", Character = "Zed", InWorld = true });
            StringAssert.StartsWith("Kicked 1", Text(r.Run("kick Brann", CommandSource.Console, StaffRole.None, "")));
            Assert.AreEqual(20, h.Kicks.Last().id, "the account brann, not Bob_99 who plays Brann");
            Assert.AreEqual(4, h.Kicks.Count);
        }

        [Test]
        public void Staff_CannotActOnStaffOfTheirRankOrHigher()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            StringAssert.Contains("your rank or higher", Text(r.Run("kick boss", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            StringAssert.Contains("your rank or higher", Text(r.Run("kick Warden", CommandSource.Staff, StaffRole.Moderator, "mod1")), "another moderator, by character");
            StringAssert.Contains("your rank or higher", Text(r.Run("ban mod2 3 abuse", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            StringAssert.Contains("your rank or higher", Text(r.Run("ban boss 1 coup", CommandSource.Staff, StaffRole.Admin, "boss")), "not even oneself");
            CollectionAssert.IsEmpty(h.Kicks);
            CollectionAssert.IsEmpty(h.Bans);
            StringAssert.StartsWith("Kicked", Text(r.Run("kick Warden", CommandSource.Staff, StaffRole.Admin, "boss")), "an admin over a moderator");
            StringAssert.StartsWith("Kicked", Text(r.Run("kick boss", CommandSource.Console, StaffRole.None, "")), "the console over anyone");
        }

        // ------------------------------------------------------------------ bans
        [Test]
        public void AModerator_BansForAWeekAtMost_AnAdminForGood()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            string t = Text(r.Run("ban Bob_99 3 spamming the market", CommandSource.Staff, StaffRole.Moderator, "mod1"));
            StringAssert.Contains("For 3 day(s).", t);
            Assert.AreEqual(("Bob_99", h.Now + 3 * 86_400_000L, "spamming the market", "staff:mod1"), h.Bans.Last());
            StringAssert.Contains("at most 7 days", Text(r.Run("ban Bob_99 perm cheating", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            StringAssert.Contains("at most 7 days", Text(r.Run("ban Bob_99 8 cheating", CommandSource.Staff, StaffRole.Moderator, "mod1")));
            Assert.AreEqual(1, h.Bans.Count);
            StringAssert.Contains("For good.", Text(r.Run("ban Bob_99 perm cheating", CommandSource.Staff, StaffRole.Admin, "boss")));
            Assert.AreEqual(0L, h.Bans.Last().until, "0 = for good, as the database writes it");
            Assert.AreEqual("staff:boss", h.Bans.Last().by);
            r.Run("ban alice 365 gold selling", CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual("console", h.Bans.Last().by);
        }

        [Test]
        public void ABan_NeedsAValidAccount_ALength_AndAReason()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            StringAssert.Contains("Give a reason", Text(r.Run("ban alice 3", CommandSource.Console, StaffRole.None, "")));
            StringAssert.Contains("How long?", Text(r.Run("ban alice soon spam", CommandSource.Console, StaffRole.None, "")));
            StringAssert.Contains("letters, digits", Text(r.Run("ban al!ce 3 spam", CommandSource.Console, StaffRole.None, "")));
            StringAssert.Contains("Usage: ban", Text(r.Run("ban", CommandSource.Console, StaffRole.None, "")));
            h.Accounts = false;
            StringAssert.Contains("keeps no accounts", Text(r.Run("ban alice 3 spam", CommandSource.Console, StaffRole.None, "")));
            CollectionAssert.IsEmpty(h.Bans);
        }

        [Test]
        public void Unban_AndEndSessions_AreForAdmins()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            r.Run("unban alice", CommandSource.Staff, StaffRole.Admin, "boss");
            Assert.AreEqual("alice|staff:boss", h.Unbans.Single());
            r.Run("endsessions Bob_99", CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual("Bob_99|ended by console", h.Ended.Single());
        }

        // ------------------------------------------------------------------ say, save
        [Test]
        public void Say_SendsCleanText_ToEveryone()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            r.Run("say   Double XP\u0007 this weekend!\n", CommandSource.Staff, StaffRole.Moderator, "mod1");
            Assert.AreEqual("Double XP this weekend!", h.Broadcasts.Single());
            Assert.AreEqual("Usage: say <message>", Text(r.Run("announce   ", CommandSource.Console, StaffRole.None, "")));
            r.Run("say " + new string('x', 500), CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual(ServerCommandRunner.MaxMessageChars, h.Broadcasts.Last().Length);
            StringAssert.Contains("too long", Text(r.Run("say " + new string('x', 600), CommandSource.Console, StaffRole.None, "")));
            r.Run("save-all", CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual(1, h.Saves);
        }

        // ------------------------------------------------------------------ the restart countdown
        [Test]
        public void Stop_CountsDown_WarnsOnce_ThenStoresEveryoneAndStops()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            string t = Text(r.Run("stop 65 patch 1.4.1", CommandSource.Staff, StaffRole.Admin, "boss"));
            StringAssert.StartsWith("Restart in 65 s", t);
            Assert.AreEqual("The server restarts in 1 minute 5 seconds (patch 1.4.1). Your character is stored.", h.Broadcasts.Single());
            Assert.IsTrue(r.StopPending);
            for (int ms = 0; ms <= 66_000; ms += 100)
            {
                h.Now += 100;
                r.Tick();
            }
            CollectionAssert.AreEqual(new[]
            {
                "The server restarts in 1 minute 5 seconds (patch 1.4.1). Your character is stored.",
                "The server restarts in 1 minute.", "The server restarts in 30 seconds.", "The server restarts in 10 seconds.",
                "The server restarts in 5 seconds.", "The server restarts in 4 seconds.", "The server restarts in 3 seconds.",
                "The server restarts in 2 seconds.", "The server restarts in 1 second.", "The server is restarting now.",
            }, h.Broadcasts);
            Assert.AreEqual(1, h.Saves, "everyone is stored before the stop");
            Assert.AreEqual(1, h.Shutdowns);
            Assert.AreEqual("patch 1.4.1", h.ShutdownReason);
            Assert.IsTrue(r.Stopped);
            Assert.IsFalse(r.StopPending);
            r.Tick();
            Assert.AreEqual(1, h.Shutdowns, "once");
            StringAssert.Contains("already stopping", Text(r.Run("stop 10", CommandSource.Console, StaffRole.None, "")));
        }

        [Test]
        public void ARestart_CanBeCalledOff_AndOnlyOneRunsAtATime()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            r.Run("stop", CommandSource.Console, StaffRole.None, "");
            StringAssert.Contains("(maintenance)", h.Broadcasts.Single(), "a default reason");
            StringAssert.Contains("already counting down", Text(r.Run("stop 10", CommandSource.Console, StaffRole.None, "")));
            h.Now += 20_000;
            r.Tick();
            Assert.AreEqual("The restart was called off.", Text(r.Run("cancel", CommandSource.Staff, StaffRole.Admin, "boss")));
            Assert.AreEqual("The restart was called off.", h.Broadcasts.Last());
            h.Now += 120_000;
            r.Tick();
            Assert.AreEqual(0, h.Shutdowns);
            Assert.AreEqual("No restart is counting down.", Text(r.Run("cancel", CommandSource.Console, StaffRole.None, "")));
            StringAssert.Contains("At most 3600", Text(r.Run("stop 5000", CommandSource.Console, StaffRole.None, "")));
        }

        [Test]
        public void AFrameThatSkipsSeveralMarks_SaysOneWarning()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            r.Run("stop 40s", CommandSource.Console, StaffRole.None, "");
            h.Now += 36_000; // a hitch: 4 s left, past the marks at 30, 10 and 5
            r.Tick();
            Assert.AreEqual("The server restarts in 4 seconds.", h.Broadcasts.Last());
            Assert.AreEqual(2, h.Broadcasts.Count);
        }

        [Test]
        public void StopZero_StopsNow()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            Assert.AreEqual("Stopping now.", Text(r.Run("shutdown 0 hardware swap", CommandSource.Console, StaffRole.None, "")));
            Assert.AreEqual(1, h.Saves);
            Assert.AreEqual(1, h.Shutdowns);
            Assert.AreEqual("hardware swap", h.ShutdownReason);
        }

        // ------------------------------------------------------------------ the log and the staff lists
        [Test]
        public void EveryStaffCommand_AndEveryConsoleAction_IsLogged()
        {
            var h = Host();
            var r = new ServerCommandRunner(h);
            r.Run("players", CommandSource.Console, StaffRole.None, "");
            CollectionAssert.IsEmpty(h.Logs, "looking is not logged from the console");
            r.Run("players", CommandSource.Staff, StaffRole.Moderator, "mod1");
            StringAssert.StartsWith("[Operator] staff:mod1: players ->", h.Logs.Single());
            r.Run("kick alice\nfake log line", CommandSource.Console, StaffRole.None, "");
            Assert.AreEqual(2, h.Logs.Count);
            StringAssert.DoesNotContain("\n", h.Logs.Last(), "a typed line cannot forge another log line");
        }

        [Test]
        public void TheStaffLists_ComeFromNames_CaseInsensitive_AdminWins()
        {
            var ignored = new List<string>();
            StaffList s = StaffList.From(StaffList.ParseNames("Mod1, mod2;helper\nbad name!, boss"), StaffList.ParseNames("BOSS"), ignored);
            Assert.AreEqual(StaffRole.Moderator, s.RoleOf("MOD1"));
            Assert.AreEqual(StaffRole.Moderator, s.RoleOf("helper"));
            Assert.AreEqual(StaffRole.Admin, s.RoleOf("boss"), "in both lists: admin");
            Assert.AreEqual(StaffRole.None, s.RoleOf("alice"));
            Assert.AreEqual(StaffRole.None, s.RoleOf(""));
            CollectionAssert.AreEquivalent(new[] { "name!" }, ignored, "split on spaces: 'bad' is a valid name, 'name!' is not");
            var many = Enumerable.Range(0, 100).Select(i => "user" + i).ToList();
            Assert.AreEqual(StaffList.MaxEntries, StaffList.From(many, null).Count);
            Assert.AreEqual(StaffList.MaxEntries, StaffList.ParseNames(string.Join(",", many)).Count);
        }

        [Test]
        public void TheStaffLists_AddTheEnvironmentToTheSettings()
        {
            var ignored = new List<string>();
            StaffList s = StaffList.FromText("mod1", "", "night_mod, x", "Boss", ignored);
            Assert.AreEqual(StaffRole.Moderator, s.RoleOf("mod1"), "from the settings");
            Assert.AreEqual(StaffRole.Moderator, s.RoleOf("night_mod"), "from SM_STAFF_ACCOUNTS");
            Assert.AreEqual(StaffRole.Admin, s.RoleOf("boss"), "from SM_ADMIN_ACCOUNTS");
            CollectionAssert.AreEquivalent(new[] { "x" }, ignored, "too short for an account name");
            Assert.AreEqual(0, StaffList.FromText(null, null, null, null).Count, "nothing set: nobody is staff");
        }

        // ------------------------------------------------------------------ staff commands over the network
        [Test]
        public void StaffCommandsOverTheNetwork_NeedAnEncryptedTransport_OrAnExplicitChoice()
        {
            Assert.IsNotNull(StaffCommandPolicy.Refusal(false, false, false, false), "a plain transport on a production server: refused");
            StringAssert.Contains("console", StaffCommandPolicy.Refusal(false, false, false, false), "and the staff member learns what still works");
            Assert.IsNull(StaffCommandPolicy.Refusal(true, false, false, false), "the host's own player");
            Assert.IsNull(StaffCommandPolicy.Refusal(false, true, false, false), "a transport the operator declared encrypted");
            Assert.IsNull(StaffCommandPolicy.Refusal(false, false, true, false), "the editor, or a development build started with -allowinsecuredev");
            Assert.IsNull(StaffCommandPolicy.Refusal(false, false, false, true), "the operator accepted the risk");
        }

        [Test]
        public void TheReplySentToAStaffMember_IsWholeLines_AndSaysWhenItWasCut()
        {
            Assert.AreEqual("", StaffCommandPolicy.JoinReply(null));
            Assert.AreEqual("a\nb", StaffCommandPolicy.JoinReply(new[] { "a", "b" }));
            Assert.AreEqual("a\n\nb", StaffCommandPolicy.JoinReply(new[] { "a", null, "b" }));
            var lines = Enumerable.Range(0, 400).Select(i => "  #" + i + " someone - playing Somebody, idle 12 min").ToList();
            string text = StaffCommandPolicy.JoinReply(lines);
            Assert.LessOrEqual(text.Length, StaffCommandPolicy.MaxReplyChars);
            StringAssert.EndsWith("(the rest is cut)", text);
            foreach (string line in text.Split('\n').Take(text.Split('\n').Length - 1))
                CollectionAssert.Contains(lines, line, "only whole lines");
            string exact = new string('x', 50);
            Assert.AreEqual(exact, StaffCommandPolicy.JoinReply(new[] { exact }, 50), "exactly at the limit: whole");
            Assert.AreEqual("(the rest is cut)", StaffCommandPolicy.JoinReply(new[] { exact + "y" }, 50), "one line too long: only the note");
            Assert.AreEqual("", StaffCommandPolicy.JoinReply(new[] { exact + "y" }, 10), "not even the note fits");
        }
    }
}
#endif
