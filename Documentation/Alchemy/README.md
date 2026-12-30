# Alchemy

**Scripts:** `Professions/Alchemy/Core/*` (the rules: no MonoBehaviour), `Professions/Alchemy/Items/*` (ingredient and potion items),
`Professions/Alchemy/Runtime/*` (the station, the player's journal, surroundings, the 3D vessel and its props, the hands-on tools,
generated art), `Professions/Alchemy/UI/*` (the station window and its minigames), `EditorTools/Professions/Alchemy/*` (menus, inspectors, the Alchemy Lab), `Tests/Professions/Alchemy/*` (Edit Mode tests).

An experimentation-based alchemy system. Players grind ingredients in a mortar, put them into a vessel, tend a real fire
(fuel, working the bellows by hand, air vent, water and ice baths), stir with a wooden spoon in the cauldron, wait, add
more while it works, pour it through a filter, decant, skim, let it cool and crystallise, distil — and take out whatever
the mixture **has become**. The cauldron shows its real state in 3D, and outside a test bench the window says only what
is seen: the result and its quality are known once it is bottled, and every bottle's effects follow its own strength
and purity. There is no recipe list: ingredients
are made of *substances* (each extracted at its own pace — faster when ground, at the right pH —, dissolving only as far
as the liquid can hold it, floating, sinking or forming layers by density, evaporating by volatility, stable only in its
own temperature and pH range, clashing with what it is incompatible with), general *reactions* transform substances over
time (by temperature, concentration, catalysts, stirring, layers, pH, contamination, the vessel, the surroundings), and
*outcomes* classify the mixture's actual state when it is bottled. The same ingredients give different results at another
temperature, after more time, in another order, in another vessel, whole or finely ground, stirred evenly or not, in
another solvent, filtered or not — and players discover all of it by experimenting, with a journal that records what
they have seen and how they made it.

The built-in content: 65 ingredients (17 more in the herbal pack, 9 that grow in caves only), 99 substances, 101 reactions, 44 outcomes (healing, vigour, calming, fortitude,
frost, mana, speed, breath, salamander, antidote, sleep, pain relief, lavender, mead, brandy, salve, soap, ink, venom,
bloodmoss, stormcall, starfrost, shadows, dragonheart, ginger, spiced mead, rosewater, wakefulness, restoration, phoenix,
featherfall, vitriol, berserker, panacea, blessed, gillweed, fireward...), with reversible reactions, competing and dependent reactions, alternative
pathways and branches,
3 filters, 4 fuels, 6 vessels. With Animal Husbandry in the project, three veterinary outcomes join them at start (a
vermifuge, an antiseptic wash and an electrolyte drench, from `Professions/Animals/Runtime/AnimalAlchemy.cs`): names for liquids the
existing ingredients already make, with no new substance or reaction, so no existing brew changes
([05 §7](05-Default-Chemistry.md#7-veterinary-medicines-animal-husbandry)).

| Chapter | What it covers |
|---|---|
| [01 — Overview and Setup](01-Overview-and-Setup.md) | Two-minute setup, how a player brews (the grinding, fire and stirring minigames), what the window shows (test bench or workshop), station settings, the 3D vessel, the spoon, bellows and filter by hand (and the stats behind them), each bottle's strength |
| [02 — Simulation Rules](02-Simulation-Rules.md) | The mixture's state, the step, extraction (grind levels, evenness, pH), solubility, saturation and crystals, reactions and thermal / pH stability, the fire, baths, boiling, evaporation and distillation, stirring, layers and density, acidity, compatibility and contamination, filtering / decanting / skimming, vessels, conditions, reproducibility, saving |
| [03 — Authoring Content](03-Authoring-Content.md) | Properties, substances, reactions, outcomes, ingredients, forms, filters, fuels, vessels, condition sources, content packs — all without code |
| [04 — Discovery and the Journal](04-Discovery-and-Journal.md) | What players know and how they learn it; failed experiments; reproducing a discovery |
| [05 — The Default Chemistry](05-Default-Chemistry.md) | **Spoilers**: every built-in ingredient, substance, reaction, outcome, filter, fuel and vessel, with measured example procedures; the veterinary medicines of Animal Husbandry |
| [06 — Scripting and Extending](06-Scripting-and-Extending.md) | `AlchemyBrew` and `AlchemyStation` APIs, the minigame components, events, custom conditions and condition sources, saving, networking hook |
| [07 — Editor Tools and Testing](07-Editor-Tools-and-Testing.md) | Menus, inspectors, the Alchemy Lab (timeline and outcome map), Edit Mode tests |

```mermaid
flowchart LR
    subgraph Data["Configuration (assets, no code)"]
        DB["Alchemy Database<br/>properties · substances<br/>reactions · outcomes<br/>forms · filters · fuels"]
        EQ["Alchemy Equipment<br/>(cauldron, alembic, retort,<br/>basin, still, dish)"]
        ING["Ingredient items<br/>(what they release)"]
    end
    subgraph Core["Rules (Professions/Alchemy/Core, pure C#)"]
        BREW["AlchemyBrew<br/>history · clock · events"] --> MIX["AlchemyMixture<br/>amounts · temperature · fire<br/>stirring · layers · pH<br/>vapour · distillate"]
        SIM["AlchemySimulator<br/>fixed steps"] --> MIX
        EVAL["AlchemyEvaluator<br/>state → outcome, quality"]
        JOURNAL["AlchemyJournal<br/>what the player knows"]
        LOOK["AlchemyLook<br/>state → what is seen"]
    end
    subgraph Scene["Scene side (Professions/Alchemy/Runtime, UI)"]
        ST["AlchemyStation<br/>(interactable, inventory)"]
        UI["AlchemyStationUI<br/>(mortar, fire, stir pad)"]
        VIS["AlchemyStationVisuals<br/>(3D liquid, fire bed, props)"]
        HANDS["AlchemyHandsOn<br/>(spoon, bellows, filter)"]
        KN["AlchemyKnowledge<br/>(on the player, saved)"]
        SUR["Condition sources<br/>(weather, clock, your own)"]
    end
    DB --> BREW
    EQ --> BREW
    ING -- "add" --> ST
    ST --> BREW
    SUR -- "variables" --> ST
    BREW --> EVAL
    ST -- "bottle / empty" --> EVAL
    EVAL -- "items" --> ST
    BREW --> LOOK
    LOOK --> VIS
    LOOK -- "words" --> UI
    BREW -- "events" --> VIS
    BREW -- "events, state" --> UI
    UI -- "take up a tool" --> HANDS
    HANDS -- "requests" --> ST
    HANDS --> VIS
    ST --> KN --> JOURNAL
    UI -- "requests" --> ST
```

The rules never depend on the window, animations or sounds: a preparation is a plain object that tests, the editor
and a server can run without a scene.
