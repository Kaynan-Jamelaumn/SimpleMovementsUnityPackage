using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GameNet.Telemetry;

namespace GameNet.Capacity
{
    /// <summary>
    /// Typed, strict access to a parsed <see cref="JsonValue"/> that COLLECTS problems (with the path and the line and column) instead of throwing, and stops collecting after <see cref="MaxIssues"/>.
    /// Everything it hands back is a plain default after a problem, so a caller can keep reading and the caller refuses the whole document at the end. Internal to the capacity module.
    /// </summary>
    internal sealed class JsonFields
    {
        public const int MaxIssues = 25;

        private readonly List<string> errors = new List<string>();
        private readonly List<string> warnings = new List<string>();
        private int suppressed;

        public IReadOnlyList<string> Errors => errors;
        public IReadOnlyList<string> Warnings => warnings;
        public bool Failed => errors.Count > 0;

        public void Error(string path, JsonValue at, string message)
        {
            if (errors.Count >= MaxIssues)
            {
                suppressed++;
                return;
            }
            errors.Add(Where(path, at) + ": " + message);
        }

        public void Warn(string path, JsonValue at, string message)
        {
            if (warnings.Count < MaxIssues)
                warnings.Add(Where(path, at) + ": " + message);
        }

        /// <summary>Adds the "N more problems" line when some were cut.</summary>
        public void Finish()
        {
            if (suppressed > 0)
                errors.Add("... and " + suppressed.ToString(CultureInfo.InvariantCulture) + " more problems (only the first " + MaxIssues.ToString(CultureInfo.InvariantCulture) + " are listed)");
        }

        private static string Where(string path, JsonValue at)
        {
            string p = string.IsNullOrEmpty(path) ? "(document)" : path;
            if (at == null)
                return p;
            return p + " (line " + at.Line.ToString(CultureInfo.InvariantCulture) + ", column " + at.Column.ToString(CultureInfo.InvariantCulture) + ")";
        }

        public static string KindName(JsonKind k)
        {
            switch (k)
            {
                case JsonKind.Null: return "null";
                case JsonKind.Bool: return "a boolean";
                case JsonKind.Number: return "a number";
                case JsonKind.String: return "a string";
                case JsonKind.Array: return "an array";
                default: return "an object";
            }
        }

        public static string Join(string path, string name) => string.IsNullOrEmpty(path) ? name : path + "." + name;

        public static string Index(string path, int i) => path + "[" + i.ToString(CultureInfo.InvariantCulture) + "]";

        /// <summary>The value must be an object; otherwise a problem is recorded and null returned.</summary>
        public JsonValue AsObject(JsonValue v, string path)
        {
            if (v == null)
            {
                Error(path, null, "missing");
                return null;
            }
            if (v.Kind != JsonKind.Object)
            {
                Error(path, v, "wrong type: expected an object, found " + KindName(v.Kind));
                return null;
            }
            return v;
        }

        private JsonValue Find(JsonValue obj, string name, string path, bool required, JsonKind kind)
        {
            JsonValue v = obj == null ? null : obj.Get(name);
            string p = Join(path, name);
            if (v == null)
            {
                if (required)
                    Error(p, obj, "missing");
                return null;
            }
            if (v.Kind != kind)
            {
                Error(p, v, "wrong type: expected " + KindName(kind) + ", found " + KindName(v.Kind));
                return null;
            }
            return v;
        }

        public JsonValue Obj(JsonValue obj, string name, string path, bool required = true) => Find(obj, name, path, required, JsonKind.Object);

        public string Str(JsonValue obj, string name, string path, bool required, int maxChars, bool label = false)
        {
            JsonValue v = Find(obj, name, path, required, JsonKind.String);
            if (v == null)
                return "";
            string p = Join(path, name);
            if (v.String.Length > maxChars)
            {
                Error(p, v, "too long (" + v.String.Length.ToString(CultureInfo.InvariantCulture) + " characters, at most " + maxChars.ToString(CultureInfo.InvariantCulture) + ")");
                return "";
            }
            if (label ? !(v.String.Length == 0 || CapacityText.IsLabel(v.String, maxChars)) : !CapacityText.IsText(v.String, maxChars))
            {
                Error(p, v, label ? "must be printable ASCII without leading or trailing space" : "contains a control character");
                return "";
            }
            return v.String;
        }

        public double Num(JsonValue obj, string name, string path, bool required = true)
        {
            JsonValue v = Find(obj, name, path, required, JsonKind.Number);
            return v == null ? 0 : v.Number;
        }

