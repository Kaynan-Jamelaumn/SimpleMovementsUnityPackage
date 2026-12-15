#if FISHNET
using FishNet.Connection;
using FishNet.Object;
using FishNet.Observing;
using GameNet.Security;
using HubWorld;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Interest management for the hub world (Fish-Net observer condition): a client sees an object only when it is in
    /// the object's scene - the City, the World or its own dungeon instance - and, out in the open World, only within
    /// <see cref="worldDistance"/> of one of its objects. A client always sees what it owns. Set as the default
    /// condition of the ObserverManager (the network setup menu creates the asset).
    /// <para>First of all comes the LOGIN GATE (<see cref="ObserverGate"/>): a connection that has not logged in observes the login relay and nothing else. The global relays ("Network World", a scene object
    /// of the Bootstrap scene, which is no realm) are observed by every connection that has logged in. That only holds for objects that FOLLOW this condition: an object whose NetworkObserver ignores the manager is
    /// seen by everybody, which is right for the login relay and for nothing else.</para>
    /// </summary>
    [CreateAssetMenu(menuName = "SimpleMovements/Network/Realm Observer Condition", fileName = "RealmObserverCondition")]
    public class RealmObserverCondition : ObserverCondition
    {
        /// <summary>The farthest the World distance may be set (metres).</summary>
        public const float MaxWorldDistance = 200f;
        /// <summary>The largest hide margin (a fraction).</summary>
        public const float MaxHideMargin = 0.5f;
        /// <summary>
        /// The farthest an object can be from a client that still observes it (the World distance plus the margin). A relay that answers "may I see this?" for itself - the carcass of a mob, a field - sizes its range
        /// from this, which is why the two settings below have an upper limit.
        /// </summary>
        public const float MaxObservedDistance = MaxWorldDistance * (1f + MaxHideMargin);

        [Tooltip("Out in the World, objects farther than this from all of a client's objects are hidden from it (metres). At most 200: the relays that answer for what a client watches (carcasses) are sized for it.")]
        [Range(10f, MaxWorldDistance)] public float worldDistance = 140f;

        [Tooltip("Extra distance before an object already seen is hidden again (avoids flicker at the edge), as a fraction.")]
        [Range(0f, MaxHideMargin)] public float hideMargin = 0.1f;

        [Tooltip("Apply the distance limit in dungeon instances too (they are small: usually off).")]
        public bool distanceInDungeons;

        [Tooltip("Apply the distance limit in the City too (usually off: the city is small and everyone meets there).")]
        public bool distanceInCity;

        public override bool ConditionMet(NetworkConnection connection, bool currentlyAdded, out bool notProcessed)
        {
            notProcessed = false;
            NetworkObject nob = NetworkObject;
            if (nob == null || connection == null)
                return false;
            UnityEngine.SceneManagement.Scene scene = nob.gameObject.scene;

            // A connection that has not logged in observes the login relay and nothing else (no player, no NPC, no name, no position of anybody, no global relay); one that has sees the global relays and what it owns.
            switch (ObserverGate.Decide(PersistenceHooks.MayEnterWorld(connection.ClientId), nob.Owner == connection, IsLoginRelay(nob), IsGlobalObject(nob, scene)))
            {
                case ObserverGate.Verdict.Show:
                    return true;
                case ObserverGate.Verdict.Hide:
                    return false;
            }

            if (!connection.Scenes.Contains(scene))
                return false;
            if (!UsesDistance(scene) || nob.GetComponent<NetDungeonRun>() != null)
                return true;

            float max = worldDistance * (currentlyAdded ? 1f + hideMargin : 1f);
            float sqr = max * max;
            Vector3 position = nob.transform.position;
            foreach (NetworkObject own in connection.Objects)
            {
                if (own == null || own.gameObject.scene != scene)
                    continue;
                if ((own.transform.position - position).sqrMagnitude <= sqr)
                    return true;
            }
            return false;
        }

        private static bool IsLoginRelay(NetworkObject nob) => NetLogin.Instance != null && NetLogin.Instance.IsRelayObject(nob);

        /// <summary>A scene object of a scene that is no realm - the Bootstrap scene's "Network World" with the global relays: every connection that has logged in observes it, wherever it is.</summary>
        private static bool IsGlobalObject(NetworkObject nob, UnityEngine.SceneManagement.Scene scene) =>
            nob.IsSceneObject && RealmScene.ForScene(scene) == null && ProceduralDungeon.DungeonScenes.Find(scene) == null;

        private bool UsesDistance(UnityEngine.SceneManagement.Scene scene)
        {
            RealmScene realm = RealmScene.ForScene(scene);
            if (realm != null)
                return realm.realm == RealmKind.World || (realm.realm == RealmKind.City && distanceInCity);
            return distanceInDungeons && ProceduralDungeon.DungeonScenes.Find(scene) != null;
        }

        public override ObserverConditionType GetConditionType() => ObserverConditionType.Timed;
    }
}
#endif
