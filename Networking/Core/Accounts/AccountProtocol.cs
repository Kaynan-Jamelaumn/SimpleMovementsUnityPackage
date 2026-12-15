using System;
using System.Collections.Generic;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Accounts
{
    /// <summary>
    /// Operation codes of the account protocol. Every message is <c>opcode | body</c> inside a secure data frame; the numbers below 0x80 go client to server, the others server to client.
    /// <para><b>Versioning.</b> The protocol version (<see cref="AccountLimits.ProtocolVersion"/>, 1) is NOT changed by the resume-token work: it only ADDS things an older peer never sees. New operations
    /// (<see cref="Resume"/>, <see cref="LogOutEverywhere"/>, <see cref="LoggedOutEverywhere"/>) are sent only after the server advertised them. The server info is byte for byte what it always was (an older client reads it
    /// with an optional invite byte and then demands the END of the message, so a byte more would stop it from connecting at all); the ADVERTISEMENT is a second frame right after it, a <see cref="Pong"/> with the reserved nonce
    /// <see cref="AccountCodec.ServerFeaturesNonce"/> and a feature byte (<see cref="AccountCodec.ServerFeatureResume"/>) behind it: an older client reads the nonce of a pong and ignores what follows, a newer one reads the features.
    /// A server with resume tokens off sends no second frame. New fields are OPTIONAL TRAILING fields written only when they carry something (the
    /// <c>remember</c> flag of a login, the token and outcome of a login result, the token of a logout), so every older frame is byte for byte what it was. An older server never receives the new operations from a
    /// new client (it never advertised them); an older client never asks for a token and so never receives one.</para>
    /// </summary>
    public static class AccountOps
    {
        public const byte Login = 0x01;
        public const byte Register = 0x02;
        public const byte DevLogin = 0x03;
        public const byte ListCharacters = 0x04;
        public const byte CreateCharacter = 0x05;
        public const byte DeleteCharacter = 0x06;
        public const byte EnterWorld = 0x07;
        public const byte LeaveWorld = 0x08;
        public const byte ChangePassword = 0x09;
        public const byte Logout = 0x0A;
        public const byte Ping = 0x0B;
        /// <summary>The client arrived at another server with the secret of a redirect.</summary>
        public const byte Redeem = 0x0C;
        /// <summary>The client presents a resume token (16 bytes, nothing else: the token identifies the account). Secure state only; answered with a <see cref="LoginResult"/>.</summary>
        public const byte Resume = 0x0D;
        /// <summary>The owner, logged in, re-sends the CURRENT password to end every session and resume token of the account. Answered with <see cref="LoggedOutEverywhere"/>.</summary>
        public const byte LogOutEverywhere = 0x0E;

        public const byte ServerInfo = 0x81;
        public const byte LoginResult = 0x82;
        public const byte Characters = 0x83;
        public const byte EnterResult = 0x84;
        public const byte Redirect = 0x85;
        public const byte Notice = 0x86;
        public const byte Kick = 0x87;
        public const byte Pong = 0x88;
        public const byte PasswordChanged = 0x89;
        public const byte RedeemResult = 0x8A;
        /// <summary>The answer to <see cref="LogOutEverywhere"/> (a simple result).</summary>
        public const byte LoggedOutEverywhere = 0x8B;
    }

    /// <summary>The bounds of every field (a server reads nothing longer, a client sends nothing longer).</summary>
    public static class AccountLimits
    {
        public const int AccountText = 64;
        /// <summary>An invitation code (see <see cref="GameNet.Persistence.InviteCodeBook"/>).</summary>
        public const int InviteCodeText = 64;
        public const int PasswordText = 256;
        public const int CharacterName = 20;
        public const int ProfileText = 4096;
        public const int IdText = 64;
        public const int Message = 240;
        public const int ServerName = 48;
        public const int CardText = 120;
        public const int HostText = 255;
        public const int MaxCharactersListed = 50;
        /// <summary>The one-time redirect secret (256 random bits: the size the hub makes and hashes; the Redirect frame, the client's flow and the Redeem frame all carry exactly this many).</summary>
        public const int SecretBytes = 32;
        /// <summary>The requests that carry a password are padded to a multiple of this many bytes (see <see cref="AccountCodec.Login"/>): the size of a frame on the wire does not tell a person on the path how long the password is.</summary>
        public const int PadBlock = 256;
        /// <summary>The most padding a server reads from a request (a two-byte length and that many bytes).</summary>
        public const int PadBytes = 1024;
        /// <summary>A resume token: 128 random bits.</summary>
        public const int ResumeTokenBytes = 16;
        public const ushort ProtocolVersion = 1;
        /// <summary>
        /// The largest request (plaintext) a client may seal: what the gateway accepts from a logged-in connection (<see cref="AccountSessionHandler.LoggedInFrameCap"/>) minus the secure frame's own bytes.
        /// A client checks it BEFORE sealing, so an oversized request is refused on the client's side with a message instead of costing a strike and a kick.
        /// </summary>
        public const int MaxRequestPlaintext = AccountSessionHandler.LoggedInFrameCap - SecureChannelProtocol.DataFrameOverhead;
    }

    /// <summary>What a server tells a client right after the secure channel is up.</summary>
    public sealed class ServerInfoMessage
    {
        public ushort Version = AccountLimits.ProtocolVersion;
        public string ServerName = "";
        public bool AllowRegistration;
        /// <summary>This connection may use the passwordless dev login (it is the host's own client and the settings allow it): the client should use it by itself.</summary>
        public bool DevLogin;
        public bool AutoEnter;
        public int MaxCharacters;
        /// <summary>Registering needs an invitation code (the operator's switch): the client asks the player for it. Sent as an optional trailing byte, so an older client that stops reading before it still works.</summary>
        public bool InviteRequired;
        /// <summary>
        /// The server issues and accepts resume tokens (a login may ask to be remembered, a client may <see cref="AccountOps.Resume"/>, the owner may <see cref="AccountOps.LogOutEverywhere"/>). A server announces it in the
        /// features frame that follows its server info (see <see cref="AccountCodec.ServerFeatures"/>), NOT in the server info itself (an older client cannot read an extra byte there). A reader of a server info that does carry the
        /// optional trailing feature byte (an intermediate build) still understands it.
        /// </summary>
        public bool ResumeSupported;
    }

    public sealed class CharacterListEntry
    {
        public string Id = "";
        public string Name = "";
        public string Card = "";
        public long LastPlayedMs;
        public bool Online;
    }

    public sealed class LoginResultMessage
    {
        public bool Ok;
        public string Message = "";
        public string AccountName = "";
        /// <summary>When a login must wait (too many wrong passwords): milliseconds.</summary>
        public long RetryAfterMs;
        /// <summary>The failure CODE: <see cref="LoginOutcome.NeedPassword"/> (a refused resume: show the login form), <see cref="LoginOutcome.Wait"/>, or none. Optional trailing field, written only when not None.</summary>
        public LoginOutcome Outcome;
        /// <summary>The resume token (exactly <see cref="AccountLimits.ResumeTokenBytes"/> bytes) of a login that asked to be remembered, or of a resume (the rotated one). Optional trailing field, written only when there is one. A SECRET: never log it.</summary>
        public byte[] ResumeToken;
    }

    public sealed class CharactersMessage
    {
        public List<CharacterListEntry> Entries = new List<CharacterListEntry>();
        public string Message = "";
    }

    public sealed class EnterResultMessage
    {
        public bool Ok;
        public string Message = "";
    }

    /// <summary>"Continue on another server": where, and the one-time secret that proves the client is the player being moved.</summary>
    public sealed class RedirectMessage
    {
        public string Host = "";
        public ushort Port;
        public string TransferId = "";
        public byte[] Secret = new byte[AccountLimits.SecretBytes];
        public string Message = "";
    }

    public sealed class SimpleResultMessage
    {
        public bool Ok;
        public string Message = "";
    }

    /// <summary>Encodes and decodes the messages. Decoders throw <see cref="ProtocolException"/> for anything malformed and never allocate more than the bounds allow.</summary>
    public static class AccountCodec
    {
        // ------------------------------------------------------------------ client to server
        /// <summary>A login. <paramref name="remember"/> is an OPTIONAL trailing byte, written only when true, so the frame of an ordinary login is the one older clients send.</summary>
        public static byte[] Login(string account, string password, bool remember = false)
        {
            FrameWriter w = new FrameWriter().U8(AccountOps.Login).String(account, AccountLimits.AccountText).String(password, AccountLimits.PasswordText).Bool(remember);
            return Padded(w);
        }

        /// <summary>
        /// Appends a PADDING field (a byte string of zeros, ignored by the server) so that the frame is a whole number of <see cref="AccountLimits.PadBlock"/> bytes: the secure channel hides the bytes of a password, not their number
        /// (AES-CBC pads to 16), and a login frame of a typical length is one size for every password of 1 to about 190 characters. Used for every request that carries a password. A server reads the padding as an optional last field, so a frame
        /// without it (an older client's) is still accepted.
        /// </summary>
        private static byte[] Padded(FrameWriter w)
        {
            int len = w.Length;
            int target = (len + 2 + AccountLimits.PadBlock - 1) / AccountLimits.PadBlock * AccountLimits.PadBlock;
            int pad = target - len - 2; // a fixed two-byte length, then that many zeros: the frame is exactly <target> bytes for every length
            w.U16((ushort)pad).Raw(new byte[pad]);
            return w.ToArray();
        }

        /// <summary>Reads the optional padding field a client may append to a password-bearing request (see <see cref="Login"/>).</summary>
        public static void SkipPadding(FrameReader r)
        {
            if (r.AtEnd)
                return;
            int n = r.U16();
            if (n > AccountLimits.PadBytes)
                throw new ProtocolException("Padding longer than allowed.");
            r.Fixed(n);
        }

        /// <summary>
        /// A registration. The invitation code is an OPTIONAL trailing field: it is written only when there is one, so the frame of a registration without a code is the one older clients send. <paramref name="remember"/> is a second
        /// optional trailing field (a byte), written only when true; when there is no code it is preceded by an EMPTY code (one zero length byte), which the server reads as "no code".
        /// </summary>
        public static byte[] Register(string account, string password, string inviteCode = null, bool remember = false)
        {
            FrameWriter w = new FrameWriter().U8(AccountOps.Register).String(account, AccountLimits.AccountText).String(password, AccountLimits.PasswordText)
                .String(inviteCode ?? "", AccountLimits.InviteCodeText).Bool(remember);
            return Padded(w);
        }

        /// <summary>Presents a resume token (exactly <see cref="AccountLimits.ResumeTokenBytes"/> bytes).</summary>
        public static byte[] Resume(byte[] token)
        {
            if (token == null || token.Length != AccountLimits.ResumeTokenBytes)
                throw new ProtocolException("A resume token is " + AccountLimits.ResumeTokenBytes + " bytes.");
            return new FrameWriter().U8(AccountOps.Resume).Bytes(token, AccountLimits.ResumeTokenBytes).ToArray();
        }

        /// <summary>The owner, logged in, re-sends the current password to end every session and resume token of the account.</summary>
        public static byte[] LogOutEverywhere(string password) =>
            Padded(new FrameWriter().U8(AccountOps.LogOutEverywhere).String(password, AccountLimits.PasswordText));

        public static byte[] DevLogin() => new FrameWriter().U8(AccountOps.DevLogin).ToArray();

        public static byte[] ListCharacters() => new FrameWriter().U8(AccountOps.ListCharacters).ToArray();

        public static byte[] CreateCharacter(string name, string profile) =>
            new FrameWriter().U8(AccountOps.CreateCharacter).String(name, AccountLimits.CharacterName).String(profile, AccountLimits.ProfileText).ToArray();

        public static byte[] DeleteCharacter(string id) => new FrameWriter().U8(AccountOps.DeleteCharacter).String(id, AccountLimits.IdText).ToArray();

        public static byte[] EnterWorld(string id) => new FrameWriter().U8(AccountOps.EnterWorld).String(id, AccountLimits.IdText).ToArray();

        public static byte[] LeaveWorld() => new FrameWriter().U8(AccountOps.LeaveWorld).ToArray();

        public static byte[] ChangePassword(string oldPassword, string newPassword) =>
            Padded(new FrameWriter().U8(AccountOps.ChangePassword).String(oldPassword, AccountLimits.PasswordText).String(newPassword, AccountLimits.PasswordText));

        /// <summary>Ends the session. <paramref name="deviceToken"/> (an OPTIONAL trailing field, written only when given) is the client's stored resume token: the server revokes it, so logging out forgets this device.</summary>
        public static byte[] Logout(byte[] deviceToken = null)
        {
            FrameWriter w = new FrameWriter().U8(AccountOps.Logout);
            if (deviceToken != null)
            {
                if (deviceToken.Length != AccountLimits.ResumeTokenBytes)
                    throw new ProtocolException("A resume token is " + AccountLimits.ResumeTokenBytes + " bytes.");
                w.Bytes(deviceToken, AccountLimits.ResumeTokenBytes);
            }
            return w.ToArray();
        }

        public static byte[] Ping(uint nonce) => new FrameWriter().U8(AccountOps.Ping).U32(nonce).ToArray();

        public static byte[] Redeem(string transferId, byte[] secret) =>
            new FrameWriter().U8(AccountOps.Redeem).String(transferId, AccountLimits.IdText).Bytes(secret, AccountLimits.SecretBytes).ToArray();

        // ------------------------------------------------------------------ server to client
        public static byte[] ServerInfo(ServerInfoMessage m) =>
            new FrameWriter().U8(AccountOps.ServerInfo).U16(m.Version).String(m.ServerName, AccountLimits.ServerName).Bool(m.AllowRegistration).Bool(m.DevLogin).Bool(m.AutoEnter)
                .U8((byte)Math.Max(0, Math.Min(255, m.MaxCharacters))).Bool(m.InviteRequired).Raw(m.ResumeSupported ? new[] { ServerFeatureResume } : null).ToArray();

        /// <summary>Bit 0 of a feature byte: the server has resume tokens on.</summary>
        public const byte ServerFeatureResume = 0x01;

        /// <summary>Bit 1 of a feature byte: the server checks the game's build at the login (see <see cref="ClientBuildGate"/>); a client that sees it sends <see cref="ClientBuild"/> at once, before any login.</summary>
        public const byte ServerFeatureBuildCheck = 0x02;

        /// <summary>The nonce of the ping that carries the client's build (see <see cref="ClientBuildGate.BuildNonce"/>).</summary>
        public const uint ClientBuildNonce = ClientBuildGate.BuildNonce;

        /// <summary>
        /// The client's build: a <see cref="AccountOps.Ping"/> whose nonce is <see cref="ClientBuildNonce"/> with the build text behind it (cleaned and cut to <see cref="ClientBuildGate.MaxBuildChars"/>). Sent ONLY to a
        /// server that announced <see cref="ServerFeatureBuildCheck"/>: an older server reads a ping as a nonce and the end of the message, and would count the extra text as a malformed request. The server does not
        /// answer it (no pong).
        /// </summary>
        public static byte[] ClientBuild(string build) =>
            new FrameWriter().U8(AccountOps.Ping).U32(ClientBuildNonce).String(ClientBuildGate.Clean(build), ClientBuildGate.MaxBuildChars).ToArray();

        /// <summary>The nonce of the <see cref="AccountOps.Pong"/> that carries the server's features ("SMF1"). A pong answers a ping with the ping's own counter, which is small: this value is never one.</summary>
        public const uint ServerFeaturesNonce = 0x534D4631;

        /// <summary>
        /// The server's feature announcement: a pong whose nonce is <see cref="ServerFeaturesNonce"/> followed by a feature byte. Sent right after the server info, only when there is a feature to announce. An older client reads
        /// the nonce of any pong and ignores the rest of the frame, so it never notices; a newer client takes the features from it.
        /// </summary>
        public static byte[] ServerFeatures(byte features) => new FrameWriter().U8(AccountOps.Pong).U32(ServerFeaturesNonce).U8(features).ToArray();

        /// <summary>Reads the body of a pong (the opcode is already read): true with the features when it is a feature announcement, false for an ordinary pong.</summary>
        public static bool TryReadPong(FrameReader r, out byte features)
        {
            features = 0;
            uint nonce = r.U32();
            if (nonce != ServerFeaturesNonce || r.AtEnd)
                return false;
            features = r.U8();
            r.ExpectEnd();
            return true;
        }

        public static ServerInfoMessage ReadServerInfo(FrameReader r)
        {
            var m = new ServerInfoMessage
            {
                Version = r.U16(),
                ServerName = r.String(AccountLimits.ServerName),
                AllowRegistration = r.Bool(),
                DevLogin = r.Bool(),
                AutoEnter = r.Bool(),
                MaxCharacters = r.U8(),
            };
            if (!r.AtEnd)
                m.InviteRequired = r.Bool(); // optional trailing field (see ServerInfoMessage.InviteRequired)
            if (!r.AtEnd)
                m.ResumeSupported = (r.U8() & ServerFeatureResume) != 0; // optional trailing feature byte (see ServerInfoMessage.ResumeSupported); bits this build does not know are ignored
            r.ExpectEnd();
            return m;
        }

        /// <summary>A login result. The outcome code and the resume token are OPTIONAL trailing fields, written only when the result carries one of them (the token needs the outcome byte before it, written as 0 for a success), so every older result is byte for byte what it was.</summary>
        public static byte[] LoginResult(LoginResultMessage m)
        {
            FrameWriter w = new FrameWriter().U8(AccountOps.LoginResult).Bool(m.Ok).String(Cap(m.Message), AccountLimits.Message).String(m.AccountName, AccountLimits.AccountText).I64(m.RetryAfterMs);
            if (m.Outcome != LoginOutcome.None || m.ResumeToken != null)
            {
                w.U8((byte)m.Outcome);
                if (m.ResumeToken != null)
                {
                    if (m.ResumeToken.Length != AccountLimits.ResumeTokenBytes)
                        throw new ProtocolException("A resume token is " + AccountLimits.ResumeTokenBytes + " bytes.");
                    w.Bytes(m.ResumeToken, AccountLimits.ResumeTokenBytes);
                }
            }
            return w.ToArray();
        }

        public static LoginResultMessage ReadLoginResult(FrameReader r)
        {
            var m = new LoginResultMessage { Ok = r.Bool(), Message = r.String(AccountLimits.Message), AccountName = r.String(AccountLimits.AccountText), RetryAfterMs = r.I64() };
            if (!r.AtEnd)
            {
                byte outcome = r.U8();
                if (outcome > (byte)LoginOutcome.Wait)
                    throw new ProtocolException("An unknown login outcome.");
                m.Outcome = (LoginOutcome)outcome;
                if (!r.AtEnd)
                {
                    m.ResumeToken = r.Bytes(AccountLimits.ResumeTokenBytes);
                    if (m.ResumeToken.Length != AccountLimits.ResumeTokenBytes)
                        throw new ProtocolException("A malformed resume token.");
                }
            }
            r.ExpectEnd();
            return m;
        }

        /// <summary>
        /// The character list. A message must fit ONE secure frame (<see cref="SecureChannelProtocol.MaxPlaintext"/>, 8 KiB): an account whose list is longer than that (fifty entries with long cards can be) is sent the
        /// first entries that fit rather than a message that cannot be sealed at all, so a player with many characters can always log in. The bytes on the wire are the same as ever: count, entries, message.
        /// </summary>
        public static byte[] Characters(CharactersMessage m)
        {
            byte[] tail = new FrameWriter().String(Cap(m.Message), AccountLimits.Message).ToArray();
            int budget = SecureChannelProtocol.MaxPlaintext - 1 - 2 - tail.Length; // the opcode, the count (one or two bytes), the closing message
            int n = Math.Min(m.Entries.Count, AccountLimits.MaxCharactersListed);
            var encoded = new List<byte[]>(n);
            int used = 0;
            for (int i = 0; i < n; i++)
            {
                CharacterListEntry e = m.Entries[i];
                byte[] one = new FrameWriter(192).String(e.Id, AccountLimits.IdText).String(e.Name, AccountLimits.CharacterName * 2).String(Cap(e.Card, AccountLimits.CardText), AccountLimits.CardText).I64(e.LastPlayedMs).Bool(e.Online).ToArray();
                if (used + one.Length > budget)
                    break;
                encoded.Add(one);
                used += one.Length;
            }
            var w = new FrameWriter(1 + 2 + used + tail.Length).U8(AccountOps.Characters).VarUInt((ulong)encoded.Count);
            foreach (byte[] one in encoded)
                w.Raw(one);
            return w.Raw(tail).ToArray();
        }

        public static CharactersMessage ReadCharacters(FrameReader r)
        {
            var m = new CharactersMessage();
            int n = r.Count(AccountLimits.MaxCharactersListed, 5);
            for (int i = 0; i < n; i++)
                m.Entries.Add(new CharacterListEntry
                {
                    Id = r.String(AccountLimits.IdText),
                    Name = r.String(AccountLimits.CharacterName * 2),
                    Card = r.String(AccountLimits.CardText),
                    LastPlayedMs = r.I64(),
                    Online = r.Bool(),
                });
            m.Message = r.String(AccountLimits.Message);
            r.ExpectEnd();
            return m;
        }

        public static byte[] EnterResult(EnterResultMessage m) => new FrameWriter().U8(AccountOps.EnterResult).Bool(m.Ok).String(Cap(m.Message), AccountLimits.Message).ToArray();

        public static EnterResultMessage ReadEnterResult(FrameReader r)
        {
            var m = new EnterResultMessage { Ok = r.Bool(), Message = r.String(AccountLimits.Message) };
            r.ExpectEnd();
            return m;
        }

        public static byte[] Redirect(RedirectMessage m) =>
            new FrameWriter().U8(AccountOps.Redirect).String(m.Host, AccountLimits.HostText).U16(m.Port).String(m.TransferId, AccountLimits.IdText).Bytes(m.Secret, AccountLimits.SecretBytes)
                .String(Cap(m.Message), AccountLimits.Message).ToArray();

        public static RedirectMessage ReadRedirect(FrameReader r)
        {
            var m = new RedirectMessage { Host = r.String(AccountLimits.HostText), Port = r.U16(), TransferId = r.String(AccountLimits.IdText), Secret = r.Bytes(AccountLimits.SecretBytes), Message = r.String(AccountLimits.Message) };
            if (m.Secret.Length != AccountLimits.SecretBytes || m.Port == 0 || m.Host.Length == 0)
                throw new ProtocolException("A malformed redirect.");
            r.ExpectEnd();
            return m;
        }

        public static byte[] Notice(string text) => new FrameWriter().U8(AccountOps.Notice).String(Cap(text), AccountLimits.Message).ToArray();

        public static byte[] Kick(string reason) => new FrameWriter().U8(AccountOps.Kick).String(Cap(reason), AccountLimits.Message).ToArray();

        public static byte[] Pong(uint nonce) => new FrameWriter().U8(AccountOps.Pong).U32(nonce).ToArray();

        public static byte[] PasswordChanged(SimpleResultMessage m) => new FrameWriter().U8(AccountOps.PasswordChanged).Bool(m.Ok).String(Cap(m.Message), AccountLimits.Message).ToArray();

        public static byte[] RedeemResult(SimpleResultMessage m) => new FrameWriter().U8(AccountOps.RedeemResult).Bool(m.Ok).String(Cap(m.Message), AccountLimits.Message).ToArray();

        public static byte[] LoggedOutEverywhere(SimpleResultMessage m) => new FrameWriter().U8(AccountOps.LoggedOutEverywhere).Bool(m.Ok).String(Cap(m.Message), AccountLimits.Message).ToArray();

        public static SimpleResultMessage ReadSimpleResult(FrameReader r)
        {
            var m = new SimpleResultMessage { Ok = r.Bool(), Message = r.String(AccountLimits.Message) };
            r.ExpectEnd();
            return m;
        }

        /// <summary>Messages shown to players are cut to the limit instead of failing the whole reply.</summary>
        internal static string Cap(string s, int max = AccountLimits.Message)
        {
            s = s ?? "";
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
