using System;
using GameNet.Lifecycle;
using GameNet.Telemetry;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GameNet
{
    /// <summary>
    /// The Unity face of <see cref="ServiceRegistry"/> (pure, tested): ONE place where every owner of a thread, a socket or a timer registers how to stop it, and where everything is stopped
    /// <list type="bullet">
    /// <item>when the application quits (<c>Application.quitting</c>),</item>
    /// <item>when the Editor leaves play mode (the Editor keeps threads and sockets of a stopped play session alive until the next assembly reload: the next Play would find the port taken and a second sampler running),</item>
    /// <item>and BEFORE the Editor reloads its assemblies (a domain reload would otherwise abandon the threads with nobody left who knows their names).</item>
    /// </list>
    /// Last registered, first stopped; idempotent; one line in the log for everything that did not stop. Registering touches no Unity API (it may be called from a static initialiser during a scene load); stopping runs on the
    /// main thread in all three cases. A service whose stop raises game events on the main thread (the persistence service stores every player first) registers as <c>bounded: false</c>: it runs on the caller's thread.
    /// <para>Owners registered today: the RPC guard (state only), the telemetry host (sampler thread and the optional status socket), the persistence service (stores and releases every character, then stops the account work
    /// queue, the session executor pool and the database). The cluster node and the hub link register themselves the same way when they start.</para>
    /// <para>Reviewed and NOT registered: <c>WorldStore</c>'s writer (a short-lived thread-pool job that drains itself on close and on quit) and the animal book's write task (a one-shot task awaited by its own director): neither is a
    /// long-lived thread, and each already has an owner that waits for it.</para>
    /// </summary>
#if UNITY_EDITOR
    [InitializeOnLoad]
#endif
    public static class ServiceHost
    {
        /// <summary>The longest everything is given to stop (bounded services share it).</summary>
        public const int DefaultTimeoutMs = 5000;

        private static readonly ServiceRegistry registry = new ServiceRegistry(Log);
        private static bool installed;

        static ServiceHost()
        {
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
#endif
        }

        /// <summary>The registry behind it (tests, status pages).</summary>
        public static ServiceRegistry Registry => registry;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            if (installed)
                return;
            installed = true;
            Application.quitting += OnQuitting;
        }

        /// <summary>Registers how to stop a worker. See <see cref="ServiceRegistry.Register(string, Func{bool}, bool)"/>. Returns a handle: dispose it when the owner stops itself. May return null (the registry is full).</summary>
        public static IDisposable Register(string name, Func<bool> stop, bool bounded = true) => registry.Register(name, stop, bounded);

        /// <summary>Registers a worker that already knows how to stop (the telemetry host).</summary>
        public static IDisposable Register(string name, IStoppable service, bool bounded = true) => registry.Register(name, service, bounded);

        /// <summary>
        /// Stops everything now (last registered first) and logs what did not stop. Call on the main thread. Idempotent: a second call finds nothing.
        /// </summary>
        public static StopReport StopAll(int timeoutMs = DefaultTimeoutMs)
        {
            StopReport report;
            try
            {
                report = registry.StopAll(timeoutMs);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return StopReport.Empty;
            }
            return report;
        }

        private static void OnQuitting() => StopAll();

#if UNITY_EDITOR
        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode)
                StopAll();
        }

        private static void OnBeforeAssemblyReload() => StopAll();
#endif

        // Debug.Log is thread-safe (the one Unity call a stop's helper thread may make); nothing else of Unity is touched here.
        private static void Log(string text)
        {
            if (text != null && text.IndexOf("DID NOT STOP", StringComparison.Ordinal) >= 0)
                Debug.LogWarning("[ServiceHost] " + text);
            else
                Debug.Log("[ServiceHost] " + text);
        }
    }
}
