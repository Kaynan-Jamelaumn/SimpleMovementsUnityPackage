using System;
using UnityEngine;

// PlayerWeatherEffects, part 2: storms that take hold of the players. Gusts shove whoever walks or jumps in the open, a tornado draws in
// and throws, lightning strikes at players after a short warning. Where the game rules run, like everything here; in a network session the
// players' machines follow like with any knockback.
public partial class PlayerWeatherEffects
{
    private const float FeelSeconds = 0.1f, ShoveSeconds = 0.9f, PullSeconds = 0.25f, TornadoReach = 60f, ThrowSeconds = 1.6f;

    /// <summary>The wind moved a player (player, how far and where to): a gust, the pull of a tornado or its throw.</summary>
    public event Action<CombatEntity, Vector3> PlayerPushed;

    // The strike that is on its way.
    private bool strikeComing;
    private Vector3 strikeAt;
    private float strikeWhen;

    // Ten times a second: what the storm does to this player.
    private void Feel(Tracked t, WeatherSystem weather, float now)
    {
        if (!t.Outside || now < t.NextFeel)
            return;
        t.NextFeel = now + FeelSeconds;
        CombatEntity p = t.Entity;
        if (p == null || p.IsDead)
            return;
        Vector3 at = p.Position;
        if (tornadoes && weather.TryGetTornado(at, TornadoReach, out Vector3 foot, out float strength, out Vector3 moves))
        {
            TakenByTornado(t, weather, at, foot, strength, moves, now);
            return;
        }
        if (gustsPush && t.LastWeather.WindSpeed >= gustWind)
            FeelGust(t, weather, at, now);
    }

    /// <summary>
    /// A gust shoves a player who is on the way through the open - further in a jump. Who stands still braces against it, and who crouches
    /// holds on: nobody is blown away while doing something else.
    /// </summary>
    private void FeelGust(Tracked t, WeatherSystem weather, Vector3 at, float now)
    {
        if (now < t.NextShove || weather.GustAt(at) < 0.7f || !CanBeMoved(t, now))
            return;
        float hold = Footing(t);
        if (hold <= 0f)
            return;
        Vector2 wind = t.LastWeather.WindDirection;
        var to = new Vector3(wind.x, 0f, wind.y);
        if (to.sqrMagnitude < 0.01f || InTheLee(t, at, to) || Indoors(t, at))
            return;
        t.NextShove = now + ShoveSeconds;
        float strong = Mathf.InverseLerp(gustWind, gustWind * 2f, t.LastWeather.WindSpeed);
        Vector3 shove = to.normalized * (gustPush * Mathf.Lerp(0.4f, 1f, strong) * hold);
        if (t.Entity.ApplyDisplacement(shove, ShoveSeconds, 0f, false, null))
            PlayerPushed?.Invoke(t.Entity, shove);
    }

    // How much of a gust reaches the player: 0 = holds on.
    private static float Footing(Tracked t)
    {
        MovementStateMachine machine = t.Machine;
        if (machine == null || machine.CurrentState == null)
            return t.Entity.Velocity.sqrMagnitude > 1f ? 1f : 0f;
        switch (machine.CurrentState.StateKey)
        {
            case MovementStateMachine.EMovementState.Jumping: return 1.8f;
            case MovementStateMachine.EMovementState.Walking:
            case MovementStateMachine.EMovementState.Running: return 1f;
            default: return 0f; // standing, crouching, swimming, a dash or a roll
        }
    }

    // Behind a wall, a rock or a thick tree the wind does not reach.
    private bool InTheLee(Tracked t, Vector3 at, Vector3 to) => Blocked(t, at, -to.normalized, 3f);

    // A roof overhead and walls round about: in a house or a cave. The crown of a tree keeps the rain off, but not a storm.
    private bool Indoors(Tracked t, Vector3 at)
    {
        if (!t.Sheltered)
            return false;
        int walls = 0;
        for (int i = 0; i < 4; i++)
            if (Blocked(t, at, Quaternion.Euler(0f, 90f * i, 0f) * Vector3.forward, 9f))
                walls++;
        return walls >= 3;
    }

    private bool Blocked(Tracked t, Vector3 at, Vector3 way, float reach) =>
        ScenePhysics.Of(t.Entity.gameObject).Raycast(at + Vector3.up * 1.1f, way, out RaycastHit hit, reach, shelterLayers, QueryTriggerInteraction.Ignore)
        && !hit.transform.IsChildOf(t.Entity.transform);

