using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralDungeon
{
    /// <summary>
    /// The built-in props that are modelled in code (see <see cref="PropModels"/>) as scene objects: one mesh and at most four
    /// materials each, shared by every prop that looks the same, with box colliders, lights, moving parts and shelves of real books.
    /// </summary>
    public sealed partial class DungeonPrimitives
    {
        private readonly PropWorkshop workshop;
        private readonly Dictionary<PropMesh, Mesh> meshes = new Dictionary<PropMesh, Mesh>();

        /// <summary>The designs of the props this dungeon uses.</summary>
        public PropWorkshop Workshop => workshop;

        private bool FromModel(GameObject root, DungeonPrimitive kind, Color lightColor, float lightRange, int variant, out PropDesign d, out List<GameObject> lights)
        {
            d = null;
            lights = null;
            if (!PropModels.TryGet(kind, out PropModels.Model model))
                return false;
            var order = new PropOrder(model, variant, lightRange, lightColor);
            try
            {
                d = workshop.Get(order);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
            lights = Assemble(root, d, d.LightWasGiven && !model.Sized && lightRange > 0f ? lightRange : PropDesign.DefaultRange);
            return true;
        }

        /// <summary>
        /// Makes a design into an object: its meshes, colliders, parts, lights (reaching <paramref name="range"/> metres where they do not say) and
        /// shelves. Returns its lights, in the order of the design's.
        /// </summary>
        private List<GameObject> Assemble(GameObject root, PropDesign d, float range)
        {
            Show(root, d.Mesh, true);
            foreach (Bounds b in d.Solid)
                Collider(root, b.center, b.size);

            Dictionary<PropPart, Transform> parts = null;
            foreach (PropPart part in d.Parts)
            {
                var go = new GameObject(part.Name);
                if (parts == null)
                    parts = new Dictionary<PropPart, Transform>();
                go.transform.SetParent(part.On != null && parts.TryGetValue(part.On, out Transform on) ? on : root.transform, false);
                go.transform.localPosition = part.Position;
                go.transform.localRotation = Quaternion.Euler(part.Euler);
                Show(go, part.Mesh, false, part.CastsShadow);
                foreach (Bounds b in part.Solid)
                    Collider(go, b.center, b.size);
                if (part.Moves)
                    go.AddComponent<DungeonDrift>().Set(part.Turn, part.Hover, part.Sway, part.Breath);
                parts[part] = go.transform;
            }

            float torch = theme != null ? theme.torchIntensity : 2.2f;
            var lights = new List<GameObject>(d.Lights.Count);
            foreach (PropLight l in d.Lights)
            {
                Transform on = null;
                if (l.On != null)
                    parts?.TryGetValue(l.On, out on);
                GameObject go = Light(on != null ? on.gameObject : root, l.Position, l.Color, l.Range > 0f ? l.Range : range, l.Strength * torch, l.Flickers);
                lights.Add(go);
                if (l.Flickers && l.Flame != null && parts != null && parts.TryGetValue(l.Flame, out Transform flame))
                    go.GetComponent<DungeonFlicker>().flame = flame;
            }
            if (d.Boards.Count > 0)
            {
                AimAtBooks(root, d);
                root.AddComponent<BookShelf>().SetBoards(d.Boards, d.Shows, d.Fill, d.Piles, d.Scrolls);
            }
            return lights;
        }

        /// <summary>
        /// Players aim at a book to read it. Where books are not in one of the solid boxes - a pile on a table, a small shelf on a wall, the
        /// top of a lectern - they get a trigger around them: it can be aimed at and is in nobody's way.
        /// </summary>
        private static void AimAtBooks(GameObject root, PropDesign d)
        {
            const float slack = 0.04f;
            Bounds all = default;
            bool any = false;
            foreach (BookBoard b in d.Boards)
            {
                float high = Mathf.Min(b.height, d.Shows == BookShelfShows.OneOpenBook ? 0.12f : 0.4f);
                Quaternion turn = b.Turn;
                Vector3 x = turn * new Vector3(b.width, 0f, 0f), y = turn * new Vector3(0f, high, 0f), z = turn * new Vector3(0f, 0f, b.depth);
                var books = new Bounds(b.position + y * 0.5f,
                    new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)));
                bool inside = false;
                foreach (Bounds s in d.Solid)
                    inside |= books.min.x > s.min.x - slack && books.min.y > s.min.y - slack && books.min.z > s.min.z - slack &&
                              books.max.x < s.max.x + slack && books.max.y < s.max.y + slack && books.max.z < s.max.z + slack;
                if (inside)
                    continue;
                if (any)
                    all.Encapsulate(books);
                else
                    all = books;
                any = true;
            }
            if (any)
                AimAt(root, all);
        }

        /// <summary>Gives an object a model (its mesh is made once and shared).</summary>
        private void Show(GameObject go, PropMesh model, bool whole, bool castShadows = true)
        {
            if (model.IsEmpty)
                return;
            if (!meshes.TryGetValue(model, out Mesh mesh) || mesh == null)
                meshes[model] = mesh = model.ToMesh(go.name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            Material[] materials = PropPaint.For(model);
            renderer.sharedMaterials = materials;
            // Flames cast no shadow, and nobody misses the shadow of something the size of a mug.
            Vector3 size = mesh.bounds.size;
            bool glows = materials.Length == 1 && materials[0] == PropPaint.Of(PaintFinish.Glow);
            if (glows || !castShadows || Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < (whole ? 0.3f : 0.45f))
                renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>Destroys the meshes (their dungeon is gone).</summary>
        public void Dispose()
        {
            workshop.Close();
            foreach (Mesh m in meshes.Values)
                DungeonMaterials.Destroy(m);
            meshes.Clear();
        }

        /// <summary>
        /// A prefab shown for something with books on it (a bookshelf, a lectern, a desk) that has no <see cref="BookShelf"/> of its own: its books can be read and taken
        /// all the same. Its model is expected to show them already, so only their places are given, fitted to its size.
        /// </summary>
        private void GiveBooks(GameObject target, DungeonPrimitive kind, int variant, Bounds bounds)
        {
            Vector3 s = target.transform.lossyScale;
            if (Vector3.Scale(bounds.size, s).sqrMagnitude < 0.001f || !PropModels.TryGet(kind, out PropModels.Model model) || !model.Books ||
                target.GetComponentInChildren<BookShelf>(true) != null)
                return;
            PropDesign d = workshop.Get(new PropOrder(model, variant, 0f, Color.white));
            if (d.Boards.Count == 0)
                return;
            // Boards are in metres: a model that is scaled (by 100, from Blender) gets an object of its own for them.
            if (Mathf.Min(s.x, s.y, s.z) > 0.0001f && (Mathf.Min(s.x, s.y, s.z) < 0.8f || Mathf.Max(s.x, s.y, s.z) > 1.25f))
            {
                var at = new GameObject("Shelf") { layer = target.layer };
                at.transform.SetParent(target.transform, false);
                at.transform.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
                bounds = new Bounds(Vector3.Scale(bounds.center, s), Vector3.Scale(bounds.size, s));
                GiveBoards(at, d, bounds, target);
                return;
            }
            GiveBoards(target, d, bounds, target);
        }

        /// <summary>The places of the books in the stand-in, stretched to a prefab's size (<paramref name="bounds"/>, in the space of <paramref name="on"/>).</summary>
        private static void GiveBoards(GameObject on, PropDesign d, Bounds bounds, GameObject target)
        {
            Bounds own = d.Mesh.Bounds;
            Vector3 k = new Vector3(Ratio(bounds.size.x, own.size.x), Ratio(bounds.size.y, own.size.y), Ratio(bounds.size.z, own.size.z));
            var boards = new List<BookBoard>();
            foreach (BookBoard b in d.Boards)
            {
                Vector3 p = bounds.center + Vector3.Scale(b.position - own.center, k);
                boards.Add(new BookBoard(p, b.width * k.x, b.depth * k.z, b.height * k.y, b.yaw, b.tilt));
            }
            if (target.GetComponentInChildren<Collider>(true) == null)
            {
                // (What blocks nobody as a stand-in - books on a table, a shelf on the wall - does not as a prefab either.)
                var box = on.AddComponent<BoxCollider>();
                box.isTrigger = d.Solid.Count == 0;
                box.center = bounds.center;
                box.size = bounds.size;
            }
            on.AddComponent<BookShelf>().SetBoards(boards, d.Shows == BookShelfShows.OneOpenBook ? BookShelfShows.NothingOpenBookIsInTheModel : BookShelfShows.NothingBooksAreInTheModel,
                d.Fill, 0f, d.Scrolls);
        }

        private static float Ratio(float a, float b) => b > 0.001f ? a / b : 1f;
    }
}
