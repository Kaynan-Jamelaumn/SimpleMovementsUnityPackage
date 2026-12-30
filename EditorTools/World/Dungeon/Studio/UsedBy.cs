#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>The dungeons that use a table or a theme, at the end of its inspector, and a menu to give it to others.</summary>
    internal sealed class UsedBy
    {
        private readonly Object asset;
        private readonly Func<DungeonProfile, Object> get;
        private readonly Action<DungeonProfile, Object> set;
        private readonly Predicate<DungeonProfile> among;
        private List<DungeonProfile> all;

        /// <param name="among">Which dungeons it is something for at all (null = any).</param>
        public UsedBy(Object asset, Func<DungeonProfile, Object> get, Action<DungeonProfile, Object> set, Predicate<DungeonProfile> among = null)
        {
            this.asset = asset;
            this.get = get;
            this.set = set;
            this.among = among;
        }

        /// <summary>One of the dungeons that use it (null = there is none).</summary>
        public DungeonProfile First => All.Find(Uses);

        private List<DungeonProfile> All => all ??= SMEditorGUI.All<DungeonProfile>().FindAll(p => among == null || among(p));
        private bool Uses(DungeonProfile p) => p != null && get(p) == asset;

        public void Draw()
        {
            GUILayout.Space(6f);
            SMEditorGUI.Line(3f);
            var names = new List<string>();
            var users = new List<DungeonProfile>();
            foreach (DungeonProfile p in All)
                if (Uses(p))
                {
                    users.Add(p);
                    names.Add(p.name);
                }
            int hit = SMEditorGUI.Chosen(names, "+ Dungeon", out Rect at, "No dungeon uses it yet.", "Gives it to a dungeon.");
            if (hit >= 0)
                SMEditorGUI.Change(users[hit], "Take out " + asset.name, () => set(users[hit], null));
            else if (hit == -2)
            {
                all = null;
                var menu = new GenericMenu();
                if (All.Count == 0)
                    menu.AddDisabledItem(new GUIContent("There Is No Dungeon Profile Yet"));
                foreach (DungeonProfile p in All)
                {
                    Object now = get(p);
                    menu.AddItem(new GUIContent(p.name.Replace('/', '-') + (now != null && now != asset ? $"  (instead of {now.name.Replace('/', '-')})" : "")), now == asset,
                        () => SMEditorGUI.Change(p, "Use " + asset.name, () => set(p, now == asset ? null : asset)));
                }
                menu.DropDown(at);
            }
        }
    }
}
#endif
