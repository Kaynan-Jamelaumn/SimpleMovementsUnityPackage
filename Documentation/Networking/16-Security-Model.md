# 16 - Security model: what is protected, what is not

This page says, in plain words, **who can do what to whom** in this package, which control stops it, which test proves the control, and what is still open.
It is the honest companion of the "Security" section of page 15. Where the two disagree, the code wins and this page should be fixed.

How sure is each claim? Every capability carries one of three levels:

| Level | Meaning |
|---|---|
| **V1** | Tested in a Linux container (NUnit; real sockets; real PostgreSQL 16 where it says so). Run again by you with `dotnet test` on the same files, or in the Unity Test Runner for the pure ones. |
| **V2** | Unity / Fish-Net code that was only **type-checked** against stand-ins for Unity and Fish-Net. Never compiled or run in Unity. Expect a Console message or two the first time. |
| **V3** | Design or documentation only. Nothing runs. |

Nothing here is a penetration test by a third party. The red-team passes in the repository were done by reading the code and writing failing tests first (the `FinalVerify*` and `Verify*` test files); they find bugs, they do not prove their absence.

---

## 1. Who could do what

| Who | What they can learn or do | What stops it | Proof | What is still open |
|---|---|---|---|---|
| **Another player** (a normal or hostile client) | Call any server call; send huge or fast requests; try other players' ids | Every `[ServerRpc]` starts with `NetRpcGuard` (not logged in = nothing but the login relay; size, rate and strike limits); the server is authoritative; replies are budgeted (`NetPayloadBudget`); `Tools~/rpc_lint.py` fails the build on a handler without the guard | `SecurityRpcGuardTests`, `SecurityRpcScannerTests`, `SecurityMessageLimitTests`, the lint | The limits are modelled, **not measured with real players**: the default is Enforce; calibrate in Report Only with real clients, then Enforce again (page 15). **V1 + V2** |
| **Somebody on the network who only watches** | A player's account name and password? **No**: they travel inside the secure channel (Noise NK over X25519, AES-256-CBC + HMAC-SHA256, per-direction keys and counters). Password-carrying frames are padded to a multiple of 256 bytes, so the length of a password is not visible either | `Security/SecureChannel*`, `AccountCodec` padding | `SecurityChannelTests`, `SecurityPrimitivesTests`, `FinalVerifySecretsFixTests` (L1-F18) | **Everything after login (gameplay traffic) is not encrypted**: see 5.1. **V1** for the channel |
| **Somebody on the network who can change packets** | At login: nothing (the client talks only to a server that proves it holds the pinned key; a man in the middle cannot read or alter the channel). After login: see 5.1 | Key pinning (`ServerTrust`: with a pinned key there is no trust-on-first-use), authenticated record layer | `SecurityChannelTests`, `SecurityAttackRegressionTests` | **The gameplay stream can be read and, for a person who can inject packets, tampered with**. **V1** for the channel, **V3** for the fix |
| **A player's neighbour** (same public address) | Keep failing a password for a player whose **name** they know, so that the owner's password login **from that address** has to wait | The lock grows (30 s, doubling to 15 min) and applies to the (account, address) pair | `FinalVerifySecretsFixTests` (L1-F5, pinned), `FinalVerifyL1Throttle.cs` (the repro, marked as a known limit) | The owner's ways in are a remembered device (a resume token never goes through this counter), another network, and the operator's reset. See 5.3 |
| **Somebody who guesses passwords online** | One account from one address: 5 free tries, then 30 s, 1 min ... 15 min. One address against many accounts (spraying): a penalty after more than 10 distinct accounts in 10 minutes. Many addresses against one account: strangers get one try every 5 s while the owner's usual addresses and devices are untouched | `LoginThrottle` (fixed-size keyed tables, nothing is ever evicted, so flooding cannot reset a victim's count), `ConnectionGuard`, the hash budget per address and for the whole server | `AccountsAbuseTests`, `AccountsHardeningTests`, `AccountsP3Verify*`, `FinalVerifyL1Throttle.cs` | A botnet of many addresses, one try each, is slowed (5 s per account while it lasts, 30 failures to start it) but not stopped. A password on the breached list is refused; a password that is merely weak is not. **V1** |
| **Somebody with the database or a backup** | Account names, character data, **password hashes** (PBKDF2-HMAC-SHA256, at least 600 000 iterations, per-password salt) and the SHA-256 of resume tokens. Not the passwords, not the pepper, not the tokens | With a **pepper** (a secret kept outside the database) the derived key is wrapped, so the hashes cannot be attacked offline without it. The database remembers that a pepper protects it and a server without that pepper **refuses to start**; the first start with a pepper wraps every older hash, so dormant accounts are covered too | `FinalVerifySecretsFixTests` (L1-F1, F2, F10), `AccountsP3VerifyPasswordTests`, `PersistenceVerify*` | Nothing here **encrypts the database at rest**; characters are readable. A leaked pepper plus a leaked database lets the attacker guess passwords offline (at PBKDF2 cost). Keep the pepper in a file only the server user can read, and back it up **apart from** the database. **V1** |
| **The person who runs a single-process server** (and any mod or plugin loaded into that process) | **Passwords in plain text**, at the moment the secure channel ends inside the game process | Only the **cluster** (hub plus nodes, `SM_CLUSTER`) relays the encrypted frames without being able to read them (blind relay) | `ClusterGlue*`, `AccountsP3Wire*`, the node relay tests | Do not tell players the operator cannot see their password unless you run the cluster: **the operator of the hub still sees it** (the channel ends there), the operator of a game-server node does not. The hub's account front (`sm-hub run`) is built and a real node and a real player client were run against it (`HubAccountFrontTests`, the smoke test in `Tools~/Hub/README.md`); **no Unity code uses it yet** (page 17). **V1 for the hub, the node and the protocol; V3 for the product in a running game** |
| **A hostile client build** | Skip the client's own checks; send anything | The server never trusts the client (see the first row) | as above | There is **no client integrity check**; the server-side anti-cheat engines exist but are in Shadow mode and their Unity feed is not wired (page 17). **V1 for the engines** |
| **A player who quits to escape a fight** ("combat logging") | Keep a character that is losing a fight by closing the game or pulling the cable | The character stays in the world, owned by nobody, until it has not fought for *Fight Calm Seconds*, at most *Fight Max Stay Seconds*; a leave asked during a fight waits the same way and is called off by an attack (page 15, Leaving during a fight) | `PersistenceCombatLogTests` (the rule: **V1**); the Fish-Net glue in `NetLogin` **V2** | The body that stays stands still (it does not defend itself). It relies on Fish-Net raising "client left" before it despawns the connection's objects (read in its 4.7.5 source): if a version does not, the body goes at once, as before |
| **A staff member, or whoever has their password** | A moderator: see who is online, kick, speak to everyone, ban for at most 7 days. An admin: also ban for good, lift bans, end an account's sessions, save everyone and stop the server | The roles come only from the server's own lists (*Moderator Accounts*, *Admin Accounts*, `SM_STAFF_ACCOUNTS`, `SM_ADMIN_ACCOUNTS`) and the account the connection logged in with, never from the client; nobody acts on an equal or higher rank; every staff command is in the server's log and bans are in the audit trail; from the network a staff command is taken only over a transport declared encrypted (or with `-allowstaffcommandsunencrypted`, printed as a relaxation); the call is rate-limited (`login.staff`) | `PersistenceServerCommandsTests` (the rules: **V1**); the Unity side (`ServerConsole`, `NetLogin`) **V2** | A staff password has no second factor: keep the admin list short and the passwords strong. A player without a role learns nothing ("Unknown command.") |
| **Somebody who floods the server's door** | Open sockets, send junk hellos, hold half-open connections, sit logged in and idle | `ConnectionGuard` v2: retry cookie before any expensive work, a pre-authentication pool that **evicts the proven-silent sockets** instead of refusing newcomers, a per-address cap, limits on idle and on long stays at the character list, the transport's client limit sized from the player cap | `SecurityGuardTests`, `SecurityHelloTests`, `FinalVerifyL2Admission.cs`, `FinalVerifyL2Guards.cs`, `FinalVerifyInvadeFixTests.cs` | A volumetric flood (gigabits) is a network problem; nothing in the package helps there. Put the server behind a provider that filters it. **V1** |
| **A compromised game-server node** (cluster only) | See `Tools~/Hub/Tests/VerifyHostileNode*Tests.cs`: it can write only the sections the game writes, only for characters it holds, and only as fast as its budgets let it | The hub clock decides every lease; the hub supplies the node's identity, the destination and the secret of a hand-off; budgets per node and per character; a node that trips the policy is frozen; its final set is not written when frozen | `Tools~/Hub/Tests`, `ClusterVerify*` | A compromised node can still lose or damage the characters it legitimately holds for the length of its leases. Keep database backups: the history ring is not a backup. **V1 (hub core), V3 (the hub is not a runnable program yet)** |

