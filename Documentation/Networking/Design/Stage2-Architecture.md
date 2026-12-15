> **Status of this document (read first).** The Stage 2 architecture: the decisions the code was built from (threat model, cluster shape, persistence v2, security tier). It was written while Stage 2 was being built and is kept because it explains **why** the code is the way it is.
> **Where it disagrees with the code, the code wins**. Parts were refined during the build (for example the max-players limit of section O2, the EnterResult of section F, T_dead in section J and the pre-authentication timeout in section C1 of the spec): follow the wire document and the code for those.
> What exists today, and what does not, is on page 17 (`17-Stage2-Status-and-Recommendation.md`). Mentions of `Tools~/Hub/Hub.csproj`, the hub console program, the account front, the run orchestrator and `Networking/Runtime/Cluster` describe things that are **not in this delivery yet**.

---

# Stage 2 design, v2 (integrator's freeze after the five-critic review)

Status: this REPLACES the first design draft (not part of this delivery) for everything it contradicts. The decisions come from a design review of the Stage 2 plan (the CH01 to CH52 list: page 17 says where each one stands) and from reading the code. Where this file and the code disagree about something ALREADY BUILT
(Security, Accounts, Persistence Stage 1), the code wins and this file is wrong: say so and fix this file.

## 0. Scope, verification levels, layout

Slices (each is shippable and gated; adversarial verification runs at every gate, not once at the end):

