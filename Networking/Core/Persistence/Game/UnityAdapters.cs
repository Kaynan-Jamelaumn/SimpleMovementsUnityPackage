using System;
using System.Collections.Generic;
using GameNet.Accounts;
using GameNet.Diagnostics;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Writes the pure modules' log events to the Unity console (and with it the log file): the last gate before the disk. Security events are warnings (they are what an operator reads).
    /// <list type="bullet">
    /// <item>The line is built by <see cref="ConsoleLine"/> (pure, tested): a value whose KEY says secret (password, secret, token, pepper, privatekey, proof, cookie, grant, apikey, authorization...) is written as <c>***</c>, a
    /// <c>password=x</c> inside free text is scrubbed, every control character is escaped (ONE physical line), and the line is cut at <see cref="ConsoleLine.MaxLineChars"/> (errors: <see cref="ConsoleLine.MaxErrorLineChars"/>).</item>
    /// <item>A <see cref="LogFloodGate"/> limits lines per category per second, over all categories and per minute (characters): a hostile client that makes the server log cannot fill the disk. What is left out is counted and reported
    /// in one summary line (by the next line of that category, or by <see cref="Flush"/>).</item>
    /// <item>Thread-safe: it may be called from any thread (the executor pool's, the account workers', the telemetry sampler's). The only Unity calls are <c>Debug.Log*</c>, which Unity documents as thread-safe; nothing else of
    /// Unity is touched here, and no lock is held while writing.</item>
    /// </list>
    /// </summary>
    public sealed class UnityLogSink : ILogSink
    {
        public static readonly UnityLogSink Instance = new UnityLogSink();

        private readonly LogFloodGate gate = new LogFloodGate();

        /// <summary>Lines left out by the flood gate so far (a number for the status line).</summary>
        public long LinesLeftOut => gate.Refused;

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            try
            {
                string text = ConsoleLine.Format(level, category, message, fields);
                if (!gate.TryAdmit(category, level, text.Length, out long suppressed))
                    return;
                if (suppressed > 0)
                    Debug.LogWarning(Summary(category, suppressed));
                Emit(level, text);
            }
            catch (Exception)
            {
                // logging must never break the caller (and a console that throws is not ours to repair)
            }
        }

        /// <summary>Reports the end of a flood: the categories that left lines out and have been quiet for a second. Called about once a second by whoever pumps (any thread).</summary>
        public void Flush()
        {
            try
            {
                foreach (KeyValuePair<string, long> left in gate.TakeSuppressed())
                    Debug.LogWarning(Summary(left.Key, left.Value));
            }
            catch (Exception)
            {
            }
        }

        private static string Summary(string category, long count) =>
            ConsoleLine.Seal("[" + LogText.Clean(category ?? "", ConsoleLine.MaxCategoryChars) + "] " + count + " log line(s) left out (the console's flood limit)");

        private static void Emit(LogLevel level, string text)
        {
            switch (level)
            {
                case LogLevel.Error:
                    Debug.LogError(text);
                    break;
                case LogLevel.Warn:
                case LogLevel.Security:
                    Debug.LogWarning(text);
                    break;
                default:
                    Debug.Log(text);
                    break;
            }
        }
    }

    /// <summary>
    /// The character rules of THIS game, applied when a player makes a character (race, class, traits, points, look: <see cref="CharacterBuild.Sanitize"/>); what a client
    /// sends is a request, never the truth. Used by the in-process account gateway; a hub that cannot load the game's data stores the profile as it is and the server that
    /// loads the character applies the same rules again.
    /// </summary>
    public sealed class UnityProfileValidator : IProfileValidator
    {
        public bool TryValidate(string name, string profileCode, out string normalizedProfile, out string card, out string error)
        {
            normalizedProfile = null;
            card = "";
            error = "";
            if (string.IsNullOrEmpty(profileCode) || profileCode.Length > CharacterSave.MaxEncodedLength)
            {
                error = "That character is not valid.";
                return false;
            }
            CharacterSave wanted = CharacterSave.Decode(profileCode);
            if (wanted == null)
            {
                error = "That character is not valid.";
                return false;
            }
            var problems = new List<string>();
            CharacterSave clean = CharacterBuild.Sanitize(wanted, CharacterCatalog.Instance, problems);
            if (!GameNet.Persistence.NameRules.IsValidCharacterName(clean.characterName, out string nameProblem))
            {
                error = nameProblem;
                return false;
            }
            clean.characterName = clean.characterName.Trim();
            if (!string.Equals(clean.characterName, (name ?? "").Trim(), System.StringComparison.Ordinal))
            {
                error = "The character's name does not match.";
                return false;
            }
            clean.id = ""; // the database's id is put in when the character is loaded
            clean.createdUtc = System.DateTime.UtcNow.Ticks;
            clean.lastPlayedUtc = clean.createdUtc;
            normalizedProfile = clean.Encode();
            card = CharacterSections.Card(clean, 1);
            return true;
        }
    }
}
