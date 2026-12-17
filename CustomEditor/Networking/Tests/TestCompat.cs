#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace SimpleMovements.TestSupport
{
    /// <summary>
    /// Test helpers for features that not every Unity version's test library has. Unity 7000 ships a reduced NUnit
    /// (no Assert.Multiple, no Assert.Warn) and may not expose UnityEngine.TestTools.LogAssert to these scripts.
    /// Each helper uses the real feature when this Unity has it, and a plain fallback when it does not, so the tests
    /// compile on every version:
    /// - Multiple: NUnit's Assert.Multiple when present; otherwise it runs the block and stops at the first failure.
    /// - Warn: NUnit's Assert.Warn when present; otherwise it logs a warning and the test carries on.
    /// - ExpectLog / NoUnexpectedLogs / IgnoreFailingMessages: Unity's LogAssert when present; otherwise they do nothing.
    /// </summary>
    public static class TestCompat
    {
        private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;

        private static readonly Lazy<MethodInfo> multiple = new Lazy<MethodInfo>(FindMultiple);
        private static readonly Lazy<MethodInfo> warn = new Lazy<MethodInfo>(() => typeof(Assert).GetMethod("Warn", PublicStatic, null, new[] { typeof(string) }, null));
        private static readonly Lazy<Type> logAssert = new Lazy<Type>(() => FindType("UnityEngine.TestTools.LogAssert"));

        /// <summary>True when Unity's LogAssert was found, so ExpectLog and the others really check the log.</summary>
        public static bool LogAssertAvailable => logAssert.Value != null;

        /// <summary>Runs a block of assertions; reports all failures together where NUnit supports it.</summary>
        public static void Multiple(Action body)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            MethodInfo m = multiple.Value;
            if (m == null) { body(); return; }
            Delegate d = Delegate.CreateDelegate(m.GetParameters()[0].ParameterType, body.Target, body.Method);
            Call(m, null, d);
        }

        /// <summary>Records a warning without failing the test.</summary>
        public static void Warn(string message)
        {
            MethodInfo m = warn.Value;
            if (m == null) { Debug.LogWarning("[Test warning] " + message); return; }
            Call(m, null, message);
        }

        /// <summary>Declares that the next log of this type matching the pattern is expected (LogAssert.Expect).</summary>
        public static void ExpectLog(LogType type, Regex message)
        {
            Type t = logAssert.Value;
            MethodInfo m = t?.GetMethod("Expect", PublicStatic, null, new[] { typeof(LogType), typeof(Regex) }, null);
            if (m != null) Call(m, null, type, message);
        }

        /// <summary>Fails if any log arrived that was not expected (LogAssert.NoUnexpectedReceived).</summary>
        public static void NoUnexpectedLogs()
        {
            Type t = logAssert.Value;
            MethodInfo m = t?.GetMethod("NoUnexpectedReceived", PublicStatic, null, Type.EmptyTypes, null);
            if (m != null) Call(m, null);
        }

        /// <summary>When true, logged errors and exceptions do not fail the test (LogAssert.ignoreFailingMessages).</summary>
        public static bool IgnoreFailingMessages
        {
            get
            {
                PropertyInfo p = logAssert.Value?.GetProperty("ignoreFailingMessages", PublicStatic);
                return p != null && p.GetValue(null) is bool b && b;
            }
            set
            {
                PropertyInfo p = logAssert.Value?.GetProperty("ignoreFailingMessages", PublicStatic);
                if (p != null && p.CanWrite) p.SetValue(null, value);
            }
        }

        private static MethodInfo FindMultiple()
        {
            foreach (MethodInfo m in typeof(Assert).GetMethods(PublicStatic))
            {
                if (m.Name != "Multiple" || m.ReturnType != typeof(void)) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 1 || !typeof(Delegate).IsAssignableFrom(ps[0].ParameterType)) continue;
                MethodInfo invoke = ps[0].ParameterType.GetMethod("Invoke");
                if (invoke != null && invoke.ReturnType == typeof(void) && invoke.GetParameters().Length == 0) return m;
            }
            return null;
        }

        private static Type FindType(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t;
                try { t = a.GetType(fullName, false); }
                catch (Exception) { continue; }
                if (t != null) return t;
            }
            return null;
        }

        // Rethrows the real exception (an assertion failure stays an assertion failure, not a TargetInvocationException).
        private static void Call(MethodInfo m, object target, params object[] args)
        {
            try { m.Invoke(target, args); }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
        }
    }
}
#endif
