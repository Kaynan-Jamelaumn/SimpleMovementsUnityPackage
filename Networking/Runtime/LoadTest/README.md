# Capacity kit (SM_LOADTEST)

A user-run tool that answers one question on one machine: **how many simulated players does this server build keep its tick rate with, and what broke first?**
It is OFF unless the scripting define `SM_LOADTEST` is set, and it does nothing even then unless the process is started with `-loadtest`. Without the define the game is byte-for-byte the game without it.

Nothing here has been run in Unity. It was type-checked against stubs, and its pure parts (the ramp, the bot brains, the recorder, the report) are unit-tested in a container. Section 9 lists what a human must check in the Editor.

## 1. Honesty statement (read this before you quote a number)

* **No number in this repository is a measurement of your server.** The only numbers in the code are the Stage 1 placeholders (16 players per node, 1 concurrent run per host, queue length 0) and POLICY numbers labelled as such below. The container cannot produce a Unity capacity number; only this kit, run by a person on the target machine, can.
* **The bots have no network connection.** They are real player objects spawned on the server, but nothing is serialised or sent to them. The cost of reading and writing network messages, observer RPCs and SyncVars, the reconcile sent to an owner, login and persistence is **not** in the numbers. Neither is the **per-owner state snapshot work** the server does only for a real owner (the inventory snapshot, the injuries snapshot of up to 64 KiB, the rune views, the ability-slot state: the game builds them only when the owner is a valid connection, which a bot never is). Real players cost more than these bots. A claim from the kit is therefore **optimistic** about real players: test with real clients before you trust it. The bandwidth fields of the report are 0 and mean "not measured".
* **A claim is a LOWER BOUND** ("holds at least this much") unless the kit saw an objective break above the claimed load and hold again at it; only then is it marked **KNOWN**.
* A report speaks for one **machine class** (the label you give with `-machineclass`), one **build**, one **load profile** and one **tick rate**. A container or virtual machine never validates a dedicated class **when the target is judged as dedicated**: the kit judges its own report as dedicated unless you pass `-sharedclass yes`, and the Editor menu judges against the target class and kind **you** type in (`Set target machine class...`), never against what the report says about itself.
* **"Holds" means "not yet saturated".** The claim is the load at which the frames still kept their cadence, i.e. at the knee, not with margin. No headroom is measured; the only margin is the governor's 20 % policy default, and the doctor, the Why text and the apply dialog say so, together with the profile that earned the number and that it came from bots without a connection.
* The kit never raises a limit by itself. A person applies a valid report (menu below) and accepts responsibility; the governor then only ever **clamps** (`effective = min(configured, validated limit x (1 - margin))`).

## 2. Turn it on

Menu **Network > Load Test** (always visible):

* **Enable Load-Test Define** adds `SM_LOADTEST` to the player settings of the active build target (after a confirmation). **Disable Load-Test Define** takes it out. Dedicated Server targets and Build Profiles keep their own define lists: add `SM_LOADTEST` there by hand if you use them.
* By hand: Project Settings > Player > Scripting Define Symbols.

Do not ship a build made with the define.

## 3. Run it

### In the Editor

Menu **Network > Load Test > Run 3-Run Local Test > Mixed | Movement | Combat | Dungeon**. It enters play mode as a dedicated server from the Bootstrap scene with 16 bots (the Stage 1 placeholder, a number to TEST, not a result), 10 s ramp, 60 s steady state, 3 headline runs, and stops by itself (about 9 minutes). The arguments travel through `SessionState` for **one** launch. A report from the Editor is an Editor measurement: use it to check the kit, not to size a server.

### Headless server build (the real use)

Build the game for **Dedicated Server** (or Windows/Linux standalone) with `SM_LOADTEST` set, a **release** build for numbers (a development build adds the allocation and rendering counters and is slower), IL2CPP if that is what you ship. Then, on the target machine, as quiet as you can make it:

```
./Game.x86_64 -batchmode -nographics -server -loadtest mixed -bots 16 -ramp 10 -duration 60 -runs 3 \
    -out report.json -machineclass 8core-dedicated-32gb -logFile loadtest.log
```

Windows: `Game.exe -batchmode -nographics -server -loadtest mixed ...` (add `-loadavg 0.2` and `-container no`, see below).

