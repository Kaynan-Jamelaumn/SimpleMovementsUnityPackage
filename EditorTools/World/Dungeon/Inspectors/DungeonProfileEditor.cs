#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Inspector for a <see cref="DungeonProfile"/>: what kind of dungeon it is, what it is made of and what is wrong with it, then
    /// all of its settings in groups to open (see <see cref="DungeonPages"/>), and a map of a dungeon made from them. The same
    /// things, with more space around them, are in the <see cref="DungeonStudioWindow"/>.
    /// </summary>
    [CustomEditor(typeof(DungeonProfile))]
    public class DungeonProfileEditor : Editor
    {
        private const string Keys = "Profile";

        private DungeonPages pages;
        private DungeonMapView map;
        private DungeonRoomList special;
        private DungeonTrial trial;

        private void OnEnable()
        {
            map = new DungeonMapView(Repaint);
            map.Dungeon.Request = new DungeonRequest { seed = 12345 };
            pages = new DungeonPages(Repaint, Keys, false) { tried = map.Dungeon };
            Undo.undoRedoPerformed += Repaint;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Repaint;
            pages?.Dispose();
            special?.Dispose();
            map?.Dispose();
            pages = null;
            special = null;
            map = null;
        }

        public override void OnInspectorGUI()
        {
            var p = (DungeonProfile)target;
            if (p == null || pages == null)
                return;
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 26f), SMEditorGUI.Text("Open In The Dungeon Studio", "Everything about this dungeon in one window: its rooms, props, chests, mobs and look, beside a map that follows every change.")))
                    DungeonStudioWindow.Open(p);
                GUILayout.Space(4f);
                pages.Set(p);
                pages.Begin();
                pages.DrawKind();
                GUILayout.Space(2f);
                pages.DrawChecks();
                pages.DrawParts();
                pages.DrawInShort();

                Group("Floors");
                pages.DrawStyles();
                pages.DrawSizes();
                pages.DrawHeights();
                pages.DrawWays();
                pages.DrawStairs();

                Group("Rooms");
                DrawSpecialRooms(p);
                pages.DrawPurposes(null);
                pages.DrawRoomSizes();
                pages.DrawShapes();
                pages.DrawFurnishing();

                Group("What Is In Them");
                pages.DrawChestAmounts();
                pages.DrawMobAmounts();
                DungeonThingSettings things = p.things ?? new DungeonThingSettings();
                if (SMEditorGUI.Section(Keys + ".Things", "Things To Take", things.canBeTaken ? things.canBeGathered ? null : "no plants" : things.canBeGathered ? "only plants" : "nothing", false, "What players can take along from tables and shelves, and gather from the ground."))
                    pages.DrawThings();
                if (SMEditorGUI.Section(Keys + ".Books", "Books", p.books.fullness <= 0f ? "empty shelves" : null, false, "What there is to read on its shelves."))
                    pages.DrawBooks();
                if (SMEditorGUI.Section(Keys + ".Sound", "Sound", p.sounds == null ? "like its kind" : null, false, "Its theme song, floors, rooms, fights, doors."))
                    pages.DrawSound();

                Group("The Game");
                pages.DrawRules();
                pages.DrawTwists();
                pages.DrawBuilding();

                Group("To Look At");
                DrawMap(p);
                pages.DrawEverything();
                pages.End();
            }
        }

        private static void Group(string name)
        {
            GUILayout.Space(5f);
            GUILayout.Label(name, EditorStyles.miniBoldLabel);
        }

        /// <summary>The list of its special rooms, with the chosen one below.</summary>
        private void DrawSpecialRooms(DungeonProfile p)
        {
            int on = p.roles != null ? p.roles.Count(r => r != null && r.enabled) : 0;
            if (!SMEditorGUI.Section(Keys + ".Special", "Special Rooms", $"{on} kinds", false, "Boss, treasure, library...: how often there is one, where, how large, what shape."))
                return;
            // (The list edits the profile by itself.)
            pages.End();
            special ??= new DungeonRoomList(Repaint);
            special.Set(p);
            special.DrawStacked(7f);
            pages.Begin();
        }

        private void DrawMap(DungeonProfile p)
        {
            if (!SMEditorGUI.Section(Keys + ".Map", "A Map Of One", null, false, "A dungeon made from these settings. It is made anew whenever something is changed."))
                return;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 19f));
            if (GUI.Button(row.Left(64f), SMEditorGUI.Text("Another", "Another dungeon from the same settings."), EditorStyles.miniButton))
                map.Dungeon.Another();
            if (GUI.Button(row.Left(62f), SMEditorGUI.Text("Try 20", "Makes twenty dungeons and says how they came out."), EditorStyles.miniButton))
                trial = DungeonTrial.Run(p, map.Dungeon.Request, 20);
            DungeonLayout l = map.Layout;
            GUI.Label(row.rest, l == null ? "" : $"{l.Floors.Count} floor{(l.Floors.Count == 1 ? "" : "s")}, {l.Floors.Sum(f => f.Areas.Count)} rooms, {DungeonFigures.WayThrough(l):#,0} m to the exit", SMEditorGUI.MutedLine);
            map.DrawFloors();
            map.Draw(EditorGUILayout.GetControlRect(false, Mathf.Clamp(SMEditorGUI.Width * 0.86f, 200f, 460f)), p);
            SMEditorGUI.Caption(map.Caption);
            trial?.Draw();
        }
    }
}
#endif
