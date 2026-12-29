#if FISHNET
using System;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The player's part in the world's book shelves (<see cref="BookShelf"/> in a scene or on a networked object; a dungeon's shelves
    /// go through its run, see <see cref="ProceduralDungeon.DungeonBooks"/>). A client reads a book at once and tells the server; to
    /// take one it asks the server, which checks the player and puts the book into their inventory. Which books are gone is sent to every
    /// player in the shelf's scene, and to a player who comes near a shelf.
    /// </summary>
    public partial class NetInteractor : IBookShelfRelay
    {
        /// <summary>
        /// A book read or taken is a tap or a completed hold of the Interact key; besides that, a client looks once at every shelf its
        /// player comes near. Walking into a library with a dozen shelves asks for all of them within a second or two (a shelf waits a
        /// moment of its own before it asks), so sixteen at once and eight a second.
        /// </summary>
        private static readonly RpcId ShelfRpc = NetRpcGuard.Define("interact.shelf", burst: 16, perSecond: 8, maxPayloadBytes: InteractTargets.MaxPathLength);

        private bool watchingShelves;

        /// <summary>This machine's player: shelves send their wishes through this component.</summary>
        private void HookShelves(bool on)
        {
            BookShelf.Relays.Remove(this);
            if (on)
                BookShelf.Relays.Add(this);
        }

        /// <summary>Server: this player is told about every book that is taken in their scene.</summary>
        private void WatchShelves(bool on)
        {
            if (watchingShelves == on)
                return;
            watchingShelves = on;
            if (on)
                BookShelf.Changed += OnShelfChanged;
            else
                BookShelf.Changed -= OnShelfChanged;
        }

        bool IBookShelfRelay.Ask(BookShelf shelf, PlayerInteractor by, int book, BookShelfRequest what)
        {
            if (!CanSend || shelf == null || by != interactor || ProceduralDungeon.DungeonNet.IsReplica(shelf) || !InteractTargets.TryMake(shelf, out InteractTargetRef r))
                return false;
            ServerShelf(r, book, (byte)what);
            return true;
        }

        [ServerRpc]
        private void ServerShelf(InteractTargetRef target, int book, byte what)
        {
            if (!NetRpcGuard.Enter(this, null, ShelfRpc, PathBytes(target)))
                return;
            if (interactor == null || !IsAlive || what > (byte)BookShelfRequest.Take)
                return;
            var shelf = ResolveUsable(target) as BookShelf;
            if (shelf == null)
                return;
            if (what == (byte)BookShelfRequest.Look)
            {
                TargetShelf(Owner, target, shelf.State());
                return;
            }
            if (!shelf.Has(book) || !shelf.IsNear(PlayerPosition, RangeTolerance))
                return;
            shelf.Answer(interactor, book, (BookShelfRequest)what);
        }

        /// <summary>Server: a book was taken or put back. The players of the shelf's scene see it (a dungeon tells its own run).</summary>
        private void OnShelfChanged(BookShelf shelf, int book)
        {
            if (!OwnerReachable || Owner.IsLocalClient || shelf == null || shelf.gameObject.scene != PlayerScene ||
                ProceduralDungeon.DungeonNet.DungeonOf(shelf) != null || !InteractTargets.TryMake(shelf, out InteractTargetRef r))
                return;
            TargetShelf(Owner, r, shelf.State());
        }

        /// <summary>Client: the books that are gone from a shelf.</summary>
        [TargetRpc]
        private void TargetShelf(NetworkConnection conn, InteractTargetRef target, byte[] gone)
        {
            if (IsServerInitialized || gone == null || gone.Length > BookShelfLayout.Most)
                return;
            var shelf = InteractTargets.Resolve(target, PlayerScene) as BookShelf;
            if (shelf != null)
                shelf.Apply(gone);
        }
    }
}
#endif
