using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Shows a <see cref="BookShape.Layer"/> on a canvas.</summary>
[RequireComponent(typeof(CanvasRenderer))]
[AddComponentMenu("")]
public class BookGraphic : MaskableGraphic
{
    private BookShape.Layer layer;

    public void Show(BookShape.Layer what)
    {
        layer = what;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (layer == null) return;
        List<Vector3> p = layer.points;
        List<Color32> c = layer.colors;
        List<int> t = layer.triangles;
        for (int i = 0; i < p.Count; i++) vh.AddVert(p[i], c[i], Vector4.zero);
        for (int i = 0; i + 2 < t.Count; i += 3) vh.AddTriangle(t[i], t[i + 1], t[i + 2]);
    }
}

/// <summary>A picture on a page: it bends with the paper.</summary>
[RequireComponent(typeof(CanvasRenderer))]
[AddComponentMenu("")]
public class BookPicture : MaskableGraphic
{
    private const int Across = 24, Up = 8;

    private Texture texture;
    private BookShape shape;
    private BookShape.Face face;
    private Rect area;

    public override Texture mainTexture => texture != null ? texture : base.mainTexture;

    /// <summary>The picture, as large as it fits into <paramref name="into"/> (page units, from the page's left edge and its middle).</summary>
    public void Show(Texture picture, Rect into)
    {
        texture = picture;
        enabled = picture != null;
        if (picture == null) return;
        float k = Mathf.Min(into.width / Mathf.Max(1, picture.width), into.height / Mathf.Max(1, picture.height));
        var size = new Vector2(picture.width * k, picture.height * k);
        area = new Rect(into.center - size * 0.5f, size);
        SetMaterialDirty();
        SetVerticesDirty();
    }

    public void Bend(BookShape on, BookShape.Face at)
    {
        shape = on;
        face = at;
        if (enabled) SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (shape == null || texture == null) return;
        Color32 tint = color;
        for (int i = 0; i < Across; i++)
            for (int j = 0; j < Up; j++)
            {
                float u0 = i / (float)Across, u1 = (i + 1) / (float)Across, v0 = j / (float)Up, v1 = (j + 1) / (float)Up;
                float x0 = Mathf.Lerp(area.xMin, area.xMax, u0), x1 = Mathf.Lerp(area.xMin, area.xMax, u1);
                float y0 = Mathf.Lerp(area.yMin, area.yMax, v0), y1 = Mathf.Lerp(area.yMin, area.yMax, v1);
                if (!shape.Place(face, (x0 + x1) * 0.5f, (y0 + y1) * 0.5f, out _)) continue;
                shape.Place(face, x0, y0, out Vector2 a);
                shape.Place(face, x1, y0, out Vector2 b);
                shape.Place(face, x1, y1, out Vector2 c);
                shape.Place(face, x0, y1, out Vector2 d);
                int n = vh.currentVertCount;
                vh.AddVert(a, tint, new Vector2(u0, v0));
                vh.AddVert(b, tint, new Vector2(u1, v0));
                vh.AddVert(c, tint, new Vector2(u1, v1));
                vh.AddVert(d, tint, new Vector2(u0, v1));
                vh.AddTriangle(n, n + 1, n + 2);
                vh.AddTriangle(n, n + 2, n + 3);
            }
    }
}

/// <summary>
/// Writing that lies on a page: TextMeshPro lays it out flat, every letter is then moved to where the page has it (and hidden where the page is
/// turned away).
/// </summary>
public sealed class BookPageText
{
    public readonly TextMeshProUGUI text;
    private readonly List<Vector3[]> flat = new List<Vector3[]>();
    private readonly List<int> counts = new List<int>();
    private BookShape shape;
    private BookShape.Face face;
    private Vector2 center;
    private bool laidOut;

    public BookPageText(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        text = go.AddComponent<TextMeshProUGUI>();
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.text = "";
        text.OnPreRenderText += LaidOut;
    }

    /// <summary>The part of the page the writing has (page units: from the page's left edge, up from its middle).</summary>
    public void Area(Rect area)
    {
        center = area.center;
        RectTransform rt = text.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero; // the letters are moved, not the object
        rt.sizeDelta = area.size;
    }

    public void Write(string what)
    {
        if (what == null) what = "";
        bool any = what.Length > 0;
        if (text.enabled != any) text.enabled = any;
        if (any && text.text != what) text.text = what;
    }

