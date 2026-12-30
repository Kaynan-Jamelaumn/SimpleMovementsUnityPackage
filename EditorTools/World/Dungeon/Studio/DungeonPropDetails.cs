#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    // The chosen prop, large, and what is done to the list: adding, copying, switching off, giving prefabs.
    public sealed partial class DungeonPropBrowser
    {
        /// <summary>Changes the lists after the fields of this pass are done.</summary>
        private Action later;

        private void DrawDetails()
        {
            Line line = Chosen();
            PropEntry e = EntryOf(line);
            if (e == null)
                return;
            SerializedObject so = line.from == From.Table ? own : others;
            if (so.targetObject == null)
                return;
            so.Update();
            SerializedProperty entries = so.FindProperty("entries");
            if (line.index >= entries.arraySize)
                return;
            SerializedProperty p = entries.GetArrayElementAtIndex(line.index);

            if (line.from != From.Table)
                DrawOffer(line);
            else if (!line.here)
                SMEditorGUI.Explain($"Not in this kind of dungeon ({ObjectNames.NicifyVariableName(Kind.ToString())}): see Only In Some Dungeons.");
            using (new EditorGUI.DisabledScope(line.from != From.Table))
            {
                DrawPortrait(e, p);
                DrawPrefabs(e, p);
                DrawTake(e, p);
                DrawWhere(e, p);
                DrawHowMany(e, p);
                DrawWhen(p);
                DrawSize(e, p);
                DrawWork(e, p);
            }
            if (line.from == From.Table && so.ApplyModifiedProperties())
            {
                counts = null;
                if (table.entries[line.index] != null)
                    chosenName = table.entries[line.index].name;
            }
            if (later == null)
                return;
            Action now = later;
            later = null;
            now();
        }

        /// <summary>A prop that comes by itself: what can be done about it.</summary>
        private void DrawOffer(Line line)
        {
            SMEditorGUI.Explain(OriginOf(line) + (line.Used ? " To change it, take a copy of it into the table." : ""));
            if (!line.Used)
            {
                if (GUILayout.Button(SMEditorGUI.Text("Use It", "Puts it into the prop table.")))
                    later = () => Take(line, null);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(SMEditorGUI.Text("Change It", "Puts a copy into the prop table: it takes the place of this one.")))
                    later = () => Take(line, null);
                if (GUILayout.Button(SMEditorGUI.Text("Switch It Off", "Puts a copy with a chance of 0 into the prop table: it is not placed any more.")))
                    later = () => SwitchOn(line, false);
            }
        }

        // ------------------------------------------------------------------ what it looks like

        private void DrawPortrait(PropEntry e, SerializedProperty p)
        {
            float side = Mathf.Clamp(SMEditorGUI.Width * 0.42f, 110f, 190f);
            Rect area = EditorGUILayout.GetControlRect(false, side);
            var picture = new Rect(area.x, area.y, side, side);
            GameObject[] prefabs = Prefabs(e);
            bool has = PropModels.TryGet(e.placeholder, out PropModels.Model model);
            int versions = prefabs.Length > 0 ? prefabs.Length : has ? model.Versions : 1;
            version = ((version % versions) + versions) % versions;
            bool enabled = GUI.enabled;
            GUI.enabled = true;   // (looking is always allowed)
            if (prefabs.Length > 0)
                turntable.Draw(picture, prefabs[version]);
            else
                turntable.Draw(picture, e.placeholder, version, Look);

            var right = new Rect(picture.xMax + 8f, area.y, area.width - side - 8f, 18f);
            if (versions > 1)
            {
                var step = new SMEditorGUI.Row(new Rect(right.x, right.y + 46f, right.width, 18f));
                if (GUI.Button(step.Left(22f, 0f), "‹", EditorStyles.miniButtonLeft))
                    version--;
                if (GUI.Button(step.Left(22f, 6f), "›", EditorStyles.miniButtonRight))
                    version++;
                GUI.Label(step.rest, SMEditorGUI.Text($"version {(version + versions) % versions + 1} of {versions}", "Each one that is placed is one of them."), SMEditorGUI.MutedLine);
            }
            GUI.enabled = enabled;

            SerializedProperty name = p.FindPropertyRelative("name");
            EditorGUI.BeginChangeCheck();
            string text = EditorGUI.DelayedTextField(right, name.stringValue);
            if (EditorGUI.EndChangeCheck() && !string.IsNullOrWhiteSpace(text))
                name.stringValue = text.Trim();
            SMEditorGUI.Tip(right, "Its name in lists and reports. An entry with the name of a built-in prop takes that one's place.");
            var button = new Rect(right.x, right.y + 22f, right.width, 20f);
            if (EditorGUI.DropdownButton(button, SMEditorGUI.Text((prefabs.Length > 0 ? "like: " : "") + (has ? model.Name : "Nothing"), prefabs.Length > 0
                        ? "The built-in prop it behaves like: how it is arranged, what it blocks, what it does."
                        : "Choose another of the built-in models."), FocusType.Keyboard))
                Pick(button, p.FindPropertyRelative("placeholder"));
            GUI.Label(new Rect(right.x, right.y + (versions > 1 ? 68f : 46f), right.width, side - (versions > 1 ? 68f : 46f)), About(prefabs, model), SMEditorGUI.Muted);
        }

        private string About(GameObject[] prefabs, PropModels.Model model)
        {
            if (prefabs.Length > 0)
                return "Your prefab. It is measured when a dungeon is made, so rooms are furnished by its real size.";
            if (model == null)
                return "";
            string s = PropModelPicker.SizeOf(turntable.Size == Vector3.zero ? new Vector3(model.Box.Width, model.Box.Max.y, model.Box.Depth) : turntable.Size);
            if (model.Books)
                s += "\nReal books: to read, and to take along.";
            if (model.Top > 0f)
                s += "\nSmall things may stand on it.";
            if (model.Sized)
                s += model.Spans ? "\nAs wide as its passage." : "\nAs long as the room is high.";
            return s;
        }

        private void Pick(Rect under, SerializedProperty placeholder)
        {
            SerializedObject so = placeholder.serializedObject;
            string path = placeholder.propertyPath;
            PropModelPicker.Open(under, (DungeonPrimitive)placeholder.intValue, Look, kind =>
            {
                if (so.targetObject == null)
                    return;
                so.Update();
                SerializedProperty at = so.FindProperty(path);
                if (at != null)
                    at.intValue = (int)kind;
                so.ApplyModifiedProperties();
                version = 0;
                repaint();
            });
        }

        private static GameObject[] Prefabs(PropEntry e)
        {
            var all = new List<GameObject>();
            if (e.prefab != null)
                all.Add(e.prefab);
            if (e.variants != null)
                all.AddRange(e.variants.Where(v => v != null && !all.Contains(v)));
            return all.ToArray();
        }

        private void DrawPrefabs(PropEntry e, SerializedProperty p)
        {
            SerializedProperty prefab = p.FindPropertyRelative("prefab"), variants = p.FindPropertyRelative("variants");
            int count = Prefabs(e).Length;
            if (!SMEditorGUI.Section("Prop.Prefabs", "Your Own Model", count == 0 ? "none: the built-in one" : count == 1 ? "1 prefab" : $"{count} prefabs", count > 0))
                return;
            if (count > 0)
            {
                PrefabRow(e, p, prefab, count, () => TakeOut(p, -1));
                for (int i = 0; i < variants.arraySize; i++)
                {
                    int at = i;
                    PrefabRow(e, p, variants.GetArrayElementAtIndex(i), count, () => TakeOut(p, at));
                }
            }
            else if (BuiltInModel.Of(e.placeholder) is BuiltInModel model)
            {
                string path = p.propertyPath;
                if (GUILayout.Button(SMEditorGUI.Text(model.Versions > 1 ? $"Make Prefabs Of The {model.Versions} Built-In Ones" : "Make A Prefab Of The Built-In One",
                        "Saves the built-in model, all its versions, in the look of this dungeon and uses that here: prefabs you can change - their materials, their parts, what they do.")))
                    later = () => MakeOwn(path, model);
            }
            List<GameObject> dropped = SMEditorGUI.DropZone<GameObject>(count == 0 ? "Drop prefabs here to use them instead" : "Drop more prefabs here: each one placed is one of them", 28f, EditorUtility.IsPersistent);
            if (dropped != null)
            {
                AddPrefabs(prefab, variants, dropped);
                if (count == 0 && dropped.Count == 1 && PieceFit.ProblemOf(e, dropped[0], out float height) != null && !float.IsNaN(height))
                    p.FindPropertyRelative("heightOffset").floatValue = height;
            }
            if (count == 0)
                return;
            int same = lines.Count(l => l.Used && EntryOf(l) is PropEntry o && o != e && o.placeholder == e.placeholder && e.placeholder != DungeonPrimitive.None);
            if (same > 0 && GUILayout.Button(SMEditorGUI.Text($"Use {(count == 1 ? "It" : "Them")} For Every {Word(e.placeholder)} ({same} More)",
                    "Gives the same prefabs to all props of this dungeon that have the same built-in model.")))
                later = () => UseForAll(e);
            EditorGUILayout.PropertyField(p.FindPropertyRelative("addMechanics"), new GUIContent("Built-In Behaviour"));
        }

        /// <summary>Takes prefabs of the built-in model for a prop instead of the model itself.</summary>
        private void MakeOwn(string path, BuiltInModel model)
        {
            GameObject[] made = PropPrefabs.AllOf(model, Look);
            own.Update();
            SerializedProperty p = own.FindProperty(path);
            if (p == null)
                return;
            AddPrefabs(p.FindPropertyRelative("prefab"), p.FindPropertyRelative("variants"), made.Where(g => g != null).ToList());
            // (Of a prefab the table has to know how high its top is.)
            SerializedProperty top = p.FindPropertyRelative("topHeight");
            if (top.floatValue <= 0f)
                top.floatValue = model.Model.Top;
            own.ApplyModifiedProperties();
            if (made.Length > 0 && made[0] != null)
                EditorGUIUtility.PingObject(made[0]);
        }

        /// <summary>The same for many props at once: afterwards every model of the dungeon can be changed.</summary>
        private void MakeAllOwn(List<PropEntry> entries)
        {
            PropLook look = Look;
            List<BuiltInModel> models = entries.Select(e => BuiltInModel.Of(e.placeholder)).Distinct().ToList();
            int missing = PropPrefabs.Missing(models, true, look).Count;
            if (!EditorUtility.DisplayDialog("Make prefabs", $"{entries.Count} props of '{table.name}' get prefabs of their built-in models, in all versions, instead of the models themselves: {missing} new prefabs in {PropPrefabs.FolderOf(look)}.\n\nFrom then on you can change them. They keep the colours they have now, also when the look of the dungeon changes.", "Make Them", "Cancel"))
                return;
            PropPrefabs.Library(models, true, look, out _);
            SMEditorGUI.Change(table, "Use Prefabs Of The Built-In Models", () =>
            {
                foreach (PropEntry e in entries)
                {
                    BuiltInModel model = BuiltInModel.Of(e.placeholder);
                    List<GameObject> made = Enumerable.Range(0, model.Versions).Select(v => PropPrefabs.Existing(model, v, look)).ToList();
                    if (made.Contains(null))
                        continue;   // (it was stopped)
                    e.prefab = made[0];
                    e.variants = made.Skip(1).ToList();
                    if (e.topHeight <= 0f)
                        e.topHeight = model.Model.Top;
                }
            });
            Changed();
        }

        private static string Word(DungeonPrimitive kind) => PropModels.TryGet(kind, out PropModels.Model m) ? m.Name : ObjectNames.NicifyVariableName(kind.ToString());

        private void PrefabRow(PropEntry e, SerializedProperty entry, SerializedProperty prefab, int count, Action takeOut)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(row.Right(18f, 2f), SMEditorGUI.Text("×", "Take it out"), SMEditorGUI.Cross))
                takeOut();
            EditorGUI.BeginChangeCheck();
            Object o = EditorGUI.ObjectField(row.rest, prefab.objectReferenceValue, typeof(GameObject), false);
            if (EditorGUI.EndChangeCheck())
                prefab.objectReferenceValue = o;
            if (!(prefab.objectReferenceValue is GameObject g))
                return;
            if (PieceFit.ProblemOf(e, g, out float height) is not string wrong)
            {
                BooksRow(e, g, prefab.propertyPath);
                return;
            }
            bool raise = count == 1 && !float.IsNaN(height);
            if (!SMEditorGUI.Note(wrong, MessageType.Warning, raise ? "Put It On The Floor" : "Make A Copy That Fits", raise ? "Sets Above The Floor (below, with its size)." : PieceFit.Explain(PieceCure.Copy)))
                return;
            if (raise)
            {
                entry.FindPropertyRelative("heightOffset").floatValue = height;
                return;
            }
            string path = prefab.propertyPath;
            later = () =>
            {
                GameObject made = PieceFit.CopyFor(e, g, table);
                own.Update();
                own.FindProperty(path).objectReferenceValue = made;
                own.ApplyModifiedProperties();
            };
        }

        /// <summary>A bookcase or a lectern of one's own that does not know where its books are.</summary>
        private void BooksRow(PropEntry e, GameObject g, string path)
        {
            if (!PropModels.TryGet(e.placeholder, out PropModels.Model model) || !model.Books || g.GetComponentInChildren<BookShelf>(true) != null)
                return;
            string says = e.addMechanics ? "Its books can be read and taken, but where they stand is a guess." : "Its books cannot be read: it has no Book Shelf.";
            if (!SMEditorGUI.Note(says, e.addMechanics ? MessageType.Info : MessageType.Warning, "Find Its Boards", "Makes a copy of the prefab with a Book Shelf on it, whose boards are found in the model."))
                return;
            later = () =>
            {
                GameObject made = ShelfMaker.WithBoards(g, out string found);
                if (made == null)
                {
                    EditorUtility.DisplayDialog("Find Its Boards", found, "OK");
                    return;
                }
                own.Update();
                own.FindProperty(path).objectReferenceValue = made;
                own.ApplyModifiedProperties();
                EditorGUIUtility.PingObject(made);
            };
        }

        /// <summary>Takes a prefab out (-1 = the first); the others move up.</summary>
        private void TakeOut(SerializedProperty entry, int variant)
        {
            string path = entry.propertyPath;
            later = () =>
            {
                own.Update();
                SerializedProperty e = own.FindProperty(path), prefab = e.FindPropertyRelative("prefab"), variants = e.FindPropertyRelative("variants");
                if (variant < 0 && variants.arraySize > 0)
                {
                    prefab.objectReferenceValue = variants.GetArrayElementAtIndex(0).objectReferenceValue;
                    variant = 0;
                }
                else if (variant < 0)
                    prefab.objectReferenceValue = null;
                if (variant >= 0 && variant < variants.arraySize)
                {
                    variants.GetArrayElementAtIndex(variant).objectReferenceValue = null;   // (else deleting only empties it)
                    variants.DeleteArrayElementAtIndex(variant);
                }
                own.ApplyModifiedProperties();
            };
        }

        private static void AddPrefabs(SerializedProperty prefab, SerializedProperty variants, List<GameObject> more)
        {
            foreach (GameObject g in more)
            {
                if (prefab.objectReferenceValue == null)
                {
                    prefab.objectReferenceValue = g;
                    continue;
                }
                bool there = prefab.objectReferenceValue == g;
                for (int i = 0; i < variants.arraySize; i++)
                    there |= variants.GetArrayElementAtIndex(i).objectReferenceValue == g;
                if (there)
                    continue;
                variants.InsertArrayElementAtIndex(variants.arraySize);
                variants.GetArrayElementAtIndex(variants.arraySize - 1).objectReferenceValue = g;
            }
        }

        // ------------------------------------------------------------------ where it goes

        private void DrawWhere(PropEntry e, SerializedProperty p)
        {
            if (!SMEditorGUI.Section("Prop.Where", "Where It Goes", DungeonWords.Rooms(e, 2)))
                return;
            SerializedProperty placement = p.FindPropertyRelative("placement"), around = p.FindPropertyRelative("around");
            int at = DungeonWords.IndexOf((PropPlacement)placement.intValue);
            int to = EditorGUILayout.Popup(SMEditorGUI.Text("Place", "Where in a room or corridor it stands, lies or hangs."), at, DungeonWords.PlaceNames);
            if (to != at && to >= 0)
                placement.intValue = (int)DungeonWords.Places[to].Placement;
            var place = (PropPlacement)placement.intValue;
            SMEditorGUI.Explain(DungeonWords.Of(place).Meaning);
            if (place == PropPlacement.Around || place == PropPlacement.OnFurniture)
            {
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                Rect menu = row.Right(20f, 2f);
                EditorGUI.PropertyField(row.rest, around, new GUIContent(place == PropPlacement.Around ? "Around What" : "On What"));
                if (string.IsNullOrEmpty(around.stringValue))
                    GUI.Label(new Rect(row.rest.x + EditorGUIUtility.labelWidth + 5f, row.rest.y, row.rest.width, row.rest.height), place == PropPlacement.Around ? "the room's centrepiece" : "anything with a free top", SMEditorGUI.MutedLine);
                if (EditorGUI.DropdownButton(menu, SMEditorGUI.Text("", "Choose what."), FocusType.Keyboard, EditorStyles.miniPullDown))
                    AroundMenu(menu, around, place);
            }

            GUILayout.Space(3f);
            SerializedProperty roles = p.FindPropertyRelative("roles"), tag = p.FindPropertyRelative("areaTag"), either = p.FindPropertyRelative("roleOrTag");
            if (!DungeonWords.InCorridors(place))
            {
                EditorGUILayout.LabelField(SMEditorGUI.Text("Rooms", "The rooms it belongs in: special rooms by their role, ordinary ones by what they are used for."));
                DungeonFields.Rooms(roles, tag, "any room", OwnTags());
                if (roles.arraySize > 0 && !string.IsNullOrWhiteSpace(tag.stringValue))
                {
                    bool both = EditorGUILayout.Toggle(SMEditorGUI.Text("Both Must Fit", "On: only rooms that have one of the roles and one of the uses. Off: one of the two is enough."), !either.boolValue);
                    either.boolValue = !both;
                }
                EditorGUILayout.PropertyField(p.FindPropertyRelative("pattern"), new GUIContent("Arranged"));
                SMEditorGUI.Explain(DungeonWords.Of((PropPattern)p.FindPropertyRelative("pattern").intValue, e.placeholder));
            }
            DungeonFields.Zones(p.FindPropertyRelative("styles"));
        }

        /// <summary>The tags of the profile's role rules and room templates.</summary>
        private IEnumerable<string> OwnTags()
        {
            if (profile == null || profile.roles == null)
                yield break;
            foreach (RoleRule r in profile.roles)
            {
                if (r == null)
                    continue;
                foreach (string t in DungeonWords.Split(r.tag))
                    yield return t;
                foreach (RoomTemplate template in r.templates ?? Array.Empty<RoomTemplate>())
                    if (template != null)
                        foreach (string t in DungeonWords.Split(template.tag))
                            yield return t;
            }
        }

        private void AroundMenu(Rect under, SerializedProperty around, PropPlacement place)
        {
            SerializedObject so = around.serializedObject;
            string path = around.propertyPath;
            List<string> now = DungeonWords.Split(around.stringValue);
            var menu = new GenericMenu();
            void Add(string group, string name) => menu.AddItem(new GUIContent(group + name.Replace('/', ' ')), now.Contains(name), () =>
            {
                so.Update();
                SerializedProperty a = so.FindProperty(path);
                List<string> names = DungeonWords.Split(a.stringValue);
                if (!names.Remove(name))
                    names.Add(name);
                a.stringValue = string.Join(", ", names);
                so.ApplyModifiedProperties();
            });
            foreach (PropModels.Model m in PropModels.All)
                if (place == PropPlacement.OnFurniture ? m.Top > 0f : m.Box.Body == PropBody.Solid)
                    Add((place == PropPlacement.OnFurniture ? "" : "Every One Of A Model/" + m.Group + "/"), m.Kind.ToString());
            foreach (Line l in lines.Where(l => l.here && l.Used).OrderBy(l => l.name))
                if (EntryOf(l) is PropEntry o && (place == PropPlacement.OnFurniture ? o.topHeight > 0f : !DungeonWords.InCorridors(o.placement) && o.placement != PropPlacement.OnFurniture && o.placement != PropPlacement.Around))
                    Add(place == PropPlacement.OnFurniture ? "One Entry/" : $"One Entry/{char.ToUpperInvariant(l.name.Length > 0 ? l.name[0] : '-')}/", l.name);
            menu.DropDown(under);
        }

        // ------------------------------------------------------------------ how many

        private void DrawHowMany(PropEntry e, SerializedProperty p)
        {
            if (!SMEditorGUI.Section("Prop.Many", "How Many", DungeonWords.HowMany(e)))
                return;
            var place = (PropPlacement)p.FindPropertyRelative("placement").intValue;
            bool each = place == PropPlacement.OnFurniture || place == PropPlacement.Around, walls = place == PropPlacement.CorridorWall;
            EditorGUILayout.PropertyField(p.FindPropertyRelative("chance"), new GUIContent("Chance", ChanceMeans(e)));
            if (!walls)
            {
                DungeonFields.Range(p.FindPropertyRelative("perArea"), each ? "On Each" : DungeonWords.InCorridors(place) ? "In One Corridor" : "In One Room", "How many there are then: the least and the most.");
                if (!each)
                    EditorGUILayout.PropertyField(p.FindPropertyRelative("perHundredCells"), new GUIContent("More Per 100 Cells"));
            }
            EditorGUILayout.PropertyField(p.FindPropertyRelative("spacing"), new GUIContent(walls ? "One Every (Cells)" : "Apart (Cells)"));
            if (!walls && !each)
                EditorGUILayout.PropertyField(p.FindPropertyRelative("awayFromMobs"), new GUIContent("Away From Mobs"));
            if (e.chance > 0f && !walls && !each && !DungeonWords.InCorridors(place))
                SMEditorGUI.Explain($"A room of 40 cells ({40 * 2.25f:0} m²) has {Expected(e, 40)}, one of 120 cells {Expected(e, 120)}{(e.chance < 1f ? $" - in {e.chance * 100f:0} % of them" : "")}.");
        }

        private static string Expected(PropEntry e, int cells)
        {
            int more = Mathf.RoundToInt(e.perHundredCells * cells / 100f), a = e.perArea.min + more, b = Mathf.Max(e.perArea.min, e.perArea.max) + more;
            return a == b ? a.ToString() : $"{a}-{b}";
        }

        // ------------------------------------------------------------------ the rest

        private static void DrawWhen(SerializedProperty p)
        {
            if (!SMEditorGUI.Section("Prop.When", "Only In Some Dungeons", null, false, "The kinds of dungeon, the floors and the stretch of the way it is for."))
                return;
            EditorGUILayout.PropertyField(p.FindPropertyRelative("types"), new GUIContent("Kinds Of Dungeon"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("layouts"), new GUIContent("Floors Laid Out As"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("modifiers"), new GUIContent("Floors That Are"));
            DungeonFields.Floors(p.FindPropertyRelative("minFloor"), p.FindPropertyRelative("maxFloor"));
            DungeonFields.Progress(p.FindPropertyRelative("progress"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("mainPath"), new GUIContent("Main Path"));
        }

        private void DrawSize(PropEntry e, SerializedProperty p)
        {
            if (!SMEditorGUI.Section("Prop.Size", "Size, Height And Light", null, false))
                return;
            DungeonFields.Range(p.FindPropertyRelative("scale"), "Scale", "Each one is made a little smaller or larger by chance: between these two.");
            EditorGUILayout.PropertyField(p.FindPropertyRelative("heightOffset"), new GUIContent("Above The Floor (m)"));
            SerializedProperty top = p.FindPropertyRelative("topHeight");
            GameObject[] prefabs = Prefabs(e);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(top, new GUIContent("Free Top (m)"));
                using (new EditorGUI.DisabledScope(prefabs.Length == 0))
                    if (GUILayout.Button(SMEditorGUI.Text("Measure", prefabs.Length == 0 ? "The built-in models know theirs." : "Finds the height of its board."), EditorStyles.miniButton, GUILayout.Width(62f)))
                        top.floatValue = PropGuess.TopOf(prefabs[0]);
            }
            if (prefabs.Length > 0)
                SMEditorGUI.Explain(top.floatValue > 0f ? "Small things (candles, plates, books) may stand on it." : "Nothing stands on it.");
            else if (PropModels.TryGet(e.placeholder, out PropModels.Model m) && m.Top > 0f && top.floatValue <= 0f)
                SMEditorGUI.Explain($"The model's own: {m.Top:0.##} m.");
            if (prefabs.Length > 0 || (e.kind != PlacementKind.Light && !turntable.Lit))
                return;   // (prefabs bring their own lights)
            EditorGUILayout.PropertyField(p.FindPropertyRelative("lightColor"), new GUIContent("Light"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("lightRange"), new GUIContent("Light Range (m)"));
        }

        private static readonly HashSet<DungeonPrimitive> Traps = new HashSet<DungeonPrimitive>
        {
            DungeonPrimitive.SpikeTrap, DungeonPrimitive.FireTrap, DungeonPrimitive.BladeTrap, DungeonPrimitive.DartTrap, DungeonPrimitive.LogTrap, DungeonPrimitive.LavaPool,
            DungeonPrimitive.SporeVent, DungeonPrimitive.GasVent, DungeonPrimitive.Tripwire, DungeonPrimitive.PoisonPlant,
        };
        private static readonly HashSet<DungeonPrimitive> Containers = new HashSet<DungeonPrimitive>
        {
            DungeonPrimitive.Chest, DungeonPrimitive.Barrel, DungeonPrimitive.Crate, DungeonPrimitive.Urn, DungeonPrimitive.WineBarrel,
        };

        private void DrawWork(PropEntry e, SerializedProperty p)
        {
            GameObject prefab = PropPictures.PrefabOf(e.prefab, e.variants);
            bool drops = Containers.Contains(e.placeholder) || (prefab != null && (prefab.GetComponentInChildren<DungeonBreakable>(true) != null || prefab.GetComponentInChildren<DungeonChest>(true) != null));
            bool trap = e.kind == PlacementKind.Hazard || Traps.Contains(e.placeholder);
            if (!SMEditorGUI.Section("Prop.Work", "What It Does", drops ? "drops items" : trap ? "hurts" : ObjectNames.NicifyVariableName(e.kind.ToString()), drops || trap))
                return;
            EditorGUILayout.PropertyField(p.FindPropertyRelative("kind"), new GUIContent("Counts As"));
            EditorGUILayout.PropertyField(p.FindPropertyRelative("placeLast"), new GUIContent("Only Dressing"));
            if (drops)
                SMEditorGUI.AssetField(p.FindPropertyRelative("dropTable"), new GUIContent("Drops"), () => DungeonFields.NewDropTable(e.name), "Makes a drop table for it.");
            if (trap)
            {
                SerializedProperty t = p.FindPropertyRelative("trap");
                EditorGUILayout.PropertyField(t, new GUIContent("Trap", SMEditorGUI.TooltipOf(t)), true);
            }
        }

        // ------------------------------------------------------------------ what players take from it

        private static readonly string[] takes = { "What Lies On It", "Nothing", "The Prop Itself" };
        private static readonly string[] takesMean =
        {
            "Its mugs, bottles, candles, herbs: one by one, as real items.",
            "It is decoration.",
            "It goes into the bag as a whole, as the item below: a lute, a herb, a model of your own.",
        };

        private void DrawTake(PropEntry e, SerializedProperty p)
        {
            GameObject[] prefabs = Prefabs(e);
            IReadOnlyList<ThingsOn.Lot> on = prefabs.Length > 0 ? ThingsOn.Prefabs(prefabs) : ThingsOn.Model(e.placeholder);
            PropTake now = e.taking != null ? e.taking.take : PropTake.WhatLiesOnIt;
            int kinds = on.Count(l => l.CanBeTaken);
            string note = now == PropTake.TheWholeProp ? "itself" : now == PropTake.Nothing || kinds == 0 ? "nothing" : kinds == 1 ? on.First(l => l.CanBeTaken).Name : $"{kinds} kinds of things";
            if (!SMEditorGUI.Section("Prop.Take", "What Players Can Take", note, now != PropTake.WhatLiesOnIt || kinds > 0, "Mugs, bottles and bread on a table, herbs that grow there, or the prop as a whole: real items, that players take along."))
                return;
            SerializedProperty taking = p.FindPropertyRelative("taking");
            DungeonFields.Choice(taking.FindPropertyRelative("take"), "Players Take", takes, takesMean);
            if (now == PropTake.Nothing)
                return;
            if (now == PropTake.TheWholeProp)
            {
                FindList.Draw(taking.FindPropertyRelative("finds"), "Nobody has said yet which item it is: players cannot take it.", things: true);
                DungeonFields.Range(taking.FindPropertyRelative("count"), "How Many", SMEditorGUI.TooltipOf(taking.FindPropertyRelative("count")), "of it", 1);
                DungeonFields.Toggle(taking.FindPropertyRelative("stays"), "It Stays There", "The prop is still there afterwards (a bush whose berries were picked). Off = it is gone.");
                DungeonFields.Toggle(taking.FindPropertyRelative("grows"), "It Grows There", "The prompt says Gather, and it comes back in time (page Things: Plants Grow Back).");
                return;
            }
            if (on.Count > 0)
            {
                ThingsOn.Draw(on);
                if (kinds < on.Count)
                    SMEditorGUI.Explain("What stays is decoration until you say which item it is: click on it.");
                return;
            }
            if (prefabs.Length == 0)
            {
                SMEditorGUI.Explain("Nothing lies on it. (Chests and barrels: see What It Does.)");
                return;
            }
            string path = p.propertyPath;
            if (SMEditorGUI.Note(prefabs.Length == 1 ? "Your prefab does not say what lies on it." : "Your prefabs do not say what lies on them.", MessageType.Info, "Find It",
                    "Looks for parts whose names say what they are (Bottle_01, Mug, Apple) and makes copies of the prefabs with a Loose Things component on them. You can add one yourself too: Add Component ▸ SimpleMovements ▸ Loose Things."))
                later = () => FindThings(path);
        }

        /// <summary>Copies of a prop's prefabs that know what of them can be taken take their places.</summary>
        private void FindThings(string path)
        {
            own.Update();
            SerializedProperty e = own.FindProperty(path), variants = e.FindPropertyRelative("variants");
            int found = 0;
            void Of(SerializedProperty at)
            {
                if (!(at.objectReferenceValue is GameObject g) || g.GetComponentInChildren<LooseThings>(true) != null)
                    return;
                GameObject made = LooseThingsEditor.WithThings(g, out int count);
                if (made == null)
                    return;
                at.objectReferenceValue = made;
                found += count;
            }
            Of(e.FindPropertyRelative("prefab"));
            for (int i = 0; i < variants.arraySize; i++)
                Of(variants.GetArrayElementAtIndex(i));
            own.ApplyModifiedProperties();
            if (found == 0)
                EditorUtility.DisplayDialog("Find what lies on it", "None of its parts has a name that says what it is (Bottle_01, Mug, Apple).\n\nIf its things are objects of their own, add a Loose Things component to the prefab and drop them on it. If the whole prop is one thing, choose \"The Prop Itself\".", "OK");
            else if (e.FindPropertyRelative("prefab").objectReferenceValue is GameObject first)
                EditorGUIUtility.PingObject(first);
        }

        // ------------------------------------------------------------------ changing the list

        /// <summary>Has the profile a table? Offers to make one when it has not.</summary>
        private bool NeedTable()
        {
            if (table != null)
                return true;
            return EditorUtility.DisplayDialog("Prop table", $"'{(profile != null ? profile.name : "This dungeon")}' has no prop table of its own yet. Make one, with all the built-in props in it?", "Make It", "Cancel") && MakeTable();
        }

        private bool MakeTable()
        {
            if (profile == null)
                return false;
            DungeonPropTable made = DungeonParts.Props(profile);
            SMEditorGUI.Change(profile, "Make prop table", () =>
            {
                profile.population ??= new PopulationSettings();
                profile.population.props = made;
            });
            Set(profile);
            seenEdits = -1;
            List();
            return true;
        }

        /// <summary>A line's entry in the table: itself, or a copy that takes its place.</summary>
        private PropEntry Take(Line line, Action<PropEntry> change)
        {
            if (line.from == From.Table)
            {
                PropEntry e = EntryOf(line);
                if (e != null && change != null)
                    SMEditorGUI.Change(table, "Change prop", () => change(e));
                Changed();
                return e;
            }
            string name = line.name;
            if (!NeedTable())
                return null;
            PropEntry there = table.entries.Find(o => o != null && string.Equals(o.name, name, StringComparison.OrdinalIgnoreCase));
            if (there == null)
            {
                Line now = lines.Find(l => l.name == name);
                there = Copy(EntryOf(now ?? line));
                if (there == null)
                    return null;
                keepAll = true;   // (it must not chase the others of its room away)
                SMEditorGUI.Change(table, "Take prop into the table", () => table.entries.Add(there));
            }
            if (change != null)
                SMEditorGUI.Change(table, "Change prop", () => change(there));
            chosenFrom = From.Table;
            chosenIndex = table.entries.IndexOf(there);
            chosenName = there.name;
            Changed();
            return there;
        }

        private static PropEntry Copy(PropEntry e)
        {
            if (e == null)
                return null;
            var copy = new PropEntry();
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(e), copy);
            return copy;
        }

        private void Changed()
        {
            own?.Update();
            counts = null;
            repaint();
        }

        /// <summary>The chances of things that are switched off just now, for when they are switched on again.</summary>
        private static readonly Dictionary<string, float> chances = new Dictionary<string, float>();

        private void SwitchOn(Line line, bool on)
        {
            Take(line, e =>
            {
                if (!on)
                {
                    if (e.chance > 0f)
                        chances[e.name] = e.chance;
                    e.chance = 0f;
                }
                else if (e.chance <= 0f)
                    e.chance = chances.TryGetValue(e.name, out float was) ? was : 0.5f;
            });
        }

        private void LineMenu(Line line)
        {
            PropEntry e = EntryOf(line);
            var menu = new GenericMenu();
            if (line.from != From.Table)
                menu.AddItem(new GUIContent(line.Used ? "Change It (Copy Into The Table)" : "Use It (Put It Into The Table)"), false, () => Take(line, null));
            if (line.Used)
                menu.AddItem(new GUIContent(e.chance > 0f ? "Switch It Off" : "Switch It On"), false, () => SwitchOn(line, e.chance <= 0f));
            if (line.from == From.Table)
            {
                menu.AddItem(new GUIContent("Duplicate"), false, () => Duplicate(line.index));
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Take It Out Of The Table"), false, () => Remove(line.index));
            }
            menu.ShowAsContext();
        }

        private void Duplicate(int index)
        {
            PropEntry copy = Copy(table.entries[index]);
            string name = copy.name;
            for (int n = 2; table.entries.Exists(o => o != null && o.name == copy.name); n++)
                copy.name = $"{name} {n}";
            SMEditorGUI.Change(table, "Duplicate prop", () => table.entries.Insert(index + 1, copy));
            (chosenFrom, chosenIndex, chosenName) = (From.Table, index + 1, copy.name);
            Changed();
        }

        private void Remove(int index)
        {
            SMEditorGUI.Change(table, "Take out prop", () => table.entries.RemoveAt(index));
            Changed();
        }

        private void Add(IEnumerable<PropEntry> more)
        {
            var list_ = more.Where(e => e != null).ToList();
            if (list_.Count == 0 || !NeedTable())
                return;
            SMEditorGUI.Change(table, "Add props", () => table.entries.AddRange(list_));
            (chosenFrom, chosenIndex, chosenName) = (From.Table, table.entries.Count - 1, list_[list_.Count - 1].name);
            search = "";
            room = show = 0;
            Changed();
            Show(chosenIndex);
        }

        /// <summary>Scrolls to an entry once the list is read again.</summary>
        private void Show(int entry)
        {
            List();
            int at = shown.FindIndex(l => l.from == From.Table && l.index == entry);
            if (at >= 0)
                list.scroll.y = Mathf.Max(0f, (at - 2) * RowHeight);
        }

        private void AddMenu(Rect under)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("A Built-In Model..."), false, () => PropModelPicker.Open(under, DungeonPrimitive.None, Look, kind =>
            {
                if (kind == DungeonPrimitive.None)
                    return;
                // Placed as the built-in tables place it.
                PropInfo like = DungeonDefaults.Props(Theme).Concat(DungeonThemeProps.All()).FirstOrDefault(p => p.Placeholder == kind);
                PropEntry e = like != null ? DungeonSetupMenu.ToEntry(like) : new PropEntry { placeholder = kind };
                e.name = Free(Word(kind));
                e.types = DungeonTypeMask.Any;
                e.layouts = FloorStyleMask.Any;
                Add(new[] { e });
            }));
            List<GameObject> selected = SMEditorGUI.AssetsOf<GameObject>(Selection.objects, EditorUtility.IsPersistent);
            if (selected.Count > 0)
                menu.AddItem(new GUIContent($"The Selected Prefab{(selected.Count == 1 ? "" : $"s ({selected.Count})")}"), false, () => DropMenu(selected));
            else
                menu.AddDisabledItem(new GUIContent("The Selected Prefabs (Or Drop Them On The List)"));
            menu.AddItem(new GUIContent("An Empty Entry"), false, () => Add(new[] { new PropEntry { name = Free("New Prop"), chance = 0.5f, perArea = new IntRange(1, 1) } }));
            menu.ShowAsContext();
        }

        private string Free(string name)
        {
            string free = name;
            for (int n = 2; lines.Exists(l => string.Equals(l.name, free, StringComparison.OrdinalIgnoreCase)); n++)
                free = $"{name} {n}";
            return free;
        }

        /// <summary>What to do with prefabs that were dropped on the list.</summary>
        private void DropMenu(List<GameObject> prefabs)
        {
            var menu = new GenericMenu();
            DungeonPrimitive kind = PropGuess.KindOf(prefabs[0].name);
            string first = prefabs[0].name.Replace('/', ' ');
            menu.AddItem(new GUIContent(prefabs.Count == 1 ? $"Add '{first}'" : $"Add {prefabs.Count} Props, One For Each"), false, () =>
            {
                var made = new List<PropEntry>();
                foreach (GameObject g in prefabs)
                {
                    PropEntry e = PropGuess.EntryFor(g, Theme);
                    e.name = Free(e.name);
                    for (int n = 2; made.Exists(o => o.name == e.name); n++)
                        e.name = $"{e.name} {n}";
                    made.Add(e);
                }
                Add(made);
            });
            if (prefabs.Count > 1)
                menu.AddItem(new GUIContent($"Add One Prop With {prefabs.Count} Versions"), false, () =>
                {
                    PropEntry e = PropGuess.EntryFor(prefabs[0], Theme);
                    e.name = Free(e.name);
                    e.variants = prefabs.Skip(1).ToList();
                    Add(new[] { e });
                });
            int same = kind == DungeonPrimitive.None ? 0 : lines.Count(l => l.Used && EntryOf(l)?.placeholder == kind);
            if (same > 0)
                menu.AddItem(new GUIContent($"Use {(prefabs.Count == 1 ? "It" : "Them")} For Every {Word(kind)} ({same})"), false, () => UseForAll(kind, prefabs));
            Line at = Chosen();
            if (at != null)
                menu.AddItem(new GUIContent($"Use {(prefabs.Count == 1 ? "It" : "Them")} For '{at.name.Replace('/', ' ')}'"), false, () => Take(at, e => Give(e, prefabs)));
            menu.ShowAsContext();
        }

        private static void Give(PropEntry e, List<GameObject> prefabs)
        {
            e.prefab = prefabs[0];
            e.variants = prefabs.Skip(1).ToList();
            if (e.topHeight > 0f || DungeonDefaults.TopOf(e.placeholder) > 0f)
                e.topHeight = PropGuess.TopOf(prefabs[0]);
            PieceFit.PutOnTheFloor(e);
        }

        private void UseForAll(PropEntry e) => UseForAll(e.placeholder, Prefabs(e).ToList());

        /// <summary>Gives the same prefabs to every prop that has this built-in model; those that come by themselves are taken into the table for it.</summary>
        private void UseForAll(DungeonPrimitive kind, List<GameObject> prefabs)
        {
            if (prefabs.Count == 0 || !NeedTable())
                return;
            List();
            List<PropEntry> all = lines.Where(l => l.Used).Select(EntryOf).Where(o => o != null && o.placeholder == kind).ToList();
            keepAll = true;
            SMEditorGUI.Change(table, "Use prefabs for every " + Word(kind), () =>
            {
                foreach (PropEntry o in all)
                {
                    PropEntry e = o;
                    if (!table.entries.Contains(o))
                        table.entries.Add(e = Copy(o));
                    Give(e, prefabs);
                }
            });
            Changed();
        }

        private void ToolsMenu()
        {
            var menu = new GenericMenu();
            if (profile != null)
                menu.AddItem(new GUIContent("Count Them In Test Dungeons"), false, Count);
            else
                menu.AddDisabledItem(new GUIContent("Count Them In Test Dungeons (Open The Profile For This)"));
            menu.AddSeparator("");
            int missing = table == null ? 0 : DungeonDefaults.Props(Theme).Count(p => !table.entries.Exists(e => e != null && e.name == p.Name));
            Item($"Take All Built-In Props Into The Table ({missing})", missing > 0 || table == null, () =>
            {
                if (!NeedTable())
                    return;
                SMEditorGUI.Change(table, "Add built-in props", () => DungeonSetupMenu.AddMissingProps(table, Theme));
                Changed();
            });
            int theme = lines.Count(l => l.from == From.Theme);
            Item($"Take All Theme Props Into The Table ({theme})", theme > 0, () =>
            {
                if (!NeedTable())
                    return;
                List();
                SMEditorGUI.Change(table, "Add theme props", () => table.entries.AddRange(lines.Where(l => l.from == From.Theme).Select(l => Copy(EntryOf(l)))));
                Changed();
            });
            int off = table == null ? 0 : table.entries.Count(e => e != null && e.chance <= 0f), twins = table == null ? 0 : Twins().Count;
            menu.AddSeparator("");
            Item($"Take Out Entries That Are Exactly Like Theme Props ({twins})", twins > 0, () =>
            {
                List<PropEntry> same = Twins();
                SMEditorGUI.Change(table, "Take out props", () => table.entries.RemoveAll(same.Contains));
                Changed();
            });
            Item($"Take Out Those That Are Switched Off ({off})", off > 0, () =>
            {
                SMEditorGUI.Change(table, "Take out props", () => table.entries.RemoveAll(e => e != null && e.chance <= 0f));
                Changed();
            });
            Item("Sort The Table By Name", table != null && table.entries.Count > 1, () =>
            {
                SMEditorGUI.Change(table, "Sort props", () => table.entries.Sort((a, b) => string.Compare(a?.name, b?.name, StringComparison.OrdinalIgnoreCase)));
                Changed();
            });
            menu.AddSeparator("");
            List<PropEntry> bare = table == null ? new List<PropEntry>() : table.entries.Where(e => e != null && Prefabs(e).Length == 0 && BuiltInModel.Of(e.placeholder) != null).ToList();
            Item($"Make Prefabs For Everything In The Table ({bare.Count})...", bare.Count > 0, () => MakeAllOwn(bare));
            menu.AddItem(new GUIContent("Built-In Models..."), false, () => BuiltInModelsWindow.OpenAt(profile, BuiltInModel.Of(EntryOf(Chosen())?.placeholder ?? DungeonPrimitive.None)));
            menu.ShowAsContext();

            void Item(string name, bool works, GenericMenu.MenuFunction run)
            {
                if (works)
                    menu.AddItem(new GUIContent(name), false, run);
                else
                    menu.AddDisabledItem(new GUIContent(name));
            }
        }

        /// <summary>Entries that say nothing else than the theme props of the same name: without them the dungeon is the same.</summary>
        private List<PropEntry> Twins()
        {
            var theme = new HashSet<string>(DungeonThemeProps.All().Select(p => EditorJsonUtility.ToJson(DungeonSetupMenu.ToEntry(p))));
            var fresh = new PopulationSettings { defaultProps = true, themeProps = true };
            theme.UnionWith(CompiledProfile.PropsOf(fresh, Theme, Kind, false).Where(p => p.Dressing).Select(p => EditorJsonUtility.ToJson(DungeonSetupMenu.ToEntry(p, Kind))));
            return table.entries.Where(e => e != null && theme.Contains(EditorJsonUtility.ToJson(e))).ToList();
        }

        // ------------------------------------------------------------------ counting

        /// <summary>Makes a few dungeons and counts what is in them.</summary>
        private void Count()
        {
            var found = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            int all = 0;
            int made = DungeonSamples.Make(profile, 4, (layout, compiled) =>
            {
                foreach (Placement p in layout.Placements)
                    if (p.Table == PlacementTable.Props && p.Entry >= 0 && p.Entry < compiled.Props.Count)
                    {
                        string name = compiled.Props[p.Entry].Name ?? "";
                        found.TryGetValue(name, out float n);
                        found[name] = n + 1f;
                        all++;
                    }
            });
            if (made == 0)
                return;
            foreach (string name in found.Keys.ToList())
                found[name] /= made;
            counts = found;
            int never = lines.Count(l => l.here && On(l) && !found.ContainsKey(l.name));
            countNote = $"In {made} dungeons of medium size: {all / made} props in each on average, {found.Count} different ones; {never} were in none of them. The numbers in the list are for one dungeon.";
            repaint();
        }
    }
}
#endif
