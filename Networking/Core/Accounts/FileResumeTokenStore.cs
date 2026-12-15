using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using GameNet.Security;

namespace GameNet.Accounts
{
    /// <summary>
    /// A <see cref="IResumeTokenStore"/> in a folder of the player's machine: ONE FILE PER SERVER IDENTITY (the verified server key fingerprint, hashed into the file name, so the folder says nothing about which servers
    /// the player uses). A file holds a version byte, the 16-byte token and the fingerprint it was stored for (checked on every read: a file that does not match is deleted, never used).
    /// <para>The token is a SECRET (whoever holds it, on the network it was issued to, is logged in as the player until it is rotated), so: the file is created with owner-only permissions BEFORE a byte of the token is
    /// written (where the platform has them, see <see cref="FilePermissions"/>), written to a temporary file and moved into place (a crash leaves the old token or none, never half a token), and nothing here ever puts
    /// the token or the file's content in a log, an exception or <c>ToString()</c>. Every failure is swallowed: a store that cannot write only means the player types the password next time.</para>
    /// <para>Bounded: at most <see cref="MaxFiles"/> servers; foreign files in the folder are never touched; a file larger than <see cref="MaxFileBytes"/> is garbage and deleted.</para>
    /// </summary>
    public sealed class FileResumeTokenStore : IResumeTokenStore
    {
        /// <summary>The file format: 1 = version byte, 16 token bytes, the fingerprint text (UTF-8, at most <see cref="MaxFingerprintBytes"/>).</summary>
        public const byte FormatVersion = 1;
        public const int MaxFiles = MemoryResumeTokenStore.MaxServers;
        public const int MaxFingerprintBytes = 64;
        public const int MaxFileBytes = 1 + AccountLimits.ResumeTokenBytes + MaxFingerprintBytes;
        private const string NamePrefix = "t";
        private const string Extension = ".tok";
        private const string TempExtension = ".tmp";
        private const int NameHexChars = 32;
        /// <summary>The fixed sentence logged (once) when the platform could have restricted the file and did not. No path, no token.</summary>
        public const string PermissionWarning = "The remembered-login file could not be made private to this user (file permissions are not restricted on this system).";

        private readonly string directory;
        private readonly Action<string> warn;
        private readonly object gate = new object();
        private bool warnedPermissions;
        private bool directoryReady;

        /// <param name="directory">The folder (created on the first write, owner-only where possible).</param>
        /// <param name="warn">Receives <see cref="PermissionWarning"/> at most once (the Unity side logs it). Never receives a token or a path.</param>
        public FileResumeTokenStore(string directory, Action<string> warn = null)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("A folder is needed.", nameof(directory));
            this.directory = directory;
            this.warn = warn;
        }

        public override string ToString() => nameof(FileResumeTokenStore);

