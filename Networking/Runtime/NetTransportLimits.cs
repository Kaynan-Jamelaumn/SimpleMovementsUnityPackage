#if FISHNET
using System;
using System.Reflection;
using FishNet.Managing;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Reads and sets the network library's cap on the size of ONE message a client may send (see <see cref="GameNet.Security.MessageLimit"/> for why it matters: a call's argument is decoded before any call limit looks at it).
    /// The member is found by reflection on the Transport Manager (<c>MaximumClientPacketSize</c>, or its backing field), exactly as the server self-check has always read it: a library version that names it differently
    /// gives "unknown", which Check Setup and the server's self-check report with the setting to make by hand - nothing here can crash, and nothing guesses past what the library offers.
    /// </summary>
    public static class NetTransportLimits
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>The limit the library has now (bytes; zero or less = none), or false when it cannot be read.</summary>
        public static bool TryRead(NetworkManager manager, out long bytes)
        {
            bytes = 0;
            object transportManager = TransportManagerOf(manager);
            if (transportManager == null)
                return false;
            Type t = transportManager.GetType();
            PropertyInfo property = t.GetProperty("MaximumClientPacketSize", Any);
            object value = null;
            if (property != null && property.CanRead)
                value = property.GetValue(transportManager, null);
            else
            {
                FieldInfo field = t.GetField("_maximumClientPacketSize", Any);
                if (field != null)
                    value = field.GetValue(transportManager);
            }
            return TryConvert(value, out bytes);
        }

        /// <summary>
        /// Sets the limit to <paramref name="wantedBytes"/> when the library lets it be set, and says what happened in the log. True when the limit in force afterwards is at most that (and was readable);
        /// false when it could not be set or read back: the server's self-check then says so.
        /// </summary>
        public static bool Apply(NetworkManager manager, long wantedBytes)
        {
            try
            {
                object transportManager = TransportManagerOf(manager);
                if (transportManager == null)
                    return false;
                if (TryRead(manager, out long before) && before > 0 && before <= wantedBytes)
                {
                    Debug.Log("[Net] The network library accepts client messages of up to " + before / 1024 + " KiB (the game allows " + wantedBytes / 1024 + ").");
                    return true;
                }
                Type t = transportManager.GetType();
                PropertyInfo property = t.GetProperty("MaximumClientPacketSize", Any);
                FieldInfo field = t.GetField("_maximumClientPacketSize", Any);
                object boxed = property != null && property.CanWrite ? Convert.ChangeType(wantedBytes, property.PropertyType) : field != null ? Convert.ChangeType(wantedBytes, field.FieldType) : null;
                if (boxed == null)
                {
                    Debug.LogWarning("[Security] The network library's client message limit cannot be set from here: set it by hand to at most " + wantedBytes / 1024 + " KiB (Transport Manager), or a stranger's first message can be as big as the library allows.");
                    return false;
                }
                if (property != null && property.CanWrite)
                    property.SetValue(transportManager, boxed, null);
                else
                    field.SetValue(transportManager, boxed);
                bool ok = TryRead(manager, out long after) && after > 0 && after <= wantedBytes;
                if (ok)
                    Debug.Log("[Net] The network library's client message limit was " + (before > 0 ? before / 1024 + " KiB" : "unlimited") + ": set to " + after / 1024 + " KiB.");
                else
                    Debug.LogWarning("[Security] The network library's client message limit could not be set (it reads " + after + " bytes afterwards): set it by hand to at most " + wantedBytes / 1024 + " KiB.");
                return ok;
            }
            catch (Exception e) when (e is TargetInvocationException || e is InvalidCastException || e is FormatException || e is OverflowException || e is MethodAccessException || e is ArgumentException)
            {
                Debug.LogWarning("[Security] The network library's client message limit could not be set (" + e.GetType().Name + "): set it by hand to at most " + wantedBytes / 1024 + " KiB (Transport Manager).");
                return false;
            }
        }

        private static object TransportManagerOf(NetworkManager manager)
        {
            return manager != null ? manager.GetType().GetProperty("TransportManager", Any)?.GetValue(manager, null) : null;
        }

        private static bool TryConvert(object value, out long bytes)
        {
            bytes = 0;
            if (value is int i) bytes = i;
            else if (value is uint u) bytes = u;
            else if (value is long l) bytes = l;
            else if (value is ulong ul && ul <= long.MaxValue) bytes = (long)ul;
            else if (value is short s) bytes = s;
            else if (value is ushort us) bytes = us;
            else return false;
            return true;
        }
    }
}
#endif
