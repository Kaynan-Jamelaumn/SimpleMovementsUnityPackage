#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// "Make One": turns a built-in model into a prefab for the place that asks for it. One that has several versions shows them in
    /// pictures first.
    /// </summary>
    internal sealed class BuiltInVersions : PopupWindowContent
    {
        private const float Cell = 112f, Line = 20f, Edge = 6f;
        private const int Most = 5;
        private readonly BuiltInModel model;
        private readonly PropLook look;
        private readonly Action<int, GameObject> made;
        private Vector2 scroll;

        private BuiltInVersions(BuiltInModel model, PropLook look, Action<int, GameObject> made)
        {
            this.model = model;
            this.look = look;
            this.made = made;
        }

        /// <summary>
        /// The button beside an empty place for a prefab. <paramref name="made"/> gets the prefab, after this event: what is drawn now
        /// must be read again there.
        /// </summary>
        public static void Button(Rect r, BuiltInModel model, PropLook look, Action<GameObject> made)
        {
            if (GUI.Button(r, SMEditorGUI.Text("Make One", "Makes a prefab of the built-in model and uses it here: one you can change - its materials, its parts, what it does."), EditorStyles.miniButton))
                Ask(r, model, look, (version, prefab) => made(prefab));
        }

        /// <summary>
        /// Makes a prefab of a model; one that has several versions is shown in all of them below <paramref name="under"/> first.
        /// <paramref name="made"/> gets which one it is and the prefab, after this event.
        /// </summary>
        public static void Ask(Rect under, BuiltInModel model, PropLook look, Action<int, GameObject> made)
        {
            if (model.Versions > 1)
                PopupWindow.Show(under, new BuiltInVersions(model, look, made));
            else
                Make(model, 0, look, made);
        }

        private static void Make(BuiltInModel model, int version, PropLook look, Action<int, GameObject> made) =>
            EditorApplication.delayCall += () =>
            {
                GameObject prefab = PropPrefabs.Of(model, version, look);
                if (prefab != null)
                    made(version, prefab);
            };

        private int Across => Mathf.Min(model.Versions, Most);
        private int Rows => (model.Versions + Most - 1) / Most;

        public override Vector2 GetWindowSize() =>
            new Vector2(Mathf.Max(230f, Across * Cell + Edge * 2f + (Rows > 3 ? 14f : 0f)), Mathf.Min(Rows, 3) * (Cell + Line) + Line + Edge);

        public override void OnOpen() => PropPictures.Made += Repaint;
        public override void OnClose() => PropPictures.Made -= Repaint;

        private void Repaint()
        {
            if (editorWindow != null)
                editorWindow.Repaint();
        }

        public override void OnGUI(Rect rect)
        {
            GUI.Label(new Rect(rect.x + 8f, rect.y + 5f, rect.width - 16f, 18f), "Which one?", EditorStyles.miniBoldLabel);
            var view = new Rect(rect.x, rect.y + Line + 2f, rect.width, rect.height - Line - 2f);
            bool scrolls = Rows > 3;
            if (scrolls)
                scroll = GUI.BeginScrollView(view, scroll, new Rect(0f, 0f, view.width - 14f, Rows * (Cell + Line)));
            Vector2 from = scrolls ? new Vector2(Edge, 0f) : new Vector2(rect.x + (rect.width - Across * Cell) * 0.5f, view.y);
            for (int v = 0; v < model.Versions; v++)
                DrawOne(v, new Rect(from.x + v % Most * Cell, from.y + v / Most * (Cell + Line), Cell, Cell + Line));
            if (scrolls)
                GUI.EndScrollView();
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
                editorWindow.Close();
        }

        private void DrawOne(int v, Rect cell)
        {
            var picture = new Rect(cell.x + 4f, cell.y + 2f, Cell - 8f, Cell - 8f);
            bool there = PropPrefabs.Existing(model, v, look) != null;
            PropPictures.Draw(picture, model.Picture(v, look));
            if (picture.Contains(Event.current.mousePosition))
                SMEditorGUI.Paint(new Rect(picture.x, picture.yMax - 2f, picture.width, 2f), SMEditorGUI.Accent);
            GUI.Label(new Rect(cell.x, picture.yMax + 1f, Cell, 16f), there ? "there already" : SizeOf(v) ?? model.NameOf(v), SMEditorGUI.Centred);
            if (!GUI.Button(cell, SMEditorGUI.Text("", there ? "There is a prefab of it: that one is used." : "Makes a prefab of it."), GUIStyle.none))
                return;
            Make(model, v, look, made);
            editorWindow.Close();
        }

        /// <summary>What is on the walls is made for several heights: that says more than a number.</summary>
        private string SizeOf(int v)
        {
            if (model.Wall == null)
                return null;
            Bounds b = model.Wall.Of(v, look).Design.Mesh.Bounds;
            return $"{b.size.x:0.0#} × {b.size.y:0.0#} m";
        }
    }
}
#endif
