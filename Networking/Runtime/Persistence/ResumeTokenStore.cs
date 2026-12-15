using System;
using System.Collections.Generic;
using System.IO;
using GameNet.Accounts;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Where this game remembers "Stay logged in on this device": the resume token of each server identity, as one small file per server under <c>Application.persistentDataPath/resume_tokens/</c> (the work is done by the pure
    /// <see cref="FileResumeTokenStore"/>: owner-only permissions where the platform has them, atomic write, a version byte, the token and the server key fingerprint it belongs to).
    /// <para>A resume token is a SECRET. It is never logged, never shown, never part of an exception or a <c>ToString()</c>; the only thing this class ever logs is one fixed sentence when the file permissions could not be restricted.
    /// It lives in the player's own data folder, readable by that user (and by malware running as that user): that is the price of "stay logged in", which is why it is OFF by default, bound by the server to the player's
    /// network, rotated on every use, and revoked by "Forget this device" and "Log out everywhere".</para>
    /// <para>Nothing is created until the first token is saved; a game with accounts off never touches this class.</para>
    /// </summary>
    public sealed class ResumeTokenStore : IResumeTokenStore
    {
        public const string FolderName = "resume_tokens";

        private static ResumeTokenStore shared;

        /// <summary>The store of this game (the folder is only named here: it is created on the first write).</summary>
        public static ResumeTokenStore Shared
        {
            get
            {
                if (shared == null)
                    shared = new ResumeTokenStore(Path.Combine(Application.persistentDataPath, FolderName));
                return shared;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            shared = null;
        }

        private readonly FileResumeTokenStore files;

        public ResumeTokenStore(string directory)
        {
            files = new FileResumeTokenStore(directory, text => Debug.LogWarning("[Security] " + text));
        }

        public byte[] Load(string serverKeyFingerprint) => files.Load(serverKeyFingerprint);

        public void Save(string serverKeyFingerprint, byte[] token) => files.Save(serverKeyFingerprint, token);

        public void Clear(string serverKeyFingerprint) => files.Clear(serverKeyFingerprint);

        /// <summary>A usable token is stored for this server (the token itself never leaves the store).</summary>
        public bool Has(string serverKeyFingerprint) => files.Has(serverKeyFingerprint);

        /// <summary>Deletes the tokens of every server identity except these (a server whose key changed loses its token). Returns how many files went.</summary>
        public int RetainOnly(IEnumerable<string> serverKeyFingerprints) => files.RetainOnly(serverKeyFingerprints);

        /// <summary>"Forget this device" for every server at once: deletes every stored token (it does NOT tell the servers: <see cref="AccountClient.Logout"/> and <see cref="AccountClient.LogOutEverywhere(string)"/> do).</summary>
        public int Forget() => files.ClearAll();
    }
}
