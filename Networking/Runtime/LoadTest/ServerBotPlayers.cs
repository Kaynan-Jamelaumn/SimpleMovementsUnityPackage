#if SM_LOADTEST && FISHNET
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FishNet.Managing;
using FishNet.Object;
using HubWorld;
using ProceduralDungeon;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GameNet.LoadTest
{
    /// <summary>Marks a player object as a load-test bot. It is added by <see cref="ServerBotPlayers"/> and nothing else; it lets any code that must never touch a bot (a store, a ranking, a log) ask <see cref="IsBot"/>.</summary>
    [AddComponentMenu("")]
    public sealed class LoadTestBot : MonoBehaviour
    {
        public int Index;

        public static bool IsBot(GameObject go) => go != null && go.GetComponentInParent<LoadTestBot>() != null;
    }

    /// <summary>
    /// SERVER-SIDE simulated players for the capacity kit. They are real player objects (the game's own player prefab from <see cref="NetPlayerSpawner"/>, spawned by Fish-Net's <c>ServerManager.Spawn</c> into the City exactly like a real player's)
    /// with NO connection and NO owner. What that means, precisely:
    /// <list type="bullet">
    /// <item><b>Movement</b>: the bot's scripted input goes into <c>NetPlayerMovement.ServerScriptedInput</c>, which the movement reads in the place where an owning client's devices are read; from there it is the ordinary Replicate path and the ordinary server step
    /// (<c>MovementStateMachine.Simulate</c>). The only thing skipped is the network transport of the input (there is no client).</item>
    /// <item><b>Combat</b>: the bot attacks the nearest living mob in range with <c>WeaponController.ServerTapAttack</c>, the call <c>NetWeaponCombat.CmdWeaponInput</c> makes right after it has checked the RPC. The RPC guard, the token buckets and the lag-compensation
    /// view are skipped (there is no RPC). The weapon must be on the player prefab; a bot without one only counts attempts.</item>
    /// <item><b>Dungeon</b>: the bot walks to the nearest open dungeon portal and calls <c>Portal.TryEnter</c> (the call walking into the trigger makes), moves inside, and leaves with <c>DungeonSession.Exit</c>. No arrival hold waits for a client (the bot has none).</item>
    /// </list>
    /// What a real player costs and a bot does not: reading and writing network messages, serialising observer RPCs and SyncVars for a client, the reconcile sent back to its owner, the login and persistence work. Bots therefore UNDERSTATE the cost of a player.
    /// <para><b>No persistence.</b> The persistence layer attaches <c>PlayerPersistence</c> to a player only in <c>NetLogin.OnPlayerSpawned</c>, which runs when <see cref="NetPlayerSpawner.PlayerSpawned"/> is raised for a CONNECTION. The kit spawns without raising it, so a bot never gets a
    /// <c>PlayerPersistence</c>, never opens a session, and has no character id, hence no <c>PlayerKeys</c> key for the per-player stores. After every spawn the kit asserts all three and records a failure if one is violated.</para>
    /// All the bots' own decisions (<see cref="BotBrain"/>, the scans for a mob or a portal) are timed with a Stopwatch and counted as the GENERATOR's cost; the server calls they make (spawn, attack, portal entry, exit) are timed separately as operations and are not part of that share.
    /// </summary>
    public sealed class ServerBotPlayers
    {
        public const float AggroRange = 20f;
        public const float SenseIntervalSeconds = 0.5f;
        public const float RespawnDelaySeconds = 2f;

        public sealed class Bot
        {
            public int Index;
            public NetworkObject Nob;
            public GameObject Root;
            public CombatEntity Entity;
            public NetPlayerMovement Movement;
            public WeaponController Weapons;
            public BotBrain Brain;
            public MovementInput Input;
            public DungeonRun Run;
            public Portal Portal;
            public Vector3 Center;
            public float NextSense;
            public float DeadSince = -1f;
            public CombatEntity Target;
            public Vector3 LastPos;
            public bool HasLast;
        }

        private readonly NetworkManager manager;
        private readonly NetPlayerSpawner spawner;
        private readonly LoadTestOptions options;
        private readonly List<Bot> bots = new List<Bot>();
        private readonly List<Bot> replace = new List<Bot>();
        private readonly BotSlots slots = new BotSlots();
        private readonly HashSet<DungeonRun> distinctRuns = new HashSet<DungeonRun>();
        private bool noPortalWarned;
        private float clock;
        private bool exceptionLogged;

        /// <summary>The recorder of the run in progress: operation times, counters and failures go there.</summary>
        public RunRecorder Recorder { get; set; }

        public int Count => bots.Count;
        public IReadOnlyList<Bot> Bots => bots;

        /// <summary>The number of player entities that existed before the first bot (kept for the report; the leak check no longer subtracts it: a real player who joins or leaves during the teardown must not make a leak or hide one).</summary>
        public int BaselinePlayers { get; set; }

        /// <summary>Starts a run: the bots of this run take slot 0, 1, 2... again, so every run at the same load has the same roles, seeds and spawn points.</summary>
        public void BeginRun() => slots.BeginRun();

        public ServerBotPlayers(NetworkManager manager, NetPlayerSpawner spawner, LoadTestOptions options)
        {
            this.manager = manager;
            this.spawner = spawner;
            this.options = options;
        }

        /// <summary>Can bots be spawned now? The server runs, the City is loaded, the player prefab is known.</summary>
        public bool IsReady(out string why)
        {
            why = "";
            if (manager == null || !manager.ServerManager.Started)
                why = "the server is not started";
            else if (spawner == null || spawner.playerPrefab == null)
                why = "there is no Net Player Spawner with a player prefab in the scene";
            else if (RealmScene.Find(RealmKind.City) == null)
                why = "the City scene is not loaded yet";
            return why.Length == 0;
        }

        // ------------------------------------------------------------------ spawn and remove

        /// <summary>Spawns one bot in the City through the same Fish-Net calls NetPlayerSpawner uses for a client. False and a reason when it could not.</summary>
        public bool SpawnOne(out string why)
        {
            why = "";
            if (!IsReady(out why))
                return false;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                RealmScene city = RealmScene.Find(RealmKind.City);
                int index = slots.Next();
                Pose pose = city.SpawnPose(index % 12);
                NetworkObject nob = manager.GetPooledInstantiated(spawner.playerPrefab, pose.position, pose.rotation, true);
                UnityEngine.SceneManagement.Scene scene = city.Scene;
                if (scene.IsValid() && nob.gameObject.scene != scene)
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(nob.gameObject, scene);
                var marker = nob.gameObject.AddComponent<LoadTestBot>();
                marker.Index = index;
                nob.gameObject.name = "Bot " + index;
                manager.ServerManager.Spawn(nob, null, scene); // NO connection and NO owner; NetPlayerSpawner.PlayerSpawned is NOT raised (that is what attaches persistence)
                Bot bot = Describe(nob, index, pose.position);
                if (bot == null)
                {
                    why = "the spawned player has no combat entity";
                    manager.ServerManager.Despawn(nob, DespawnType.Destroy);
                    return false;
                }
                CheckNoPersistence(bot);
                bots.Add(bot);
                if (Recorder != null)
                {
                    Recorder.Bots.Spawned++;
                    if (bots.Count > Recorder.Bots.PeakBots)
                        Recorder.Bots.PeakBots = bots.Count;
                }
                return true;
            }
            catch (Exception e)
            {
                why = "spawning a bot threw " + e.GetType().Name + ": " + e.Message;
                Debug.LogException(e);
                return false;
            }
            finally
            {
                Recorder?.Op("bot.spawn").Add(Ms(t0));
            }
        }

        private Bot Describe(NetworkObject nob, int index, Vector3 at)
        {
            GameObject nobRoot = nob.gameObject;
            NetPlayer net = nobRoot.GetComponent<NetPlayer>();
            CombatEntity entity = net != null ? net.Entity : null;
            if (entity == null)
                entity = CombatEntity.Resolve(nobRoot);
            if (entity == null)
                return null;
            GameObject mover = PlayerLocator.MovableRoot(entity) ?? nobRoot;
            var bot = new Bot
            {
                Index = index,
                Nob = nob,
                Root = mover,
                Entity = entity,
                Movement = nobRoot.GetComponent<NetPlayerMovement>(),
                Weapons = nobRoot.GetComponentInChildren<WeaponController>(true),
                Center = at,
                NextSense = clock + (index % 10) * (SenseIntervalSeconds / 10f),
            };
            bot.Brain = new BotBrain(options.Seed, index, BotMix.RoleFor(options.Profile, index), at.x, at.z, (float)options.BotRadius);
            if (bot.Movement != null)
                bot.Movement.ServerScriptedInput = () => bot.Input;
            else
                Recorder?.Fail("the player prefab has no NetPlayerMovement: bots cannot move");
            return bot;
        }

        private void CheckNoPersistence(Bot bot)
        {
            // the three guards the class comment names: no PlayerPersistence component, none registered, no per-player key
            bool bad = bot.Nob.GetComponent<PlayerPersistence>() != null || PlayerPersistence.Of(bot.Entity) != null || PlayerKeys.Of(bot.Entity) != null;
            if (!bad)
                return;
            if (Recorder != null)
            {
                Recorder.Bots.PersistenceViolations++;
                Recorder.Fail("a bot has persistence state (component, session or player key): bots must never be stored");
            }
        }

        /// <summary>Removes one bot cleanly: its dungeon run is left, its input hook is cleared and the network object is despawned (destroyed).</summary>
        public void Despawn(Bot bot)
        {
            if (bot == null)
                return;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                bots.Remove(bot);
                if (bot.Run != null && bot.Run.State != DungeonRunState.Ended)
                    DungeonSession.Exit(bot.Run, false);
                bot.Run = null;
                if (bot.Movement != null)
                    bot.Movement.ServerScriptedInput = null;
                if (bot.Nob != null && manager != null && manager.ServerManager.Started)
                    manager.ServerManager.Despawn(bot.Nob, DespawnType.Destroy);
                if (Recorder != null)
                    Recorder.Bots.Despawned++;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Recorder?.Fail("removing a bot threw " + e.GetType().Name);
            }
            finally
            {
                Recorder?.Op("bot.despawn").Add(Ms(t0));
            }
        }

        /// <summary>Removes every bot. Returns the number removed.</summary>
        public int DespawnAll()
        {
            int n = bots.Count;
            for (int i = bots.Count - 1; i >= 0; i--)
                Despawn(bots[i]);
            return n;
        }

        /// <summary>After a teardown: what is left of the bots in the game's own registries (empty = nothing leaked). Destroyed objects disappear at the end of the frame, so call it a moment after <see cref="DespawnAll"/>.</summary>
        public string LeakReport()
        {
            // count the bots themselves: player entities that still exist and carry the bot marker (a real player who joins or leaves meanwhile changes nothing)
            int left = 0;
            foreach (CombatEntity e in CombatEntity.Players)
                if (e != null && LoadTestBot.IsBot(e.gameObject))
                    left++;
            var parts = new List<string>();
            if (left > 0)
                parts.Add(left + " bot player entit" + (left == 1 ? "y" : "ies") + " still registered");
            int persisted = 0;
            foreach (PlayerPersistence p in PlayerPersistence.All)
                if (p != null && LoadTestBot.IsBot(p.gameObject))
                    persisted++;
            if (persisted > 0)
                parts.Add(persisted + " bot(s) still registered with persistence");
            return string.Join("; ", parts.ToArray());
        }

        // ------------------------------------------------------------------ the tick

        /// <summary>
        /// Runs every bot's decisions for one frame and carries out what they ask for through the game's server code. The time of the decisions and scans goes to the recorder as the generator's cost; the time of the server calls goes to their operation timers.
        /// </summary>
        public void Tick(float dt)
        {
            if (bots.Count == 0)
                return;
            clock += dt;
            long frameStart = Stopwatch.GetTimestamp();
            double serverMs = 0;
            double moved = 0;
            int active = 0;
            replace.Clear();
            for (int i = 0; i < bots.Count; i++)
            {
                Bot b = bots[i];
                try
                {
                    if (b.Root == null || b.Entity == null)
                    {
                        replace.Add(b);
                        continue;
                    }
                    if (b.Entity.IsDead || b.Entity.IsIncapacitated)
                    {
                        if (b.DeadSince < 0)
                        {
                            b.DeadSince = clock;
                            if (Recorder != null)
                                Recorder.Bots.Deaths++;
                        }
                        if (clock - b.DeadSince >= RespawnDelaySeconds)
                            replace.Add(b);
                        b.Input = default;
                        continue;
                    }
                    b.DeadSince = -1f;
                    active++;
                    Vector3 pos = b.Root.transform.position;
                    if (b.HasLast)
                    {
                        float dx = pos.x - b.LastPos.x, dz = pos.z - b.LastPos.z;
                        float step = Mathf.Sqrt(dx * dx + dz * dz);
                        if (step < 50f) // a teleport (a dungeon, a respawn) is not walking
                            moved += step;
                    }
                    b.LastPos = pos;
                    b.HasLast = true;
                    if (clock >= b.NextSense)
                        Sense(b, pos);
                    b.Brain.Step(dt, pos.x, pos.z);
                    BotIntent intent = b.Brain.Intent;
                    b.Input = new MovementInput
                    {
                        Move = new Vector2(intent.MoveX, intent.MoveY),
                        Sprint = intent.Sprint,
                        JumpPressed = intent.JumpPressed,
                        RotateWithCamera = intent.RotateWithCamera,
                        CameraYaw = intent.CameraYawDegrees,
                        CameraPitch = 0f,
                    };
                    if (b.Brain.WantAttack)
                        serverMs += Attack(b, pos);
                    if (b.Brain.WantEnterPortal)
                        serverMs += EnterPortal(b, pos);
                    else if (b.Brain.WantLeaveDungeon)
                        serverMs += LeaveDungeon(b, pos);
                }
                catch (Exception e)
                {
                    // one bad bot must not repeat its exception in Unity's log every frame while the run goes on as if nothing happened: count it, fail the run once, log once
                    b.Input = default;
                    Recorder?.NoteBotException(e.GetType().Name + ": " + e.Message);
                    if (!exceptionLogged)
                    {
                        exceptionLogged = true;
                        Debug.LogException(e);
                    }
                }
            }
            double totalMs = Ms(frameStart);
            if (Recorder != null)
            {
                Recorder.AddGeneratorMs(Math.Max(0, totalMs - serverMs));
                distinctRuns.Clear();
                for (int i = 0; i < bots.Count; i++)
                    if (bots[i].Run != null && bots[i].Run.State != DungeonRunState.Ended)
                        distinctRuns.Add(bots[i].Run);
                Recorder.AddBotFrame(dt, active, distinctRuns.Count, moved);
            }
            for (int i = 0; i < replace.Count; i++)
                Replace(replace[i]);
            replace.Clear();
        }

        private void Replace(Bot dead)
        {
            Despawn(dead);
            if (Recorder != null)
                Recorder.Bots.Respawns++;
            if (!SpawnOne(out string why))
            {
                if (Recorder != null)
                {
                    Recorder.Bots.SpawnFailures++;
                    Recorder.Fail("replacing a dead bot failed: " + why);
                }
            }
        }

        // what the bot sees, twice a second (a scan of every combat entity or portal is not done every frame)
        private void Sense(Bot b, Vector3 pos)
        {
            b.NextSense = clock + SenseIntervalSeconds;
            if ((pos - b.Center).magnitude > b.Brain.Radius * 3f)
            {
                b.Center = pos; // the bot was moved far away (a dungeon, a return trip): walk around where it is now
                b.Brain.Recenter(pos.x, pos.z);
            }
            if (b.Run != null && b.Run.State == DungeonRunState.Ended)
            {
                b.Run = null;
                b.Brain.NotifyLeft(pos.x, pos.z);
            }
            switch (b.Brain.Role)
            {
                case BotRole.Combat:
                {
                    CombatEntity best = null;
                    float bestSqr = AggroRange * AggroRange;
                    IReadOnlyList<CombatEntity> all = CombatEntity.All;
                    for (int i = 0; i < all.Count; i++)
                    {
                        CombatEntity e = all[i];
                        if (e == null || e.Kind != CombatEntity.EntityKind.Mob || !e.IsAlive || !MobRealms.CanInteract(b.Entity, e))
                            continue;
                        Vector3 d = e.Position - pos;
                        float sqr = d.x * d.x + d.z * d.z;
                        if (sqr < bestSqr)
                        {
                            bestSqr = sqr;
                            best = e;
                        }
                    }
                    Vector3 at = best != null ? best.Position : pos;
                    b.Brain.SetTarget(best != null, at.x, at.z);
                    b.Target = best;
                    break;
                }
                case BotRole.Dungeon:
                {
                    if (b.Brain.InDungeon)
                        break;
                    Portal best = null;
                    float bestSqr = float.MaxValue;
                    IReadOnlyList<Portal> portals = Portal.All;
                    for (int i = 0; i < portals.Count; i++)
                    {
                        Portal p = portals[i];
                        if (p == null || !p.LeadsToDungeon || !p.IsOpen)
                            continue;
                        Vector3 d = p.transform.position - pos;
                        float sqr = d.x * d.x + d.z * d.z;
                        if (sqr < bestSqr)
                        {
                            bestSqr = sqr;
                            best = p;
                        }
                    }
                    b.Portal = best;
                    Vector3 at = best != null ? best.transform.position : pos;
                    b.Brain.SetPortal(best != null, at.x, at.z);
                    if (best == null && !noPortalWarned)
                    {
                        noPortalWarned = true;
                        Recorder?.Fail("no open dungeon portal was found in the loaded scenes: the dungeon behaviour cannot run (the bot only wanders)");
                    }
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ the real server calls

        private double Attack(Bot b, Vector3 pos)
        {
            if (Recorder != null)
                Recorder.Bots.AttackCalls++;
            if (b.Weapons == null || b.Weapons.EquippedWeapon == null || b.Target == null)
            {
                if (Recorder != null)
                    Recorder.Bots.NoWeaponAttempts++;
                return 0;
            }
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                Vector3 origin = b.Entity.Center;
                Vector3 dir = (b.Target.Center - origin).normalized;
                b.Weapons.SetRemoteAim(origin, dir);
                if (b.Weapons.ServerTapAttack(AttackType.Normal) && Recorder != null)
                    Recorder.Bots.AttacksStarted++;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Recorder?.Fail("a bot attack threw " + e.GetType().Name);
            }
            double ms = Ms(t0);
            Recorder?.Op("bot.attack").Add(ms);
            return ms;
        }

        private double EnterPortal(Bot b, Vector3 pos)
        {
            long t0 = Stopwatch.GetTimestamp();
            bool ok = false;
            try
            {
                ok = b.Portal != null && b.Portal.TryEnter(b.Root);
                b.Run = ok ? DungeonSession.RunOf(b.Root) : null;
                ok = ok && b.Run != null;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Recorder?.Fail("entering a dungeon threw " + e.GetType().Name);
            }
            double ms = Ms(t0);
            Recorder?.Op("bot.portalEnter").Add(ms);
            if (Recorder != null)
            {
                if (ok)
                    Recorder.Bots.PortalEntries++;
                else
                    Recorder.Bots.PortalRefusals++;
            }
            b.Brain.NotifyEntered(ok, pos.x, pos.z);
            return ms;
        }

        private double LeaveDungeon(Bot b, Vector3 pos)
        {
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                if (b.Run != null && b.Run.State != DungeonRunState.Ended)
                    DungeonSession.Exit(b.Run, false);
                b.Run = null;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Recorder?.Fail("leaving a dungeon threw " + e.GetType().Name);
            }
            double ms = Ms(t0);
            Recorder?.Op("bot.dungeonExit").Add(ms);
            if (Recorder != null)
                Recorder.Bots.DungeonExits++;
            b.Brain.NotifyLeft(pos.x, pos.z);
            return ms;
        }

        private static double Ms(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
    }
}
#endif
