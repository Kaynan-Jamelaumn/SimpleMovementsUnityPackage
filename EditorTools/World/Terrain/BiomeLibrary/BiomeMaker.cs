#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProceduralDungeon;
using UnityEditor;
using UnityEngine;

/// <summary>A biome made from a recipe, with everything in it. It is in no world yet.</summary>
public sealed class MadeBiome
{
    public BiomeRecipe Recipe;
    /// <summary>Its asset, and what the Terrain Generator lists for it.</summary>
    public BiomeInstance Entry;
    /// <summary>What the project does not have: plants and pictures by name.</summary>
    public readonly List<string> Missing = new List<string>();
}

/// <summary>
/// Makes the biomes of the <see cref="BiomeLibrary"/>: a Biome asset with its land, climate, water, weather and ground, its trees and plants
/// from the prefabs of the project - as painted trees and painted grass where they can be -, and its rocks. What the first biome has made is used by
/// the next: a second biome with oaks takes the same oaks.
/// </summary>
public static class BiomeMaker
{
    /// <summary>One picture of a painted ground covers this much, in world units, so that what is painted on it is as large as in the world.</summary>
    public const float GroundSize = 10f;

    // Presets of what is drawn as painted trees, unless its prefab has a script that has to stay.
    private static readonly HashSet<string> TreePresets = new HashSet<string>
        { "Forest Tree", "Lone Tree", "Palm / Beach Tree", "Riverside Tree", "Dead Tree", "Ancient Tree", "Bush", "Berry Bush", "Cactus", "Coral" };

    // What is no tuft of blades is drawn with all its triangles: only near by, and without shadows.
    private const float SmallPlantDistance = 45f;

    // ------------------------------------------------------------------ what the project has

    // Prefabs by name, without the number at the end: "Oak" -> Oak_01, Oak_02, Oak_03. Read again for every use of the library.
    private static Dictionary<string, List<string>> plants;
    private static readonly Dictionary<string, Texture2D> grounds = new Dictionary<string, Texture2D>();

    static BiomeMaker() => EditorApplication.projectChanged += Forget;

    /// <summary>Forgets what prefabs and ground textures there are: they may have changed.</summary>
    public static void Forget()
    {
        plants = null;
        grounds.Clear();
        GroundStyles.Forget();
    }

