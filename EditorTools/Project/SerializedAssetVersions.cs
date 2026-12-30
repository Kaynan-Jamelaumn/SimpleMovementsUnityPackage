#if UNITY_EDITOR
using System;

namespace SimpleMovements.Setup
{
    /// <summary>
    /// Reads the format version of objects in a text-serialized (YAML) Unity asset, without loading it. A newer Unity
    /// warns about assets saved in a format it no longer reads natively ("contains a Mesh object at version 9, below
    /// the supported minimum (10)"); <see cref="UnityUpgradeTools"/> uses this to find them.
    /// </summary>
    public static class SerializedAssetVersions
    {
        /// <summary>Unity's class id of Mesh in serialized files (the "!u!43" of each mesh object's header line).</summary>
        public const int MeshClassId = 43;

        /// <summary>
        /// The lowest <c>serializedVersion</c> of the objects of class <paramref name="classId"/> in a text-serialized
        /// asset, or -1 when it holds none (or none with a version). Each object starts at a header line
        /// "--- !u!&lt;class&gt; &amp;&lt;file id&gt;" and its own version is its first field "serializedVersion: N" indented
        /// by two spaces (nested structures are indented further or start with "- "). Windows line endings are fine.
        /// </summary>
        public static int OldestVersion(string yaml, int classId)
        {
            if (string.IsNullOrEmpty(yaml))
                return -1;
            string header = "--- !u!" + classId + " &";
            const string Key = "\n  serializedVersion: ";
            int oldest = -1;
            int at = yaml.StartsWith(header, StringComparison.Ordinal) ? 0 : yaml.IndexOf("\n" + header, StringComparison.Ordinal);
            while (at >= 0)
            {
                int end = yaml.IndexOf("\n--- ", at + 1, StringComparison.Ordinal);
                if (end < 0)
                    end = yaml.Length;
                int key = yaml.IndexOf(Key, at, StringComparison.Ordinal);
                if (key >= 0 && key < end)
                {
                    int start = key + Key.Length, stop = start;
                    while (stop < end && stop - start < 9 && yaml[stop] >= '0' && yaml[stop] <= '9')
                        stop++;
                    if (stop > start)
                    {
                        int v = int.Parse(yaml.Substring(start, stop - start), System.Globalization.CultureInfo.InvariantCulture);
                        if (oldest < 0 || v < oldest)
                            oldest = v;
                    }
                }
                at = end < yaml.Length ? yaml.IndexOf("\n" + header, end, StringComparison.Ordinal) : -1;
            }
            return oldest;
        }

        /// <summary>True when the bytes start like a text-serialized Unity file ("%YAML").</summary>
        public static bool IsText(byte[] head, int count) =>
            count >= 5 && head[0] == (byte)'%' && head[1] == (byte)'Y' && head[2] == (byte)'A' && head[3] == (byte)'M' && head[4] == (byte)'L';
    }
}
#endif
