using System;
using System.Collections.Generic;

namespace GameNet.Diagnostics
{
    /// <summary>How serious a log event is. <see cref="Security"/> is for events a security reviewer wants to read: failed logins,
    /// refused tokens, bans, tampered frames (never with a secret in them).</summary>
    public enum LogLevel
    {
        Debug = 0,
        Info = 1,
        Warn = 2,
        Error = 3,
        Security = 4,
    }

    /// <summary>
    /// A destination for structured log events (the Unity console, a JSON-lines file, a test's list). Implementations must be thread-safe
    /// and must never throw. The pure-C# modules write through <see cref="SMLog"/>; the Telemetry module provides the real sinks.
    /// </summary>
    public interface ILogSink
    {
        /// <param name="fields">Extra key/value pairs (already stringified; the sink redacts what it must).</param>
        void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields);
    }

    /// <summary>Discards everything (the default when nobody gave a sink).</summary>
    public sealed class NullLogSink : ILogSink
    {
        public static readonly NullLogSink Instance = new NullLogSink();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
        }
    }

    /// <summary>A named logger over a sink: <c>log.Warn("login refused", "account", name, "reason", why)</c> (fields are key, value, key, value...).</summary>
    public sealed class SMLog
    {
        private static readonly IReadOnlyList<KeyValuePair<string, string>> NoFields = new KeyValuePair<string, string>[0];
        private readonly ILogSink sink;

        public string Category { get; }

        public SMLog(ILogSink sink, string category)
        {
            this.sink = sink ?? NullLogSink.Instance;
            Category = category ?? "";
        }

        public SMLog Child(string name) => new SMLog(sink, Category.Length == 0 ? name : Category + "." + name);

        public void Debug(string message, params string[] fields) => Write(LogLevel.Debug, message, fields);
        public void Info(string message, params string[] fields) => Write(LogLevel.Info, message, fields);
        public void Warn(string message, params string[] fields) => Write(LogLevel.Warn, message, fields);
        public void Error(string message, params string[] fields) => Write(LogLevel.Error, message, fields);
        public void Security(string message, params string[] fields) => Write(LogLevel.Security, message, fields);

        /// <summary>
        /// Writes one event. The message and EVERY field are passed through <see cref="LogText.Clean(string,int)"/> first: control characters are escaped and the length is bounded, so text that
        /// came from a client (an account name, a reason, an address) can neither forge a second log line nor flood the log with one huge value.
        /// </summary>
        public void Write(LogLevel level, string message, params string[] fields)
        {
            try
            {
                IReadOnlyList<KeyValuePair<string, string>> list = NoFields;
                if (fields != null && fields.Length > 0)
                {
                    int valueMax = level == LogLevel.Error ? LogText.MaxErrorValueChars : LogText.MaxValueChars;
                    var l = new List<KeyValuePair<string, string>>(fields.Length / 2 + 1);
                    for (int i = 0; i + 1 < fields.Length; i += 2)
                        l.Add(new KeyValuePair<string, string>(LogText.Clean(fields[i], LogText.MaxKeyChars), LogText.Clean(fields[i + 1], valueMax)));
                    list = l;
                }
                sink.Write(level, Category, LogText.Clean(message, LogText.MaxMessageChars), list);
            }
            catch (Exception)
            {
                // logging must never break the caller
            }
        }
    }
}
