#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Which dungeons a prefab stands in, at the end of its inspector: as the gate or the lever of a theme, as one of the chests of a
    /// loot table, as one of the props of a prop table - and a menu that puts it there.
    /// </summary>
    internal sealed class DungeonObjectPlaces
    {
        /// <summary>Where such a thing belongs.</summary>
        public readonly struct Kind
        {
            /// <summary>The places of a <see cref="DungeonTheme"/> it is made for, by the names of their fields.</summary>
            public readonly string[] Theme;
            public readonly bool Chest, Prop;

            public Kind(bool chest = false, bool prop = false, params string[] theme)
            {
                Theme = theme;
                Chest = chest;
                Prop = prop;
            }

            public bool Any => Chest || Prop || (Theme != null && Theme.Length > 0);
        }

        private sealed class Place
        {
            public string Says;
            public Object In;
            public Action TakeOut;
        }

        private static readonly FieldInfo[] themeFields = typeof(DungeonTheme).GetFields().Where(f => f.FieldType == typeof(GameObject)).ToArray();

        private readonly Component of;
        private readonly Kind kind;
        private readonly Action repaint;
        private List<Place> places;
        private GameObject found;
        private double lookAgain;

        public DungeonObjectPlaces(Component of, Kind kind, Action repaint)
        {
            this.of = of;
            this.kind = kind;
            this.repaint = repaint;
        }

        public void Draw(GameObject prefab, ref Action later)
        {
            if (Event.current.type == EventType.Layout && (places == null || found != prefab || (!Application.isPlaying && EditorApplication.timeSinceStartup >= lookAgain)))
            {
                lookAgain = EditorApplication.timeSinceStartup + 4.0;
                found = prefab;
                places = prefab != null ? Find(prefab) : new List<Place>();
            }
            places ??= new List<Place>();
            string note = places.Count == 0 ? "in none yet" : places.Count == 1 ? "in one place" : $"in {places.Count} places";
            if (!SMEditorGUI.Section("DungeonObject.Places", "In Generated Dungeons", note, true, "Which of the project's dungeons are built with it."))
                return;
            if (found == null)
            {
                SMEditorGUI.Explain("Only prefabs can be part of a dungeon that is made while the game runs. This one is not a prefab yet.");
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 21f), SMEditorGUI.Text("Make A Prefab Of It", "Asks where to save it. What stands in the scene is an instance of it from then on.")))
                    later += MakePrefab;
                return;
            }
            for (int i = 0; i < places.Count; i++)
            {
                Place p = places[i];
                Rect r = EditorGUILayout.GetControlRect(false, 20f);
                if (i % 2 == 0)
                    SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
                var row = new SMEditorGUI.Row(r);
                if (GUI.Button(SMEditorGUI.Middle(row.Right(18f, 2f)), SMEditorGUI.Text("×", "Not there any more. (The prefab itself stays.)"), SMEditorGUI.Cross))
                    later += () =>
                    {
                        SMEditorGUI.Change(p.In, "Take out " + found.name, p.TakeOut);
                        lookAgain = 0.0;
                    };
                if (GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Open", $"Shows '{p.In.name}'."), EditorStyles.miniButton))
                    later += () => SMEditorGUI.Show(p.In);
                GUI.Label(row.rest, SMEditorGUI.Text(p.Says, p.Says), SMEditorGUI.RowName);
            }
            var at = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
            Rect add = SMEditorGUI.Middle(at.Left(130f, 6f), 20f);
            if (EditorGUI.DropdownButton(add, SMEditorGUI.Text("Put It Into...", "Chooses a dungeon, and what it is there."), FocusType.Keyboard))
                Menu(add, found);
            if (places.Count == 0)
                GUI.Label(at.rest, SMEditorGUI.Text("No dungeon has it yet."), SMEditorGUI.MutedLine);
        }

        private void MakePrefab()
        {
            GameObject root = of.gameObject;
            string path = EditorUtility.SaveFilePanelInProject("Make a prefab", root.name, "prefab", "Where the prefab goes.", SMAssetsEditor.Folder(SMAssets.Dungeons));
            if (string.IsNullOrEmpty(path))
                return;
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, path, InteractionMode.UserAction);
            lookAgain = 0.0;
        }

        // ------------------------------------------------------------------ where it is

        private static List<Place> Find(GameObject prefab)
        {
            var all = new List<Place>();
            foreach (DungeonTheme t in SMEditorGUI.All<DungeonTheme>())
                foreach (FieldInfo f in themeFields)
                    if (f.GetValue(t) as GameObject == prefab)
                    {
                        FieldInfo field = f;
                        all.Add(new Place { Says = $"The {DungeonThemeView.NameOf(f.Name).ToLowerInvariant()} of '{t.name}'", In = t, TakeOut = () => field.SetValue(t, null) });
                    }
            foreach (DungeonLootTable t in SMEditorGUI.All<DungeonLootTable>())
                foreach (LootEntry e in t.entries)
                    if (e != null && e.prefab == prefab)
                    {
                        LootEntry entry = e;
                        all.Add(new Place { Says = $"'{e.name}' of the chests in '{t.name}'", In = t, TakeOut = () => t.entries.Remove(entry) });
                    }
            foreach (DungeonPropTable t in SMEditorGUI.All<DungeonPropTable>())
                foreach (PropEntry e in t.entries)
                    if (e != null && (e.prefab == prefab || (e.variants != null && e.variants.Contains(prefab))))
                    {
                        PropEntry entry = e;
                        all.Add(new Place
                        {
                            Says = $"'{e.name}' of the props in '{t.name}'", In = t, TakeOut = () =>
                            {
                                entry.variants = entry.variants?.Where(v => v != prefab).ToList();
                                if (entry.prefab != prefab)
                                    return;
                                bool others = entry.variants != null && entry.variants.Count > 0;
                                entry.prefab = others ? entry.variants[0] : null;
                                if (others)
                                    entry.variants.RemoveAt(0);
                                else if (entry.placeholder == DungeonPrimitive.None)
                                    t.entries.Remove(entry);
                            },
                        });
                    }
            return all;
        }

        // ------------------------------------------------------------------ putting it somewhere

        private void Menu(Rect under, GameObject prefab)
        {
            var menu = new GenericMenu();
            List<DungeonProfile> dungeons = SMEditorGUI.All<DungeonProfile>();
            foreach (DungeonProfile p in dungeons)
            {
                DungeonProfile d = p;
                string folder = d.name.Replace('/', '-') + "/";
                foreach (string field in kind.Theme ?? Array.Empty<string>())
                {
                    FieldInfo f = typeof(DungeonTheme).GetField(field);
                    GameObject there = d.theme != null ? f.GetValue(d.theme) as GameObject : null;
                    string instead = there != null && there != prefab ? $"  (instead of {there.name.Replace('/', '-')})" : "";
                    menu.AddItem(new GUIContent($"{folder}Its {DungeonThemeView.NameOf(field)}{instead}"), there == prefab, () => Do(() =>
                    {
                        DungeonTheme look = LookOf(d);
                        SMEditorGUI.Change(look, "Use " + prefab.name, () => f.SetValue(look, there == prefab ? null : prefab));
                    }));
                }
                if (kind.Chest)
                {
                    DungeonLootTable table = d.population != null ? d.population.loot : null;
                    menu.AddItem(new GUIContent(folder + "Another Of Its Chests"), false, () => Do(() =>
                    {
                        DungeonLootTable t = ChestsOf(d);
                        SMEditorGUI.Change(t, "Add " + prefab.name, () => t.entries.Add(new LootEntry { name = PropGuess.NameOf(prefab.name), prefab = prefab }));
                    }));
                    IEnumerable<string> names = table != null ? table.entries.Where(e => e != null).Select(e => e.name) : DungeonParts.BuiltInChests().Select(e => e.name);
                    foreach (string n in names.Distinct())
                    {
                        string name = n;
                        bool on = table != null && table.entries.Exists(e => e != null && e.name == name && e.prefab == prefab);
                        menu.AddItem(new GUIContent($"{folder}The Model Of '{name.Replace('/', '-')}'"), on, () => Do(() =>
                        {
                            DungeonLootTable t = ChestsOf(d);
                            LootEntry e = t.entries.Find(x => x != null && x.name == name);
                            if (e != null)
                                SMEditorGUI.Change(t, "Use " + prefab.name, () => e.prefab = on ? null : prefab);
                        }));
                    }
                }
                if (kind.Prop)
                    menu.AddItem(new GUIContent(folder + "Another Of Its Props"), false, () => Do(() =>
                    {
                        DungeonPropTable t = PropsOf(d);
                        SMEditorGUI.Change(t, "Add " + prefab.name, () => t.entries.Add(PropGuess.EntryFor(prefab, d.theme)));
                    }));
            }
            if (dungeons.Count == 0)
                menu.AddDisabledItem(new GUIContent("There Is No Dungeon Profile Yet"));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("A New Dungeon..."), false, () => DungeonCard.NewMenu(under, made => Do(() => { })));
            menu.DropDown(under);
        }

        private void Do(Action what)
        {
            what();
            lookAgain = 0.0;
            repaint();
        }

        // (A dungeon without a table or a look of its own gets one, with what it had without it.)
        private static DungeonTheme LookOf(DungeonProfile d)
        {
            if (d.theme == null)
                SMEditorGUI.Change(d, "Give it a look", () => d.theme = DungeonParts.Look(d));
            return d.theme;
        }

        private static DungeonLootTable ChestsOf(DungeonProfile d)
        {
            if (d.population.loot == null)
                SMEditorGUI.Change(d, "Give it chests", () => d.population.loot = DungeonParts.Chests(d));
            return d.population.loot;
        }

        private static DungeonPropTable PropsOf(DungeonProfile d)
        {
            if (d.population.props == null)
                SMEditorGUI.Change(d, "Give it props", () => d.population.props = DungeonParts.Props(d));
            return d.population.props;
        }
    }
}
#endif