        // ------------------------------------------------------------------ names and format
        /// <summary>The file name for a server identity: "t" + 32 hex digits of SHA-256("SMRESUME1|" + fingerprint) + ".tok".</summary>
        public static string FileNameFor(string serverKeyFingerprint)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("SMRESUME1|" + serverKeyFingerprint));
                return NamePrefix + Hex.Encode(hash, 0, NameHexChars / 2) + Extension;
            }
        }

        private static bool IsOurName(string fileName)
        {
            if (fileName == null || fileName.Length != NamePrefix.Length + NameHexChars + Extension.Length)
                return false;
            if (!fileName.StartsWith(NamePrefix, StringComparison.Ordinal) || !fileName.EndsWith(Extension, StringComparison.Ordinal))
                return false;
            for (int i = NamePrefix.Length; i < NamePrefix.Length + NameHexChars; i++)
            {
                char c = fileName[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            }
            return true;
        }

        private static bool ValidFingerprint(string fingerprint, out byte[] bytes)
        {
            bytes = null;
            if (string.IsNullOrEmpty(fingerprint) || fingerprint.Length > MaxFingerprintBytes)
                return false;
            foreach (char c in fingerprint)
                if (c < 0x20 || c > 0x7e)
                    return false; // a fingerprint is hex digits and hyphens
            bytes = Encoding.UTF8.GetBytes(fingerprint);
            return bytes.Length <= MaxFingerprintBytes;
        }

        private string PathFor(string fingerprint) => Path.Combine(directory, FileNameFor(fingerprint));

        /// <summary>Reads a file and returns the token and fingerprint it holds; false (the file is useless) for anything that is not exactly this format.</summary>
        private static bool TryRead(string path, out byte[] token, out string fingerprint)
        {
            token = null;
            fingerprint = null;
            byte[] raw = null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxFileBytes || info.Length < 1 + AccountLimits.ResumeTokenBytes + 1)
                    return false;
                raw = File.ReadAllBytes(path);
                if (raw.Length > MaxFileBytes || raw.Length < 1 + AccountLimits.ResumeTokenBytes + 1 || raw[0] != FormatVersion)
                    return false;
                token = new byte[AccountLimits.ResumeTokenBytes];
                Buffer.BlockCopy(raw, 1, token, 0, token.Length);
                fingerprint = new UTF8Encoding(false, true).GetString(raw, 1 + AccountLimits.ResumeTokenBytes, raw.Length - 1 - AccountLimits.ResumeTokenBytes);
                return true;
            }
            catch (Exception)
            {
                if (token != null)
                    Array.Clear(token, 0, token.Length);
                token = null;
                return false;
            }
            finally
            {
                if (raw != null)
                    Array.Clear(raw, 0, raw.Length);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------ IResumeTokenStore
        public byte[] Load(string serverKeyFingerprint)
        {
            if (!ValidFingerprint(serverKeyFingerprint, out _))
                return null;
            lock (gate)
            {
                try
                {
                    string path = PathFor(serverKeyFingerprint);
                    if (!File.Exists(path))
                        return null;
                    if (TryRead(path, out byte[] token, out string stored) && string.Equals(stored, serverKeyFingerprint, StringComparison.Ordinal))
                        return token;
                    if (token != null)
                        Array.Clear(token, 0, token.Length);
                    TryDelete(path); // not our format, another identity's content under this name, or damaged: it is never used and never kept
                    return null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        public void Save(string serverKeyFingerprint, byte[] token)
        {
            if (!ValidFingerprint(serverKeyFingerprint, out byte[] fpBytes) || token == null || token.Length != AccountLimits.ResumeTokenBytes)
                return;
            byte[] content = new byte[1 + token.Length + fpBytes.Length];
            lock (gate)
            {
                string temp = null;
                try
                {
                    EnsureDirectory();
                    string path = PathFor(serverKeyFingerprint);
                    if (!File.Exists(path) && CountFiles() >= MaxFiles)
                        return; // a bounded folder: a long list of servers cannot grow it
                    content[0] = FormatVersion;
                    Buffer.BlockCopy(token, 0, content, 1, token.Length);
                    Buffer.BlockCopy(fpBytes, 0, content, 1 + token.Length, fpBytes.Length);
                    var salt = new byte[8];
                    SystemRandom.Instance.GetBytes(salt);
                    temp = Path.Combine(directory, "w" + Hex.Encode(salt) + TempExtension);
                    using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        // BEFORE the first secret byte is written: never create-then-chmod a file that already holds a token. And FAIL CLOSED: where the system has permissions and they could not be set, the token is not written at all
                        // (the player types the password next time; a token in a file every account of the machine can read is worse than none).
                        if (!Restrict(temp, FilePermissions.OwnerOnlyFile))
                            throw new IOException("The token file could not be made private to its owner.");
                        stream.Write(content, 0, content.Length);
                        stream.Flush(true);
                    }
                    if (File.Exists(path))
                        File.Replace(temp, path, null);
                    else
                        File.Move(temp, path);
                    temp = null;
                }
                catch (Exception)
                {
                    // the player types the password next time
                }
                finally
                {
                    Array.Clear(content, 0, content.Length);
                    if (temp != null)
                        TryDelete(temp);
                }
            }
        }

        public void Clear(string serverKeyFingerprint)
        {
            if (!ValidFingerprint(serverKeyFingerprint, out _))
                return;
            lock (gate)
                TryDelete(PathFor(serverKeyFingerprint));
        }

        // ------------------------------------------------------------------ whole-folder operations
        /// <summary>True when a usable token is stored for this server (the token itself never leaves this method).</summary>
        public bool Has(string serverKeyFingerprint)
        {
            byte[] token = Load(serverKeyFingerprint);
            if (token == null)
                return false;
            Array.Clear(token, 0, token.Length);
            return true;
        }

        /// <summary>
        /// Deletes every stored token except those for <paramref name="fingerprints"/> (and stale temporary files): a server whose key changed is a server whose token is no longer wanted, and nobody else may be offered it.
        /// Returns how many token files were deleted.
        /// </summary>
        public int RetainOnly(IEnumerable<string> fingerprints)
        {
            var keep = new HashSet<string>(StringComparer.Ordinal);
            if (fingerprints != null)
                foreach (string fp in fingerprints)
                    if (ValidFingerprint(fp, out _))
                        keep.Add(FileNameFor(fp));
            int deleted = 0;
            lock (gate)
            {
                try
                {
                    if (!Directory.Exists(directory))
                        return 0;
                    foreach (string path in Directory.GetFiles(directory))
                    {
                        string name = Path.GetFileName(path);
                        if (IsOurName(name))
                        {
                            if (!keep.Contains(name))
                            {
                                TryDelete(path);
                                deleted++;
                            }
                        }
                        else if (name != null && name.StartsWith("w", StringComparison.Ordinal) && name.EndsWith(TempExtension, StringComparison.Ordinal) && IsStale(path))
                            TryDelete(path); // the leftover of a write that crashed
                    }
                }
                catch (Exception)
                {
                }
            }
            return deleted;
        }

        /// <summary>Deletes every token this store holds ("forget everything on this device"). Returns how many.</summary>
        public int ClearAll() => RetainOnly(null);

        /// <summary>How many token files the folder holds.</summary>
        public int Count
        {
            get
            {
                lock (gate)
                    return CountFiles();
            }
        }

        private static bool IsStale(string path)
        {
            try
            {
                return DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromMinutes(1);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private int CountFiles()
        {
            try
            {
                if (!Directory.Exists(directory))
                    return 0;
                int n = 0;
                foreach (string path in Directory.GetFiles(directory))
                    if (IsOurName(Path.GetFileName(path)))
                        n++;
                return n;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private void EnsureDirectory()
        {
            if (directoryReady && Directory.Exists(directory))
                return;
            bool existed = Directory.Exists(directory);
            Directory.CreateDirectory(directory);
            if (!existed)
                Restrict(directory, FilePermissions.OwnerOnlyDirectory);
            directoryReady = true;
        }

        /// <summary>Makes the path owner-only where the system has permissions. False only when it does have them and they could not be set.</summary>
        private bool Restrict(string path, uint mode)
        {
#if !(UNITY_WEBGL || UNITY_IOS || UNITY_ANDROID || UNITY_SWITCH || UNITY_PS4 || UNITY_PS5 || UNITY_XBOXONE || UNITY_GAMECORE || UNITY_TVOS || UNITY_VISIONOS)
            // Desktop and server platforms: owner-only where the system has permissions. (Windows keeps a profile folder private to the user; phones and consoles sandbox the app's data folder.)
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return true;
            if (FilePermissions.TryRestrict(path, mode))
                return true;
            if (!warnedPermissions)
            {
                warnedPermissions = true;
                try
                {
                    warn?.Invoke(PermissionWarning);
                }
                catch (Exception)
                {
                }
            }
            return false;
#else
            return true;
#endif
        }
    }
}
