using System;

namespace GameNet.Telemetry
{
    /// <summary>
    /// A worker with its own thread(s) that can be asked to stop. <see cref="Stop"/> signals the threads and waits for them for a bounded time (a thread that does not leave is abandoned, never aborted: no <c>Thread.Abort</c>, which Unity/IL2CPP
    /// does not support); it is safe to call twice and from any thread but the worker's own. <see cref="IDisposable.Dispose"/> does the same.
    /// </summary>
    public interface IStoppable : IDisposable
    {
        /// <summary>True when every thread of the worker has left within the timeout.</summary>
        bool Stop();
    }
}
