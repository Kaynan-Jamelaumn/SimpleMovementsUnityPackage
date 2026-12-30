#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>Something that is put into a biome: what it is, and what was chosen for it (see <see cref="ObjectChooser"/>).</summary>
public sealed class BiomePlant
{
    public string Name;
    /// <summary>The prefab, or null (a kind of tree or grass was given directly).</summary>
    public GameObject Prefab;
    /// <summary>What <see cref="PlantForm.PaintedTree"/> draws.</summary>
    public TreeKind Kind;
    /// <summary>What <see cref="PlantForm.Cover"/> plants.</summary>
    public GrassType Grass;
    public PlantChoice Choice;
}

/// <summary>
/// Puts plants, rocks and other objects into a biome, each with the rules of its preset. Several of the same preset share its
/// density, so three oaks make a wood as thick as one oak would; grass of the same preset grows as one mix.
/// </summary>
public static class BiomeFiller
{
    /// <summary>The chance (%) of an object that nothing is known about, if it is small. Wider ones are rarer.</summary>
    public const float UnknownChance = 0.2f;

    /// <summary>Adds them. Returns the new objects, in order; <paramref name="report"/> gets a line for each plant.</summary>
    public static List<BiomeObject> Add(BiomeInstance to, IReadOnlyList<BiomePlant> plants, StringBuilder report = null)
    {
        var made = new List<BiomeObject>();
        var sharing = new Dictionary<string, int>();
        foreach (BiomePlant plant in plants)
        {
            if (plant.Choice.Form == PlantForm.Cover || plant.Choice.Preset == null)
                continue;
            sharing.TryGetValue(plant.Choice.Preset, out int count);
            sharing[plant.Choice.Preset] = count + 1;
        }

        foreach (BiomePlant plant in plants)
        {
            if (plant.Choice.Form == PlantForm.Cover)
            {
                if (plant.Grass != null)
                    AddGrass(to, plant, report);
                continue;
            }
            BiomeObject added = MakeObject(plant);
            int count = plant.Choice.Preset != null ? sharing[plant.Choice.Preset] : 1;
            if (count > 1 && added.limits.mode == PlacementMode.Scatter)
                added.probabilityToSpawn /= count;
            to.runtimeObjects.Add(added);
            made.Add(added);
            report?.Append("• ").Append(plant.Name).Append(": ").Append(plant.Choice.What).Append(added.IsPaintedTree ? ", drawn as painted trees" : ", placed as objects")
                .Append(plant.Choice.Preset != null ? $", with the rules of {plant.Choice.Preset}" : ", with rules from its size")
                .Append(count > 1 && added.limits.mode == PlacementMode.Scatter ? $" (its density shared by {count})" : "")
                .Append(plant.Choice.Note != null ? $" - {plant.Choice.Note}" : "").Append(".\n");
        }
        return made;
    }

    /// <summary>The object a plant becomes.</summary>
    public static BiomeObject MakeObject(BiomePlant plant)
    {
        ObjectPreset preset = plant.Choice.Preset != null ? ObjectPresets.Named(plant.Choice.Preset) : null;
        BiomeObject made = preset != null ? preset.Make() : new BiomeObject();
        made.terrainObject = plant.Prefab;
        if (plant.Choice.Form == PlantForm.PaintedTree && plant.Kind != null)
        {
            made.drawnAs = PlacedObjectDrawing.PaintedTree;
            made.treeKind = plant.Kind;
        }
        made.groupTag = plant.Choice.Tag ?? "";
        if (preset == null)
        {
            ObjectShaper.Shape(made);
            Vector3 size = ObjectShaper.SizeOf(ObjectShaper.ShapeOf(made));
            float wide = Mathf.Max(1f, Mathf.Max(size.x, size.z) / 1.5f);
            made.probabilityToSpawn = UnknownChance / (wide * wide);
        }
        return made;
    }

    /// <summary>Adds a kind of grass to the biome's cover of its preset, or makes that cover.</summary>
    private static void AddGrass(BiomeInstance to, BiomePlant plant, StringBuilder report)
    {
        GroundCover cover = to.groundCover.Find(c => c != null && c.name == plant.Choice.Preset);
        bool made = cover == null;
        if (made)
        {
            CoverPreset preset = CoverPresets.Named(plant.Choice.Preset);
            cover = preset != null ? preset.Make() : new GroundCover();
            to.groundCover.Add(cover);
        }
        bool there = cover.kinds.Exists(k => k != null && k.type == plant.Grass);
        if (!there)
            cover.kinds.Add(new GroundCoverKind { type = plant.Grass });
        report?.Append("• ").Append(plant.Name).Append(": ").Append(plant.Choice.What)
            .Append(made ? $", covers the ground as {cover.name}" : there ? $", is in {cover.name} already" : $", added to the mix of {cover.name}").Append(".\n");
    }
}

