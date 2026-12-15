#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>The record layer of a link: how a message becomes secure records. One record is at most <see cref="LinkLimits.RecordMax"/> bytes of plaintext.</summary>
    public static class LinkRecordFormat
    {
        /// <summary><c>0x01 | body</c>: a whole message in one record.</summary>
        public const byte Single = 1;
        /// <summary><c>0x02 | msgId u32 | index u16 (0) | total u16 | payload</c>.</summary>
        public const byte First = 2;
        public const byte Middle = 3;
        public const byte Last = 4;

        public static byte[] SingleRecord(byte[] message)
        {
            var record = new byte[LinkLimits.SingleHeader + message.Length];
            record[0] = Single;
            Buffer.BlockCopy(message, 0, record, LinkLimits.SingleHeader, message.Length);
            return record;
        }

        public static byte[] ChunkRecord(byte kind, uint msgId, ushort index, ushort total, byte[] source, int offset, int count)
        {
            var record = new byte[LinkLimits.ChunkHeader + count];
            record[0] = kind;
            record[1] = (byte)(msgId >> 24);
            record[2] = (byte)(msgId >> 16);
            record[3] = (byte)(msgId >> 8);
            record[4] = (byte)msgId;
            record[5] = (byte)(index >> 8);
            record[6] = (byte)index;
            record[7] = (byte)(total >> 8);
            record[8] = (byte)total;
            Buffer.BlockCopy(source, offset, record, LinkLimits.ChunkHeader, count);
            return record;
        }
    }

    public enum EnqueueResult
    {
        Queued = 0,
        /// <summary>No message (null or empty) or a priority that does not exist.</summary>
        Invalid,
        /// <summary>Longer than <c>MaxMessageBytes</c>, or a <see cref="LinkPriority.Control"/> message that does not fit one record.</summary>
        TooLarge,
        /// <summary>The bounded send queue (bytes or messages) is full: a link whose queue overflows is closed by its owner.</summary>
        QueueFull,
        /// <summary>The link is closed (or draining): nothing more is accepted.</summary>
        Closed,
    }

    /// <summary>
    /// The sending half of the message layer (pure, no sockets). Messages are queued by priority class and handed out as RECORDS (plaintext, to be sealed one by one): a message that fits a record goes as <c>Single</c>, a bigger one
    /// as <c>First/Middle.../Last</c> chunks, and the chunks of messages of different classes are interleaved so that a higher class never waits for more than the record in progress.
    /// <para><b>Rules.</b> (1) Strict priority between classes; FIFO inside a class (a class has at most one message in flight: the one at its head). (2) <see cref="LinkPriority.Control"/> messages are single-record only, so the
    /// receiver's limit of <see cref="LinkLimits.MaxConcurrentReassemblies"/> (4) can never be reached: only Accept, Save, Login and Admin may be chunked. (3) The message ids of chunked messages increase by one.
    /// (4) The bytes of the messages that are in flight never exceed <c>2 x MaxMessageBytes</c> (the receiver's own bound): a chunked message that would exceed it waits for the ones in flight to finish, while the others keep flowing.
    /// (5) The queue is BOUNDED in bytes and messages; <see cref="LinkPriority.Control"/> may use a small extra reserve so that a full bulk queue cannot make a heartbeat fail. Over a bound <see cref="Enqueue"/> says
    /// <see cref="EnqueueResult.QueueFull"/> and the owner closes the link.</para>
    /// <para>The queued array is NOT copied: the caller hands its ownership over and must not change it. Thread-safe.</para>
    /// </summary>
    public sealed class LinkMessageSender
    {
        private sealed class Outgoing
        {
            public byte[] Message;
            public int Offset;
            public uint MsgId;
            public int Index;
            public int Total;
            public bool Started;
        }

        private const int Classes = 5;

        private readonly object gate = new object();
        private readonly Queue<Outgoing>[] queues = new Queue<Outgoing>[Classes];
        private readonly int maxMessageBytes;
        private readonly long maxQueuedBytes;
        private readonly int maxQueuedMessages;
        private readonly long controlReserveBytes;
        private readonly int controlReserveMessages;
        private long queuedBytes;
        private int queuedMessages;
        private long inFlightBytes;
        private int inFlight;
        private uint nextMsgId = 1;
        private bool closed;
        private bool draining;
        private long recordsOut;
        private long messagesOut;

        public LinkMessageSender(int maxMessageBytes, long maxQueuedBytes, int maxQueuedMessages, long controlReserveBytes = 0, int controlReserveMessages = 0)
        {
            if (maxMessageBytes < LinkLimits.MinMaxMessageBytes || maxMessageBytes > LinkLimits.CeilingMaxMessageBytes)
                throw new ArgumentOutOfRangeException(nameof(maxMessageBytes));
            if (maxQueuedBytes < maxMessageBytes)
                throw new ArgumentOutOfRangeException(nameof(maxQueuedBytes), "The queue must hold at least one largest message.");
            if (maxQueuedMessages < 1 || controlReserveBytes < 0 || controlReserveMessages < 0)
                throw new ArgumentOutOfRangeException(nameof(maxQueuedMessages));
            this.maxMessageBytes = maxMessageBytes;
            this.maxQueuedBytes = maxQueuedBytes;
            this.maxQueuedMessages = maxQueuedMessages;
            this.controlReserveBytes = controlReserveBytes;
            this.controlReserveMessages = controlReserveMessages;
            for (int i = 0; i < Classes; i++)
                queues[i] = new Queue<Outgoing>();
        }

        public long QueuedBytes
        {
            get
            {
                lock (gate)
                    return queuedBytes;
            }
        }

        public int QueuedMessages
        {
            get
            {
                lock (gate)
                    return queuedMessages;
            }
        }

        /// <summary>Messages that have started to leave as chunks and are not complete yet.</summary>
        public int InFlightMessages
        {
            get
            {
                lock (gate)
                    return inFlight;
            }
        }

        public long RecordsOut
        {
            get
            {
                lock (gate)
                    return recordsOut;
            }
        }

        public long MessagesOut
        {
            get
            {
                lock (gate)
                    return messagesOut;
            }
        }

        public bool IsClosed
        {
            get
            {
                lock (gate)
                    return closed;
            }
        }

        /// <summary>True once <see cref="BeginDrain"/> was called and everything queued has been handed out.</summary>
        public bool Drained
        {
            get
            {
                lock (gate)
                    return closed || (draining && queuedMessages == 0);
            }
        }

        public EnqueueResult Enqueue(byte[] message, LinkPriority priority)
        {
            int p = (int)priority;
            if (message == null || message.Length == 0 || p < 0 || p >= Classes)
                return EnqueueResult.Invalid;
            if (message.Length > maxMessageBytes)
                return EnqueueResult.TooLarge;
            if (priority == LinkPriority.Control && message.Length > LinkLimits.SingleCapacity)
                return EnqueueResult.TooLarge;
            lock (gate)
            {
                if (closed || draining)
                    return EnqueueResult.Closed;
                long capBytes = maxQueuedBytes;
                int capMessages = maxQueuedMessages;
                if (priority == LinkPriority.Control)
                {
                    capBytes += controlReserveBytes;
                    capMessages += controlReserveMessages;
                }
                if (queuedBytes + message.Length > capBytes || queuedMessages + 1 > capMessages)
                    return EnqueueResult.QueueFull;
                queues[p].Enqueue(new Outgoing { Message = message });
                queuedBytes += message.Length;
                queuedMessages++;
                Monitor.Pulse(gate);
            }
            return EnqueueResult.Queued;
        }

        /// <summary>Refuses new messages but keeps handing out what is queued (a graceful close: Shutdown goes out before the socket does).</summary>
        public void BeginDrain()
        {
            lock (gate)
            {
                draining = true;
                Monitor.PulseAll(gate);
            }
        }

        /// <summary>Drops everything that is queued (the memory is released) and refuses everything from now on. Wakes a writer that waits.</summary>
        public void Close()
        {
            lock (gate)
            {
                closed = true;
                for (int i = 0; i < Classes; i++)
                    queues[i].Clear();
                queuedBytes = 0;
                queuedMessages = 0;
                inFlightBytes = 0;
                inFlight = 0;
                Monitor.PulseAll(gate);
            }
        }

        /// <summary>The next record to seal, or null when nothing can be sent right now (empty, or only chunked messages that wait for the in-flight budget, which cannot happen without one in flight).</summary>
        public byte[] TryDequeue()
        {
            lock (gate)
                return closed ? null : DequeueLocked();
        }

        /// <summary>Waits up to <paramref name="waitMs"/> for a record (a writer thread polls with a short wait so that it can stop cooperatively). False on timeout or when closed.</summary>
        public bool TryDequeue(int waitMs, out byte[] record)
        {
            record = null;
            long start = Stopwatch.GetTimestamp();
            lock (gate)
            {
                while (true)
                {
                    if (closed)
                        return false;
                    record = DequeueLocked();
                    if (record != null)
                        return true;
                    if (waitMs <= 0 || (draining && queuedMessages == 0))
                        return false;
                    long elapsedMs = (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency;
                    long remaining = waitMs - elapsedMs;
                    if (remaining <= 0)
                        return false;
                    Monitor.Wait(gate, (int)Math.Min(remaining, int.MaxValue));
                }
            }
        }

        private byte[] DequeueLocked()
        {
            for (int p = 0; p < Classes; p++)
            {
                Queue<Outgoing> q = queues[p];
                if (q.Count == 0)
                    continue;
                Outgoing o = q.Peek();
                int length = o.Message.Length;
                if (!o.Started)
                {
                    if (length <= LinkLimits.SingleCapacity)
                    {
                        q.Dequeue();
                        queuedBytes -= length;
                        queuedMessages--;
                        recordsOut++;
                        messagesOut++;
                        return LinkRecordFormat.SingleRecord(o.Message);
                    }
                    if (inFlightBytes + length > 2L * maxMessageBytes)
                        continue; // the receiver would hold more than it allows: the messages in flight finish first (lower classes may be among them)
                    o.Started = true;
                    o.MsgId = nextMsgId++;
                    if (nextMsgId == 0)
                        nextMsgId = 1;
                    o.Total = LinkLimits.ChunksFor(length);
                    inFlightBytes += length;
                    inFlight++;
                }
                int n = Math.Min(LinkLimits.ChunkPayload, length - o.Offset);
                byte kind = o.Index == 0 ? LinkRecordFormat.First : o.Index == o.Total - 1 ? LinkRecordFormat.Last : LinkRecordFormat.Middle;
                byte[] record = LinkRecordFormat.ChunkRecord(kind, o.MsgId, (ushort)o.Index, (ushort)o.Total, o.Message, o.Offset, n);
                o.Offset += n;
                o.Index++;
                recordsOut++;
                if (o.Index == o.Total)
                {
                    q.Dequeue();
                    queuedBytes -= length;
                    queuedMessages--;
                    inFlightBytes -= length;
                    inFlight--;
                    messagesOut++;
                }
                return record;
            }
            return null;
        }
    }

    /// <summary>Why a record broke the rules of the receiving half. Every one of them closes the link.</summary>
    public enum ChunkViolation
    {
        None = 0,
        EmptyRecord,
        UnknownKind,
        EmptyMessage,
        SingleTooLarge,
        ShortChunk,
        ChunkTooLarge,
        FirstIndexNotZero,
        BadTotal,
        TotalTooLarge,
        TotalChanged,
        DuplicateMessageId,
        MessageIdNotIncreasing,
        UnknownMessageId,
        ChunkGap,
        ChunkDuplicate,
        BadChunkKind,
        ShortNonFinalChunk,
        TooManyReassemblies,
        ReassemblyBytes,
        MessageTooLarge,
        Faulted,
    }

    public enum ReceiveStatus
    {
        /// <summary>The record was a part of a message that is not complete.</summary>
        Partial = 0,
        /// <summary>A whole message is ready.</summary>
        Message,
        /// <summary>The record broke a rule: close the link.</summary>
        Violation,
    }

    /// <summary>
    /// The receiving half of the message layer: turns records back into messages and REFUSES anything that does not follow the rules, because every record comes from a peer that may be hostile (a node with a valid secret is
    /// authenticated, not trusted):
    /// <list type="bullet">
    /// <item>at most <see cref="LinkLimits.MaxConcurrentReassemblies"/> (4) messages in reassembly at once;</item>
    /// <item>the bytes held for unfinished messages never exceed <c>2 x MaxMessageBytes</c>, and no message exceeds <c>MaxMessageBytes</c>; memory grows only with bytes that actually ARRIVED (nothing is allocated for a promise);</item>
    /// <item>the chunks of a message arrive in order with no gap and no duplicate; every chunk but the last is exactly <see cref="LinkLimits.ChunkPayload"/> bytes, so the size follows from <c>total</c> and a LYING <c>total</c> is
    /// refused at the first chunk (too big) or by the last (not the last index); the <c>total</c> may not change mid-message;</item>
    /// <item>a message id that starts a message is new and larger than the one before (serial arithmetic), a chunk of an unknown message is an error.</item>
    /// </list>
    /// After the first violation the receiver is faulted and refuses everything. Single-threaded (the reader thread of the link). Never throws on hostile input: <see cref="Accept(byte[], out byte[], out ChunkViolation)"/> reports.
    /// </summary>
    public sealed class LinkMessageReceiver
    {
        private sealed class Reassembly
        {
            public uint Id;
            public int Total;
            public int NextIndex;
            public long Bytes;
            public long StartedMs;
            public readonly List<byte[]> Parts = new List<byte[]>();
        }

        private readonly int maxMessageBytes;
        private readonly long maxBufferedBytes;
        private readonly int maxTotal;
        private readonly Func<long> nowMs;
        private readonly List<Reassembly> open = new List<Reassembly>(LinkLimits.MaxConcurrentReassemblies);
        private long buffered;
        private uint lastFirstId;
        private bool faulted;
        private long messagesCompleted;
        private ChunkViolation fault;

        public LinkMessageReceiver(int maxMessageBytes, Func<long> nowMs = null)
        {
            if (maxMessageBytes < LinkLimits.MinMaxMessageBytes || maxMessageBytes > LinkLimits.CeilingMaxMessageBytes)
                throw new ArgumentOutOfRangeException(nameof(maxMessageBytes));
            this.maxMessageBytes = maxMessageBytes;
            maxBufferedBytes = 2L * maxMessageBytes;
            maxTotal = (int)Math.Min(ushort.MaxValue, ((long)maxMessageBytes - 1) / LinkLimits.ChunkPayload + 1); // (total - 1) * payload + 1 <= max
            this.nowMs = nowMs ?? MonotonicClock.Source;
        }

        /// <summary>Messages being reassembled.</summary>
        public int InFlight => open.Count;

        /// <summary>Bytes held for messages that are not complete.</summary>
        public long BufferedBytes => buffered;

        public long MessagesCompleted => messagesCompleted;

        public bool IsFaulted => faulted;

        public ChunkViolation Fault => fault;

        /// <summary>The age of the OLDEST unfinished message in milliseconds (0 when none): a message that never completes is a slow-drip attack and the link closes after a limit.</summary>
        public long OldestAgeMs()
        {
            if (open.Count == 0)
                return 0;
            long now = nowMs();
            long oldest = 0;
            for (int i = 0; i < open.Count; i++)
                oldest = Math.Max(oldest, now - open[i].StartedMs);
            return oldest;
        }

        /// <summary>Takes the next record. <paramref name="message"/> is set only when the status is <see cref="ReceiveStatus.Message"/>.</summary>
        public ReceiveStatus Accept(byte[] record, out byte[] message, out ChunkViolation violation)
        {
            message = null;
            violation = ChunkViolation.None;
            if (faulted)
            {
                violation = ChunkViolation.Faulted;
                return ReceiveStatus.Violation;
            }
            violation = Process(record, out message);
            if (violation != ChunkViolation.None)
            {
                faulted = true;
                fault = violation;
                message = null;
                Release();
                return ReceiveStatus.Violation;
            }
            return message != null ? ReceiveStatus.Message : ReceiveStatus.Partial;
        }

        /// <summary>Like <see cref="Accept(byte[], out byte[], out ChunkViolation)"/> but throws <see cref="ProtocolException"/> for a violation and returns null for a partial message.</summary>
        public byte[] Accept(byte[] record)
        {
            ReceiveStatus status = Accept(record, out byte[] message, out ChunkViolation violation);
            if (status == ReceiveStatus.Violation)
                throw new ProtocolException("Link message layer: " + violation);
            return message;
        }

        private void Release()
        {
            open.Clear();
            buffered = 0;
        }

        private ChunkViolation Process(byte[] record, out byte[] message)
        {
            message = null;
            if (record == null || record.Length == 0)
                return ChunkViolation.EmptyRecord;
            byte kind = record[0];
            if (kind == LinkRecordFormat.Single)
            {
                int n = record.Length - LinkLimits.SingleHeader;
                if (n < 1)
                    return ChunkViolation.EmptyMessage;
                if (n > LinkLimits.SingleCapacity)
                    return ChunkViolation.SingleTooLarge;
                message = new byte[n];
                Buffer.BlockCopy(record, LinkLimits.SingleHeader, message, 0, n);
                messagesCompleted++;
                return ChunkViolation.None;
            }
            if (kind != LinkRecordFormat.First && kind != LinkRecordFormat.Middle && kind != LinkRecordFormat.Last)
                return ChunkViolation.UnknownKind;
            if (record.Length < LinkLimits.ChunkHeader + 1)
                return ChunkViolation.ShortChunk;
            int payload = record.Length - LinkLimits.ChunkHeader;
            if (payload > LinkLimits.ChunkPayload)
                return ChunkViolation.ChunkTooLarge;
            uint id = ((uint)record[1] << 24) | ((uint)record[2] << 16) | ((uint)record[3] << 8) | record[4];
            int index = (record[5] << 8) | record[6];
            int total = (record[7] << 8) | record[8];

            if (kind == LinkRecordFormat.First)
            {
                if (index != 0)
                    return ChunkViolation.FirstIndexNotZero;
                if (total < 2)
                    return ChunkViolation.BadTotal;
                if (total > maxTotal)
                    return ChunkViolation.TotalTooLarge; // the smallest message with that many chunks is already over MaxMessageBytes: a lying total
                if (payload != LinkLimits.ChunkPayload)
                    return ChunkViolation.ShortNonFinalChunk;
                for (int i = 0; i < open.Count; i++)
                    if (open[i].Id == id)
                        return ChunkViolation.DuplicateMessageId;
                if (unchecked((int)(id - lastFirstId)) <= 0)
                    return ChunkViolation.MessageIdNotIncreasing;
                if (open.Count >= LinkLimits.MaxConcurrentReassemblies)
                    return ChunkViolation.TooManyReassemblies;
                if (buffered + payload > maxBufferedBytes)
                    return ChunkViolation.ReassemblyBytes;
                var r = new Reassembly { Id = id, Total = total, NextIndex = 1, Bytes = payload, StartedMs = nowMs() };
                r.Parts.Add(CopyPayload(record, payload));
                open.Add(r);
                buffered += payload;
                lastFirstId = id;
                return ChunkViolation.None;
            }

            Reassembly found = null;
            int at = -1;
            for (int i = 0; i < open.Count; i++)
                if (open[i].Id == id)
                {
                    found = open[i];
                    at = i;
                    break;
                }
            if (found == null)
                return ChunkViolation.UnknownMessageId;
            if (total != found.Total)
                return ChunkViolation.TotalChanged;
            if (index < found.NextIndex)
                return ChunkViolation.ChunkDuplicate;
            if (index > found.NextIndex)
                return ChunkViolation.ChunkGap;
            bool isLastIndex = index == found.Total - 1;
            if (isLastIndex != (kind == LinkRecordFormat.Last))
                return ChunkViolation.BadChunkKind;
            if (!isLastIndex && payload != LinkLimits.ChunkPayload)
                return ChunkViolation.ShortNonFinalChunk;
            if (found.Bytes + payload > maxMessageBytes)
                return ChunkViolation.MessageTooLarge;
            if (buffered + payload > maxBufferedBytes)
                return ChunkViolation.ReassemblyBytes;
            found.Parts.Add(CopyPayload(record, payload));
            found.Bytes += payload;
            found.NextIndex++;
            buffered += payload;
            if (!isLastIndex)
                return ChunkViolation.None;
            var whole = new byte[found.Bytes];
            int pos = 0;
            for (int i = 0; i < found.Parts.Count; i++)
            {
                byte[] part = found.Parts[i];
                Buffer.BlockCopy(part, 0, whole, pos, part.Length);
                pos += part.Length;
            }
            open.RemoveAt(at);
            buffered -= found.Bytes;
            message = whole;
            messagesCompleted++;
            return ChunkViolation.None;
        }

        private static byte[] CopyPayload(byte[] record, int payload)
        {
            var copy = new byte[payload];
            Buffer.BlockCopy(record, LinkLimits.ChunkHeader, copy, 0, payload);
            return copy;
        }
    }
}
#endif
