using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The ways on a floor that nothing solid may cut: those as wide as Population > Clear Way wherever there is that much
    /// room, and those of a single person everywhere else - the lane beside a stair shaft, a tunnel one cell wide. Each
    /// width has a map of its own (<see cref="WideWays"/>). Everything is in cell units.
    /// </summary>
    internal sealed class FreeWays
    {
        /// <summary>
        /// The room one person needs (meters): the package's player is 1 m wide, and its Character Controller keeps a skin of
        /// 0.08 m round it.
        /// </summary>
        public const float OnePerson = 1.2f;

        private readonly WideWays[] maps;

        /// <param name="clearWay">Population > Clear Way (meters).</param>
        public FreeWays(TileGrid grid, float clearWay, float cellSize)
        {
            // (A cell is just wider than a person: four points to a cell, so that one of them is in the middle.)
            var person = new WideWays(grid, OnePerson * 0.5f / cellSize, 4);
            maps = clearWay > OnePerson ? new[] { new WideWays(grid, clearWay * 0.5f / cellSize), person } : new[] { person };
        }

        /// <summary>
        /// A place somebody must be able to get as near to as <paramref name="within"/> (cells), or at least
        /// <paramref name="otherwise"/> where that can't be: a portal, where a moving platform stops, a chest, an ore seam.
        /// </summary>
        public void MustReach(Vector2 at, float within = 1.2f, float otherwise = 0f)
        {
            foreach (WideWays map in maps)
                if (!map.MustReach(at, within) && otherwise > within)
                    map.MustReach(at, otherwise);
        }

        /// <summary>
        /// Can one person get as near to a place as <paramref name="within"/> (cells) - also with something solid standing
        /// there, if there is any?
        /// </summary>
        public bool Reaches(Vector2 at, float within, in WideWays.Ground? what = null) => maps[maps.Length - 1].Reaches(at, within, what);

        /// <summary>Remembers that something solid stands there.</summary>
        public void Stand(in WideWays.Ground what)
        {
            foreach (WideWays map in maps)
                map.Stand(what);
        }

        /// <summary>Would every way still be there with this standing in it, and every place to be reached still within reach?</summary>
        public bool Keeps(in WideWays.Ground what)
        {
            foreach (WideWays map in maps)
                if (!map.Keeps(what))
                    return false;
            return true;
        }
    }
}
