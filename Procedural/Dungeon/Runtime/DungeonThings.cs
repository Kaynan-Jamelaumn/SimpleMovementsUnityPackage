using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The loose things of one dungeon object - the mugs on a table, the bottles of a rack, a bed of herbs: what they are comes from the
    /// dungeon's seed, so every player finds the same. In a network session it also tells the players what was taken and carries a
    /// client's wish to take something to the server. The dungeon's builder adds it.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class DungeonThings : MonoBehaviour, IDungeonNetThings, IDungeonNetChoice
    {
        private LooseThings[] holders = Array.Empty<LooseThings>();

        /// <summary>The parts of the object with things on them; a choice sent over the network names one by its number here.</summary>
        public IReadOnlyList<LooseThings> Holders => holders;

        /// <summary>
        /// Makes what lies on <paramref name="go"/> ready to be taken, or the object itself where its entry says so (<paramref name="taking"/>).
        /// <paramref name="seed"/> decides what is in jars and bottles. Null when there is nothing to take.
        /// </summary>
        public static DungeonThings Fill(GameObject go, uint seed, DungeonThingSettings how = null, PropTaking taking = null, float? growsBackSeconds = null)
        {
            if (go == null)
                return null;
            LooseThings[] found = go.GetComponentsInChildren<LooseThings>(true);
            PropTake take = taking != null ? taking.take : PropTake.WhatLiesOnIt;
            if (take != PropTake.WhatLiesOnIt)
                foreach (LooseThings things in found)
                    things.Setup(1, false, false);
            if (take == PropTake.TheWholeProp)
                found = new[] { Whole(go, seed, taking) };
            else if (take == PropTake.Nothing)
                return null;
            if (found.Length == 0 || found[0] == null)
                return null;
            var all = go.GetComponent<DungeonThings>();
            if (all == null)
                all = go.AddComponent<DungeonThings>();
            all.holders = found;
            float back = growsBackSeconds ?? (how != null ? how.growsBackMinutes * 60f : 0f);
            for (int i = 0; i < found.Length; i++)
            {
                uint own = found[i].FixedSeed != 0 && take == PropTake.WhatLiesOnIt && !found[i].WasSetUp ? unchecked((uint)found[i].FixedSeed) : BookDice.Mix(seed, (uint)i + 0x7468u) | 1u;
                found[i].Setup(unchecked((int)own), how == null || how.canBeTaken, how == null || how.canBeGathered, how != null ? how.there : 1f, how != null ? how.coins : 1f,
                    back > 0f ? back : (float?)null);
            }
            return all;
        }

        /// <summary>The object itself is what one takes.</summary>
        private static LooseThings Whole(GameObject go, uint seed, PropTaking taking)
        {
            var dice = new BookDice(seed, 0x57686F6Cu);
            if (!Goods.Choose(new LooseThing { finds = taking.finds }, null, dice.Next(), out string what, out ItemSO item))
                return null;
            bool busy = go.GetComponent<Interactable>() != null || go.GetComponent<IInteractable>() != null;
            Bounds size = DungeonPrimitives.SizeOf(go);
            GameObject on = go;
            if (busy)
            {
                on = new GameObject("Things") { layer = go.layer };
                on.transform.SetParent(go.transform, false);
            }
            var aims = new List<Collider>();
            if (busy || go.GetComponentInChildren<Collider>(true) == null)
            {
                var box = on.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = size.center;
                box.size = size.size + Vector3.one * 0.04f;
                aims.Add(box);
            }
            var things = on.AddComponent<LooseThings>();
            things.Build(new List<LooseThings.Place>
            {
                new LooseThings.Place { thing = what ?? "", item = item, count = Mathf.Max(1, dice.Between(taking.count.min, Mathf.Max(taking.count.min, taking.count.max))), shows = taking.stays ? null : go, where = size, grows = taking.grows },
            }, null, null, null, aims);
            return things;
        }

        // ------------------------------------------------------------------ network sessions

        // The mark of a choice among loose things, which part (8 bits), which thing (16 bits).
        private const int Mark = 1 << 26;
        private static int Pack(int holder, int thing) => Mark | (holder & 0xFF) << 16 | (thing & 0xFFFF);

        /// <summary>The farthest a player can be from the object and still reach one of its things.</summary>
        public float NetChoiceRange
        {
            get
            {
                float far = 0f;
                foreach (LooseThings h in holders)
                    if (h != null)
                        for (int i = 0; i < h.Count; i++)
                        {
                            Vector3 to = h.WorldOf(i) - transform.position;
                            far = Mathf.Max(far, new Vector2(to.x, to.z).magnitude + h.InteractionRange);
                        }
                return far;
            }
        }

        /// <summary>Server: a client's player takes a thing (they are in the run, alive and near this object).</summary>
        public bool NetChoose(CombatEntity player, int choice)
        {
            int holder = choice >> 16 & 0xFF, thing = choice & 0xFFFF;
            if (player == null || choice >> 26 != 1 || holder >= holders.Length)
                return false;
            LooseThings h = holders[holder];
            PlayerInteractor by = PlayerInteractor.For(player);
            // (The slack a client's position on the server needs, as for every other object of a dungeon.)
            if (h == null || by == null || !h.Has(thing) || !h.IsNear(thing, player.transform.position, 0.75f))
                return false;
            h.Take(by, thing);
            return true;
        }

        /// <summary>A client's copy: what is gone (for each part, how many bytes and then a bit for each thing).</summary>
        public void ApplyNetThings(byte[] things)
        {
            int at = 0;
            foreach (LooseThings h in holders)
            {
                byte[] gone = null;
                if (things != null && at < things.Length)
                {
                    int length = Mathf.Min(things[at], things.Length - at - 1);
                    gone = new byte[length];
                    Array.Copy(things, at + 1, gone, 0, length);
                    at += 1 + length;
                }
                if (h != null)
                    h.Apply(gone);
            }
        }

        private byte[] Contents()
        {
            var all = new List<byte>();
            foreach (LooseThings h in holders)
            {
                byte[] gone = h != null ? h.State() : Array.Empty<byte>();
                all.Add((byte)Mathf.Min(255, gone.Length));
                for (int i = 0; i < gone.Length && i < 255; i++)
                    all.Add(gone[i]);
            }
            return all.ToArray();
        }

        private static readonly Relay relay = new Relay();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            LooseThings.Changed -= OnChanged;
            LooseThings.Changed += OnChanged;
            if (!LooseThings.Relays.Contains(relay))
                LooseThings.Relays.Insert(0, relay);
        }

        /// <summary>Server: something in a dungeon was taken, or has grown again - the players of the run are told.</summary>
        private static void OnChanged(LooseThings things, int thing)
        {
            var all = things != null ? things.GetComponentInParent<DungeonThings>(true) : null;
            if (all != null)
                DungeonNet.Publish(all, 0, all.Contents(), DungeonNet.Channel.Things);
        }

        /// <summary>A client's copy of a dungeon: its player's wishes go to the run's server.</summary>
        private sealed class Relay : ILooseThingsRelay
        {
            public bool Ask(LooseThings things, PlayerInteractor by, int thing, LooseThingsRequest what)
            {
                if (!DungeonNet.IsReplica(things))
                    return false;
                if (what == LooseThingsRequest.Look)
                    return true;   // the run's server tells every change by itself
                var all = things.GetComponentInParent<DungeonThings>(true);
                int number = all != null ? Array.IndexOf(all.holders, things) : -1;
                return number >= 0 && number < 256 && DungeonNet.TryRelayChoice(all, by != null ? by.PlayerObject : null, Pack(number, thing));
            }
        }
    }
}
