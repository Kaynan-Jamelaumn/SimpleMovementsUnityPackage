#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    // The page Sound: what is heard in the dungeon, on its floors and in its rooms.
    internal sealed partial class DungeonPages
    {
        private readonly SoundTableView sounds = new SoundTableView();

        /// <summary>Its table of sounds, or what it sounds like without one.</summary>
        public void DrawSound()
        {
            SMEditorGUI.Explain("A dungeon sounds like its kind by itself. With a table of its own you choose another theme song, other sounds for floors, caves and rooms, and other doors and traps.");
            Part(P("sounds"), "Sounds", StudioPage.Sound, "Its theme song, floors, rooms, fights, doors and traps.", () => DungeonParts.Sounds(profile),
                profile.sounds == null ? "No table of its own. Listen below; press New to change something." : null);
            GUILayout.Space(4f);
            sounds.Draw(profile.sounds, Kind, profile);
        }
    }

    /// <summary>A <see cref="DungeonSoundTable"/> to edit (or, without one, what a kind of dungeon sounds like), with buttons to listen.</summary>
    internal sealed class SoundTableView
    {
        private SerializedObject so;

        public void Draw(DungeonSoundTable table, DungeonType kind, DungeonProfile of)
        {
            if (table == null)
            {
                so = null;
                Heard("Everywhere", DungeonSoundPlan.Everywhere(null, kind));
                Heard("In Caves", DungeonSoundPlan.Caves(null, kind));
                foreach ((string name, AreaRole role, string tag) in RoomsOf(of))
                    Heard(name, DungeonSoundPlan.Room(null, role, tag));
                Heard("In A Fight", DungeonSoundPlan.Fight(null, false));
                Heard("Against The Boss", DungeonSoundPlan.Fight(null, true));
                return;
            }
            if (so == null || so.targetObject != table)
                so = new SerializedObject(table);
            so.Update();
            bool builtIn = P("builtInForTheRest").boolValue;
            var rest = ScriptableObject.CreateInstance<DungeonSoundTable>();
            rest.hideFlags = HideFlags.HideAndDontSave;
            rest.builtInForTheRest = builtIn;
            string name0 = of != null ? of.name : table.name;

            if (SMEditorGUI.Section("Sound.Dungeon", "The Dungeon", null, true, "Its theme song and the sound of its air."))
            {
                SoundListening.Slot(P("everywhere"), "Everywhere", SMEditorGUI.TooltipOf(P("everywhere")), DungeonSoundPlan.Everywhere(rest, kind), table, name0 + " Theme");
                SoundListening.Slot(P("caves"), "In Caves", SMEditorGUI.TooltipOf(P("caves")), DungeonSoundPlan.Caves(rest, kind), table, name0 + " Caves");
            }
            Floors(table, name0);
            Rooms(table, of, rest, name0);
            if (SMEditorGUI.Section("Sound.Fights", "Fights", null, true, "The music while mobs are after the player."))
            {
                SoundListening.Slot(P("fight"), "In A Fight", SMEditorGUI.TooltipOf(P("fight")), DungeonSoundPlan.Fight(rest, false), table, name0 + " Fight");
                SoundListening.Slot(P("boss"), "Against The Boss", SMEditorGUI.TooltipOf(P("boss")), DungeonSoundPlan.Fight(rest, true), table, name0 + " Boss");
            }
            if (SMEditorGUI.Section("Sound.Things", "Doors, Chests, Traps", P("things").arraySize == 0 ? "the package's" : P("things").arraySize + " own", false, "Things with sounds of their own in this dungeon."))
                EditorGUILayout.PropertyField(P("things"), SMEditorGUI.Text("Own Sounds", SMEditorGUI.TooltipOf(P("things"))), true);
            EditorGUILayout.PropertyField(P("builtInForTheRest"), SMEditorGUI.Text("The Package's For The Rest", SMEditorGUI.TooltipOf(P("builtInForTheRest"))));
            Object.DestroyImmediate(rest);
            so.ApplyModifiedProperties();
        }

        private SerializedProperty P(string path) => so.FindProperty(path);

        private static void Heard(string name, Soundscape s)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 30f));
            SoundListening.Button(SMEditorGUI.Middle(row.Right(42f)), SoundListening.ClipOf(s));
            GUI.Label(new Rect(row.rest.x, row.rest.y, row.rest.width, 16f), name, EditorStyles.boldLabel);
            string says = s != null ? SoundListening.Describe(s) : "Like the rest of the dungeon.";
            GUI.Label(new Rect(row.rest.x, row.rest.y + 14f, row.rest.width, 15f), SMEditorGUI.Text(says, says), EditorStyles.miniLabel);
        }

        /// <summary>The special rooms the dungeon can have, once each.</summary>
        private static IEnumerable<(string name, AreaRole role, string tag)> RoomsOf(DungeonProfile of) =>
            of == null || of.roles == null ? Enumerable.Empty<(string, AreaRole, string)>()
                : of.roles.Where(r => r != null && r.enabled).Select(r => (DungeonWords.NameOf(r), r.role, r.tag ?? "")).Distinct()
                    .Where(r => DungeonSoundPlan.PlaceOf(r.Item2, r.Item3) != null);

        private void Floors(DungeonSoundTable table, string name0)
        {
            SerializedProperty list = P("floors");
            if (!SMEditorGUI.Section("Sound.Floors", "Floors That Sound Different", list.arraySize == 0 ? "none of its own" : list.arraySize.ToString(), true, "The first one that fits is heard. Flooded, molten and other twisted floors, and cave floors, sound different by themselves."))
                return;
            int gone = -1;
            for (int i = 0; i < list.arraySize; i++)
            {
                SerializedProperty e = list.GetArrayElementAtIndex(i), floors = e.FindPropertyRelative("floors");
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                    if (GUI.Button(SMEditorGUI.Middle(row.Right(58f)), "Remove", EditorStyles.miniButton))
                        gone = i;
                    Vector2Int v = floors.vector2IntValue;
                    Rect field = EditorGUI.PrefixLabel(row.rest, SMEditorGUI.Text("Floors", SMEditorGUI.TooltipOf(floors)));
                    float half = field.width * 0.5f;
                    v.x = Mathf.Max(0, EditorGUI.IntField(new Rect(field.x, field.y, half - 2f, field.height), v.x));
                    v.y = Mathf.Max(0, EditorGUI.IntField(new Rect(field.x + half, field.y, half, field.height), v.y));
                    floors.vector2IntValue = v;
                    EditorGUILayout.PropertyField(e.FindPropertyRelative("lastOnly"), SMEditorGUI.Text("Only The Last"));
                    EditorGUILayout.PropertyField(e.FindPropertyRelative("styles"), SMEditorGUI.Text("Laid Out Like", "Any = all."));
                    EditorGUILayout.PropertyField(e.FindPropertyRelative("twists"), SMEditorGUI.Text("With The Twist", "Any = all."));
                    SoundListening.Slot(e.FindPropertyRelative("sounds"), "Sounds", "What is heard there.", null, table, name0 + " Floor");
                }
            }
            if (gone >= 0)
                list.DeleteArrayElementAtIndex(gone);
            var add = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(add.Left(110f), SMEditorGUI.Text("Add Floors", "Then say which floors, and what they sound like."), EditorStyles.miniButton))
            {
                list.InsertArrayElementAtIndex(list.arraySize);
                SerializedProperty e = list.GetArrayElementAtIndex(list.arraySize - 1);
                e.FindPropertyRelative("floors").vector2IntValue = new Vector2Int(list.arraySize, list.arraySize);
                e.FindPropertyRelative("lastOnly").boolValue = false;
                e.FindPropertyRelative("styles").intValue = 0;
                e.FindPropertyRelative("twists").intValue = 0;
                e.FindPropertyRelative("sounds").objectReferenceValue = null;
            }
        }

        private void Rooms(DungeonSoundTable table, DungeonProfile of, DungeonSoundTable rest, string name0)
        {
            SerializedProperty list = P("rooms");
            if (!SMEditorGUI.Section("Sound.Rooms", "The Mood Of Rooms", list.arraySize == 0 ? "the package's" : list.arraySize + " own", true, "Special rooms with other music, another air or another echo than the dungeon."))
                return;
            int gone = -1;
            for (int i = 0; i < list.arraySize; i++)
            {
                SerializedProperty e = list.GetArrayElementAtIndex(i), role = e.FindPropertyRelative("role"), tag = e.FindPropertyRelative("tag");
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                    if (GUI.Button(SMEditorGUI.Middle(row.Right(58f)), "Remove", EditorStyles.miniButton))
                        gone = i;
                    EditorGUI.PropertyField(row.rest, role, SMEditorGUI.Text("Room"));
                    EditorGUILayout.PropertyField(tag, SMEditorGUI.Text("Or With The Tag", SMEditorGUI.TooltipOf(tag)));
                    SoundListening.Slot(e.FindPropertyRelative("sounds"), "Sounds", "What is heard there.", DungeonSoundPlan.Room(rest, (AreaRole)role.intValue, tag.stringValue), table, $"{name0} {(string.IsNullOrEmpty(tag.stringValue) ? ((AreaRole)role.intValue).ToString() : tag.stringValue)}");
                }
            }
            if (gone >= 0)
                list.DeleteArrayElementAtIndex(gone);
            foreach ((string name, AreaRole role, string tag) in RoomsOf(of).ToList())
            {
                if (table.rooms.Exists(r => r != null && r.Fits(role, tag)))
                    continue;
                Soundscape heard = DungeonSoundPlan.Room(rest, role, tag);
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                bool own = GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Own", "Gives this room sounds of its own: a copy of what is heard now."), EditorStyles.miniButton);
                SoundListening.Button(SMEditorGUI.Middle(row.Right(40f)), SoundListening.ClipOf(heard));
                EditorGUI.LabelField(row.rest, name, heard != null ? $"\"{heard.name}\"" : "like the dungeon");
                if (own)
                    AddRoom(list, role, role == AreaRole.Custom ? tag : "", SoundListening.Copy(heard, table, $"{name0} {name}"));
            }
            var add = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(add.Left(110f), SMEditorGUI.Text("Add A Room", "Any kind of room, or one with a tag of yours."), EditorStyles.miniButton))
                AddRoom(list, AreaRole.Boss, "", null);
        }

        private static void AddRoom(SerializedProperty list, AreaRole role, string tag, Soundscape s)
        {
            list.InsertArrayElementAtIndex(list.arraySize);
            SerializedProperty e = list.GetArrayElementAtIndex(list.arraySize - 1);
            e.FindPropertyRelative("role").intValue = (int)role;
            e.FindPropertyRelative("tag").stringValue = tag;
            e.FindPropertyRelative("sounds").objectReferenceValue = s;
        }
    }

    /// <summary>Inspector of a dungeon's sounds: the same as on the page Sound of the Dungeon Studio.</summary>
    [CustomEditor(typeof(DungeonSoundTable))]
    internal sealed class DungeonSoundTableEditor : Editor
    {
        private readonly SoundTableView view = new SoundTableView();
        private DungeonProfile of;

        private void OnEnable() => of = AssetDatabase.FindAssets("t:DungeonProfile").Select(g => AssetDatabase.LoadAssetAtPath<DungeonProfile>(AssetDatabase.GUIDToAssetPath(g)))
            .FirstOrDefault(p => p != null && p.sounds == target);

        private void OnDisable() => SoundListening.Stop();

        public override void OnInspectorGUI()
        {
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                SMEditorGUI.Explain(of != null ? $"The sounds of {of.name}." : "No dungeon uses it yet: put it into the Sounds of a dungeon profile.");
                view.Draw((DungeonSoundTable)target, of != null ? DungeonTypes.Of(of) : DungeonType.Classic, of);
            }
        }
    }
}
#endif
