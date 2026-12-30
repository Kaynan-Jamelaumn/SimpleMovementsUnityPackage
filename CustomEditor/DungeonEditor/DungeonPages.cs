#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// The settings of a <see cref="DungeonProfile"/> in groups, with plain words, pictures and the metres that cells come to. The
    /// profile's inspector shows them one below the other; the Dungeon Studio puts them on its pages, beside a map that follows
    /// every change. Everything between <see cref="Begin"/> and <see cref="End"/> edits the profile.
    /// </summary>
    internal sealed partial class DungeonPages : IDisposable
    {
        private readonly Action repaint;
        private readonly string keys;
        private readonly bool open;
        private readonly SmallMaps maps;
        private DungeonProfile profile;
        private SerializedObject so;
        private Action later;

        /// <summary>Goes to a page of the Studio (null = this is not the Studio).</summary>
        public Action<StudioPage> go;
        /// <summary>A dungeon made from the profile, for what only shows then (null = there is none).</summary>
        public TestDungeon tried;

        /// <param name="keys">Under what the editor remembers which groups are open.</param>
        /// <param name="open">Are the groups open at first?</param>
        public DungeonPages(Action repaint, string keys, bool open)
        {
            this.repaint = repaint;
            this.keys = keys + ".";
            this.open = open;
            maps = new SmallMaps(repaint);
            PropPictures.Made += repaint;
        }

        public void Dispose()
        {
            PropPictures.Made -= repaint;
            maps.Dispose();
            shelf.Dispose();
        }

        // ------------------------------------------------------------------ the profile

        public void Set(DungeonProfile of)
        {
            if (profile == of && (so == null) == (of == null))
                return;
            profile = of;
            so = of != null ? new SerializedObject(of) : null;
            checks.Clear();
            checkedFor = 0;
        }

        /// <summary>To be called before the groups are drawn, in every pass.</summary>
        public void Begin()
        {
            so.Update();
            if (Event.current.type == EventType.Layout)
                Check();
        }

        /// <summary>Applies what was changed.</summary>
        public void End()
        {
            so.ApplyModifiedProperties();
            Action now = later;
            later = null;
            now?.Invoke();
        }

        private SerializedProperty P(string path) => so.FindProperty(path);
        private DungeonType Kind => DungeonTypes.Of(profile);
        private PropLook Look => PropLook.Of(Kind, profile.theme);
        private float Cell => Mathf.Max(0.1f, profile.cellSize);

        private bool Section(string key, string title, string note = null, string tooltip = null, bool? atFirst = null) => SMEditorGUI.Section(keys + key, title, note, atFirst ?? open, tooltip);

        private static void Heading(string text) => GUILayout.Label(text, EditorStyles.miniBoldLabel);

        /// <summary>A group in a group, closed at first: what one hardly ever needs.</summary>
        private bool Finer(string key, string title = "Finer Settings")
        {
            bool is_ = SMEditorGUI.IsOpen(keys + key, false), now = EditorGUILayout.Foldout(is_, title, true);
            if (now != is_)
                SMEditorGUI.SetOpen(keys + key, now);
            return is_;
        }

        // ------------------------------------------------------------------ what kind of dungeon

        /// <summary>The kind of dungeon, with a picture and what it is like, and a button to make it another one.</summary>
        public void DrawKind()
        {
            DungeonType kind = Kind;
            const float side = 64f;
            Rect area = EditorGUILayout.GetControlRect(false, side);
            var picture = new Rect(area.x, area.y, side, side);
            PropPictures.Draw(picture, PropPictures.Of(DungeonWords.SignOf(kind), 0, Look));
            var row = new SMEditorGUI.Row(new Rect(picture.xMax + 8f, area.y, area.width - side - 8f, 19f));
            Rect change = row.Right(Mathf.Min(92f, row.rest.width * 0.5f)), words = new Rect(row.rest.x, area.y + 20f, area.width - side - 8f, side - 20f);
            GUI.Label(row.rest, DungeonWords.Of(kind), SMEditorGUI.Title);
            if (EditorGUI.DropdownButton(change, SMEditorGUI.Text("Change It", "Makes this dungeon one of another kind, or gives it only the furniture of one."), FocusType.Passive, EditorStyles.miniPullDown))
                KindMenu(change);
            string about = DungeonTypes.Describe(kind);
            GUI.Label(words, SMEditorGUI.Text(about, about), SMEditorGUI.Muted);
            if (profile.kind == DungeonTypeChoice.Automatic)
                SMEditorGUI.Explain($"Nobody said what kind it is; by its floors it looks like {A(DungeonWords.Of(kind))}. That decides what furnishes it, what its stone and wood look like and what its books are about.");
        }

        private static string A(string name) => ("AEIOU".IndexOf(name[0]) >= 0 && !name.StartsWith("U") ? "an " : "a ") + name;

        private void KindMenu(Rect under)
        {
            var menu = new GenericMenu();
            foreach (DungeonType t in DungeonWords.Types)
            {
                DungeonType to = t;
                menu.AddItem(new GUIContent(DungeonWords.Of(t)), profile.kind != DungeonTypeChoice.Automatic && Kind == t, () => Become(to));
            }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Automatic (By Its Floors)"), profile.kind == DungeonTypeChoice.Automatic, () => SMEditorGUI.Change(profile, "Kind of dungeon", () => profile.kind = DungeonTypeChoice.Automatic));
            menu.DropDown(under);
        }

        private void Become(DungeonType kind)
        {
            string name = DungeonWords.Of(kind);
            int answer = EditorUtility.DisplayDialogComplex($"{profile.name}: {name}",
                $"{DungeonTypes.Describe(kind)}\n\nMake this dungeon one? Its floors, rooms, caves, ceilings, ways, special rooms, rules and twists are replaced with those of {A(name)}. Its look, props, chests and mobs stay. (Undo works.)\n\n" +
                "Or keep all of that, and only furnish it like one: its built-in props, their stone and wood, and its books.",
                "Make It One", "Cancel", "Only The Furniture");
            if (answer == 1)
                return;
            if (answer == 2)
            {
                SMEditorGUI.Change(profile, "Kind of dungeon", () => profile.kind = (DungeonTypeChoice)((int)kind + 1));
                return;
            }
            SMEditorGUI.Change(profile, "Kind of dungeon", () => DungeonTypes.Apply(profile, kind));
            DungeonTheme theme = profile.theme;
            if (theme != null && EditorUtility.DisplayDialog($"{theme.name}: {name}", $"Give its look '{theme.name}' the colours, lights and fog of {A(name)} too? (Its materials and prefabs stay.)", "Yes", "No"))
                SMEditorGUI.Change(theme, "Colours of a kind of dungeon", () => DungeonTypes.ApplyTheme(theme, kind));
            repaint();
        }

        // ------------------------------------------------------------------ its parts

        private int propsOwn, propsMore;
        private (DungeonProfile, int, int, DungeonTypeChoice) counted;

        /// <summary>The assets it is made of: how it looks, what stands in it, what is in its chests, who lives there, what one reads.</summary>
        public void DrawParts()
        {
            if (!Section("Parts", "What It Is Made Of", null, "Each part is an asset of its own, so that several dungeons can share one. Where there is none, the built-in one is used.", true))
                return;
            string kind = DungeonWords.Of(Kind);
            Part(P("theme"), "Look", StudioPage.Look, "Walls and floors, lights, fog, doors, special objects.", () => DungeonParts.Look(profile),
                profile.theme != null ? null : $"None yet: plain surfaces, no fog. A new one gets the colours of {A(kind)}.");
            CountProps();
            Part(P("population.props"), "Props", StudioPage.Props, "Furniture, lamps, traps, plants: everything that stands in the rooms.", () => DungeonParts.Props(profile),
                profile.population.props != null ? $"{propsOwn} in the table, {propsMore} more come by themselves." : $"All the built-in ones: {propsMore} of them suit {A(kind)}.");
            Part(P("population.loot"), "Chests", StudioPage.Chests, "Chests and what is in them.", () => DungeonParts.Chests(profile),
                profile.population.loot == null ? "The built-in chests. What is in them: the Item Drop Manager's table for chests." : profile.population.loot.entries.Exists(e => e != null && e.enabled && e.weight > 0f) ? null : "Its table is empty: there are no chests.");
            DungeonEncounterTable mobs = profile.population.encounters;
            Part(P("population.encounters"), "Mobs", StudioPage.Mobs, "Who lives there: mobs and bosses.", () => DungeonParts.Mobs(profile),
                mobs == null ? profile.population.placeholderMobs ? "None yet: stand-ins of simple shapes." : "None." : mobs.entries.Exists(e => e != null && e.enabled && e.weight > 0f) ? null : "Its table is empty: nobody lives there.");
            Part(P("books.collection"), "Books", StudioPage.Books, "The books on its shelves.", () => DungeonParts.Books(profile),
                profile.books.collection != null ? null : "The project's collection: written books, and yours.");
            Part(P("sounds"), "Sounds", StudioPage.Sound, "Its theme song, the mood of floors and rooms, fights, doors and traps.", () => DungeonParts.Sounds(profile),
                profile.sounds != null ? null : $"The sounds made for {A(kind)}.");
        }

        private void Part(SerializedProperty p, string name, StudioPage page, string tooltip, Func<Object> make, string says)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            Rect button = SMEditorGUI.Middle(row.Right(46f));
            EditorGUI.ObjectField(row.rest, p, SMEditorGUI.Text(name, tooltip));
            if (p.objectReferenceValue != null)
            {
                Object asset = p.objectReferenceValue;
                if (GUI.Button(button, SMEditorGUI.Text("Open", go != null ? "Goes to its page." : "Shows it in the Inspector."), EditorStyles.miniButton))
                    later += () =>
                    {
                        if (go != null)
                            go(page);
                        else
                            SMEditorGUI.Show(asset);
                    };
            }
            else if (GUI.Button(button, SMEditorGUI.Text("New", "Makes one beside the dungeon's profile and puts it here."), EditorStyles.miniButton))
            {
                string path = p.propertyPath;
                later += () =>
                {
                    Object made = make();
                    so.Update();
                    P(path).objectReferenceValue = made;
                    so.ApplyModifiedProperties();
                };
            }
            if (says != null)
                SMEditorGUI.Explain(says);
        }

        private void CountProps()
        {
            DungeonPropTable table = profile.population.props;
            var now = (profile, EditorUtility.GetDirtyCount(profile), table != null ? EditorUtility.GetDirtyCount(table) : -1, profile.kind);
            if (counted.Equals(now) || Event.current.type != EventType.Layout && propsMore > 0)
                return;
            counted = now;
            propsOwn = propsMore = 0;
            foreach (PropInfo i in CompiledProfile.PropsOf(profile.population, profile.theme, Kind, false))
            {
                if (i.Entry >= 0)
                    propsOwn++;
                else
                    propsMore++;
            }
        }

        // ------------------------------------------------------------------ in short

        private readonly List<(StudioPage page, string name, string says)> inShort = new List<(StudioPage, string, string)>();

        /// <summary>The dungeon in a few lines. In the Studio a click on one goes to its page.</summary>
        public void DrawInShort()
        {
            if (!Section("InShort", "In Short", null, "What the settings come to.", true))
                return;
            foreach ((StudioPage page, string name, string says) in inShort)
            {
                Rect r = GUILayoutUtility.GetRect(SMEditorGUI.Text(says), Told, GUILayout.ExpandWidth(true));
                if (go != null)
                {
                    EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                    if (GUI.Button(r, SMEditorGUI.Text("", "Goes to its page."), GUIStyle.none))
                        later += () => go(page);
                    if (r.Contains(Event.current.mousePosition))
                        SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
                }
                GUI.Label(new Rect(r.x + 2f, r.y, Told.padding.left, 16f), name, EditorStyles.miniBoldLabel);
                GUI.Label(r, says, Told);
            }
        }

        private static GUIStyle told;
        /// <summary>Text beside a short name.</summary>
        private static GUIStyle Told => told ??= new GUIStyle(SMEditorGUI.Muted) { padding = new RectOffset(58, 2, 2, 2), margin = new RectOffset(0, 0, 0, 0) };

        private static string List(IEnumerable<string> of, int most)
        {
            string[] all = of.Distinct().ToArray();
            return all.Length <= most ? string.Join(", ", all) : $"{string.Join(", ", all.Take(most))} and {all.Length - most} more";
        }

        private static string FromTo(float a, float b) => Mathf.Approximately(a, b) ? $"{a:0.#}" : $"{a:0.#}-{b:0.#}";

        private void SumUp()
        {
            inShort.Clear();
            void Add(StudioPage page, string name, string says) => inShort.Add((page, name, says));
            DungeonProfile p = profile;

            float sum = p.styles.Total;
            Add(StudioPage.Floors, "Floors", $"{FromTo(p.floorCount.x, p.floorCount.y)} floor{(p.floorCount.y == 1 ? "" : "s")}: " +
                List(styles.Where(s => p.styles.Get(s.style) > 0f).OrderByDescending(s => p.styles.Get(s.style)).Select(s => $"{DungeonWords.Of(s.style)} {SMEditorGUI.Percent(p.styles.Get(s.style) / sum)}"), 4) +
                (p.overrideLastFloorStyle ? $". The last one: {DungeonWords.Of(p.lastFloorStyle)}." : "."));
            float scale = p.ceilings.heightScale, way = Mathf.Max(Cell, Mathf.Ceil(p.connections.minPassageWidth / Cell - 0.01f) * Cell);
            Add(StudioPage.Floors, "Ways", $"At least {way:0.#} m wide, {p.population.clearWay:0.#} m free between the furniture. Ceilings: corridors {p.rooms.corridorCeiling * scale:0.#} m, rooms {p.rooms.roomCeiling * scale:0.#} m, up to {p.TallestCeiling():0.#} m.");

            List<RoleRule> rules = p.roles.Where(r => r != null && r.enabled && r.maxTotal != 0 && (r.required || r.chance > 0f)).ToList();
            string always = List(rules.Where(r => r.required).Select(DungeonWords.NameOf), 5), perhaps = List(rules.Where(r => !r.required).OrderByDescending(r => r.chance).Select(DungeonWords.NameOf), 5);
            Add(StudioPage.Rooms, "Rooms", rules.Count == 0 ? "No special ones." : (always.Length > 0 ? $"Always: {always}. " : "") + (perhaps.Length > 0 ? $"Perhaps: {perhaps}." : ""));

            PopulationSettings of = p.population;
            Add(StudioPage.Chests, "Chests", $"{FromTo(of.treasureRoomLoot.min, of.treasureRoomLoot.max)} in a treasure room, {FromTo(of.bossLoot.min, of.bossLoot.max)} from the boss, one in {of.deadEndLootChance * 100f:0} % of the dead ends and in {of.roomLootChance * 100f:0} % of the other rooms.");
            RoomEventSettings m = p.mechanics;
            string locks = List(new[] { m.lockBossRoom ? "the boss" : null, m.lockArenas ? "arenas" : null, m.lockGuardianRooms ? "guardians" : null }.Where(s => s != null), 3);
            Add(StudioPage.Rules, "Rules", (locks.Length > 0 ? $"Lock you in: {locks}. " : "Nothing locks you in. ") + (m.vaultKeys ? "Vaults need a key. " : "") + falls.First(f => f.rule == m.chasmFallRule).means.Replace("One lands", "Who falls into a chasm lands").Replace("One dies", "Who falls into a chasm dies"));
            FloorModifierSettings t = p.floorModifiers;
            string which = List(twists.Where(x => Weight(t, x.twist) > 0f).OrderByDescending(x => Weight(t, x.twist)).Select(x => DungeonWords.Of(x.twist).ToLowerInvariant()), 5);
            Add(StudioPage.Rules, "Twists", t.chance <= 0f || which.Length == 0 ? "No floor is flooded, dark or the like." : $"{t.chance * 100f:0} % of the floors from floor {t.firstFloor} on: {which}.");
        }

        private static float Weight(FloorModifierSettings of, FloorModifier twist) => twist switch
        {
            FloorModifier.Flooded => of.flooded,
            FloorModifier.Molten => of.molten,
            FloorModifier.Overgrown => of.overgrown,
            FloorModifier.Darkness => of.darkness,
            FloorModifier.Frozen => of.frozen,
            _ => 0f,
        };

        // ------------------------------------------------------------------ what is wrong with it

        private readonly List<DungeonCheck> checks = new List<DungeonCheck>();
        private long checkedFor;

        private void Check()
        {
            long now = DungeonEdits.Of(profile, profile.theme, tried != null ? tried.Version * 2L + (tried.Problem != null ? 1 : 0) : 0L);
            if (now == checkedFor)
                return;
            checkedFor = now;
            checks.Clear();
            checks.AddRange(DungeonCheck.Of(profile, tried));
            SumUp();
        }

        /// <summary>The worst that is wrong with what a page is about (None = nothing).</summary>
        public MessageType WorstOf(StudioPage page)
        {
            MessageType worst = MessageType.None;
            foreach (DungeonCheck c in checks)
                if (c.Page == page && c.Type > worst)
                    worst = c.Type;
            return worst;
        }

        /// <summary>What is wrong with the dungeon and what is still missing, with buttons that put it right.</summary>
        /// <param name="page">Only what one sees to on this page (null = everything).</param>
        public void DrawChecks(StudioPage? page = null)
        {
            foreach (DungeonCheck c in checks)
            {
                if (page.HasValue && c.Page != page.Value)
                    continue;
                string button = c.Cure ?? (go != null && !page.HasValue && c.Page != StudioPage.Overview ? "Show Me" : null);
                if (!SMEditorGUI.Note(c.Text, c.Type, button, c.CureMeans))
                    continue;
                if (c.Fix != null)
                    later += c.Fix;
                else
                    later += () => go(c.Page);
            }
            if (checks.Count == 0 && !page.HasValue)
                SMEditorGUI.Explain("<color=#5fae5f>●</color> Everything is in order.");
        }

        // ------------------------------------------------------------------ rooms, chests, mobs, look

        /// <summary>What the ordinary rooms are used for.</summary>
        public void DrawPurposes(Action<AreaRole, string> showProps)
        {
            if (Section("Purposes", "What Ordinary Rooms Are For", $"{profile.purposes.chance * 100f:0} % have a use"))
                OrdinaryRooms.Draw(so, Look, showProps);
        }

        /// <summary>How many chests there are, and where.</summary>
        public void DrawChestAmounts()
        {
            if (Section("ChestAmounts", "How Many Chests", null, "How many chests the rooms get."))
                LootAmounts.Draw(so);
        }

        /// <summary>How many mobs there are, and where.</summary>
        public void DrawMobAmounts()
        {
            if (!Section("MobAmounts", "How Many Mobs", null, "How crowded the rooms are, and how fast it gets harder."))
                return;
            MobAmounts.Draw(so);
            DungeonFields.Toggle(P("population.placeholderMobs"), "Stand-Ins");
        }

        /// <summary>What the page for chests shows while the dungeon has no table of its own.</summary>
        public void DrawNoChests()
        {
            SMEditorGUI.Explain("This dungeon has the built-in chests:");
            LootEntry[] builtIn = DungeonParts.BuiltInChests().ToArray();
            for (int i = 0; i < builtIn.Length; i++)
            {
                Rect r = EditorGUILayout.GetControlRect(false, 36f);
                SMEditorGUI.Paint(r, i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
                var row = new SMEditorGUI.Row(r);
                PropPictures.Draw(row.Left(36f, 8f), PropPictures.Of(builtIn[i].placeholder, 0, Look));
                GUI.Label(new Rect(row.rest.x, r.y + 2f, row.rest.width, 17f), builtIn[i].name, SMEditorGUI.RowName);
                string says = DungeonWords.Sentence(builtIn[i]);
                GUI.Label(new Rect(row.rest.x, r.y + 18f, row.rest.width, 16f), SMEditorGUI.Text(says, says), SMEditorGUI.MutedLine);
            }
            SMEditorGUI.Explain("What is in them: the Item Drop Manager's table for chests.");
            GUILayout.Space(4f);
            if (Wide("Change Them", "Makes a table with these chests in it, beside the dungeon's profile: then each can have its own prefab, its own drops, its own places."))
                later += () => Give("population.loot", DungeonParts.Chests(profile));
            OrOneYouHave("population.loot", "Or A Table You Have");
        }

        private void OrOneYouHave(string path, string label)
        {
            GUILayout.Space(2f);
            EditorGUI.ObjectField(EditorGUILayout.GetControlRect(), P(path), SMEditorGUI.Text(label, SMEditorGUI.TooltipOf(P(path))));
        }

        /// <summary>What the page for mobs shows while the dungeon has no table of its own.</summary>
        public void DrawNoMobs()
        {
            List<GameObject> dropped = SMEditorGUI.DropZone<GameObject>("Drop the prefabs of your mobs here", 72f, EditorUtility.IsPersistent);
            SMEditorGUI.Explain("What each is like - a boss, a pack, how much it counts - is guessed from its name and its health, and can be changed afterwards.");
            GUILayout.Space(2f);
            if (dropped != null)
                later += () =>
                {
                    DungeonEncounterTable table = DungeonParts.Mobs(profile);
                    SMEditorGUI.Change(table, "Add mobs", () => table.entries.AddRange(dropped.Select(DungeonMobList.For)));
                    Give("population.encounters", table);
                };
            if (Wide("Make An Empty Table", "Makes a mob table beside the dungeon's profile."))
                later += () => Give("population.encounters", DungeonParts.Mobs(profile));
            OrOneYouHave("population.encounters", "Or A Table You Have");
        }

        /// <summary>What the page for the look shows while the dungeon has none.</summary>
        public void DrawNoLook()
        {
            SMEditorGUI.Explain($"A look has the materials and colours of walls and floors, the light and the fog, and prefabs for doors, gates, portals and walls. Everything one leaves empty is built in.");
            GUILayout.Space(4f);
            if (Wide($"Make One: {DungeonWords.Of(Kind)}", $"Makes a theme beside the dungeon's profile, with the colours, lights and fog of {A(DungeonWords.Of(Kind))}. Then you can give it materials and prefabs of your own."))
                later += () => Give("theme", DungeonParts.Look(profile));
            OrOneYouHave("theme", "Or One You Have");
        }

        private static bool Wide(string text, string tooltip)
        {
            Rect r = EditorGUILayout.GetControlRect(false, 26f);
            r.width = Mathf.Min(r.width, 240f);
            return GUI.Button(r, SMEditorGUI.Text(text, tooltip));
        }

        private void Give(string path, Object made)
        {
            so.Update();
            P(path).objectReferenceValue = made;
            so.ApplyModifiedProperties();
            repaint();
        }

        // ------------------------------------------------------------------ things to take

        private readonly ThingsHere here = new ThingsHere();

        /// <summary>What players may take along from tables, shelves and the ground, and how much of it there is.</summary>
        public void DrawThings()
        {
            SMEditorGUI.Explain("Mugs, bottles, bread, candlesticks and coins on tables and shelves, herbs and mushrooms on the ground: players look at one, press Interact, and have it as a real item. (What is in chests and barrels is on the page Chests.)");
            SerializedProperty things = P("things.canBeTaken"), plants = P("things.canBeGathered");
            DungeonFields.Toggle(things, "Things To Take", "Off = what lies about is only there to be looked at.");
            DungeonFields.Toggle(plants, "Plants To Gather", "Off = what grows there is only there to be looked at.");
            using (new EditorGUI.DisabledScope(!things.boolValue && !plants.boolValue))
            {
                SerializedProperty there = P("things.there"), back = P("things.growsBackMinutes");
                DungeonFields.Chance(there, "How Much Is There");
                if (there.floatValue < 1f)
                    SMEditorGUI.Explain($"Others were here before: {SMEditorGUI.Percent(1f - there.floatValue)} of it is gone when the players come.");
                DungeonFields.Number(P("things.coins"), "Coins", "× as many as built in");
                DungeonFields.Number(back, "Plants Grow Back", back.floatValue <= 0f ? "not in this run" : "minutes after");
            }
            GUILayout.Space(4f);
            SMEditorGUI.Explain("What a jar or a flask turns out to be, what a loaf weighs and stills, and which swords hang on the racks is the same for the whole project:");
            if (Wide("Everyday Things...", "Opens Tools ▸ SimpleMovements ▸ Inventory ▸ Everyday Things."))
                later += () => EverydayThingsWindow.Open();
            SMEditorGUI.Explain("What a single prop gives, or that it gives nothing, is said on the page Props: What Players Can Take.");
        }

        /// <summary>What there is of it in the dungeon on the map.</summary>
        public void DrawThingsHere() => here.Draw(profile, tried);

        // ------------------------------------------------------------------ books

        private readonly ExampleShelf shelf = new ExampleShelf();

        /// <summary>What there is to read, with the books of a shelf to look at.</summary>
        public void DrawBooks()
        {
            SMEditorGUI.Explain("Every book on a shelf can be read, and taken along into the inventory. Which ones there are goes with the room: hymns in a chapel, muster rolls in a guardroom.");
            Part(P("books.collection"), "Collection", StudioPage.Books, SMEditorGUI.TooltipOf(P("books.collection")), () => DungeonParts.Books(profile),
                profile.books.collection == null ? "None of its own: the project's collection, with your books and the ones the game writes." : null);
            DungeonFields.Chance(P("books.fullness"), "How Full");
            DungeonFields.Toggle(P("books.mayBeTaken"), "Can Be Taken");

            SerializedProperty about = P("books.about");
            GUILayout.Label(SMEditorGUI.Text("About", SMEditorGUI.TooltipOf(about)), EditorStyles.miniBoldLabel);
            BookFields.About(about, BookSubject.None);
            var now = (BookSubject)about.intValue;
            SMEditorGUI.Explain(now == BookSubject.None
                ? $"Nothing chosen: what goes with the room and with {A(DungeonWords.Of(Kind))} ({BookFields.Of(DungeonBooks.SubjectOf(Kind), 5)})."
                : "Every shelf of this dungeon has books about these.");
            GUILayout.Space(4f);
            BookCollectionSO from = profile.books.collection != null ? profile.books.collection : BookCollectionSO.Default;
            shelf.Draw("On A Shelf In Its Library", from, from != null ? EditorUtility.GetDirtyCount(from) : 0,
                profile.books.about != BookSubject.None ? profile.books.about : DungeonBooks.SubjectOf(Kind, AreaRole.Library, ""), profile.books.fullness, PropLook.Of(Kind, profile.theme));
        }

        // ------------------------------------------------------------------ everything as it is

        /// <summary>Every field of the profile, as Unity shows it.</summary>
        public void DrawEverything()
        {
            if (!Section("Everything", "All Fields", null, "Every setting of the profile as Unity shows it, also the few that have no place above.", false))
                return;
            SerializedProperty p = so.GetIterator();
            for (bool more = p.NextVisible(true); more; more = p.NextVisible(false))
                if (p.propertyPath != "m_Script")
                    EditorGUILayout.PropertyField(p, true);
        }
    }
}
#endif
