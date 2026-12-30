using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

/// <summary>Reads the text of a book out of a file: .txt, .md and .docx (Word, or Google Docs ▸ Download ▸ Word).</summary>
public static class BookText
{
    public static readonly string[] Endings = { ".txt", ".md", ".docx" };

    public static bool CanRead(string path) => Array.IndexOf(Endings, Path.GetExtension(path ?? "").ToLowerInvariant()) >= 0;

    /// <summary>The text of a file; throws with a plain message when it cannot be read.</summary>
    public static string Read(string path)
    {
        string ending = Path.GetExtension(path).ToLowerInvariant();
        if (ending == ".docx") return Word(path);
        if (ending == ".doc") throw new IOException("This is an old Word file (.doc). Save it as .docx or .txt first.");
        if (!CanRead(path)) throw new IOException($"'{Path.GetFileName(path)}' is not a text file (.txt, .md or .docx).");
        return Decode(File.ReadAllBytes(path));
    }

    /// <summary>UTF-8 or UTF-16, else the older Windows code page (é, ã, ç of files saved by old editors stay right).</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        int from = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try { return new UTF8Encoding(false, true).GetString(bytes, from, bytes.Length - from); }
        catch (DecoderFallbackException) { }
        const string Curly = "\u20AC?\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152?\u017D??\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153?\u017E\u0178";
        var sb = new StringBuilder(bytes.Length);
        foreach (byte b in bytes) sb.Append(b >= 0x80 && b < 0xA0 ? Curly[b - 0x80] : (char)b);
        return sb.ToString();
    }

    /// <summary>Is the file already written the way Unity reads text files?</summary>
    public static bool IsUtf8(string path)
    {
        try
        {
            new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));
            return true;
        }
        catch (Exception) { return false; }
    }

    // ------------------------------------------------------------------ Word
    private static string Word(string path)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (Stream s = Entry(File.ReadAllBytes(path), "word/document.xml") ?? throw new IOException("There is no text in this Word file."))
        using (XmlReader r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) doc.Load(r);
        var sb = new StringBuilder();
        XmlNodeList all = doc.GetElementsByTagName("w:p");
        foreach (XmlNode p in all)
        {
            string line = Runs(p).Trim(), style = Attribute(p["w:pPr"]?["w:pStyle"], "w:val");
            if (line.Length == 0)
            {
                sb.Append('\n');
                continue;
            }
            Match m = Regex.Match(style, @"(?:heading|t[ií]tulo|ttulo|title|berschrift|titre)\s*(\d?)", RegexOptions.IgnoreCase);
            if (m.Success) line = (m.Groups[1].Value.Length > 0 && m.Groups[1].Value != "1" ? "## " : "# ") + Regex.Replace(line, @"</?[bi]>", "");
            sb.Append(line).Append("\n\n");
        }
        return Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n").Trim() + "\n";
    }

    /// <summary>One file out of a zip (a .docx is one).</summary>
    private static Stream Entry(byte[] zip, string name)
    {
        int U16(int i) => zip[i] | zip[i + 1] << 8;
        int U32(int i) => U16(i) | U16(i + 2) << 16;
        int end = zip.Length - 22;
        while (end >= 0 && U32(end) != 0x06054B50) end--; // the list of its files stands at the end
        if (end < 0) throw new IOException("This is not a Word file.");
        int at = U32(end + 16);
        for (int n = U16(end + 10); n > 0 && at + 46 <= zip.Length && U32(at) == 0x02014B50; n--)
        {
            int method = U16(at + 10), size = U32(at + 20), letters = U16(at + 28), file = U32(at + 42);
            if (Encoding.UTF8.GetString(zip, at + 46, letters) == name)
            {
                int from = file + 30 + U16(file + 26) + U16(file + 28);
                var packed = new MemoryStream(zip, from, size, false);
                if (method == 0) return packed;
                if (method == 8) return new DeflateStream(packed, CompressionMode.Decompress);
                throw new IOException("This Word file is packed in a way that cannot be read. Save it as .txt.");
            }
            at += 46 + letters + U16(at + 30) + U16(at + 32);
        }
        return null;
    }

    private static string Runs(XmlNode p)
    {
        var sb = new StringBuilder();
        var todo = new Stack<XmlNode>();
        for (int i = p.ChildNodes.Count - 1; i >= 0; i--) todo.Push(p.ChildNodes[i]);
        while (todo.Count > 0)
        {
            XmlNode n = todo.Pop();
            if (n.Name == "w:p" || n.Name == "w:del") continue; // (a text box's own paragraphs come by themselves)
            if (n.Name != "w:r")
            {
                for (int i = n.ChildNodes.Count - 1; i >= 0; i--) todo.Push(n.ChildNodes[i]);
                continue;
            }
            var run = new StringBuilder();
            foreach (XmlNode c in n.ChildNodes)
            {
                if (c.Name == "w:t") run.Append(c.InnerText);
                else if (c.Name == "w:tab") run.Append(' ');
                else if (c.Name == "w:br") run.Append(Attribute(c, "w:type") == "page" ? "\n---\n" : "\n");
            }
            string text = run.ToString();
            if (text.Trim().Length > 0)
            {
                if (On(n["w:rPr"]?["w:i"])) text = "<i>" + text + "</i>";
                if (On(n["w:rPr"]?["w:b"])) text = "<b>" + text + "</b>";
            }
            sb.Append(text);
        }
        return sb.ToString().Replace("</i><i>", "").Replace("</b><b>", "");
    }

    private static bool On(XmlNode mark)
    {
        if (mark == null) return false;
        string v = Attribute(mark, "w:val");
        return v != "0" && v != "false";
    }

    private static string Attribute(XmlNode n, string name) => (n as XmlElement)?.GetAttribute(name) ?? "";
}
