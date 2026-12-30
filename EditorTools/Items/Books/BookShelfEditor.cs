#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The inspector of a <see cref="BookShelf"/>: a picture of it with its books, their titles (a click reads one), what they are about,
/// and its boards, which are found in the model by themselves or moved in the scene.
/// </summary>
[CustomEditor(typeof(BookShelf))]
[CanEditMultipleObjects]
public class BookShelfEditor : DungeonObjectEditor
{
    private static readonly string[] holds = { "Rows Of Books", "Its Model's Own Books", "One Open Book", "Its Model's Open Book" };
    private static readonly string[] holdsMeans =
    {
        "Books stand and lie on its boards. One that was taken leaves a gap.",
        "The model shows its books already: nothing is drawn, the boards only say where they are. Each can be read and taken, but it goes on being seen.",
        "A lectern, a desk: one open book lies on it.",
        "The model shows its open book already: nothing is drawn, the board only says where it lies.",
    };

    private readonly PosedView view = new PosedView();
    private readonly SMListView titles = new SMListView(BookFields.TitleHeight);
    private readonly List<Mesh> made = new List<Mesh>();
    private List<ShelvedBook> books = new List<ShelvedBook>();
    private (int, int, Vector3, int, int) shown;
    private bool counted;
    private int chosen = -1, own;
    private string said;
    private BookBoard top;
    private DungeonObjectMoves moves;

    // What was found when it was last looked at.
    private bool hasModel, askew;
    private Transform model;
    private List<Transform> loose = new List<Transform>();

    private BookShelf Shelf => (BookShelf)target;
    private DungeonObjectMoves Moved => moves ??= new DungeonObjectMoves(this, "onTaken");

    protected override string What => Shelf.HoldsOne
        ? "An open book to read. A press of the Interact key opens it, holding the key takes it along into the inventory."
        : "A shelf of real books. Players look at one and see its title; a press of the Interact key opens it, holding the key takes it along into the inventory.";

