using System;
using System.Collections.Generic;

namespace HubWorld
{
    /// <summary>
    /// Small integer ids for players, used by the <see cref="DuelBook"/> and anything else that refers to a player by
    /// number. Unity's instance ids are not used (<c>Object.GetInstanceID</c> is obsolete in recent Unity versions).
    /// </summary>
    /// <remarks>
    /// When the game runs networked, <see cref="NetworkIdResolver"/> returns the id of the player's network object
    /// (plus one), which is the same on the server and every client, so an id sent over the network names the same
    /// player everywhere. Without it (or for objects that are not networked) ids come from a local counter that starts
    /// far above any network id, so the two never collide. Ids are never 0 or negative.
    /// </remarks>
    public static class PlayerIds
    {
        /// <summary>First id handed out by the local counter (network ids stay below it).</summary>
        public const int LocalIdBase = 1 << 20;

        /// <summary>
        /// Set by the networking layer: the network id of an entity (a positive number, the same on every machine), or 0
        /// when the entity is not networked.
        /// </summary>
        public static Func<CombatEntity, int> NetworkIdResolver;

        private static readonly Dictionary<CombatEntity, int> ids = new Dictionary<CombatEntity, int>(ReferenceComparer<CombatEntity>.Instance);
        private static readonly Dictionary<int, CombatEntity> entities = new Dictionary<int, CombatEntity>();
        private static int nextLocal = LocalIdBase;
        // The players were last looked through in this frame, when there were this many: a second miss in the same frame costs nothing (see Find).
        private static int scannedFrame = -1;
        private static int scannedCount = -1;
        // Entities that were destroyed are dropped when the networking layer says a player left (Forget) and, as a net under that, whenever the table has doubled since the last sweep: a server that
        // runs for months while players come and go holds the ids of the players that are there, not of every one that ever was.
        private const int SweepFloor = 64;
        private static int sweepAt = SweepFloor;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ids.Clear();
            entities.Clear();
            nextLocal = LocalIdBase;
            NetworkIdResolver = null;
            scannedFrame = -1;
            scannedCount = -1;
            sweepAt = SweepFloor;
        }

        /// <summary>The id of <paramref name="entity"/> (0 for null).</summary>
        public static int Of(CombatEntity entity)
        {
            if (entity is null)
                return 0;
            int net = NetworkIdResolver != null ? NetworkIdResolver(entity) : 0;
            if (ids.TryGetValue(entity, out int id))
            {
                if (net <= 0 || net == id)
                    return id;
                entities.Remove(id); // the entity became networked after it was first seen
            }
            id = net > 0 ? net : nextLocal++;
            // Fish-Net hands an object id out again after its object is gone: the entity that held it is dead, and its row must not outlive the id
            if (entities.TryGetValue(id, out CombatEntity previous) && !ReferenceEquals(previous, entity))
                ids.Remove(previous);
            ids[entity] = id;
            entities[id] = entity;
            if (ids.Count >= sweepAt)
                Sweep();
            return id;
        }

        /// <summary>An entity is leaving for good (its player object is being destroyed): its id and the row behind it are released.</summary>
        public static void Forget(CombatEntity entity)
        {
            if (entity is null)
                return;
            if (ids.TryGetValue(entity, out int id))
            {
                ids.Remove(entity);
                if (entities.TryGetValue(id, out CombatEntity held) && ReferenceEquals(held, entity))
                    entities.Remove(id);
            }
        }

        // Drops every row whose entity was destroyed, then waits until the table has doubled before looking again.
        private static void Sweep()
        {
            List<CombatEntity> gone = null;
            foreach (KeyValuePair<CombatEntity, int> row in ids)
                if (row.Key == null) // Unity's null: destroyed
                    (gone ?? (gone = new List<CombatEntity>())).Add(row.Key);
            if (gone != null)
                foreach (CombatEntity e in gone)
                {
                    if (ids.TryGetValue(e, out int id) && entities.TryGetValue(id, out CombatEntity held) && ReferenceEquals(held, e))
                        entities.Remove(id);
                    ids.Remove(e);
                }
            sweepAt = Math.Max(SweepFloor, ids.Count * 2);
        }

        /// <summary>The live entity behind <paramref name="id"/>, or null.</summary>
        public static CombatEntity Find(int id)
        {
            if (id <= 0)
                return null;
            if (entities.TryGetValue(id, out CombatEntity e))
            {
                if (e != null)
                    return e;
                entities.Remove(id);
                ids.Remove(e);
            }
            // Not seen on this machine yet (a networked player known only by its id): look among the players. An id that comes over the network is a CLIENT's word, and a
            // modified client can send any number as often as it likes: so the players are looked through at most ONCE per frame (and while the number of players stays the
            // same), every one of them is remembered by Of(), and every further miss in that frame is a dictionary lookup and nothing more.
            IReadOnlyList<CombatEntity> players = CombatEntity.Players;
            int frame = UnityEngine.Time.frameCount;
            if (frame == scannedFrame && players.Count == scannedCount)
                return null;
            scannedFrame = frame;
            scannedCount = players.Count;
            CombatEntity found = null;
            for (int i = 0; i < players.Count; i++)
            {
                CombatEntity p = players[i];
                if (p != null && Of(p) == id)
                    found = p;
            }
            return found;
        }

        /// <summary>Is <paramref name="entity"/> the player named by <paramref name="id"/>?</summary>
        public static bool Is(CombatEntity entity, int id) => entity != null && id > 0 && Of(entity) == id;
    }
}
