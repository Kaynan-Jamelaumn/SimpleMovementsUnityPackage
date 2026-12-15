namespace GameNet.AntiCheat
{
    // The closed set of things the game tells the anti-cheat engine. Every event is a readonly struct passed by reference (`in`), so reporting allocates nothing; each one is plain data with no behaviour.
    // Every event carries the SUBJECT it is about (see AntiCheatSubject) and, where it makes sense, the CONNECTION KEY of the connection it came from (node-monotonic, never reused; 0 = unknown): the
    // engine remembers the newest one per subject, because a kick needs a connection and a ban needs an account.
    // Numbers that come from a client or from another server are untrusted: NaN, infinity, negative amounts and absurd magnitudes are ignored (and counted), never stored.

    /// <summary>
    /// A request the server's validation refused (see <see cref="InvalidRequestTier"/> for the two confidence tiers). <see cref="ProtocolVersion"/> and <see cref="ContentVersion"/> are what the client
    /// announced in its (cleartext) hello: a client of another version is NEVER struck, whatever it sent, because after every patch honest clients send ids and enums the new server does not know.
    /// </summary>
    public readonly struct InvalidRequestEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.InvalidRequest;

        /// <param name="versionIndependent">True when the request is impossible whatever version the client is: NaN or infinity, a failed MAC, text longer than any client allows. Such a request is counted even when the client announced another
        /// version (the announced version is a field the attacker writes). An unknown id or enum value is version-DEPENDENT (false): a client of the previous version really does send those after a patch.</param>
        public InvalidRequestEvent(string subject, string rpcId, InvalidRequestTier tier, int protocolVersion, long contentVersion, long connKey = 0, bool versionIndependent = false)
        {
            VersionIndependent = versionIndependent;
            Subject = subject;
            RpcId = rpcId;
            Tier = tier;
            ProtocolVersion = protocolVersion;
            ContentVersion = contentVersion;
            ConnKey = connKey;
        }

        public string Subject { get; }
        /// <summary>The server-side name of the call ("inventory.move"). A constant of the handler, not text from the client.</summary>
        public string RpcId { get; }
        public InvalidRequestTier Tier { get; }
        public int ProtocolVersion { get; }
        public long ContentVersion { get; }
        public long ConnKey { get; }
        public bool VersionIndependent { get; }
    }

    /// <summary>
    /// One server tick of a player's movement input queue (server-authoritative movement: the client sends only intentions, one per tick). <see cref="Tick"/> is the SERVER tick number of the sample,
    /// <see cref="MovesConsumed"/> how many queued inputs the server consumed from this client during the ticks since the previous sample, <see cref="QueueDepth"/> how many are still waiting.
    /// A sample per tick per player is the finest cadence; one per second with the tick difference and the summed count works as well (the monitor works in tick differences).
    /// </summary>
    public readonly struct InputSampleEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.InputSample;

        public InputSampleEvent(string subject, long tick, int movesConsumed, int queueDepth, long connKey = 0)
        {
            Subject = subject;
            Tick = tick;
            MovesConsumed = movesConsumed;
            QueueDepth = queueDepth;
            ConnKey = connKey;
        }

        public string Subject { get; }
        public long Tick { get; }
        public int MovesConsumed { get; }
        public int QueueDepth { get; }
        public long ConnKey { get; }
    }

    /// <summary>
    /// What a client claimed when it asked the server to rewind the world for lag compensation. <see cref="ClaimedRewindMs"/> is the view age the client claims, BEFORE the server's clamp (a clamped
    /// value hides the abuse); <see cref="MeasuredRttMs"/> is the round trip the SERVER measured for that connection (never a client-supplied number). See <see cref="ViewClaimMonitor"/> for what an honest
    /// client's claim looks like and what the glue must report.
    /// </summary>
    public readonly struct ViewClaimEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.ViewClaim;

        public ViewClaimEvent(string subject, double claimedRewindMs, double measuredRttMs, long connKey = 0)
        {
            Subject = subject;
            ClaimedRewindMs = claimedRewindMs;
            MeasuredRttMs = measuredRttMs;
            ConnKey = connKey;
        }

        public string Subject { get; }
        public double ClaimedRewindMs { get; }
        public double MeasuredRttMs { get; }
        public long ConnKey { get; }
    }

    /// <summary>
    /// One MANUALLY aimed attack (do not report auto-targeted abilities: their hit rate is 100 percent by design). <see cref="AngularSpeed"/> is the aim's rotation speed in degrees per second over the
    /// last frame before the shot, <see cref="TargetDistance"/> in meters, <see cref="ReactionMs"/> the time from the target becoming a legal target to the shot (0 or less = unknown).
    /// </summary>
    public readonly struct AimSampleEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.AimSample;

        public AimSampleEvent(string subject, double angularSpeed, double targetDistance, bool hit, double reactionMs, long connKey = 0)
        {
            Subject = subject;
            AngularSpeed = angularSpeed;
            TargetDistance = targetDistance;
            Hit = hit;
            ReactionMs = reactionMs;
            ConnKey = connKey;
        }

        public string Subject { get; }
        public double AngularSpeed { get; }
        public double TargetDistance { get; }
        public bool Hit { get; }
        public double ReactionMs { get; }
        public long ConnKey { get; }
    }

    /// <summary>Currency or items came into existence for <see cref="Subject"/> (a loot drop, a quest reward, a vendor sale, a craft). Every creation path in the game must report its SOURCE tag.</summary>
    public readonly struct ValueCreatedEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.ValueCreated;

        public ValueCreatedEvent(string source, string kind, long amount, string subject)
        {
            Source = source;
            Kind = kind;
            Amount = amount;
            Subject = subject;
        }

        /// <summary>A short, fixed tag of the creation path ("loot.mob", "quest.reward"): from a closed set in the game's code.</summary>
        public string Source { get; }
        /// <summary>The currency or item id (a closed set, bounded by the game's content).</summary>
        public string Kind { get; }
        public long Amount { get; }
        public string Subject { get; }
    }

    /// <summary>The balance of <see cref="Kind"/> that <see cref="Subject"/> holds NOW (reported at a save, an autosave or a trade commit). Events that explain the change must be reported before it.</summary>
    public readonly struct ValueBalanceEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.ValueBalance;

        public ValueBalanceEvent(string subject, string kind, long value)
        {
            Subject = subject;
            Kind = kind;
            Value = value;
        }

        public string Subject { get; }
        public string Kind { get; }
        public long Value { get; }
    }

    /// <summary>Value moved from one subject to another (a trade side, a mail, a drop picked up by somebody else). Report it when it is committed, before the balances that include it.</summary>
    public readonly struct TransferEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.Transfer;

        public TransferEvent(string from, string to, string kind, long amount)
        {
            From = from;
            To = to;
            Kind = kind;
            Amount = amount;
        }

        public string From { get; }
        public string To { get; }
        public string Kind { get; }
        public long Amount { get; }
    }

    /// <summary>
    /// A completed login. <see cref="AddressKey"/> is the connection guard's address key (an address bucket): the engine keeps only a keyed hash of it and never writes it anywhere.
    /// <see cref="ConnKey"/> is how the engine learns which connection a subject is on: the detectors fed by balances and transfers carry no connection of their own, and a kick needs one.
    /// </summary>
    public readonly struct LoginEvent
    {
        public AntiCheatEventKind EventKind => AntiCheatEventKind.Login;

        public LoginEvent(string subject, string addressKey, long accountAgeSeconds, long connKey = 0)
        {
            Subject = subject;
            AddressKey = addressKey;
            AccountAgeSeconds = accountAgeSeconds;
            ConnKey = connKey;
        }

        public string Subject { get; }
        public string AddressKey { get; }
        public long AccountAgeSeconds { get; }
        public long ConnKey { get; }
    }

    /// <summary>
    /// What the game (and, at the hub, a node link) feeds events into. <see cref="AntiCheatEngine"/> implements it; so does the per-node adapter of the hub aggregator and so can a test recorder.
    /// Every call is cheap, thread-safe and never throws. The returned decision says what the engine did (it can be ignored).
    /// </summary>
    public interface IAntiCheatReporter
    {
        AntiCheatDecision Report(in InvalidRequestEvent e);
        AntiCheatDecision Report(in InputSampleEvent e);
        AntiCheatDecision Report(in ViewClaimEvent e);
        AntiCheatDecision Report(in AimSampleEvent e);
        AntiCheatDecision Report(in ValueCreatedEvent e);
        AntiCheatDecision Report(in ValueBalanceEvent e);
        AntiCheatDecision Report(in TransferEvent e);
        AntiCheatDecision Report(in LoginEvent e);
    }
}
