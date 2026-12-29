#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    // What happens in the dungeon, what befalls whole floors, and how it is built.
    internal sealed partial class DungeonPages
    {
        // ------------------------------------------------------------------ rules

        private static readonly (ChasmFall rule, string name, string means)[] falls =
        {
            (ChasmFall.FloorBelowElseDeath, "Lands Below, Kills At Last", "One lands on the floor below; on the last floor one dies."),
            (ChasmFall.FloorBelow, "Lands Below", "One lands on the floor below; on the last floor one is back where one came in."),
            (ChasmFall.Death, "Kills", "One dies in the fog that fills the chasm."),
        };

        private static readonly string[] fallNames = falls.Select(f => f.name).ToArray();

        /// <summary>What happens in special rooms and on the way: doors that lock, waves, traps, what roams, what a fall does.</summary>
        public void DrawRules()
        {
            if (!Section("Rules", "What Happens", null, "Doors that lock, waves of mobs, traps, elites that roam, falls into chasms."))
                return;
            Heading("Gates That Shut Until All Have Fallen");
            Toggle("lockBossRoom", "At The Boss");
            Toggle("lockArenas", "In Arenas");
            Toggle("lockGuardianRooms", "At Guardians");
            Heading("Doors");
            Toggle("vaultKeys", "Vaults Need A Key");
            Chance("shortcutChance", "Shortcuts Back");

            Heading("Fights");
            Range("ambushWaves", "Ambush: Waves");
            Chance("cryptAmbushChance", "The Dead Rise");
            Range("pitFightWaves", "Pit Fight: Waves");
            Chance("sleeperShare", "Asleep In Barracks");
            Range("nestsPerRoom", "Nests In A Room");
            Slider("eliteScale", "Guardians Are", 1f, 3f, "× as large");
            Slider("eliteTierBonus", "Their Tier Is", 0f, 5f, "higher");
            Slider("championScale", "Champions Are", 1f, 3f, "× as large");
            Chance("roamerChance", "An Elite Roams");
            if (profile.mechanics.roamerChance > 0f)
                Slider("roamerScale", "It Is", 1f, 3f, "× as large");

            Heading("Traps And Riddles");
            Chance("tripwireChance", "Tripwires");
            Range("puzzlePlates", "Plates Of A Puzzle");
            Toggle("timeUnavoidableTraps", "Always A Way Past");
            Chance("shiftingChance", "Walls That Shift");
            if (profile.mechanics.shiftingChance > 0f)
            {
                Chance("shiftingShare", "... Of Those There");
                DungeonFields.Range(M("shiftInterval"), "... Every", SMEditorGUI.TooltipOf(M("shiftInterval")), "seconds");
            }

            Heading("Chasms");
            SerializedProperty rule = M("chasmFallRule");
            int now = Mathf.Max(0, Array.FindIndex(falls, f => (int)f.rule == rule.intValue));
            int next = EditorGUI.Popup(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("A Fall", SMEditorGUI.TooltipOf(rule))), now, fallNames);
            if (next != now)
                rule.intValue = (int)falls[next].rule;
            SMEditorGUI.Explain(falls[next].means);
            if (falls[next].rule != ChasmFall.Death)
                Chance("fallDamage", "It Costs Health");
            Slider("voidFogDepth", "Fog Lies Below", 0.5f, 8f, "m");
            if (Finer("Rules.More"))
                using (new EditorGUI.IndentLevelScope())
                    Slider("maxGatesPerRoom", "Gates Of A Room", 1f, 16f, "at most");
        }

        private SerializedProperty M(string field) => P("mechanics." + field);
        private void Toggle(string field, string label) => DungeonFields.Toggle(M(field), label);
        private void Chance(string field, string label) => DungeonFields.Chance(M(field), label);
        private void Slider(string field, string label, float from, float to, string unit) => DungeonFields.Slider(M(field), label, from, to, unit);
        private void Range(string field, string label) => DungeonFields.Range(M(field), label, SMEditorGUI.TooltipOf(M(field)), null, 1);

        // ------------------------------------------------------------------ twists

        private static readonly (FloorModifier twist, string field, Color color)[] twists =
        {
            (FloorModifier.Flooded, "flooded", new Color(0.24f, 0.52f, 0.62f)), (FloorModifier.Molten, "molten", new Color(0.85f, 0.38f, 0.14f)), (FloorModifier.Overgrown, "overgrown", new Color(0.36f, 0.58f, 0.27f)),
            (FloorModifier.Darkness, "darkness", new Color(0.3f, 0.27f, 0.4f)), (FloorModifier.Frozen, "frozen", new Color(0.6f, 0.78f, 0.88f)),
        };

        /// <summary>What may have befallen a whole floor: water, lava, plants, darkness, ice.</summary>
        public void DrawTwists()
        {
            SerializedProperty chance = P("floorModifiers.chance"), first = P("floorModifiers.firstFloor");
            if (!Section("Twists", "Floors With A Twist", chance.floatValue <= 0f ? "none" : $"{chance.floatValue * 100f:0} % of them", "Some floors are flooded, molten, overgrown, dark or frozen."))
                return;
            DungeonFields.Chance(chance, "Floors With One");
            if (chance.floatValue <= 0f)
                return;
            DungeonFields.Number(first, "From Floor", first.intValue == 0 ? "(0 = the top floor)" : "on (0 = the top floor)");
            float sum = twists.Sum(t => Mathf.Max(0f, P("floorModifiers." + t.field).floatValue));
            for (int i = 0; i < twists.Length; i++)
                DungeonFields.Weight(P("floorModifiers." + twists[i].field), sum, DungeonWords.Of(twists[i].twist), DungeonWords.MeaningOf(twists[i].twist), null, i, color: twists[i].color);
            if (profile.floorModifiers.flooded > 0f)
                DungeonFields.Slider(P("floorModifiers.waterLevel"), "Water Stands", 0.05f, 1.2f, "m");
            if (profile.floorModifiers.darkness > 0f)
            {
                DungeonFields.Chance(P("floorModifiers.darkLightShare"), "Lamps In The Dark");
                SerializedProperty more = P("floorModifiers.darkEncounterBonus");
                var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Mobs In The Dark", SMEditorGUI.TooltipOf(more))));
                SMEditorGUI.Part(row.Left(46f, 8f), more, SMEditorGUI.TooltipOf(more));
                GUI.Label(row.rest, "more than elsewhere", SMEditorGUI.MutedLine);
            }
            DungeonFields.Toggle(P("floorModifiers.atmosphere"), "Changes The Light");
        }

        // ------------------------------------------------------------------ furniture

        /// <summary>How the props are put into the rooms.</summary>
        public void DrawFurnishing()
        {
            if (!Section("Furnishing", "How Rooms Are Furnished", null, "Whether furniture stands in patterns, how much of it there may be, how much way is kept free."))
                return;
            DungeonFields.Toggle(P("population.arrangeFurniture"), "In Good Order");
            DungeonFields.Toggle(P("population.themeProps"), "Props Of Its Kind");
            DungeonFields.Toggle(P("population.fillMissingRoleProps"), "Fill What Is Missing");
            DungeonFields.Toggle(P("population.defaultProps"), "Built-In Props");
            DungeonFields.Number(P("population.clearWay"), "Free Way In Rooms", "m between the furniture");
            DungeonFields.Number(P("population.mobFurnitureClearance"), "Mobs Keep Away", "cells from furniture");
            DungeonFields.Number(P("population.maxPlacementsPerFloor"), "At Most", "things on a floor", least: 10f);
            DungeonFields.Number(P("population.moreForThemeProps"), "And Up To", "props of its kind on top");
        }

        // ------------------------------------------------------------------ building

        /// <summary>How it is built and kept: what costs time, what is drawn, what mobs walk on.</summary>
        public void DrawBuilding()
        {
            if (!Section("Building", "Building And Speed", null, "How it is built, what is drawn at a time, how often it is tried anew. Nothing of this changes what a dungeon looks like from its seed.", false))
                return;
            Heading("Speed");
            DungeonFields.Slider(P("build.maxLampsLit"), "Lamps Lit At Once", 0f, 128f, P("build.maxLampsLit").intValue == 0 ? "all" : "");
            DungeonFields.Toggle(P("build.streamFloors"), "Only Floors Nearby");
            if (P("build.streamFloors").boolValue)
                DungeonFields.Slider(P("build.floorsAround"), "... Up And Down", 0f, 4f, "floors");
            DungeonFields.Toggle(P("build.castShadows"), "Walls Cast Shadows");
            DungeonFields.Number(P("build.frameBudgetMs"), "While Building", "ms of each frame", least: 0.5f);
            DungeonFields.Slider(P("build.keepGenerated"), "Keep In Memory", 0f, 16f, "dungeons");
            Heading("What Is Built");
            DungeonFields.Toggle(P("build.buildCeilings"), "Ceilings");
            DungeonFields.Toggle(P("build.doorFrames"), "Door Frames");
            DungeonFields.Toggle(P("build.architecture"), "Dress The Walls");
            if (P("build.architecture").boolValue)
                DungeonFields.Choice(P("build.builtInWalls"), "... With Built-In", DungeonThemeView.BuiltInModes);
            DungeonFields.Toggle(P("build.useTileKit"), "Tiles Of The Look");
            Heading("Mobs Walk On");
            DungeonFields.Toggle(P("build.bakeNavMesh"), "A Nav Mesh");
            SerializedProperty agent = P("build.navMeshAgentTypeId"), layer = P("build.geometryLayer");
            if (P("build.bakeNavMesh").boolValue)
                AgentType(agent);
            EditorGUI.BeginChangeCheck();
            int on = EditorGUI.LayerField(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Layer", SMEditorGUI.TooltipOf(layer)), layer.intValue);
            if (EditorGUI.EndChangeCheck())
                layer.intValue = on;
            if (Finer("Building.More"))
                using (new EditorGUI.IndentLevelScope())
                {
                    DungeonFields.Slider(P("build.meshChunkCells"), "Pieces Of", 8f, 64f, "cells");
                    DungeonFields.Toggle(P("build.markStatic"), "Static");
                    DungeonFields.Slider(P("validation.maxAttempts"), "Tries", 1f, 20f, "to make one");
                    DungeonFields.Toggle(P("validation.repairUnreachable"), "Mend Ways");
                    if (P("validation.repairUnreachable").boolValue)
                        DungeonFields.Slider(P("validation.maxRepairsPerFloor"), "... At Most", 0f, 64f, "on a floor");
                    DungeonFields.Toggle(P("validation.logReport"), "Log A Report");
                    EditorGUILayout.PropertyField(P("customStages"), new GUIContent("Steps Of Your Own", SMEditorGUI.TooltipOf(P("customStages"))), true);
                }
        }

        /// <summary>A menu of the project's kinds of Nav Mesh Agents.</summary>
        private void AgentType(SerializedProperty agent)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Made For", SMEditorGUI.TooltipOf(agent)));
            string now = UnityEngine.AI.NavMesh.GetSettingsNameFromID(agent.intValue);
            if (!EditorGUI.DropdownButton(r, SMEditorGUI.Text(string.IsNullOrEmpty(now) ? "(gone)" : now), FocusType.Passive))
                return;
            var menu = new GenericMenu();
            for (int i = 0; i < UnityEngine.AI.NavMesh.GetSettingsCount(); i++)
            {
                int id = UnityEngine.AI.NavMesh.GetSettingsByIndex(i).agentTypeID;
                menu.AddItem(new GUIContent(UnityEngine.AI.NavMesh.GetSettingsNameFromID(id)), id == agent.intValue, () => SMEditorGUI.Change(profile, "Nav mesh", () => profile.build.navMeshAgentTypeId = id));
            }
            menu.DropDown(r);
        }
    }
}
#endif
