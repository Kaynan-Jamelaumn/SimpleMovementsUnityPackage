using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace ProceduralDungeon
{
    /// <summary>
    /// A loot chest: opening it lifts its <see cref="lid"/> (else the part named "Lid"), drops items from its <see cref="dropTable"/> (else the
    /// Item Drop Manager's Chest table) at its tier (DungeonSpawned.tier) and its Drops prefabs in front of it, and raises
    /// <see cref="Opened"/> / <see cref="AnyOpened"/> with its tier for your own loot code.
    /// </summary>
    public class DungeonChest : DungeonInteractable
    {
        [Tooltip("What it drops: items with chances, quantities and tiers (Create ▸ SimpleMovements ▸ Items ▸ Item Drop Table). " +
                 "Empty = the dungeon loot entry's table, else the Item Drop Manager's Chest table.")]
        public ItemDropTable dropTable;
        [Tooltip("Tiers added to the chest's own tier for the roll (more rolls, better entries).")]
        public int tierBonus;
        [Tooltip("Prefabs dropped in front of the chest when it opens (pickups made by hand), every time. Optional.")]
        public GameObject[] drops = new GameObject[0];
        [Tooltip("The part of the model that opens. Empty = the one named \"Lid\" (also \"Chest_Lid_01\"). It turns round its back edge, wherever its pivot is.")]
        public Transform lid;
        [Tooltip("Degrees the lid opens.")]
        public float lidAngle = 70f;

        public bool IsOpen { get; private set; }

        public event Action<DungeonChest, int> Opened;
        /// <summary>Any chest opened: (chest, tier).</summary>
        public static event Action<DungeonChest, int> AnyOpened;

        private DungeonHinge hinge;
        private float lifted;
        private static bool warnedNoTable;

        /// <summary>The part that opens: the chosen one, else the one that is called a lid (null = there is none).</summary>
        public Transform Lid => lid != null ? lid : DungeonModelParts.Find(transform, "Lid");

        private void Start()
        {
            holdToUse = holdToUse > 0f ? Mathf.Min(holdToUse, 0.8f) : 0f;
            Transform opens = Lid;
            if (opens != null)
                hinge = DungeonHinge.Lid(opens, transform);
        }

        protected override void Update()
        {
            base.Update();
            if (!IsOpen || hinge == null || lifted == lidAngle)
                return;
            lifted = Mathf.MoveTowards(lifted, lidAngle, 120f * Time.deltaTime);
            hinge.Turn(lifted);
        }

        public override string PromptVerb => "Open";
        protected override string UsedUpReason => "Empty";
        protected override float UseNoiseRadius => 7f;   // a creaking lid

        protected override bool CanUse(CombatEntity player, out string reason)
        {
            reason = IsOpen ? "Empty" : "";
            return !IsOpen;
        }

        protected override bool Use(CombatEntity player)
        {
            if (IsOpen)
                return false;
            IsOpen = true;
            DungeonSounds.Play(ThingSound.ChestOpen, this);
            var tag = GetComponent<DungeonSpawned>();
            int tier = tag != null ? tag.tier : 0;
            ItemDropTable table = dropTable != null ? dropTable : ItemDropManager.Instance.chestTable;
            int given = 0;
            if (table != null)
                given += ItemDropManager.Drop(table, tier + tierBonus, transform.position + transform.forward * 1f, gameObject, 1f, player);
            for (int i = 0; drops != null && i < drops.Length; i++)
            {
                if (drops[i] == null)
                    continue;
                given++;
                Vector3 at = transform.position + transform.forward * 1f + Vector3.up * 0.4f + transform.right * (i - (drops.Length - 1) * 0.5f) * 0.4f;
                // Offline a plain Instantiate; on a server a networked world item in the chest's scene (see WorldItems).
                GameObject drop = WorldItems.InstantiatePickable(drops[i], at, Quaternion.identity, out bool carrier);
                if (drop == null)
                    continue;
                if (carrier)
                    WorldItems.Prepare(drop);
                WorldItems.Publish(drop, gameObject);
            }
            DungeonInstance d = Dungeon;
            if (d != null)
                d.Stats.Bump(ref d.Stats.chestsOpened);
            // Nothing came out. Fine when your own code gives the loot (Opened / AnyOpened); otherwise the chest has no
            // drop table: set one on the chest, on its dungeon loot entry, or as the Item Drop Manager's Chest table.
            // (While players' own work can be in the loot, a chest may also be empty because nobody has sold any: that is said.)
            if (given == 0 && (Opened == null && AnyOpened == null || table != null && ItemDropManager.Supplier != null))
            {
                DungeonMessages.Show(this, "The chest is empty.");
                if (table == null && !warnedNoTable)
                {
                    warnedNoTable = true;
                    Debug.LogWarning("[Dungeon] A chest opened with nothing to drop: it has no Drop Table, its dungeon loot entry has none and the " +
                                     "Item Drop Manager has no Chest table.", this);
                }
            }
            Opened?.Invoke(this, tier);
            AnyOpened?.Invoke(this, tier);
            return true;
        }

        protected override void OnUsedUp()
        {
        }

        /// <summary>A client's copy: the server opened it (the lid lifts; its loot arrives as networked world items).</summary>
        protected override void OnNetState(int state, byte[] payload)
        {
            if (state > 0 && !IsOpen)
            {
                IsOpen = true;
                DungeonSounds.Play(ThingSound.ChestOpen, this);
            }
        }
    }
}
