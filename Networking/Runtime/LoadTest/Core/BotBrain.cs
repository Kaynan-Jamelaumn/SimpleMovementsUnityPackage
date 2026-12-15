#if SM_LOADTEST
using System;

namespace GameNet.LoadTest
{
    public enum BotRole
    {
        Movement = 0,
        Combat = 1,
        Dungeon = 2,
    }

    public enum BotPhase
    {
        Wander = 0,
        ToPortal = 1,
        EnterRequest = 2,
        Inside = 3,
        LeaveRequest = 4,
    }

    /// <summary>The fixed mix of the <c>mixed</c> profile and how a profile gives roles to bot indexes. POLICY (a shape), not a measurement: 4 movement, 5 combat, 1 dungeon in every ten bots.</summary>
    public static class BotMix
    {
        private static readonly BotRole[] Pattern =
        {
            BotRole.Movement, BotRole.Combat, BotRole.Movement, BotRole.Combat, BotRole.Combat, BotRole.Movement, BotRole.Combat, BotRole.Dungeon, BotRole.Movement, BotRole.Combat,
        };

        public static BotRole RoleFor(LoadProfile profile, int index)
        {
            switch (profile)
            {
                case LoadProfile.Movement: return BotRole.Movement;
                case LoadProfile.Combat: return BotRole.Combat;
                case LoadProfile.Dungeon: return BotRole.Dungeon;
                default: return Pattern[((index % Pattern.Length) + Pattern.Length) % Pattern.Length];
            }
        }
    }

    /// <summary>A small seeded generator (SplitMix64): the same seed gives the same bot behaviour on every machine and in every run.</summary>
    public sealed class BotRandom
    {
        private ulong state;

        public BotRandom(int seed, int stream)
        {
            state = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + (ulong)(uint)stream * 0xBF58476D1CE4E5B9UL + 0x94D049BB133111EBUL);
            Next();
            Next();
        }

        public ulong Next()
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>0 (inclusive) to 1 (exclusive).</summary>
        public double NextDouble() => (Next() >> 11) * (1.0 / 9007199254740992.0);

