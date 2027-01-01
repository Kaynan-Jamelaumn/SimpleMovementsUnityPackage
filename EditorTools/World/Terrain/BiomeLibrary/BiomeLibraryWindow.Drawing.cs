#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon;
using UnityEditor;
using UnityEngine;

// BiomeLibraryWindow: how it is drawn - the head, the ready-made worlds, the cards, the side with everything about one biome or about what was added, and the foot with
// the button (see BiomeLibraryWindow.cs).
public sealed partial class BiomeLibraryWindow
{
    private const float HeadHeight = 66f, PictureHeight = 104f, NameHeight = 42f, Gap = 10f, SideWidth = 316f, ShelfTitle = 26f, WorldsHeight = 74f;

    private Vector2 scroll, detailsScroll;
    private Action later;

    // ------------------------------------------------------------------ styles

    private static GUIStyle headTitle, headText, cardName, cardNote, tick, tag, sideTitle, addButton;

    private static GUIStyle HeadTitle => headTitle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 20, alignment = TextAnchor.MiddleLeft, normal = { textColor = Color.white }, hover = { textColor = Color.white } };
    private static GUIStyle HeadText => headText ??= new GUIStyle(EditorStyles.label) { fontSize = 11, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, normal = { textColor = new Color(0.93f, 0.96f, 0.95f) }, hover = { textColor = new Color(0.93f, 0.96f, 0.95f) } };
    private static GUIStyle CardName => cardName ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 12, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
    private static GUIStyle CardNote => cardNote ??= new GUIStyle(SMEditorGUI.MutedLine) { fontSize = 10 };
    private static GUIStyle Tick => tick ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0), normal = { textColor = Color.white }, hover = { textColor = Color.white } };
    private static GUIStyle Tag => tag ??= new GUIStyle(EditorStyles.miniLabel) { fontSize = 10, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white }, hover = { textColor = Color.white } };
    private static GUIStyle SideTitle => sideTitle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 16, wordWrap = true };
    private static GUIStyle AddButton => addButton ??= new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold };

    private static Color CardColor => EditorGUIUtility.isProSkin ? new Color(0.17f, 0.18f, 0.19f) : new Color(0.93f, 0.94f, 0.94f);
    private static readonly Color Chosen = new Color(0.16f, 0.62f, 0.48f);

    // ------------------------------------------------------------------ the window

    private void OnGUI()
    {
        if (generator == null && Event.current.type == EventType.Layout)
            generator = FindAnyObjectByType<TerrainGenerator>();
        if (Event.current.type == EventType.MouseMove)
            Repaint();

        List<BiomeRecipe> wanted = Wanted;
        var all = new Rect(0f, 0f, position.width, position.height);
        DrawHead(new Rect(0f, 0f, all.width, HeadHeight));
        float y = DrawShelves(new Rect(Gap, HeadHeight + 8f, all.width - 2f * Gap, 20f)) + 8f;
        y = DrawWorlds(new Rect(Gap, y, all.width - 2f * Gap, WorldsHeight)) + 6f;
        float footHeight = FootHeight(wanted, all.width);
        var middle = new Rect(Gap, y, all.width - 2f * Gap, all.yMax - footHeight - y);
        bool beside = all.width >= 780f;
        if (beside || done != null)
        {
            Rect side = beside ? new Rect(middle.xMax - SideWidth, middle.y, SideWidth, middle.height - 6f) : new Rect(middle.x, middle.y, middle.width, middle.height - 6f);
            DrawSide(side);
            if (!beside)
                middle.height = 0f;
            else
                middle.width -= SideWidth + Gap;
        }
        if (middle.height > 10f)
            DrawCards(middle);
        DrawFoot(new Rect(0f, all.yMax - footHeight, all.width, footHeight), wanted);

        if (later != null && Event.current.type == EventType.Repaint)
        {
            // (After the pass: it takes a while, and other windows come up.)
            Action now = later;
            later = null;
            EditorApplication.delayCall += () => now();
        }
    }

    /// <summary>The title, on a strip of the library's own pictures.</summary>
    private void DrawHead(Rect r)
    {
        string[] strip = { "Forest", "Beach", "Mountains", "Enchanted Forest", "Coral Reef", "Dunes" };
        int count = Mathf.Clamp(Mathf.CeilToInt(r.width / 230f), 2, strip.Length);
        for (int i = 0; i < count; i++)
        {
            BiomeRecipe recipe = BiomeLibrary.Named(strip[i]);
            BiomePictures.Fill(new Rect(r.x + r.width * i / count, r.y, Mathf.Ceil(r.width / count) + 1f, r.height), recipe != null ? BiomePictures.Of(recipe) : null, 0.48f);
        }
        var text = new Rect(r.x + 16f, r.y + 10f, r.width - 32f, 26f);
        float world = Mathf.Clamp(r.width * 0.24f, 104f, 210f), style = GroundStyles.All.Count > 1 ? Mathf.Clamp(r.width * 0.13f, 84f, 110f) : 0f, left = text.width - world - 12f - (style > 0f ? style + 12f : 0f);
        GUI.Label(new Rect(text.x, text.y, left, 26f), "Biome Library", HeadTitle);
        GUI.Label(new Rect(text.x, text.y + 26f, left, 18f), "Complete biomes: land, climate, weather, ground, trees, plants, rocks and water. Tick some and add them to your world.", HeadText);
        if (style > 0f)
        {
            var at = new Rect(text.xMax - world - 12f - style, text.y, style, 16f);
            GUI.Label(at, SMEditorGUI.Text("Ground style", StyleTooltip), HeadText);
            string[] names = GroundStyles.All.ToArray();
            int now = Array.IndexOf(names, GroundStyles.Chosen), chosenStyle = EditorGUI.Popup(new Rect(at.x, text.y + 20f, style, 19f), now, names);
            if (chosenStyle != now)
                GroundStyles.Chosen = names[chosenStyle];
        }
        GUI.Label(new Rect(text.xMax - world, text.y, world, 16f), "Add to", HeadText);
        generator = (TerrainGenerator)EditorGUI.ObjectField(new Rect(text.xMax - world, text.y + 20f, world, 19f), generator, typeof(TerrainGenerator), true);
    }

    private const string StyleTooltip = "What the ground textures of the biomes you add look like. You can change it later for a biome or for all of them: Terrain Generator > Biomes > Ground Style. Biomes of several styles can be in one world.";

    /// <summary>The shelves to choose from, and the search. Returns where it ends.</summary>
    private float DrawShelves(Rect r)
    {
        var row = new SMEditorGUI.Row(r);
        string s = field.OnGUI(row.Right(Mathf.Clamp(r.width * 0.24f, 110f, 220f), 8f), search);
        if (s != search)
        {
            search = s;
            scroll = Vector2.zero;
        }
        float x = row.rest.x, y = r.y;
        for (int i = -1; i <= (int)BiomeShelf.Sea; i++)
        {
            int number = i;
            string name = i < 0 ? $"All {BiomeLibrary.All.Count}" : BiomeLibrary.NameOf((BiomeShelf)i);
            float wide = EditorStyles.miniButton.CalcSize(SMEditorGUI.Text(name)).x + 12f;
            if (x > row.rest.x && x + wide > row.rest.xMax)
            {
                x = row.rest.x;
                y += 23f;
            }
            bool on = shelf == i && search.Length == 0;
            if (GUI.Toggle(new Rect(x, y, wide, 20f), on, SMEditorGUI.Text(name), EditorStyles.miniButton) && !on)
            {
                shelf = number;
                search = "";
                GUIUtility.keyboardControl = 0;
                scroll = Vector2.zero;
            }
            x += wide + 4f;
        }
        return y + 20f;
    }

    // ------------------------------------------------------------------ ready-made worlds

    private float DrawWorlds(Rect r)
    {
        int count = BiomeLibrary.Sets.Count, across = Mathf.Max(2, Mathf.Min(count, Mathf.FloorToInt((r.width + Gap) / 165f)));
        float wide = (r.width - (across - 1) * Gap) / across, bottom = r.y;
        for (int i = 0; i < count; i++)
        {
            BiomeSet set = BiomeLibrary.Sets[i];
            var card = new Rect(r.x + i % across * (wide + Gap), r.y + i / across * (WorldsHeight + 6f), wide, WorldsHeight);
            bottom = card.yMax;
            bool on = chosen.Count == set.Biomes.Length && set.Biomes.All(chosen.Contains), over = card.Contains(Event.current.mousePosition);
            Frame(card, on, over);
            for (int k = 0; k < 4; k++)
            {
                BiomeRecipe recipe = BiomeLibrary.Named(set.Biomes[k * (set.Biomes.Length - 1) / 3]);
                BiomePictures.Fill(new Rect(card.x + card.width * k / 4f, card.y, Mathf.Ceil(card.width / 4f), card.height - 26f), recipe != null ? BiomePictures.Of(recipe) : null);
            }
            GUI.Label(new Rect(card.x + 8f, card.yMax - 25f, card.width - 40f, 24f), set.Name, CardName);
            GUI.Label(new Rect(card.xMax - 34f, card.yMax - 25f, 28f, 24f), set.Biomes.Length.ToString(), SMEditorGUI.MutedRight);
            if (GUI.Button(card, SMEditorGUI.Text("", $"{set.Name} - {set.Text}\n\n{string.Join(", ", set.Biomes)}\n\nClick to tick these biomes."), GUIStyle.none))
            {
                chosen.Clear();
                if (!on)
                    chosen.AddRange(set.Biomes);
                done = null;
            }
        }
        return bottom;
    }

    // ------------------------------------------------------------------ the cards

    private void DrawCards(Rect r)
    {
        List<BiomeRecipe> list = BiomeLibrary.All.Where(Fits).ToList();
        if (list.Count == 0)
        {
            GUI.Label(r, "No biome is called that.", SMEditorGUI.Centred);
            return;
        }
        float inside = r.width - 15f;
        int across = Mathf.Max(1, Mathf.FloorToInt((inside + Gap) / (176f + Gap)));
        float wide = (inside - (across - 1) * Gap) / across, high = PictureHeight + NameHeight;

        // Where everything is: a title for every shelf, then its cards.
        float y = 0f;
        var titles = new List<(float y, string name)>();
        var cards = new List<(Rect r, BiomeRecipe recipe)>();
        foreach (IGrouping<BiomeShelf, BiomeRecipe> group in list.GroupBy(b => b.Shelf))
        {
            titles.Add((y, BiomeLibrary.NameOf(group.Key)));
            y += ShelfTitle;
            int i = 0;
            foreach (BiomeRecipe recipe in group)
            {
                cards.Add((new Rect(i % across * (wide + Gap), y + i / across * (high + Gap), wide, high), recipe));
                i++;
            }
            y += Mathf.CeilToInt(i / (float)across) * (high + Gap) + 4f;
        }
        scroll = GUI.BeginScrollView(r, scroll, new Rect(0f, 0f, inside, y));
        foreach ((float at, string name) in titles)
            GUI.Label(new Rect(0f, at, inside, ShelfTitle), name, SMEditorGUI.Title);
        foreach ((Rect at, BiomeRecipe recipe) in cards)
            if (at.yMax > scroll.y && at.y < scroll.y + r.height)
                DrawCard(at, recipe);
        GUI.EndScrollView();
    }

    private void DrawCard(Rect r, BiomeRecipe recipe)
    {
        bool on = chosen.Contains(recipe.Name), over = r.Contains(Event.current.mousePosition);
        Frame(r, on, over);
        var picture = new Rect(r.x, r.y, r.width, PictureHeight);
        BiomePictures.Fill(picture, BiomePictures.Of(recipe));
        if (InWorld(recipe) != null)
        {
            var ribbon = new Rect(picture.x + 6f, picture.yMax - 22f, 82f, 16f);
            SMEditorGUI.Paint(ribbon, new Color(0.04f, 0.09f, 0.08f, 0.78f));
            GUI.Label(ribbon, "in your world", Tag);
        }
        var box = new Rect(picture.xMax - 28f, picture.y + 6f, 22f, 22f);
        SMEditorGUI.Paint(box, on ? Color.white : new Color(1f, 1f, 1f, 0.75f));
        SMEditorGUI.Paint(new Rect(box.x + 2f, box.y + 2f, 18f, 18f), on ? Chosen : new Color(0.07f, 0.1f, 0.1f, 0.72f));
        if (on)
            GUI.Label(box, "✓", Tick);
        GUI.Label(new Rect(r.x + 9f, picture.yMax + 3f, r.width - 14f, 20f), recipe.Name, CardName);
        GUI.Label(new Rect(r.x + 9f, picture.yMax + 21f, r.width - 14f, 16f), Climate(recipe), CardNote);
        if (GUI.Button(r, SMEditorGUI.Text("", recipe.Text), GUIStyle.none))
        {
            shown = recipe.Name;
            Toggle(recipe);
        }
        else if (over && Event.current.type == EventType.MouseMove && chosen.Count == 0 && done == null)
        {
            shown = recipe.Name;
        }
    }

    private static void Frame(Rect r, bool on, bool over)
    {
        float edge = on ? 3f : over ? 2f : 1f;
        SMEditorGUI.Paint(new Rect(r.x - edge, r.y - edge, r.width + 2f * edge, r.height + 2f * edge), on ? Chosen : over ? SMEditorGUI.Accent : SMEditorGUI.LineColor);
        SMEditorGUI.Paint(r, CardColor);
    }

    // ------------------------------------------------------------------ the side

    private void DrawSide(Rect r)
    {
        SMEditorGUI.Paint(new Rect(r.x - 1f, r.y - 1f, r.width + 2f, r.height + 2f), SMEditorGUI.LineColor);
        SMEditorGUI.Paint(r, CardColor);
        GUILayout.BeginArea(new Rect(r.x + 1f, r.y + 1f, r.width - 2f, r.height - 2f));
        detailsScroll = GUILayout.BeginScrollView(detailsScroll);
        if (done != null)
            DrawDone(r.width - 32f);
        else
            DrawBiome(BiomeLibrary.Named(shown) ?? BiomeLibrary.All[0], r.width - 32f);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    private void DrawBiome(BiomeRecipe recipe, float width)
    {
        Rect picture = GUILayoutUtility.GetRect(width, width * 9f / 16f, GUILayout.ExpandWidth(false));
        picture.x += 8f;
        BiomePictures.Fill(picture, BiomePictures.Of(recipe));
        using (new GUILayout.HorizontalScope())
        {
            GUILayout.Space(8f);
            using (new GUILayout.VerticalScope())
                DescribeBiome(recipe, width);
        }
    }

    private void DescribeBiome(BiomeRecipe recipe, float width)
    {
        GUILayout.Label(recipe.Name, SideTitle);
        GUILayout.Label(recipe.Text, SMEditorGUI.Wrapped);
        GUILayout.Space(6f);
        if (recipe.Placement != BiomePlacement.Volcanic)
        {
            Fact("Climate");
            SMEditorGUI.Bar(GUILayoutUtility.GetRect(width, 15f, GUILayout.ExpandWidth(false)), recipe.Temperature, Word(recipe.Temperature, "ice-cold", "cold", "mild", "warm", "hot"), new Color(0.86f, 0.45f, 0.25f),
                "How warm it is where this biome is found.");
            GUILayout.Space(2f);
            if (recipe.Placement == BiomePlacement.Land)
                SMEditorGUI.Bar(GUILayoutUtility.GetRect(width, 15f, GUILayout.ExpandWidth(false)), recipe.Moisture, Word(recipe.Moisture, "very dry", "dry", "neither dry nor wet", "wet", "very wet"), new Color(0.27f, 0.55f, 0.85f),
                    "How wet it is where this biome is found.");
        }
        Fact("Ground");
        DrawGrounds(recipe, width);
        if (GroundStyles.All.Count > 1)
            DrawStyles(width);
        Fact("In It");
        GUILayout.Label(ContentsOf(recipe), SMEditorGUI.Wrapped);
        GUILayout.Space(8f);
        using (new EditorGUILayout.HorizontalScope())
        {
            bool on = chosen.Contains(recipe.Name);
            if (GUILayout.Button(on ? "Untick" : "Tick", GUILayout.Height(24f)))
                Toggle(recipe);
            Biome there = InWorld(recipe);
            if (there != null && GUILayout.Button(new GUIContent("Show In My World", "Generates the world in the Scene view around the nearest place where this biome is."), GUILayout.Height(24f)))
                later = () => BiomeFinder.Show(generator, there);
        }
        GUILayout.Space(8f);
    }

    private static void Fact(string name)
    {
        GUILayout.Space(5f);
        GUILayout.Label(name, EditorStyles.miniBoldLabel);
    }

    private static void DrawGrounds(BiomeRecipe recipe, float width)
    {
        const float size = 46f;
        Rect row = GUILayoutUtility.GetRect(width, size, GUILayout.ExpandWidth(false));
        void Draw(int i, string name, string where)
        {
            var at = new Rect(row.x + i * (size + 4f), row.y, size, size);
            Texture2D picture = BiomeMaker.GroundOf(name, GroundStyles.Chosen);
            if (picture != null)
                BiomePictures.Fill(at, picture);
            else
                SMEditorGUI.Paint(at, SMEditorGUI.GrooveColor);
            SMEditorGUI.Tip(at, $"{ObjectNames.NicifyVariableName(name)}: {where}" + (picture == null ? " (not in this project)" : ""));
        }
        Draw(0, recipe.Ground, "everywhere");
        for (int i = 0; i < recipe.Layers.Length && (i + 2) * (size + 4f) <= width + 4f; i++)
            Draw(i + 1, recipe.Layers[i].Texture, WhereIs(recipe.Layers[i].Layer));
    }

    /// <summary>The styles to choose from, right under what they change.</summary>
    private void DrawStyles(float width)
    {
        GUILayout.Space(5f);
        IReadOnlyList<string> styles = GroundStyles.All;
        Rect row = GUILayoutUtility.GetRect(width, 34f, GUILayout.ExpandWidth(false));
        float wide = Mathf.Min(132f, (row.width - 6f * (styles.Count - 1)) / styles.Count);
        for (int i = 0; i < styles.Count; i++)
        {
            var r = new Rect(row.x + i * (wide + 6f), row.y, wide, row.height);
            bool on = GroundStyles.Chosen == styles[i];
            Frame(r, on, r.Contains(Event.current.mousePosition));
            BiomePictures.Fill(new Rect(r.x, r.y, 52f, r.height), GroundStyles.SampleOf(styles[i]), 0f, 0.3f);
            GUI.Label(new Rect(r.x + 59f, r.y, r.width - 60f, r.height), styles[i], CardName);
            if (GUI.Button(r, SMEditorGUI.Text("", StyleTooltip), GUIStyle.none))
                GroundStyles.Chosen = styles[i];
        }
        // (What is in the world already keeps its style until one asks for another.)
        string style = GroundStyles.Chosen;
        List<Biome> others = generator != null ? GroundStyles.BiomesOf(generator).FindAll(b => GroundStyles.WouldChange(b, style)) : new List<Biome>();
        if (others.Count > 0)
        {
            GUILayout.Space(5f);
            string what = others.Count == 1 ? $"Make {others[0].name} {style} Too" : $"Make My {others.Count} Biomes {style} Too";
            if (GUILayout.Button(SMEditorGUI.Text(what, "The biomes your world has now: shows the same grounds in this style. Where each of them shows stays as it is, and undo brings the others back. For one biome alone: Terrain Generator > Biomes > (the biome) > Ground > Style."), GUILayout.Width(width)))
                later = () => GroundStyles.ChangeAll(others, style);
        }
        GUILayout.Space(3f);
    }

    private static string WhereIs(GroundLayer layer)
    {
        switch (layer.place)
        {
            case GroundPlace.Patches: return $"in patches, on {layer.amount * 100f:0} % of the ground";
            case GroundPlace.Slopes: return $"on ground steeper than {layer.from:0}°";
            case GroundPlace.High: return $"above a height of {layer.from:0}";
            case GroundPlace.Low: return $"below a height of {layer.to:0}";
            default: return "near the water";
        }
    }

    private static readonly Dictionary<BiomeRecipe, string> contents = new Dictionary<BiomeRecipe, string>();

    /// <summary>"Oak, Birch, Fern, Woodland Grass, boulders..."</summary>
    private static string ContentsOf(BiomeRecipe recipe)
    {
        if (contents.TryGetValue(recipe, out string known))
            return known;
        var names = new List<string>();
        foreach (BiomePart part in recipe.Parts)
        {
            names.AddRange(part.Plants.Select(n => ObjectNames.NicifyVariableName(n.Replace('_', ' '))));
            names.AddRange(part.Grasses);
            names.AddRange(part.Props.Select(p => ObjectNames.NicifyVariableName(p.ToString())));
        }
        return contents[recipe] = string.Join(", ", names.Distinct());
    }

    // ------------------------------------------------------------------ what was added

    private void DrawDone(float width)
    {
        using (new GUILayout.HorizontalScope())
        {
            GUILayout.Space(8f);
            using (new GUILayout.VerticalScope())
                DescribeDone(width);
        }
    }

    private void DescribeDone(float width)
    {
        GUILayout.Space(8f);
        GUILayout.Label(done.Made.Count == 1 ? $"{done.Made[0].Recipe.Name} is in your world" : $"{done.Made.Count} biomes are in your world", SideTitle);
        GUILayout.Label("Show makes the world in the Scene view, at the nearest place of that biome. All of it can be changed in the Terrain Generator, under Biomes. Undo takes it back.", SMEditorGUI.Muted);
        GUILayout.Space(6f);
        foreach (MadeBiome made in done.Made)
        {
            Rect r = GUILayoutUtility.GetRect(width, 34f, GUILayout.ExpandWidth(false));
            BiomePictures.Fill(new Rect(r.x, r.y, 54f, 30f), BiomePictures.Of(made.Recipe));
            Biome biome = made.Entry.BiomePrefab;
            string share = biome == null ? null : done.Shares.TryGetValue(biome, out float part) ? $"{SMEditorGUI.Percent(part)} of the {(biome.placement == BiomePlacement.Ocean ? "sea" : "land")}" :
                biome.placement == BiomePlacement.Beach ? "along the sea" : biome.placement == BiomePlacement.Volcanic ? "on volcanoes" : null;
            GUI.Label(new Rect(r.x + 62f, r.y, width - 124f, share != null ? 17f : 30f), biome != null ? biome.name : made.Recipe.Name, CardName);
            if (share != null)
                GUI.Label(new Rect(r.x + 62f, r.y + 15f, width - 124f, 15f), share, CardNote);
            if (biome != null && GUI.Button(new Rect(r.xMax - 56f, r.y + 5f, 56f, 20f), "Show"))
                later = () => BiomeFinder.Show(generator, biome);
        }
        if (done.Missing.Count > 0)
        {
            GUILayout.Space(4f);
            EditorGUILayout.HelpBox("Not in this project, and left out: " + string.Join(", ", done.Missing.Select(m => ObjectNames.NicifyVariableName(m))) + ".", MessageType.Warning);
        }
        GUILayout.Space(8f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Select The Terrain Generator", GUILayout.Height(24f)))
                Selection.activeObject = generator;
            if (GUILayout.Button("Close", GUILayout.Height(24f), GUILayout.Width(64f)))
                done = null;
        }
        GUILayout.Space(8f);
    }

    // ------------------------------------------------------------------ the foot

    private float FootHeight(List<BiomeRecipe> wanted, float width)
    {
        return 48f + OptionsHeight(PlaceOptions(OptionsFor(wanted), new Rect(12f, 0f, width - 24f, 18f))) + (Problem(wanted) != null ? 20f : 0f);
    }

    private static float OptionsHeight(int rows) => rows > 0 ? 2f + 22f * rows : 0f;

    /// <summary>What there is to choose for the biomes that are ticked.</summary>
    private List<(string Name, string Tooltip, bool On, Action<bool> Set)> OptionsFor(List<BiomeRecipe> wanted)
    {
        var options = new List<(string, string, bool, Action<bool>)>();
        if (wanted.Count == 0 || generator == null)
            return options;
        int there = CountIn(generator);
        if (there > 0)
            options.Add(($"Instead of the {there} there are", "Takes the biomes there are now out of the Terrain Generator and puts these in their place. Their assets stay in the project.", replace, v => replace = v));
        if (SeaIsOff && wanted.Any(NeedsSea))
            options.Add(("Turn the sea on", "Beaches and sea biomes need Water and Oceans, which are off in this Terrain Generator.", turnOnSea, v => turnOnSea = v));
        if (wanted.Any(b => b.Placement == BiomePlacement.Volcanic) && VolcanoesAreOff)
            options.Add(("Turn volcanoes on", "The volcanic biome is only on volcanoes, which are off in this Terrain Generator.", turnOnVolcanoes, v => turnOnVolcanoes = v));
        if (wanted.Any(b => b.Placement == BiomePlacement.Land || b.Placement == BiomePlacement.Ocean))
            options.Add(("Balance", "Sets how often each new biome is chosen (its Weight), so that each gets its part of this world, whatever its climate. Without it a desert or a dark forest may hardly ever turn up. Your other biomes keep their weights.", balance, v => balance = v));
        if (TexturesAreAutomatic)
            options.Add(($"Ground textures {BiomeMaker.GroundSize:0} units wide", "So large the painted grounds look right: leaves, shells and stones on them are as large as in the world. (Terrain Material > Texture Size)", fitTextures, v => fitTextures = v));
        return options;
    }

    /// <summary>Puts the options beside each other, in as many rows as they need. Returns how many that are.</summary>
    private static int PlaceOptions(List<(string Name, string Tooltip, bool On, Action<bool> Set)> options, Rect first, Action<int, Rect> draw = null)
    {
        float x = first.x;
        int row = 0;
        for (int i = 0; i < options.Count; i++)
        {
            float wide = EditorStyles.toggle.CalcSize(SMEditorGUI.Text(options[i].Name)).x + 6f;
            if (x > first.x && x + wide > first.xMax)
            {
                x = first.x;
                row++;
            }
            draw?.Invoke(i, new Rect(x, first.y + 22f * row, wide, first.height));
            x += wide + 12f;
        }
        return options.Count > 0 ? row + 1 : 0;
    }

    private void DrawFoot(Rect r, List<BiomeRecipe> wanted)
    {
        SMEditorGUI.Paint(r, SMEditorGUI.HeaderColor);
        SMEditorGUI.Paint(new Rect(r.x, r.y, r.width, 1f), SMEditorGUI.LineColor);
        string problem = Problem(wanted);
        float y = r.y + 6f;
        if (problem != null)
        {
            GUI.Label(new Rect(r.x + 12f, y, r.width - 24f, 18f), SMEditorGUI.Text(" " + problem, null, SMEditorGUI.UnityIcon("console.warnicon.sml")), EditorStyles.label);
            y += 20f;
        }
        List<(string Name, string Tooltip, bool On, Action<bool> Set)> options = OptionsFor(wanted);
        y += OptionsHeight(PlaceOptions(options, new Rect(r.x + 12f, y, r.width - 24f, 18f), (i, at) =>
        {
            bool on = GUI.Toggle(at, options[i].On, SMEditorGUI.Text(options[i].Name, options[i].Tooltip), EditorStyles.toggle);
            if (on != options[i].On)
                options[i].Set(on);
        }));
        var line = new SMEditorGUI.Row(new Rect(r.x + 12f, y, r.width - 24f, 32f));
        using (new EditorGUI.DisabledScope(wanted.Count == 0 || problem != null))
        {
            Color before = GUI.backgroundColor;
            GUI.backgroundColor = wanted.Count > 0 && problem == null ? new Color(0.35f, 0.95f, 0.72f) : before;
            string text = wanted.Count == 0 ? "Add To My World" : wanted.Count == 1 ? $"Add {wanted[0].Name}" : $"Add {wanted.Count} Biomes";
            if (GUI.Button(line.Right(190f, 10f), text, AddButton))
                later = AddChosen;
            GUI.backgroundColor = before;
        }
        if (wanted.Count > 0 && GUI.Button(SMEditorGUI.Middle(line.Right(72f, 10f), 22f), "Untick All"))
            chosen.Clear();
        GUI.Label(line.rest, wanted.Count == 0 ? "Nothing is ticked yet. Click a biome or one of the ready-made worlds." : string.Join(", ", chosen), SMEditorGUI.RowName);
    }

    // ------------------------------------------------------------------ words

    private static string Climate(BiomeRecipe r)
    {
        switch (r.Placement)
        {
            case BiomePlacement.Beach: return Word(r.Temperature, "ice-cold", "cold", "mild", "warm", "hot") + " · along the sea";
            case BiomePlacement.Ocean: return Word(r.Temperature, "ice-cold", "cold", "mild", "warm", "hot") + " · under the sea";
            case BiomePlacement.Volcanic: return "on volcanoes";
            default: return Word(r.Temperature, "ice-cold", "cold", "mild", "warm", "hot") + " · " + Word(r.Moisture, "very dry", "dry", "medium wet", "wet", "very wet");
        }
    }

    private static string Word(float value, params string[] words) => words[Mathf.Clamp((int)(value * words.Length), 0, words.Length - 1)];
}
#endif
