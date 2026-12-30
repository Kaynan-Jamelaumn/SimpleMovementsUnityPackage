#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Inspector for the world <see cref="Portal"/>: which dungeons it leads to, as pictures, how large and how hard they are, who goes
    /// in together, which other portals lead to the same one and when it closes - with what is missing and buttons that put it right.
    /// </summary>
    [CustomEditor(typeof(Portal))]
    public class PortalEditor : Editor
    {
        private const string Keys = "Portal.";

        private Action later;
        private DungeonsBehind behind;
        private List<string> problems = new List<string>();
        private List<Portal> others = new List<Portal>();
        private EndlessTerrain terrain;
        private bool hasTrigger, inTerrain;
        private int worldSeed;
        private double lookAgain;

        private void OnEnable()
        {
            behind = new DungeonsBehind(serializedObject, "dungeonProfile", "randomProfiles", null, () => lookAgain = 0.0);
            PropPictures.Made += Repaint;
        }

        private void OnDisable() => PropPictures.Made -= Repaint;

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        private SerializedProperty P(string path) => serializedObject.FindProperty(path);

        public override void OnInspectorGUI()
        {
            var portal = (Portal)target;
            bool prefab = EditorUtility.IsPersistent(portal) || EditorSceneManager.IsPreviewSceneObject(portal);
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                serializedObject.Update();
                Look(portal, prefab);
                if (Application.isPlaying && !prefab)
                    DrawNow(portal);
                bool dungeon = P("shouldInstantiateDungeon").boolValue;
                int to = GUI.Toolbar(EditorGUILayout.GetControlRect(false, 22f), dungeon ? 0 : 1, leads);
                if (to != (dungeon ? 0 : 1))
                    P("shouldInstantiateDungeon").boolValue = to == 0;
                DrawChecks(portal, dungeon);
                if (dungeon)
                {
                    DrawDungeons(portal, prefab);
                    DrawWhich(portal, prefab);
                    DrawWho();
                    DrawLinks(portal, prefab);
                }
                else
                    DrawScene();
                DrawClosing(dungeon);
                if (prefab && EditorUtility.IsPersistent(portal))
                    DrawTerrain(portal);
                if (SMEditorGUI.Section(Keys + "Everything", "Everything", null, false, "Every setting under its own name."))
                    DrawPropertiesExcluding(serializedObject, "m_Script");
                serializedObject.ApplyModifiedProperties();
                Action now = later;
                later = null;
                now?.Invoke();
                GUILayout.Space(4f);
                SimpleMovements.Guides.ComponentGuide.DrawCached(portal, () => SimpleMovements.Guides.WorldGuides.Portal(portal));
            }
        }

        private static readonly string[] leads = { "Into A Dungeon", "To Another Scene" };

        /// <summary>Looks around in the scenes twice a second: what is wrong, what other portals there are, is there a terrain.</summary>
        private void Look(Portal portal, bool prefab)
        {
            if (Event.current.type != EventType.Layout)
                return;
            behind.Read();
            if (EditorApplication.timeSinceStartup < lookAgain)
                return;
            lookAgain = EditorApplication.timeSinceStartup + 0.5;
            problems = portal.GetSetupProblems();
            hasTrigger = portal.GetComponentsInChildren<Collider>(true).Any(c => c.isTrigger);
            others = UnityVersionCompat.FindObjectsByType<Portal>(FindObjectsInactive.Include).Where(p => p != portal && p.LeadsToDungeon).OrderBy(p => p.name).ToList();
            terrain = Object.FindAnyObjectByType<EndlessTerrain>();
            inTerrain = prefab && terrain != null && terrain.Portals.prefabs != null && terrain.Portals.prefabs.Exists(t => t != null && t.prefab == portal.gameObject);
            var generator = Object.FindAnyObjectByType<TerrainGenerator>();
            worldSeed = generator != null ? generator.VoronoiSeed : 0;
        }

        // ------------------------------------------------------------------ what is wrong

        private void DrawChecks(Portal portal, bool dungeon)
        {
            if (!hasTrigger && SMEditorGUI.Note("Nothing notices who walks in: it has no collider that is a trigger. (At runtime it gets one of a size that is only guessed.)", MessageType.Warning, "Add One", "A box as large as the portal's models."))
                later += () => AddTrigger(portal);
            if (dungeon)
            {
                if (behind.Count == 0 && Own(portal) == null)
                    SMEditorGUI.Note("It leads nowhere yet: add a dungeon below, or give it a manager that has one.", MessageType.Warning);
                if (P("dungeonOrigin").vector3Value.y > -1000f && SMEditorGUI.Note("Its dungeon would be built close to the world, and stick out of the ground. (Without meaning where every dungeon gets a scene of its own, as in the Hub World.)", MessageType.Warning, "Move It Down", "Ten kilometres below the world."))
                    P("dungeonOrigin").vector3Value = new Vector3(0f, -10000f, 0f);
            }
            if (Application.isPlaying)
                return;
            // Whatever else the portal itself finds.
            foreach (string p in problems)
                if (!p.StartsWith("No trigger") && !p.StartsWith("No dungeon") && !p.StartsWith("Dungeon Origin") && !p.StartsWith("Scene mode"))
                    SMEditorGUI.Note(p, MessageType.Warning);
        }

        private static void AddTrigger(Portal portal)
        {
            var box = Undo.AddComponent<BoxCollider>(portal.gameObject);
            box.isTrigger = true;
            Renderer[] renderers = portal.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                Bounds b = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    b.Encapsulate(renderers[i].bounds);
                Transform t = portal.transform;
                Vector3 s = t.lossyScale;
                box.center = t.InverseTransformPoint(b.center);
                box.size = new Vector3(b.size.x / Mathf.Max(0.001f, Mathf.Abs(s.x)), b.size.y / Mathf.Max(0.001f, Mathf.Abs(s.y)), b.size.z / Mathf.Max(0.001f, Mathf.Abs(s.z)));
            }
            else
            {
                box.center = new Vector3(0f, 1.5f, 0f);
                box.size = new Vector3(2f, 3f, 1.5f);
            }
            EditorUtility.SetDirty(portal.gameObject);
        }

        // ------------------------------------------------------------------ the dungeons behind it

        /// <summary>The dungeon of its manager: what is behind it when it names none itself.</summary>
        private static DungeonProfile Own(Portal portal) => portal.Manager != null ? portal.Manager.profile : null;

        private void DrawDungeons(Portal portal, bool prefab)
        {
            string note = behind.Count > 1 ? $"one of {behind.Count}" : null;
            if (!SMEditorGUI.Section(Keys + "Dungeons", "What Is Behind It", note, true, "The dungeon it leads to. With several, each portal leads to one of them, always the same."))
                return;
            behind.DrawCards(ref later);
            if (behind.Count == 0 && Own(portal) != null)
            {
                DungeonCard.Draw(Own(portal));
                SMEditorGUI.Explain($"The dungeon of its manager '{portal.Manager.name}'. Add another one here to lead somewhere else with the same manager.");
            }
            behind.DrawAdd(ref later, "Or drop dungeon profiles here", NewOnes);
            if (behind.Count > 1)
                SMEditorGUI.Explain(prefab
                    ? "Every portal of this kind leads to one of them, by the place where it stands: always the same one."
                    : $"This one leads to '{portal.PickProfile(SeedHere(portal)).name}', because of the place where it stands. Elsewhere it may be another one.");
            SMEditorGUI.AssetField(P("dungeonManager"), new GUIContent("Manager", "How the dungeon is built, and what its exit does: a prefab with a Dungeon Manager (each visit gets a copy), or one in the scene. Empty = a plain one is made for each visit."), null);
            if (P("dungeonObject").objectReferenceValue != null)
                SMEditorGUI.AssetField(P("dungeonObject"), new GUIContent("Manager (Old)", "From older versions: a prefab holding a Dungeon Manager. Put the prefab into Manager and empty this."), null);
        }

        private void NewOnes(GenericMenu menu)
        {
            foreach (DungeonType t in DungeonWords.Types)
            {
                DungeonType kind = t;
                menu.AddItem(new GUIContent("New/" + DungeonWords.Of(kind)), false, () => behind.Add(DungeonSetupMenu.CreateProfile(kind)));
            }
        }

        // ------------------------------------------------------------------ which one of them

        private int SeedHere(Portal portal)
        {
            int own = P("dungeonSeed").intValue;
            return own != 0 ? own : DungeonRequest.FromWorldPosition(worldSeed, portal.transform.position).seed;
        }

        private void DrawWhich(Portal portal, bool prefab)
        {
            if (!SMEditorGUI.Section(Keys + "Which", "How Large, How Hard", null, true, "What the dungeon behind this portal is like."))
                return;
            RequestFields.Size(P("dungeonSize"), behind.First != null ? behind.First : Own(portal));
            RequestFields.Difficulty(P("dungeonDifficulty"));
            DungeonFields.Toggle(P("useSpawnerDifficulty"), "Harder Far Out", "The farther from the middle of the world, the harder - by the rule of the terrain's Portal Settings, or of the Hub World's zones. Then the difficulty above counts only where there is no such rule.");
            RequestFields.Seed(P("dungeonSeed"), "by its place");
            if (P("dungeonSeed").intValue == 0)
                SMEditorGUI.Explain(prefab ? "Each portal leads to a dungeon of its own, and always to the same one." : $"Here that is seed {SeedHere(portal)}. Moved elsewhere it leads to another one.");
        }

        // ------------------------------------------------------------------ who goes in

        // (In the order of PortalSharing.)
        private static readonly string[] sharings = { "Every Group Gets Its Own", "Everybody Shares One" };
        private static readonly string[] sharingMeans =
        {
            "Who goes in together is among themselves: the next group gets a dungeon of its own.",
            "Whoever goes in while the dungeon is going joins those who are inside, to help or to fight them. When the last one has left, the next gets a new one.",
        };

        private void DrawWho()
        {
            int most = P("maxPlayers").intValue;
            bool linked = !string.IsNullOrWhiteSpace(P("linkId").stringValue);
            if (!SMEditorGUI.Section(Keys + "Who", "Who Goes In", most == 0 ? "anybody" : most == 1 ? "one alone" : $"up to {most}", false, "How many players may be inside, and with whom."))
                return;
            DungeonFields.Number(P("maxPlayers"), "At Most", most == 0 ? "players (0 = any number)" : most == 1 ? "player: alone" : "players at once");
            if (linked)
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUI.Popup(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Together", SMEditorGUI.TooltipOf(P("sharing")))), 1, sharings);
                SMEditorGUI.Explain("Linked portals always share one dungeon.");
            }
            else
                DungeonFields.Choice(P("sharing"), "Together", sharings, sharingMeans);
            float party = P("bringPartyWithin").floatValue;
            DungeonFields.Number(P("bringPartyWithin"), "Takes Along", party <= 0f ? "m (0 = nobody else)" : "m: party members this near");
            DungeonFields.Number(P("returnDistance"), "Come Back", "m in front of it");
            DungeonFields.Words(P("playerTag"), "Tag");
        }

        // ------------------------------------------------------------------ portals to the same dungeon

        private void DrawLinks(Portal portal, bool prefab)
        {
            SerializedProperty link = P("linkId"), arrival = P("arrivalPoint");
            string id = link.stringValue.Trim();
            List<Portal> same = id.Length == 0 ? new List<Portal>() : others.Where(o => LinkOf(o) == id).ToList();
            if (!SMEditorGUI.Section(Keys + "Links", "Linked With", id.Length == 0 ? "none" : prefab ? $"'{id}'" : $"{same.Count} other{(same.Count == 1 ? "" : "s")}", false, "Other portals that lead into the same dungeon: whoever enters any of them meets the others inside."))
                return;
            if (prefab)
            {
                DungeonFields.Words(link, "Link");
                SMEditorGUI.Explain(id.Length == 0
                    ? "Portals with the same word here lead into one dungeon. It is usually set on portals that stand in a scene; the terrain links the ones it spawns by itself (Portal Settings, Linked Portals)."
                    : "Every portal of this prefab leads into the same dungeon, wherever it stands.");
            }
            else
            {
                int hit = SMEditorGUI.Chosen(same.ConvertAll(o => o.name), "+ Portal", out Rect at, id.Length == 0 ? "It has a dungeon of its own." : $"No other portal is linked by '{id}' in the open scenes.", "Another portal of the open scenes that should lead into the same dungeon.");
                if (hit >= 0)
                    later += () => Link(same[hit], "");
                else if (hit == -2)
                    LinkMenu(at, id);
                if (id.Length > 0)
                {
                    var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                    if (GUI.Button(row.Right(58f), SMEditorGUI.Text("Unlink", "It gets a dungeon of its own again."), EditorStyles.miniButton))
                        later += () => Link(portal, "");
                    EditorGUI.BeginChangeCheck();
                    string word = EditorGUI.TextField(row.rest, SMEditorGUI.Text("Link", SMEditorGUI.TooltipOf(link)), link.stringValue);
                    if (EditorGUI.EndChangeCheck())
                        link.stringValue = word;
                }
            }
            if (id.Length == 0 && arrival.intValue == 0)
                return;
            int to = Mathf.Clamp(arrival.intValue, 0, arrivals.Length - 1);
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Leads To", SMEditorGUI.TooltipOf(arrival)));
            int now = EditorGUI.Popup(r, to, arrivals);
            if (now != to)
                arrival.intValue = now;
            if (same.Count > 0)
                SMEditorGUI.Explain(same.Exists(o => o.ArrivalPoint != arrival.intValue) ? "The players of the linked portals start in different places of the dungeon's first floor." : "The players of all linked portals start in the same place.");
        }

        private static readonly string[] arrivals = { "The Entrance", "A Second Place", "A Third Place", "A Fourth Place" };

        private static string LinkOf(Portal p) => new SerializedObject(p).FindProperty("linkId").stringValue.Trim();

        private static void Link(Portal p, string id)
        {
            var so = new SerializedObject(p);
            so.FindProperty("linkId").stringValue = id;
            if (id.Length == 0)
                so.FindProperty("arrivalPoint").intValue = 0;
            so.ApplyModifiedProperties();
        }

        private void LinkMenu(Rect under, string id)
        {
            var menu = new GenericMenu();
            foreach (Portal o in others.Where(o => id.Length == 0 || LinkOf(o) != id))
            {
                Portal it = o;
                string its = LinkOf(it);
                menu.AddItem(new GUIContent(it.name.Replace('/', '-') + (its.Length > 0 ? $"  ('{its.Replace('/', '-')}')" : "")), false, () =>
                {
                    // The word of the one that has one already, so that nothing falls out of its group; else a new word.
                    string word = id.Length > 0 ? id : its.Length > 0 ? its : NewLink();
                    Link(it, word);
                    Link((Portal)target, word);
                    var so = new SerializedObject((Portal)target);
                    if (id.Length == 0 && so.FindProperty("arrivalPoint").intValue == it.ArrivalPoint && EditorUtility.DisplayDialog("Linked portals", $"Should the players of '{target.name}' start in another place of the dungeon than those of '{it.name}'?", "In Another Place", "In The Same Place"))
                    {
                        so.FindProperty("arrivalPoint").intValue = it.ArrivalPoint == 0 ? 1 : 0;
                        so.ApplyModifiedProperties();
                    }
                });
            }
            if (menu.GetItemCount() == 0)
                menu.AddDisabledItem(new GUIContent("There Is No Other Portal In The Open Scenes"));
            menu.DropDown(under);
        }

        private string NewLink()
        {
            for (int n = 1;; n++)
                if (!others.Exists(o => LinkOf(o) == "Link " + n))
                    return "Link " + n;
        }

        // ------------------------------------------------------------------ another scene

        private void DrawScene()
        {
            if (!SMEditorGUI.Section(Keys + "Scene", "The Scene", null, true, "The scene it loads."))
                return;
            SerializedProperty scene = P("sceneToLoad");
            string[] names = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => System.IO.Path.GetFileNameWithoutExtension(s.path)).Distinct().ToArray();
            int at = Array.IndexOf(names, scene.stringValue);
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Scene", SMEditorGUI.TooltipOf(scene)));
            if (names.Length > 0)
            {
                int now = EditorGUI.Popup(r, at, names);
                if (now != at)
                    scene.stringValue = names[now];
            }
            else
                scene.stringValue = EditorGUI.TextField(r, scene.stringValue);
            var asset = (SceneAsset)EditorGUILayout.ObjectField(SMEditorGUI.Text("Or This One", "Drop a scene here: it is chosen, and added to the scenes of the build when it is not among them yet."), null, typeof(SceneAsset), false);
            if (asset != null)
            {
                string path = AssetDatabase.GetAssetPath(asset);
                if (!EditorBuildSettings.scenes.Any(s => s.path == path && s.enabled))
                    EditorBuildSettings.scenes = EditorBuildSettings.scenes.Where(s => s.path != path).Append(new EditorBuildSettingsScene(path, true)).ToArray();
                scene.stringValue = asset.name;
            }
            if (string.IsNullOrEmpty(scene.stringValue))
                SMEditorGUI.Note("Choose a scene.", MessageType.Warning);
            else if (at < 0 && asset == null)
                SMEditorGUI.Note($"'{scene.stringValue}' is not among the scenes of the build (File, Build Settings): it cannot be loaded. Drop the scene on the field above to add it.", MessageType.Warning);
            SMEditorGUI.Explain("When that scene has a Dungeon Manager that builds at the start, the player arrives at its dungeon's entrance.");
            EditorGUILayout.PropertyField(P("position"), SMEditorGUI.Text("Else Back To", SMEditorGUI.TooltipOf(P("position"))));
            DungeonFields.Words(P("playerTag"), "Tag");
        }

        // ------------------------------------------------------------------ when it closes

        // (In the order of PortalAfterUse.)
        private static readonly string[] uses = { "As The Terrain Says", "It Stays", "It Closes Behind Them", "It Closes When It Is Done" };
        private static readonly string[] useMeans =
        {
            "One that the terrain spawns follows the terrain's Portal Settings; one placed by hand stays.",
            "It can be used again and again.",
            "It closes as soon as its dungeon can take nobody else: right behind a group that has it for itself, or when a shared one is full or over.",
            "It closes when somebody has reached the end of its dungeon. Whoever only leaves can go in again.",
        };

        private void DrawClosing(bool dungeon)
        {
            SerializedProperty use = P("afterUse"), random = P("shouldHaveRandomDespawnTime"), after = P("despawnTime"), least = P("minDespawnTime"), most = P("maxDespawnTime");
            bool goes = random.boolValue || after.floatValue > 0f, closes = use.enumValueIndex >= (int)PortalAfterUse.CloseAfterEntering;
            if (!SMEditorGUI.Section(Keys + "Closing", "When It Closes", closes ? "after use" : goes ? "by itself" : "never", false, "What becomes of it after it was used, and whether it goes away by itself."))
                return;
            if (dungeon)
            {
                DungeonFields.Choice(use, "After Use", uses, useMeans);
                if (closes)
                    DungeonFields.Number(P("reopenAfter"), "Opens Again", P("reopenAfter").floatValue <= 0f ? "seconds (0 = never)" : "seconds later");
            }
            bool wants = EditorGUI.Toggle(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Goes By Itself", "It vanishes some time after it appeared, used or not."), goes);
            if (wants != goes)
            {
                random.boolValue = false;
                after.floatValue = wants ? 300f : 0f;
            }
            if (!goes || !wants)
                return;
            var v = random.boolValue ? new Vector2(least.floatValue, most.floatValue) : new Vector2(after.floatValue, after.floatValue);
            EditorGUI.BeginChangeCheck();
            v = DungeonFields.FromTo("After", v, "seconds", "How long it stands: any time between the two.");
            if (EditorGUI.EndChangeCheck())
            {
                random.boolValue = v.x != v.y;
                after.floatValue = v.x;
                least.floatValue = v.x;
                most.floatValue = v.y;
            }
        }

        // ------------------------------------------------------------------ on the terrain

        private void DrawTerrain(Portal portal)
        {
            if (terrain == null)
                return;
            if (!SMEditorGUI.Section(Keys + "Terrain", "In The World", inTerrain ? "spawned" : null, true, "Whether the terrain of the open scene spawns it."))
                return;
            if (inTerrain)
            {
                if (SMEditorGUI.Note($"'{terrain.name}' spawns it. How many there are and where: in its Portal Settings.", MessageType.Info, "Show", "Selects the terrain."))
                    SMEditorGUI.Show(terrain.gameObject);
            }
            else if (GUI.Button(EditorGUILayout.GetControlRect(false, 22f), SMEditorGUI.Text("Let The Terrain Spawn It", $"Adds it to the Portal Settings of '{terrain.name}'.")))
                later += () =>
                {
                    EndlessTerrainEditor.AddPortalPrefab(terrain, portal.gameObject);
                    EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                    lookAgain = 0.0;
                };
        }

        // ------------------------------------------------------------------ while playing

        private void DrawNow(Portal portal)
        {
            PortalSlots s = portal.Slots;
            if (!SMEditorGUI.Section(Keys + "Now", "Now", !portal.IsOpen ? "closed" : s.running ? "somebody is inside" : "open"))
                return;
            if (portal.HasSite)
                SMEditorGUI.Caption($"Spawned by the terrain ({portal.Site}), difficulty {portal.Difficulty:0.00}");
            if (portal.LeadsToDungeon)
                SMEditorGUI.Caption(s.running ? $"{s.inside} inside{(s.maxPlayers > 0 ? $" of {s.maxPlayers}" : "")}" : "Nobody is inside.");
            CombatEntity local = PlayerLocator.Local;
            using (new EditorGUI.DisabledScope(local == null || !portal.IsOpen || !GameNet.NetAuthority.IsServer || (local != null && DungeonSession.RunOf(PlayerLocator.MovableRoot(local)) != null)))
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 22f), SMEditorGUI.Text("Send Me In", "As if the player of this machine walked into it.")))
                    later += () => portal.TryEnter(PlayerLocator.MovableRoot(local));
        }
    }
}
#endif
