using System;

namespace GameNet.Persistence
{
    /// <summary>
    /// The ONE place that decides how a password hash is made for a server or for a tool that writes accounts (the running server, the editor's Create Account window, a future operator verb): the pepper (a file, else the
    /// environment), the iteration floor, and the refusal to make an account with the weaker scheme where a pepper is expected. A tool that builds its own bare <see cref="AccountPolicy"/> writes unpeppered, low-iteration hashes
    /// for the very accounts that matter most (the admin and game-master accounts).
    /// </summary>
    public static class AccountPolicyDefaults
    {
        /// <summary>The base policy for anything that WRITES password hashes: the floor of <see cref="PasswordHasher.DefaultIterations"/> whatever the settings asset says (an older asset keeps an older number), and the pepper given.</summary>
        public static AccountPolicy ForHashing(int passwordIterations, IPepperProvider pepper, bool requirePepper = false)
        {
            return new AccountPolicy
            {
                PasswordIterations = passwordIterations,
                IterationFloor = PasswordHasher.DefaultIterations,
                Pepper = pepper ?? NoPepper.Instance,
                RequirePepper = requirePepper,
            };
        }

        /// <summary>
        /// The policy of an operator's TOOL (an account made from the editor): the pepper from <c>SM_PASSWORD_PEPPER_FILE</c> or <c>SM_PASSWORD_PEPPER</c> exactly as the server finds it, the same iteration floor. False with a
        /// problem when the pepper settings are malformed (the tool must not write a weaker hash because it could not read them). The account service then refuses a database that is protected by a pepper this process does not hold.
        /// </summary>
        public static bool TryForOperatorTool(int passwordIterations, Func<string, string> getEnvironment, out AccountPolicy policy, out string problem)
        {
            policy = null;
            if (!StaticPepper.TryFromEnvironmentOrFile(getEnvironment, out IPepperProvider pepper, out problem))
                return false;
            policy = ForHashing(passwordIterations, pepper, false);
            return true;
        }
    }
}