| Slice | Content | Status |
|---|---|---|
| R1a | Security + Accounts hardening (pure C#) | built; Security v2 workflow adds address identity, guard v2, hello v2, auth workers, per-account budgets |
| R1b | Persistence hardening (schema v2 + migration, Parked redirect, serial executor, effect-after-ack, history/SectionPolicy, ground items, injuries/runes sections) | next |
| R1c | Unity single-process secure slice (blind-relay NetLogin, NetRpcGuard on every [ServerRpc], carrier limits, self checks, docs) | mostly built |
| R2 | Hub + ONE node (secure TCP node link, node auth, DatabaseService, RemoteCharacterDatabase, remote gateway, NodeAgent, Tools~/Hub console app, simulation) | after R1b |
| R3 | City and dungeon hosts as separate processes (redeem state machine, run allocation, takeover, staging scene, client redirect) | after R2 |
| R4 | Operate and measure (telemetry/SLO, clamp-only governor, LoadSim, backup/restore drill, deploy kit, docs, final recommendation) | after R3 |
| R5 | Anti-cheat in Shadow mode (needs the hub AntiCheatService) | after R3 |

CUT or DEFERRED (reasons in section 9): production process spawning by the hub, zone servers beyond the pure plan math, auto-raising capacity governor, hello cookie/hashcash puzzles
(already being built: kept only if verification finds no harm), EncryptedTransport/step-up MAC, liveness-bound leases, Unity-hosted hub, hub HA, anti-cheat z-scores and automatic permanent bans.

Verification levels used everywhere (docs, reports, the final recommendation): **V1** container-tested pure C# (NUnit, real sockets, PostgreSQL 16, fuzz, mutation, simulation);
**V2** Unity-side code type-checked against the .NET Standard 2.1 profile with stand-in stubs, never run; **V3** design/doc only. Measured numbers so far: X25519 ~0.8 ms, PBKDF2-600k ~350 ms
(4 shared vCPU, .NET 8 JIT; Mono/IL2CPP unmeasured). Every other number is a PLACEHOLDER and says so.

Layout and compile gates (the user's Unity project compiles everything under Networking/ into Assembly-CSharp, no asmdefs):
- `Networking/Core/{Diagnostics,Security,Accounts,Persistence}` always compiled (pure C#, container tested). `Networking/Core/Persistence/Game` and `Networking/Runtime` are Unity code.
- `Networking/Core/Cluster/**` (node side: HubClient, NodeAgent, RemoteCharacterDatabase, codecs, TimingBudget) and every Unity cluster glue file are wrapped in `#if SM_CLUSTER` (first and last line).
  `SM_CLUSTER` is NOT defined in Unity by default; it IS defined in the container tests and in `Tools~/Hub`. Recovery if a Unity compile error appears after importing: remove it.
- Hub-only code (HubServer host, Orchestrator, Placement, CapacityGovernor, LoadSim, console entry points) lives under `Tools~/Hub` (net8.0; Unity ignores folders ending in `~`), compiled from
  `Networking/Core/**` with `Game/` excluded, tests beside it. Hub is NEVER run inside Unity (the player refuses `-role hub`).
- Always-compiled but opt-in by settings: Telemetry registry + sinks, anti-cheat engine (Off without an asset, Shadow with one), SelfChecks, NetRpcGuard.
- No asset and no flag = Stage 1 behaviour (single process). A quick local run in the editor needs zero setup (Host + dev login + auto-created dev identity).

## 1. Threat model, stated honestly

Protected: passwords (never visible to game servers, relays, logs, sniffers; stored as PBKDF2-600k wrapped with a server-side pepper); account/cluster traffic (secure channel, mutual proof for nodes);
database credentials (only the hub holds them in cluster mode); resource exhaustion of the pre-login surface (guards, budgets, dedicated auth workers); every client-callable server call (NetRpcGuard);
committed character state (leases, epochs, CAS, fencing, history).
NOT protected this stage: the live gameplay flow after login is only as protected as the transport. Plain UDP lets an on-path attacker read or inject messages for a connected player.
Control: a production dedicated server REFUSES to start on a non-loopback bind unless the operator declares an encrypting transport/relay/VPN (SecuritySettings.transportIsEncrypted) or passes `-allowunencryptedtransport`.
A node (game server) is assumed compromisable: it can misbehave for the characters it legitimately leases (bounded by grants, SectionPolicy, history, alarms) but cannot read passwords, DB credentials,
other characters, or mint accounts. A compromised hub or database is out of scope (it holds everything).

## 2. Security tier (built; see the code, not this section, for details)

Secure channel `SMS1_NK_25519_AES256CBC-HMACSHA256_SHA256` (Noise NK shape, managed X25519, HKDF-SHA256, AES-256-CBC + HMAC encrypt-then-MAC, counter-derived IVs, 3 derived keys, strict counters, any failure closes).
Client trust = pinned LOGICAL hub keys (smpub1:); TOFU only when nothing is pinned AND the build allows it; a failed pinned handshake is terminal (no key query fallback); the key query (0x00) exists only on a host's own gateway.
MaxPlaintext = 8 KiB (Fish-Net's client packet cap is 20,480 B: frames must stay under half of it); hello carries a CLEARTEXT version byte so wrong-version peers cost no DH.
Account protocol over the channel (ops Login/Register/DevLogin/List/Create/Delete/Enter/Leave/ChangePassword/Logout/Ping/Redeem; replies ServerInfo/LoginResult/Characters/EnterResult/Redirect/Notice/Kick/Pong/PasswordChanged/RedeemResult),
per-state op whitelist, per-op min intervals, fractional strikes, busy answers never kick.
AccountSessionHandler lives wherever the account service lives: in the game process (single-process, LocalAccountGateway) or in the hub (remote gateway). The relay only moves opaque frames.
Auth plane isolation: hashing/handshakes run on a small FIXED set of dedicated BelowNormal threads with a bounded queue that rejects when full; never the ThreadPool; the control plane (heartbeats, saves, leases) never shares them.
Address identity: AddressKey (IPv4 /32, IPv6 /64, unmapped, unknown = one shared strict key, never exempt except IsLocalClient); strikes/bans only for PROVEN addresses (a finished handshake) and never for shared addresses.
Deployment policy (pure `DeploymentPolicy`): production = any dedicated/headless run; refuses to start unless accounts, pepper, server key, no dev logins, declared encrypted transport (or explicit flags); the editor and a dev build started with `-allowinsecuredev` keep conveniences, all listed in the log.
NetRpcGuard: every `[ServerRpc]` starts with `if (!NetRpcGuard.Enter(conn, Rpc)) return;` (login required, payload cap, per-call token bucket, sustained-excess strikes, LRU-bounded state, Shadow/Report-Only mode for calibration); enforced by `Tools~/rpc_lint.py`, a C# source scanner test and an editor build step.
SelfTest (known-answer crypto vectors + timings on the real runtime) and SelfChecks (setup problems with remedies) run at server start and before the client login screen; failure = refuse to log in / exit code 2.

## 3. Persistence v2 contracts (R1b)

3.1 Interfaces. `ICharacterDatabase : INodeDatabase, IAccountDatabase` (providers and test doubles unchanged).
- `INodeDatabase` = what a game server (and the hub on its behalf) may call: AcquireLease, RenewLease, Save, SaveMany, BeginTransfer, AcceptTransfer, AbortTransfer, Release, GetCharacter(restricted), Audit(restricted). No RegisterHost, no accounts.
- `IAccountDatabase` = accounts, devices/resume tokens, bans, ListCharacters, Create/DeleteCharacter, FindCharacterByName, purge/maintenance.
- `SessionManager` takes `INodeDatabase` plus a host identity `{serverId, generation, incarnation}` handed to it (it no longer registers itself in cluster mode; in single-process mode a thin local registrar still does).
3.2 Time authority. Only the hub's clock decides lease, ticket and grant liveness. The wire carries DURATIONS, never timestamps. `DatabaseService` ignores any `nowMs/ttlMs/ticketTtlMs` a node supplies and uses `HubClock` (wall time anchored once + Stopwatch; never steps;
last_seen persisted every ~10 s in sm_meta; refuse to start if the wall clock is behind it beyond a tolerance). Providers keep their `nowMs` parameters (tests use virtual clocks). Node side: `IMonotonicClock` (Stopwatch) for ConfirmedMs, LastSaveMs, renew/retry intervals, parked-transfer deadlines; ConfirmedMs is stamped with the monotonic time captured BEFORE the request is sent.
3.3 Host identity. The hub assigns generations inside node authentication (Hello{nodeId, incarnationId (random 128-bit per process), claimedGeneration}): claimed==0 -> generation+1, store incarnation, void the old incarnation's leases; claimed==stored AND same incarnation -> silent resume (link flaps and hub restarts change nothing);
claimed<stored or incarnation mismatch -> StaleIncarnation: refuse + Shutdown{fenced}; the process freezes players, kicks, EXITS (never re-registers in place). Tickets carry ToGeneration (+ xfer_to_generation); AcceptTransfer requires dest.Generation == ToGeneration; BeginTransfer takes the destination HostRef from the hub registry, not from the node.
3.4 Redirect saga (hub is the coordinator). Persisted in the transfer row: `xfer_state Begun|Delivered|Redeemed|Accepted|Aborted`, `xfer_secret_hash`, `xfer_to_generation`, redeemed-by (channel binding, node incarnation, connSeq). The hub generates the secret (nodes never see it); redemption is ONE DB transaction (existence, TTL, ToServer/ToGeneration, hash compare in constant time, state transition) and is bound to the secure session (ChannelBinding): a valid secret from a different channel after Redeemed is refused and audited (`redirect.replay`).
`SessionManager.Parked`: `Close()` on a session that is InTransit with an outstanding redirect does NOT abort or release; it records the transferId and a node-monotonic deadline, final state = the Begin set. The hub resolves: `TransferResolved{transferId, Accepted|Aborted|Expired}` -> source Detach (accepted) or AbortTransfer+Release; the source aborts on its own only at ticket expiry + grace. Redirect transfers use a short TTL (~20 s). From the Begin commit to despawn the source player is inert.
3.5 Effect-after-ack. No consequence outside the character record (another record, ground item, vendor stock, chest, corpse, mail) is released before the commit that removed the value from its source record is acknowledged. `ValueMoveGuard` beside `TradeGuard`; `NotifyTrade` returns bool (false: revert, do not announce); drops/deposits cancel on any non-Ok outcome; autosave stays asynchronous.
Ground items: drop = remove-from-inventory COMMIT first, then spawn (a crash loses the item and leaves an audit row; it can never duplicate); pickup = reserve world item, inventory-add COMMIT, then destroy.
3.6 Serial executor per LiveCharacter (mailbox drained run-to-completion by a shared pool): every mutation and every DB call for a character runs inside its cell; Save is a coalescing slot; barrier jobs (BeginTransfer, Close, Settle) queue behind it; no pure module calls back into Unity on a thread it owns: events are queued and raised from `Pump()` on the main thread (SessionLost, log, save completion).
3.5a What the code does beyond the text above (P2, built and tested; the code wins where they differ).
- Escrow: while a value move's outcome is unknown, no capture of the game may be written (Save/BeginTransfer/another move are refused with Unavailable; a Close writes nothing from its capture and releases the character as last stored), until the session layer has settled the move AND the caller's release/revert has run (both raised from Pump). Without this an autosave of the post-move memory could duplicate a pickup.
- `ValueMoveEnd`: Stored = release; NotStored = revert; Unknowable (the character was taken and written since) = the caller takes the safe direction of its kind (a drop does not spawn, a pickup consumes the reservation): never a duplicate, at worst a loss. A value move that is found not stored is never sent again.
- A grant that may be a REPLAY (a repeated Accept or Abort returns the same grant without extending its lease) is proven by a RenewLease right after it; the new session is doubtful until that renewal is answered. A write adopted after a lost answer confirms from when it was SENT, never from when it was found.
- An unanswered BeginTransfer makes the session doubtful (the player freezes) until it is reconciled; an unanswered AbortTransfer is looked up (held by this host under a newer epoch, no hand-off pending) before it is repeated; an unanswered Release that turns out stored ends the session as Closed, not Lost.
- Same-process re-acquire (E7) needs no provider change: the session manager remembers an unanswered AcquireLease and, on the retry's Held, takes back a lease whose host is exactly this process and realm (token = character, host, the lease's epoch; one RenewLease proves it).

3.7 Exactly-once node-hub RPC: every request carries (incarnation, requestId, relative deadline); the hub drops expired requests before executing, runs one in-order lane per character, keeps `Dedupe[(incarnation, requestId)] -> result` until acked (`ackedUpTo`) or 2 x lease TTL; on timeout the node sends `ResolveRequest(id)` and the hub answers Executed(result) | NotExecuted (tombstoned) | InFlight; a closed or superseded link has its queued-not-started requests discarded and tombstoned BEFORE the new link is served. `Conflict` triggers an immediate reconcile read: adopt the version if row.LastNonce is one of the session's last 8 nonces; if the lease is still ours and the version is unexplained = two-writer corruption: MarkLost + alarm, never loop.
`DbStatus.Throttled/Denied` are non-terminal statuses (retry/backoff, never "lost").
3.8 Schema v2 (expand-only, applied only by an explicit `migrate` verb that first takes a backup; server start only checks: older -> refuse "run migrate", newer -> refuse):
sm_meta(schema_version, db_instance_id, pepper_check, min_scheme, last_seen_ms, hub_epoch); sm_hosts + incarnation; characters + xfer_secret_hash, xfer_state, xfer_to_generation, redeemed_by_*; sm_runs(run_id, host_id, host_generation, state, members, expires, attempts); sm_nodes(node_id, role, serial, advertise_host, advertise_port, secret_version, revoked); sm_character_history(character_id, version, at_ms, server_id, epoch, reason, sections_gz) written in the same transaction at hand-off Begin, trade commit, release, every Kth autosave and daily; accounts + banned_until_ms, ban_id, session_gen; sm_devices(account_id, token_hash, expires, last_used) max 5 per account; characters.name_key = skeleton key (migration recomputes and reports collisions). LocalFile: version header on WAL files, v1 and v2 readers, automatic folder copy before the first v2 write. Golden Stage-1 fixtures (a v1 LocalFile folder and a PostgreSQL dump produced by the Stage 1 code) prove migration keeps every account and character.
3.9 SectionPolicy (hub side, also in the providers): allow-list of section names, <= 256 KiB per section, <= 512 KiB per save, <= 2 MiB per character, SaveMany <= 8 characters, leased characters per node <= 1.25 x node capacity, <= 2 outstanding grants per account. A node that trips conservation/delta caps is frozen (circuit breaker) and alarms.
3.10 Hub DB layer: K independent provider instances (own connection each, K 8-16, below max_connections), each character hash-routed to one instance (same character = same lane), per-node bounded fair queues, priority classes (renew/heartbeat/AcceptTransfer > save > login/list > admin), per-op deadline < renew interval, circuit breaker failing fast with Unavailable. Dedicated bounded executors for Hash and DB with their own threads.

## 4. Hub and node link (R2/R3)

4.1 Roles and processes: `single` (default: city+world+dungeons in-process, no hub), `city`, `dungeon` (host for dungeon runs), `zone` (deferred), and the hub (non-Unity console app). Production = static pool of node processes started by systemd/compose under distinct OS users; the hub never spawns processes in production.
Dev launcher (`ProcessLauncher`): behind an explicit flag, refuses to run without a dev-key marker, child environment built from EMPTY plus a whitelist (that node's per-launch credential, the PUBLIC hub key, id, port) delivered on stdin or a 0600 temp file; canary test: a hub env var must never reach a child.
4.2 SecureTcp: `u32 length | body`; pre-auth: CIDR allow-list checked at accept (before any crypto), <= 16 concurrent unauthenticated sockets, pre-auth frame cap 1 KiB (allocate only after the length passes the state's cap), 3 s receive timeout until the node proof verifies, per-address connect bucket, dedicated accept thread, private bind by default (refuse 0.0.0.0 without an explicit flag).
Handshake = the secure channel with the node pinning the hub identity key; the node's first DATA message is `NodeHello`: {protocolVersion, buildId, nodeId, role, serial, kid, incarnationId, claimedGeneration, proof}. Same build and protocol version required (no N-1): mismatch = refuse with a clear reason + `sm_hub_node_rejected_total{reason=version}`.
4.3 Node authentication: `nodeSecret = HMAC(clusterSecret[kid], "SMHUB1|node|" || LP(nodeId) || LP(role) || u32 serial)`; `proof = HMAC(nodeSecret, "SMHUB1|auth|" || h || LP(nodeId) || LP(role) || u32 serial)` where h is the handshake hash/ChannelBinding of THIS channel and LP is a u16 length prefix. The hub holds a static allow-list `{nodeId -> role, serial, source CIDR, public advertise host:port, secretVersion}` and a revoked list (takes effect within one heartbeat); it accepts the current and previous cluster secret (kid). A node may advertise only addresses inside its entry. Nodes send only id and generation, never an address to redirect clients to.
4.4 Opcode ACL by role: `city`: client account ops (Login, Register, List, Create, Delete, EnterWorld, LeaveWorld, ChangePassword, Logout, Ping, Redeem); `dungeon`/`zone`: Redeem, Ping, Logout only. A hub that accepts node links throws at construction if AllowDevLoginForHost/All is set; the node-link protocol has no isLocalHost field and no DevLogin op. Nodes never write Banned or Audit freely: they send `Report(evidence)`; the hub aggregates and decides; hub-side Audit forces serverId = the authenticated node, allow-lists kinds, caps detail at 256 chars and 20 rows/s/node.
4.5 Client keys at the hub: `ClientRef{nodeSessionId (hub-assigned per authenticated link), connKey (node-monotonic, never reused)}`. Hub throttles key on (nodeId, claimedIp) plus per-node budgets for login attempts per minute and DISTINCT claimed IPs per minute; the per-account limit stays the backstop. Everything a node says about a client is an unauthenticated HINT.
4.6 Grants: `grant = {nodeIncarnation, connSeq, characterId, accountId, hub-monotonic expiry >= 5 s and < ticket TTL}`; single-use, consumed atomically inside AcquireLease/AcceptTransfer; dies with its connection; revoked on session close or EnterWorld failure; nodes never receive AccountName (opaque per-node pseudonymous account id).
4.7 Takeover and re-acquire: the hub's EnterWorld does a Takeover step when the lease is live and held by another node: `ReleaseCharacter{characterId, epoch}` to the holder, which captures, closes (kicking the old connection) and acks; then the hub grants (timeout ~5 s, then "Held"). At most 2 concurrent sessions per account; a third kicks the oldest.
4.8 Timing table (TimingBudget.Validate in ClusterSettings, a test and a doctor printout; all other timeouts are DERIVED from it): T_lease 45 s; T_renew 15 s (T_lease >= 3 x T_renew); T_freeze 0.8 x T_lease = 36 s (monotonic, from request send); T_rpc 5 s; T_hb 2 s; T_suspect 3 x T_hb (stop placing; nothing destructive);
T_dead >= T_freeze + 2 x T_rpc + slack (>= 50 s) - unproven death never bumps a generation or kills; hub start + backoff cap + auth <= 0.8 x T_lease - T_renew - pump (about 20 s: a hub restart of <= 20 s is invisible); redirect TTL + client reconnect budget <= transfer TTL; hash queue wait << login deadline.
4.9 Hub restart: a restart <= 20 s is invisible (nodes keep generation, leases and queued saves; on reconnect the node sends `NodeReport{incarnation, generation, sessions[], runs[], capacity}` and the hub reconciles with the DB). One hub guarded by an advisory lock; no HA this stage (honest RTO/RPO in the docs; the city relay is a documented entry SPOF).
4.10 Run identity and allocation (R3): run ids are hub-allocated GUIDs (`run:<guid>`) passed in PrepareRun and used by RealmIds.Dungeon; durable sm_runs; AllocateRun(requestId) is idempotent; capacity is RESERVED by hub counters at allocation; dungeon hosts form a static pool and the orchestrator assigns runs to free hosts ("dynamic allocation" = dynamic assignment and a desired-pool-size signal for an external scaler; a dev launcher can act on it). Max 1 concurrent run per account, global host cap.
4.11 Zones: DEFERRED. Only the pure `ZonePlan` math (grid partition, border reservations) may ship, V1-tested; no Unity zone watcher. Rules for later are CH49.
4.12 CapacityGovernor: clamp-only. A pure property-tested function over NAMED dimensions {unit, scope hub|node|run, source placeholder|report|operator|live, validated}: effective = min(configured, validated limit x (1 - margin)); it never raises above the Stage-1 placeholders (maxPlayers 16, 1 concurrent run per host, queue length 0) unless a valid LoadReport of the target class is APPLIED by an operator (schema + buildId, environment descriptor, calibration_ms, >= 3 runs with CV, generator CPU, bound = lower|known; an invalid run never counts). Container numbers measure the hub, not Unity node tick time.

## 5. Telemetry, SLO, anti-cheat (R4/R5)

Telemetry: metric catalog (name, type, labels, SLI) with a test that code and catalog agree and no label key is account/ip/character; registry + Prometheus text + JSON + console sink; optional loopback HTTP (default OFF); `/healthz` = process alive (the only probe an orchestrator may restart on), `/readyz` = key loaded + DB reachable + hub linked, `/status` redacts names/IPs. One `slo.json` drives alert rules, LoadSim pass criteria and the governor's live guard.
Log hygiene: client-visible errors are enum codes only; log limiter per (category, reason) with "suppressed N similar"; fields sanitized (control chars, length); security failures go to logs + counters, never one audit row per attempt.
Anti-cheat: modes Off | Shadow | Enforce; Shadow when the asset exists (log + metrics + evidence, no action), Off without. Detectors this stage: InvalidRequest tiers ("impossible for an unmodified client of the SAME protocol and content version" weight 2; "possible under lag or race" weight 0.1), InputCadenceMonitor, ViewClaimMonitor (claimed rewind vs measured RTT), AimMonitor (report-only), source ledger (every creation of currency/items carries a source tag; unexplained deltas are the signal), mule graph. Automatic actions only kick and 24 h temp-ban for high-confidence signals after calibration; permanent bans only by an operator. Hub-side `AntiCheatService` aggregates reports across nodes; a per-node cap on automatic bans trips a circuit breaker.

## 6. Load testing and profiling rules (R4)

LoadSim (Tools~/Hub): open-loop (Poisson) arrivals, latency from the INTENDED send time, log-bucket histograms; CPU-ms per operation (not saturation throughput) is the portable metric; a run is Invalid when generator CPU > 70% of its budget, load average at start > cores/2 or CV > 15% over 3 runs (policy numbers, labelled). Profiles: login/handshake, save/renew/trade/hand-off through the hub, mixed workload, 30-60 min soak for leaks, failover/recovery times. Final numbers only in a quiet window. What the container CAN report: relative cost and shape, never Unity node capacity (players per node, runs per host) - that is the user-run capacity kit (server-side simulated players, PerfSampler) and stays unvalidated until it runs.

## 7. Deployment and operations

Secrets: hub secrets via `SM_*_FILE` paths (0400, dedicated OS user), read once; Linux `PR_SET_DUMPABLE=0` and no core dumps; node secrets never in argv/env; pepper and identity key escrowed SEPARATELY from DB backups (a lost pepper is permanent account loss: documented). Backup set = database + city WorldStore files + a manifest taken together; `sm-hub verify-db` runs the invariant checker; a `post-restore` step changes the db instance id so pre-restore processes are refused.
Operator verbs: keygen, mint-node-secret, revoke-node, migrate, backup, verify-db, post-restore, drain, maintenance on/off, ban/unban/evidence, reset-password (verification procedure + audit + rate limit), prune-audit, doctor. Maintenance mode: the hub refuses new logins with a message; Drain saves and releases players through the hub. Upgrade order: maintenance -> drain nodes -> hub -> nodes -> clients; same-build rule.
Deploy kit (statically verifiable only): systemd units (User=, NoNewPrivileges, ProtectSystem=strict, LoadCredential, Restart=on-failure, TimeoutStopSec >= drain timeout), docker-compose (pg + hub, secrets as files), an nftables example (node UDP public; hub TCP and PostgreSQL only from node hosts; metrics loopback).

## 8. Verification gates and simulation invariants

Gate R1: single-process secure game passes V1 + the .NET Standard 2.1 type-check + compat lint + RPC lint, zero-setup quick run unchanged.
Gate R2: kill -9 the hub ten times a minute for ten minutes with 200 simulated clients = zero kicks and zero lost saves; canary-secret leak test and DB-credentials tripwire pass.
Gate R3: simulation invariants hold on hundreds of seeds and every mutant is caught; one real Unity redirect run by the user (V3 until then).
Deterministic cluster simulation (virtual time per node with offset/rate/steps and PAUSES; virtual network with seeded drop/duplicate/delay/reorder/partition/close-at-offset; the REAL DatabaseService/NodeAgent/SessionManager/RemoteCharacterDatabase over an in-memory DB wrapped in a commit oracle; seeds and shrunk traces printed) checks:
- INV-1 at most one persisted authority per character (DB lease) and at most one non-doubtful active session per character across nodes at any virtual time;
- INV-2 no lost acknowledged commit;
- INV-3 conservation: items/currency over records + world sinks + escrow constant except explicit sources/sinks (no dupes);
- INV-4 versions monotone; no write accepted from a stale epoch/incarnation/generation;
- INV-5 a transfer ticket is accepted at most once and redeemed on one channel only;
- INV-6 a node with a stale generation can never commit;
- INV-7 a hub restart within budget causes no generation bump, no voided lease, no lost queued save;
- INV-8 hub-side outcomes are independent of node clocks (metamorphic: random per-node offsets, rates, steps);
- INV-9 every request executes at most once (exactly-once effect) across link flaps and supersede;
- INV-10 no secret (password, pepper, DB string, cluster secret, redirect secret) appears in any log, audit row, metric or node-visible frame (canary values).
Mutation tests (each must be CAUGHT): forward the node clock; drop the ToGeneration check; accept a node-supplied hash; skip dedupe; re-register voiding leases; let Close abort a parked redirect.
Failure drills as container tests with real processes where possible: D1 kill -9 hub under load; D2 kill -9 node; D3 PostgreSQL down 10 s / 60 s; D4 slow DB; D5 clock step; D6 log volume full; D7 hostile node with a valid secret (bounded damage); D8 restore from backup; D9 key rotation. Each states expected behaviour and a runbook line.

## 9. Cuts and deferrals (why)

Production process spawning by the hub (same-uid child reads /proc/<hub>/environ and key files: voids the secrets goals); zones (no security goal depends on them; every crossing is disconnect + handshake + scene load on Fish-Net; unverifiable without Unity); auto-raising governor (container numbers measure the hub);
EncryptedTransport/step-up MAC (unverifiable here; the declaration + refusal is the control); liveness-bound leases (contradicts "hub restart is invisible"); Unity-hosted hub and Npgsql inside cluster-mode nodes; hub HA; hashcash puzzles (revisit as an "under attack" switch after LoadSim data);
anti-cheat z-score/DuplicateAction/automatic PermBan; BotClient beyond a movement bot and PerfSampler feeding the governor. Housing stays in the city WorldStore (documented, not in the character record).