    protected override bool Moves => false;
    protected override string NeedsCollider => "Players cannot aim at it";
    internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);

    private void OnEnable() => Undo.undoRedoPerformed += Undone;

    protected override void OnDisable()
    {
        base.OnDisable();
        Undo.undoRedoPerformed -= Undone;
        view.Dispose();
        Clean();
    }

    private void Undone()
    {
        said = null;
        top = null;
        Changed();
        Repaint();
    }

    private void Clean()
    {
        foreach (Mesh m in made)
            if (m != null)
                DestroyImmediate(m);
        made.Clear();
    }

    protected override void Changed()
    {
        base.Changed();
        shown = default;
    }

    // ------------------------------------------------------------------ what is wrong

    protected override void Look()
    {
        askew = ShelfMaker.IsAskew(Root);
        loose = ShelfMaker.LooseBooks(Shelf);
        model = ShelfMaker.ModelOf(Shelf);
        hasModel = DungeonModelParts.TryMeasure(model, null, out _);
    }

    protected override void DrawChecks()
    {
        bool rows = !Shelf.HoldsOne;
        if (askew)
        {
            string wrong = Vector3.Angle(Root.up, Vector3.up) > 5f ? "Its object is turned over: its books would stand on end." : $"Its object is scaled ({Root.lossyScale.y:0.##}): its books would be too.";
            if (SMEditorGUI.Note(wrong + " Models from Blender often come like that.", MessageType.Warning, "Put It Right", "Moves the shelf to an object of its own below the model, upright and in metres, and finds its boards."))
                later += () =>
                {
                    ShelfMaker.GiveItsOwnObject(Shelf);
                    GUIUtility.ExitGUI();
                };
            return;
        }
        if (rows && loose.Count > 0 && Shelf.Shows == BookShelfShows.Books &&
            SMEditorGUI.Note($"{(loose.Count == 1 ? $"A part of the model looks like books ({loose[0].name}): the real ones stand" : $"{loose.Count} parts of the model look like books ({loose[0].name}...): the real ones stand")} in the same place.",
                MessageType.Warning, loose.Count == 1 ? "Switch It Off" : "Switch Them Off", "The model's own books are hidden; the ones to read stand there instead."))
            later += () => ShelfMaker.HideParts(loose);
        SerializedProperty boards = P("boards");
        if (boards.arraySize == 0)
        {
            if (SMEditorGUI.Note(rows ? "It has no board: there is nothing the books could stand on." : "It has no place for the book.", MessageType.Warning, hasModel ? "Find Them" : null, "Looks for them in the model."))
                later += Find;
        }
        else if (hasModel && said == null && ShelfMaker.IsFresh(Shelf))
        {
            if (SMEditorGUI.Note("Its boards are not set up yet.", MessageType.Warning, "Find Them", "Looks for them in the model."))
                later += Find;
        }
        else if (counted && books.Count == 0)
            SMEditorGUI.Note(P("fill").floatValue < 0.02f && rows ? "It is empty: \"How Full\" is at 0." : Shelf.Collection != null
                ? "No book stands on it. Its boards may be too small (6 cm wide and 8 cm high is the least), or its collection has none that fit."
                : "No book stands on it: its boards are too small (6 cm wide and 8 cm high is the least).", MessageType.Warning);
    }

    // ------------------------------------------------------------------ the shelf

    /// <summary>Which books stand there now (while the layout is made: the lists must not change between two events of a pass).</summary>
    private void Fill()
    {
        BookCollectionSO from = Shelf.Collection != null ? Shelf.Collection : BookCollectionSO.Default;
        bool live = Application.isPlaying && !InPrefab;
        var now = (EditorUtility.GetDirtyCount(Shelf), from != null ? EditorUtility.GetDirtyCount(from) : 0, Root.position, Shelf.SeedInUse, live ? Shelf.Left : 0);
        if (counted && now == shown || Event.current.type != EventType.Layout)
            return;
        shown = now;
        counted = true;
        books = live ? Shelf.Books.ToList()
            : Shelf.HoldsOne ? BookShelfLayout.OneOpen(Shelf.Boards, from, Shelf.About, unchecked((uint)Shelf.SeedInUse))
            : BookShelfLayout.Fill(Shelf.Boards, from, Shelf.About, P("fill").floatValue, P("piles").floatValue, P("scrolls").floatValue, unchecked((uint)Shelf.SeedInUse));
        own = books.Count(b => b.book.item != null);
        chosen = Mathf.Min(chosen, Shelf.Boards.Count - 1);
        view.Forget();
    }

    protected override void DrawOwn()
    {
        Fill();
        view.Draw(EditorGUILayout.GetControlRect(false, 180f), (model != null ? model : Root).gameObject, Dress);
        SMEditorGUI.Caption(Shelf.HoldsOne ? books.Count > 0 ? books[0].book.Title : "No book"
            : $"{books.Count} book{(books.Count == 1 ? "" : "s")} on {Shelf.Boards.Count} board{(Shelf.Boards.Count == 1 ? "" : "s")}, {(own == 0 ? "all written by the game" : own == books.Count ? "all of them yours" : $"{own} of them yours")}");
        DungeonFields.Choice(P("shows"), "It Holds", holds, holdsMeans);

        if (SMEditorGUI.Section("Shelf.Books", "Which Books", "about " + BookFields.Of(Shelf.About, 3), true, "What they are about, where they come from, and their titles."))
            DrawWhich();
        if (!Shelf.HoldsOne && SMEditorGUI.Section("Shelf.Stand", "How They Stand", $"{P("fill").floatValue * 100f:0} % full", true, "How full the boards are, how many books lie in piles."))
        {
            DungeonFields.Chance(P("fill"), "How Full");
            DungeonFields.Chance(P("piles"), "In Piles");
            DungeonFields.Chance(P("scrolls"), "Rolled Sheets");
        }
        if (SMEditorGUI.Section("Shelf.Boards", Shelf.HoldsOne ? "Where It Lies" : "Its Boards", Shelf.HoldsOne ? null : BoardsNote(), true, "Where the books stand. Select the shelf in the scene to move its boards there."))
            DrawBoards();
        SerializedProperty taken = P("canBeTaken");
        if (SMEditorGUI.Section("Shelf.Use", "Using It", taken.boolValue ? "can be taken" : "only to read", false, "Whether the books can be taken along, and how near a player has to be."))
        {
            DungeonFields.Toggle(taken, "Can Be Taken");
            if (taken.boolValue)
                DungeonFields.Slider(P("holdSeconds"), "Hold To Take", 0.15f, 1.5f, "s");
            DungeonFields.Number(P("range"), "How Near", "m", least: 0.5f);
            DungeonFields.Words(P("verb"), "It Says");
            if (taken.boolValue)
                DungeonFields.Words(P("holdVerb"), "And In Brackets", "Said behind it: how a book is taken along.");
        }
        if (taken.boolValue && SMEditorGUI.Section("Shelf.Moves", "When One Is Taken", Moved.Count == 0 ? "nothing else happens" : null, false, "What moves when a book is taken: a hidden door that opens, a trap."))
            Moved.Draw("+ Something", "Drop a hidden door, a trap... here", ref later);
    }

    protected override void DrawNow()
    {
        Says("Now", $"{Shelf.Left} of {Shelf.Count} are there");
        Try(("Put All Back", "Every book that was taken stands there again.", Shelf.Left < Shelf.Count, Shelf.Restock));
    }

    // ------------------------------------------------------------------ which books

    private void DrawWhich()
    {
        SerializedProperty collection = P("collection"), about = P("about"), seed = P("seed");
        SMEditorGUI.AssetField(collection, new GUIContent("From"), ShelfMaker.NewCollection, "Makes a collection of its own: which books there are, and how often.");
        if (collection.objectReferenceValue == null)
        {
            var line = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 16f));
            if (GUI.Button(line.Right(46f), SMEditorGUI.Text("Open", "The collection all shelves use that have none of their own."), EditorStyles.miniButton))
                SMEditorGUI.Show(BookCollectionSO.Default);
            GUI.Label(line.rest, "None: your books, and the ones the game writes", SMEditorGUI.MutedLine);
        }
        GUILayout.Label("About", EditorStyles.miniBoldLabel);
        BookFields.About(about);
        SMEditorGUI.Explain(BookFields.IsAnything((BookSubject)about.intValue)
            ? "Nothing chosen: about anything. In a dungeon: what goes with its room."
            : "Most of its books are about these. In a dungeon too, whatever its room is.");
        var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Chosen", SMEditorGUI.TooltipOf(seed))));
        if (GUI.Button(row.Right(56f), SMEditorGUI.Text("Others", "Other books, chosen the same way; from then on always these."), EditorStyles.miniButton))
            seed.intValue = UnityEngine.Random.Range(1, 100000);
        if (seed.intValue != 0 && GUI.Button(row.Right(18f, 2f), SMEditorGUI.Text("×", "By its place again."), SMEditorGUI.Cross))
            seed.intValue = 0;
        GUI.Label(row.rest, SMEditorGUI.Text(seed.intValue == 0 ? "By its place" : $"Always these ({seed.intValue})",
            seed.intValue == 0 ? "A shelf that stands somewhere else has other books. In a dungeon its number decides." : "The same books wherever it stands, in a dungeon too."), SMEditorGUI.RowName);

        if (books.Count == 0)
            return;
        Rect area = EditorGUILayout.GetControlRect(false, Mathf.Min(books.Count, 7) * BookFields.TitleHeight);
        SMEditorGUI.Paint(area, SMEditorGUI.GrooveColor);
        bool live = Application.isPlaying && !InPrefab;
        titles.Draw(area, books.Count, (i, r) =>
        {
            if (i % 2 == 1)
                SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
            BookCollectionSO.Choice c = books[i].book;
            if (BookFields.Title(r, c.Title, BookFields.CoverOf(c), c.item != null ? "yours" : null, live && !Shelf.Has(i)))
                BookPopup.Open(r, c);
        });
    }

    // ------------------------------------------------------------------ its boards

    private string BoardsNote()
    {
        float length = Shelf.Boards.Where(b => b != null).Sum(b => b.width);
        return $"{Shelf.Boards.Count}, {length:0.#} m of books";
    }

    private void DrawBoards()
    {
        bool one = Shelf.HoldsOne;
        SerializedProperty boards = P("boards");
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
        if (!one && GUI.Button(row.Right(74f), SMEditorGUI.Text("+ Board", "Another one above the highest.")))
            later += () => Put(Above());
        if (!one && top != null && GUI.Button(row.Right(74f), SMEditorGUI.Text("+ Its Top", $"The top of the model, {top.position.y:0.##} m high: books can stand there too.")))
            later += () =>
            {
                Put(top);
                top = null;
            };
        using (new EditorGUI.DisabledScope(!hasModel))
            if (GUI.Button(row.rest, SMEditorGUI.Text(one ? "Find Its Place In The Model" : top != null ? "Find Them Again" : "Find Them In The Model",
                    hasModel ? one ? "Looks for a slanted top, or else a table's." : "Looks for level boards with room for books, and to which side the shelf is open." : "There is no model to look at.")))
                later += Find;
        if (said != null)
            SMEditorGUI.Explain(said);
        if (one)
        {
            if (boards.arraySize > 0)
                DrawBoard(boards.GetArrayElementAtIndex(0), true);
            return;
        }
        for (int i = 0; i < boards.arraySize; i++)
        {
            int index = i;
            SerializedProperty b = boards.GetArrayElementAtIndex(i);
            Rect r = EditorGUILayout.GetControlRect(false, 20f);
            SMEditorGUI.Paint(r, i == chosen ? SMEditorGUI.SelectedColor : i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var line = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y, r.width - 6f, r.height));
            if (GUI.Button(line.Right(18f, 2f), SMEditorGUI.Text("×", "Takes the board away."), SMEditorGUI.Cross))
                later += () => TakeAway(index);
            GUI.Label(line.Right(64f), $"{books.Count(o => o.board == index)} books", SMEditorGUI.MutedRight);
            Vector3 at = b.FindPropertyRelative("position").vector3Value;
            float w = b.FindPropertyRelative("width").floatValue, high = b.FindPropertyRelative("height").floatValue;
            GUI.Label(line.Left(Mathf.Max(70f, line.rest.width * 0.4f)), $"{at.y:0.00} m up", SMEditorGUI.RowName);
            GUI.Label(line.rest, SMEditorGUI.Text($"{w:0.##} m, {high * 100f:0} cm high", "How wide it is, and how much room there is above it."), SMEditorGUI.MutedLine);
            if (GUI.Button(new Rect(r.x, r.y, r.width - 22f, r.height), GUIContent.none, GUIStyle.none))
            {
                chosen = i == chosen ? -1 : i;
                view.Forget();
                SceneView.RepaintAll();
            }
            if (i == chosen)
                DrawBoard(b, false);
        }
    }

    private void DrawBoard(SerializedProperty b, bool one)
    {
        GUILayout.Space(2f);
        EditorGUILayout.PropertyField(b.FindPropertyRelative("position"), new GUIContent("Its Middle", "The middle of its upper side, seen from the shelf's own place: to the side, up, to the front."));
        DungeonFields.Number(b.FindPropertyRelative("width"), "Width", "m", least: 0.05f);
        DungeonFields.Number(b.FindPropertyRelative("depth"), "Depth", "m", least: 0.05f);
        if (!one)
            DungeonFields.Number(b.FindPropertyRelative("height"), "Room Above", "m", least: 0.05f);
        DungeonFields.Slider(b.FindPropertyRelative("yaw"), "Turned", -180f, 180f, "°", "To which side the backs of its books look: 0 = to the front of the shelf (the blue arrow).");
        if (one || b.FindPropertyRelative("tilt").floatValue != 0f)
            DungeonFields.Slider(b.FindPropertyRelative("tilt"), "Leaning", 0f, 80f, "°");
        if (one)
            return;
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
        int from = chosen;
        if (GUI.Button(row.Left(row.rest.width * 0.5f - 2f), SMEditorGUI.Text("One More Above It", "The same board again, higher up.")))
            later += () => Put(Above(from));
        if (GUI.Button(row.rest, SMEditorGUI.Text("All As Large As It", "Every board gets its width, its depth and its room.")))
            later += () => AllLike(from);
        GUILayout.Space(4f);
    }

    /// <summary>A board like another one, above it (-1 = above the highest).</summary>
    private BookBoard Above(int like = -1)
    {
        IReadOnlyList<BookBoard> all = Shelf.Boards;
        BookBoard b = like >= 0 ? all[like] : all.Where(o => o != null).OrderByDescending(o => o.position.y).FirstOrDefault();
        return b == null ? new BookBoard() : new BookBoard(b.position + Vector3.up * (b.height + 0.03f), b.width, b.depth, b.height, b.yaw, b.tilt);
    }

    private void Put(BookBoard b)
    {
        serializedObject.Update();
        SerializedProperty all = P("boards");
        all.arraySize++;
        ShelfMaker.Write(all.GetArrayElementAtIndex(all.arraySize - 1), b);
        serializedObject.ApplyModifiedProperties();
        chosen = all.arraySize - 1;
        said = null;
        SceneView.RepaintAll();
    }

    private void TakeAway(int index)
    {
        serializedObject.Update();
        P("boards").DeleteArrayElementAtIndex(index);
        serializedObject.ApplyModifiedProperties();
        chosen = -1;
        said = null;
    }

    private void AllLike(int index)
    {
        serializedObject.Update();
        SerializedProperty all = P("boards"), like = all.GetArrayElementAtIndex(index);
        for (int i = 0; i < all.arraySize; i++)
            foreach (string field in new[] { "width", "depth", "height" })
                all.GetArrayElementAtIndex(i).FindPropertyRelative(field).floatValue = like.FindPropertyRelative(field).floatValue;
        serializedObject.ApplyModifiedProperties();
    }

    /// <summary>Looks for the boards in the model.</summary>
    private void Find()
    {
        said = ShelfMaker.FindBoards(Shelf, out top);
        chosen = -1;
        serializedObject.Update();
        Changed();
        SceneView.RepaintAll();
    }

    // ------------------------------------------------------------------ its picture

    /// <summary>Puts the books onto the copy of the model in the picture, and a frame round the chosen board.</summary>
    private Action<float> Dress(GameObject copy)
    {
        Clean();
        Transform on = PosedView.Same(Root, model != null ? model : Root, copy.transform);
        if (on == null)
            return null;
        // What the shelf itself draws in the scene was copied along.
        for (int i = Mathf.Min(on.childCount, Root.childCount) - 1; i >= 0; i--)
            if ((Root.GetChild(i).gameObject.hideFlags & HideFlags.DontSave) != 0)
                DestroyImmediate(on.GetChild(i).gameObject);
        IReadOnlyList<BookBoard> boards = Shelf.Boards;
        bool drawn = Shelf.Shows == BookShelfShows.Books || Shelf.Shows == BookShelfShows.OneOpenBook;
        if (drawn)
            Show(ShelfPictures.Books(boards, books, Shelf.HoldsOne, Application.isPlaying && !InPrefab ? Shelf.Has : (Predicate<int>)null));
        else
            Show(ShelfPictures.Frames(boards, books, new Color(1f, 0.8f, 0.3f)));
        if (chosen >= 0 && chosen < boards.Count)
            Show(ShelfPictures.Frame(boards[chosen], SMEditorGUI.Accent, 0.008f));
        return null;

        void Show(PropMesh m)
        {
            if (m.IsEmpty)
                return;
            GameObject go = m.ToObject("On It", on);
            go.hideFlags = HideFlags.HideAndDontSave;
            made.Add(go.GetComponent<MeshFilter>().sharedMesh);
        }
    }

    // ------------------------------------------------------------------ in the scene

    protected override void DrawInScene()
    {
        IReadOnlyList<BookBoard> boards = Shelf.Boards;
        for (int i = 0; i < boards.Count; i++)
        {
            BookBoard b = boards[i];
            if (b == null)
                continue;
            Matrix4x4 at = Root.localToWorldMatrix * Matrix4x4.TRS(b.position, b.Turn, Vector3.one);
            float size = HandleUtility.GetHandleSize(at.MultiplyPoint3x4(Vector3.zero)) * 0.06f;
            using (new Handles.DrawingScope(i == chosen ? SMEditorGUI.Accent : new Color(1f, 0.8f, 0.3f), at))
            {
                if (i != chosen)
                {
                    // Its dot chooses it.
                    if (Handles.Button(new Vector3(0f, 0.02f, b.depth * 0.5f), Quaternion.identity, size, size * 1.6f, Handles.DotHandleCap))
                    {
                        chosen = i;
                        view.Forget();
                        Repaint();
                    }
                    continue;
                }
                float w = b.width * 0.5f, d = b.depth * 0.5f;
                Handles.DrawSolidRectangleWithOutline(new[] { new Vector3(-w, 0f, -d), new Vector3(-w, 0f, d), new Vector3(w, 0f, d), new Vector3(w, 0f, -d) }, new Color(0.3f, 0.55f, 0.9f, 0.18f), SMEditorGUI.Accent);
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.PositionHandle(Vector3.zero, Quaternion.identity);
                float right = Edge(new Vector3(w, 0f, d), Vector3.right, size).x - w, left = -w - Edge(new Vector3(-w, 0f, d), Vector3.left, size).x;
                float front = Edge(new Vector3(0f, 0f, d), Vector3.forward, size).z - d, up = Edge(new Vector3(0f, b.height, d), Vector3.up, size).y - b.height;
                if (EditorGUI.EndChangeCheck())
                {
                    int index = i;
                    Vector3 by = b.Turn * (moved + new Vector3((right - left) * 0.5f, 0f, front * 0.5f));
                    Write(Shelf, so =>
                    {
                        SerializedProperty p = so.FindProperty("boards").GetArrayElementAtIndex(index);
                        p.FindPropertyRelative("position").vector3Value += by;
                        p.FindPropertyRelative("width").floatValue = Mathf.Max(0.05f, b.width + right + left);
                        p.FindPropertyRelative("depth").floatValue = Mathf.Max(0.05f, b.depth + front);
                        p.FindPropertyRelative("height").floatValue = Mathf.Max(0.05f, b.height + up);
                    });
                    Repaint();
                }
            }
        }
    }

    private static Vector3 Edge(Vector3 at, Vector3 way, float size) => Handles.Slider(at, way, size, Handles.DotHandleCap, 0f);
}