| argument | meaning |
|---|---|
| `-loadtest [profile]` | required to start; profile is `movement`, `combat`, `dungeon` or `mixed` (default `mixed`) |
| `-bots N` | the load N the ramp is built around (default 16, 1..2000). The ramp tests N/4, N/2, N and 2N |
| `-ramp S` | seconds over which the bots of one run are added (default 10, POLICY) |
| `-duration S` | seconds of steady state per run, the only measured part (default 60; the validator requires at least 60) |
| `-runs R` | headline runs at the claimed load (default 3; the validator requires at least 3) |
| `-out file` | report path (default `loadtest-report.json`); also writes `file.summary.txt` and `file.perf.json` |
| `-slo file` | objectives (`slo.json`) you NAME; without it the built-in placeholders judge the run. A `slo.json` in the working directory is **not** picked up silently any more. The report records where the objectives came from, a digest of them and, per verdict, the threshold, comparison and statistic |
| `-machineclass LABEL` | the class the report speaks for, printable ASCII, at most 64 characters. **Required for a usable report** |
| `-sharedclass yes\|no` | your statement that the class you measure is itself a shared machine or VM (a cloud instance). Default `no` = a dedicated class, for which a container or VM report never validates |
| `-seed n` | seed of the bots' behaviour (default 1): the same seed gives the same walks |
| `-loadavg x` | your statement of the load average at the start. The kit reads `/proc/loadavg` on Linux; Windows and macOS have none, so without this the report is refused (a quiet machine cannot be shown) |
| `-container yes\|no` | your statement whether this is a container or VM. Detected on Linux; when it cannot be told the kit assumes **yes**. `-container no` on a machine that LOOKS like a container is allowed but warned about and recorded in the report (`containerSource: operator-overrides-detection`) |
| `-botradius m` | bots stay within this many metres of their spawn point (default 25; the realm's real bounds are not readable) |

**Build id.** The report is bound to `SM_BUILD_ID` (set it in your build pipeline to something that changes with the code, for example the git commit), else `v` + the game version. With neither, or with a version string a new project starts with (`v0.1.0`, `v1.0`...) the id names no build, the kit prints why, and the report is refused (exit 10): every code state would otherwise have the same id and an old measurement would be accepted for a new build.

**Frame cap.** The objectives are multiples of the tick interval and what is measured is the cadence of FRAMES. A dedicated server's `HeadlessServer` sets `Application.targetFrameRate` to the tick rate and `vSyncCount` to 0; the kit records the tick rate, the frame cap and vSync in the report and the validator refuses a report whose cap is not the tick rate (a measurement at 100 fps on a 30 Hz tick can never fail the median objective). A report from a 20 Hz test is not accepted for a 60 Hz server: the tick rate is in the report.

The process must be a **dedicated server** (`-server` or batch mode). The server must have the City loaded and a Net Player Spawner with a player prefab. If it is not ready within 180 s the kit exits with code 14.

### Exit codes

| code | meaning |
|---|---|
| 0 | finished; report written; the validator accepts it for the machine class it names |
| 10 | finished; report written; the validator **refuses** it (reasons printed, among them an unusable build id): the numbers exist but cannot be applied. **In the Editor an exit code is not delivered** (leaving play mode only stops it; a batchmode Editor run keeps running): read the summary, or use a standalone server build |
| 11 | even the smallest step broke an objective (or proved nothing): nothing is claimed |
| 12 | a run failed (bots not spawned, exception, leak after teardown) or the kit crashed |
| 13 | bad arguments or an unusable slo file: nothing ran |
| 14 | the server or its world was not ready in time: nothing ran |
| 15 | the report could not be written |

(The game's own codes are 2 for configuration and 3 to 5 for the cluster; the kit stays clear of them.)

## 4. What each profile reaches

The bots are real player objects (the game's own player prefab, spawned with Fish-Net's `ServerManager.Spawn` into the City, exactly as `NetPlayerSpawner` does for a client) with **no owner and no connection**.

| profile | what it does | server code it reaches | what it skips |
|---|---|---|---|
| `movement` | random walk and waypoint loops around the spawn point, occasional jump, sprint | `NetPlayerMovement` builds its `MoveData` from the bot's scripted input (the one line added to that file, `ServerScriptedInput`) and then the ordinary Replicate and server step (`MovementStateMachine.Simulate`) | the network transport of the input and the reconcile to an owner |
| `combat` | finds the nearest living mob within 20 m, walks to melee range, attacks on the weapon's cooldown | `WeaponController.SetRemoteAim` and `WeaponController.ServerTapAttack`, the calls `NetWeaponCombat.CmdWeaponInput` makes right after it validated the RPC | the RPC guard, the token buckets, lag-compensation view. **The player prefab must carry an equipped weapon**; a bot without one only counts attempts (`noWeaponAttempts` in the sidecar) |
| `dungeon` | walks to the nearest open dungeon portal, enters, moves for 20 to 40 s, leaves, repeats. The load counts concurrent runs (one bot each) | `Portal.TryEnter` (what walking into the trigger calls), `DungeonSession.Exit` | the arrival hold that waits for a client's "floor built" (a bot has no client) |
| `mixed` | 4 movement, 5 combat, 1 dungeon bot in every ten | all of the above | |

A bot that dies is despawned and replaced (counted). **A profile that did not happen fails the run** (the run is flagged and the report refused): a combat run in which no bot ever started an attack, a dungeon run in which no bot ever entered a dungeon (a portal that refuses everybody proves nothing), a movement or mixed run in which the bots covered less than 0.25 m/s on average (they did not move: see the first human check in section 9). The dungeon load counts **distinct runs** alive, not bots: bots that share a run are one run, and a run whose distinct runs are below 95 % of its load is invalid. The role, seed and spawn point of a bot come from its **slot within the run** (`BotSlots`), so every run at the same load has the same mix.

**Bots never touch the character database.** The persistence layer attaches `PlayerPersistence` only in `NetLogin.OnPlayerSpawned`, which runs when `NetPlayerSpawner.PlayerSpawned` is raised for a connection. The kit spawns without raising it, so a bot gets no `PlayerPersistence`, opens no session and has no character id, hence no `PlayerKeys` key for the per-player stores. After every spawn the kit checks all three and records a failure if one is wrong. After every teardown it checks that no bot entity or persistence record is left.

## 5. What a session does

1. Waits for the server and the City; settles 2 s.
2. Runs `CalibrationBenchmark` (a fixed CPU loop; "this machine ran it in X ms") and records the machine (OS, CPU, cores, RAM, Unity version, scripting backend, development or release, machine class, container or VM) and the load average.
3. The **stepped ramp** (`RampPlan`): one run each at N/4, N/2, N and 2N, smallest first, stopping at the first step where an objective breaks (or where a run is invalid: a starved generator is a limit of the kit, not of the server). The claim is the largest step that held. An invalid step ABOVE the claim stays in the sidecar and is not written into the report (nor does its generator share count), so this documented path ends in a usable report; an invalid or failed run at or below the claim stays and the report is refused.
4. **Repeats** at the claimed load until there are `-runs` runs at exactly that load. If something broke above it, the first repeat is the **recovery run**: the claim is marked KNOWN only if it held again. A repeat that broke an objective makes the outcome `NotRecovered` (never "more may hold").
5. Every run is ramp (bots added), **steady state** (measured) and teardown (every bot despawned; leftovers are a failure).
6. Objectives are judged over the steady phase by the Telemetry `SloEvaluator`. The report is written atomically, read back and compared by digest; the validator's verdict and a human summary are printed.

## 6. How to read the output

* `report.json`: a `LoadReport` (schema 1). Per run: profile (`bots-...`), load, steady seconds, tick p50/p95/p99/max (**wall-clock milliseconds between main-thread frames**, measured with `Time.realtimeSinceStartupAsDouble` and counted in log buckets about 1.2 % wide: a 16 % wide bucket decided the verdict of a healthy server at half of all tick rates), GC allocation per frame, memory (Unity "Total Used Memory", else the process working set), operations the bots caused (`bot.spawn`, `bot.attack`, `bot.portalEnter`... wall milliseconds on the main thread), one verdict per objective (`pass`, `fail`, `noData`; **noData is never a pass**; with the threshold, comparison and statistic it was judged by), failures, and invalid flags. A counter that could not be measured is **null** in the report and named in the run's `unavailable` list (never a measured zero). The mean number of bots alive and acting is recorded, and a run's load is the number of bots really alive at the start and the end of the steady phase. The claim at the end: unit, scope, value, bound (`lower` or `known`), profile. The report also carries the tool, the tick rate, the frame cap and vSync, the objectives' source and digest, and how the container and load-average facts were decided.
* `report.json.summary.txt`: what held, the first objective that broke, whether the knee was found, the validator's verdict and reasons, and what the kit did not measure.
* `report.json.perf.json` (the sidecar): the per-second samples (bounded ring, newest 4096 per run), main-thread CPU, process CPU, client rendering counters (draw calls, batches, SetPass calls, triangles: **only meaningful in a development build or the Editor with a graphics device**; a headless server reports `null`), the generator's share, bot counters, and the list of counters that could not be read. **`null` means unavailable, never zero.**
* On a server capped at its tick rate the frame time is the cadence the server kept: p50 sits at the tick interval whether the server is idle or 90 % busy, and the objective breaks when frames start arriving late. **So a claim is the load at the knee, not a load with headroom** (see section 1). Main-thread CPU (needs "Frame Timing Stats" in Player Settings, usually nothing on a headless server) and process CPU show how busy it was.
* **Generator share**: the time the bots' own decisions took on the main thread divided by the steady wall time, or by the process CPU of the steady phase when the samples have it, whichever is LARGER (under a frame cap the wall time includes the sleep and would dilute it). The server calls the bots make (spawn, attack, portal entry) are counted as operations, not as generator cost.

## 7. Validity rules (all POLICY numbers, labelled; none is a measurement)

The validator (`LoadReportValidator`) refuses a report unless: schema and build id match (the id `unversioned` never matches); the environment descriptor is complete (a node or run claim needs a real Unity version such as `6000.0.23f1` and the scripting backend `Mono` or `IL2CPP`; a report written by the hub load generator, tool `loadsim`, can never carry a node or run claim); the calibration is present and not below the benchmark's own floor of 1e-6 ms; **at least 3 runs**, each **at least 60 s** of steady state; **no run flagged invalid or with failures**; **generator CPU share at most 70 %**; **load average at the start at most cores/2** (and measured); the machine class equals the target class and a container or VM does not validate a dedicated class; each claim has **at least 3 headline runs at exactly its load**, the **coefficient of variation of their tick p99 at most 15 %**, and no headline run that broke an objective or passed none; **no claim above 4000** (twice the kit's largest bot count). For a report of the kit (tool `capacity-kit`): the **tick rate** and the objectives' source are recorded, the **frame cap equals the tick rate with vSync off**, and in every headline run the **frame p99 is at most 1.5 x and the median at most 1.25 x the tick interval** (a laxer `slo.json` cannot make a server that misses its tick "hold"). Where a calibration of the running machine is given, it may not be more than 1.25 times slower than the report's; the Editor menu measures it when you apply.

The kit's own policy numbers: ramp shape N/4, N/2, N, 2N; 10 s ramp; 60 s steady; bots' radius 25 m; the built-in objectives (`node_tick_p99 <= 1.25 x tick interval`, `node_tick_p50 <= 1.10 x tick interval`, placeholders until you give an `slo.json`); the mix of 4/5/1; a run counts only with at least **95 %** of its bots alive at the start and the end of the steady phase and alive and acting on average (`RunRecorder.MinAliveFraction`); the ramp may take **30 s** beyond `-ramp` before the run fails (`RunRecorder.RampSlackSeconds`); a movement or mixed run needs a mean speed of **0.25 m/s** (`RunRecorder.MinMeanSpeedMetresPerSecond`); the headline cadence limits of 1.5 x and 1.25 x and the claim ceiling of 4000 above. Replace them with numbers your game design supports.

## 8. Apply a report (a person, not the kit)

Menu **Set Target Machine Class...** (the class your game server runs on and whether it is a dedicated machine: **you** say it, the report cannot) and **Apply Report To Capacity File** (re-validates the report against that target with this machine's calibration, shows the tool, the load profile, that the evidence is bots without a connection, the development-build flag, the objectives, tick rate and frame cap, the claim, the bound kind, the default 20 % margin and the resulting limit, and states that **you accept responsibility**). Applying lifts the governor's ceiling from the placeholder to the claim less the margin; the governor only **clamps** what is configured, so the server accepts more only if you also configure a higher number (for example `NetBootstrap.maxPlayers`). A report of another load profile never replaces the stricter one: both stay and the smallest ceiling wins. The file never holds more than 16 reports (the oldest of another class is dropped with a warning when it would), **Print capacity doctor** (prints the profile and the bots-without-connection note next to every validated limit), **Open last report**. The file is `capacity.json` in the project folder; its digests are checksums, not signatures (they catch typos and truncation, not an operator). **The game does not read `capacity.json` yet**: the startup glue that feeds it to the governor is not written. Until it is, the numbers are a record, not a limit.

## 9. A human must check in the Unity Editor (V2: type-checked against stubs only)

1. `NetPlayerMovement.ServerScriptedInput`: that Fish-Net 4 calls `PerformReplicate(BuildMoveData())` for a **spawned object with no owner** on the server and runs the data it is given (Fish-Net's server-controlled object path). If it does not, the bots stand still: the `movement` profile's frame times would then be meaningless (look at the bots' positions in the Scene view).
2. `Owner.IsValid` on an unowned object (used in that one edit) and `IsServerStarted`.
3. The player prefab has `NetPlayerMovement`, a `CombatEntity` and, for `combat`, a `WeaponController` with an equipped weapon; the City has mobs for `combat` and an open dungeon portal for `dungeon`.
4. `ServerManager.Spawn(nob, null, scene)` with a null owner, and `ServerManager.Despawn(nob, DespawnType.Destroy)`.
5. Profiler counters: `ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory" | "GC Used Memory" | "System Used Memory" | "GC Allocated In Frame")` and `(ProfilerCategory.Render, "Draw Calls Count" | "Batches Count" | "SetPass Calls Count" | "Triangles Count")`. A name that does not exist in your Unity gives `null` (and a line "not measured" in the log), not an error.
6. `FrameTimingManager.CaptureFrameTimings()` and `GetLatestTimings(1, timings)` with `cpuMainThreadFrameTime` (needs Frame Timing Stats enabled).
7. The Editor menu: `PlayerSettings.Get/SetScriptingDefineSymbols(NamedBuildTarget)` (the menu reads `NamedBuildTarget.Server` when `EditorUserBuildSettings.standaloneBuildSubtarget` is `Server`: check that the define lands in the list a Dedicated Server build reads), `EditorUserBuildSettings.activeBuildTarget`, `EditorSceneManager.playModeStartScene`, `SessionState`, `EditorPrefs`, `EditorUtility.OpenFilePanel`, `EditorApplication.delayCall` and `isPlayingOrWillChangePlaymode` (the menu erases its one-launch arguments when play mode is refused, and the runner ignores arguments older than a minute), `EditorWindow` and `EditorGUILayout.Toggle` (the target window).
7a. `Time.realtimeSinceStartupAsDouble` as the frame clock (instead of `unscaledDeltaTime`, which may be limited by `Time.maximumDeltaTime`); `Application.targetFrameRate` and `QualitySettings.vSyncCount` are what `HeadlessServer` sets on a server: check the "frame cap" line the kit prints at the start.
7b. Profiler counters: that `GC Allocated In Frame` is in **bytes** (the report says bytes), and that a counter name that does not exist gives `ProfilerRecorder.Valid == false`. `FrameTimingManager` needs "Frame Timing Stats"; when it returns nothing for 300 frames the kit says so in the unavailable list.
7c. `File.GetAttributes(path) & FileAttributes.ReparsePoint` reports a symbolic link on Mono (the safe writer refuses to overwrite one); `Application.Quit(code)` is honoured by standalone players only.
8. **Fish-Net traffic statistics** (`FishNetTrafficProbe.Attach`): off by default. The one marked line names `manager.StatisticsManager.NetworkTraffic` from memory of Fish-Net 4. If you verify it (the byte counts may be `ulong`: the accumulation uses an unchecked cast), add the define `SM_LOADTEST_FISHNET_STATS`. Even then it counts only real clients: the bots have no connection. The only other network numbers the repository keeps are the `NetPayloadBudget` refusal counters, which the sidecar copies.
9. IL2CPP: `System.Diagnostics.Process` (process CPU and working set) is used inside try/catch; on a platform that refuses it those numbers are `null`.
10. Compile once with `SM_LOADTEST` and once without; the second must be unchanged. Run the `LoadTest*Tests` in the Test Runner (they need `SM_LOADTEST`).

## 10. Files

`Core/` is pure C# (no Unity types): `LoadTestOptions` (command line), `RampPlan` (ramp and the Known rule), `BotBrain` (decisions, seeded), `PerfCore` (aggregator, bounded ring, histogram, operation timers), `RunRecorder` (a run's numbers and its sidecar record), `LoadTestSlo` (objectives and verdicts through the Telemetry evaluator), `LoadTestReport` (exit codes, report builder, summary), `LoadTestBuildId`, `BotSlots` (a bot's slot within a run). The safe file writer is `Networking/Core/Capacity/SafeFileWriter.cs` (a new temporary file next to the target, no link followed, the full path printed first). Unity side: `PerfSampler` (+ driver), `ServerBotPlayers`, `LoadTestRunner`, `FishNetTrafficProbe`. Editor: `EditorTools/Networking/LoadTestMenu.cs`. The one edit outside this folder is `ServerScriptedInput` in `Networking/Runtime/Movement/NetPlayerMovement.cs` (compiled only with the define).