## 2. The password, step by step

```
 player types password
        |  (Network Login screen; the account name is remembered only after a successful login,
        |   and never if it is the password that was just typed)
        v
 client  --- SecureChannel (Noise NK, pinned server key) ---> server process
                                                              |
        single-process mode: the account gateway runs HERE  --+--> plaintext exists in this process
        cluster mode: the node only relays the encrypted frames to the hub (blind relay)
                                                              |
 hash work runs off the main thread, under a per-address budget and a server-wide budget
                                                              |
 PBKDF2-HMAC-SHA256, >= 600 000 iterations, salt, then wrapped with the pepper (HMAC), compared in constant time
                                                              |
 the answer for an unknown name, a wrong password and a banned account has the same text and costs the same
```

Things that happen around it:

* **Registration** checks the cheap things first and hashes last (a taken name costs one indexed lookup). Limits per address (8 an hour), per network (a /24 or a /48: 20 an hour) and for the whole server (60 a minute, a reserved share for requests in good standing). `Invite Code Required` closes registration to people without a code.
* **A password change** ends the account's other sessions, voids every resume token and a login that began before the change cannot finish after it (L1-F4: the token is checked against the session generation after it is issued).
* **Resume tokens** (page 15): a random 128-bit value, stored only as a keyed hash, bound to the network (an IPv4 /24 or an IPv6 /48), at most 5 per account, 30 days sliding, **rotated on every use**; a replay of an old token revokes that device's chain, writes an audit row and ends the account's live sessions; a password change, "log out everywhere", a ban or an operator reset voids all of them.
* **Requests are paced.** On one connection the server carries out one login per 750 ms, one registration per 1.5 s, one enter per second and so on. An earlier request is **not carried out** and counts a quarter of a violation point (forgiven within seconds); the first few of a burst are answered "Please wait a moment and try again" so that a client never waits for an answer that will not come (a player who clicks again at once), and a sustained pace (a script) gets silence, strikes and then a closed connection.
* **Passwords are refused** when they are on the bundled list of the 10 000 most common passwords of 8 characters or more (`Tools~/Passwords/top10000_ge8.txt`), when they equal the account name, or when they break the length rules.
* **Logs never hold secrets**: every field is escaped and cut, and `LogSanitizer`/`ConsoleLine` scrub `password=`, `pwd=`, `psw=`, `api_key`, `private_key` and the package's own key formats (`smprv1:`, `smnode1:`) before **any** sink sees them. Clients are told short fixed sentences, never an exception text.
* **A password typed in the wrong box** (the account name field) is not stored: the login screen writes the account name only after a successful login and only if it passes the account-name rule and is not the password just typed.