/// <summary>Sets how an object sits on the ground from its measured size and shape: tall and thin like a tree, flat like a rug, round like a rock.</summary>
public static class ObjectShaper
{
    /// <summary>What the object is measured by: its kind of tree when it is drawn as painted trees, else its prefab. Null: nothing.</summary>
    public static PrefabShape ShapeOf(BiomeObject def) =>
        def.IsPaintedTree ? PrefabShapeCache.Get(def.treeKind) : def.terrainObject != null ? PrefabShapeCache.Get(def.terrainObject) : null;

    /// <summary>Its size at scale 1 (width, height, depth), or zero.</summary>
    public static Vector3 SizeOf(PrefabShape shape) =>
        shape != null && shape.TryGetSizeBox(out Vector3 min, out Vector3 max) ? Vector3.Scale(max - min, shape.RootScale) : Vector3.zero;

    /// <summary>Group Tag, footprint, tilt and ground-contact limits from the measured shape. The other rules stay.</summary>
    public static void Shape(BiomeObject def)
    {
        PrefabShape shape = ShapeOf(def);
        if (shape == null)
            return;
        if (string.IsNullOrEmpty(def.groupTag))
            def.groupTag = def.SourceName;
        if (!shape.TryGetSizeBox(out Vector3 min, out Vector3 max))
            return;
        Vector3 size = SizeOf(shape);
        float width = Mathf.Max(size.x, size.z), height = size.y;

        bool tall = height > 2f * width;
        bool flat = height < 0.35f * width;
        bool large = width > 4f;

        // What rests on the ground.
        def.ground.anchor = GroundAnchor.BoundsBottom;
        if (shape.HasBase)
        {
            def.ground.footprint = FootprintSource.Automatic;
            def.ground.footprintScale = 1f;
        }
        else if (tall && shape.HasColliders && (shape.ColliderMax.x - shape.ColliderMin.x) < 0.6f * (max.x - min.x))
        {
            def.ground.footprint = FootprintSource.Colliders;
            def.ground.footprintScale = 1f;
        }
        else
        {
            def.ground.footprint = FootprintSource.Automatic;
            def.ground.footprintScale = tall ? 0.25f : 1f;
        }

        // Tilt and ground contact by shape. (A painted tree has a trunk, however wide its crown is.)
        if (tall || def.IsPaintedTree)
        {
            // Trees, poles, pillars: stay upright.
            def.orientation.mode = OrientationMode.RandomYaw;
            def.orientation.terrainAlignment = 0.1f;
            def.orientation.maxTilt = 8f;
            def.ground.sinkDepth = 0.1f;
            def.ground.maxPenetration = 0.4f;
            def.ground.maxFloating = 0.1f;
        }
        else if (flat)
        {
            // Rugs, lily pads, debris: lie on the ground.
            def.orientation.mode = OrientationMode.RandomYaw;
            def.orientation.terrainAlignment = 1f;
            def.orientation.maxTilt = 90f;
            def.ground.sinkDepth = 0.02f;
            def.ground.maxPenetration = 0.15f;
            def.ground.maxFloating = 0.05f;
        }
        else
        {
            // Rocks, bushes, stumps: follow the ground.
            def.orientation.mode = OrientationMode.RandomYaw;
            def.orientation.terrainAlignment = 0.7f;
            def.orientation.maxTilt = 35f;
            def.ground.sinkDepth = Mathf.Clamp(height * 0.08f, 0.03f, 0.4f);
            def.ground.maxPenetration = Mathf.Clamp(height * 0.3f, 0.2f, 1.5f);
            def.ground.maxFloating = 0.1f;
        }
        if (large)
        {
            def.ground.maxFloating = Mathf.Max(def.ground.maxFloating, 0.15f);
            def.biomes.footprintInBiome = true;
        }
        def.ground.verifyAfterSpawn = height > 0.5f;
        def.minSpacing = 0f;   // worked out from the measured size
    }
}
#endif
