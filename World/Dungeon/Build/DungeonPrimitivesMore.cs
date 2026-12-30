using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// What makes the built-in props work: the components a chest, a shrine, a trap or a lever needs besides its shape. (The
    /// theme's and the tables' prefabs bring their own, or get them from here: see <see cref="GiveMechanics"/>.)
    /// </summary>
    public sealed partial class DungeonPrimitives
    {
        /// <summary>How high above the floor a chandelier hangs in a room <paramref name="ceiling"/> meters high.</summary>
        public static float ChandelierHeight(float ceiling) => Mathf.Min(ceiling - 0.6f, Mathf.Clamp(ceiling * 0.55f, 2.9f, 5f));

        private static void Mechanics(GameObject root, DungeonPrimitive kind, int variant, int rhythm, bool standIn)
        {
            switch (kind)
            {
                case DungeonPrimitive.Chest: root.AddComponent<DungeonChest>(); break;
                case DungeonPrimitive.Altar: root.AddComponent<DungeonShrine>(); break;
                case DungeonPrimitive.Fountain:
                {
                    var rest = root.AddComponent<DungeonRestPoint>();
                    rest.uses = 0;
                    rest.cooldown = 60f;
                    break;
                }
                case DungeonPrimitive.HerbPatch:
                    // (The built-in one has real herbs on it, to gather and to eat when they are needed. A model of your own that says nothing about
                    // what grows on it heals whoever uses it, once.)
                    if (standIn)
                        root.AddComponent<DungeonHerb>();
                    break;
                case DungeonPrimitive.PressurePlate: root.AddComponent<DungeonPressurePlate>(); break;
                case DungeonPrimitive.Key: root.AddComponent<DungeonKey>(); break;
                case DungeonPrimitive.Barrel:
                case DungeonPrimitive.Crate:
                case DungeonPrimitive.WineBarrel:
                case DungeonPrimitive.Urn:
                {
                    var b = root.AddComponent<DungeonBreakable>();
                    b.holdToUse = 0f;   // a weapon or the Interact key, not standing next to it
                    b.uses = 0;
                    b.cooldown = 0.2f;
                    break;
                }
                case DungeonPrimitive.Pots:
                {
                    var food = root.AddComponent<DungeonHerb>();
                    food.heal = 0.25f;
                    food.message = "You eat some of the stew. It's still warm.";
                    food.verb = "Eat";
                    break;
                }
                case DungeonPrimitive.RareHerb:
                {
                    if (!standIn)
                        break;
                    var herb = root.AddComponent<DungeonHerb>();
                    herb.heal = 0.6f;
                    herb.message = "The rare herb's bloom restores you.";
                    break;
                }
                case DungeonPrimitive.MapTable:
                {
                    var table = root.AddComponent<DungeonMapTable>();
                    table.uses = 0;
                    table.holdToUse = 1.5f;
                    table.cooldown = 3f;
                    break;
                }
                case DungeonPrimitive.BloodAltar:
                case DungeonPrimitive.CursedAltar:
                {
                    var altar = root.AddComponent<DungeonGamblingAltar>();
                    altar.price = kind == DungeonPrimitive.BloodAltar ? DungeonGamblingAltar.Price.Blood : DungeonGamblingAltar.Price.Curse;
                    altar.holdToUse = 2f;
                    altar.interactHold = 1f;
                    break;
                }
                case DungeonPrimitive.Spectators: root.AddComponent<DungeonSpectators>(); break;

                // Traps.
                case DungeonPrimitive.SpikeTrap:
                {
                    Trigger(root, new Vector3(0f, 0.5f, 0f), new Vector3(1.2f, 1f, 1.2f));
                    var spikes = root.AddComponent<DungeonHazard>();
                    spikes.form = DamageForm.Pierce;
                    spikes.spikeRise = 0.42f;
                    break;
                }
                case DungeonPrimitive.LavaPool:
                {
                    float r = PropModels.LavaRadius(variant);
                    Hazard(root, new Vector3(0f, 0.5f, 0f), new Vector3(r * 1.9f, 1f, r * 1.5f), DungeonHazard.Timing.Constant, ElementType.Fire, DamageType.Magical, 7f, 0.5f, rhythm);
                    break;
                }
                case DungeonPrimitive.SporeVent:
                    Hazard(root, new Vector3(0f, 0.9f, 0f), new Vector3(2.2f, 1.8f, 2.2f), DungeonHazard.Timing.Cycle, ElementType.Poison, DamageType.Magical, 6f, 0.6f, rhythm);
                    break;
                case DungeonPrimitive.FireTrap:
                    Hazard(root, new Vector3(0f, 1.1f, 0f), new Vector3(1.2f, 2.2f, 1.2f), DungeonHazard.Timing.Cycle, ElementType.Fire, DamageType.Magical, 14f, 0.5f, rhythm);
                    break;
                case DungeonPrimitive.PoisonPlant:
                    Hazard(root, new Vector3(0f, 0.6f, 0f), new Vector3(1.3f, 1.2f, 1.3f), DungeonHazard.Timing.Constant, ElementType.Poison, DamageType.Magical, 4f, 0.8f, rhythm);
                    break;
                case DungeonPrimitive.BladeTrap: root.AddComponent<DungeonBladeTrap>().phaseOffset = (rhythm % 7) * 0.37f; break;
                case DungeonPrimitive.LogTrap:
                {
                    var trap = root.AddComponent<DungeonBladeTrap>();
                    trap.axis = DungeonBladeTrap.SwingAxis.ForwardBack;
                    trap.damage = 14f;
                    trap.knockback = 6f;
                    trap.amplitude = 50f;
                    trap.period = 3.2f;
                    trap.bladeSize = new Vector3(1.9f, 0.7f, 0.7f);
                    trap.phaseOffset = (rhythm % 5) * 0.53f;
                    break;
                }
                case DungeonPrimitive.DartTrap: root.AddComponent<DungeonDartTrap>(); break;

                case DungeonPrimitive.EntrancePortal:
                case DungeonPrimitive.ExitPortal:
                    Trigger(root, new Vector3(0f, 1.4f, 0f), new Vector3(2.2f, 2.6f, 0.8f));   // (the builder adds the portal)
                    break;
            }
        }

        private static void Trigger(GameObject root, Vector3 center, Vector3 size)
        {
            var trigger = root.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = center;
            trigger.size = size;
        }

        private static void Hazard(GameObject root, Vector3 center, Vector3 size, DungeonHazard.Timing timing, ElementType element, DamageType type,
            float damage, float interval, int rhythm)
        {
            Trigger(root, center, size);
            var hazard = root.AddComponent<DungeonHazard>();
            hazard.timing = timing;
            hazard.element = element;
            hazard.damageType = type;
            hazard.damage = damage;
            hazard.interval = interval;
            hazard.spikeRise = 0f;
            hazard.phaseOffset = (rhythm % 11) * 0.29f;
        }
    }
}
