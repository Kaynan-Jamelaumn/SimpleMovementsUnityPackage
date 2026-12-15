#if SM_CLUSTER
using System;
using System.Net.Sockets;
using System.Threading;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>What a link offers to the layer above, on both ends (the hub's listener gets one per node, a node's agent holds one).</summary>
    public interface ILink
    {
        /// <summary>The hub-assigned node session id of this link (never reused in a hub process).</summary>
        ulong LinkId { get; }

        string NodeId { get; }

        /// <summary>True from the moment the Welcome was exchanged until the link starts closing.</summary>
        bool IsOpen { get; }

        /// <summary>
        /// Queues a message (its array is NOT copied: do not change it afterwards). Never blocks. When the bounded send queue is full the link is CLOSED (<see cref="LinkCloseReason.SendQueueFull"/>) and
        /// <see cref="EnqueueResult.QueueFull"/> is returned: a peer that does not read must not grow the sender's memory.
        /// </summary>
        EnqueueResult Send(byte[] message, LinkPriority priority);

        /// <summary>Closes the link now (the first reason wins). Safe from any thread and from inside a listener callback.</summary>
        void Close(LinkCloseReason reason);

        /// <summary>Stops accepting messages, sends what is queued (for at most <paramref name="flushMs"/>), then closes with <paramref name="reason"/>: the way a Shutdown message gets out before the socket goes.</summary>
        void CloseAfterFlush(LinkCloseReason reason, int flushMs);

        long QueuedBytes { get; }

        int QueuedMessages { get; }

        /// <summary>None while the link is open.</summary>
        LinkCloseReason CloseReason { get; }
    }

    internal enum IoRead
    {
        Frame,
        NoData,
        Closed,
        Failed,
        BadFrame,
    }

    internal enum IoWrite
    {
        Ok,
        Timeout,
        Failed,
        Aborted,
    }

    /// <summary>
    /// Socket I/O for one link, built for COOPERATIVE threads: the socket is non-blocking, every wait is a <see cref="Socket.Poll(int, SelectMode)"/> of at most one poll interval, so a thread can always notice its stop flag and its deadline
    /// (nothing relies on Close() to wake a blocked Accept or Receive: Mono does not reliably do that). Reads go through a <see cref="FrameAssembler"/> (the cap of the current state), bytes that belong to the next frame stay in a small buffer.
    /// </summary>
    internal sealed class LinkIo
    {
        private readonly Socket socket;
        private readonly byte[] rx = new byte[16 * 1024];
        private int rxOffset;
        private int rxCount;

        public LinkIo(Socket socket)
        {
            this.socket = socket;
            socket.Blocking = false;
            try
            {
                socket.NoDelay = true;
            }
            catch (Exception)
            {
                // best effort: latency only
            }
        }

        public Socket Socket => socket;

        /// <summary>Returns a complete frame, or says why not. Waits at most <paramref name="waitMs"/> for bytes.</summary>
        public IoRead ReadFrame(FrameAssembler assembler, int waitMs, out byte[] frame)
        {
            frame = null;
            if (rxCount > 0)
            {
                int used = assembler.Feed(rx, rxOffset, rxCount, out frame);
                rxOffset += used;
                rxCount -= used;
                if (assembler.Error != FrameError.None)
                    return IoRead.BadFrame;
                if (frame != null)
                    return IoRead.Frame;
            }
            try
            {
                if (!socket.Poll(Math.Max(0, waitMs) * 1000, SelectMode.SelectRead))
                    return IoRead.NoData;
                int n = socket.Receive(rx, 0, rx.Length, SocketFlags.None, out SocketError error);
                if (error == SocketError.WouldBlock || error == SocketError.Interrupted || error == SocketError.TryAgain)
                    return IoRead.NoData;
                if (error != SocketError.Success)
                    return error == SocketError.ConnectionReset || error == SocketError.ConnectionAborted || error == SocketError.Shutdown ? IoRead.Closed : IoRead.Failed;
                if (n <= 0)
                    return IoRead.Closed;
                rxOffset = 0;
                rxCount = n;
            }
            catch (SocketException)
            {
                return IoRead.Failed;
            }
            catch (ObjectDisposedException)
            {
                return IoRead.Failed;
            }
            int consumed = assembler.Feed(rx, rxOffset, rxCount, out frame);
            rxOffset += consumed;
            rxCount -= consumed;
            if (assembler.Error != FrameError.None)
                return IoRead.BadFrame;
            return frame != null ? IoRead.Frame : IoRead.NoData;
        }

        /// <summary>Writes all of <paramref name="data"/>, waiting for buffer space in poll-sized steps; gives up after <paramref name="timeoutMs"/> in all, or when <paramref name="aborted"/> says so.</summary>
        public IoWrite WriteAll(byte[] data, int timeoutMs, int pollMs, Func<bool> aborted)
        {
            int offset = 0;
            long start = MonotonicClock.NowMs();
            try
            {
                while (offset < data.Length)
                {
                    if (aborted != null && aborted())
                        return IoWrite.Aborted;
                    int n = socket.Send(data, offset, data.Length - offset, SocketFlags.None, out SocketError error);
                    if (error == SocketError.Success)
                    {
                        if (n > 0)
                        {
                            offset += n;
                            continue;
                        }
                    }
                    else if (error != SocketError.WouldBlock && error != SocketError.Interrupted && error != SocketError.TryAgain && error != SocketError.NoBufferSpaceAvailable)
                        return IoWrite.Failed;
                    long waited = MonotonicClock.NowMs() - start;
                    if (waited >= timeoutMs)
                        return IoWrite.Timeout;
                    socket.Poll((int)Math.Min(pollMs, timeoutMs - waited) * 1000, SelectMode.SelectWrite);
                }
                return IoWrite.Ok;
            }
            catch (SocketException)
            {
                return IoWrite.Failed;
            }
            catch (ObjectDisposedException)
            {
                return IoWrite.Failed;
            }
        }

        /// <summary>
        /// Closes politely so that the peer can still read what was just written (a Reject): stop sending, read and discard for a moment (at most <paramref name="maxMs"/> and a few KiB), then close. An immediate close with unread data
        /// in our receive buffer would send a reset that can destroy the peer's copy of the last message.
        /// </summary>
        public void LingerClose(int maxMs, int pollMs)
        {
            try
            {
                socket.Shutdown(SocketShutdown.Send);
                long start = MonotonicClock.NowMs();
                int drained = 0;
                var scratch = new byte[1024];
                while (MonotonicClock.NowMs() - start < maxMs && drained < 4096)
                {
                    if (!socket.Poll(Math.Min(pollMs, 20) * 1000, SelectMode.SelectRead))
                        continue;
                    int n = socket.Receive(scratch, 0, scratch.Length, SocketFlags.None, out SocketError error);
                    if (n <= 0 && error != SocketError.WouldBlock && error != SocketError.Interrupted)
                        break;
                    if (n > 0)
                        drained += n;
                }
            }
            catch (Exception)
            {
                // the peer is gone: nothing to be polite to
            }
            CloseNow();
        }

        /// <summary>
        /// The GRACEFUL end of a link whose last bytes must arrive (a Shutdown): stop sending (the FIN follows everything the kernel still holds, in order), read and discard what the peer sends until it closes its end or
        /// <paramref name="maxMs"/> pass, then close. Unlike <see cref="CloseNow"/> it never resets the connection while data is in flight; unlike <see cref="LingerClose"/> it waits for the peer, not for a few KiB.
        /// The wait is bounded and cooperative (short polls), and what the peer sends meanwhile is discarded unread beyond a cap.
        /// </summary>
        public void GracefulClose(int maxMs, int pollMs)
        {
            try
            {
                socket.Shutdown(SocketShutdown.Send);
                long start = MonotonicClock.NowMs();
                long discarded = 0;
                var scratch = new byte[4096];
                while (MonotonicClock.NowMs() - start < maxMs && discarded < (1L << 20))
                {
                    if (!socket.Poll(Math.Max(1, Math.Min(pollMs, 50)) * 1000, SelectMode.SelectRead))
                        continue;
                    int n = socket.Receive(scratch, 0, scratch.Length, SocketFlags.None, out SocketError error);
                    if (n <= 0 && error != SocketError.WouldBlock && error != SocketError.Interrupted)
                        break; // the peer closed (or the connection is gone): everything we sent was delivered or can no longer be
                    if (n > 0)
                        discarded += n;
                }
            }
            catch (Exception)
            {
                // the peer is gone: nothing to be polite to
            }
            try
            {
                socket.Close();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>Closes the socket (abortively: no lingering state, the descriptor is released at once).</summary>
        public void CloseNow()
        {
            try
            {
                socket.Close(0);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>A token bucket for ONE thread (the reader of a link): records per second, no locking.</summary>
    internal sealed class RecordRateLimiter
    {
        private readonly double capacity;
        private readonly double perMs;
        private double tokens;
        private long last;

        public RecordRateLimiter(int perSecond, long nowMs)
        {
            capacity = 2.0 * perSecond;
            perMs = perSecond / 1000.0;
            tokens = capacity;
            last = nowMs;
        }

        public bool TryTake(long nowMs)
        {
            if (nowMs > last)
            {
                tokens = Math.Min(capacity, tokens + (nowMs - last) * perMs);
                last = nowMs;
            }
            if (tokens < 1.0)
                return false;
            tokens -= 1.0;
            return true;
        }
    }

    /// <summary>
    /// What an authenticated link has in common on both ends: the secure session, the send queue and its WRITER thread, the receiver, the close state, and the authenticated READ LOOP that the calling thread runs.
    /// <para><b>Threads.</b> The reader runs on the thread of whoever calls <see cref="RunReader"/> (the link's own thread on the hub, a dedicated thread on the node); the writer is started by <see cref="StartWriter"/>. After the writer
    /// started it is the ONLY thread that seals records (so counters leave in order). <b>Closing.</b> <see cref="TryClose"/> records the FIRST reason, flags both threads and wakes the writer; each notices within a poll interval and
    /// exits; the owner then calls <see cref="Teardown"/> to join the writer and release the socket and the session. Nothing is aborted or interrupted.</para>
    /// </summary>
    internal sealed class LinkCore
    {
        private readonly SecureTcpOptions options;
        private readonly int pollMs;
        private int closeReason;
        private volatile bool closing;
        private volatile bool flushing;
        private volatile bool drainedBeforeClose;
        private long flushDeadlineMs;
        private int flushReason;
        private Thread writer;
        private long recordsIn;
        private long messagesIn;

        public LinkCore(SecureTcpOptions options, LinkIo io, SecureSession session, int maxMessageBytes, int idleTimeoutMs, Func<long> nowMs = null)
        {
            this.options = options;
            pollMs = options.PollIntervalMs;
            Io = io;
            Session = session;
            IdleTimeoutMs = idleTimeoutMs;
            NowMs = nowMs ?? MonotonicClock.Source;
            Sender = new LinkMessageSender(maxMessageBytes, options.MaxSendQueueBytes, options.MaxSendQueueMessages, options.ControlReserveBytes, options.ControlReserveMessages);
            Receiver = new LinkMessageReceiver(maxMessageBytes, NowMs);
        }

        public LinkIo Io { get; }
        public SecureSession Session { get; }
        public LinkMessageSender Sender { get; }
        public LinkMessageReceiver Receiver { get; }
        /// <summary>The idle limit (0 = none). Set once, before the reader starts, when the hub's announced heartbeat period is known.</summary>
        public int IdleTimeoutMs { get; internal set; }
        public Func<long> NowMs { get; }

        public bool IsClosing => closing;

        public LinkCloseReason Reason => (LinkCloseReason)Volatile.Read(ref closeReason);

        public long RecordsIn => Interlocked.Read(ref recordsIn);

        public long MessagesIn => Interlocked.Read(ref messagesIn);

        /// <summary>The first caller's reason is kept; later calls change nothing. Returns true for the first.</summary>
        public bool TryClose(LinkCloseReason reason)
        {
            if (reason == LinkCloseReason.None)
                reason = LinkCloseReason.Application;
            bool first = Interlocked.CompareExchange(ref closeReason, (int)reason, 0) == 0;
            closing = true;
            Sender.Close();
            return first;
        }

        public EnqueueResult Send(byte[] message, LinkPriority priority)
        {
            if (closing || flushing)
                return EnqueueResult.Closed;
            EnqueueResult result = Sender.Enqueue(message, priority);
            if (result == EnqueueResult.QueueFull)
                TryClose(LinkCloseReason.SendQueueFull);
            return result;
        }

        public void CloseAfterFlush(LinkCloseReason reason, int flushMs)
        {
            if (closing)
                return;
            Interlocked.CompareExchange(ref flushReason, (int)(reason == LinkCloseReason.None ? LinkCloseReason.Application : reason), 0);
            Interlocked.Exchange(ref flushDeadlineMs, NowMs() + Math.Max(0, flushMs));
            flushing = true;
            Sender.BeginDrain();
        }

        public void StartWriter(string name, Action threadStarted = null, Action threadExited = null)
        {
            writer = new Thread(() => WriterLoop(threadStarted, threadExited), 1024 * 1024) { IsBackground = true, Name = name };
            writer.Start();
        }

        private void WriterLoop(Action threadStarted, Action threadExited)
        {
            threadStarted?.Invoke();
            try
            {
                while (!closing)
                {
                    if (!Sender.TryDequeue(pollMs, out byte[] record))
                    {
                        if (flushing && (Sender.Drained || NowMs() >= Interlocked.Read(ref flushDeadlineMs)))
                        {
                            drainedBeforeClose = Sender.Drained;
                            TryClose((LinkCloseReason)Volatile.Read(ref flushReason));
                        }
                        continue;
                    }
                    byte[] wire;
                    try
                    {
                        wire = Framing.Wrap(Session.Seal(record));
                    }
                    catch (Exception)
                    {
                        TryClose(LinkCloseReason.ChannelFailure);
                        break;
                    }
                    IoWrite status = Io.WriteAll(wire, options.WriteTimeoutMs, pollMs, () => closing);
                    if (status == IoWrite.Timeout)
                        TryClose(LinkCloseReason.WriteTimeout);
                    else if (status == IoWrite.Failed)
                        TryClose(LinkCloseReason.WriteFailed);
                    if (flushing && Sender.Drained)
                    {
                        drainedBeforeClose = true;
                        TryClose((LinkCloseReason)Volatile.Read(ref flushReason));
                    }
                }
            }
            catch (Exception)
            {
                TryClose(LinkCloseReason.WriteFailed);
            }
            finally
            {
                threadExited?.Invoke();
            }
        }

        /// <summary>
        /// The authenticated read loop, run by the calling thread until the link closes. <paramref name="assembler"/> is the one the handshake used (its cap is set to one sealed record here). <paramref name="deliver"/> gets every complete
        /// message; an exception from it closes the link (<see cref="LinkCloseReason.ListenerFault"/>). <paramref name="check"/> is asked after every record and every idle poll for a reason to close (a revocation) or None.
        /// </summary>
        public void RunReader(FrameAssembler assembler, Action<byte[]> deliver, Func<LinkCloseReason> check, Action<Exception> onFault)
        {
            assembler.MaxBody = LinkLimits.AuthenticatedFrameMax;
            RecordRateLimiter limiter = options.MaxRecordsPerSecond > 0 ? new RecordRateLimiter(options.MaxRecordsPerSecond, NowMs()) : null;
            long lastRecord = NowMs();
            while (!closing)
            {
                IoRead status = Io.ReadFrame(assembler, pollMs, out byte[] frame);
                long now = NowMs();
                switch (status)
                {
                    case IoRead.Frame:
                        lastRecord = now;
                        Interlocked.Increment(ref recordsIn);
                        if (limiter != null && !limiter.TryTake(now))
                        {
                            TryClose(LinkCloseReason.RateLimit);
                            break;
                        }
                        if (!Session.TryOpen(frame, null, out byte[] plain))
                        {
                            TryClose(LinkCloseReason.ChannelFailure);
                            break;
                        }
                        ReceiveStatus received = Receiver.Accept(plain, out byte[] message, out ChunkViolation violation);
                        if (received == ReceiveStatus.Violation)
                        {
                            TryClose(LinkCloseReason.ReassemblyViolation);
                            break;
                        }
                        if (received == ReceiveStatus.Message)
                        {
                            Interlocked.Increment(ref messagesIn);
                            try
                            {
                                deliver(message);
                            }
                            catch (Exception e)
                            {
                                onFault?.Invoke(e);
                                TryClose(LinkCloseReason.ListenerFault);
                            }
                        }
                        break;
                    case IoRead.Closed:
                        TryClose(LinkCloseReason.PeerClosed);
                        break;
                    case IoRead.BadFrame:
                        TryClose(LinkCloseReason.BadFrame);
                        break;
                    case IoRead.Failed:
                        TryClose(LinkCloseReason.ReadFailed);
                        break;
                }
                if (closing)
                    break;
                if (IdleTimeoutMs > 0 && now - lastRecord > IdleTimeoutMs)
                {
                    TryClose(LinkCloseReason.IdleTimeout);
                    break;
                }
                if (Receiver.InFlight > 0 && Receiver.OldestAgeMs() > options.ReassemblyTimeoutMs)
                {
                    TryClose(LinkCloseReason.ReassemblyTimeout);
                    break;
                }
                if (flushing && now >= Interlocked.Read(ref flushDeadlineMs))
                {
                    TryClose((LinkCloseReason)Volatile.Read(ref flushReason));
                    break;
                }
                if (check != null)
                {
                    LinkCloseReason reason;
                    try
                    {
                        reason = check();
                    }
                    catch (Exception)
                    {
                        reason = LinkCloseReason.ListenerFault;
                    }
                    if (reason != LinkCloseReason.None)
                    {
                        TryClose(reason);
                        break;
                    }
                }
            }
        }

        /// <summary>Waits for the writer (it notices the close within a poll interval), then releases the socket and the session. Call once, after the read loop ended.</summary>
        public void Teardown(int joinMs)
        {
            TryClose(LinkCloseReason.Application);
            Thread w = writer;
            if (w != null && w != Thread.CurrentThread)
                w.Join(joinMs);
            LinkCloseReason reason = Reason;
            if (drainedBeforeClose && options.GracefulCloseMs > 0)
                Io.GracefulClose(options.GracefulCloseMs, pollMs); // everything queued was handed to the kernel: let the peer read it (a Shutdown must arrive)
            else if (options.GracefulCloseMs > 0 && (reason == LinkCloseReason.Revoked || reason == LinkCloseReason.HubStopping || reason == LinkCloseReason.Drain || reason == LinkCloseReason.Maintenance || reason == LinkCloseReason.Fenced))
                Io.GracefulClose(Math.Min(options.GracefulCloseMs, 250), pollMs); // an orderly end decided by the hub: a FIN, not a reset (a short wait: nothing of ours is queued)
            else
                Io.CloseNow();
            Session.Dispose();
        }

        public bool WriterAlive => writer != null && writer.IsAlive;
    }
}
#endif
