using System;
using System.IO;
using System.Text;

namespace GameNet.Capacity
{
    /// <summary>
    /// Writes the files of the capacity kit and of the capacity file (the report, its summary, its sidecar, capacity.json) the careful way. The temporary file is created NEW (<see cref="FileMode.CreateNew"/>, an unpredictable name, in the folder of the target), so a pre-planted file or link at a
    /// predictable name is never followed; a target that is a symbolic link, a directory or a device is refused; the resolved full path is returned so the caller can print it BEFORE anything is written. The write replaces the old file in one step where
    /// the platform can, and never leaves a temporary file behind. It cannot protect against an operator who names a path that he owns: it protects against a shared folder.
    /// </summary>
    public static class SafeFileWriter
    {
        /// <summary>The full path the text would be written to, or false and the reason when the kit refuses that path.</summary>
        public static bool TryResolve(string path, out string fullPath, out string error)
        {
            fullPath = "";
            error = "";
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    error = "no path";
                    return false;
                }
                string full = Path.GetFullPath(path);
                if (full.StartsWith("/dev/", StringComparison.Ordinal) || full.StartsWith("/proc/", StringComparison.Ordinal) || full.StartsWith("/sys/", StringComparison.Ordinal))
                {
                    error = "refusing to write to a device or system path: " + full;
                    return false;
                }
                if (Directory.Exists(full))
                {
                    error = "the path is a directory: " + full;
                    return false;
                }
                if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                {
                    error = "refusing to overwrite a symbolic link: " + full;
                    return false;
                }
                fullPath = full;
                return true;
            }
            catch (Exception e)
            {
                error = "the path cannot be used (" + e.GetType().Name + ")";
                return false;
            }
        }

        /// <summary>Writes <paramref name="text"/> (UTF-8, no byte order mark) to <paramref name="path"/> through a new temporary file in the same folder. Returns false and the reason on any problem; never throws.</summary>
        public static bool TryWrite(string path, string text, out string fullPath, out string error)
        {
            if (!TryResolve(path, out fullPath, out error))
                return false;
            string tmp = null;
            try
            {
                string dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                tmp = Path.Combine(dir ?? "", "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");
                byte[] bytes = new UTF8Encoding(false).GetBytes(text ?? "");
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush();
                }
                if (File.Exists(fullPath))
                {
                    try
                    {
                        File.Replace(tmp, fullPath, null);
                    }
                    catch (Exception)
                    {
                        File.Delete(fullPath);
                        File.Move(tmp, fullPath);
                    }
                }
                else
                    File.Move(tmp, fullPath);
                tmp = null;
                return true;
            }
            catch (Exception e)
            {
                error = "could not write " + fullPath + " (" + e.GetType().Name + ")";
                return false;
            }
            finally
            {
                if (tmp != null)
                {
                    try
                    {
                        if (File.Exists(tmp))
                            File.Delete(tmp);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }
    }
}
