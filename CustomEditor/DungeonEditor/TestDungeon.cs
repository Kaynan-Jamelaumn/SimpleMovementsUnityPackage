#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>A number that changes when a dungeon profile or something it uses is edited.</summary>
    internal static class DungeonEdits
    {
        /// <param name="with">Whatever else a change of should count (a seed, a size).</param>
        public static long Of(DungeonProfile profile, DungeonTheme theme, long with = 0)
        {
            long s = 17;
            void Add(long x) => s = unchecked(s * 1000003L + x);
            void Asset(Object o)
            {
                Add(o != null ? o.GetHashCode() : 0);
                Add(o != null ? EditorUtility.GetDirtyCount(o) : 0);
            }
            void Plans(IEnumerable<RoomTemplate> plans)
            {
                if (plans != null)
                    foreach (RoomTemplate t in plans)
                        Asset(t);
            }

            Add(with);
            Asset(theme);
            Asset(profile);
            if (profile != null)
            {
                Asset(profile.population?.props);
                Asset(profile.population?.loot);
                Asset(profile.population?.encounters);
                Asset(profile.books?.collection);
                if (profile.roles != null)
                    foreach (RoleRule r in profile.roles)
                        Plans(r?.templates);
                Plans(profile.maze?.templates);
                if (profile.customStages != null)
                    foreach (DungeonStageAsset stage in profile.customStages)
                        Asset(stage);
            }
            return s == 0 ? 1 : s;
        }
    }

    /// <summary>
    /// One dungeon made from a profile, and made again whenever something it is made from was edited: on another thread, once
    /// nothing has changed for a moment. The old one stays until the new one is there. Belongs to a window or an inspector, which
    /// disposes of it.
    /// </summary>
    internal sealed class TestDungeon : IDisposable
    {
        private const double Pause = 0.35;

        private readonly Action repaint;
        private DungeonProfile profile;
        private Task<DungeonLayout> work;
        private WorkToken token;
        private CompiledProfile making;
        private Stopwatch watch;
        private long madeFor;
        private double due;
        private bool waiting;

        public TestDungeon(Action repaint) => this.repaint = repaint;

        /// <summary>Its seed, its size... To be changed at any time.</summary>
        public DungeonRequest Request = new DungeonRequest { seed = 1, size = SizeClass.Medium };

        /// <summary>The dungeon (null = there is none yet).</summary>
        public DungeonLayout Layout { get; private set; }
        /// <summary>The profile it was made from, as it was then.</summary>
        public CompiledProfile Compiled { get; private set; }
        /// <summary>Why the settings of now make no dungeon (null = they do).</summary>
        public string Problem { get; private set; }
        /// <summary>How long it took to make (milliseconds).</summary>
        public double Took { get; private set; }
        /// <summary>One more with every dungeon that was made.</summary>
        public int Version { get; private set; }
        /// <summary>What is shown is about to be replaced.</summary>
        public bool Busy => waiting;

        /// <summary>To be called whenever it is shown: sees whether it is still true to its settings.</summary>
        public void Keep(DungeonProfile of)
        {
            if (Event.current != null && Event.current.type != EventType.Repaint)
                return;
            if (of != profile)
            {
                profile = of;
                Layout = null;
                Compiled = null;
                Problem = null;
            }
            DungeonRequest r = Request;
            long now = DungeonEdits.Of(of, of != null ? of.theme : null, unchecked((((r.seed * 31L + (int)r.size) * 31L + r.floorCount) * 31L + Mathf.RoundToInt(r.difficulty * 100f)) * 31L + (r.overrideStyle ? 1 + (int)r.style : 0)));
            if (now == madeFor)
                return;
            due = EditorApplication.timeSinceStartup + (Layout == null && Problem == null ? 0.0 : Pause);
            madeFor = now;
            token?.Cancel();
            work = null;
            Wait(true);
        }

        /// <summary>Another one, at once.</summary>
        public void Another()
        {
            Request.seed = unchecked(Request.seed * 16807 % 2147483647);
            if (Request.seed <= 0)
                Request.seed = 1;
            repaint();
        }

        private void Wait(bool on)
        {
            if (waiting == on)
                return;
            waiting = on;
            if (on)
                EditorApplication.update += Step;
            else
                EditorApplication.update -= Step;
        }

        private void Step()
        {
            try
            {
                if (work == null)
                {
                    if (EditorApplication.timeSinceStartup < due)
                        return;
                    making = CompiledProfile.Compile(profile);
                    DungeonPipeline pipeline = DungeonPipeline.CreateDefault(making.CustomStages);
                    CompiledProfile c = making;
                    DungeonRequest request = Request.Clone();
                    var t = token = new WorkToken();
                    watch = Stopwatch.StartNew();
                    work = Task.Run(() => pipeline.Generate(request, c, t));
                    return;
                }
                if (!work.IsCompleted)
                    return;
                Layout = work.Result;   // (throws what went wrong)
                Compiled = making;
                Took = watch.Elapsed.TotalMilliseconds;
                Problem = null;
                Version++;
            }
            catch (Exception e)
            {
                Exception why = e is AggregateException all ? all.GetBaseException() : e;
                Problem = why.Message;
                if (!(why is DungeonGenerationException))
                    Debug.LogException(why);
            }
            work = null;
            Wait(false);
            repaint();
        }

        public void Dispose()
        {
            token?.Cancel();
            Wait(false);
        }
    }

    /// <summary>Small maps of single floors, made one after the other in the background.</summary>
    internal sealed class SmallMaps : IDisposable
    {
        /// <summary>One map to make: its key, and the profile and the floor it shows (asked for when its turn comes).</summary>
        public readonly struct Wish
        {
            public readonly int Key;
            public readonly Func<(CompiledProfile of, DungeonRequest request)> Make;

            public Wish(int key, Func<(CompiledProfile, DungeonRequest)> make)
            {
                Key = key;
                Make = make;
            }
        }

        private readonly Action repaint;
        private readonly Dictionary<int, Texture2D> maps = new Dictionary<int, Texture2D>();
        private readonly Queue<Wish> wishes = new Queue<Wish>();
        private Task<DungeonLayout> work;
        private WorkToken token;
        private int making;
        private double due;
        private bool waiting;

        public SmallMaps(Action repaint) => this.repaint = repaint;

        /// <summary>The map with this key (null = not made yet).</summary>
        public Texture Of(int key) => maps.TryGetValue(key, out Texture2D map) ? map : null;

        /// <summary>Makes these maps after a moment, in place of those that were still to be made. Old ones stay until then.</summary>
        public void Make(IEnumerable<Wish> of, double after = 0.0)
        {
            token?.Cancel();
            work = null;
            wishes.Clear();
            foreach (Wish w in of)
                wishes.Enqueue(w);
            due = EditorApplication.timeSinceStartup + after;
            Wait(wishes.Count > 0);
        }

        private void Wait(bool on)
        {
            if (waiting == on)
                return;
            waiting = on;
            if (on)
                EditorApplication.update += Step;
            else
                EditorApplication.update -= Step;
        }

        private void Step()
        {
            if (EditorApplication.timeSinceStartup < due)
                return;
            try
            {
                if (work == null)
                {
                    Wish next = wishes.Dequeue();
                    making = next.Key;
                    (CompiledProfile of, DungeonRequest request) = next.Make();
                    DungeonPipeline pipeline = DungeonPipeline.CreateDefault(of.CustomStages);
                    // (Nothing of the furniture shows on them.)
                    pipeline.Stages.RemoveAll(s => s is PopulationStage);
                    var t = token = new WorkToken();
                    work = Task.Run(() => pipeline.Generate(request, of, t));
                    return;
                }
                if (!work.IsCompleted)
                    return;
                maps.TryGetValue(making, out Texture2D old);
                Texture2D map = DungeonPreviewTexture.Draw(work.Result, 0, PreviewMode.Roles, 2, false, PreviewThings.None, false, old);
                map.filterMode = FilterMode.Bilinear;
                if (old != null && old != map)
                    Object.DestroyImmediate(old);
                maps[making] = map;
                repaint();
            }
            catch (Exception e)
            {
                // (A floor that can't be made has no map.)
                Exception why = e is AggregateException all ? all.GetBaseException() : e;
                if (!(why is DungeonGenerationException) && !(why is OperationCanceledException))
                    Debug.LogException(why);
            }
            work = null;
            if (wishes.Count == 0)
                Wait(false);
        }

        public void Dispose()
        {
            token?.Cancel();
            Wait(false);
            foreach (Texture2D t in maps.Values)
                if (t != null)
                    Object.DestroyImmediate(t);
            maps.Clear();
        }
    }
}
#endif
