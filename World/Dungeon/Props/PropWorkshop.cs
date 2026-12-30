using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>One look of a built-in prop: which prop, which version of it, how large, with which light.</summary>
    public readonly struct PropOrder : IEquatable<PropOrder>
    {
        public readonly DungeonPrimitive Kind;
        public readonly int Version;
        /// <summary>Tenths of a metre: a chandelier's ceiling (0 = the prop has one size).</summary>
        public readonly int Size;
        /// <summary>The light's colour as 0xRRGGBB (-1 = the prop's own).</summary>
        public readonly int Light;

        public PropOrder(PropModels.Model model, int version, float size, Color light)
        {
            Kind = model.Kind;
            Version = ((version % model.Versions) + model.Versions) % model.Versions;
            Size = model.Sized ? Mathf.RoundToInt(Mathf.Max(0f, size) * 10f) : 0;
            // White is what an entry without a light says.
            int c = (Byte(light.r) << 16) | (Byte(light.g) << 8) | Byte(light.b);
            Light = c == 0xFFFFFF || c == 0 ? -1 : c;
        }

        public Color? Color => Light < 0 ? (Color?)null : new Color((Light >> 16 & 255) / 255f, (Light >> 8 & 255) / 255f, (Light & 255) / 255f);

        private static int Byte(float v) => Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
        public bool Equals(PropOrder o) => Kind == o.Kind && Version == o.Version && Size == o.Size && Light == o.Light;
        public override bool Equals(object o) => o is PropOrder other && Equals(other);
        public override int GetHashCode() => unchecked((((int)Kind * 397 ^ Version) * 397 ^ Size) * 397 ^ Light);
    }

    /// <summary>One look of a built-in door: of which kind of dungeon, how wide and high (in centimetres), which version, with one leaf or two.</summary>
    public readonly struct DoorOrder : IEquatable<DoorOrder>
    {
        public readonly DungeonType Type;
        public readonly int Width, Height, Version;
        public readonly bool TwoLeaves;

        public DoorOrder(DungeonType type, float width, float height, int version, bool twoLeaves)
        {
            Type = type;
            Width = Mathf.RoundToInt(width * 100f);
            Height = Mathf.RoundToInt(height * 100f);
            Version = ((version % PropModels.DoorVersions) + PropModels.DoorVersions) % PropModels.DoorVersions;
            TwoLeaves = twoLeaves;
        }

        public bool Equals(DoorOrder o) => Type == o.Type && Width == o.Width && Height == o.Height && Version == o.Version && TwoLeaves == o.TwoLeaves;
        public override bool Equals(object o) => o is DoorOrder other && Equals(other);
        public override int GetHashCode() => unchecked((((int)Type * 397 ^ Width) * 397 ^ Height) * 397 ^ Version * 2 + (TwoLeaves ? 1 : 0));
    }

    /// <summary>
    /// The designs of the built-in props one dungeon uses, each put together once: ahead of time on the dungeon's worker threads
    /// (<see cref="Prepare"/>), or when it is first asked for. Pure data, safe on any thread.
    /// </summary>
    public sealed class PropWorkshop
    {
        private readonly ConcurrentDictionary<PropOrder, Lazy<PropDesign>> designs = new ConcurrentDictionary<PropOrder, Lazy<PropDesign>>();
        private readonly ConcurrentDictionary<DoorOrder, Lazy<PropDesign>> doors = new ConcurrentDictionary<DoorOrder, Lazy<PropDesign>>();
        private volatile bool closed;

        public PropPalette Colors { get; }

        public PropWorkshop(PropPalette colors) => Colors = colors ?? new PropPalette();

        /// <summary>The design of a prop (made now, unless a worker already has it).</summary>
        public PropDesign Get(PropOrder order) =>
            designs.GetOrAdd(order, o => new Lazy<PropDesign>(() => Make(o), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        /// <summary>The design of an ordinary door.</summary>
        public PropDesign Get(DoorOrder order) =>
            doors.GetOrAdd(order, o => new Lazy<PropDesign>(() => o.TwoLeaves
                ? PropModels.DoubleDoor(Colors, o.Type, o.Width * 0.01f, o.Height * 0.01f, o.Version)
                : PropModels.Door(Colors, o.Type, o.Width * 0.01f, o.Height * 0.01f, o.Version), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        private PropDesign Make(PropOrder order)
        {
            if (!PropModels.TryGet(order.Kind, out PropModels.Model model))
                return new PropDesign(Colors, 0u, 0);
            return model.Design(Colors, order.Version, order.Size * 0.1f, order.Color);
        }

        /// <summary>Has worker threads put these together, so that the main thread finds them done.</summary>
        public void Prepare(IEnumerable<PropOrder> orders, TerrainWorkerPool workers, IEnumerable<DoorOrder> ordinaryDoors = null)
        {
            var list = new List<Action>();
            foreach (PropOrder order in new HashSet<PropOrder>(orders))
                list.Add(() => Get(order));
            foreach (DoorOrder order in new HashSet<DoorOrder>(ordinaryDoors ?? Array.Empty<DoorOrder>()))
                list.Add(() => Get(order));
            if (list.Count == 0 || workers == null)
                return;
            int next = -1;
            void Work()
            {
                while (!closed)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= list.Count)
                        return;
                    try
                    {
                        list[i]();
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);   // the main thread meets the same mistake at that prop and builds a plain box
                    }
                }
            }
            for (int t = 0; t < workers.ThreadCount; t++)
                workers.Enqueue(Work);
        }

        /// <summary>The dungeon goes: work that has not begun is not done any more.</summary>
        public void Close() => closed = true;
    }
}
