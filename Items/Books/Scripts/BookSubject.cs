using System;

/// <summary>What a book is about, and what a shelf holds: a chapel's shelf prefers books of faith, a forge's books of crafts.</summary>
[Flags]
public enum BookSubject
{
    None = 0,
    /// <summary>Kings, wars that are over, families, places.</summary>
    History = 1 << 0,
    /// <summary>Saints, hymns, sermons, parish registers.</summary>
    Faith = 1 << 1,
    /// <summary>Spells, stars, experiments.</summary>
    Magic = 1 << 2,
    /// <summary>Herbs, animals, medicine.</summary>
    Nature = 1 << 3,
    /// <summary>Weapons, drill, watch logs, sieges.</summary>
    War = 1 << 4,
    /// <summary>Smiths, builders, miners.</summary>
    Craft = 1 << 5,
    /// <summary>Kitchens, cellars, inns, good manners.</summary>
    Household = 1 << 6,
    /// <summary>Journeys, maps, the sea.</summary>
    Travel = 1 << 7,
    /// <summary>Laws, trials, prisoners.</summary>
    Law = 1 << 8,
    /// <summary>Tales, fables, songs.</summary>
    Stories = 1 << 9,
    /// <summary>Graves, epitaphs, the rites for the dead.</summary>
    Death = 1 << 10,
    /// <summary>Money, goods, ledgers.</summary>
    Trade = 1 << 11,
    /// <summary>Fits every shelf.</summary>
    Anything = History | Faith | Magic | Nature | War | Craft | Household | Travel | Law | Stories | Death | Trade,
}