        /// <summary>A number that may be absent or null (a measurement that does not exist): NaN then.</summary>
        public double NumOrNaN(JsonValue obj, string name, string path)
        {
            JsonValue v = obj == null ? null : obj.Get(name);
            if (v == null || v.Kind == JsonKind.Null)
                return double.NaN;
            return Num(obj, name, path, false);
        }

        public long Int(JsonValue obj, string name, string path, long min, long max)
        {
            JsonValue v = Find(obj, name, path, true, JsonKind.Number);
            if (v == null)
                return 0;
            double d = v.Number;
            if (d != Math.Floor(d))
            {
                Error(Join(path, name), v, "must be a whole number");
                return 0;
            }
            if (d < min || d > max)
            {
                Error(Join(path, name), v, "out of range (" + min.ToString(CultureInfo.InvariantCulture) + ".." + max.ToString(CultureInfo.InvariantCulture) + ")");
                return 0;
            }
            return (long)d;
        }

        /// <summary>A whole number that may be absent (then <paramref name="absent"/>).</summary>
        public long OptInt(JsonValue obj, string name, string path, long min, long max, long absent)
        {
            if (obj == null || obj.Get(name) == null)
                return absent;
            return Int(obj, name, path, min, max);
        }

        /// <summary>A boolean that may be absent (then false).</summary>
        public bool OptBool(JsonValue obj, string name, string path)
        {
            if (obj == null || obj.Get(name) == null)
                return false;
            return Bool(obj, name, path);
        }

        public bool Bool(JsonValue obj, string name, string path)
        {
            JsonValue v = Find(obj, name, path, true, JsonKind.Bool);
            return v != null && v.Bool;
        }

        /// <summary>The items of an array member (null when absent or wrong; an empty list when present and empty); more than <paramref name="maxItems"/> is a problem.</summary>
        public IReadOnlyList<JsonValue> Arr(JsonValue obj, string name, string path, int maxItems, bool required = true)
        {
            JsonValue v = Find(obj, name, path, required, JsonKind.Array);
            if (v == null)
                return new JsonValue[0];
            if (v.Items.Count > maxItems)
            {
                Error(Join(path, name), v, "too many items (" + v.Items.Count.ToString(CultureInfo.InvariantCulture) + ", at most " + maxItems.ToString(CultureInfo.InvariantCulture) + ")");
                return new JsonValue[0];
            }
            return v.Items;
        }

        /// <summary>Members that the schema does not know are WARNINGS (a future writer may add some); a misspelt required member is already an error because it is then missing.</summary>
        public void Known(JsonValue obj, string path, params string[] names)
        {
            if (obj == null)
                return;
            for (int i = 0; i < obj.Members.Count; i++)
            {
                bool ok = false;
                for (int k = 0; k < names.Length; k++)
                    if (string.Equals(names[k], obj.Members[i].Name, StringComparison.Ordinal))
                    {
                        ok = true;
                        break;
                    }
                if (!ok)
                    Warn(Join(path, CapacityText.Clean(obj.Members[i].Name, 40)), obj.Members[i].Value, "unknown member ignored");
            }
        }
    }

    /// <summary>Reads files for the capacity module with a hard size bound: a file larger than <see cref="MaxBytes"/> is refused without being read.</summary>
    internal static class BoundedFile
    {
        /// <summary>The size limit of a report or capacity file: the parser's own limit in characters (a character is at least one byte, so a file over it cannot parse).</summary>
        public const int MaxBytes = MiniJson.MaxChars;

        /// <summary>The text of the file, or null with an error. Never throws.</summary>
        public static string ReadText(string path, out bool missing, out string error)
        {
            missing = false;
            error = null;
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    error = "no path";
                    return null;
                }
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    missing = true;
                    error = "file not found";
                    return null;
                }
                if (info.Length > MaxBytes)
                {
                    error = "the file is " + info.Length.ToString(CultureInfo.InvariantCulture) + " bytes, more than the limit of " + MaxBytes.ToString(CultureInfo.InvariantCulture) + " bytes: refused without reading it";
                    return null;
                }
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buffer = new byte[MaxBytes + 1];
                    int total = 0;
                    while (total < buffer.Length)
                    {
                        int n = fs.Read(buffer, total, buffer.Length - total);
                        if (n <= 0)
                            break;
                        total += n;
                    }
                    if (total > MaxBytes)
                    {
                        error = "the file grew past the limit of " + MaxBytes.ToString(CultureInfo.InvariantCulture) + " bytes while it was read: refused";
                        return null;
                    }
                    return new UTF8Encoding(false, false).GetString(buffer, 0, total);
                }
            }
            catch (Exception e)
            {
                error = "cannot read the file (" + e.GetType().Name + ")";
                return null;
            }
        }
    }
}
