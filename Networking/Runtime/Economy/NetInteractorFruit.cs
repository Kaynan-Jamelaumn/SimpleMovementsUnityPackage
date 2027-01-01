#if FISHNET
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The player's part in the fruit trees and berry bushes of the world (<see cref="FruitTree"/>). Every machine works out by
    /// itself what hangs on them, from the server's farm clock. To pick a fruit or shake a tree a client asks the server, which
    /// checks the player and puts the fruit into their inventory; what was picked is told to the players near the tree, and
    /// to a player who comes near.
    /// </summary>
    public partial class NetInteractor : IFruitTreeRelay
    {
        /// <summary>Holding the key picks some three spots a second; besides that, a client looks round every now and then.</summary>
        private static readonly RpcId FruitRpc = NetRpcGuard.Define("interact.fruit", burst: 14, perSecond: 7);

        /// <summary>A player who has walked this far looks round again (metres), or who has stood about this long (seconds).</summary>
        private const float LookAgainAfter = 25f, LookAgainSeconds = 30f;

        private bool watchingFruit;
        private Vector3 fruitLookedFrom;
        private string fruitLookedIn;
        private float fruitLookedAt = float.NegativeInfinity;

        /// <summary>How far round a player the server tells of: as far as fruit are drawn, and the way to the next look.</summary>
        private static float FruitRadius => FruitTreeSettings.Instance.drawDistance + LookAgainAfter + 5f;

        /// <summary>This machine's player: fruit trees send their wishes through this component.</summary>
        private void HookFruit(bool on)
        {
            FruitTree.Relays.Remove(this);
            fruitLookedAt = float.NegativeInfinity;
            if (on)
                FruitTree.Relays.Add(this);
        }

        /// <summary>Server: this player is told about every fruit that is picked near them.</summary>
        private void WatchFruit(bool on)
        {
            if (watchingFruit == on)
                return;
            watchingFruit = on;
            if (on)
                FruitBook.Changed += OnFruitTouched;
            else
                FruitBook.Changed -= OnFruitTouched;
        }

        /// <summary>A client's own player, every frame: asks what was picked round here before coming near enough to see it.</summary>
        private void LookForFruit()
        {
            if (!CanSend || FruitTreeDirector.Trees.Count == 0)
                return;
            Vector3 at = PlayerPosition;
            string scene = PlayerScene.name;
            float since = Time.unscaledTime - fruitLookedAt;
            if (since < 0.5f || since < LookAgainSeconds && scene == fruitLookedIn && (at - fruitLookedFrom).sqrMagnitude < LookAgainAfter * LookAgainAfter)
                return;
            fruitLookedAt = Time.unscaledTime;
            fruitLookedFrom = at;
            fruitLookedIn = scene;
            ServerLookForFruit();
        }

        [ServerRpc]
        private void ServerLookForFruit()
        {
            if (!NetRpcGuard.Enter(this, null, FruitRpc))
                return;
            Vector3 at = PlayerPosition;
            var area = new FruitMessage.Area { X = at.x, Z = at.z, Radius = FruitRadius };
            var trees = new List<FruitMessage.Tree>();
            FruitBook.ReadArea(PlayerScene.name, area, trees);
            foreach (byte[] message in FruitMessage.Pack(FarmClock.Now, trees, area))
                TargetFruit(Owner, message);
        }

        bool IFruitTreeRelay.Ask(FruitTree tree, PlayerInteractor by, int spot, FruitTreeRequest what)
        {
            if (!CanSend || tree == null || by != interactor || tree.gameObject.scene != PlayerScene)
                return false;
            FruitPlace place = tree.Place;
            ServerFruit(place.X, place.Z, (byte)place.Fruit, spot, (byte)what);
            return true;
        }

        [ServerRpc]
        private void ServerFruit(int x, int z, byte fruit, int spot, byte what)
        {
            if (!NetRpcGuard.Enter(this, null, FruitRpc))
                return;
            if (interactor == null || !IsAlive || what > (byte)FruitTreeRequest.Shake)
                return;
            FruitTree tree = FruitTreeDirector.Find(new FruitPlace(PlayerScene.name, x, z, (TreeFruit)fruit));
            if (tree == null || tree.gameObject.scene != PlayerScene)
                return;
            bool done;
            if (what == (byte)FruitTreeRequest.Shake)
                done = tree.IsAtStem(PlayerPosition, RangeTolerance) && tree.Shake(interactor);
            else
                done = tree.IsNear(spot, PlayerPosition, RangeTolerance) && tree.Pick(interactor, spot);
            // Somebody else was quicker, or the bag is full: the client sees the tree as it is.
            if (!done)
                TellFruit(tree.Place);
        }

        /// <summary>Server: something was picked or shaken. The players near it see it.</summary>
        private void OnFruitTouched(FruitPlace place)
        {
            if (!OwnerReachable || Owner.IsLocalClient || place.Scene != PlayerScene.name)
                return;
            Vector3 at = PlayerPosition;
            if (new FruitMessage.Area { X = at.x, Z = at.z, Radius = FruitRadius }.Holds(place))
                TellFruit(place);
        }

        private void TellFruit(in FruitPlace place)
        {
            var marks = new List<FruitMark>();
            FruitBook.Read(place, marks);
            foreach (byte[] message in FruitMessage.Pack(FarmClock.Now, new[] { new FruitMessage.Tree { Place = place, Marks = marks } }))
                TargetFruit(Owner, message);
        }

        /// <summary>Client: what was done to the fruit round here.</summary>
        [TargetRpc]
        private void TargetFruit(NetworkConnection conn, byte[] message)
        {
            if (!IsServerInitialized)
                FruitMessage.Apply(message, PlayerScene.name);
        }
    }
}
#endif
