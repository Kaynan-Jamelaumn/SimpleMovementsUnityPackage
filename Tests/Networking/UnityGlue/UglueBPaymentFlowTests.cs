#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The ORDER of money between a purse (a character's record, on a real session layer with a flaky database) and a book that lives in a file of its own (written by a background writer at ANY moment, which the test
    /// plays as an adversary). Whatever instant the process dies at, purse (as stored) + books (as on disk) must never exceed what there was, and may fall short only by the payment that was in flight.
    /// </summary>
    public class PaymentFlowTests
    {
        private const int Initial = 100;

        private ManualClock clock;
        private ICharacterDatabase db;
        private FlakyDatabase flaky;
        private SessionManager sm;
        private LiveCharacter session;
        private string characterId;

        // the world outside the character record
        private long purseMemory;
        private long booksMemory;
        private long booksDurable;
        private readonly List<string> violations = new List<string>();
        private long min, max;

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            db = LocalFileDatabase.OpenInMemory();
            flaky = new FlakyDatabase(db);
            AccountRecord account = db.CreateAccount("pay", "hash", clock.NowMs).Value;
            characterId = db.CreateCharacter(account.Id, "Payer", new Dictionary<string, string> { { "wallet", "0" }, { "card", "Payer" } }, 0, clock.NowMs).Value.Id;
            sm = new SessionManager(flaky, "srv", clock, new PersistenceOptions());
            session = sm.Open(account.Id, characterId, RealmIds.City).Session;
            violations.Clear();
        }

        [TearDown]
        public void TearDown() => db.Dispose();

        private long StoredPurse => long.Parse(db.GetCharacter(characterId).Section("wallet"), CultureInfo.InvariantCulture);

        /// <summary>The books' background writer at its worst: it writes whatever the books are in memory, at this very moment.</summary>
        private void BackgroundWrite() => booksDurable = booksMemory;

        /// <summary>The process dies NOW: what is stored for the purse and what is on disk for the books must add up to no more than there was, and to no less than there was minus what was in flight.</summary>
        private void CrashPoint(string when)
        {
            BackgroundWrite();
            long total = StoredPurse + booksDurable;
            if (total > max || total < min)
                violations.Add($"{when}: stored purse {StoredPurse} + books on disk {booksDurable} = {total}, allowed {min}..{max}");
        }

        private void Store(long purse, long escrowed, Action release, Action revert, out ValueMoveStatus status)
        {
            ValueMoveResult r = ValueMove.Run(sm, new[] { new SessionManager.Part { Session = session, Sections = new Dictionary<string, string> { { "wallet", purse.ToString(CultureInfo.InvariantCulture) } } } }, escrowed, release, revert);
            status = r.Status;
        }

        private void Fault(string on, FlakyDatabase.Fault fault)
        {
            flaky.Decide = op => { CrashPoint("during " + op); return op == on ? fault : FlakyDatabase.Fault.None; };
        }

        // ------------------------------------------------------------------ purse -> books
        private string lateAnswer;

        private string Deposit(long amount, out string unusedLate)
        {
            unusedLate = null;
            // the money has left the purse in memory (the caller's Take)
            purseMemory -= amount;
            string answer = PaymentFlow.PurseToBooks<string>(amount,
                commit: (release, revert) => { Store(purseMemory, amount, release, revert, out ValueMoveStatus status); return status; },
                book: () => { CrashPoint("before the books change"); booksMemory += amount; CrashPoint("after the books change"); return null; },
                refund: () => purseMemory += amount,
                settle: BackgroundWrite,
                ok: () => "ok", fail: why => "fail", pending: () => "pending", late: a => lateAnswer = a);
            return answer;
        }

        private void StartDeposit(long amount)
        {
            // the purse holds Initial - amount on disk... no: it holds Initial, and the books hold 0
            db.GetCharacter(characterId); // (touch)
            purseMemory = Initial;
            booksMemory = booksDurable = 0;
            min = Initial - amount;
            max = Initial;
            Store(Initial, 0, () => { }, () => { }, out _); // the purse starts at Initial on disk
            Assert.AreEqual(Initial, StoredPurse);
        }

        [Test]
        public void ADepositThatIsStored_ChangesTheBooksOnlyAfterTheAcknowledgement_AndAdds_Up()
        {
            StartDeposit(30);
            Fault("SaveMany", FlakyDatabase.Fault.None);
            string answer = Deposit(30, out _);
            Assert.AreEqual("ok", answer);
            CrashPoint("at the end");
            Assert.AreEqual(Initial - 30, StoredPurse);
            Assert.AreEqual(30, booksDurable);
            Assert.AreEqual(Initial, StoredPurse + booksDurable);
            CollectionAssert.IsEmpty(violations);
        }

        [Test]
        public void ADepositThatIsCertainlyNotStored_IsRefunded_AndTheBooksNeverChange()
        {
            StartDeposit(30);
            Fault("SaveMany", FlakyDatabase.Fault.Before);
            string answer = Deposit(30, out _);
            Assert.AreEqual("fail", answer);
            Assert.AreEqual(Initial, purseMemory, "the purse got its money back in memory");
            Assert.AreEqual(0, booksMemory, "the books never changed");
            CrashPoint("at the end");
            Assert.AreEqual(Initial, StoredPurse + booksDurable);
            CollectionAssert.IsEmpty(violations);
        }

        [Test]
        public void ADepositWhoseAnswerIsLost_WaitsInEscrow_AndTheBooksChangeOnlyWhenItIsFoundStored()
        {
            StartDeposit(30);
            Fault("SaveMany", FlakyDatabase.Fault.After); // it WAS stored, the answer is lost
            string answer = Deposit(30, out _);
            flaky.Decide = op => { CrashPoint("during " + op); return FlakyDatabase.Fault.None; };
            Assert.AreEqual("pending", answer);
            Assert.AreEqual(0, booksMemory, "nothing is released while the outcome is unknown");
            CrashPoint("while pending");
            Assert.AreEqual(Initial - 30, StoredPurse, "the commit is there");
            Assert.IsNotNull(ValueMoveGuard.Check(sm, session), "no further value move meanwhile");
            sm.Pump();
            CrashPoint("after the pump");
            Assert.AreEqual("ok", lateAnswer, "the player is told when the move is settled");
            Assert.AreEqual(30, booksMemory);
            Assert.AreEqual(Initial, StoredPurse + booksDurable);
            sm.Pump();
            Assert.AreEqual(30, booksMemory, "once");
            CollectionAssert.IsEmpty(violations);
        }

        [Test]
        public void ADepositWhoseBooksRefuse_GivesTheMoneyBack_AfterTheCommit()
        {
            StartDeposit(30);
            Fault("SaveMany", FlakyDatabase.Fault.None);
            purseMemory -= 30;
            string late = null;
            string answer = PaymentFlow.PurseToBooks<string>(30,
                commit: (release, revert) => { Store(purseMemory, 30, release, revert, out ValueMoveStatus st); return st; },
                book: () => "the room was taken meanwhile", refund: () => purseMemory += 30, settle: BackgroundWrite,
                ok: () => "ok", fail: why => "fail:" + why, pending: () => "pending", late: a => late = a);
            Assert.AreEqual("fail:the room was taken meanwhile", answer);
            Assert.AreEqual(Initial, purseMemory);
            Assert.AreEqual(Initial - 30, StoredPurse, "the stored purse is short until the next save stores the refund: a loss window, never a duplicate");
            Store(purseMemory, 0, () => { }, () => { }, out _); // the next save
            Assert.AreEqual(Initial, StoredPurse);
        }

        [Test]
        public void ABookThatThrows_IsAnAnswerNotACrash_AndTheMoneyComesBack()
        {
            StartDeposit(30);
            Fault("SaveMany", FlakyDatabase.Fault.None);
            purseMemory -= 30;
            int refunds = 0;
            string answer = PaymentFlow.PurseToBooks<string>(30,
                commit: (release, revert) => { Store(purseMemory, 30, release, revert, out ValueMoveStatus st); return st; },
                book: () => throw new InvalidOperationException("bug"), refund: () => refunds++, settle: BackgroundWrite,
                ok: () => "ok", fail: why => "fail", pending: () => "pending", late: null);
            Assert.AreEqual("fail", answer);
            Assert.AreEqual(1, refunds);
        }

        [Test]
        public void WithoutADatabase_ItIsTheOldSequence_BookThenSettle()
        {
            var order = new List<string>();
            string answer = PaymentFlow.PurseToBooks<string>(30,
                commit: (release, revert) => { order.Add("commit"); release(); return ValueMoveStatus.Committed; }, // (what PersistenceHooks does with no database: release at once)
                book: () => { order.Add("book"); return null; }, refund: () => order.Add("refund"), settle: () => order.Add("settle"),
                ok: () => "ok", fail: why => "fail", pending: () => "pending", late: null);
            Assert.AreEqual("ok", answer);
            CollectionAssert.AreEqual(new[] { "commit", "book", "settle" }, order);
            order.Clear();
            Assert.AreEqual("ok", PaymentFlow.PurseToBooks<string>(0, (r, v) => { order.Add("never"); return ValueMoveStatus.Committed; }, () => { order.Add("book"); return null; }, () => order.Add("refund"), () => order.Add("settle"),
                () => "ok", why => "fail", () => "pending", null));
            CollectionAssert.AreEqual(new[] { "book", "settle" }, order, "a free request has nothing to store first");
        }

        /// <summary>The ORDER this replaces: the books change first, the purse later. The adversary wins: the test above would catch it.</summary>
        [Test]
        public void TheWrongOrder_BooksFirst_CanDuplicateMoney_SoTheTestsWouldNoticeIt()
        {
            StartDeposit(30);
            Fault("SaveMany", FlakyDatabase.Fault.Before); // the purse's commit fails
            purseMemory -= 30;
            booksMemory += 30;      // wrong: the books change before the commit is known
            BackgroundWrite();      // and are written
            Store(purseMemory, 30, () => { }, () => purseMemory += 30, out _);
            Assert.AreEqual(Initial, StoredPurse, "the purse never lost the money");
            Assert.AreEqual(30, booksDurable, "but the books have it too");
            Assert.Greater(StoredPurse + booksDurable, max, "that is the duplication the right order prevents");
        }

        // ------------------------------------------------------------------ books -> purse
        private void StartWithdraw(long amount)
        {
            // the purse holds Initial - amount on disk, the books hold amount on disk
            purseMemory = Initial - amount;
            booksMemory = booksDurable = amount;
            min = Initial - amount;
            max = Initial;
            Store(purseMemory, 0, () => { }, () => { }, out _);
            // (the move) the books give it up and the purse holds it, in memory
            booksMemory -= amount;
            purseMemory += amount;
        }

        private string Withdraw(long amount, bool disk, bool managed = true)
        {
            return PaymentFlow.BooksToPurse<string>(managed,
                booksDurable: () => { CrashPoint("before the books are written"); if (!disk) return false; booksDurable = booksMemory; CrashPoint("after the books are written"); return true; },
                undo: () => { purseMemory -= amount; booksMemory += amount; },
                storeCharacter: () => { Store(purseMemory, amount, () => { }, () => { }, out ValueMoveStatus st); return st; },
                legacy: () => { },
                ok: () => "ok", fail: why => "fail");
        }

        [Test]
        public void AWithdrawal_WritesTheBooksFirst_ThenTheCharacter_AndAddsUpAtEveryInstant()
        {
            StartWithdraw(30);
            Fault("SaveMany", FlakyDatabase.Fault.None);
            Assert.AreEqual("ok", Withdraw(30, disk: true));
            CrashPoint("at the end");
            Assert.AreEqual(Initial, StoredPurse);
            Assert.AreEqual(0, booksDurable);
            CollectionAssert.IsEmpty(violations);
        }

        [Test]
        public void AWithdrawal_WhoseBooksCannotBeWritten_IsUndoneInMemory_AndNothingWasStored()
        {
            StartWithdraw(30);
            Fault("SaveMany", FlakyDatabase.Fault.None);
            Assert.AreEqual("fail", Withdraw(30, disk: false));
            Assert.AreEqual(Initial - 30, purseMemory, "the purse is as it was");
            Assert.AreEqual(30, booksMemory, "and so are the books");
            CrashPoint("at the end");
            Assert.AreEqual(Initial - 30, StoredPurse);
            Assert.AreEqual(30, booksDurable);
            CollectionAssert.IsEmpty(violations);
        }

        [TestCase(FlakyDatabase.Fault.Before)]
        [TestCase(FlakyDatabase.Fault.After)]
        public void AWithdrawal_WhoseCharacterCommitFails_IsNotUndone_TheBooksAreFinal_AndTheSaveIsRetried(FlakyDatabase.Fault fault)
        {
            StartWithdraw(30);
            Fault("SaveMany", fault);
            Assert.AreEqual("ok", Withdraw(30, disk: true), "the books gave the money up for good: the character keeps it");
            flaky.Decide = op => { CrashPoint("during " + op); return FlakyDatabase.Fault.None; };
            Assert.AreEqual(Initial, purseMemory);
            CrashPoint("right after");
            // the character's own save retries (here: the pump settles an unknown commit, then an ordinary save stores the purse)
            sm.Pump();
            clock.Advance(3000);
            sm.Pump();
            Store(purseMemory, 0, () => { }, () => { }, out ValueMoveStatus status);
            Assert.AreEqual(ValueMoveStatus.Committed, status);
            CrashPoint("after the retry");
            Assert.AreEqual(Initial, StoredPurse + booksDurable);
            CollectionAssert.IsEmpty(violations);
        }

        [Test]
        public void TheWrongOrderForAWithdrawal_CharacterFirst_CanDuplicate()
        {
            StartWithdraw(30);
            Store(purseMemory, 30, () => { }, () => { }, out _); // wrong: the character with the money is stored while the books still say they hold it on disk
            Assert.AreEqual(Initial, StoredPurse);
            Assert.AreEqual(30, booksDurable);
            Assert.Greater(StoredPurse + booksDurable, max, "a crash here leaves the money in both places");
        }

        [Test]
        public void WithoutADatabase_AWithdrawalIsTheOldSequence()
        {
            var order = new List<string>();
            string a = PaymentFlow.BooksToPurse<string>(false, () => { order.Add("durable"); return true; }, () => order.Add("undo"), () => { order.Add("store"); return ValueMoveStatus.Committed; }, () => order.Add("legacy"), () => "ok", why => "fail");
            Assert.AreEqual("ok", a);
            CollectionAssert.AreEqual(new[] { "legacy" }, order);
        }
    }
}
#endif