## 3. Keeping people out of the server

* **Before login** a connection can reach only the login relay. Everything else follows the realm rule whose first test is "has this connection logged in" (`ObserverGate`).
* **Cookies and caps**: a retry cookie proves the source address before anything expensive; the pool of not-yet-logged-in connections is sized from the player cap (32 to 128) and a newcomer evicts the oldest connection that has proven nothing; the library's own client limit is set to twice the player cap plus the pool plus one, so the guard always sees a newcomer before the library would refuse it.
* **Idle sockets**: a connection that logged in and says nothing is ended after 5 minutes; one that stays at the character list is ended after 10 whatever it sends.
* **Production dedicated servers refuse to start** (with a non-zero exit code and the reason in the log) unless accounts are on, a password pepper is set, the server's identity key is present, *Dev Login For All Connections* is off, and the gameplay transport is declared encrypted or you passed `-allowunencryptedtransport` on purpose (`DeploymentPolicy`). The self-checks (`NetSelfChecks`: cryptography known-answer tests on this runtime, the database, the login relay is isolated from the game relays, the security settings, the server identity, the network packet limit) run at server start and a failed check in batch mode ends the server; you can run them by hand from Tools > SimpleMovements > Network > Security > Run Self Checks.
* **The database link**: PostgreSQL on another machine needs verified TLS (`SSL Mode=VerifyFull`, or `VerifyCA`, or `Require` with the certificate checked) unless `SM_DB_ALLOW_INSECURE=1` says you accept the risk. A password in `-dbconn` is a startup problem; use `SM_DB_CONNECTION` or a file named by `-dbconnfile` / `SM_DB_CONNECTION_FILE`. The editor's "Generate" tools write keys with owner-only permissions **from the first byte** and the pepper goes to a file you choose, never to the clipboard. The local-file database folder is 0700 and its files 0600 on Linux and macOS.
* **Build guard**: a release build that contains a database password (`Password=`, `Pwd=`, `Psw=` with any spacing or case, parsed the way the driver parses it) is refused.

