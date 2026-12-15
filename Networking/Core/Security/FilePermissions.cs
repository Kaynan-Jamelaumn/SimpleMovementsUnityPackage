using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace GameNet.Security
{
    /// <summary>
    /// Best-effort owner-only permissions for secret files on Unix-like systems (Linux servers, macOS). Never throws; reports whether it worked.
    /// On Windows nothing is done (a file in the user's profile is private to that user by default): put server keys there, not in a shared folder.
    /// </summary>
    public static class FilePermissions
    {
        public const uint OwnerOnlyFile = 0x180;      // 0600
        public const uint OwnerOnlyDirectory = 0x1C0; // 0700

#if !(UNITY_WEBGL || UNITY_IOS || UNITY_ANDROID || UNITY_SWITCH || UNITY_PS4 || UNITY_PS5 || UNITY_XBOXONE || UNITY_GAMECORE || UNITY_TVOS || UNITY_VISIONOS)
        // Desktop and server platforms only: a native call that does not exist elsewhere must not be compiled there (an IL2CPP build for a console or the web would not link it).
        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int Chmod(string path, uint mode);

        [DllImport("libc", EntryPoint = "umask")]
        private static extern uint Umask(uint mask);

        public static bool TryRestrict(string path, uint mode)
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    return false;
                return Chmod(path, mode) == 0;
            }
            catch (Exception)
            {
                return false; // no libc to call (an unusual platform), or no such entry point
            }
        }

        /// <summary>
        /// Writes a SECRET file that is owner-only from the very first byte: the file is created under a process umask of 077 (restored at once), so it never exists with the mode of an ordinary new file (0644), not even for a
        /// moment (a process that opened it in that moment would keep reading it after a later chmod). Where the umask cannot be changed the file is created empty, restricted, and only then written. Windows: a plain write
        /// (a file in the user's profile is private to that user). A file that already exists keeps its mode (and is restricted afterwards, best effort).
        /// </summary>
        public static void WriteSecretFile(string path, string text)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                bool narrowed = false;
                uint old = 0;
                try
                {
                    old = Umask(0x3F) & 0xFFF; // 077 (new files: 0600, new folders: 0700)
                    narrowed = true;
                }
                catch (Exception)
                {
                    narrowed = false; // no libc to call
                }
                if (narrowed)
                {
                    try
                    {
                        File.WriteAllText(path, text);
                    }
                    finally
                    {
                        Umask(old);
                    }
                    TryRestrict(path, OwnerOnlyFile);
                    return;
                }
                File.WriteAllBytes(path, new byte[0]); // empty first: nothing to read while the mode is still the default one
                TryRestrict(path, OwnerOnlyFile);
            }
            File.WriteAllText(path, text);
            TryRestrict(path, OwnerOnlyFile);
        }

        /// <summary>
        /// Makes <paramref name="path"/> a folder only its owner can enter (0700), creating it when it is not there. Best effort and never throws (Windows: a plain create). A folder that holds password hashes is closed to every other user of the
        /// machine whatever the modes of the files inside it are (a file mode alone is only as good as the umask that created it).
        /// </summary>
        public static void PrepareSecretFolder(string path)
        {
            try
            {
                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);
                TryRestrict(path, OwnerOnlyDirectory);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // the caller opens the folder next and reports a folder that cannot be used
            }
        }

        /// <summary>Owner-only (0600) for a file the server wrote that holds secrets or hashes (best effort, never throws).</summary>
        public static void RestrictSecretFile(string path) => TryRestrict(path, OwnerOnlyFile);

        private static readonly MethodInfo GetModeMethod = typeof(File).GetMethod("GetUnixFileMode", new[] { typeof(string) });

        /// <summary>The Unix permission bits of a file (0777 style) where the runtime can read them (.NET 7 and later on Unix); false elsewhere (Windows, Unity's Mono profile).</summary>
        public static bool TryGetMode(string path, out int mode)
        {
            mode = 0;
            if (GetModeMethod == null)
                return false;
            try
            {
                mode = Convert.ToInt32(GetModeMethod.Invoke(null, new object[] { path }), System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
#else
        public static bool TryRestrict(string path, uint mode) => false;

        public static void PrepareSecretFolder(string path)
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
        }

        public static void RestrictSecretFile(string path)
        {
        }

        public static void WriteSecretFile(string path, string text) => File.WriteAllText(path, text);

        public static bool TryGetMode(string path, out int mode)
        {
            mode = 0;
            return false;
        }
#endif
    }
}
