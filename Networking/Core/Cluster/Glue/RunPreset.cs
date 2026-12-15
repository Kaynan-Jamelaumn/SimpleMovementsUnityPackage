#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// One entry of the preset catalog behind <see cref="RunSpec.Mode"/>: everything the portal on the CITY decided (profile, size, difficulty, floors, depth, capacity) collapsed into a key both processes ship. The seed is NOT here: the dungeon node derives
    /// it from the run id with its own process key, so the city never learns it.
    /// <para>Threading: a plain value; build it once and treat it as read-only.</para>
    /// </summary>
    public sealed class RunPreset
    {
        public string Key = "";
        public string ProfileName = "";
        public string ManagerId = "";
        public string Label = "";
        public int Size;
        public int FloorCount;
        public int Depth;
        public int MaxPlayers;
        /// <summary>Quantised by the catalog (a multiple of 0.25).</summary>
        public float Difficulty;

        public bool Validate(out string why)
        {
            why = "";
            if (!GameNet.Security.Validate.Id(Key, ClusterLimits.MaxRunKeyChars))
                why = "the preset key is not valid";
            else if (string.IsNullOrEmpty(ProfileName) || ProfileName.Length > 64)
                why = "the profile name is missing or too long";
            else if (MaxPlayers < 1 || MaxPlayers > ClusterLimits.MaxRunPlayers)
                why = "the preset's capacity is out of range";
            else if (Size < 0 || FloorCount < 1 || FloorCount > 1000 || Depth < 0 || Depth > 1000)
                why = "a number of the preset is out of range";
            else if (!GameNet.Security.Validate.Finite(Difficulty) || Difficulty < 0f || Difficulty > 100f)
                why = "the difficulty is out of range";
            return why.Length == 0;
        }
    }

    /// <summary>The preset catalog a dungeon node ships (Unity: a ScriptableObject). An unknown key makes <c>PrepareRun</c> refused.
    /// <para>Threading: called on the main thread only.</para></summary>
    public interface IRunPresetCatalog
    {
        bool TryGet(string key, out RunPreset preset);
    }

    /// <summary>
    /// A catalog held in a dictionary (tests, and the Unity catalog's own index). It refuses a duplicate or invalid key when it is built, so a collision is found at start, not in the middle of a run.
    /// <para>Threading: build on one thread, then read from any (it does not change afterwards).</para>
    /// </summary>
    public sealed class DictionaryRunPresetCatalog : IRunPresetCatalog
    {
        private readonly Dictionary<string, RunPreset> byKey = new Dictionary<string, RunPreset>(StringComparer.Ordinal);

        public int Count => byKey.Count;

        public DictionaryRunPresetCatalog Add(RunPreset preset)
        {
            if (preset == null)
                throw new ArgumentNullException(nameof(preset));
            if (!preset.Validate(out string why))
                throw new ArgumentException("An invalid preset: " + why, nameof(preset));
            if (byKey.ContainsKey(preset.Key))
                throw new ArgumentException("A preset key is listed twice.", nameof(preset));
            byKey[preset.Key] = preset;
            return this;
        }

        public bool TryGet(string key, out RunPreset preset)
        {
            preset = null;
            return key != null && byKey.TryGetValue(key, out preset);
        }
    }
}
#endif
