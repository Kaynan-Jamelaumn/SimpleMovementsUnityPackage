#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// What a lever, a pressure plate or a trap sets in motion: the listeners of one of its events as lines ("Iron Gate - opens"),
    /// with a menu of everything in the open scenes that can be moved, and a place to drop things on.
    /// </summary>
    internal sealed class DungeonObjectMoves
    {
        /// <summary>Something that can be done with a kind of thing: a method without a parameter, or a switch.</summary>
        private readonly struct Act
        {
            public readonly Type Type;
            public readonly string Method, Words;
            /// <summary>What a switch is set to (null = the method has no parameter).</summary>
            public readonly bool? Switch;

            public Act(Type type, string method, string words, bool? to = null)
            {
                Type = type;
                Method = method;
                Words = words;
                Switch = to;
            }
        }

        // The first of each kind is what happens when one is dropped on the list.
        private static readonly Act[] acts =
        {
            new Act(typeof(DungeonBarrier), "Open", "Opens"),
            new Act(typeof(DungeonBarrier), "Close", "Closes"),
            new Act(typeof(DungeonBarrier), "Toggle", "Opens Or Closes"),
            new Act(typeof(DungeonDoor), "Open", "Opens"),
            new Act(typeof(DungeonDoor), "Close", "Closes"),
            new Act(typeof(DungeonDoor), "Toggle", "Opens Or Closes"),
            new Act(typeof(DungeonSecretDoor), "Open", "Opens"),
            new Act(typeof(DungeonDartTrap), "Trigger", "Shoots"),
            new Act(typeof(DungeonTripwire), "Trip", "Goes Off"),
            new Act(typeof(DungeonGasCloud), "Shut", "Stops"),
            new Act(typeof(DungeonBreakable), "Hit", "Takes A Hit"),
            new Act(typeof(ParticleSystem), "Play", "Plays"),
            new Act(typeof(ParticleSystem), "Stop", "Stops"),
            new Act(typeof(AudioSource), "Play", "Plays"),
            new Act(typeof(AudioSource), "Stop", "Stops"),
            new Act(typeof(GameObject), "SetActive", "Appears", true),
            new Act(typeof(GameObject), "SetActive", "Vanishes", false),
        };

        private static readonly (string group, Type type, Func<DungeonObjectEditor, IEnumerable<Component>> all)[] groups =
        {
            ("Gates And Locked Doors", typeof(DungeonBarrier), e => e.Around<DungeonBarrier>()),
            ("Doors", typeof(DungeonDoor), e => e.Around<DungeonDoor>()),
            ("Secret Doors", typeof(DungeonSecretDoor), e => e.Around<DungeonSecretDoor>()),
            ("Arrow Launchers", typeof(DungeonDartTrap), e => e.Around<DungeonDartTrap>()),
            ("Tripwires", typeof(DungeonTripwire), e => e.Around<DungeonTripwire>()),
            ("Things That Break", typeof(DungeonBreakable), e => e.Around<DungeonBreakable>()),
            // (Not the dust of a door or the click of a chest: only effects and sounds that stand by themselves.)
            ("Effects", typeof(ParticleSystem), e => e.Around<ParticleSystem>().Where(ByItself)),
            ("Sounds", typeof(AudioSource), e => e.Around<AudioSource>().Where(ByItself)),
        };

        private static bool ByItself(Component c) =>
            c != null && c.GetComponentInParent<DungeonInteractable>(true) == null && c.GetComponentInParent<DungeonBarrier>(true) == null;

        private readonly DungeonObjectEditor editor;
        private readonly string path;

        /// <param name="path">The event's field.</param>
        public DungeonObjectMoves(DungeonObjectEditor editor, string path)
        {
            this.editor = editor;
            this.path = path;
        }

        private SerializedObject So => editor.serializedObject;
        private SerializedProperty Calls => So.FindProperty(path + ".m_PersistentCalls.m_Calls");

        /// <summary>How many things it moves.</summary>
        public int Count => Calls.arraySize;

        // ------------------------------------------------------------------ the lines

        /// <summary>A line for each, the button for another one and the place to drop them on.</summary>
        public void Draw(string add, string none, ref Action later)
        {
            SerializedProperty calls = Calls;
            for (int i = 0; i < calls.arraySize; i++)
            {
                int index = i;
                SerializedProperty call = calls.GetArrayElementAtIndex(i);
                Object it = call.FindPropertyRelative("m_Target").objectReferenceValue;
                string method = call.FindPropertyRelative("m_MethodName").stringValue;
                bool to = call.FindPropertyRelative("m_Arguments").FindPropertyRelative("m_BoolArgument").boolValue;
                Rect r = EditorGUILayout.GetControlRect(false, 20f);
                if (i % 2 == 0)
                    SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
                var row = new SMEditorGUI.Row(r);
                if (GUI.Button(SMEditorGUI.Middle(row.Right(18f, 2f)), SMEditorGUI.Text("×", "It is left alone."), SMEditorGUI.Cross))
                    later += () => Remove(index);
                Rect what = SMEditorGUI.Middle(row.Right(Mathf.Clamp(r.width * 0.4f, 96f, 160f)));
                if (it == null)
                    GUI.Label(row.rest, SMEditorGUI.Text("Nothing (it is gone)", "What it moved was deleted, or stands in another scene."), SMEditorGUI.RowName);
                else if (GUI.Button(SMEditorGUI.Middle(row.rest), SMEditorGUI.Text(it.name, "Shows it."), SMEditorGUI.RowName))
                    later += () => EditorGUIUtility.PingObject(it);
                List<Act> can = it != null ? ActsOf(it).ToList() : new List<Act>();
                int at = can.FindIndex(a => a.Method == method && (a.Switch == null || a.Switch == to));
                if (at < 0)
                {
                    // Something that was hooked up by hand.
                    GUI.Label(what, SMEditorGUI.Text(method.Length > 0 ? ObjectNames.NicifyVariableName(method) : "Nothing", $"{(it != null ? it.GetType().Name + "." : "")}{method}: changed under Everything."), SMEditorGUI.MutedLine);
                    continue;
                }
                int now = EditorGUI.Popup(what, at, can.Select(a => a.Words).ToArray());
                if (now != at)
                    Put(call, it, can[now]);
            }
            var last = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 26f));
            Rect button = SMEditorGUI.Middle(last.Right(96f, 6f), 20f);
            if (GUI.Button(button, SMEditorGUI.Text(add, editor.InPrefab ? "What else of this prefab can be moved." : "What can be moved in the open scenes, the nearest first.")))
                Menu(button);
            // (A prefab cannot know anything of a scene: only its own parts.)
            Transform root = ((Component)editor.target).transform.root;
            List<GameObject> dropped = SMEditorGUI.Dropped<GameObject>(last.rest, g => !editor.InPrefab || g.transform.root == root);
            GUI.Label(last.rest, editor.InPrefab ? "Only what is in this prefab too" : calls.arraySize == 0 ? none : "Or drop things here", SMEditorGUI.DropStyle);
            if (dropped != null)
                later += () =>
                {
                    foreach (GameObject g in dropped)
                        Add(g);
                };
        }

        private static IEnumerable<Act> ActsOf(Object it) => acts.Where(a => a.Type.IsInstanceOfType(it));

        // ------------------------------------------------------------------ changing them

        private static void Put(SerializedProperty call, Object it, Act act)
        {
            Type type = it.GetType();
            call.FindPropertyRelative("m_Target").objectReferenceValue = it;
            call.FindPropertyRelative("m_TargetAssemblyTypeName").stringValue = $"{type.FullName}, {type.Assembly.GetName().Name}";
            call.FindPropertyRelative("m_MethodName").stringValue = act.Method;
            call.FindPropertyRelative("m_Mode").enumValueIndex = (int)(act.Switch != null ? PersistentListenerMode.Bool : PersistentListenerMode.Void);
            call.FindPropertyRelative("m_CallState").enumValueIndex = (int)UnityEventCallState.RuntimeOnly;
            SerializedProperty with = call.FindPropertyRelative("m_Arguments");
            with.FindPropertyRelative("m_ObjectArgument").objectReferenceValue = null;
            with.FindPropertyRelative("m_ObjectArgumentAssemblyTypeName").stringValue = "UnityEngine.Object, UnityEngine";
            with.FindPropertyRelative("m_BoolArgument").boolValue = act.Switch ?? false;
        }

        private void Add(Object it, Act act)
        {
            So.Update();
            SerializedProperty calls = Calls;
            calls.arraySize++;
            Put(calls.GetArrayElementAtIndex(calls.arraySize - 1), it, act);
            So.ApplyModifiedProperties();
        }

        private void Remove(int index)
        {
            So.Update();
            Calls.DeleteArrayElementAtIndex(index);
            So.ApplyModifiedProperties();
        }

        /// <summary>Something that was dropped: what of it can be moved, else it appears.</summary>
        private void Add(GameObject g)
        {
            foreach ((string _, Type type, var _) in groups)
            {
                Component c = g.GetComponentInParent(type, true);
                if (c == null)
                    c = g.GetComponentInChildren(type, true);
                if (c == null || c == editor.target)
                    continue;
                Add(c, ActsOf(c).First());
                return;
            }
            Add(g, ActsOf(g).First());
        }

        // ------------------------------------------------------------------ the menu

        private void Menu(Rect under)
        {
            var menu = new GenericMenu();
            var self = (Component)editor.target;
            foreach ((string group, Type _, var all) in groups)
                foreach ((Component c, string name) in editor.Named(all(editor).Where(c => c != null && c != self && !c.transform.IsChildOf(self.transform))))
                {
                    Component it = c;
                    foreach (Act a in ActsOf(it))
                    {
                        Act act = a;
                        menu.AddItem(new GUIContent($"{group}/{name}/{act.Words}"), false, () => Add(it, act));
                    }
                }
            if (menu.GetItemCount() == 0)
                menu.AddDisabledItem(new GUIContent(editor.InPrefab ? "There Is Nothing Else To Move In This Prefab" : "There Is Nothing To Move In The Open Scenes"));
            menu.DropDown(under);
        }

        // ------------------------------------------------------------------ the other way round

        /// <summary>One of the events something is moved by.</summary>
        public readonly struct Cause
        {
            public readonly Component By;
            public readonly string Path;

            public Cause(Component by, string path)
            {
                By = by;
                Path = path;
            }
        }

        /// <summary>The levers, plates and traps around that move <paramref name="it"/>.</summary>
        public static List<Cause> Causes(DungeonObjectEditor editor, Component it)
        {
            var found = new List<Cause>();
            foreach (DungeonLever l in editor.Around<DungeonLever>())
                if (Moves(l.onPulled, it))
                    found.Add(new Cause(l, nameof(DungeonLever.onPulled)));
            foreach (DungeonPressurePlate p in editor.Around<DungeonPressurePlate>())
            {
                if (Moves(p.onPressed, it))
                    found.Add(new Cause(p, nameof(DungeonPressurePlate.onPressed)));
                else if (Moves(p.onReleased, it))
                    found.Add(new Cause(p, nameof(DungeonPressurePlate.onReleased)));
            }
            return found;
        }

        private static bool Moves(UnityEventBase of, Component it)
        {
            for (int i = 0; of != null && i < of.GetPersistentEventCount(); i++)
                if (of.GetPersistentTarget(i) is Object o && o != null && (o == it || o == it.gameObject))
                    return true;
            return false;
        }

        /// <summary>
        /// What opens a gate or a hidden door: the levers and plates that do, and a menu to have others do it. (It is written into
        /// the lever's or the plate's own event.)
        /// </summary>
        public static void DrawCauses(DungeonObjectEditor editor, Component it, IReadOnlyList<Cause> causes, string add, string none, ref Action later)
        {
            causes = causes.Where(c => c.By != null).ToList();
            int hit = SMEditorGUI.Chosen(causes.Select(c => c.By.name).ToList(), add, out Rect at, none, "A lever or a pressure plate of the open scenes.");
            if (hit >= 0)
            {
                Cause gone = causes[hit];
                later += () => Unhook(gone.By, it);
            }
            else if (hit == -2)
            {
                var menu = new GenericMenu();
                foreach ((DungeonLever l, string name) in editor.Named(editor.Around<DungeonLever>()))
                {
                    DungeonLever lever = l;
                    menu.AddItem(new GUIContent("Levers/" + name), causes.Any(c => c.By == lever), () => Hook(lever, nameof(DungeonLever.onPulled), it, lever.uses == 1 ? 0 : 2));
                }
                foreach ((DungeonPressurePlate p, string name) in editor.Named(editor.Around<DungeonPressurePlate>()))
                {
                    DungeonPressurePlate plate = p;
                    menu.AddItem(new GUIContent($"Pressure Plates/{name}/It Stays Open"), false, () => Hook(plate, nameof(DungeonPressurePlate.onPressed), it, 0));
                    if (ActsOf(it).Count() > 1)
                        menu.AddItem(new GUIContent($"Pressure Plates/{name}/Only While Somebody Stands There"), false, () =>
                        {
                            Hook(plate, nameof(DungeonPressurePlate.onPressed), it, 0);
                            Hook(plate, nameof(DungeonPressurePlate.onReleased), it, 1);
                        });
                }
                if (menu.GetItemCount() == 0)
                    menu.AddDisabledItem(new GUIContent("There Is No Lever And No Plate In The Open Scenes"));
                menu.DropDown(at);
            }
        }

        private static void Hook(Component by, string path, Component it, int act) => DungeonObjectEditor.Write(by, so =>
        {
            Act[] can = ActsOf(it).ToArray();
            SerializedProperty calls = so.FindProperty(path + ".m_PersistentCalls.m_Calls");
            for (int i = calls.arraySize - 1; i >= 0; i--)
                if (calls.GetArrayElementAtIndex(i).FindPropertyRelative("m_Target").objectReferenceValue == it)
                    calls.DeleteArrayElementAtIndex(i);
            calls.arraySize++;
            Put(calls.GetArrayElementAtIndex(calls.arraySize - 1), it, can[Mathf.Min(act, can.Length - 1)]);
        });

        private static void Unhook(Component by, Component it) => DungeonObjectEditor.Write(by, so =>
        {
            foreach (string path in by is DungeonLever ? new[] { nameof(DungeonLever.onPulled) } : new[] { nameof(DungeonPressurePlate.onPressed), nameof(DungeonPressurePlate.onReleased) })
            {
                SerializedProperty calls = so.FindProperty(path + ".m_PersistentCalls.m_Calls");
                for (int i = calls.arraySize - 1; i >= 0; i--)
                {
                    Object to = calls.GetArrayElementAtIndex(i).FindPropertyRelative("m_Target").objectReferenceValue;
                    if (to == it || to == it.gameObject)
                        calls.DeleteArrayElementAtIndex(i);
                }
            }
        });
    }
}
#endif
