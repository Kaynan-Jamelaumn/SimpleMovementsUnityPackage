# sm-hub: the hub program (Stage 2 preview)

The hub is the one process of a cluster that holds the database credentials, the clock, the generations and the grants. Game-server **nodes** connect to it over a secure TCP link, authenticate with a per-node secret and do all their database work through it.
Unity never sees this folder (its name ends in `~`).

**Read this first: what this program is and is not.**

* It **is**: the hub core (`Src/Core`, 320+ tests in `Tests`) behind a command line, **and the players' account front**. It reads a configuration, loads the secret files (identity key, cluster secret, **password pepper**), parses the node allow-list, opens the database, checks the clock and that the pepper is the one the database was set up with, listens for node links, authenticates nodes, serves their saves, renewals, releases and hand-offs with the exactly-once rules, enforces per-node budgets, freezes a node that breaks the section policy and prints a status line.
  The account front ends the players' secure channel **here**: a game-server node only relays opaque frames (a blind relay), so **registration, login, the character list and the enter run at the hub and no node ever sees a password, an account name or a character list**. The node is told pseudonyms (a different one per node), never an account id; a dungeon node cannot relay a login at all (its role table refuses it before the password is looked at); the per-node handshake budget stops a node that makes up addresses for its clients. A real node client and a real player client were run against this program in a container (see "Smoke test" below).
* It **is not** a hub for a running game yet: the **takeover** of a character that another node still holds (the player is told "already in the world" and tries again; the lease runs out by itself), the **redirect and redeem coordinator** (a redirect is refused) and the **run orchestrator** are not built (`Documentation/Networking/17-Stage2-Status-and-Recommendation.md`). And **no Unity code uses it yet** (the Unity cluster glue is not built).
* Nothing here has had an outside review, and every limit and timing is a **placeholder**, not a measurement.

## Build it (outside the repository)

You need the .NET 8 SDK. Build into folders that are **not** inside the repository, so that no `bin/` or `obj/` folder appears in it:

```bash
dotnet build Tools~/Hub/Hub.csproj -c Release -o /opt/sm-hub \
    -p:BaseIntermediateOutputPath=/tmp/sm-hub-obj/ -p:MSBuildProjectExtensionsPath=/tmp/sm-hub-obj/
```

The project compiles the same pure source folders Unity compiles (`Networking/Core/*`) plus `Src/`. The PostgreSQL and SQLite drivers are NuGet packages it references and finds by name at run time.

## Set it up

```bash
sm-hub new-identity       --out /etc/sm-hub/identity.key       # prints the PUBLIC key: pin it in every node
sm-hub new-cluster-secret --out /etc/sm-hub/cluster.secret     # the hub derives every node's secret from this one
sm-hub new-pepper         --out /etc/sm-hub/pepper.secret      # every password hash is made with it: lose it and NOBODY can log in
cp hub.example.conf /etc/sm-hub/hub.conf                        # edit the paths; secrets are only ever PATHS here
cp nodes.example.allow /etc/sm-hub/nodes.allow                  # one line per node
sm-hub check --config /etc/sm-hub/hub.conf                      # reads everything, opens the database, says what is wrong (does not listen)
sm-hub mint-node --config /etc/sm-hub/hub.conf --node-id city-1 --role city --serial 1 --out city-1.cred
```

* Every secret file is created **owner-only from the first byte** and the commands **never overwrite** an existing file. Back the cluster secret **and the pepper** up **apart from the database** (a copy next to the database protects nothing: a stolen database plus its pepper is a database whose passwords can be guessed offline).
* **The pepper** (`pepper_file`) is required unless `require_pepper = false` (development only). The first start with a pepper records which pepper protects the database and wraps every older hash with it; after that the hub **refuses to start** (and `check` says so) with another pepper or with none: a hub that did would register new accounts with the weaker hash or answer every login as a wrong password. A rotation adds a new first line to the file and keeps the old ones below it.
* `server_name` and `allow_registration` (see `hub.example.conf`) are what the players' client is told.
* `city-1.cred` holds that node's secret (`smnode1:...`): give it to that node only.
* **Set the same `SM_BUILD_ID` on the hub and on every node** (any text up to 40 characters: `[A-Za-z0-9._+-]`). The cluster refuses to mix builds, and without the variable the id falls back to the assembly version, so two programs built separately never match. A production deployment should not run on the fallback.

## Run it

```bash
SM_BUILD_ID=2026-11-28.1 sm-hub run --config /etc/sm-hub/hub.conf [--status-port 7401]
```

* Ctrl+C or SIGTERM stops it cleanly.
* `--status-port` serves `/metrics`, `/healthz`, `/readyz` and `/status` on **127.0.0.1 only**.
* A status line is printed every 10 seconds: nodes connected, frozen nodes, requests (executed, refused, busy, unavailable, unknown outcome), queue depth and whether the database breaker is open.
* The hub refuses to start when the wall clock is behind the last moment the database saw a hub (a clock that went back would make leases live longer than intended); the message says what to do.
* **One hub per database**: starting claims the database's hub epoch, and an older hub then loses its authority (`hub_epoch` alarm).

Exit codes: `0` fine, `1` bad command line, `2` configuration or secret files, `6` database, `7` clock, `70` an unexpected error (no detail is printed: it could hold a secret).

## After a restore from a backup

A database restored from an older backup brings back every token, password and ban that was revoked after the backup. With every hub and node stopped, run

```bash
sm-hub post-restore --config /etc/sm-hub/hub.conf --confirm yes [--operator NAME]
```

It gives the database a new instance id (a process that remembers the old one is refused), deletes every resume token (every remembered device asks for the password again) and raises every account's session generation (every live session ends); it is audited under the operator's name. It does **not** undo anything the backup lacks: re-apply the password resets and bans made after the backup **before** you start the hub and let players in. Without `--confirm yes` it only says what it would do.

## Smoke test that was run (container, not a measurement)

`sm-hub new-identity`, `new-cluster-secret`, `new-pepper`, `mint-node`, `check` and `run` were run on a fresh folder with the local-file database. A node client built from the package's own `NodeAgent` connected with the minted credentials and the pinned public key and stayed `Live`; a player client built from the package's own `AccountClient`, pinned to the hub's key and connected **through that node**, registered, logged in, made a character and entered the world (the node acquired the lease under the pseudonym it was given), with the production password hashing (PBKDF2, 600,000 iterations). None of the 13 frames that crossed the node held the password or the account name, and the node's events carried a pseudonym only. `check` with another pepper, or with none, on that database exited with code 2 and said why. SIGTERM stopped the hub with exit code 0. Without a shared `SM_BUILD_ID` the hub refuses the node (`reason=version`) as designed.

## Layout

| Path | What |
|---|---|
| `Hub.csproj` | The program's project file |
| `Src/App/Program.cs` | The command line, the doctor and the run loop |
| `Src/Core` | The hub core (clock, registry, grants, exactly-once database service, budgets, link handler, config) and `HubAccountFront.cs`, the players' account front |
| `Tests` | NUnit tests of the core (they compile with the same sources; see page 17 for how to run them) |
| `hub.example.conf`, `nodes.example.allow` | Examples to copy |