/// <summary>Books and boards as models for a picture.</summary>
internal static class ShelfPictures
{
    /// <summary>The books of a shelf as they are laid out on its boards.</summary>
    public static PropMesh Books(IReadOnlyList<BookBoard> boards, IReadOnlyList<ShelvedBook> books, bool open, Predicate<int> there = null)
    {
        var m = new PropMesh();
        for (int i = 0; i < books.Count; i++)
        {
            ShelvedBook b = books[i];
            if (there != null && !there(i) || b.board >= boards.Count)
                continue;
            BookBoard board = boards[b.board];
            m.Push(board.position, new Vector3(board.tilt, board.yaw, 0f)).Push(b.foot, b.euler);
            if (open)
                BookModel.Open(m, b.book.look);
            else
                BookModel.Standing(m, b.book.look);
            m.Pop().Pop();
        }
        return m;
    }

    /// <summary>Where the books are in a model that shows them itself: a thin frame round the front of each.</summary>
    public static PropMesh Frames(IReadOnlyList<BookBoard> boards, IReadOnlyList<ShelvedBook> books, Color color)
    {
        PropMesh m = new PropMesh().Shine(color, 1f);
        const float t = 0.0025f;
        foreach (ShelvedBook b in books)
        {
            if (b.board >= boards.Count)
                continue;
            BookBoard board = boards[b.board];
            Rect f = b.front;
            m.Push(board.position, new Vector3(board.tilt, board.yaw, 0f));
            float z = b.face + 0.004f;
            m.Box(new Vector3(f.center.x, f.yMax, z), new Vector3(f.width, t, t)).Box(new Vector3(f.center.x, f.yMin, z), new Vector3(f.width, t, t));
            m.Box(new Vector3(f.xMin, f.center.y, z), new Vector3(t, f.height, t)).Box(new Vector3(f.xMax, f.center.y, z), new Vector3(t, f.height, t));
            m.Pop();
        }
        return m;
    }

    /// <summary>The room above a board: the edges of a box.</summary>
    public static PropMesh Frame(BookBoard b, Color color, float thick)
    {
        PropMesh m = new PropMesh().Shine(color, 1f);
        m.Push(b.position, new Vector3(b.tilt, b.yaw, 0f));
        float w = b.width * 0.5f, d = b.depth * 0.5f;
        for (int k = 0; k < 4; k++)
        {
            float a = (k & 1) == 0 ? -1f : 1f, c = (k & 2) == 0 ? -1f : 1f;
            m.Box(new Vector3(0f, a > 0f ? b.height : 0f, c * d), new Vector3(b.width + thick, thick, thick));
            m.Box(new Vector3(a * w, c > 0f ? b.height : 0f, 0f), new Vector3(thick, thick, b.depth + thick));
            m.Box(new Vector3(a * w, b.height * 0.5f, c * d), new Vector3(thick, b.height, thick));
        }
        m.Pop();
        return m;
    }
}
#endif
