using System;

namespace GameNet.Security
{
    /// <summary>
    /// What a server's cap on the size of ONE client message has to be, as a pure decision (the Unity layer reads the real number from the network library and asks). A server call's argument - a string, an array, a list - is
    /// decoded by the network library BEFORE the call's own size limit (<c>maxPayloadBytes</c> of the RPC guard) can look at it, so this cap is the only bound on what a stranger's first message may cost the server in memory and
    /// work. It must be big enough for the biggest honest message a client sends (secure channel frames) and no bigger than the game allows. Fish-Net's own default (20 KiB) already is.
    /// </summary>
    public static class MessageLimit
    {
        /// <summary>
        /// Judges the cap in force. <paramref name="effectiveBytes"/>: what the library reports (null = could not be read; zero or less = no cap at all). <paramref name="neededBytes"/>: the biggest honest message with room for
        /// its header. <paramref name="allowedBytes"/>: the most the game's settings allow.
        /// </summary>
        public static CheckResult Judge(long? effectiveBytes, long neededBytes, long allowedBytes)
        {
            const string name = "Network packet limit";
            if (allowedBytes < neededBytes)
                return CheckResult.Fail(name, "the settings allow client messages of at most " + allowedBytes + " bytes, but honest traffic needs " + neededBytes, "Raise Security Settings > Max Client Message.");
            if (effectiveBytes == null)
                return CheckResult.Warn(name, "could not read the client message limit of the network library", "Verify by hand that it is between " + neededBytes + " and " + allowedBytes + " bytes (Transport Manager, or the transport's own settings): a server call's argument is decoded before any call limit looks at it.");
            long limit = effectiveBytes.Value;
            if (limit <= 0)
                return CheckResult.Fail(name, "the network library accepts client messages of ANY size", "Set the client packet limit to at most " + allowedBytes + " bytes: one stranger's message could otherwise cost the server its memory.");
            if (limit < neededBytes)
                return CheckResult.Fail(name, "the network library accepts client messages of only " + limit + " bytes; honest traffic needs " + neededBytes, "Raise Transport Manager > Maximum Client Packet Size to at least " + neededBytes + " (and at most " + allowedBytes + ").");
            if (limit > allowedBytes)
                return CheckResult.Fail(name, "the network library accepts client messages of up to " + limit + " bytes; the game allows " + allowedBytes, "Lower Transport Manager > Maximum Client Packet Size to at most " + allowedBytes + " (Security Settings > Max Client Message): a call's argument is decoded before any call limit looks at it.");
            return CheckResult.Ok(name, limit + " bytes (honest traffic needs " + neededBytes + ", the game allows " + allowedBytes + ")");
        }

        /// <summary>
        /// What honest traffic from a client needs: two secure channel frames (the account conversation; a frame stays under half of the library's cap so that the rest of a tick's messages fit beside it). The parts of
        /// a split payload (<c>NetPayload.MaxPart</c>, 48 KiB) travel from the server to clients, where this cap does not apply; the one that a client uploads, a harvest result, is small.
        /// </summary>
        public static long Needed(int secureFrameBytes) => 2L * Math.Max(0, secureFrameBytes);
    }
}
