#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GameNet.Accounts;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>One row of the table of client account operations a node may relay.</summary>
    public sealed class AccountOpRule
    {
        /// <summary>The op byte of the account protocol (<c>GameNet.Accounts.AccountOps</c>).</summary>
        public byte Op { get; }
        public string Name { get; }
        /// <summary>The roles whose clients may use it through their node.</summary>
        public LinkRole Roles { get; }
        public string Note { get; }

        internal AccountOpRule(byte op, string name, LinkRole roles, string note)
        {
            Op = op;
            Name = name;
            Roles = roles;
            Note = note;
        }
    }

    /// <summary>
    /// THE access-control table of the node link, in one place. Three questions, three tables, all explicit and all closed (anything not listed is refused):
    /// <list type="number">
    /// <item><b>Which messages may a node of this role send?</b> The <c>Senders</c> of <see cref="LinkOpcodes"/>. No role may send a hub-to-node message, a reserved handshake message or a number that is not an opcode.</item>
    /// <item><b>Which database operations?</b> The <c>Roles</c> of <see cref="RpcOps"/>.</item>
    /// <item><b>Which account operations may a CLIENT relay through a node of this role?</b> <see cref="AccountOpRows"/>: a city relays everything a logged-in or logging-in client does; a dungeon (or zone) only
    /// Redeem, Ping and Logout. The dev login exists for nobody: it is not part of the node link. The hub checks this on the DECRYPTED op byte (the node only moves opaque frames).</item>
    /// </list>
    /// The tables are what a verifier reads; <see cref="Version"/> is the "role ACL version" of the Welcome message and a test ties it to <see cref="Digest"/>, so no row can change without a version bump.
    /// </summary>
    public static class LinkAcl
    {
        /// <summary>
        /// The ACL version announced in Welcome. Changing ANY row of the three tables means bumping this number and the digest pinned next to it in the tests.
        /// </summary>
        public const int Version = 3;

        private static readonly AccountOpRule[] AccountRows = BuildAccountRows();
        private static readonly AccountOpRule[] AccountByOp = IndexAccount(AccountRows);

        /// <summary>The account operations (both directions of the account protocol: server-to-client ops have an explicit "nobody" row).</summary>
        public static IReadOnlyList<AccountOpRule> AccountOpRows => AccountRows;

        /// <summary>
        /// The ONE conversion from the transport's role to the link's ACL role. A role that is not City, Dungeon or Zone (an unset role, a made-up number) becomes <see cref="LinkRole.None"/>, which every check of this class and
        /// <see cref="LinkCodec.DecodeFromNode"/> REFUSES: an integration bug must fail closed.
        /// </summary>
        public static LinkRole FromNodeRole(NodeRole role)
        {
            switch (role)
            {
                case NodeRole.City: return LinkRole.City;
                case NodeRole.Dungeon: return LinkRole.Dungeon;
                case NodeRole.Zone: return LinkRole.Zone;
                default: return LinkRole.None;
            }
        }

        /// <summary>Exactly one of City, Dungeon, Zone.</summary>
        public static bool IsSingleRole(LinkRole role) => role == LinkRole.City || role == LinkRole.Dungeon || role == LinkRole.Zone;

        /// <summary>May a node of <paramref name="role"/> send this message on an ESTABLISHED link? False for hub-to-node messages, reserved handshake messages and unknown roles.</summary>
        public static bool Accepts(LinkRole role, LinkOpcode opcode) => Accepts(role, (byte)opcode);

        /// <summary>The same for a raw wire value; false for a value that is not an opcode.</summary>
        public static bool Accepts(LinkRole role, byte opcode)
        {
            if (!IsSingleRole(role) || !LinkOpcodes.TryGet(opcode, out LinkOpcodeInfo row))
                return false;
            return row.Direction == LinkDirection.NodeToHub && (row.Phase & LinkPhase.Established) != 0 && (row.Senders & role) == role;
        }

        /// <summary>May a node of <paramref name="role"/> ask for this database operation?</summary>
        public static bool Accepts(LinkRole role, RpcOp op) => AcceptsRpc(role, (byte)op);

        public static bool AcceptsRpc(LinkRole role, byte op)
        {
            if (!IsSingleRole(role) || !RpcOps.TryGet(op, out RpcOpInfo row))
                return false;
            return (row.Roles & role) == role;
        }

        /// <summary>May a client relay this account operation through a node of <paramref name="role"/>? False for the dev login, for the server-to-client ops, for an unknown byte and for an unknown role.</summary>
        public static bool MayRelayAccountOp(LinkRole role, byte accountOp)
        {
            if (!IsSingleRole(role))
                return false;
            AccountOpRule row = AccountByOp[accountOp];
            return row != null && (row.Roles & role) == role;
        }

        /// <summary>"city", "dungeon" or "zone" (lower case, exactly): the spelling of the hub's allow-list file.</summary>
        public static bool TryParseRole(string text, out LinkRole role)
        {
            switch (text)
            {
                case "city":
                    role = LinkRole.City;
                    return true;
                case "dungeon":
                    role = LinkRole.Dungeon;
                    return true;
                case "zone":
                    role = LinkRole.Zone;
                    return true;
                default:
                    role = LinkRole.None;
                    return false;
            }
        }

        public static string RoleName(LinkRole role)
        {
            switch (role)
            {
                case LinkRole.City: return "city";
                case LinkRole.Dungeon: return "dungeon";
                case LinkRole.Zone: return "zone";
                default: return "";
            }
        }

        /// <summary>
        /// SHA-256 (lower-case hex) of a canonical text of all three tables. A test pins it next to <see cref="Version"/>: a changed row changes the digest and fails the test until the version is bumped and the pin updated.
        /// </summary>
        public static string Digest()
        {
            var sb = new StringBuilder();
            sb.Append("opcodes\n");
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
                sb.Append(r.Value.ToString("x2", CultureInfo.InvariantCulture)).Append('|').Append(r.Name).Append('|').Append((int)r.Direction).Append('|').Append((int)r.Phase).Append('|').Append((int)r.Senders).Append('\n');
            sb.Append("rpc\n");
            foreach (RpcOpInfo r in RpcOps.Rows)
                sb.Append(r.Value.ToString("x2", CultureInfo.InvariantCulture)).Append('|').Append(r.Name).Append('|').Append((int)r.Roles).Append('\n');
            sb.Append("account\n");
            foreach (AccountOpRule r in AccountRows)
                sb.Append(r.Op.ToString("x2", CultureInfo.InvariantCulture)).Append('|').Append(r.Name).Append('|').Append((int)r.Roles).Append('\n');
            using (SHA256 sha = SHA256.Create())
                return Hex.Encode(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        private static AccountOpRule[] IndexAccount(AccountOpRule[] rows)
        {
            var index = new AccountOpRule[256];
            foreach (AccountOpRule r in rows)
                index[r.Op] = r;
            return index;
        }

        private static AccountOpRule[] BuildAccountRows()
        {
            const LinkRole city = LinkRole.City;
            const LinkRole all = LinkRole.All;
            const LinkRole none = LinkRole.None;
            const string reply = "A server-to-client message: a client can never send it, so no role may relay it.";
            return new[]
            {
                new AccountOpRule(AccountOps.Login, "Login", city, "Logging in happens at the city (the front door)."),
                new AccountOpRule(AccountOps.Register, "Register", city, ""),
                new AccountOpRule(AccountOps.DevLogin, "DevLogin", none, "Does not exist on the node link: no role may relay it (a hub that accepts node links refuses to start with dev logins enabled)."),
                new AccountOpRule(AccountOps.ListCharacters, "ListCharacters", city, ""),
                new AccountOpRule(AccountOps.CreateCharacter, "CreateCharacter", city, ""),
                new AccountOpRule(AccountOps.DeleteCharacter, "DeleteCharacter", city, ""),
                new AccountOpRule(AccountOps.EnterWorld, "EnterWorld", city, ""),
                new AccountOpRule(AccountOps.LeaveWorld, "LeaveWorld", city, ""),
                new AccountOpRule(AccountOps.ChangePassword, "ChangePassword", city, ""),
                new AccountOpRule(AccountOps.Logout, "Logout", all, "Every node may end the session."),
                new AccountOpRule(AccountOps.Ping, "Ping", all, ""),
                new AccountOpRule(AccountOps.Redeem, "Redeem", all, "A client arriving after a redirect presents its secret at the destination."),
                new AccountOpRule(AccountOps.Resume, "Resume", city, "A remembered device logs in with its resume token: like Login, it happens at the city (the front door)."),
                new AccountOpRule(AccountOps.LogOutEverywhere, "LogOutEverywhere", city, "The owner re-sends the current password: like ChangePassword, it happens at the city."),

                new AccountOpRule(AccountOps.ServerInfo, "ServerInfo", none, reply),
                new AccountOpRule(AccountOps.LoginResult, "LoginResult", none, reply),
                new AccountOpRule(AccountOps.Characters, "Characters", none, reply),
                new AccountOpRule(AccountOps.EnterResult, "EnterResult", none, reply),
                new AccountOpRule(AccountOps.Redirect, "Redirect", none, reply),
                new AccountOpRule(AccountOps.Notice, "Notice", none, reply),
                new AccountOpRule(AccountOps.Kick, "Kick", none, reply),
                new AccountOpRule(AccountOps.Pong, "Pong", none, reply),
                new AccountOpRule(AccountOps.PasswordChanged, "PasswordChanged", none, reply),
                new AccountOpRule(AccountOps.RedeemResult, "RedeemResult", none, reply),
                new AccountOpRule(AccountOps.LoggedOutEverywhere, "LoggedOutEverywhere", none, reply),
            };
        }
    }
}
#endif
