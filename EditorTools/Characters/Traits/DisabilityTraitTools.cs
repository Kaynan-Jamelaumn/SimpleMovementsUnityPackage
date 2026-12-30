#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Creates every disability trait at once (Characters ▸ Abilities and Traits ▸ Create Disability Traits): one Trait asset
/// per preset of <see cref="DisabilityTraitPresets"/>, in Characters/Traits/Disabilities (or the selected folder),
/// added to the Trait Database, with the degrees and sides of one thing (Limp / Bad Leg / Lame, the two blind eyes, Hard
/// Of Hearing / Deaf...) made mutually exclusive. Traits that already exist (by name) are kept - their exclusive links
/// are completed - so it can be run again after an update to get the new ones. It can also bring what the existing ones
/// do to the sight and the hearing up to date (blur, colour blindness, glare, tics...): only those parts change; costs,
/// stats, messages, sounds and anything else edited by hand stay as they are.
/// </summary>
public static class DisabilityTraitTools
{
    [MenuItem(SMMenu.Abilities + "Create Disability Traits", false, SMMenu.Order.Abilities + 2)]
    private static void CreateAll()
    {
        int choice = EditorUtility.DisplayDialogComplex("Disability traits",
            "Create the disability traits that are missing?\n\nExisting traits can also get the latest sight and hearing of their preset " +
            "(blur, colour blindness, glare, floaters, shaking eyes, tics, muffled hearing...). Only those parts are changed: costs, stats, " +
            "messages, sounds and your other edits are kept.",
            "Create missing + update senses", "Cancel", "Create missing only");
        if (choice == 1)
            return;
        bool update = choice == 0;
        string folder = SMAssetsEditor.SelectedFolderOr(SMAssets.Traits + "/Disabilities");
        TraitDatabase database = TraitDatabase.Instance;

        // What exists already, by name: in the database and anywhere in the project.
        var byName = new Dictionary<string, Trait>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string guid in AssetDatabase.FindAssets("t:Trait"))
        {
            var t = AssetDatabase.LoadAssetAtPath<Trait>(AssetDatabase.GUIDToAssetPath(guid));
            if (t != null && !byName.ContainsKey(t.Name))
                byName[t.Name] = t;
        }

        int created = 0, kept = 0, linked = 0, updated = 0;
        var groups = new Dictionary<string, List<Trait>>();
        foreach (TraitPresets.Preset preset in DisabilityTraitPresets.Build())
        {
            if (!byName.TryGetValue(preset.name, out Trait trait))
            {
                trait = TraitPresets.CreateAsset(preset, folder);
                byName[preset.name] = trait;
                created++;
            }
            else
            {
                kept++;
                if (update && UpdateSenses(trait, preset))
                    updated++;
            }
            if (database != null)
                database.AddTrait(trait);
            if (string.IsNullOrEmpty(preset.group))
                continue;
            if (!groups.TryGetValue(preset.group, out List<Trait> list))
                groups[preset.group] = list = new List<Trait>();
            list.Add(trait);
        }

        // Degrees and sides of one thing: only one of each group can be taken.
        foreach (List<Trait> list in groups.Values)
        {
            foreach (Trait a in list)
            {
                bool changed = false;
                foreach (Trait b in list)
                {
                    if (a == b || a.mutuallyExclusiveTraits.Contains(b))
                        continue;
                    a.mutuallyExclusiveTraits.Add(b);
                    changed = true;
                    linked++;
                }
                if (changed)
                    EditorUtility.SetDirty(a);
            }
        }
        if (database != null)
            EditorUtility.SetDirty(database);
        AssetDatabase.SaveAssets();

