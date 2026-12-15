using System;

namespace GameNet.Persistence
{
    /// <summary>The names of the sections the game writes beyond the first eight (<see cref="SectionNames"/>). <see cref="SectionPolicy.GameSections"/> must list every one (a test checks it).</summary>
    public static class GameSections
    {
        public const string Injuries = "injuries";
        public const string Runes = "runes";
        /// <summary>What runs on a clock: timed effects, ability cooldowns and charges, temporary traits (see <see cref="TimedStateData"/>).</summary>
        public const string Effects = "effects";

        /// <summary>Every section name the game writes: the original eight and the three above.</summary>
        public static readonly string[] All =
        {
            SectionNames.Card, SectionNames.Profile, SectionNames.Progression, SectionNames.Vitals, SectionNames.Inventory, SectionNames.Wallet, SectionNames.Location, SectionNames.Knowledge,
            Injuries, Runes, Effects,
        };
    }

    /// <summary>
    /// The shape each section's text must have before the game parses it: size, nesting, array lengths. The numbers are CEILINGS well above what the game writes (a character's whole record is a few tens of KiB), so an honest record never meets them and
    /// a record written by a compromised node cannot make a parser build a million objects. A section that fails restores the DEFAULT for the optional ones (injuries, runes: the character plays, with a log line) and refuses the load for the ones that
    /// hold items and money (a default there would be stored over the real thing).
    /// </summary>
    public static class SectionLimits
    {
        /// <summary>The ceiling of every JSON section: the database's own cap per section.</summary>
        public static readonly int MaxSectionChars = SectionPolicy.DefaultMaxSectionBytes;

        /// <summary>Limits for the JSON text of <paramref name="section"/>; null for a section that is not JSON (the card is one line of text; injuries are base64).</summary>
        public static JsonLimits JsonFor(string section)
        {
            switch (section)
            {
                case SectionNames.Card:
                case GameSections.Injuries:
                    return null;
                case SectionNames.Vitals:
                case SectionNames.Location:
                    return new JsonLimits { MaxChars = 8 * 1024, MaxDepth = 4, MaxArrayItems = 64, MaxObjectKeys = 64, MaxStringChars = 256, MaxTokens = 512 };
                case SectionNames.Wallet:
                    return new JsonLimits { MaxChars = 32 * 1024, MaxDepth = 6, MaxArrayItems = 512, MaxObjectKeys = 64, MaxStringChars = 256, MaxTokens = 8_192 };
                case SectionNames.Progression:
                    return new JsonLimits { MaxChars = 128 * 1024, MaxDepth = 6, MaxArrayItems = 8_192, MaxObjectKeys = 64, MaxStringChars = 512, MaxTokens = 100_000 };
                case GameSections.Runes:
                    return new JsonLimits { MaxChars = 192 * 1024, MaxDepth = 12, MaxArrayItems = 4_096, MaxObjectKeys = 256, MaxStringChars = 4_096, MaxTokens = 200_000 };
                case GameSections.Effects:
                    // three short lists of flat records (TimedStateRules caps them at 64, 64 and 32 entries)
                    return new JsonLimits { MaxChars = 64 * 1024, MaxDepth = 4, MaxArrayItems = 128, MaxObjectKeys = 32, MaxStringChars = 256, MaxTokens = 16_384 };
                case SectionNames.Knowledge:
                    // four journals, each a JSON document inside a string
                    return new JsonLimits { MaxChars = MaxSectionChars, MaxDepth = 4, MaxArrayItems = 64, MaxObjectKeys = 16, MaxStringChars = MaxSectionChars, MaxTokens = 1_024 };
                default:
                    // the profile, the inventory and anything else: the database's cap, a generous nesting
                    return new JsonLimits { MaxChars = MaxSectionChars, MaxDepth = 16, MaxArrayItems = 16_384, MaxObjectKeys = 256, MaxStringChars = MaxSectionChars, MaxTokens = 400_000 };
            }
        }

        /// <summary>Largest decoded size of the injuries section.</summary>
        public const int MaxInjuryBytes = InjurySaveShape.MaxBytes;

        /// <summary>
        /// True when <paramref name="text"/> may be handed to the parser of <paramref name="section"/>. Empty text is "not there" (the caller handles it before asking). <paramref name="problem"/> says why not, short enough for a log line.
        /// </summary>
        public static bool Accepts(string section, string text, out string problem)
        {
            problem = "";
            if (text == null)
            {
                problem = "no text";
                return false;
            }
            if (!SectionPolicy.IsCleanText(text, out int bad))
            {
                problem = "a NUL or an unpaired surrogate at character " + bad;
                return false;
            }
            if (section == GameSections.Injuries)
            {
                if (!SectionBytes.TryDecode(text, MaxInjuryBytes, out byte[] bytes, out problem))
                    return false;
                return InjurySaveShape.Validate(bytes, out problem);
            }
            JsonLimits limits = JsonFor(section);
            if (limits == null)
            {
                if (text.Length > 512)
                {
                    problem = "longer than expected";
                    return false;
                }
                return true;
            }
            return BoundedJson.Check(text, limits, out problem);
        }
    }
}
