#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The text files the game writes its books from (see <see cref="WrittenBooks"/>): where they are, what is wrong in them, and new ones.
/// The game reads a file again as soon as it was changed.
/// </summary>
public static class RecipeFiles
{
    /// <summary>Where new kinds are put: beside the project's own things, not into the package.</summary>
    public const string OwnFolder = "Assets/Resources/" + WrittenBooks.Folder;

    /// <summary>A file was changed, added or taken away.</summary>
    public static event Action Changed;

    private static readonly Dictionary<string, RecipeCheck> checks = new Dictionary<string, RecipeCheck>();

    /// <summary>All of them by name, kinds first, then the lists for all kinds (their names begin with _).</summary>
    public static List<TextAsset> All =>
        Resources.LoadAll<TextAsset>(WrittenBooks.Folder).Where(f => f != null)
            .OrderBy(f => f.name.StartsWith("_", StringComparison.Ordinal)).ThenBy(f => f.name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>What is wrong in a file (looked at once; again when it was changed).</summary>
    public static RecipeCheck CheckOf(TextAsset file)
    {
        if (!checks.TryGetValue(file.name, out RecipeCheck c))
            checks.Add(file.name, c = RecipeCheck.Of(file.name, file.text));
        return c;
    }

    /// <summary>The same if it was already looked at (null = not yet).</summary>
    public static RecipeCheck KnownOf(TextAsset file) => checks.TryGetValue(file.name, out RecipeCheck c) ? c : null;

    /// <summary>Forgets what was read.</summary>
    public static void Reload()
    {
        checks.Clear();
        WrittenBooks.Reload();
        BookCollectionSO.Default.Reload();
        Changed?.Invoke();
    }

    /// <summary>Opens a file at a line in the program that text files are opened with.</summary>
    public static void Open(TextAsset file, int line = 0)
    {
        if (line > 0)
            AssetDatabase.OpenAsset(file, line);
        else
            AssetDatabase.OpenAsset(file);
    }

    /// <summary>
    /// Makes a new kind of book: a text file to write on, with everything in it that can be written (null = it could not be made).
    /// </summary>
    public static TextAsset Make(string name)
    {
        name = new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-').ToArray()).Trim();
        name = string.Concat(name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
        if (name.Length == 0 || All.Exists(f => f.name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return null;
        SMAssetsEditor.EnsureFolder(OwnFolder);
        string path = OwnFolder + "/" + name + ".txt";
        File.WriteAllText(path, Begin(ObjectNames.NicifyVariableName(name)));
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        Reload();
        return AssetDatabase.LoadAssetAtPath<TextAsset>(path);
    }

    /// <summary>What stands in a new file: a small book that shows how it is done.</summary>
    internal static string Begin(string name) =>
        "// " + name + ". Every book of this kind is another one; a line that begins with // is not read.\n" +
        "title: The [Old|Lost|Forgotten] {animal} Of {place=town}\n" +
        "title: What {person} Saw In {place=town}\n" +
        "by: {person}\n" +
        "about: Stories, Travel\n" +
        "cover: 5A1F1C, 24324A, 2F4A2A\n" +
        "trim: C9A24A\n" +
        "look: Book\n" +
        "often: 1\n" +
        "let hero = person\n" +
        "---\n" +
        "# How It Began\n" +
        "\n" +
        "{hero} came to {place} on a {weekday} in {month}, with {3-9} coins and [a dog|a cough|no plan at all].\n" +
        "\n" +
        "@event 2-4\n" +
        "\n" +
        "# How It Ended\n" +
        "\n" +
        "[Nobody in {place} speaks of it.|It is still told in {place}, when the fire is low.] {hero} never said a word about it again.\n" +
        "\n" +
        "== event\n" +
        "In the first night something scratched at the door. It was {^person}, who had lost {the=animal}, or so {hero} was told.\n" +
        "On the {ordinal} day it rained, and the well said a name.\n" +
        "Then came {few} men with lamps, and asked for the {asked=trade}. There had been no {asked} in {place} for {20-60} years.\n" +
        "{hero} counted the steps to the cellar: {11-19} going down, one more coming up.\n" +
        "Somebody had written the date of tomorrow over the door.\n";

    private sealed class Import : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Any(Is) || deleted.Any(Is) || moved.Any(Is) || movedFrom.Any(Is))
                Reload();
        }

        private static bool Is(string path) => path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && path.Contains("/" + WrittenBooks.Folder + "/");
    }
}
#endif
