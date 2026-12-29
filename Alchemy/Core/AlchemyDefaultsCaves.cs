using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The cave pack of the built-in alchemy: herbs that grow underground and nowhere else (see Procedural/Caves). They hold
/// substances the chemistry already knows, in mixtures no plant of the surface has - a stonebloom brings the iron its own sap
/// needs, widow's lace its own acid - so they are new roads to the potions there are, and change no brew that worked before.
/// Spoilers: <c>Documentation/Alchemy/05-Default-Chemistry.md</c> (the "Cave pack" section).
/// </summary>
public static partial class AlchemyDefaults
{
    private static List<IngredientPreset> CaveIngredients() => new List<IngredientPreset>
    {
        I("Dripbell", "Pale bells that catch the water of a cave drop by drop. Steeped hot they heal, as nettles do, and bring their own water.", MaterialKind.Herb, 3f, 0.05f, new Color(0.72f, 0.88f, 1f), 15f, 9f,
            "the bells open and let their drops go", Whole, (NettleSap, 2.6f, 0.85f), (Water, 3f, 1f), (PlantFibre, 0.3f, 0.3f)).Hard(0.1f),
        I("Glimmer Moss", "A moss full of small lights. The dew in it is the moon's, though the moon has never seen it.", MaterialKind.Herb, 5f, 0.05f, new Color(0.3f, 0.9f, 0.78f), 20f, 10f,
            "the lights leave the moss and drift through the liquid", Whole, (MoonDew, 2.6f, 0.75f), (PlantFibre, 0.5f, 0.3f)).Hard(0.15f),
        I("Stonebloom", "A flower with petals like chips of slate. Its sap brings the iron it needs: steeped hot, it sets into a stoneskin elixir by itself.", MaterialKind.Herb, 9f, 0.15f, new Color(0.5f, 0.51f, 0.56f), 35f, 12f,
            "the petals ring against the vessel as they sink", Whole, (TrollSap, 2.4f, 0.55f), (Iron, 0.4f, 0.6f), (GraniteDust, 0.4f, 0.4f)).Hard(0.75f),
        I("Widow's Lace", "A pale fungus under a veil of threads. Bitter and sour at once: gently warmed, it makes an antidote and needs no vinegar for it.", MaterialKind.Herb, 8f, 0.03f, new Color(0.95f, 0.94f, 0.9f), 25f, 12f,
            "the veil comes loose and hangs in the liquid", Whole, (Absinthin, 1.2f, 0.4f), (CitricAcid, 0.25f, 0.8f), (FungalPulp, 0.5f, 0.4f)).Hard(0.1f),
        I("Echo Orchid", "A violet orchid that grows out of bare rock. Its scent clears the head: hot spirit draws it out. In spirit that is only warm the dew in the flower comes first.", MaterialKind.Herb, 11f, 0.03f, new Color(0.66f, 0.34f, 0.88f), 20f, 12f,
            "a clear, cold scent, as of far halls", Whole, (SageOil, 0.9f, 0.6f), (MoonDew, 0.9f, 0.7f), (Water, 0.3f, 1f)).Hard(0.1f),
        I("Wyrmroot", "It is said to grow where a wyrm has bled. Resin and ichor sleep in it, and only hot oil wakes them.", MaterialKind.Herb, 18f, 0.15f, new Color(0.4f, 0.1f, 0.07f), 45f, 38f,
            "the root spits sparks", Whole, (EmberResin, 2.2f, 0.5f), (DraconicIchor, 0.5f, 0.35f), (PlantFibre, 0.5f, 0.3f)).Hard(0.8f),
        I("Void Lily", "A black flower round a violet spark, from the deepest halls. No other plant holds so much magic, and it wakes by day and by night.", MaterialKind.Herb, 24f, 0.05f, new Color(0.3f, 0.14f, 0.5f), 12f, 8f,
            "the black runs out of the petals and the liquid sparkles", Whole, (LotusNectar, 4.5f, 0.9f), (ShadowSpores, 0.6f, 0.5f)).Hard(0.1f),
        I("Gloomberries", "Blue berries that shine a little. Sweet and sour: they ferment by themselves, given yeast and a warm place.", MaterialKind.Herb, 2f, 0.05f, new Color(0.24f, 0.3f, 0.9f), 12f, 12f,
            "the berries burst and stain the liquid blue", Whole, (Sugars, 1.2f, 0.9f), (CitricAcid, 0.4f, 0.8f), (Water, 1.2f, 1f)).Hard(0.1f),
        I("Brood Eggs", "Soft eggs of something that crawls. The jelly in them is deadly, and hot spirit makes venom of it.", MaterialKind.MonsterPart, 5f, 0.1f, new Color(0.86f, 0.62f, 0.5f), 10f, 14f,
            "the eggs give way without a sound", Whole, (NightshadeJuice, 1.2f, 0.8f), (Albumen, 1f, 0.8f)).Hard(0.05f),
    };
}
