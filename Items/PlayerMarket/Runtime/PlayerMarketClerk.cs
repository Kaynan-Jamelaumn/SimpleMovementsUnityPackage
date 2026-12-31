using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The "Player Market" option of an NPC: here players sell to each other (see <see cref="PlayerMarket"/>). All clerks of a world serve the same market. Put it
/// on any NPC, also beside a <see cref="Merchant"/> or a Black Market dealer (Characters ▸ NPCs ▸ Create Market Clerk). Without <see cref="PlayerMarketSettings"/>
/// that are on the clerk says that the market is closed.
/// </summary>
[AddComponentMenu("SimpleMovements/Items/Player Market Clerk")]
public class PlayerMarketClerk : NPCBehaviour, INPCService
{
    private void Reset() => optionLabel = "Player Market";

    protected override void OnEnable()
    {
        base.OnEnable();
        // (So that the window opens at once the first time too.)
        if (Application.isPlaying && PlayerMarket.IsOn)
            StartCoroutine(LedgerUI.Prepare());
    }

    public override void Begin(NPCInteractionSession session) => PlayerMarketWindow.Open(this, session);

    public override void End(NPCInteractionSession session) => PlayerMarketWindow.CloseFor(this, session);

    /// <summary>A player's window asks (offline and on the host at once, else through the server).</summary>
    public string Answer(CombatEntity player, string question) => PlayerMarketService.Answer(player, question);

    public override void Validate(List<string> errors, List<string> warnings)
    {
        if (!PlayerMarket.IsOn)
            warnings.Add("The player market is off: this clerk is closed. Items ▸ Player Market... turns it on.");
        NPC npc = GetComponent<NPC>();
        if (npc != null && npc.MaxPlayersAtOnce > 0)
            warnings.Add("Max Players At Once is not 0: one player could keep the others waiting.");
    }
}
