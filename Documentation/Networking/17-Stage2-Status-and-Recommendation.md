# 17 - Stage 2: what exists, what does not, and what to do next

This page is for the project owner. It says what Stage 2 delivered, **how sure we are of each part**, what is still missing and what to do in what order.
It uses the same three levels as page 16: **V1** (tested in a Linux container), **V2** (Unity code only type-checked against stand-ins, never run in Unity), **V3** (design or text only).

## 1. The short version

* **The game you run today (one server process) is much safer than at the end of Stage 1.** Passwords cannot be read by somebody watching the network, cannot be attacked offline without the pepper, and are protected against online guessing; the server's door has admission control; every client-callable method is gated; characters are saved with exactly-once rules and a history. Page 16 says exactly what is and is not covered. **V1 for the logic, V2 for the Unity wiring.**
* **The pieces for several processes (a hub and game-server nodes) exist as tested libraries**: the secure node link, the hub core with its exactly-once database service, the node-side client, the redirect (hand-off) saga logic, run and zone bookkeeping rules, telemetry, anti-cheat engines, a capacity governor and a load-test kit. **V1** for all of the pure code. **None of it runs in Unity.**
* **The cluster is not runnable end to end yet, but its login is.** There is a hub program (`Tools~/Hub`, `sm-hub`: it authenticates nodes, serves their database calls **and runs the players' account front**: registration, login, the character list and the enter are served by the hub through a node that only relays opaque frames and never sees a password, an account name or a character list). A real node and a real player client were run against it in a container, and the same flow is an automated test (`HubAccountFrontTests`). What is still missing: the takeover of a character another node holds, the redirect and redeem coordinator, the run orchestrator, the Unity glue that moves a player from one process to another, the feed from the game into telemetry and anti-cheat, a hub load simulator and a deploy kit. Section 3 lists each one.
* **There is no measured capacity number anywhere in the package.** Every limit is a placeholder or a policy. The capacity kit (`Networking/Runtime/LoadTest/README.md`) measures a machine **when you run it**; its bots have no network connection, so its numbers are optimistic about real players.
* **The biggest open security risk is unchanged and is not a bug:** gameplay traffic after login is not encrypted or authenticated (page 16, 5.1). Run it on a private network, a VPN or an encrypting transport.

## 2. What is in the box

| Folder | What | Level | Proof |
|---|---|---|---|
| `Networking/Core/Security` | Secure channel (Noise NK-like over X25519, AES-256-CBC + HMAC-SHA256), key pinning, connection guard v2 (retry cookies, pre-auth pool with eviction, address identity), RPC guard, deployment policy, self-checks, constant-time and validation helpers | V1 | `Security*Tests` (about 20 files) |
| `Networking/Core/Accounts`, `Persistence/Data` | Account protocol and service (PBKDF2 + pepper, throttles, spraying counter, resume tokens, breached-password list, name rules), the persistence contract and three providers (local file with write-ahead log, SQLite, PostgreSQL), pool, migration, history and restore | V1 on all providers | `Accounts*Tests`, `Persistence*Tests`, `FinalVerifyL1*`, `FinalVerifySecretsFixTests` |
| `Networking/Core/Persistence/Operations`, `Sections`, `Lifecycle` | Value moves, effect-after-ack rules, the serial executor, section codecs, the service host | V1 pure parts | `Uglue*Tests`, `PersistenceValueMoveTests` |
| `Networking/Runtime/Persistence`, `CustomEditor/Networking` | The Unity side: login screen, settings assets, the persistence service, relays, editor menus (Security, Persistence, Load Test) | **V2** | type-checked against stubs; the Edit Mode tests that do not need Unity types |
| `Networking/Core/Cluster/Link`, `Transport` | The node-to-hub wire (opcodes, role table `LinkAcl` version 3), the secure TCP client and server | V1 (real sockets) | `ClusterLink*`, `ClusterTransport*`, `ClusterVerify*` |
| `Networking/Core/Cluster/Node` | The node's side: hub client, RPC with resolve and reconcile, `RemoteCharacterDatabase`, node agent, remote account gateway, exit policy | V1 | `ClusterNode*Tests` |
| `Networking/Core/Cluster/Glue` | Launch options, realm router, run book, the redirect saga, redeem and enter flows, the client's redirect flow, lifecycle | V1 | `ClusterGlue*Tests` (a saga explorer ran a million random schedules) |
| `Tools~/Hub/Src/Core` (+ `Tools~/Hub/Tests`) | The hub core: clock, node registry and authentication, grants, the exactly-once database service with per-node budgets, link handler, config, metrics, and **the account front** (`HubAccountFront`: the players' secure channel ends at the hub; the role table, the per-node handshake budget, grants and pseudonyms apply to every relayed connection) | V1 | `Tools~/Hub/Tests` (three providers, fault injection, hostile-node and soak tests; `HubAccountFrontTests` runs a real node and a real player client against a real hub) |
| `Tools~/Hub/Hub.csproj`, `Src/App`, `README.md` | `sm-hub`: `new-identity`, `new-cluster-secret`, `new-pepper`, `mint-node`, `check` (also says whether the pepper is the database's), `post-restore` (after a restore from a backup), `run` around the core and the account front (build it outside the repository: see its README) | V1 smoke (a real node and a real player through it, in a container, with the production password hashing) | the program itself is not covered by an automated test; the core and the front are |
| `Networking/Core/Telemetry`, `AntiCheat` | Metric catalog and registry, SLO engine, health model; server-side anti-cheat engines (Shadow by default) | V1 | `Telemetry*Tests`, `AntiCheat*Tests` |
| `Networking/Core/Capacity`, `Networking/Runtime/LoadTest`, `CustomEditor/Networking/LoadTestMenu.cs` | The clamp-only capacity governor and the user-run capacity kit (`SM_LOADTEST`) | V1 pure parts, **V2** Unity kit | `Capacity*Tests`, `LoadTest*Tests` |
| `Tools~/rpc_lint.py`, `Tools~/unity_compat_lint.py` | Two linters: every server call is gated; no API Unity's runtime lacks | tool | run them before you copy code in |
| `Documentation/Networking/Design` | The design notes (architecture, cluster spec, wire format, the plan for the Unity cluster glue). **The code wins where they differ.** | V3 | n/a |

Everything cluster-related is behind the scripting define `SM_CLUSTER`, which is **not** set in your project: without it the package behaves as the single-process game, byte for byte. The capacity kit is behind `SM_LOADTEST` and does nothing even then unless you start the process with `-loadtest`.

## 3. What is not built (and what it blocks)

| Missing piece | What it blocks | Where the plan is |
|---|---|---|
| **In-game admin** (ban, kick, announce, restart commands typed in the game by an admin account) and a **required client version** (a "please update" gate at login) | Running a live game without the Unity editor; keeping outdated clients out after an update. The editor's *Account Admin*, *Backup* and *Live build* tools exist (page 15) | Not built: each adds a client-callable command or a login-protocol field, which can only be tested in part without Unity |
| **Hub operator commands beyond the first seven** (`freeze`, `unfreeze`, `drain`, banning and password resets, reloading the allow-list without a restart) | Operating a hub without touching code | `Tools~/Hub/README.md` |
| **The hub's redirect saga coordinator, the takeover of a held character and the run orchestrator** (the account front itself is built) | Moving players between processes, a player whose character another node still holds (today: told to try again, the lease runs out by itself), dungeon runs on another process | `Design/Cluster-Spec.md` sections G, H, O |
| **Unity cluster glue** (`Networking/Runtime/Cluster`: a node joins, a client is redirected, a player is spawned from a grant) | Every multi-process behaviour in the game | `Design/Unity-Cluster-Plan.md` |
| **The telemetry and anti-cheat feed** in Unity, and reading `capacity.json` at server start | Metrics and Shadow anti-cheat in a real run; the governor clamping a real server | `Networking/Core/Telemetry`, `Capacity` |
| **A hub load simulator**, the cluster simulation drills (kill the hub ten times a minute with 200 bots) | Any hub capacity statement | CH35, CH52 below |
| **The deploy kit** (systemd units, compose files, a runbook) | A repeatable production install | CH50 below |
| **Zones** (open world split over processes) | Open-world scaling | deferred on purpose (CH49) |
| **Real measurements** | Every capacity number | run the capacity kit |

## 4. The CH01 to CH52 list: where each stands

Status words: **Done** = built and tested at the level shown; **Partial** = the pure logic is built and tested but a piece is missing; **Not built**; **Deferred** (on purpose).

| # | Item | Status | Level | Note |
|---|---|---|---|---|
| CH01 | Freeze the contracts | Done | V3 | `Design/Cluster-Spec.md`, `Cluster-Wire.md`; the code is the authority |
| CH02 | Split the database interface (node / account / hub) | Done | V1 | |
| CH03 | Only the hub's clock decides leases | Done | V1 | `HubClock`; a restart re-anchors it (DIST-8) |
| CH04 | Generations assigned in node authentication | Done | V1 | |
| CH05 | Node authentication (HMAC proofs, serial, key id) | Done | V1 | |
| CH06 | Client facts from a node are hints | Done | V1 | `ClientRef`, grants, `ClientTable` |
| CH07 | Redeem as a persisted per-transfer state machine | Partial | V1 | The database side is done; the hub's redeem service is not built |
| CH08 | The hub coordinates the redirect saga | Partial | V1 | Saga logic done and explored; the coordinator service is not built |
| CH09 | Exactly-once effect of node requests | Done | V1 | Ledger, tombstones, resolve, lanes, unknown-outcome handling |
| CH10 | Validated timing table | Done | V1 | |
| CH11 | Isolate the auth plane (hash threads, budgets) | Done | V1 + V2 | `HashingGate`, `AccountWorkQueue` |
| CH12 | Pre-auth admission order | Done | V1 + V2 | Evicts proven-silent sockets (page 16) |
| CH13 | Fix the unreadable-address fail-open | Done | V1 | |
| CH14 | The hub never spawns game processes | Done | V3 | Nothing in the package spawns them |
| CH15 | Pinned hub/server identity, no trust on first use in release | Done | V1 + V2 | |
| CH16 | Effect after acknowledgement | Done | V1 + V2 | The flows that are **not** protected are listed on page 15 |
| CH17 | Serial executor per live character | Done | V1 + V2 | |
| CH18 | No blocking database call on the main thread | Done | V1 + V2 | Node breaker; saves off the main thread in a dedicated server |
| CH19 | Production refuses to start unsafe | Done | V1 + V2 | |
| CH20 | Physical split and compile gates | Done | V1 | `Tools~/Hub` (core, program, tests) is a net8.0 project Unity ignores; it compiles the same `Networking/Core` sources |
| CH21 | Cluster join path in Unity | Not built | V3 | `Design/Unity-Cluster-Plan.md` |
| CH22 | Run identity and allocation | Partial | V1 | Scoped keys and the allocation seam; no orchestrator |
| CH23 | A hub restart of 20 s is invisible | Partial | V1 | Reconcile, resolve, freeze and restart chaos tests pass; the 200-bot kill drill was not run |
| CH24 | One resume/device token | Done | V1 | |
| CH25 | Password storage, pepper, wrapping of old hashes | Done | V1 | |
| CH26 | Online guessing and registration controls | Done | V1 | Known limits on page 16 (5.3, 5.5, 5.6) |
| CH27 | Name and data lifecycle | Done | V1 | |
| CH28 | Honest threat model | Done | V3 | Page 16 |
| CH29 | Mechanical RPC audit | Done | V1 + V2 | `Tools~/rpc_lint.py` |
| CH30 | Output and carrier limits | Done | V1 + V2 | Not calibrated with real players |
| CH31 | Error and log hygiene | Done | V1 | |
| CH32 | Key material hygiene | Done | V1 (Linux) | Windows ACLs are V3 |
| CH33 | Record layer and handshake hygiene | Done | V1 | |
| CH34 | Independent crypto verification | Partial | V1 | Known-answer tests for the primitives and an independent oracle; no official end-to-end vectors exist for this suite (it follows the Noise NK pattern with its own cipher choice); **no outside review** |
| CH35 | Cluster simulation as an acceptance gate | Partial | V1 | Chaos tests with real nodes, a real hub and three databases; a virtual-time network simulator was not built |
| CH36 | Hub database layer (K connections) | Done | V1 | `PooledCharacterDatabase` |
| CH37 | Schema v2 and migration | Done | V1 | Local file, SQLite, PostgreSQL |
| CH38 | History and restore | Done | V1 | A ring of 64 rows: **not a backup**; per-node write budgets slow an attack on it |
| CH39 | Live-session revocation | Partial | V1 | Session generation, token voiding, ending live sessions; the account front now pushes the end of a session to the node as a kick or close event. A node that cannot be reached learns it when its link returns or the lease runs out |
| CH40 | Anti-cheat in Shadow mode | Partial | V1 | Engines done, thresholds are placeholders; the Unity feed is not built |
| CH41 | Verification pipeline | Done | tool | Two linters ship in `Tools~`; the type-check harness against stubs did not ship |
| CH42 | One self-checks registry | Done | V1 + V2 | Tools > SimpleMovements > Network > Security > Run Self Checks |
| CH43 | Editor/host lifecycle | Done | V2 | `ServiceHost` |
| CH44 | Client redirect mechanics | Partial | V1 | The pure flow is done; the Unity side is not |
| CH45 | Cross-node takeover | Partial | V1 | The hub side (ask, grace, refuse renewals) is done; the coordinator is not |
| CH46 | Clamp-only capacity governor | Done | V1 | Reading `capacity.json` at server start is not wired |
| CH47 | Metric catalog, SLOs, health | Partial | V1 | Catalog, registry, SLO evaluator, health model and the loopback status server (`/metrics`, `/healthz`, `/readyz`, `/status`) are done; the game does not feed them yet |
| CH48 | Version and maintenance policy | Done | V1 | |
| CH49 | Zones | Deferred | V3 | Rules kept in the design notes |
| CH50 | Deploy kit | Not built | V3 | |
| CH51 | Backups and audit integrity | Partial | V1 | PostgreSQL dump strategy and the verifier exist; no backup-set manifest, no hub command |
| CH52 | Load simulator rules | Partial | V1 + V2 | The capacity kit; no hub load simulator |

## 5. Running the container tests

The pure test files are plain NUnit; they also run in Unity's Test Runner (Window > General > Test Runner > EditMode) for the files that do not need Unity types. Outside Unity you need a .NET 8 SDK and a test project that **compiles the core folders and the test files as source** (a `netstandard2.1` library for `Networking/Core/*` plus a `net8.0` NUnit project that includes `CustomEditor/Networking/Tests/<family>*Tests.cs`; define `SM_CLUSTER` to include the cluster tests; give PostgreSQL tests an **empty** database in `SM_TEST_POSTGRES`). Never run `dotnet` inside the repository folder: `bin` and `obj` folders must not appear in it. The numbers below are from the last container run before this delivery; they are not a promise about your machine.

| Suite | Tests | Passed | Skipped | Failed |
|---|---|---|---|---|
| Accounts, persistence, security, `FinalVerifyL1*` | 2 192 | 2 155 | 37 | 0 |
| Telemetry, anti-cheat, capacity, load test, Unity-glue logic, `FinalVerify*` | 1 286 | 1 285 | 1 | 0 |
| Hub core + hub account front + node + link + transport + glue (`SM_CLUSTER`) | 1 656 | 1 654 | 2 | 0 |

The skipped tests are fixture-specific (for example, a provider that is not installed) or **known limits kept on purpose** as `Explicit` tests, so you can run them and see the numbers: see page 16, 5.3 and 5.6.

## 6. Recommendation

**Today: run one process per game world, with the hardened login and persistence, and measure.**

1. Use **PostgreSQL** (verified TLS if it is on another machine) or the local-file database for a single small server. Keep the **pepper** in a file apart from the database. Do the operator checklist on page 16.
2. Protect gameplay traffic: **private network, VPN or an encrypting transport**, and only then tick *Transport Is Encrypted*.
3. Run the **capacity kit** on the machine class you will rent (`Networking/Runtime/LoadTest/README.md`), remember its bots have no connection (optimistic), and **apply a report only when you accept its limits**. Do not raise a player cap on a guess.
4. The RPC guard and the payload budgets are on **Enforce** by default, with limits that are placeholders. During the load test with real clients put them in **Report Only** to see what would have been dropped, fix the limits that are too low, and set them back to **Enforce** before you publish: honest players must never be dropped.
5. Keep **database backups** and test a restore. The history ring is a safety net, not a backup.

**When you need more than one machine, build in this order** (each step is testable on its own and the earlier ones are prerequisites):

1. Finish the **hub program** (`sm-hub` exists: the commands `freeze`, `unfreeze`, `drain`, ban and password reset for an account, an allow-list reload). Small.
2. The rest of the **hub gateway**: the redeem and redirect coordinator, takeover, run orchestration (the account front that makes the blind relay real is built). This is the biggest remaining piece.
3. The **Unity cluster glue** following `Design/Unity-Cluster-Plan.md` behind `SM_CLUSTER` (a node joins, a client is redirected, a player is spawned from a grant). **V2 until you run it in Unity.**
4. The **telemetry and anti-cheat feed**, then a **hub load simulator** and the restart drills; only then write capacity numbers down.
5. The **deploy kit** and a runbook once the program exists.

Do not skip 4: a cluster without drills is a design, not a system.

## 7. Verification findings that remain open

* Page 16, section 5: shared-address lock-out, self-granted "shared address", the anonymous slot of a locked account, plus the transport risk.
* Hub core: see `Tools~/Hub/Tests/VerifyHostileNode*Tests.cs` and `Verify*Tests.cs` for what a compromised node can still do. Known gaps: the history ring has no pinned baseline row (per-node write budgets only slow the attack; keep backups); budgets are placeholders (`HubLimits`) that must be set from measurements.
* Built but not yet wired: the node's `SessionManager` does nothing in `Detach` and `AbortTransfer` for an ACTIVE session that still has an unreconciled pending transfer; the Unity glue must decide what to do there (`Design/Unity-Cluster-Plan.md`).
* Nothing in the package has had an outside security review. Treat the crypto and the protocol as **unreviewed** until it has.

## If something goes wrong

* **A test file does not compile in Unity**: run `python3 Tools~/unity_compat_lint.py <folder>`; it names the line that uses an API Unity's runtime lacks.
* **You cannot tell whether the cluster code is active**: it is not, unless `SM_CLUSTER` is in Scripting Define Symbols.
* **A number in a log or a menu looks like a capacity claim**: it is a placeholder unless it came from a report you applied yourself.