    private void TakenByTornado(Tracked t, WeatherSystem weather, Vector3 at, Vector3 foot, float strength, Vector3 moves, float now)
    {
        Vector3 off = at - foot;
        off.y = 0f;
        float far = off.magnitude, core = 5f + 6f * strength;
        Vector3 inward = far > 0.1f ? -off / far : Vector3.forward, round = Vector3.Cross(Vector3.up, inward);
        CombatEntity p = t.Entity;
        if (now < t.FlyingUntil || Indoors(t, at))
            return;
        if (far < core && strength > 0.2f)
        {
            // Up and round and out.
            if (!CanBeMoved(t, now))
                return;
            float power = Mathf.Lerp(0.55f, 1f, strength);
            Vector3 way = (round * 0.8f - inward + Vector3.ClampMagnitude(moves, 1f) * 0.2f).normalized * (tornadoThrow * power);
            t.FlyingUntil = now + ThrowSeconds + 1.2f; // a moment to get away
            // Gravity goes on pulling: about half of the height is left of it.
            if (p.ApplyDisplacement(way, ThrowSeconds, tornadoThrow * 0.6f * power, false, null))
                PlayerPushed?.Invoke(p, way);
            Damage(p, tornadoDamage * power, DamageType.Physical, ElementType.Wind, at, false);
            if (logChanges)
                Debug.Log($"[PlayerWeatherEffects] a tornado throws {p.name}", p);
            return;
        }

        // Drawn in, the nearer the harder. Who runs gets away; near the foot only just.
        float near = Mathf.Clamp01(1f - (far - core) / (TornadoReach - core)), pull = tornadoPull * strength * near * near;
        if (pull < 0.4f || now < t.PulledUntil - 0.02f || !CanBeMoved(t, now) || (p.ActiveImmunities & ControlImmunity.Pull) != 0)
            return;
        if (p.IsSneaking || t.Machine != null && t.Machine.CurrentState != null && t.Machine.CurrentState.StateKey == MovementStateMachine.EMovementState.Crouching)
            pull *= 0.5f;
        Vector3 drawn = (inward * 0.85f + round * 0.55f) * (pull * PullSeconds);
        t.PulledUntil = now + PullSeconds;
        ForcedMovement.GetOrAdd(p).Begin(drawn, PullSeconds, 0f, true);
        PlayerPushed?.Invoke(p, drawn);
    }

    // Not while something else moves the player (a dash, a knockback), nor in the water, on a climb or on a journey.
    private bool CanBeMoved(Tracked t, float now)
    {
        CombatEntity p = t.Entity;
        if (p.IsBeingDisplaced && now > t.PulledUntil + 0.05f || p.IsEvading || p.IsUnconscious)
            return false;
        if (t.Movement != null && (t.Movement.IsSwimming || t.Movement.SuspendGravity))
            return false;
        return (t.Machine == null || !t.Machine.Frozen) && InWeatherWorld(p, Weather);
    }

    // ------------------------------------------------------------------ lightning

    /// <summary>Lightning picks out a player in the open: the air crackles, and a moment later it strikes there.</summary>
    private void MayStrike(Tracked t, WeatherSystem weather, bool underwater)
    {
        float thunder = t.LastWeather.Thunder;
        if (!lightningStrikes || strikeDamage <= 0f || strikeComing || t.Sheltered || underwater || thunder <= 0.3f)
            return;
        if (UnityEngine.Random.value >= strikeChancePerMinute * thunder * checkInterval / 60f)
            return;
        strikeComing = true;
        // Where the player will be, not where they are: on the run one has to swerve, standing one has to run.
        Vector3 runs = t.Entity.Velocity;
        runs.y = 0f;
        Vector3 at = t.Entity.Position + Vector3.ClampMagnitude(runs * (0.8f * strikeWarning), 18f);
        strikeAt = WeatherSystem.OnGround(new Vector2(at.x, at.z), at.y);
        strikeWhen = Time.time + strikeWarning;
        weather.CallLightning(strikeAt, strikeWarning);
        if (logChanges)
            Debug.Log($"[PlayerWeatherEffects] lightning will strike at {t.Entity.name} in {strikeWarning:0.0} s", t.Entity);
    }

    private void StrikeNow()
    {
        strikeComing = false;
        foreach (Tracked t in tracked.Values)
        {
            CombatEntity p = t.Entity;
            if (p == null || p.IsDead || !t.Outside)
                continue;
            Vector3 off = p.Position - strikeAt;
            float far = new Vector2(off.x, off.z).magnitude;
            if (far > strikeRadius || Mathf.Abs(off.y) > 8f || IsSheltered(t, p.Position))
                continue;
            float dealt = Damage(p, strikeDamage * Mathf.Lerp(1f, 0.4f, far / Mathf.Max(0.1f, strikeRadius)), DamageType.Magical, ElementType.Lightning, strikeAt, false);
            if (strikeStunSeconds > 0f && !p.IsDead)
                p.ApplyControl(ControlType.Stun, strikeStunSeconds, null);
            PlayerStruck?.Invoke(p, dealt);
            if (logChanges)
                Debug.Log($"[PlayerWeatherEffects] lightning struck {p.name} for {dealt:0}", p);
        }
    }
}
