#if FISHNET
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The questions an NPC option's own window asks (<see cref="INPCService"/>): from the player's machine to the server, which answers only while
    /// that player has this option open and stands in front of the NPC. Question and answer are text only the option understands; the answer goes
    /// back in parts, within the player's share of the server's output. An answer that is lost is asked for again by the window.
    /// </summary>
    public partial class NetInteractor
    {
        /// <summary>A window asks when it opens, for every piece that is sold, when the bag changed (once a second at most) and every few seconds while it is open.</summary>
        private static readonly RpcId ServiceRpc = NetRpcGuard.Define("interact.npc.service", burst: 10, perSecond: 5, maxPayloadBytes: InteractTargets.MaxPathLength + MostQuestion);

        /// <summary>The longest question (characters).</summary>
        private const int MostQuestion = 1024;

        private readonly NetPayloadAssembler answerParts = new NetPayloadAssembler();
        private int answers;

        /// <summary>This machine's player: NPC windows ask through this component.</summary>
        private void HookServices(bool on)
        {
            answerParts.Reset();
            if (on)
                NPCServices.Remote = AskServer;
            else if (NPCServices.Remote == AskServer)
                NPCServices.Remote = null;
        }

        private bool AskServer(NPCBehaviour option, int number, string question)
        {
            NPC npc = option != null ? option.Npc : null;
            if (!CanSend || npc == null || question != null && question.Length > MostQuestion || !InteractTargets.TryMake(npc, out InteractTargetRef npcRef))
                return false;
            ServerNpcService(npcRef, npc.BehaviourIndex(option), number, question);
            return true;
        }

        [ServerRpc]
        private void ServerNpcService(InteractTargetRef npcRef, int behaviourIndex, int number, string question)
        {
            if (!NetRpcGuard.Enter(this, null, ServiceRpc, PathBytes(npcRef) + (question != null ? question.Length : 0)))
                return;
            if (question != null && question.Length > MostQuestion || !ServerSession(npcRef, out NPC npc, out NPCInteractionSession session))
                return;
            NPCBehaviour b = npc.BehaviourAt(behaviourIndex);
            if (b == null || !ReferenceEquals(session.ActiveBehaviour, b))
                return;
            string answer = NPCServices.Answer(b, CombatEntity.Resolve(session.Player), question);
            if (answer == null || !OwnerReachable)
                return;
            byte[] packed = NetPayload.Pack(answer);
            if (!NetPayloadBudget.TrySpend(Owner, packed.Length))
                return;
            List<byte[]> parts = NetPayload.Split(packed);
            int transfer = ++answers;
            for (int i = 0; i < parts.Count; i++)
                TargetNpcAnswer(Owner, number, transfer, (short)i, (short)parts.Count, parts[i]);
        }

        [TargetRpc]
        private void TargetNpcAnswer(NetworkConnection conn, int number, int transfer, short index, short count, byte[] part)
        {
            if (!IsServerInitialized && answerParts.Add(transfer, index, count, part, out byte[] whole) && NetPayload.TryUnpack(whole, out string answer))
                NPCServices.Receive(number, answer);
        }
    }
}
#endif
