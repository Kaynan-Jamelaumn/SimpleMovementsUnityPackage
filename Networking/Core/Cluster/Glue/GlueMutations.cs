#if SM_CLUSTER
using System;

// The test seam of the glue (GlueMutations) is INTERNAL: production code cannot reach it, the test assemblies can (see the InternalsVisibleTo attributes in SessionManager.cs).

namespace GameNet.Cluster
{
    /// <summary>
    /// TEST SEAM. Each flag re-introduces ONE known defect into the glue so that the test suite can prove it would notice it (a mutation test: every mutant must be caught by a named test). Never set in production.
    /// </summary>
    [Flags]
    internal enum GlueMutations
    {
        None = 0,
        /// <summary>The client's departure aborts a parked redirect instead of parking it (the original defect, experiment E1).</summary>
        SagaCloseAbortsParked = 1,
        /// <summary>The character is made inert only AFTER the hand-off was begun (a drop between capture and commit could duplicate an item).</summary>
        SagaInertAfterBegin = 2,
        /// <summary>An accepted hand-off is detached AND aborted.</summary>
        SagaDetachAndAbort = 4,
        /// <summary>The player's departure writes a second final capture after the hand-off began.</summary>
        SagaSecondSaveOnDespawn = 8,
        /// <summary>The ticket deadline never triggers the self-abort.</summary>
        SagaDeadlineIgnored = 16,
        /// <summary>The redirect secret is kept after it was presented.</summary>
        ClientSecretKept = 32,
        /// <summary>The destination spawns the player without waiting for the accept to succeed.</summary>
        RedeemSpawnsBeforeAccept = 64,
        /// <summary>The destination reports the enter before the player was spawned.</summary>
        RedeemReportsBeforeSpawn = 128,
        /// <summary>A second Redeemed event for one connection starts a second flow.</summary>
        RedeemNoDedupe = 256,
        /// <summary>The enter flow lets the ACCOUNT NAME of the event reach Open instead of the pseudonym.</summary>
        EnterUsesAccountName = 512,
    }
}
#endif
