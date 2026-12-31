using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The "Black Market" option of an NPC: buys what players made with their own hands. It turns up again in chests and on monsters, and what
/// loot asks for most pays best. Players cannot buy anything here. Put it on any NPC, also beside a <see cref="Merchant"/>
/// (Characters ▸ NPCs ▸ Create Black Market Dealer). Without <see cref="BlackMarketSettings"/> that are on the dealer says that he is closed.
/// </summary>
[AddComponentMenu("SimpleMovements/Items/Black Market Dealer")]
public class BlackMarketDealer : NPCBehaviour, INPCService
{
    private void Reset() => optionLabel = "Black Market";

    protected override void OnEnable()
    {
        base.OnEnable();
        // (So that the window opens at once the first time too.)
        if (Application.isPlaying && BlackMarket.IsOn)
            StartCoroutine(LedgerUI.Prepare());
    }

    public override void Begin(NPCInteractionSession session) => BlackMarketWindow.Open(this, session);

    public override void End(NPCInteractionSession session) => BlackMarketWindow.CloseFor(this, session);

    /// <summary>A player's window asks (offline and on the host at once, else through the server).</summary>
    public string Answer(CombatEntity player, string question) => BlackMarketService.Answer(player, question);

    public override void Validate(List<string> errors, List<string> warnings)
    {
        if (!BlackMarket.IsOn)
            warnings.Add("The Black Market is off: he buys nothing. Items ▸ Black Market... turns it on.");
        NPC npc = GetComponent<NPC>();
        if (npc != null && npc.MaxPlayersAtOnce > 0)
            warnings.Add("Max Players At Once is not 0: one player could keep the others waiting.");
    }
}