    /// <summary>The prefabs a recipe means by a name: all with a number behind it, or the one that is called exactly so.</summary>
    public static List<GameObject> PlantsOf(string name)
    {
        var found = new List<GameObject>();
        foreach (string path in PathsOf(name))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab != null)
                found.Add(prefab);
        }
        return found;
    }

    private static List<string> PathsOf(string name)
    {
        plants ??= ReadPlants();
        return plants.TryGetValue(name, out List<string> paths) ? paths : new List<string>();
    }

    private static Dictionary<string, List<string>> ReadPlants()
    {
        var byName = new Dictionary<string, string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid), name = Path.GetFileNameWithoutExtension(path);
            // (Another pack may have an "Oak_01", too: the package's own trees go first.)
            if (!byName.TryGetValue(name, out string other) || (IsOurs(path) && !IsOurs(other)))
                byName[name] = path;
        }
        var all = new Dictionary<string, List<string>>();
        foreach (KeyValuePair<string, string> prefab in byName.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            all[prefab.Key] = new List<string> { prefab.Value };
            int end = prefab.Key.LastIndexOf('_');
            if (end <= 0 || !int.TryParse(prefab.Key.Substring(end + 1), out _))
                continue;
            string kind = prefab.Key.Substring(0, end);
            if (byName.ContainsKey(kind))
                continue;
            if (!all.TryGetValue(kind, out List<string> list))
                all[kind] = list = new List<string>();
            list.Add(prefab.Value);
        }
        return all;
    }

    private static bool IsOurs(string path) => path.Contains("/LowPolyTrees/");

    /// <summary>The picture of a ground, or null.</summary>
    public static Texture2D GroundOf(string name)
    {
        if (grounds.TryGetValue(name, out Texture2D known))
            return known;
        Texture2D found = null;
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Texture2D"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) != name)
                continue;
            bool ours = path.Contains("/PaintedTerrain/Ground/");
            if (found == null || ours)
                found = AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? found;
            if (ours)
                break;
        }
        return grounds[name] = found;
    }

    /// <summary>The picture of a ground in a style (see <see cref="GroundStyles"/>); the painted one where there is none in it.</summary>
    public static Texture2D GroundOf(string name, string style)
    {
        Texture2D found = GroundOf(GroundStyles.NameIn(name, style));
        return found != null ? found : GroundOf(name);
    }

    // ------------------------------------------------------------------ making

    /// <summary>
    /// Makes biomes. <paramref name="names"/>: what each is called. <paramref name="step"/> is told what is being made and how far it has come (0-1),
    /// and stops everything by returning false: nothing is returned for those that are not finished.
    /// </summary>
    /// <param name="chunk">How wide the chunks of their world are.</param>
    public static List<MadeBiome> Make(IReadOnlyList<BiomeRecipe> recipes, IReadOnlyList<string> names, float chunk, Func<string, float, bool> step = null)
    {
        Forget();
        PrefabShapeCache.Clear();
        var made = new List<MadeBiome>();
        int done = 0, all = Mathf.Max(1, recipes.Sum(CountOf));
        bool Go(string what) => step == null || step(what, done++ / (float)all);
        for (int i = 0; i < recipes.Count; i++)
        {
            var biome = new MadeBiome { Recipe = recipes[i], Entry = new BiomeInstance() };
            if (!Fill(biome, names[i], Go))
                break;
            biome.Entry.BiomePrefab = NewAsset(recipes[i], names[i], chunk, biome.Missing);
            made.Add(biome);
        }
        AssetDatabase.SaveAssets();
        return made;
    }

    private static int CountOf(BiomeRecipe recipe) => recipe.Parts.Sum(p => p.Plants.Sum(n => PathsOf(n).Count) + p.Grasses.Length + p.Props.Length * VersionsOf(p).Length);

    private static int[] VersionsOf(BiomePart part) => part.Versions ?? new[] { 0, 1, 2 };

    /// <summary>A Biome asset with the land, climate, water, weather and ground of a recipe.</summary>
    public static Biome NewAsset(BiomeRecipe recipe, string name, float chunk, List<string> missing = null)
    {
        var biome = ScriptableObject.CreateInstance<Biome>();
        biome.name = name;
        Apply(recipe, biome, chunk, missing);
        AssetDatabase.CreateAsset(biome, SMAssetsEditor.UniquePath(SMAssets.Biomes, name + ".asset"));
        return biome;
    }

    /// <summary>Gives a Biome asset everything a recipe says about it: land, climate, water, weather and ground. Its name and the style of its ground stay.</summary>
    public static void Apply(BiomeRecipe recipe, Biome biome, float chunk, List<string> missing = null)
    {
        recipe.Shape(biome, chunk);
        biome.minHeight = recipe.Heights.x;
        biome.maxHeight = recipe.Heights.y;
        biome.weight = recipe.Weight;
        GiveGround(recipe, biome, missing, GroundStyles.StyleFor(biome));
        Material look = recipe.Water != null ? LookOf(recipe) : null;
        float waves = recipe.Water?.Waves ?? 1f;
        biome.lakeWater = new BiomeWater { look = look, waves = waves };
        biome.pondWater = new BiomeWater { look = look, waves = waves };
    }

    /// <summary>Gives a Biome asset the textures of a recipe's ground, and nothing else of it. <paramref name="style"/>: null = the one that is chosen (<see cref="GroundStyles.Chosen"/>).</summary>
    public static void GiveGround(BiomeRecipe recipe, Biome biome, List<string> missing = null, string style = null)
    {
        style ??= GroundStyles.Chosen;
        Texture2D Find(string name)
        {
            Texture2D found = GroundOf(name, style);
            if (found == null && missing != null && !missing.Contains(name + " (ground)"))
                missing.Add(name + " (ground)");
            return found;
        }
        biome.texture = Find(recipe.Ground) ?? biome.texture;
        biome.textureVariations = null;
        biome.groundLayers = new List<GroundLayer>();
        foreach (GroundPart part in recipe.Layers)
        {
            Texture2D texture = Find(part.Texture);
            GroundLayer l = part.Layer;
            if (texture != null)
                biome.groundLayers.Add(new GroundLayer { texture = texture, place = l.place, amount = l.amount, size = l.size, softness = l.softness, from = l.from, to = l.to, scale = l.scale });
        }
    }

    /// <summary>A copy of the lake's look in the colours of a recipe. One there is already stays as it is.</summary>
    private static Material LookOf(BiomeRecipe recipe)
    {
        string path = SMAssetsEditor.Folder(SMAssets.Water) + "/" + recipe.Name + " Water.mat";
        var there = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (there != null)
            return there;
        Material lake = AssetDatabase.FindAssets("Water_NaturalLake t:Material").Select(g => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(m => m != null);
        if (lake == null)
            return null;
        var look = new Material(lake);
        Color shallow = recipe.Water.Shallow, deep = recipe.Water.Deep;
        look.SetColor("_ShallowColor", shallow);
        look.SetColor("_DeepColor", deep);
        look.SetColor("_UnderwaterColor", Color.Lerp(deep, shallow, 0.3f));
        AssetDatabase.CreateAsset(look, path);
        return look;
    }

    /// <summary>Finds and makes everything in a biome. False: it was stopped.</summary>
    private static bool Fill(MadeBiome made, string name, Func<string, bool> go)
    {
        BiomeRecipe recipe = made.Recipe;
        BiomeInstance to = made.Entry;
        to.pattern = PatternPresets.Named(recipe.Growth).Make();
        foreach (BiomePart part in recipe.Parts)
        {
            var things = new List<BiomePlant>();
            foreach (string plant in part.Plants)
            {
                List<GameObject> prefabs = PlantsOf(plant);
                if (prefabs.Count == 0 && !made.Missing.Contains(plant))
                    made.Missing.Add(plant);
                foreach (GameObject prefab in prefabs)
                {
                    if (!go($"{name}: {ObjectNames.NicifyVariableName(prefab.name.Replace('_', ' '))}"))
                        return false;
                    BiomePlant thing = PlantFrom(prefab, part);
                    if (thing != null)
                        things.Add(thing);
                }
            }
            foreach (string grass in part.Grasses)
            {
                if (!go($"{name}: {grass}"))
                    return false;
                foreach (GrassType type in BiomeGrass.Of(grass))
                    things.Add(new BiomePlant { Name = type.name, Grass = type, Choice = ChoiceOf(part, PlantForm.Cover) });
            }
            foreach (DungeonPrimitive prop in part.Props)
                foreach (int version in VersionsOf(part))
                {
                    if (!go($"{name}: {ObjectNames.NicifyVariableName(prop.ToString())}"))
                        return false;
                    GameObject prefab = version < WorldProps.VersionsOf(prop) ? WorldProps.Of(prop, version, part.Stone) : null;
                    if (prefab == null)
                        continue;
                    TreeKind painted = part.Painted ? PaintedProp(prefab, part.Sways) : null;
                    things.Add(new BiomePlant { Name = prefab.name, Prefab = prefab, Kind = painted, Choice = ChoiceOf(part, painted != null ? PlantForm.PaintedTree : PlantForm.Object) });
                }
            if (things.Count == 0)
                continue;
            if (part.IsCover)
                AddCover(to, part, things);
            else
                AddObjects(to, part, things);
        }
        return true;
    }

    private static PlantChoice ChoiceOf(BiomePart part, PlantForm form) =>
        new PlantChoice { Form = form, Preset = part.Preset, Tag = part.Tag ?? ObjectChooser.TagFor(part.Preset), What = "" };

    /// <summary>A plant as it grows in a part: as grass, as painted trees or as copies of its prefab. Null: nothing can be made of it.</summary>
    private static BiomePlant PlantFrom(GameObject prefab, BiomePart part)
    {
        var log = new StringBuilder();
        try
        {
            if (part.IsCover)
            {
                GrassType grass = GrassTypeBuilder.FindFor(prefab);
                if (grass == null && (grass = GrassTypeBuilder.FindOrMake(prefab, 1f, log)) != null && grass.Solid)
                {
                    grass.maxDistance = SmallPlantDistance;
                    grass.shadowDistance = 0f;
                    EditorUtility.SetDirty(grass);
                }
                return grass != null ? new BiomePlant { Name = prefab.name, Grass = grass, Choice = ChoiceOf(part, PlantForm.Cover) } : null;
            }
            // (Fruit to pick needs its script: such a tree stays a prefab.)
            TreeKind tree = TreePresets.Contains(part.Preset) && string.IsNullOrEmpty(TreeConverter.Special(prefab)) ? TreeKindBuilder.FindOrMake(prefab, log) : null;
            return new BiomePlant { Name = prefab.name, Prefab = prefab, Kind = tree, Choice = ChoiceOf(part, tree != null ? PlantForm.PaintedTree : PlantForm.Object) };
        }
        catch (Exception problem) when (!(problem is ExitGUIException))
        {
            Debug.LogException(problem, prefab); // one plant that cannot be made must not keep the others from it
            return null;
        }
    }

    /// <summary>A prop as a kind of painted plant. It stands still in the wind, or sways like weed in the water; it has no leaves to lose. One there is already stays as it is.</summary>
    private static TreeKind PaintedProp(GameObject prefab, bool sways)
    {
        bool known = TreeKindBuilder.Find(TreeKindBuilder.SourceOf(prefab)) != null;
        TreeKind kind = TreeKindBuilder.FindOrMake(prefab, new StringBuilder());
        if (kind == null || known)
            return kind;
        kind.movement = sways ? TreeMovement.Waves : TreeMovement.None;
        kind.leavesPerMinute = 0f;
        kind.maxDistance = 220f;
        kind.shadowDistance = 45f;
        EditorUtility.SetDirty(kind);
        return kind;
    }

    private static void AddObjects(BiomeInstance to, BiomePart part, List<BiomePlant> things)
    {
        foreach (BiomeObject added in BiomeFiller.Add(to, things))
        {
            if (added.limits.mode == PlacementMode.Scatter)
                added.probabilityToSpawn *= part.Amount;
            part.Rules?.Invoke(added);
        }
    }

    private static void AddCover(BiomeInstance to, BiomePart part, List<BiomePlant> things)
    {
        GroundCover cover = CoverPresets.Named(part.Preset).Make();
        foreach (BiomePlant thing in things)
            cover.kinds.Add(new GroundCoverKind { type = thing.Grass });
        cover.density = Mathf.Clamp(cover.density * part.Amount, 0.05f, 60f);
        part.CoverRules?.Invoke(cover);
        to.groundCover.Add(cover);
    }

    // ------------------------------------------------------------------ into a world

    /// <summary>A name for a new biome that no other biome of the generator has, nor any of <paramref name="taken"/>.</summary>
    public static string FreeName(TerrainGenerator generator, string wanted, ICollection<string> taken = null)
    {
        bool Taken(string n) => (taken != null && taken.Contains(n)) || (generator != null && generator.BiomeDefinitions != null && Array.Exists(generator.BiomeDefinitions, d => d?.BiomePrefab != null && d.BiomePrefab.name == n));
        string name = wanted;
        for (int i = 2; Taken(name); i++)
            name = wanted + " " + i;
        return name;
    }

    /// <summary>How wide a chunk of its world is, as its landforms count.</summary>
    public static float WidthOf(TerrainGenerator generator) => generator != null ? generator.ChunkSize - 1 : 240f;

    /// <summary>
    /// Makes biomes and adds them to a generator, as one step to undo. Entries of it that are empty are filled first. Returns what was made;
    /// null: it was stopped, and the generator is as it was.
    /// </summary>
    /// <param name="replace">They take the place of all the biomes there are.</param>
    public static List<MadeBiome> AddTo(TerrainGenerator generator, IReadOnlyList<BiomeRecipe> recipes, Func<string, float, bool> step = null, bool replace = false)
    {
        var names = new List<string>();
        foreach (BiomeRecipe recipe in recipes)
            names.Add(FreeName(replace ? null : generator, recipe.Name, names));
        List<MadeBiome> made = Make(recipes, names, WidthOf(generator), step);
        if (made.Count < recipes.Count)
        {
            foreach (MadeBiome half in made)
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(half.Entry.BiomePrefab));
            return null;
        }
        Change(generator, made.Count == 1 ? "Add " + made[0].Recipe.Name : "Add Biomes", g =>
        {
            List<BiomeInstance> all = replace || g.BiomeDefinitions == null ? new List<BiomeInstance>() : g.BiomeDefinitions.ToList();
            foreach (MadeBiome biome in made)
            {
                int empty = all.FindIndex(IsEmpty);
                if (empty >= 0)
                    all[empty] = biome.Entry;
                else
                    all.Add(biome.Entry);
            }
            g.BiomeDefinitions = all.ToArray();
        });
        return made;
    }

    /// <summary>
    /// Makes one biome of a generator what a recipe says: its asset gets the land, climate, water, weather and ground, and its trees, plants, rocks and grass
    /// are replaced. Its name stays. An entry without an asset gets a new one. Null: it was stopped, and nothing has changed.
    /// </summary>
    public static MadeBiome TurnInto(TerrainGenerator generator, int index, BiomeRecipe recipe, Func<string, float, bool> step = null)
    {
        Forget();
        PrefabShapeCache.Clear();
        Biome biome = generator.BiomeDefinitions[index]?.BiomePrefab;
        string name = biome != null ? biome.name : FreeName(generator, recipe.Name);
        var made = new MadeBiome { Recipe = recipe, Entry = new BiomeInstance() };
        int done = 0, all = Mathf.Max(1, CountOf(recipe));
        if (!Fill(made, name, what => step == null || step(what, done++ / (float)all)))
            return null;
        if (biome != null)
        {
            Undo.RecordObject(biome, "Ready-Made Biome");
            Apply(recipe, biome, WidthOf(generator), made.Missing);
            EditorUtility.SetDirty(biome);
        }
        else
        {
            biome = NewAsset(recipe, name, WidthOf(generator), made.Missing);
        }
        made.Entry.BiomePrefab = biome;
        Change(generator, "Ready-Made Biome", g => g.BiomeDefinitions[index] = made.Entry);
        AssetDatabase.SaveAssets();
        return made;
    }

    private static bool IsEmpty(BiomeInstance entry) =>
        entry == null || (entry.BiomePrefab == null && (entry.runtimeObjects == null || entry.runtimeObjects.Count == 0) && (entry.groundCover == null || entry.groundCover.Count == 0));

    private static void Change(TerrainGenerator generator, string what, Action<TerrainGenerator> change)
    {
        Undo.RecordObject(generator, what);
        change(generator);
        EditorUtility.SetDirty(generator);
        PrefabUtility.RecordPrefabInstancePropertyModifications(generator);
    }

    /// <summary>Changes settings of the generator that its scripts keep to themselves, with undo.</summary>
    public static void Set(TerrainGenerator generator, Action<SerializedObject> change)
    {
        var so = new SerializedObject(generator);
        change(so);
        so.ApplyModifiedProperties();
    }
}
#endif
