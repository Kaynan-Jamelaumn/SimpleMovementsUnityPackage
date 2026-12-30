#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimpleMovements.Setup
{
    /// <summary>
    /// One-click fixes for the warnings a newer Unity prints about assets made with an older one
    /// (Setup ▸ Project Files). Each one lists what it will change and asks first, and
    /// logs what it changed. Neither can be undone with Ctrl+Z: commit or back up the project first.
    /// <list type="bullet">
    /// <item><b>Re-save Old Mesh Assets</b> - for "Serialized file ... contains a Mesh object at version 9, below the
    /// supported minimum (10). Use AssetDatabase.ForceReserializeAssets on this file to upgrade it." (effect packs often
    /// ship such meshes). Finds every text-serialized .asset under Assets/ holding a mesh older than
    /// <see cref="MinimumMeshVersion"/> and re-saves it in the current format; the meshes themselves do not change.</item>
    /// <item><b>Convert Models Using External Materials</b> - for "MaterialLocation.External is obsolete. External
    /// Material Location is no longer supported." Switches each such model to embedded materials and remaps them to
    /// material files found with the model's own naming and search options (what the legacy setting looked for), as the
    /// Materials tab's Search and Remap button does, so it keeps its look.</item>
    /// <item><b>Re-save Selected Assets</b> - the same re-save for whatever is selected in the Project window (folders
    /// included): for a binary asset the scan cannot read, or another warning that asks for ForceReserializeAssets.</item>
    /// </list>
    /// </summary>
    public static class UnityUpgradeTools
    {
        private const string MeshTitle = "Re-save Old Mesh Assets";
        private const string ModelTitle = "Convert Models Using External Materials";
        private const string SelectedTitle = "Re-save Selected Assets";

        /// <summary>The oldest Mesh format Unity 7000 reads without a warning (the minimum its own warning names).</summary>
        public const int MinimumMeshVersion = 10;

        // ------------------------------------------------------------------ old meshes

        [MenuItem(SMMenu.ProjectFiles + "Re-save Old Mesh Assets", false, SMMenu.Order.ProjectFiles + 20)]
        private static void ResaveOldMeshes()
        {
            List<string> paths = FindOldMeshAssets(out int binary, out bool cancelled);
            if (cancelled)
                return;
            if (paths.Count == 0)
            {
                EditorUtility.DisplayDialog(MeshTitle, "No mesh saved in a format older than version " + MinimumMeshVersion +
                    " was found in the text-serialized .asset files under Assets/." + (binary > 0
                        ? "\n\n" + binary + " .asset file(s) are binary and were not read: if Unity still warns about one, select it and use " + SelectedTitle + "."
                        : ""), "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog(MeshTitle, Describe(paths, "asset(s) hold a mesh saved in an old format") +
                    "\n\nThey are rewritten in the current format (the meshes do not change). This cannot be undone: commit or back up first.",
                    "Re-save", "Cancel"))
                return;
            Reserialize(paths, "Re-saved {0} asset(s) holding an old-format mesh");
        }

        /// <summary>
        /// The text-serialized .asset files under Assets/ that hold a mesh older than <see cref="MinimumMeshVersion"/>
        /// (project-relative paths). <paramref name="binary"/> counts the .asset files that are binary (not read).
        /// Folders Unity ignores (hidden, or ending in ~) are skipped.
        /// </summary>
        public static List<string> FindOldMeshAssets(out int binary, out bool cancelled)
        {
            var found = new List<string>();
            binary = 0;
            cancelled = false;
            string root = Application.dataPath.Replace('\\', '/');
            List<string> files = AssetFiles(root);
            var head = new byte[5];
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    if (i % 50 == 0 && EditorUtility.DisplayCancelableProgressBar(MeshTitle, "Reading " + Path.GetFileName(files[i]), (float)i / files.Count))
                    {
                        cancelled = true;
                        return found;
                    }
                    int read;
                    using (var s = new FileStream(files[i], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        read = s.Read(head, 0, head.Length);
                    if (!SerializedAssetVersions.IsText(head, read))
                    {
                        binary++;
                        continue;
                    }
                    int v = SerializedAssetVersions.OldestVersion(File.ReadAllText(files[i]), SerializedAssetVersions.MeshClassId);
                    if (v >= 0 && v < MinimumMeshVersion)
                        found.Add("Assets" + files[i].Replace('\\', '/').Substring(root.Length));
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            return found;
        }

        private static List<string> AssetFiles(string root)
        {
            var files = new List<string>();
            var dirs = new Stack<string>();
            dirs.Push(root);
            while (dirs.Count > 0)
            {
                string dir = dirs.Pop();
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (!name.StartsWith(".", StringComparison.Ordinal) && !name.EndsWith("~", StringComparison.Ordinal))
                        dirs.Push(sub);
                }
                files.AddRange(Directory.GetFiles(dir, "*.asset"));
            }
            files.Sort(StringComparer.Ordinal);
            return files;
        }

        // ------------------------------------------------------------------ models using external materials

        [MenuItem(SMMenu.ProjectFiles + "Convert Models Using External Materials", false, SMMenu.Order.ProjectFiles + 21)]
        private static void ConvertExternalMaterialModels()
        {
            var paths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is ModelImporter importer && UsesExternalMaterials(importer) && !paths.Contains(path))
                    paths.Add(path);
            }
            paths.Sort(StringComparer.Ordinal);
            if (paths.Count == 0)
            {
                EditorUtility.DisplayDialog(ModelTitle, "No model under Assets/ uses the legacy \"Use External Materials\" location.", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog(ModelTitle, Describe(paths, "model(s) use the legacy \"Use External Materials\" location") +
                    "\n\nEach is switched to \"Use Embedded Materials\" and remapped to the material files the legacy setting found, " +
                    "with the model's own naming and search options, then reimported. Import settings cannot be undone with Ctrl+Z: commit or back up first.",
                    "Convert", "Cancel"))
                return;

            for (int i = 0; i < paths.Count; i++)
            {
                EditorUtility.DisplayProgressBar(ModelTitle, paths[i], (float)i / paths.Count);
                try
                {
                    var importer = (ModelImporter)AssetImporter.GetAtPath(paths[i]);
                    importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                    // What the importer's own Search and Remap button does: remap each material to a material file found
                    // with these naming and search options (it saves them; the location change stays pending until the reimport).
                    importer.SearchAndRemapMaterials(importer.materialName, importer.materialSearch);
                    importer.SaveAndReimport();
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
            }
            Debug.Log("Converted " + paths.Count + " model(s) from the legacy \"Use External Materials\" location to embedded materials remapped to " +
                "your material files:\n" + string.Join("\n", paths) + "\n\nCheck that each looks as before. A material with no matching file stays " +
                "embedded: assign yours in the model's Materials tab (Remapped Materials) or use its Search and Remap button.");
        }

        /// <summary>
        /// True for the legacy "Use External Materials" location. Compared by value (it is 0 in every Unity version) so
        /// this compiles without the obsolete-member warning newer Unity versions give for the enum member.
        /// </summary>
        private static bool UsesExternalMaterials(ModelImporter importer) => (int)importer.materialLocation == 0;

        // ------------------------------------------------------------------ selected assets

        [MenuItem(SMMenu.ProjectFiles + "Re-save Selected Assets", false, SMMenu.Order.ProjectFiles + 22)]
        private static void ResaveSelected()
        {
            List<string> paths = SelectedAssetPaths();
            if (paths.Count == 0)
            {
                EditorUtility.DisplayDialog(SelectedTitle, "Select the assets or folders to re-save in the Project window (under Assets/) first.", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog(SelectedTitle, Describe(paths, "selected asset(s)") +
                    "\n\nThey are rewritten in the current format (their content does not change). This cannot be undone: commit or back up first.",
                    "Re-save", "Cancel"))
                return;
            Reserialize(paths, "Re-saved {0} selected asset(s) in the current format");
        }

        [MenuItem(SMMenu.ProjectFiles + "Re-save Selected Assets", true)]
        private static bool CanResaveSelected() => Selection.assetGUIDs != null && Selection.assetGUIDs.Length > 0;

        /// <summary>The selected assets under Assets/, folders expanded to the assets inside them.</summary>
        private static List<string> SelectedAssetPaths()
        {
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in Selection.assetGUIDs ?? Array.Empty<string>())
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                    continue;
                if (!AssetDatabase.IsValidFolder(path))
                {
                    paths.Add(path);
                    continue;
                }
                foreach (string inner in AssetDatabase.FindAssets(string.Empty, new[] { path }))
                {
                    string p = AssetDatabase.GUIDToAssetPath(inner);
                    if (!string.IsNullOrEmpty(p) && !AssetDatabase.IsValidFolder(p))
                        paths.Add(p);
                }
            }
            return paths.ToList();
        }

        // ------------------------------------------------------------------ shared

        private static void Reserialize(List<string> paths, string done)
        {
            AssetDatabase.ForceReserializeAssets(paths, ForceReserializeAssetsOptions.ReserializeAssets);
            Debug.Log(string.Format(done, paths.Count) + ":\n" + string.Join("\n", paths));
        }

        private static string Describe(List<string> paths, string what)
        {
            const int Shown = 12;
            string list = string.Join("\n", paths.Take(Shown).Select(p => "- " + p));
            if (paths.Count > Shown)
                list += "\n... and " + (paths.Count - Shown) + " more (all are listed in the Console afterwards)";
            return paths.Count + " " + what + ":\n" + list;
        }
    }
}
#endif
