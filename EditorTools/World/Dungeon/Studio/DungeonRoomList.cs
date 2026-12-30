#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// The special rooms of a dungeon (the role rules of a <see cref="DungeonProfile"/>): each with a picture, where it is and how
    /// often; the chosen one with all its settings in plain words, the shapes it may have and what stands in it.
    /// </summary>
    internal sealed class DungeonRoomList : EntryView
    {
        private DungeonProfile profile;

        /// <summary>Shows what stands in a room of this role and tag (null = there is no place to show it).</summary>
        public Action<AreaRole, string> showProps;

        public DungeonRoomList(Action repaint) : base(repaint)
        {
        }

        public void Set(DungeonProfile of)
        {
            profile = of;
            if (of != null && of.roles == null)
                of.roles = new List<RoleRule>();
            SetOwner(of, "roles");
        }

        private PropLook Look => PropLook.Of(DungeonTypes.Of(profile), profile.theme);

        /// <summary>Chooses the rule rooms with this role (and tag) come from. False = there is none.</summary>
        public bool Show(AreaRole role, string tag)
        {
            if (profile == null)
                return false;
            string own = tag ?? "";
            int at = profile.roles.FindIndex(r => r != null && r.role == role && (string.IsNullOrEmpty(r.tag) ? r.name : r.tag) == own);
            if (at < 0)
                at = profile.roles.FindIndex(r => r != null && r.role == role);
            if (at >= 0)
                Reveal(at);
            return at >= 0;
        }

        // ------------------------------------------------------------------ lines

        protected override IList Entries => profile != null ? profile.roles : null;

        private static bool IsOn(RoleRule r) => r.enabled && r.maxTotal != 0 && (r.required || (r.chance > 0f && r.perFloor.max > 0));

        protected override EntryRow RowOf(int index)
        {
            RoleRule r = profile.roles[index];
            var row = new EntryRow
            {
                Name = DungeonWords.NameOf(r),
                Sentence = DungeonWords.Sentence(r),
                Picture = PropPictures.Of(DungeonWords.SignOf(r.role), 0, Look),
                Strip = DungeonPreviewTexture.RoleColor(r.role, new Color32(100, 200, 200, 255)),
                On = IsOn(r),
                Bar = r.required ? 1f : r.chance,
                BarText = r.required ? "always" : SMEditorGUI.Percent(r.chance),
                BarTip = r.required ? "There has to be one: a dungeon where it finds no place is made anew." : "The chance on each floor it may be on.",
                BarColor = SMEditorGUI.Accent,
                Problem = IsOn(r) ? ProblemOf(r) : null,
            };
            ShowCount(ref row, DungeonWords.NameOf(r));
            return row;
        }

        /// <summary>What keeps this room out of dungeons - or, when it has to be there, dungeons from being made.</summary>
        private string ProblemOf(RoleRule r)
        {
            int fewest = Mathf.Max(1, profile.floorCount.x), most = Mathf.Max(fewest, profile.floorCount.y);
            string floors = fewest == most ? $"{most} floor{(most == 1 ? "" : "s")}" : $"{fewest}-{most} floors";
            if (r.maxFloor >= 0 && r.maxFloor < r.minFloor)
                return $"No floor is from {r.minFloor} on and up to {r.maxFloor}.";
            if (r.minFloor >= most)
                return $"Only from floor {r.minFloor} on, but this dungeon has {floors} (the top one is 0).";
            if (r.lastFloorOnly && r.maxFloor >= 0 && r.maxFloor < fewest - 1)
                return $"Only on the last floor, but not below floor {r.maxFloor}: this dungeon has {floors}.";
            if (!r.required)
                return null;
            if (r.minFloor >= fewest)
                return $"It has to be there, from floor {r.minFloor} on - but a dungeon may have only {fewest} floor{(fewest == 1 ? "" : "s")}: that one can't be made.";
            if (r.lastFloorOnly && r.maxFloor >= 0 && r.maxFloor < most - 1)
                return $"It has to be on the last floor, but not below floor {r.maxFloor}: a dungeon of {most} floors can't be made.";
            return null;
        }

        protected override string NameOf(object entry) => DungeonWords.NameOf((RoleRule)entry);

        protected override void Rename(object entry, string name) => ((RoleRule)entry).name = name;

        protected override void Switch(object entry, bool on)
        {
            var r = (RoleRule)entry;
            r.enabled = on;
            if (!on || IsOn(r))
                return;
            // (It was off by a chance or a number of 0.)
            if (r.maxTotal == 0)
                r.maxTotal = -1;
            if (r.chance <= 0f)
                r.chance = DungeonProfile.DefaultRoles().Find(d => d.role == r.role)?.chance ?? 0.5f;
            if (r.perFloor.max <= 0)
                r.perFloor = new IntRange(0, 1);
        }

        protected override string Nothing => "No special rooms: only ordinary ones.\nAdd some with the button below.";
        protected override string Tip => "Adds a special room.";
        protected override string Summary
        {
            get
            {
                int on = profile.roles.Count(r => r != null && IsOn(r));
                return on == profile.roles.Count ? $"{on} special rooms" : $"{on} of {profile.roles.Count} in use";
            }
        }

        protected override void DrawNotes()
        {
            if (!profile.roles.Exists(r => r != null && r.role == AreaRole.Boss && IsOn(r)) && SMEditorGUI.Note("There is no boss room.", MessageType.Info, "Add One"))
                Later(() => AddEntries(Ready(AreaRole.Boss)));
        }

        // ------------------------------------------------------------------ the chosen one

        protected override void DrawEntry(SerializedProperty p, int index)
        {
            RoleRule r = profile.roles[index];
            Rect area = EditorGUILayout.GetControlRect(false, 58f);
            var picture = new Rect(area.x, area.y, 58f, 58f);
            PropPictures.Draw(picture, PropPictures.Of(DungeonWords.SignOf(r.role), 0, Look));
            SMEditorGUI.Paint(new Rect(picture.x, picture.yMax - 3f, picture.width, 3f), DungeonPreviewTexture.RoleColor(r.role, new Color32(100, 200, 200, 255)));
            var right = new Rect(picture.xMax + 8f, area.y, area.width - picture.width - 8f, 18f);
            NameField(right, p.FindPropertyRelative("name"), "Its name in this list and in reports.");
            GUI.Label(new Rect(right.x, right.y + 20f, right.width, 38f), DungeonWords.Meaning(r.role), SMEditorGUI.Muted);

            string wrong = ProblemOf(r);
            if (wrong != null)
                SMEditorGUI.Note(wrong, r.required ? MessageType.Error : MessageType.Warning);

            string was = DungeonWords.Of(r.role);
            DungeonFields.Role(p.FindPropertyRelative("role"), "What It Is", "Its role decides what is in it: mobs, chests, props and what happens there.", null, to => Named(r, was, to));
            SerializedProperty tag = p.FindPropertyRelative("tag");
            if (r.role == AreaRole.Custom || !string.IsNullOrEmpty(tag.stringValue))
                EditorGUILayout.PropertyField(tag, new GUIContent("Tag"));

            DrawHowMany(r, p);
            DrawWhere(r, p);
            DrawShape(r, p);
            DrawContents(r);
        }

        /// <summary>A room that was called what it is gets the name of what it has become.</summary>
        private void Named(RoleRule r, string was, AreaRole to)
        {
            string now = DungeonWords.NameOf(r);
            if (now != was && !DungeonProfile.DefaultRoles().Exists(d => d.name == now))
                return;
            r.name = "";
            Change("Change a room", () => r.name = Free(DungeonWords.Of(to)));
        }

        private static void DrawHowMany(RoleRule r, SerializedProperty p)
        {
            if (!SMEditorGUI.Section("Room.HowMany", "How Many", null, true))
                return;
            SerializedProperty required = p.FindPropertyRelative("required"), last = p.FindPropertyRelative("lastFloorOnly");
            EditorGUILayout.PropertyField(required, new GUIContent("Always There"));
            using (new EditorGUI.DisabledScope(required.boolValue))
                DungeonFields.Chance(p.FindPropertyRelative("chance"), "Chance On A Floor");
            DungeonFields.Range(p.FindPropertyRelative("perFloor"), "On Each Floor", "How many a floor gets when it gets any: between these two.", r.required ? "but at least 1" : r.perFloor.min == 0 && r.chance > 0f ? (SMEditorGUI.Width < 380f ? "none: " : "none on ") + SMEditorGUI.Percent(1f - r.chance * (1f - 1f / (r.perFloor.max + 1f))) + (SMEditorGUI.Width < 380f ? "" : " of the floors") : null);
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("In The Dungeon", "At most this many in all of it (∞ = as many as the floors give).")));
            GUI.Label(row.Left(40f), "at most", SMEditorGUI.MutedLine);
            SMEditorGUI.Last(row.Left(46f), p.FindPropertyRelative("maxTotal"), 0, "At most this many in the whole dungeon (∞ = no limit).");
            using (new EditorGUI.DisabledScope(last.boolValue))
                DungeonFields.Floors(p.FindPropertyRelative("minFloor"), p.FindPropertyRelative("maxFloor"));
            EditorGUILayout.PropertyField(last, new GUIContent("Last Floor Only"));
        }

        private static void DrawWhere(RoleRule r, SerializedProperty p)
        {
            if (!SMEditorGUI.Section("Room.Where", "Where", DungeonWords.RoomPlaces[DungeonWords.IndexOf(r.placement)].name))
                return;
            SerializedProperty placement = p.FindPropertyRelative("placement"), size = p.FindPropertyRelative("size");
            int now = DungeonWords.IndexOf((RolePlacement)placement.intValue);
            int next = EditorGUILayout.Popup(SMEditorGUI.Text("Place", "Which rooms it may be."), now, DungeonWords.RoomPlaceNames);
            if (next != now)
                placement.intValue = (int)DungeonWords.RoomPlaces[next].placement;
            SMEditorGUI.Explain(DungeonWords.RoomPlaces[next].meaning);
            using (new EditorGUI.DisabledScope((RolePlacement)placement.intValue == RolePlacement.EndOfMainPath))
                DungeonFields.Progress(p.FindPropertyRelative("progress"));
            EditorGUILayout.PropertyField(size, new GUIContent("Size"));
            SerializedProperty least = p.FindPropertyRelative("minCells");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Not Smaller Than", SMEditorGUI.TooltipOf(least))));
            SMEditorGUI.Whole(row.Left(46f), least, 0, SMEditorGUI.TooltipOf(least));
            GUI.Label(row.rest, least.intValue <= 0 ? "cells: any size" : $"cells, about {Mathf.Ceil(Mathf.Sqrt(least.intValue)):0} × {Mathf.Ceil(Mathf.Sqrt(least.intValue)):0}", SMEditorGUI.MutedLine);
            DungeonFields.Zones(p.FindPropertyRelative("styles"));
        }

        // ------------------------------------------------------------------ its shape

        private void DrawShape(RoleRule r, SerializedProperty p)
        {
            int shapes = r.templates == null ? 0 : r.templates.Count(t => t != null);
            if (!SMEditorGUI.Section("Room.Shape", "What It Is Built Like", shapes == 0 ? null : shapes == 1 ? "1 shape" : $"{shapes} shapes"))
                return;
            SerializedProperty ceiling = p.FindPropertyRelative("ceilingHeight"), templates = p.FindPropertyRelative("templates");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Ceiling", SMEditorGUI.TooltipOf(ceiling))));
            SMEditorGUI.Number(row.Left(46f), ceiling, SMEditorGUI.TooltipOf(ceiling));
            GUI.Label(row.Left(ceiling.floatValue > 0f ? 18f : 50f), ceiling.floatValue > 0f ? "m" : "= usual", SMEditorGUI.MutedLine);
            SerializedProperty vaulted = p.FindPropertyRelative("vaulted");
            vaulted.boolValue = GUI.Toggle(row.rest, vaulted.boolValue, SMEditorGUI.Text(" vaulted", SMEditorGUI.TooltipOf(vaulted)));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("secretEntrance"), new GUIContent("By Secret Doors"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("hiddenRoom"), new GUIContent("Hides A Room"));

            // Shapes of its own.
            GUILayout.Space(2f);
            GUILayout.Label(SMEditorGUI.Text("Shapes", "Room templates: this room gets the shape of one of them. It goes inside the room that was chosen, or that grows into the rock around it."), EditorStyles.boldLabel);
            for (int i = 0; i < templates.arraySize; i++)
                if (ShapeRow(templates.GetArrayElementAtIndex(i)))
                {
                    int at = i;
                    Later(() => Change("Take out a shape", () => r.templates = r.templates.Where((_, k) => k != at).ToArray()));
                }
            List<RoomTemplate> dropped = SMEditorGUI.DropZone<RoomTemplate>(shapes == 0 ? "Drop room templates here for a shape of its own" : "Drop more room templates here", 26f);
            if (dropped != null)
                Later(() => AddShapes(r, dropped));
            using (new EditorGUILayout.HorizontalScope())
            {
                if (EditorGUILayout.DropdownButton(SMEditorGUI.Text("Add A Shape"), FocusType.Passive))
                    ShapeMenu(GUILayoutUtility.GetLastRect(), r);
                if (GUILayout.Button(SMEditorGUI.Text("Paint A New One", "Makes a room template for this room and opens it.")))
                    Later(() => NewShape(r));
            }
            if (shapes > 0)
                SMEditorGUI.Explain(r.required && r.placement == RolePlacement.EndOfMainPath
                    ? "It stands before the exit, and the way out leads through it. (Towers, undercities, islands and dens have a place of their own for it.)"
                    : "Rooms with a place for it are chosen first. Where there is none, the room keeps its own shape.");

            SerializedProperty pieces = p.FindPropertyRelative("pieces");
            pieces.isExpanded = EditorGUILayout.Foldout(pieces.isExpanded, SMEditorGUI.Text("Its Own Walls, Floor And Pillars" + (r.pieces != null && r.pieces.IsUsed ? " (set)" : ""), SMEditorGUI.TooltipOf(pieces)), true);
            if (pieces.isExpanded)
                using (new EditorGUI.IndentLevelScope())
                    DungeonFields.Children(pieces);
        }

        /// <summary>A line with a template; returns whether it is to be taken out.</summary>
        private static bool ShapeRow(SerializedProperty template)
        {
            var t = template.objectReferenceValue as RoomTemplate;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 34f));
            PropPictures.Draw(row.Left(34f, 6f), t != null ? RoomPlan.PictureOf(t) : null);
            bool gone = GUI.Button(SMEditorGUI.Middle(row.Right(18f, 2f)), SMEditorGUI.Text("×", "Take it out"), SMEditorGUI.Cross);
            if (t != null && GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Open", "Shows it in the Inspector, to paint on."), EditorStyles.miniButton))
                SMEditorGUI.Show(t);
            var line = new Rect(row.rest.x, row.rest.y, row.rest.width, 17f);
            GUI.Label(line, t != null ? t.name : "(gone)", SMEditorGUI.RowName);
            line.y += 16f;
            GUI.Label(line, t != null ? RoomPlan.Describe(t) : "The template it had does not exist any more.", SMEditorGUI.MutedLine);
            return gone;
        }

        private void ShapeMenu(Rect under, RoleRule r)
        {
            var menu = new GenericMenu();
            List<RoomTemplate> all = SMEditorGUI.All<RoomTemplate>();
            if (all.Count == 0)
                menu.AddDisabledItem(new GUIContent("There Are No Room Templates Yet"));
            foreach (RoomTemplate t in all)
            {
                bool has = r.templates != null && Array.IndexOf(r.templates, t) >= 0;
                menu.AddItem(new GUIContent(t.name.Replace('/', '-')), has, () =>
                {
                    if (has)
                        Change("Take out a shape", () => r.templates = r.templates.Where(o => o != t).ToArray());
                    else
                        AddShapes(r, new List<RoomTemplate> { t });
                });
            }
            menu.DropDown(under);
        }

        private void AddShapes(RoleRule r, List<RoomTemplate> more) =>
            Change("Add a shape", () => r.templates = (r.templates ?? new RoomTemplate[0]).Where(t => t != null).Concat(more).Distinct().ToArray());

        private void NewShape(RoleRule r)
        {
            int side = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(49, r.minCells))), 7, 15);
            var t = ScriptableObject.CreateInstance<RoomTemplate>();
            t.shapeMask = RoomPlan.Shapes[0].make(side, side).Write();
            t.styles = r.styles == ZoneMask.None ? ZoneMask.All : r.styles;
            AssetDatabase.CreateAsset(t, DungeonParts.PathFor(profile, $"{DungeonWords.NameOf(r)} Plan"));
            AddShapes(r, new List<RoomTemplate> { t });
            SMEditorGUI.Show(t);
        }

        // ------------------------------------------------------------------ what is in it

        private readonly List<(string name, Texture picture)> inside = new List<(string, Texture)>();
        private readonly List<PropInfo> insideProps = new List<PropInfo>();
        private (DungeonProfile, int, int, AreaRole, string) insideOf;

        private void DrawContents(RoleRule r)
        {
            if (!SMEditorGUI.Section("Room.Inside", "What Stands In It"))
                return;
            string tag = string.IsNullOrEmpty(r.tag) && r.role == AreaRole.Custom ? r.name : r.tag ?? "";
            if (Event.current.type == EventType.Layout || inside.Count == 0)
                LookInside(r.role, tag);
            if (insideProps.Count == 0)
                SMEditorGUI.Explain(r.role == AreaRole.Custom
                    ? $"Nothing of its own yet, only what every room has. Give props the tag \"{(tag.Length > 0 ? tag : "...")}\" to put them here."
                    : "Nothing of its own, only what every room has.");
            else
            {
                const float side = 46f;
                int across = Mathf.Max(1, Mathf.FloorToInt((SMEditorGUI.Width + 3f) / (side + 3f))), rows = Mathf.Min(2, (inside.Count + across - 1) / across);
                Rect area = EditorGUILayout.GetControlRect(false, rows * (side + 3f));
                for (int i = 0; i < inside.Count && i < rows * across; i++)
                {
                    var at = new Rect(area.x + i % across * (side + 3f), area.y + i / across * (side + 3f), side, side);
                    PropPictures.Draw(at, inside[i].picture);
                    int more = inside.Count - rows * across;
                    if (more > 0 && i == rows * across - 1)
                    {
                        SMEditorGUI.Paint(at, new Color(0f, 0f, 0f, 0.55f));
                        GUI.Label(at, $"+{more + 1}", SMEditorGUI.Centred);
                    }
                    SMEditorGUI.Tip(at, inside[i].name);
                }
            }
            if (showProps != null && GUILayout.Button(SMEditorGUI.Text("Show Them In The Props", "Everything that may stand in this room, to change it.")))
                Later(() => showProps(r.role, tag));
        }

        /// <summary>The props that are for this room in particular.</summary>
        private void LookInside(AreaRole role, string tag)
        {
            DungeonPropTable table = profile.population != null ? profile.population.props : null;
            var now = (profile, EditorUtility.GetDirtyCount(profile), table != null ? EditorUtility.GetDirtyCount(table) : 0, role, tag);
            DungeonType type = DungeonTypes.Of(profile);
            if (!insideOf.Equals(now))
            {
                insideOf = now;
                insideProps.Clear();
                insideProps.AddRange(CompiledProfile.PropsOf(profile.population ?? new PopulationSettings(), profile.theme, type, false)
                    .Where(p => p.Dedicated && p.Chance > 0f && p.Suits(role, tag)));
                // (What is for a few rooms only says more about them than what is for many.)
                insideProps.Sort((a, b) => a.Roles.Length != b.Roles.Length ? a.Roles.Length.CompareTo(b.Roles.Length) : a.Index.CompareTo(b.Index));
            }
            inside.Clear();
            PropLook look = Look;
            var seen = new HashSet<(Object, DungeonPrimitive)>();
            foreach (PropInfo p in insideProps)
                if (seen.Add((p.Prefab, p.Placeholder)))
                    inside.Add((p.Name, p.Prefab != null ? PropPictures.Of(p.Prefab) : PropPictures.Of(p.Placeholder, 0, look)));
        }

        // ------------------------------------------------------------------ menus

        private static RoleRule Ready(AreaRole role) => DungeonProfile.DefaultRoles().Find(r => r.role == role) ?? new RoleRule { name = DungeonWords.Of(role), role = role, chance = 0.3f };

        protected override void Add(GenericMenu menu, Rect under)
        {
            foreach ((string group, AreaRole[] list) in DungeonWords.RolesToGive)
                foreach (AreaRole role in list)
                {
                    if (role == AreaRole.Custom)
                        continue;
                    bool has = profile.roles.Exists(r => r != null && r.role == role);
                    menu.AddItem(new GUIContent($"{group}/{DungeonWords.Of(role)}"), has, () =>
                    {
                        RoleRule r = Ready(role);
                        r.name = Free(r.name);
                        AddEntries(r);
                    });
                }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("A Room Of Your Own..."), false, () => TextPopup.Open(under, "What is it called?", name => AddEntries(new RoleRule
            {
                name = Free(name), role = AreaRole.Custom, tag = name, chance = 0.5f, placement = RolePlacement.OffMainPath, size = SizePreference.Medium, minCells = 20,
            })));
        }

        protected override void Tools(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Try It: Count Them In 12 Dungeons"), false, Try);
            menu.AddSeparator("");
            RoleRule[] missing = DungeonProfile.DefaultRoles().Where(d => !profile.roles.Exists(r => r != null && r.role == d.role)).ToArray();
            Item(menu, missing.Length > 0 ? $"Add The {missing.Length} That Are Missing" : "Add Those That Are Missing", missing.Length > 0, () => AddEntries(missing.Cast<object>().ToArray()));
            menu.AddItem(new GUIContent("Sort/By Name"), false, () => Change("Sort", () => profile.roles = profile.roles.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).ToList()));
            menu.AddItem(new GUIContent("Sort/The Likely Ones First"), false, () => Change("Sort", () => profile.roles = profile.roles.OrderBy(r => IsOn(r) ? 0 : 1).ThenBy(r => r.required ? 0 : 1).ThenByDescending(r => r.chance).ToList()));
            menu.AddSeparator("");
            Item(menu, "Switch All On", profile.roles.Exists(r => !IsOn(r)), () => Change("Switch all on", () => profile.roles.ForEach(r => Switch(r, true))));
            Item(menu, "Switch All Off But The Boss", profile.roles.Exists(r => IsOn(r) && r.role != AreaRole.Boss), () => Change("Switch all off", () => profile.roles.ForEach(r => Switch(r, r.role == AreaRole.Boss))));
            Item(menu, "Take Out Those That Are Off", profile.roles.Exists(r => !IsOn(r)), () => Change("Take out", () => profile.roles.RemoveAll(r => !IsOn(r))));
            menu.AddItem(new GUIContent("Back To The Default List..."), false, () =>
            {
                if (EditorUtility.DisplayDialog("Special rooms", "Replace all special rooms of this dungeon with the default ones? (Undo works.)", "Replace", "Cancel"))
                    Change("Default rooms", () => profile.roles = DungeonProfile.DefaultRoles());
            });
        }

        // ------------------------------------------------------------------ trying

        protected override DungeonProfile ToTry(out bool madeForIt)
        {
            madeForIt = false;
            return profile;
        }

        protected override void Find(DungeonLayout layout, CompiledProfile compiled, Action<string> found)
        {
            foreach (FloorLayout f in layout.Floors)
                foreach (Area a in f.Areas)
                {
                    // Rules with the same role are told apart by their tag; those that have the same tag too can't be.
                    RoleRule by = a.Role == AreaRole.None || a.AnchorIndex >= 0 ? null
                        : profile.roles.Find(r => r != null && r.role == a.Role && IsOn(r) && (r.role == AreaRole.Custom || !string.IsNullOrEmpty(r.tag)) && a.Tag == (string.IsNullOrEmpty(r.tag) ? r.name : r.tag))
                          ?? profile.roles.Find(r => r != null && r.role == a.Role && IsOn(r));
                    if (by != null)
                        found(NameOf(by));
                }
        }
    }

    /// <summary>What the ordinary rooms of a dungeon are used for, as lines with pictures and shares.</summary>
    internal static class OrdinaryRooms
    {
        /// <summary>The fields of <see cref="PurposeSettings"/>, in the order of <see cref="RoomPurposes.All"/>.</summary>
        private static readonly string[] Weights = { "storeroom", "guardroom", "quarters", "dining", "study", "chapel", "burial", "workshop", "collapsed" };

        /// <summary>Draws them for a profile; the caller applies the changes.</summary>
        public static void Draw(SerializedObject of, PropLook look, Action<AreaRole, string> showProps = null)
        {
            SerializedProperty all = of.FindProperty("purposes"), chance = all.FindPropertyRelative("chance");
            SMEditorGUI.Explain("Rooms without a special role are furnished for something too: small dead ends become storerooms, large rooms dining rooms and chapels.");
            DungeonFields.Chance(chance, "Rooms With A Use");
            if (chance.floatValue <= 0f)
            {
                SMEditorGUI.Explain("They stay plain: torches, a few crates.");
                return;
            }
            float sum = 0f;
            foreach (string w in Weights)
                sum += Mathf.Max(0f, all.FindPropertyRelative(w).floatValue);
            for (int i = 0; i < Weights.Length; i++)
            {
                string use = RoomPurposes.All[i];
                SerializedProperty weight = all.FindPropertyRelative(Weights[i]);
                float now = Mathf.Max(0f, weight.floatValue);
                Rect line = EditorGUILayout.GetControlRect(false, 34f);
                SMEditorGUI.Paint(line, i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
                var row = new SMEditorGUI.Row(line);
                PropPictures.Draw(SMEditorGUI.Middle(row.Left(32f, 7f), 32f), PropPictures.Of(DungeonWords.SignOf(use), 0, look));
                SMEditorGUI.Number(row.Right(38f, 6f), weight, "How often, compared with the others. 0 = never.");
                SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(row.rest.width > 260f ? 74f : 46f, 6f), 15f), sum > 0f ? now / sum : 0f, now > 0f && sum > 0f ? SMEditorGUI.Percent(now / sum) : "never", null, "Its share of these rooms, before their size and place are looked at.");
                if (showProps != null && GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Props", "What stands in it."), EditorStyles.miniButton))
                    showProps(AreaRole.None, use);
                GUI.Label(new Rect(row.rest.x, line.y + 1f, row.rest.width, 17f), DungeonWords.OfTag(use), SMEditorGUI.RowName);
                GUI.Label(new Rect(row.rest.x, line.y + 17f, row.rest.width, 15f), SMEditorGUI.Text(DungeonWords.MeaningOf(use), DungeonWords.MeaningOf(use)), SMEditorGUI.MutedLine);
            }
        }
    }
}
#endif
