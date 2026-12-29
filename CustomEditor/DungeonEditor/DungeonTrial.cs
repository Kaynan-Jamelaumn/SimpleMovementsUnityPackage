#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Many dungeons made from the same settings: do they always work, and what do they come to?</summary>
    internal sealed class DungeonTrial
    {
        /// <summary>Something that was counted in every dungeon (or on every floor).</summary>
        public sealed class Figure
        {
            public readonly string Name, Unit;
            private readonly List<float> all = new List<float>();

            public Figure(string name, string unit = "")
            {
                Name = name;
                Unit = unit;
            }

            public void Add(float value) => all.Add(value);
            public bool IsEmpty => all.Count == 0;
            public float Average => all.Count > 0 ? all.Average() : 0f;
            public float Least => all.Count > 0 ? all.Min() : 0f;
            public float Most => all.Count > 0 ? all.Max() : 0f;
        }

        public int Count, Made, Retried;
        public readonly List<string> Failures = new List<string>();
        public readonly Figure Time = new Figure("Time to make one", "ms");
        public readonly List<Figure> Figures = new List<Figure>();
        /// <summary>How many of the floors were laid out like this.</summary>
        public readonly Dictionary<FloorStyle, int> Styles = new Dictionary<FloorStyle, int>();
        /// <summary>In how many of the dungeons there was such a room.</summary>
        public readonly Dictionary<string, int> Rooms = new Dictionary<string, int>();
        public int Floors;

        /// <summary>
        /// Makes <paramref name="count"/> dungeons, several at a time, with a progress bar one can stop it with. Main thread only.
        /// </summary>
        public static DungeonTrial Run(DungeonProfile profile, DungeonRequest request, int count)
        {
            CompiledProfile compiled = CompiledProfile.Compile(profile);
            var layouts = new DungeonLayout[count];
            var failures = new string[count];
            var times = new double[count];
            int done = 0;
            bool stopped = false;

            void One(int i)
            {
                DungeonRequest r = request.Clone();
                r.seed = unchecked(request.seed + i * 7919);
                var watch = Stopwatch.StartNew();
                try
                {
                    layouts[i] = DungeonPipeline.CreateDefault(compiled.CustomStages).Generate(r, compiled);
                    times[i] = watch.Elapsed.TotalMilliseconds;
                }
                catch (DungeonGenerationException e)
                {
                    failures[i] = $"Seed {r.seed}: {e.Message.Split('\n')[0]}";
                }
                Interlocked.Increment(ref done);
            }

            try
            {
                // (Stages of one's own may not be made to run twice at the same time.)
                bool alone = compiled.CustomStages.Count > 0;
                var options = new ParallelOptions { MaxDegreeOfParallelism = alone ? 1 : Mathf.Clamp(Environment.ProcessorCount - 1, 1, 8) };
                Task all = Task.Run(() => Parallel.For(0, count, options, (i, state) =>
                {
                    if (Volatile.Read(ref stopped))
                        state.Stop();
                    else
                        One(i);
                }));
                while (!all.Wait(30))
                    if (EditorUtility.DisplayCancelableProgressBar("Trying many dungeons", $"{done} of {count}", done / (float)count))
                        Volatile.Write(ref stopped, true);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            var trial = new DungeonTrial();
            trial.Sum(layouts, failures, times);
            return trial;
        }

        private void Sum(DungeonLayout[] layouts, string[] failures, double[] times)
        {
            Figure floors = new Figure("Floors"), rooms = new Figure("Rooms on a floor"), loops = new Figure("Ways round on a floor"), ends = new Figure("Dead ends on a floor"),
                way = new Figure("From the entrance to the exit", "m"), mobs = new Figure("Mobs"), chests = new Figure("Chests"), props = new Figure("Props");
            Figures.AddRange(new[] { floors, rooms, loops, ends, way, mobs, chests, props });
            for (int i = 0; i < layouts.Length; i++)
            {
                if (failures[i] != null)
                    Failures.Add(failures[i]);
                DungeonLayout l = layouts[i];
                Count += l != null || failures[i] != null ? 1 : 0;
                if (l == null)
                    continue;
                Made++;
                Time.Add((float)times[i]);
                if (l.Report.Attempts > 1)
                    Retried++;
                floors.Add(l.Floors.Count);
                var seen = new HashSet<string>();
                foreach (FloorLayout f in l.Floors)
                {
                    Floors++;
                    rooms.Add(f.Areas.Count);
                    loops.Add(f.Connections.Count(c => c.IsLoop && !c.Failed));
                    ends.Add(f.Areas.Count(a => a.IsLeaf));
                    Styles[f.Spec.Style] = Styles.TryGetValue(f.Spec.Style, out int n) ? n + 1 : 1;
                    foreach (Area a in f.Areas)
                        if (a.Role > AreaRole.DropLanding && seen.Add(DungeonWords.Of(a)))
                            Rooms[DungeonWords.Of(a)] = Rooms.TryGetValue(DungeonWords.Of(a), out int had) ? had + 1 : 1;
                }
                way.Add(DungeonFigures.WayThrough(l));
                mobs.Add(DungeonFigures.Of(l, PreviewThings.Mobs));
                chests.Add(DungeonFigures.Of(l, PreviewThings.Chests));
                props.Add(DungeonFigures.Of(l, PreviewThings.Props));
            }
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>What it came to.</summary>
        public void Draw()
        {
            if (Count == 0)
                return;
            MessageType how = Failures.Count > 0 ? MessageType.Error : MessageType.Info;
            string many = Failures.Count == 0 ? $"All {Count} could be made." : $"{Failures.Count} of {Count} could not be made.";
            if (Retried > 0)
                many += $" {Retried} needed a second try.";
            SMEditorGUI.Note(many, how);
            foreach (string f in Failures.Take(5))
                SMEditorGUI.Explain(f);
            if (Made == 0)
                return;
            int line = 0;
            foreach (Figure f in Figures.Append(Time))
                Line(line++, f.Name, f.Least == f.Most ? $"{f.Average:#,0} {f.Unit}" : $"{f.Average:#,0} {f.Unit}  <color=#888888>({f.Least:#,0}-{f.Most:#,0})</color>");
            if (Rooms.Count > 0)
            {
                GUILayout.Label("In How Many Of Them There Was A", EditorStyles.miniBoldLabel);
                foreach (KeyValuePair<string, int> r in Rooms.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal))
                    Share(r.Key, r.Value / (float)Made);
            }
            if (Styles.Count > 1)
            {
                GUILayout.Label("Floors", EditorStyles.miniBoldLabel);
                foreach (KeyValuePair<FloorStyle, int> s in Styles.OrderByDescending(s => s.Value))
                    Share(DungeonWords.Of(s.Key), s.Value / (float)Mathf.Max(1, Floors));
            }
        }

        /// <summary>A name and what it comes to.</summary>
        public static void Line(int number, string name, string value)
        {
            Rect r = EditorGUILayout.GetControlRect(false, 18f);
            SMEditorGUI.Paint(r, number % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            GUI.Label(new Rect(r.x + 4f, r.y, r.width * 0.52f, r.height), name, SMEditorGUI.MutedLine);
            GUI.Label(new Rect(r.x + r.width * 0.54f, r.y, r.width * 0.46f, r.height), SMEditorGUI.Text(value), SMEditorGUI.RowName);
        }

        private static void Share(string name, float part)
        {
            Rect r = EditorGUILayout.GetControlRect(false, 17f);
            GUI.Label(new Rect(r.x + 4f, r.y, r.width * 0.52f, r.height), name, SMEditorGUI.MutedLine);
            SMEditorGUI.Bar(SMEditorGUI.Middle(new Rect(r.x + r.width * 0.54f, r.y, r.width * 0.46f, r.height), 14f), part, SMEditorGUI.Percent(part));
        }
    }

    /// <summary>What a finished dungeon comes to.</summary>
    internal static class DungeonFigures
    {
        /// <summary>How many things of these there are.</summary>
        public static int Of(DungeonLayout l, PreviewThings what)
        {
            int n = 0;
            foreach (Placement p in l.Placements)
                if ((DungeonPreviewTexture.ThingsOf(p.Kind) & what) != 0)
                    n++;
            return n;
        }

        /// <summary>The way from the entrance to the exit (metres, without the stairs).</summary>
        public static float WayThrough(DungeonLayout l)
        {
            int cells = 0;
            foreach (FloorLayout f in l.Floors)
                cells += f.MainPathCells.Count;
            return cells * l.CellSize;
        }
    }
}
#endif
