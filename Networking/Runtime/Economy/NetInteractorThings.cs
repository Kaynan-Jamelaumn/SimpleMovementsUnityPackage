#if FISHNET
using System;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The player's part in the loose things of the world (<see cref="LooseThings"/> in a scene or on a networked object; a dungeon's go
    /// through its run, see <see cref="ProceduralDungeon.DungeonThings"/>). To take something a client asks the server, which checks the
    /// player and puts it into their inventory. What is gone is sent to every player in the scene, and to a player who comes near.
    /// </summary>
    public partial class NetInteractor : ILooseThingsRelay
    {
        /// <summary>
        /// Taking a thing is a press of the Interact key; besides that, a client looks once at every object with things on it that its player
        /// comes near. Coming into a room with a dozen of them asks for all within a second or two (each waits a moment of its own).
        /// </summary>
        private static readonly RpcId ThingsRpc = NetRpcGuard.Define("interact.things", burst: 16, perSecond: 8, maxPayloadBytes: InteractTargets.MaxPathLength);

        /// <summary>The most things one object can have (a bit each).</summary>
        private const int MostThingBytes = 64;

        private bool watchingThings;

        /// <summary>This machine's player: loose things send their wishes through this component.</summary>
        private void HookThings(bool on)
        {
            LooseThings.Relays.Remove(this);
            if (on)
                LooseThings.Relays.Add(this);
        }

        /// <summary>Server: this player is told about everything that is taken in their scene.</summary>
        private void WatchThings(bool on)
        {
            if (watchingThings == on)
                return;
            watchingThings = on;
            if (on)
                LooseThings.Changed += OnThingsChanged;
            else
                LooseThings.Changed -= OnThingsChanged;
        }

        bool ILooseThingsRelay.Ask(LooseThings things, PlayerInteractor by, int thing, LooseThingsRequest what)
        {
            if (!CanSend || things == null || by != interactor || ProceduralDungeon.DungeonNet.IsReplica(things) || !InteractTargets.TryMake(things, out InteractTargetRef r))
                return false;
            ServerThings(r, thing, (byte)what);
            return true;
        }

        [ServerRpc]
        private void ServerThings(InteractTargetRef target, int thing, byte what)
        {
            if (!NetRpcGuard.Enter(this, null, ThingsRpc, PathBytes(target)))
                return;
            if (interactor == null || !IsAlive || what > (byte)LooseThingsRequest.Take)
                return;
            // (An object everything was taken from is switched off: whoever comes near it is told all the same.)
            bool look = what == (byte)LooseThingsRequest.Look;
            var things = (look ? InteractTargets.Resolve(target, PlayerScene) : ResolveUsable(target)) as LooseThings;
            if (things == null || things.gameObject.scene != PlayerScene)
                return;
            if (look)
            {
                TargetThings(Owner, target, things.State());
                return;
            }
            if (things.Has(thing) && things.IsNear(thing, PlayerPosition, RangeTolerance))
                things.Take(interactor, thing);
        }

        /// <summary>Server: something was taken or has grown again. The players of its scene see it (a dungeon tells its own run).</summary>
        private void OnThingsChanged(LooseThings things, int thing)
        {
            if (!OwnerReachable || Owner.IsLocalClient || things == null || things.gameObject.scene != PlayerScene ||
                ProceduralDungeon.DungeonNet.DungeonOf(things) != null || !InteractTargets.TryMake(things, out InteractTargetRef r))
                return;
            TargetThings(Owner, r, things.State());
        }

        /// <summary>Client: what is gone from an object.</summary>
        [TargetRpc]
        private void TargetThings(NetworkConnection conn, InteractTargetRef target, byte[] gone)
        {
            if (IsServerInitialized || gone == null || gone.Length > MostThingBytes)
                return;
            var things = InteractTargets.Resolve(target, PlayerScene) as LooseThings;
            if (things != null)
                things.Apply(gone);
        }
    }
}
#endif