    public void Bend(BookShape on, BookShape.Face at)
    {
        shape = on;
        face = at;
        if (!laidOut || !text.isActiveAndEnabled) return;
        TMP_TextInfo info = text.textInfo;
        if (info == null || info.meshInfo == null || !Move(info)) return;
        text.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices);
    }

    /// <summary>TextMeshPro has laid the text out again: the flat letters are kept and moved before they are shown.</summary>
    private void LaidOut(TMP_TextInfo info)
    {
        counts.Clear();
        int materials = Mathf.Min(info.materialCount, info.meshInfo.Length);
        for (int m = 0; m < materials; m++)
        {
            Vector3[] v = info.meshInfo[m].vertices;
            int n = v != null ? Mathf.Min(info.meshInfo[m].vertexCount, v.Length) : 0;
            if (flat.Count <= m) flat.Add(new Vector3[Mathf.Max(64, n)]);
            if (flat[m].Length < n) flat[m] = new Vector3[Mathf.NextPowerOfTwo(n)];
            if (n > 0) System.Array.Copy(v, flat[m], n);
            counts.Add(n);
        }
        laidOut = true;
        if (shape != null) Move(info);
    }

    private bool Move(TMP_TextInfo info)
    {
        for (int m = 0; m < counts.Count; m++)
        {
            if (m >= info.meshInfo.Length) return false;
            Vector3[] to = info.meshInfo[m].vertices, from = flat[m];
            if (to == null || to.Length < counts[m]) return false;
            for (int i = 0; i + 3 < counts[m]; i += 4) // a letter
            {
                Vector2 mid = center + (Vector2)(from[i] + from[i + 2]) * 0.5f;
                if (shape.Place(face, mid.x, mid.y, out Vector2 at))
                    for (int k = i; k < i + 4; k++)
                    {
                        shape.Place(face, center.x + from[k].x, center.y + from[k].y, out Vector2 p);
                        to[k] = p;
                    }
                else
                    to[i] = to[i + 1] = to[i + 2] = to[i + 3] = at;
            }
        }
        return true;
    }
}

/// <summary>Everything that stands on one page: text, number, picture.</summary>
public sealed class BookPageView
{
    /// <summary>Where the text stands on a page (page units).</summary>
    public static readonly Rect TextArea = new Rect(58f, -278f, 436f, 588f);
    private static readonly Rect NumberArea = new Rect(174f, -352f, 200f, 40f);
    private static readonly Rect TitleArea = new Rect(66f, -260f, 416f, 580f);

    public readonly GameObject root;
    private readonly BookPageText body, number;
    private readonly BookPicture picture;

    public BookPageView(Transform parent, string name)
    {
        root = new GameObject(name, typeof(RectTransform));
        root.transform.SetParent(parent, false);
        var p = new GameObject("Picture", typeof(RectTransform));
        p.transform.SetParent(root.transform, false);
        picture = p.AddComponent<BookPicture>();
        picture.raycastTarget = false;
        picture.enabled = false;
        body = new BookPageText(root.transform, "Text");
        number = new BookPageText(root.transform, "Number");
        number.Area(NumberArea);
        number.text.alignment = TextAlignmentOptions.Center;
    }

    public bool Shown
    {
        get => root.activeSelf;
        set { if (root.activeSelf != value) root.SetActive(value); }
    }

    public void Write(BookPage page, BookSO book, TMP_FontAsset font, float size, BookStyle style)
    {
        Shown = page.kind != BookPage.PageKind.Empty;
        if (!Shown) return;
        bool title = page.kind == BookPage.PageKind.Title;
        TextMeshProUGUI t = body.text;
        t.font = font;
        t.fontSize = size;
        t.color = book.InkColor;
        t.lineSpacing = style.LineSpacing;
        t.paragraphSpacing = style.ParagraphSpacing;
        t.alignment = title ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft;
        body.Area(title ? TitleArea : TextArea);
        body.Write(page.kind == BookPage.PageKind.Picture ? "" : page.text);
        number.text.font = font;
        number.text.fontSize = size * 0.8f;
        number.text.color = new Color(book.InkColor.r, book.InkColor.g, book.InkColor.b, 0.75f);
        number.Write(page.number > 0 ? page.number.ToString() : "");
        Texture2D shown = page.kind == BookPage.PageKind.Picture && page.picture >= 0 && page.picture < book.Pictures.Count ? book.Pictures[page.picture] : null;
        picture.Show(shown, TextArea);
    }

    /// <summary>The title on the cover.</summary>
    public void WriteCover(string title, BookSO book, TMP_FontAsset font, float size)
    {
        Shown = true;
        body.text.font = font;
        body.text.fontSize = size;
        body.text.color = book.CoverTrimColor;
        body.text.alignment = TextAlignmentOptions.Center;
        body.Area(new Rect(92f, -60f, 398f, 380f));
        body.Write(title);
        number.Write("");
        picture.Show(null, TextArea);
    }

    public void Bend(BookShape shape, BookShape.Face face)
    {
        if (!Shown) return;
        body.Bend(shape, face);
        number.Bend(shape, face);
        picture.Bend(shape, face);
    }
}