        public float Range(float min, float max) => (float)(min + (max - min) * NextDouble());
    }

    /// <summary>What a bot asks the movement for in one tick: exactly the fields of the game's own <c>MovementInput</c>, as plain numbers (the Unity side copies them).</summary>
    public struct BotIntent
    {
        public float MoveX;
        public float MoveY;
        public float CameraYawDegrees;
        public bool Sprint;
        public bool JumpPressed;
        public bool RotateWithCamera;
    }

    /// <summary>
    /// The decisions of one simulated player, with no Unity types: where to walk, when to attack, when to enter and leave a dungeon. The Unity side (ServerBotPlayers) feeds it the bot's position and what it sees (nearest mob, nearest portal) and carries
    /// out what it asks for through the game's own server code. Deterministic for a given seed and index. The distances and intervals are POLICY (the shape of the behaviour), not measurements.
    /// </summary>
    public sealed class BotBrain
    {
        public const float ArrivalRadius = 1.5f;
        public const float StopDistance = 1.8f;
        public const float AttackRange = 3.0f;
        public const float PortalRange = 2.5f;
        public const float AttackIntervalSeconds = 0.9f;
        public const float StuckSeconds = 3f;
        public const float StuckMetres = 0.25f;
        public const float EnterTimeoutSeconds = 6f;

        private readonly BotRandom rng;
        private readonly bool waypointLoop;
        private readonly float[] loopX = new float[5];
        private readonly float[] loopZ = new float[5];
        private int loopIndex;
        private float centerX, centerZ, radius;
        private float targetX, targetZ;
        private bool hasWaypoint;
        private float stuckTimer, lastX, lastZ;
        private bool positioned;
        private float jumpClock;
        private float attackTimer;
        private float phaseTimer;
        private float enterWait;
        private bool hasTarget, hasPortal;
        private float mobX, mobZ, portalX, portalZ;

        public BotRole Role { get; }
        public int Index { get; }
        public BotPhase Phase { get; private set; } = BotPhase.Wander;
        public BotIntent Intent { get; private set; }
        /// <summary>True for exactly one <see cref="Step"/>: the cooldown allows an attack on the current target now.</summary>
        public bool WantAttack { get; private set; }
        /// <summary>True while the bot stands at a portal and asks to enter it (the driver answers with <see cref="NotifyEntered"/>).</summary>
        public bool WantEnterPortal => Phase == BotPhase.EnterRequest;
        /// <summary>True while the bot asks to leave its dungeon run (the driver answers with <see cref="NotifyLeft"/>).</summary>
        public bool WantLeaveDungeon => Phase == BotPhase.LeaveRequest;
        public bool InDungeon => Phase == BotPhase.Inside || Phase == BotPhase.LeaveRequest;
        public float Radius => radius;

        public BotBrain(int seed, int index, BotRole role, float centerX, float centerZ, float radius)
        {
            Index = index;
            Role = role;
            rng = new BotRandom(seed, index);
            waypointLoop = (index & 1) == 1;
            this.centerX = centerX;
            this.centerZ = centerZ;
            this.radius = radius < 3 ? 3 : radius;
            for (int i = 0; i < loopX.Length; i++)
            {
                double a = (i + rng.NextDouble() * 0.6) * (2 * Math.PI / loopX.Length);
                float r = rng.Range(0.35f * this.radius, this.radius);
                loopX[i] = centerX + (float)Math.Sin(a) * r;
                loopZ[i] = centerZ + (float)Math.Cos(a) * r;
            }
            phaseTimer = role == BotRole.Dungeon ? rng.Range(0.5f, 3f) : 0;
        }

        /// <summary>What the bot sees: the nearest mob it could attack (position), or none.</summary>
        public void SetTarget(bool has, float x, float z)
        {
            hasTarget = has;
            mobX = x;
            mobZ = z;
        }

        /// <summary>The nearest open dungeon portal (position), or none.</summary>
        public void SetPortal(bool has, float x, float z)
        {
            hasPortal = has;
            portalX = x;
            portalZ = z;
        }

        /// <summary>The driver tried the portal. A success starts the stay inside; a refusal goes back to wandering for a while.</summary>
        public void NotifyEntered(bool ok, float x, float z)
        {
            if (Phase != BotPhase.EnterRequest)
                return;
            if (ok)
            {
                Phase = BotPhase.Inside;
                phaseTimer = rng.Range(20f, 40f);
                Recenter(x, z);
            }
            else
            {
                Phase = BotPhase.Wander;
                phaseTimer = rng.Range(4f, 8f);
            }
        }

        /// <summary>The bot is out of its dungeon (it left, the run ended, or it was never in one): back to wandering, with a pause before the next trip.</summary>
        public void NotifyLeft(float x, float z)
        {
            Phase = BotPhase.Wander;
            phaseTimer = rng.Range(4f, 10f);
            Recenter(x, z);
        }

        public void Recenter(float x, float z)
        {
            centerX = x;
            centerZ = z;
            hasWaypoint = false;
            for (int i = 0; i < loopX.Length; i++)
            {
                double a = (i + rng.NextDouble() * 0.6) * (2 * Math.PI / loopX.Length);
                float r = rng.Range(0.35f * radius, radius);
                loopX[i] = x + (float)Math.Sin(a) * r;
                loopZ[i] = z + (float)Math.Cos(a) * r;
            }
        }

        /// <summary>Advances the bot by <paramref name="dt"/> seconds at position (<paramref name="x"/>, <paramref name="z"/>).</summary>
        public void Step(float dt, float x, float z)
        {
            WantAttack = false;
            if (!(dt > 0) || float.IsNaN(x) || float.IsNaN(z))
                return;
            if (dt > 0.5f)
                dt = 0.5f;
            if (!positioned)
            {
                positioned = true;
                lastX = x;
                lastZ = z;
            }
            jumpClock += dt;
            if (attackTimer > 0)
                attackTimer -= dt;
            if (phaseTimer > 0)
                phaseTimer -= dt;

            bool jump = false;
            if (jumpClock > 1f)
            {
                jumpClock = 0;
                jump = rng.NextDouble() < 0.05;
            }

            switch (Phase)
            {
                case BotPhase.ToPortal:
                    if (!hasPortal)
                    {
                        Phase = BotPhase.Wander;
                        phaseTimer = rng.Range(2f, 5f);
                        goto default;
                    }
                    if (Dist(x, z, portalX, portalZ) <= PortalRange)
                    {
                        Phase = BotPhase.EnterRequest;
                        enterWait = 0;
                        Stand(x, z);
                        return;
                    }
                    Walk(x, z, portalX, portalZ, true, jump);
                    return;
                case BotPhase.EnterRequest:
                    enterWait += dt;
                    if (enterWait > EnterTimeoutSeconds)
                    {
                        Phase = BotPhase.Wander; // the driver never answered: do not stand here forever
                        phaseTimer = rng.Range(4f, 8f);
                    }
                    Stand(x, z);
                    return;
                case BotPhase.LeaveRequest:
                    enterWait += dt;
                    if (enterWait > EnterTimeoutSeconds)
                    {
                        Phase = BotPhase.Wander;
                        phaseTimer = rng.Range(4f, 8f);
                    }
                    Stand(x, z);
                    return;
                case BotPhase.Inside:
                    if (phaseTimer <= 0)
                    {
                        Phase = BotPhase.LeaveRequest;
                        enterWait = 0;
                        Stand(x, z);
                        return;
                    }
                    Wander(dt, x, z, jump);
                    return;
                default:
                    break;
            }

            // Wander phase
            if (Role == BotRole.Dungeon && phaseTimer <= 0 && hasPortal)
            {
                Phase = BotPhase.ToPortal;
                Walk(x, z, portalX, portalZ, true, jump);
                return;
            }
            if (Role == BotRole.Combat)
            {
                if (hasTarget)
                {
                    float d = Dist(x, z, mobX, mobZ);
                    if (d <= AttackRange && attackTimer <= 0)
                    {
                        WantAttack = true;
                        attackTimer = AttackIntervalSeconds * rng.Range(0.9f, 1.1f);
                    }
                    if (d <= StopDistance)
                        Face(x, z, mobX, mobZ);
                    else
                        Walk(x, z, mobX, mobZ, false, jump);
                    return;
                }
            }
            Wander(dt, x, z, jump);
        }

        // ------------------------------------------------------------------ movement

        private void Wander(float dt, float x, float z, bool jump)
        {
            // stuck check, once the bot has had time to move
            stuckTimer += dt;
            if (stuckTimer >= StuckSeconds)
            {
                if (Dist(x, z, lastX, lastZ) < StuckMetres)
                {
                    hasWaypoint = false;
                    jump = true;
                }
                lastX = x;
                lastZ = z;
                stuckTimer = 0;
            }
            if (!hasWaypoint || Dist(x, z, targetX, targetZ) <= ArrivalRadius)
                NextWaypoint(x, z);
            Walk(x, z, targetX, targetZ, (Index % 3) == 0, jump);
        }

        private void NextWaypoint(float x, float z)
        {
            hasWaypoint = true;
            if (waypointLoop)
            {
                loopIndex = (loopIndex + 1) % loopX.Length;
                targetX = loopX[loopIndex];
                targetZ = loopZ[loopIndex];
                return;
            }
            // random walk: a step of 6 to 14 m in a random direction, kept inside the circle around the centre
            double a = rng.NextDouble() * 2 * Math.PI;
            float step = rng.Range(6f, 14f);
            float nx = x + (float)Math.Sin(a) * step;
            float nz = z + (float)Math.Cos(a) * step;
            float dx = nx - centerX, dz = nz - centerZ;
            float d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d > radius)
            {
                nx = centerX + dx / d * radius;
                nz = centerZ + dz / d * radius;
            }
            targetX = nx;
            targetZ = nz;
        }

        private void Walk(float x, float z, float tx, float tz, bool sprint, bool jump)
        {
            Intent = new BotIntent { MoveX = 0, MoveY = 1, CameraYawDegrees = Yaw(x, z, tx, tz), Sprint = sprint, JumpPressed = jump, RotateWithCamera = true };
        }

        private void Face(float x, float z, float tx, float tz)
        {
            Intent = new BotIntent { MoveX = 0, MoveY = 0, CameraYawDegrees = Yaw(x, z, tx, tz), Sprint = false, JumpPressed = false, RotateWithCamera = true };
        }

        private void Stand(float x, float z)
        {
            Intent = new BotIntent { MoveX = 0, MoveY = 0, CameraYawDegrees = Intent.CameraYawDegrees, Sprint = false, JumpPressed = false, RotateWithCamera = true };
        }

        private static float Yaw(float x, float z, float tx, float tz)
        {
            float dx = tx - x, dz = tz - z;
            if (dx * dx + dz * dz < 1e-6f)
                return 0;
            float deg = (float)(Math.Atan2(dx, dz) * (180.0 / Math.PI));
            return deg < 0 ? deg + 360f : deg;
        }

        private static float Dist(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx, dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
#endif
