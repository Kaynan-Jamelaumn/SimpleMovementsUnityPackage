#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    // ====================================================================== things with something in them

    /// <summary>Inspector for a chest: what falls out of it, and which part of the model is its lid.</summary>
    [CustomEditor(typeof(DungeonChest)), CanEditMultipleObjects]
    public class DungeonChestEditor : DungeonObjectEditor
    {
        private readonly PosedView view = new PosedView(new Vector2(205f, 20f));
        private Transform byName;

        protected override string What => "A chest. Players open it: its lid lifts, and what it drops falls out in front of it.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(chest: true);
        private DungeonChest Chest => (DungeonChest)target;

        protected override void OnDisable()
        {
            base.OnDisable();
            view.Dispose();
        }

        protected override void Changed()
        {
            base.Changed();
            view.Forget();
        }

        protected override void Look() => byName = DungeonModelParts.Find(Root, "Lid");

        protected override void DrawNow()
        {
            Says("Now", Chest.IsOpen ? "Open and empty" : "Shut");
            Try(("Open It", "Opens it for the nearest player.", !Chest.IsOpen, Chest.Interact));
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Chest.Drops", "What Is In It", null, true, "What falls out of it."))
            {
                DungeonFields.Drops(P("dropTable"), target.name, ItemDropManager.Instance.chestTable, "chests");
                DungeonFields.Number(P("tierBonus"), "Better By", P("tierBonus").intValue == 1 ? "tier: more and better" : "tiers: more and better", least: -20f);
                EditorGUILayout.PropertyField(P("drops"), SMEditorGUI.Text("Always Falls Out", SMEditorGUI.TooltipOf(P("drops"))), true);
            }
            Transform lid = Chest.lid != null ? Chest.lid : byName;
            if (!SMEditorGUI.Section("Chest.Lid", "Its Lid", lid == null ? "none" : null, true, "The part that lifts when it is opened."))
                return;
            Part(P("lid"), "Lid", byName, "None");
            if (lid == null)
            {
                SMEditorGUI.Explain("No part of the model is called a lid. Choose which one opens - or leave it: the chest then drops its things without one that lifts.");
                return;
            }
            DungeonFields.Slider(P("lidAngle"), "Opens", 0f, 150f, "°");
            Pose(view, "Shut", "Open", copy =>
            {
                Transform part = PosedView.Same(lid, Root, copy.transform);
                DungeonHinge hinge = part != null ? DungeonHinge.Lid(part, copy.transform) : null;
                return hinge != null ? at => hinge.Turn(at * Chest.lidAngle) : (Action<float>)null;
            });
        }
    }

    /// <summary>Inspector for something that breaks: what falls out of it, and what it takes.</summary>
    [CustomEditor(typeof(DungeonBreakable)), CanEditMultipleObjects]
    public class DungeonBreakableEditor : DungeonObjectEditor
    {
        protected override string What => "It breaks when a weapon hits it or a player kicks it, and what was in it falls out.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(chest: true, prop: true);
        protected override bool Moves => false;
        protected override string NeedsCollider => "Weapons cannot hit it";

        protected override void DrawNow()
        {
            var it = (DungeonBreakable)target;
            Says("Now", it.Broken ? "Broken" : "Whole");
            Try(("Break It", "Hits it until it breaks.", !it.Broken, () =>
            {
                for (int i = 0; i < it.hits && !it.Broken; i++)
                    it.Hit();
            }));
        }

        protected override void DrawOwn()
        {
            SerializedProperty usual = P("useDefaultTable"), table = P("dropTable");
            if (SMEditorGUI.Section("Breakable.Drops", "What Is In It", null, true, "What falls out of it."))
            {
                if (table.objectReferenceValue == null && !usual.boolValue)
                {
                    SMEditorGUI.AssetField(table, new GUIContent("Drops", SMEditorGUI.TooltipOf(table)), () => DungeonFields.NewDropTable(target.name), "Makes a drop table for it.");
                    SMEditorGUI.Explain("Nothing: it only breaks.");
                }
                else
                    DungeonFields.Drops(table, target.name, usual.boolValue ? ItemDropManager.Instance.breakableTable : null, "things that break");
                if (table.objectReferenceValue == null)
                    DungeonFields.Toggle(usual, "Else The Usual", "Without a drop table of its own it has the one of the Item Drop Manager for things that break.");
                DungeonFields.Number(P("tierBonus"), "Better By", P("tierBonus").intValue == 1 ? "tier: more and better" : "tiers: more and better", least: -20f);
            }
            if (!SMEditorGUI.Section("Breakable.Breaks", "How It Breaks", null, true, "What it takes, and what is seen and heard of it."))
                return;
            DungeonFields.Number(P("hits"), "Takes", P("hits").intValue == 1 ? "hit" : "hits", least: 1f);
            DungeonFields.Number(P("breakNoise"), "Heard From", P("breakNoise").floatValue <= 0f ? "m (0 = silent)" : "m: mobs come to look");
            DungeonFields.Number(P("debrisTime"), "Pieces Lie For", "seconds");
        }
    }

    // ====================================================================== doors

    /// <summary>What the inspectors of doors and gates share: the parts that swing, and the picture of it opening.</summary>
    public abstract class DungeonDoorwayEditor : DungeonObjectEditor
    {
        internal readonly PosedView view = new PosedView(new Vector2(208f, 14f));
        protected List<Transform> byName = new List<Transform>();
        private bool solid;

        protected override string NeedsCollider => "It blocks nothing";

        protected override void OnDisable()
        {
            base.OnDisable();
            view.Dispose();
        }

        protected override void Changed()
        {
            base.Changed();
            view.Forget();
        }

        protected override void Look()
        {
            byName = DungeonDoorLeaves.Find(Root);
            solid = Root.GetComponentsInChildren<Collider>(true).Any(c => !c.isTrigger) || Root.GetComponentInChildren<Collider>(true) == null;
        }

        protected override void DrawChecks()
        {
            if (!solid)
                SMEditorGUI.Note("One can walk through it when it is shut: its colliders are all triggers.", MessageType.Warning);
        }

        /// <summary>Which parts swing, how far, and the picture of it.</summary>
        protected void DrawSwing(Transform[] chosen)
        {
            Parts(P("leafParts"), byName, "+ Part", "The whole of it swings, round its left edge.");
            DungeonFields.Slider(P("openAngle"), "Opens", 30f, 170f, "°");
            Pose(view, "Shut", "Open", copy =>
            {
                var leaves = new DungeonDoorLeaves(copy.transform, (chosen ?? new Transform[0]).Select(t => PosedView.Same(t, Root, copy.transform)).ToArray());
                return at => leaves.Set(at * ((target as DungeonDoor)?.openAngle ?? ((DungeonBarrier)target).openAngle));
            }, -1f);
        }
    }

    /// <summary>Inspector for an ordinary door.</summary>
    [CustomEditor(typeof(DungeonDoor)), CanEditMultipleObjects]
    public class DungeonDoorEditor : DungeonDoorwayEditor
    {
        protected override string What => "A door players open and close. It swings away from whoever opens it.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "door", "doubleDoor");
        private DungeonDoor Door => (DungeonDoor)target;

        protected override void DrawNow()
        {
            Says("Now", Door.IsOpen ? "Open" : "Shut");
            Try(("Open", "Opens it.", !Door.IsOpen, Door.Open), ("Close", "Closes it.", Door.IsOpen, Door.Close));
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Door.Opens", "How It Opens", null, true, "What of it swings, how far and how fast."))
            {
                DrawSwing(Door.leafParts);
                DungeonFields.Number(P("swingTime"), "Takes", "seconds", least: 0.05f);
                DungeonFields.Words(P("doorName"), "Called", "Its name in the prompt: \"Open  Door\".");
            }
            float after = P("closeAfter").floatValue;
            if (SMEditorGUI.Section("Door.Closes", "Mobs, And Falling Shut", after > 0f ? $"after {after:0.#} s" : null, false, "Who else opens it, and when it closes by itself."))
            {
                SerializedProperty mobs = P("mobsOpen");
                DungeonFields.Toggle(mobs, "Mobs Open It");
                if (mobs.boolValue)
                {
                    DungeonFields.Number(P("mobDistance"), "From", "m away", least: 0.5f);
                    DungeonFields.Toggle(P("closesBehindMobs"), "Shut Behind Them");
                }
                DungeonFields.Number(P("closeAfter"), "Falls Shut", after <= 0f ? "seconds (0 = it stays open)" : "seconds after a player opened it");
            }
            if (SMEditorGUI.Section("Door.Sounds", "Sounds", P("openSound").objectReferenceValue == null && P("closeSound").objectReferenceValue == null ? "none" : null, false))
            {
                Sound(P("openSound"), "Opening");
                Sound(P("closeSound"), "Closing");
            }
        }

        private static void Sound(SerializedProperty p, string label) => EditorGUI.ObjectField(EditorGUILayout.GetControlRect(), p, SMEditorGUI.Text(label, "The sound (empty = none)."));
    }

    /// <summary>Inspector for whatever blocks a doorway and gets out of the way: gates, vault doors, shortcut doors, shifting walls.</summary>
    [CustomEditor(typeof(DungeonBarrier), true), CanEditMultipleObjects]
    public class DungeonBarrierEditor : DungeonDoorwayEditor
    {
        private static readonly string[] ways = { "It Sinks Into The Floor", "It Rises Into The Ceiling", "It Swings Open" };

        private List<DungeonObjectMoves.Cause> causes = new List<DungeonObjectMoves.Cause>();
        private List<DungeonKey> keys = new List<DungeonKey>();
        private float height;

        protected override string What => target switch
        {
            DungeonGate _ => InPrefab
                ? "A gate: in a generated dungeon it shuts a room while it is fought in. Placed by hand, a lever or a pressure plate opens it."
                : "A gate that a lever, a pressure plate or a script of yours opens and closes.",
            DungeonLockedDoor _ => "A locked door. It opens when a player who has found its key comes close.",
            DungeonShortcutDoor _ => "A door that opens from one side only: a quick way back for those who have come the long way round.",
            DungeonShiftingWall _ => "A wall that rises out of the floor of a labyrinth and sinks again.",
            _ => "It blocks a doorway, and gets out of the way when it is opened.",
        };

        internal override DungeonObjectPlaces.Kind Belongs => target switch
        {
            DungeonGate _ => new DungeonObjectPlaces.Kind(false, false, "gate"),
            DungeonLockedDoor _ => new DungeonObjectPlaces.Kind(false, false, "lockedDoor"),
            DungeonShortcutDoor _ => new DungeonObjectPlaces.Kind(false, false, "shortcutDoor"),
            DungeonShiftingWall _ => new DungeonObjectPlaces.Kind(false, false, "shiftingWall"),
            _ => default,
        };

        private DungeonBarrier Barrier => (DungeonBarrier)target;

        protected override void Look()
        {
            base.Look();
            causes = InPrefab ? new List<DungeonObjectMoves.Cause>() : DungeonObjectMoves.Causes(this, Barrier);
            if (target is DungeonLockedDoor door)
                keys = InPrefab ? new List<DungeonKey>() : Around<DungeonKey>();
            height = DungeonModelParts.TryMeasure(Root, null, out Bounds b) ? b.size.y : 0f;
        }

        protected override void DrawNow()
        {
            Says("Now", Barrier.IsClosed ? "Shut" : "Open");
            Try(("Open", "Opens it.", Barrier.IsClosed, Barrier.Open), ("Close", "Closes it.", !Barrier.IsClosed, Barrier.Close));
        }

        protected override void DrawChecks()
        {
            base.DrawChecks();
            if (InPrefab)
                return;
            if (target is DungeonGate gate && gate.startClosed && causes.Count == 0)
                SMEditorGUI.Note("Nothing opens it yet: give it a lever or a pressure plate below. (Or call its Open from a script or an event.)", MessageType.Info);
            else if (target is DungeonGate open && !open.startClosed && causes.Count == 0 && SMEditorGUI.Note("It stands open, and nothing closes it.", MessageType.Info, "Start Shut", "It is shut when the game begins."))
                P("startClosed").boolValue = true;
            if (target is DungeonLockedDoor door && causes.Count == 0 && !keys.Exists(k => k.keyId == door.keyId))
                SMEditorGUI.Note($"There is no key with its number ({door.keyId}) in the open scenes: nobody can open it.", MessageType.Warning);
        }

        protected override void DrawOwn()
        {
            if (target is DungeonLockedDoor)
                DrawKeys();
            if (target is DungeonShortcutDoor && SMEditorGUI.Section("Barrier.Side", "From Which Side", null, true, "Where one has to come from."))
            {
                SerializedProperty behind = P("fromBehind");
                Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Opens From", "The side the blue arrow of its transform points to, or the other one."));
                int to = EditorGUI.Popup(r, behind.boolValue ? 1 : 0, sides);
                if (to != (behind.boolValue ? 1 : 0))
                    behind.boolValue = to == 1;
                DungeonFields.Number(P("reach"), "How Near", "m", least: 0.5f);
            }
            if (!InPrefab && !(target is DungeonShiftingWall) && SMEditorGUI.Section("Barrier.Causes", "What Opens It", null, true, "Levers and pressure plates that open or close it."))
            {
                DungeonObjectMoves.DrawCauses(this, Barrier, causes, "+ Lever, Plate", target is DungeonGate ? "Nothing yet." : "No lever and no plate.", ref later);
                if (target is DungeonGate)
                    DungeonFields.Toggle(P("startClosed"), "Starts Shut", "Is it shut when the game begins?");
            }
            else if (InPrefab && target is DungeonGate)
                DungeonFields.Toggle(P("startClosed"), "Starts Shut", "Only for one placed by hand: a generated dungeon opens and shuts its gates itself.");
            if (!SMEditorGUI.Section("Barrier.Opens", "How It Opens", null, true, "The way it gets out of the way."))
                return;
            SerializedProperty opens = P("opens");
            int way = DungeonFields.Choice(opens, "Way", ways);
            if (way == (int)DungeonBarrier.OpenMode.Swing)
            {
                DrawSwing(Barrier.leafParts);
                return;
            }
            float travel = P("travel").floatValue;
            DungeonFields.Number(P("travel"), "How Far", travel <= 0f ? "m (0 = its own height)" : "m");
            DungeonFields.Number(P("speed"), "How Fast", $"m a second: {(travel > 0f ? travel : Mathf.Max(1f, height)) / Mathf.Max(0.1f, P("speed").floatValue):0.#} s", least: 0.1f);
        }

        private static readonly string[] sides = { "Its Front", "Its Back" };

        private void DrawKeys()
        {
            var door = (DungeonLockedDoor)target;
            if (!SMEditorGUI.Section("Barrier.Key", "Its Key", null, true, "The key that opens it."))
                return;
            DungeonFields.Words(P("keyName"), "Called", "The name of the key in the messages: \"Locked. It needs the Vault Key.\"");
            DungeonFields.Number(P("reach"), "How Near", "m: it opens, or says why not", least: 0.5f);
            if (InPrefab)
            {
                SMEditorGUI.Explain("A generated dungeon hides its key somewhere on the same floor. For one that you place yourself, keys and doors with the same number belong together.");
                DungeonFields.Number(P("keyId"), "Number", "for those placed by hand", least: -9999f);
                return;
            }
            KeyNumbers.Draw(this, P("keyId"), keys.Where(k => k.keyId == door.keyId).ToList(), keys, "+ Key", "No key fits.", (k, to) => k.FindProperty("keyId").intValue = to, k => k.keyId, ref later);
        }

        protected override void DrawInScene()
        {
            Color c = SMEditorGUI.Accent;
            if (target is DungeonLockedDoor door)
            {
                Ring(Root.position, door.reach, c, "opens with its key");
                foreach (DungeonKey k in keys)
                    if (k != null && k.keyId == door.keyId)
                        Thread(Root.position + Vector3.up, k.transform.position, c);
            }
            if (target is DungeonShortcutDoor way)
            {
                Vector3 to = way.fromBehind ? -Root.forward : Root.forward;
                using (new Handles.DrawingScope(c))
                {
                    Handles.DrawLine(Root.position + Vector3.up, Root.position + Vector3.up + to * way.reach);
                    Handles.Label(Root.position + Vector3.up + to * way.reach, "opens from here");
                }
            }
            foreach (DungeonObjectMoves.Cause by in causes)
                if (by.By != null)
                    Thread(Root.position + Vector3.up, by.By.transform.position, c);
        }
    }

    /// <summary>Keys and doors placed by hand belong together by a number: rows that say which ones do, and link others.</summary>
    internal static class KeyNumbers
    {
        /// <param name="set">Writes the number into one of the others.</param>
        public static void Draw<T>(DungeonObjectEditor editor, SerializedProperty number, IReadOnlyList<T> same, IReadOnlyList<T> all, string add, string none, Action<SerializedObject, int> set,
            Func<T, int> get, ref Action later) where T : Component
        {
            int mine = number.intValue;
            editor.Linked(same, all, add, none, other => DungeonObjectEditor.Write(other, so => set(so, get(other) == mine ? Free(editor) : mine)));
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Number", "A key opens every locked door that has the same number.")));
            SMEditorGUI.Whole(row.Left(46f, 8f), number, int.MinValue, "A key opens every locked door that has the same number.");
            if (GUI.Button(row.Left(84f), SMEditorGUI.Text("New Number", "One that no other key or door in the open scenes has."), EditorStyles.miniButton))
            {
                string path = number.propertyPath;
                later += () =>
                {
                    editor.serializedObject.Update();
                    editor.serializedObject.FindProperty(path).intValue = Free(editor);
                    editor.serializedObject.ApplyModifiedProperties();
                };
            }
        }

        /// <summary>A number no key and no door has yet.</summary>
        private static int Free(DungeonObjectEditor editor)
        {
            var taken = new HashSet<int>(editor.Around<DungeonKey>().Select(k => k.keyId).Concat(editor.Around<DungeonLockedDoor>().Select(d => d.keyId)));
            int n = 1;
            while (taken.Contains(n))
                n++;
            return n;
        }
    }

    /// <summary>Inspector for a key: which doors it opens.</summary>
    [CustomEditor(typeof(DungeonKey)), CanEditMultipleObjects]
    public class DungeonKeyEditor : DungeonObjectEditor
    {
        private List<DungeonLockedDoor> doors = new List<DungeonLockedDoor>();

        protected override string What => "A key. Whoever comes near picks it up, for everybody in the party.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "key");
        protected override bool Moves => ((DungeonKey)target).animate;

        protected override void Look() => doors = InPrefab ? new List<DungeonLockedDoor>() : Around<DungeonLockedDoor>();

        protected override void DrawChecks()
        {
            var key = (DungeonKey)target;
            if (!InPrefab && !doors.Exists(d => d.keyId == key.keyId))
                SMEditorGUI.Note($"No locked door in the open scenes has its number ({key.keyId}): it opens nothing.", MessageType.Warning);
        }

        protected override void DrawOwn()
        {
            var key = (DungeonKey)target;
            if (SMEditorGUI.Section("Key.Opens", "What It Opens", null, true, "The locked doors it fits."))
            {
                DungeonFields.Words(P("keyName"), "Called", "Its name in the message: \"Found the Vault Key!\"");
                if (InPrefab)
                {
                    SMEditorGUI.Explain("In a generated dungeon it opens the vault of its floor. For one that you place yourself, keys and doors with the same number belong together.");
                    DungeonFields.Number(P("keyId"), "Number", "for those placed by hand", least: -9999f);
                }
                else
                    KeyNumbers.Draw(this, P("keyId"), doors.Where(d => d.keyId == key.keyId).ToList(), doors, "+ Door", "No door.", (d, to) => d.FindProperty("keyId").intValue = to, d => d.keyId, ref later);
            }
            if (!SMEditorGUI.Section("Key.Found", "How It Is Found", null, true, "Picking it up, and how it catches the eye."))
                return;
            DungeonFields.Number(P("pickupDistance"), "Picked Up From", "m", least: 0.3f);
            DungeonFields.Toggle(P("animate"), "Turns And Hovers");
        }

        protected override void DrawInScene()
        {
            var key = (DungeonKey)target;
            Ring(Root.position, key.pickupDistance, SMEditorGUI.Warn, "picked up here");
            foreach (DungeonLockedDoor d in doors)
                if (d != null && d.keyId == key.keyId)
                    Thread(Root.position, d.transform.position + Vector3.up, SMEditorGUI.Warn);
        }
    }

    /// <summary>Inspector for a wall that hides a passage.</summary>
    [CustomEditor(typeof(DungeonSecretDoor)), CanEditMultipleObjects]
    public class DungeonSecretDoorEditor : DungeonObjectEditor
    {
        private List<DungeonObjectMoves.Cause> causes = new List<DungeonObjectMoves.Cause>();
        private bool own;

        protected override string What => "A piece of wall that hides a passage: it sinks into the floor when it is found.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "secretDoor");
        protected override string NeedsCollider => "One can walk through it while it is shut";

        protected override void Look()
        {
            causes = InPrefab ? new List<DungeonObjectMoves.Cause>() : DungeonObjectMoves.Causes(this, Its);
            own = Root.GetComponent<Collider>() != null || Root.GetComponentInChildren<Collider>(true) == null;
        }

        protected override void DrawNow()
        {
            var door = (DungeonSecretDoor)target;
            Says("Now", door.IsOpen ? "Open" : "Hidden");
            Try(("Open It", "Opens it.", !door.IsOpen, door.Open));
        }

        protected override void DrawChecks()
        {
            if (!own)
                SMEditorGUI.Note("Its collider is on a part below it: it sinks 3 m, however tall it is. (With one on this object itself it sinks just by its height.)", MessageType.Info);
            if (!InPrefab && !P("searchable").boolValue && causes.Count == 0)
                SMEditorGUI.Note("Nothing opens it: it cannot be searched, and no lever and no plate opens it.", MessageType.Warning);
        }

        protected override void DrawOwn()
        {
            if (!SMEditorGUI.Section("Secret.Found", "How It Is Found", null, true, "By searching the wall, by a lever, or both."))
                return;
            SerializedProperty search = P("searchable");
            DungeonFields.Toggle(search, "By Searching", "It opens when a player stays close to it for a while.");
            if (search.boolValue)
            {
                DungeonFields.Number(P("searchDistance"), "From", "m away");
                DungeonFields.Number(P("holdTime"), "For", "seconds");
            }
            if (!InPrefab)
                DungeonObjectMoves.DrawCauses(this, Its, causes, "+ Lever, Plate", "No lever and no plate opens it.", ref later);
            DungeonFields.Number(P("openSpeed"), "It Sinks", "m a second", least: 0.1f);
        }

        protected override void DrawInScene()
        {
            var door = (DungeonSecretDoor)target;
            if (door.searchable)
                Ring(Root.position, door.searchDistance, SMEditorGUI.Accent, "searched from here");
            foreach (DungeonObjectMoves.Cause by in causes)
                if (by.By != null)
                    Thread(Root.position + Vector3.up, by.By.transform.position, SMEditorGUI.Accent);
        }
    }

    // ====================================================================== what sets something in motion

    /// <summary>Inspector for a lever: what it moves, and whether it can be pulled again.</summary>
    [CustomEditor(typeof(DungeonLever)), CanEditMultipleObjects]
    public class DungeonLeverEditor : DungeonObjectEditor
    {
        private static readonly string[] often = { "Once", "Again And Again" };
        private readonly PosedView view = new PosedView(new Vector2(215f, 12f));
        private DungeonObjectMoves moves;
        private Transform byName;

        private DungeonObjectMoves Moved => moves ??= new DungeonObjectMoves(this, nameof(DungeonLever.onPulled));

        protected override string What => InPrefab
            ? "A lever. In a generated dungeon it opens a hidden door or shuts gas off; one placed by hand moves what you choose where it stands."
            : "A lever. Pulling it moves whatever you choose here.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "lever", "standingLever");
        private DungeonLever Lever => (DungeonLever)target;

        protected override void OnDisable()
        {
            base.OnDisable();
            view.Dispose();
        }

        protected override void Changed()
        {
            base.Changed();
            view.Forget();
        }

        protected override void Look() => byName = DungeonModelParts.Find(Root, "Handle");

        protected override void DrawNow()
        {
            Says("Now", Lever.UsedUp ? "Pulled, for good" : Lever.IsDown ? "Pulled" : "Not pulled");
            Try(("Pull It", "Pulls it for the nearest player.", !Lever.UsedUp, Lever.Interact));
        }

        protected override void DrawChecks()
        {
            if (!InPrefab && Moved.Count == 0)
                SMEditorGUI.Note("It moves nothing yet. Choose something below, or drop it there.", MessageType.Info);
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Lever.Moves", "What It Moves", Moved.Count == 0 ? "nothing" : null, true, "What happens each time it is pulled."))
            {
                Moved.Draw("+ Something", "Drop a gate, a door, a trap... here", ref later);
                SerializedProperty uses = P("uses");
                if (uses.intValue <= 1)
                {
                    Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Can Be Pulled", "Once, or again and again: its handle goes down and up."));
                    int now = EditorGUI.Popup(r, uses.intValue == 1 ? 0 : 1, often);
                    if (now != (uses.intValue == 1 ? 0 : 1))
                        uses.intValue = now == 0 ? 1 : 0;
                }
            }
            Transform handle = Lever.handle != null ? Lever.handle : byName;
            if (!SMEditorGUI.Section("Lever.Handle", "Its Handle", handle == null ? "none" : null, false, "The part that turns when it is pulled."))
                return;
            Part(P("handle"), "Handle", byName, "None");
            if (handle == null)
                return;
            DungeonFields.Number(P("handleTurn"), "Turns", P("handleTurn").floatValue == 0f ? "° (0 = to 40° above level)" : "°", least: -180f);
            Pose(view, "Rest", "Pulled", copy =>
            {
                Transform part = PosedView.Same(handle, Root, copy.transform);
                if (part == null)
                    return null;
                Quaternion rests = part.localRotation;
                return at =>
                {
                    part.localRotation = rests;
                    part.localRotation = Quaternion.Slerp(rests, DungeonLever.Pulled(part, copy.transform, Lever.handleTurn), at);
                };
            });
        }

        protected override void DrawInScene() => DrawMoved(this, Lever.onPulled);

        /// <summary>Threads to what an event moves.</summary>
        internal static void DrawMoved(DungeonObjectEditor of, UnityEngine.Events.UnityEventBase what)
        {
            Transform from = ((Component)of.target).transform;
            for (int i = 0; i < what.GetPersistentEventCount(); i++)
            {
                Object to = what.GetPersistentTarget(i);
                Transform t = to is Component c ? c.transform : to is GameObject g ? g.transform : null;
                if (t != null)
                    Thread(from.position + Vector3.up * 0.2f, t.position + Vector3.up, SMEditorGUI.Accent);
            }
        }
    }

    /// <summary>Inspector for a pressure plate: what happens when somebody steps on it, and when they leave it.</summary>
    [CustomEditor(typeof(DungeonPressurePlate)), CanEditMultipleObjects]
    public class DungeonPressurePlateEditor : DungeonObjectEditor
    {
        private DungeonObjectMoves pressed, released;
        private bool lights;

        private DungeonObjectMoves Pressed => pressed ??= new DungeonObjectMoves(this, nameof(DungeonPressurePlate.onPressed));
        private DungeonObjectMoves Released => released ??= new DungeonObjectMoves(this, nameof(DungeonPressurePlate.onReleased));

        protected override string What => InPrefab
            ? "A plate one steps on. In a generated dungeon it is part of a puzzle; one placed by hand moves what you choose where it stands."
            : "A plate one steps on. It moves whatever you choose here, and shines while somebody stands on it.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "pressurePlate");

        protected override void Look() => lights = Root.GetComponentInChildren<Light>(true) != null || Root.GetComponentsInChildren<Transform>(true).Any(t => t != Root && t.name == "Lit");

        protected override void DrawNow()
        {
            var plate = (DungeonPressurePlate)target;
            Says("Now", plate.IsPressed ? "Somebody stands on it" : "Nobody is on it");
        }

        protected override void DrawChecks()
        {
            if (!InPrefab && Pressed.Count + Released.Count == 0)
                SMEditorGUI.Note("It moves nothing yet. Choose something below, or drop it there.", MessageType.Info);
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Plate.Pressed", "When Somebody Steps On It", Pressed.Count == 0 ? "nothing" : null, true, "What happens then."))
                Pressed.Draw("+ Something", "Drop a gate, a door, a trap... here", ref later);
            if (SMEditorGUI.Section("Plate.Released", "When The Last One Leaves", Released.Count == 0 ? "nothing" : null, true, "What happens then: close the gate again, for one that is only open while somebody stands here."))
                Released.Draw("+ Something", "Drop a gate, a door, a trap... here", ref later);
            if (!SMEditorGUI.Section("Plate.Itself", "The Plate", null, false, "Its size and how it gives way."))
                return;
            DungeonFields.Number(P("radius"), "Pressed Within", "m of its middle", least: 0.2f);
            DungeonFields.Number(P("sink"), "Gives Way", "m");
            if (!lights)
                SMEditorGUI.Explain("Nothing of it shines when it is pressed. A light below it does, and any part that is named \"Lit\".");
        }

        protected override void DrawInScene()
        {
            var plate = (DungeonPressurePlate)target;
            Ring(Root.position, plate.radius, SMEditorGUI.Accent);
            DungeonLeverEditor.DrawMoved(this, plate.onPressed);
            DungeonLeverEditor.DrawMoved(this, plate.onReleased);
        }
    }

    /// <summary>Inspector for one end of a pair of teleporters: where the other one is.</summary>
    [CustomEditor(typeof(DungeonTeleporter)), CanEditMultipleObjects]
    public class DungeonTeleporterEditor : DungeonObjectEditor
    {
        private static readonly string[] styles = { "A Pad", "A Painting" };
        private static readonly string[] means = { "One stands on it, and arrives on the other one.", "It hangs on a wall: one steps in front of it, and arrives in front of the other one." };
        private List<DungeonTeleporter> others = new List<DungeonTeleporter>();

        protected override string What => InPrefab
            ? "One end of a way from here to there. A generated dungeon places them in pairs; those placed by hand are linked where they stand."
            : "One end of a way from here to there: whoever stays on it for a moment is sent to the other end.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "teleporter", "magicPainting");
        protected override bool Moves => false;
        private DungeonTeleporter It => (DungeonTeleporter)target;

        protected override void Look() => others = InPrefab ? new List<DungeonTeleporter>() : Around<DungeonTeleporter>();

        /// <summary>The other end, whichever of the two knows it.</summary>
        private DungeonTeleporter Other => It.otherEnd != null ? It.otherEnd : others.Find(o => o != null && o != It && o.otherEnd == It);

        protected override void DrawOwn()
        {
            if (!InPrefab && SMEditorGUI.Section("Teleporter.Other", "Where It Leads", null, true, "The other end. It works both ways."))
            {
                DungeonTeleporter other = Other;
                Linked(other != null ? new[] { other } : new DungeonTeleporter[0], others, other != null ? "Another..." : "+ Other End", "Nowhere yet.", to => Link(to == other ? null : to));
                if (other == null)
                {
                    if (GUI.Button(EditorGUILayout.GetControlRect(false, 21f), SMEditorGUI.Text("Make The Other End", "A copy of this one, 3 m in front of it: move it where it should lead.")))
                        later += MakeOther;
                }
                else if (other.otherEnd != null && other.otherEnd != It)
                    SMEditorGUI.Note($"'{other.name}' leads to '{other.otherEnd.name}', not back to this one.", MessageType.Info);
                else
                    SMEditorGUI.Explain($"{(other.transform.position - Root.position).magnitude:0} m away. It works both ways.");
            }
            if (!SMEditorGUI.Section("Teleporter.How", "How It Works", null, true, "What it is, and how long it takes."))
                return;
            DungeonFields.Choice(P("style"), "It Is", styles, means);
            DungeonFields.Number(P("radius"), "How Near", "m", least: 0.3f);
            DungeonFields.Number(P("delay"), "After", "seconds");
            DungeonFields.Number(P("cooldown"), "Not Again For", "seconds");
        }

        private void Link(DungeonTeleporter to)
        {
            DungeonTeleporter was = Other;
            // Whoever led here before leads nowhere now, and so does whoever the new one led to.
            foreach (DungeonTeleporter o in others.Where(o => o != null && o != It && (o.otherEnd == It || (to != null && o.otherEnd == to))).Append(was).Where(o => o != null).Distinct().ToList())
                Set(o, null);
            Set(It, to);
            if (to != null)
                Set(to, It);
            serializedObject.Update();
        }

        private static void Set(DungeonTeleporter of, DungeonTeleporter to) => Write(of, so => so.FindProperty("otherEnd").objectReferenceValue = to);

        private void MakeOther()
        {
            GameObject source = Root.gameObject, made = PrefabUtility.GetCorrespondingObjectFromSource(source) is GameObject prefab && prefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, Root.parent)
                : Object.Instantiate(source, Root.parent);
            made.name = source.name + " (Other End)";
            made.transform.SetPositionAndRotation(Root.position + Root.forward * 3f, Root.rotation);
            Undo.RegisterCreatedObjectUndo(made, "Make the other end");
            var it = made.GetComponent<DungeonTeleporter>();
            others.Add(it);
            Link(it);
            Selection.activeGameObject = made;
        }

        protected override void DrawInScene()
        {
            Ring(It.style == DungeonTeleporter.Style.Painting ? It.Arrival : Root.position, It.radius, SMEditorGUI.Accent);
            DungeonTeleporter other = Other;
            if (other != null)
                Thread(Root.position + Vector3.up * 0.3f, other.transform.position + Vector3.up * 0.3f, SMEditorGUI.Accent);
        }
    }
}
#endif
