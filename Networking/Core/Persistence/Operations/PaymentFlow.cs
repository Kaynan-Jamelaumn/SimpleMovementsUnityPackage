using System;

namespace GameNet.Persistence
{
    /// <summary>
    /// The ORDER in which money moves between a character's purse and a book that lives outside the character record (the housing books, the animals' book), decided in pure code so that it can be tested against the real session
    /// layer. The Unity call sites supply the effects as delegates; nothing here knows what a purse or a book is.
    /// <para><b>Purse to books</b> (<see cref="PurseToBooks{T}"/>): the money has left the purse in memory. The CHARACTER is stored first; the books change (and are written) only after that commit is acknowledged. A commit that is certainly not
    /// stored refunds the purse and changes no book; one whose answer is missing leaves the money in escrow and the same decision is made when the session layer finds out. A crash after the character commit and before the books
    /// change loses the payment; a crash before it loses nothing: the money can never be in both.</para>
    /// <para><b>Books to purse</b> (<see cref="BooksToPurse{T}"/>): the books have given the money up in memory and the purse holds it. The BOOKS are made durable first; only then is the character stored, and a failure to store it is not undone
    /// (the books are final: the character keeps what it holds and its save is retried). A crash between the two writes loses the money; the other order would leave it in both places.</para>
    /// Without a character database (<c>commit</c> runs the release at once, <c>managed</c> is false) both reduce to the sequence the game always had.
    /// </summary>
    public static class PaymentFlow
    {
        /// <param name="amount">The money that left the purse (0 or less: nothing to store first).</param>
        /// <param name="commit">Stores the character and acts on the outcome: <c>commit(release, revert)</c> runs <c>release</c> after an acknowledgement, <c>revert</c> after a refusal, and neither (yet) when the answer is missing.</param>
        /// <param name="book">Changes the books (and says so by returning null) or says why it cannot.</param>
        /// <param name="refund">Gives the money back to the purse in memory.</param>
        /// <param name="settle">The plain "save" that follows a change of the books and the purse (what the game did before databases).</param>
        /// <param name="late">Called with the answer of a request whose commit was not known when the call returned (the player is told then).</param>
        public static T PurseToBooks<T>(long amount, Func<Action, Action, ValueMoveStatus> commit, Func<string> book, Action refund, Action settle,
            Func<T> ok, Func<string, T> fail, Func<T> pending, Action<T> late)
        {
            if (amount <= 0)
            {
                string free = book();
                if (free != null)
                    return fail(free);
                settle();
                return ok();
            }
            T answer = default;
            bool answered = false, returned = false;
            void Finish(T result)
            {
                answer = result;
                answered = true;
                if (returned && late != null)
                    late(result);
            }
            Action release = () =>
            {
                string why;
                try
                {
                    why = book();
                }
                catch (Exception)
                {
                    why = "That could not be done.";
                }
                if (why != null)
                {
                    refund(); // the stored purse is short by the payment: the next save stores the refund (in memory it is back at once)
                    Finish(fail(why));
                    return;
                }
                settle();
                Finish(ok());
            };
            Action revert = () =>
            {
                refund();
                Finish(fail("Your payment could not be saved: nothing was charged. Try again in a moment."));
            };
            commit(release, revert);
            returned = true;
            return answered ? answer : pending();
        }

        /// <param name="managed">A character database is running: the order below is enforced. False: <paramref name="legacy"/> only.</param>
        /// <param name="booksDurable">Writes the books to the disk NOW; true = they are there.</param>
        /// <param name="undo">Undoes the move in memory (the purse and the books) when the books could not be written: nothing is durable anywhere yet.</param>
        /// <param name="storeCharacter">Stores the character; its outcome is not acted on (a late or failed commit is retried by the character's own save).</param>
        /// <param name="legacy">The sequence the game had without a database.</param>
        public static T BooksToPurse<T>(bool managed, Func<bool> booksDurable, Action undo, Func<ValueMoveStatus> storeCharacter, Action legacy,
            Func<T> ok, Func<string, T> fail)
        {
            if (!managed)
            {
                legacy();
                return ok();
            }
            if (!booksDurable())
            {
                undo();
                return fail("The housing office could not write its books just now: nothing was moved. Try again in a moment.");
            }
            storeCharacter();
            return ok();
        }
    }
}
