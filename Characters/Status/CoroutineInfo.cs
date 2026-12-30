
using UnityEngine;

/// <summary>
/// A running timed effect of a status manager (or of the speed manager): its coroutine, and what it was started with, so the character's save (the "effects" section) can keep it
/// and start it again at the next login.
/// </summary>
public class CoroutineInfo 
    {
        public Coroutine coroutine;
        public string effectName;
        public bool isBuff = true;
        /// <summary>The routine that runs it, by name ("ApplyHpRegenEffectRoutine"); empty when the caller did not give one (the effect is then not saved).</summary>
        public string routine = "";
        /// <summary>The amount, length (seconds) and tick it was started with.</summary>
        public float amount;
        public float duration;
        public float tickInterval;
        public bool isProcedural;
        public bool isStackable;
        /// <summary>It changes something for a while and gives the change back when it ends (a factor, a regeneration, a speed), rather than adding an amount for good.</summary>
        public bool isModifier;
        /// <summary>Time.time when it started.</summary>
        public float startTime;
    }