        string where = database != null ? "and added to the Trait Database" : "(no Trait Database found: Setup ▸ Create Settings and Databases ▸ Trait Database adds them)";
        string senses = update ? $" The sight and hearing of {updated} of them were brought up to date." : "";
        string message = $"{created} disability trait(s) created in {folder}, {kept} already there, {linked} exclusive link(s) set {where}.{senses}\n\n" +
                         "They have a negative cost: picking one gives trait points. A class that lists its Selectable Traits needs them " +
                         "added to that list to offer them at character creation.";
        Debug.Log("[Traits] " + message.Replace("\n\n", " "));
        EditorUtility.DisplayDialog("Disability traits", message, "OK");
    }

    /// <summary>
    /// Gives an existing trait what its preset now does to the sight and the hearing. Impaired Sight and Impaired
    /// Hearing behaviours are updated (or added when the trait has none); an Episodes behaviour with the preset's label
    /// gets the preset's sight, hearing and tics (its stats, timing, messages and sounds stay). True if anything changed.
    /// </summary>
    private static bool UpdateSenses(Trait trait, TraitPresets.Preset preset)
    {
        Trait source = preset.create();
        if (source == null)
            return false;
        bool changed = false;
        var used = new HashSet<TraitBehaviour>(ReferenceComparer<TraitBehaviour>.Instance); // each of the trait's answers one of the preset's
        Undo.RecordObject(trait, "Update disability senses");
        foreach (TraitBehaviour b in source.behaviours)
        {
            switch (b)
            {
                case VisionImpairmentTrait sight:
                {
                    VisionImpairmentTrait mine = Find<VisionImpairmentTrait>(trait, used, v => v.eye == sight.eye) ?? Find<VisionImpairmentTrait>(trait, used, null);
                    if (mine == null)
                    {
                        trait.behaviours.Add(sight);
                        used.Add(sight);
                        changed = true;
                    }
                    else if (!Same(mine.sight, sight.sight) || mine.eye != sight.eye || mine.when != sight.when)
                    {
                        mine.sight = sight.sight.Clone();
                        mine.eye = sight.eye;
                        mine.when = sight.when;
                        changed = true;
                    }
                    break;
                }
                case HearingImpairmentTrait ears:
                {
                    HearingImpairmentTrait mine = Find<HearingImpairmentTrait>(trait, used, h => h.ear == ears.ear) ?? Find<HearingImpairmentTrait>(trait, used, null);
                    if (mine == null)
                    {
                        trait.behaviours.Add(ears);
                        used.Add(ears);
                        changed = true;
                    }
                    else if (!Mathf.Approximately(mine.volume, ears.volume) || !Mathf.Approximately(mine.muffled, ears.muffled) ||
                             !Mathf.Approximately(mine.ringing, ears.ringing) || mine.ear != ears.ear)
                    {
                        mine.volume = ears.volume;
                        mine.muffled = ears.muffled;
                        mine.ringing = ears.ringing;
                        mine.ear = ears.ear;
                        changed = true;
                    }
                    break;
                }
                case EpisodicDisabilityTrait episode:
                {
                    EpisodicDisabilityTrait mine = Find<EpisodicDisabilityTrait>(trait, used, e => string.Equals(e.label, episode.label, System.StringComparison.OrdinalIgnoreCase));
                    if (mine == null)
                        break; // an episode is gameplay too: never added behind the designer's back
                    if (!Same(mine.sight, episode.sight) || !Mathf.Approximately(mine.hearing, episode.hearing) ||
                        !Mathf.Approximately(mine.muffled, episode.muffled) || !Mathf.Approximately(mine.ringing, episode.ringing) ||
                        mine.tic != episode.tic || !Mathf.Approximately(mine.ticsPerMinute, episode.ticsPerMinute) ||
                        !Mathf.Approximately(mine.ticNoise, episode.ticNoise))
                    {
                        mine.sight = episode.sight != null ? episode.sight.Clone() : new VisionEffect();
                        mine.hearing = episode.hearing;
                        mine.muffled = episode.muffled;
                        mine.ringing = episode.ringing;
                        mine.tic = episode.tic;
                        mine.ticsPerMinute = episode.ticsPerMinute;
                        mine.ticNoise = episode.ticNoise;
                        changed = true;
                    }
                    break;
                }
            }
        }
        Object.DestroyImmediate(source);
        if (changed)
            EditorUtility.SetDirty(trait);
        return changed;
    }

    /// <summary>The trait's first behaviour of type T that is not taken yet and matches (null = any); marked taken.</summary>
    private static T Find<T>(Trait trait, HashSet<TraitBehaviour> used, System.Predicate<T> match) where T : TraitBehaviour
    {
        foreach (TraitBehaviour b in trait.behaviours)
        {
            if (b is T t && !used.Contains(t) && (match == null || match(t)))
            {
                used.Add(t);
                return t;
            }
        }
        return null;
    }

    private static bool Same(VisionEffect a, VisionEffect b)
    {
        if (a == null || b == null)
            return a == b;
        return JsonUtility.ToJson(a) == JsonUtility.ToJson(b);
    }
}
#endif
