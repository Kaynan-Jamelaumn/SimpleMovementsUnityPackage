#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Which thing a prefab or a part of a model is, by its name: "SM_Prop_Bottle_03" is a bottle.</summary>
    internal static class ThingGuess
    {
        /// <summary>Other words for things of the game.</summary>
        private static readonly Dictionary<string, string> words = new Dictionary<string, string>
        {
            ["cup"] = "mug", ["stein"] = "mug", ["tankard"] = "mug", ["beer"] = "full_mug", ["goblet"] = "brass_goblet", ["chalice"] = "gold_goblet", ["grail"] = "gold_goblet",
            ["potion"] = "flask", ["vial"] = "flask", ["phial"] = "flask", ["elixir"] = "flask", ["pitcher"] = "jug", ["ewer"] = "jug", ["carafe"] = "jug",
            ["plate"] = "wooden_plate", ["dish"] = "clay_plate", ["fork"] = "knife", ["cutlery"] = "knife", ["ladle"] = "spoon",
            ["loaf"] = "bread", ["baguette"] = "bread", ["bun"] = "bread", ["meat"] = "roast_leg", ["chicken"] = "roast_leg", ["steak"] = "dried_meat", ["sausage"] = "dried_meat",
            ["candlestick"] = "brass_candlestick", ["lamp"] = "oil_lamp", ["herb"] = "dried_herbs", ["herbs"] = "dried_herbs", ["mushroom"] = "wild_mushroom", ["mushrooms"] = "wild_mushroom",
            ["flower"] = "yellow_flower", ["flowers"] = "yellow_flower", ["berry"] = "red_berries", ["berries"] = "red_berries", ["egg"] = "great_egg", ["eggs"] = "brood_eggs", ["log"] = "firewood",
            ["letter"] = "paper", ["note"] = "paper", ["parchment"] = "paper", ["document"] = "paper", ["chart"] = "map", ["coin"] = "gold_coins", ["coins"] = "gold_coins", ["ring"] = "gold_ring",
            ["gem"] = "ruby", ["jewel"] = "ruby", ["crown"] = "circlet", ["idol"] = "golden_idol", ["figurine"] = "stone_figurine", ["pail"] = "bucket", ["cloth"] = "cloth", ["nugget"] = "gold_ore",
            ["ingot"] = "iron_bar", ["ingots"] = "iron_bar", ["pestle"] = "mortar", ["cog"] = "cog", ["gear"] = "cog", ["cogwheel"] = "cog", ["skillet"] = "pan", ["cauldron"] = "cooking_pot",
        };
        private static readonly HashSet<string> small = new HashSet<string> { "of", "the", "and", "with" };

        /// <summary>
        /// The thing a name speaks of: an item of the project (<paramref name="item"/>), or the id of a thing or an everyday item. False =
        /// neither.
        /// </summary>
        public static bool Of(string name, out string id, out ItemSO item)
        {
            id = null;
            item = null;
            List<string> has = PropGuess.WordsOf(name);
            if (has.Count == 0)
                return false;
            bool Has(string w) => has.Contains(w) || has.Contains(w + "s") || (w.EndsWith("s") && has.Contains(w.Substring(0, w.Length - 1)));
            int Score(string called)
            {
                List<string> asked = PropGuess.WordsOf(called.Replace('_', ' '));
                asked.RemoveAll(small.Contains);
                return asked.Count > 0 && asked.All(Has) ? asked.Count * 10 : 0;
            }
            int most = 0;
            foreach (ItemSO own in SMEditorGUI.All<ItemSO>())
            {
                int score = string.IsNullOrWhiteSpace(own.Name) ? 0 : Score(own.Name) + 5;
                if (score <= 5 || score <= most)
                    continue;
                most = score;
                item = own;
            }
            foreach (LooseThing t in Goods.Things)
                Try(t.id, Mathf.Max(Score(t.id), Score(t.name)) + 1, ref id, ref item);
            foreach (Good g in Goods.All)
                Try(Goods.Thing(g.id) != null ? Goods.Prefix + g.id : g.id, Mathf.Max(Score(g.id), Score(g.name)), ref id, ref item);
            if (most >= 10)
                return true;
            for (int i = has.Count - 1; i >= 0; i--)
                if (words.TryGetValue(has[i], out string other) && (Goods.Thing(other) != null || Goods.Find(other) != null))
                {
                    id = other;
                    return true;
                }
            return false;

            void Try(string what, int score, ref string best, ref ItemSO own)
            {
                if (score < 10 || score <= most)
                    return;
                most = score;
                best = what;
                own = null;
            }
        }

        /// <summary>The largest side of something that is seen (0 = nothing is).</summary>
        public static float SizeOf(Transform t, Transform within)
        {
            if (!DungeonModelParts.TryMeasure(t, within, out Bounds b))
                return 0f;
            return Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        }
    }

    /// <summary>
    /// Inspector of loose things: every thing that lies there, with its picture, the part of the model that disappears with it, and what it
    /// turns out to be. Parts of the model can be dropped on it, and it finds them itself by their names.
    /// </summary>
    [CustomEditor(typeof(LooseThings)), CanEditMultipleObjects]
    public sealed class LooseThingsEditor : DungeonObjectEditor
    {
        /// <summary>A part of a model that is larger is no thing to put into a bag (metres).</summary>
        private const float Largest = 1.7f;

        private string said;
        private DungeonObjectMoves moves;

        private LooseThings Things => (LooseThings)target;
        private DungeonObjectMoves Moved => moves ??= new DungeonObjectMoves(this, "onTaken");

        protected override string What => "Things that lie here loose: mugs, bottles, bread, herbs. Players look at one, press Interact and have it as a real item; it is gone from here. What grows can come back.";
        protected override bool Moves => false;
        protected override string NeedsCollider => "Players cannot aim at it";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);

        private void OnEnable() => PropPictures.Made += Repaint;

        protected override void OnDisable()
        {
            base.OnDisable();
            PropPictures.Made -= Repaint;
        }

        // ------------------------------------------------------------------ what is wrong

        protected override void DrawChecks()
        {
            SerializedProperty places = P("places");
            if (places.arraySize == 0)
            {
                if (SMEditorGUI.Note("Nothing is listed here yet.", MessageType.Warning, "Find Them", "Looks for parts of the model whose names say what they are: Bottle_01, Mug, Apple."))
                    later += Find;
                return;
            }
            int unseen = 0;
            for (int i = 0; i < places.arraySize; i++)
                if (places.GetArrayElementAtIndex(i).FindPropertyRelative("shows").objectReferenceValue == null && !IsPart(i))
                    unseen++;
            if (unseen > 0)
                SMEditorGUI.Note($"{(unseen == 1 ? "One of them does" : unseen + " of them do")} not say which part of the model disappears: it is still seen after it was taken.", MessageType.Warning);
        }

        /// <summary>Is it a part of the one mesh of a built-in model?</summary>
        private bool IsPart(int i) => i < Things.Places.Count && Things.Places[i].piece != null && !Things.Places[i].piece.IsEmpty;

        // ------------------------------------------------------------------ what lies here

        protected override void DrawOwn()
        {
            SerializedProperty places = P("places"), taken = P("canBeTaken");
            if (SMEditorGUI.Section("Things.Here", "What Lies Here", places.arraySize == 1 ? "1 thing" : $"{places.arraySize} things", true, "Each thing with the part of the model that disappears when it is taken."))
                DrawPlaces(places);
            if (SMEditorGUI.Section("Things.Use", "Using It", taken.boolValue ? null : "nobody can take it", false, "Whether players can take it, how near they have to be, and whether what grows comes back."))
            {
                DungeonFields.Toggle(taken, "Can Be Taken");
                DungeonFields.Number(P("range"), "How Near", "m", least: 0.5f);
                DungeonFields.Words(P("verb"), "It Says", "The word in the prompt. For what grows it is Gather.");
                SerializedProperty back = P("growsBackSeconds");
                DungeonFields.Number(back, "Grows Back After", back.floatValue <= 0f ? "never" : $"seconds = {back.floatValue / 60f:0.#} minutes", "What grows here comes back after this time. A dungeon says it for all it has (Studio, page Things).");
                DungeonFields.Toggle(P("outline"), "Outline", "A line is drawn round the thing that is looked at.");
                SerializedProperty seed = P("seed");
                var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Chosen", SMEditorGUI.TooltipOf(seed))));
                if (GUI.Button(row.Right(56f), SMEditorGUI.Text("Others", "Something else in the jars and bottles; from then on always this."), EditorStyles.miniButton))
                    seed.intValue = UnityEngine.Random.Range(1, 100000);
                if (seed.intValue != 0 && GUI.Button(row.Right(18f, 2f), SMEditorGUI.Text("×", "By its place again."), SMEditorGUI.Cross))
                    seed.intValue = 0;
                GUI.Label(row.rest, seed.intValue == 0 ? "By its place" : $"Always these ({seed.intValue})", SMEditorGUI.RowName);
            }
            if (taken.boolValue && SMEditorGUI.Section("Things.Moves", "When Something Is Taken", Moved.Count == 0 ? "nothing else happens" : null, false, "What moves when somebody takes something: a hidden door that opens, a trap."))
                Moved.Draw("+ Something", "Drop a hidden door, a trap... here", ref later);
        }

        private void DrawPlaces(SerializedProperty places)
        {
            int gone = -1;
            for (int i = 0; i < places.arraySize; i++)
                if (DrawPlace(places.GetArrayElementAtIndex(i), i))
                    gone = i;
            if (gone >= 0)
                places.DeleteArrayElementAtIndex(gone);
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 21f));
            Rect add = row.Left(66f);
            if (GUI.Button(add, SMEditorGUI.Text("+ Thing", "Something that no part of the model stands for yet.")))
            {
                SerializedObject of = serializedObject;
                GameItemPicker.Open(add, null, e =>
                {
                    of.Update();
                    SerializedProperty all = of.FindProperty("places");
                    Set(Put(all, null), e);
                    of.ApplyModifiedProperties();
                }, true, true);
            }
            if (GUI.Button(row.Left(76f, 6f), SMEditorGUI.Text("Find Them", "Looks for parts of the model whose names say what they are: Bottle_01, Mug, Apple.")))
                later += Find;
            GUI.Label(row.rest, SMEditorGUI.Text(row.rest.width > 180f ? "or drop parts of the model here" : "or drop parts here", "Parts of this object: a bottle, a mug. Their names say what they are; else choose it."), SMEditorGUI.DropStyle);
            List<GameObject> dropped = SMEditorGUI.Dropped<GameObject>(row.rest, g => g != Root.gameObject && g.transform.IsChildOf(Root));
            if (dropped != null)
                foreach (GameObject g in dropped)
                    AddPart(places, g);
            if (said != null)
                SMEditorGUI.Explain(said);
        }

        /// <summary>Draws one of them; returns whether it is to be taken out.</summary>
        private bool DrawPlace(SerializedProperty p, int index)
        {
            const float high = 44f;
            SerializedProperty thing = p.FindPropertyRelative("thing"), item = p.FindPropertyRelative("item"), count = p.FindPropertyRelative("count"), shows = p.FindPropertyRelative("shows"), grows = p.FindPropertyRelative("grows");
            var own = item.objectReferenceValue as ItemSO;
            var lot = new ThingsOn.Lot { Id = thing.stringValue, Item = own, Grows = grows.boolValue };
            bool named = own != null || !string.IsNullOrWhiteSpace(thing.stringValue), can = named && lot.CanBeTaken;
            Rect r = EditorGUILayout.GetControlRect(false, high);
            SMEditorGUI.Paint(r, index % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var row = new SMEditorGUI.Row(new Rect(r.x + 2f, r.y, r.width - 4f, r.height));
            Rect picture = SMEditorGUI.Middle(row.Left(38f, 7f), 38f);
            if (Event.current.type == EventType.Repaint)
                SMEditorGUI.Icon(picture, named ? lot.Picture : null);
            var first = new SMEditorGUI.Row(new Rect(row.rest.x, r.y + 3f, row.rest.width, 18f));
            bool gone = GUI.Button(first.Right(18f, 2f), SMEditorGUI.Text("×", "Take it out"), SMEditorGUI.Cross);
            SMEditorGUI.Whole(first.Right(34f, 6f), count, 1, "How many are taken at once.");
            GUI.Label(first.Right(12f, 0f), "×", SMEditorGUI.Centred);
            string becomes = lot.Becomes;
            string tip = !named ? "Which thing is it?" : !can ? "Nobody can take it: it is decoration, or there is no such item. Click to choose what it is." : becomes.Length > 0 ? $"It turns out to be: {becomes}.\nClick to choose another." : "Click to choose another.";
            if (EditorGUI.DropdownButton(first.rest, SMEditorGUI.Text(!named ? "Choose..." : lot.Name, tip), FocusType.Keyboard))
            {
                SerializedObject of = serializedObject;
                string path = p.propertyPath;
                GameItemPicker.Open(first.rest, null, e =>
                {
                    of.Update();
                    Set(of.FindProperty(path), e);
                    of.ApplyModifiedProperties();
                }, true, true);
            }
            var second = new SMEditorGUI.Row(new Rect(row.rest.x, r.y + 23f, row.rest.width, 18f));
            Rect grow = second.Right(60f, 4f);
            grows.boolValue = GUI.Toggle(grow, grows.boolValue, SMEditorGUI.Text("Grows", SMEditorGUI.TooltipOf(grows)));
            if (IsPart(index))
                GUI.Label(second.rest, SMEditorGUI.Text("a part of its mesh", "The built-in model knows which of its triangles it is."), SMEditorGUI.MutedLine);
            else
            {
                EditorGUI.BeginChangeCheck();
                Object part = EditorGUI.ObjectField(second.rest, shows.objectReferenceValue, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck() && (part == null || part is GameObject g && g.transform.IsChildOf(Root)))
                    shows.objectReferenceValue = part;
                if (shows.objectReferenceValue == null)
                    SMEditorGUI.Tip(second.rest, "The part of the model that disappears when it is taken. Drag it here.");
            }
            return gone;
        }

        private static void Set(SerializedProperty place, GameItems.Entry e)
        {
            place.FindPropertyRelative("item").objectReferenceValue = e.Item;
            place.FindPropertyRelative("thing").stringValue = FindList.IdOf(e);
        }

        /// <summary>A new line at the end, with its part of the model.</summary>
        private static SerializedProperty Put(SerializedProperty places, GameObject part)
        {
            places.arraySize++;
            SerializedProperty p = places.GetArrayElementAtIndex(places.arraySize - 1);
            p.FindPropertyRelative("thing").stringValue = "";
            p.FindPropertyRelative("item").objectReferenceValue = null;
            p.FindPropertyRelative("count").intValue = 1;
            p.FindPropertyRelative("grows").boolValue = false;
            p.FindPropertyRelative("shows").objectReferenceValue = part;
            p.FindPropertyRelative("where").boundsValue = default;
            SerializedProperty piece = p.FindPropertyRelative("piece");
            if (piece != null)
                foreach (string end in new[] { "from", "to" })
                    if (piece.FindPropertyRelative(end) is SerializedProperty number)
                        number.intValue = 0;
            return p;
        }

        private static void AddPart(SerializedProperty places, GameObject part)
        {
            for (int i = 0; i < places.arraySize; i++)
                if (places.GetArrayElementAtIndex(i).FindPropertyRelative("shows").objectReferenceValue == part)
                    return;
            SerializedProperty p = Put(places, part);
            if (!ThingGuess.Of(part.name, out string id, out ItemSO item))
                return;
            p.FindPropertyRelative("thing").stringValue = item != null ? "" : id;
            p.FindPropertyRelative("item").objectReferenceValue = item;
            p.FindPropertyRelative("grows").boolValue = item == null && Grows(id);
        }

        /// <summary>Does it grow (rather than lie there)?</summary>
        internal static bool Grows(string id) => id != null && (id.EndsWith("_flower", StringComparison.Ordinal) || id.EndsWith("_berries", StringComparison.Ordinal) || id.EndsWith("mushroom", StringComparison.Ordinal) || id == "toadstool" || id == "shelf_fungus" || id == "moss");

        // ------------------------------------------------------------------ finding them

        private void Find()
        {
            serializedObject.Update();
            SerializedProperty places = P("places");
            int before = places.arraySize;
            foreach (Transform t in PartsOf(Root))
                AddPart(places, t.gameObject);
            int more = places.arraySize - before;
            serializedObject.ApplyModifiedProperties();
            said = more > 0 ? $"Found {more} more by their names." : before > 0 ? "Found no others." : "None of the model's parts has a name that says what it is. Drop them here, and say it.";
        }

        /// <summary>The parts of a model whose names say that they are things one can take.</summary>
        internal static List<Transform> PartsOf(Transform root)
        {
            var found = new List<Transform>();
            void In(Transform t)
            {
                foreach (Transform child in t)
                {
                    if (child.GetComponentInChildren<Renderer>(true) != null && ThingGuess.Of(child.name, out _, out _))
                    {
                        float size = ThingGuess.SizeOf(child, root);
                        if (size > 0f && size <= Largest)
                        {
                            found.Add(child);
                            continue;
                        }
                    }
                    In(child);
                }
            }
            In(root);
            return found;
        }

        /// <summary>
        /// A new prefab like <paramref name="prefab"/> with a <see cref="LooseThings"/> on it that lists what of it can be taken. Null = none
        /// of its parts has a name that says what it is.
        /// </summary>
        internal static GameObject WithThings(GameObject prefab, out int count)
        {
            count = PartsOf(prefab.transform).Count;
            if (count == 0)
                return null;
            string path = AssetDatabase.GetAssetPath(prefab);
            string folder = path.StartsWith("Assets/", StringComparison.Ordinal) ? Path.GetDirectoryName(path).Replace('\\', '/') : SMAssetsEditor.Folder(SMAssets.Dungeons);
            path = AssetDatabase.GetAssetPath(PieceFit.Copy(prefab, PieceNeeds.Collider, folder, "With Things"));
            return ShelfMaker.Change(path, contents =>
            {
                var so = new SerializedObject(contents.AddComponent<LooseThings>());
                SerializedProperty places = so.FindProperty("places");
                foreach (Transform t in PartsOf(contents.transform))
                    AddPart(places, t.gameObject);
                so.ApplyModifiedPropertiesWithoutUndo();
            });
        }

        // ------------------------------------------------------------------ while the game runs

        protected override void DrawNow()
        {
            Says("Now", $"{Things.Left} of {Things.Count} are there");
            for (int i = 0; i < Things.Count && i < 12; i++)
                if (Things.NameAt(i).Length > 0)
                    Says(i == 0 ? "They Are" : " ", Things.NameAt(i) + (Things.Has(i) ? "" : " (taken)"));
            Try(("Put All Back", "Everything that was taken lies there again.", Things.Left < Things.Count, Things.Restock));
        }

        // ------------------------------------------------------------------ in the scene

        protected override void DrawInScene()
        {
            using (new Handles.DrawingScope(new Color(1f, 0.86f, 0.52f, 0.9f), Root.localToWorldMatrix))
                for (int i = 0; i < Things.Places.Count; i++)
                {
                    LooseThings.Place p = Things.Places[i];
                    Bounds b = Things.BoundsOf(i);
                    Handles.DrawWireCube(b.center, b.size);
                    string name = p.item != null ? p.item.Name : Goods.Thing(p.thing)?.name ?? Goods.NameOf(p.thing) ?? "?";
                    Handles.Label(b.center + Vector3.up * b.extents.y, name);
                }
        }
    }
}
#endif