## 4. What the tests say (container, not Unity)

At the time of writing, the pure test suites of the package ran green in a container: about 2 192 tests for accounts, persistence and security (37 skipped on purpose: fixture-specific or marked as known limits), about 1 285 for telemetry, anti-cheat, the capacity module, the load-test kit, the Unity-glue logic and the `FinalVerify*` regression files, and the hub and cluster suite (hub core, node side, link, transport, glue; defined with `SM_CLUSTER`). The exact counts change with every edit: run them yourself (see "Running the container tests" in the status page). **None of this ran in Unity.**

## 5. What is still open (read this before you tell players "it is secure")

### 5.1 Gameplay traffic is not encrypted or authenticated (the biggest remaining risk)
The secure channel protects **login, registration, password changes and the cluster's own links**. Once a player is in the world their game traffic travels over the network library's transport (Fish-Net's UDP by default), **in the clear and without a per-packet authentication code**. Somebody who can watch the path can read the game state. Somebody who can also inject packets can try to interfere with a player's stream. The server stays authoritative, so a forged packet cannot hand out items, but it is not a guarantee against tampering with one player's session.
**What to do now:** run the game over a private network or a VPN, or switch the transport to an encrypting one (a DTLS/TLS transport or a relay service) and tick **Transport Is Encrypted** in the Security Settings (`transportIsEncrypted`). A production dedicated server **refuses to start** without that tick or the command-line option `-allowunencryptedtransport`; nothing in the package can verify that the transport really encrypts, the tick is your word. **What is not done:** an encrypting transport of our own, or a per-packet MAC on top of Fish-Net. That is a design change, not a patch.

### 5.2 One server process = one trust domain
In single-process mode the operator, and any code loaded into the server process, sees passwords in plain text after the channel ends. Run the cluster if that matters to you, or do not run code you do not trust in the server.

### 5.3 A neighbour can make you wait (L1-F5)
A person who shares your public address (a household, a dorm, a carrier's NAT) and knows your **account name** can keep failing at your pair and hold off **your password login from that address** (30 s, doubling to 15 min; they must keep failing about once per lock). A throttle cannot tell the two of you apart: the only difference is the password, and checking the password **is** the guess, so every rule that lets you through lets them guess at the same rate. Your ways in: a **remembered device** (the resume token never goes through this counter), another network, or an operator reset. The repro test is kept, marked `Explicit`.

### 5.4 Account names can be probed a little
Registering a taken name is answered faster than a free one and with another text (limited per address and network, not removed). Login failures cost the same for an invented name, a wrong password and a banned account.

### 5.5 "Shared address" can be self-granted for an hour (L1-F20)
An address becomes "shared" (higher caps) when three established accounts log in from it within an hour. An attacker who registered three accounts a day earlier gets, for that hour, three times the spraying tolerance and the failed-password allowance for **his own** address. The registration limits make this cost three accounts; it does not turn into a way in. Not fixed.

### 5.6 The anonymous slot of a locked account (accounts, P3 F4)
While an account is under a distributed guess, strangers get **one** attempt per 5 s per account. A fast poller can hold that slot against the owner on a **new** device (the owner's other devices use a resume token and are not counted). The cap is about 720 guesses an hour, an alert is raised and the doctor says so. Known limit, `Explicit` test.

### 5.7 Things the package does not do
No encryption of data at rest. No client integrity or anti-tamper. No protection against volumetric floods. No account recovery by e-mail and no second factor. Server-side anti-cheat is Shadow only and its Unity feed is not wired. The cluster is not complete: the hub runs the players' login but the takeover of a held character, the redirect and redeem coordinator and the run orchestrator are not built, and no Unity code joins a node to it (page 17).

---

## What a server operator must do (checklist)

1. Create the **server identity** (Tools > SimpleMovements > Network > Security > Generate Server Identity...) and pin its **public** key in the client build (Pin Public Key From Clipboard). Keep the private key file owner-only and out of git.
2. Create the **pepper** (Security > Generate Password Pepper...) into a file that `SM_PASSWORD_PEPPER_FILE` names, owner-only, **backed up apart from the database**. Rotating it keeps the old one in `SM_PASSWORD_PEPPER_OLD` until every hash is rewrapped.
3. PostgreSQL on another machine: **verified TLS**, a connection string in `SM_DB_CONNECTION` or `-dbconnfile`, never on the command line.
4. Choose how gameplay is protected (5.1): a private network, a VPN or an encrypting transport today, and tick **Transport Is Encrypted** only when it is true.
5. Turn on **Invite Code Required** for a launch.
6. Run **Check Setup** (under Network > Security and Network > Persistence) and **Run Self Checks** before every release build; read the server's first log lines.
7. Take database backups (Persistence ▸ Backup Local Database, or ▸ PostgreSQL: Copy Backup And Restore Commands) and test a restore. After a restore the database call `ChangeDbInstanceId` must be run (it voids every resume token and raises every session generation, so a password change or a ban that the backup predates is not undone); with the cluster, stop every hub and node and run `sm-hub post-restore --config FILE --confirm yes` (single-process servers: it is still a call in code). Re-apply the password resets and bans made after the backup before players are let in.
8. **Staff:** keep *Admin Accounts* short. Staff commands from the game need **Transport Is Encrypted** (or `-allowstaffcommandsunencrypted`, a relaxation); the server's terminal and the editor's Server Console always work. See page 15, "Operator commands on a running server".
9. **Running the cluster:** make the hub's pepper with `sm-hub new-pepper --out FILE` and name it in `pepper_file` (without it the hub refuses to start unless you say `require_pepper = false`, which is for development only), back it up apart from the database, and run `sm-hub check` before every start: it says whether the pepper is the database's. Put the hub and the nodes on a private network (the node link is encrypted and authenticated, but nothing else about the hub's host is hardened by the package), and give every node its own credentials file (`sm-hub mint-node`).

## If something goes wrong

* **A server will not start and says the pepper is missing or different**: it protects you from registering accounts with the weaker hash. Put back the pepper the database was made with (current in `SM_PASSWORD_PEPPER_FILE`, retired ones in `SM_PASSWORD_PEPPER_OLD`).
* **Players report "wait a moment" on login from home**: see 5.3; ask them to tick "remember this device" or to log in once from another network; an operator can clear the pair.
* **The log shows `alarm` lines about spraying or a rate-limited account**: that is the throttle doing its job; read `sm_account_*` metrics before changing a limit.
* **The server's status line says "report only"**: the call guard or the output budget is in Report Only (a setting you chose): nothing is being dropped, only counted. The default is **Enforce**; use Report Only only while you calibrate the limits with real clients, then set it back.
* **Honest players lose replies or are disconnected, or the status line shows "Call guard" or "Output budget" drops**: the limits are placeholders, not measured with real players. Switch the mode to Report Only in the Security Settings, play with real clients, read what would have been dropped, raise the limit that is too low, and go back to Enforce.
* **A server you built yourself exits at once with code 2 and `REFUSED TO START` in its log**: it is held to the production rules and something is missing (accounts, pepper, server key, a declared encrypted transport, or a dev login that is on). The log line says which. For a throwaway local test use the editor's Run menu (it starts development builds with `-allowinsecuredev`), or Play In Editor As ▸ Host / Dedicated Server.
