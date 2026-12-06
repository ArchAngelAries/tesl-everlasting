using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-26/ENG-27 follow-up (head, 1.0.9 G): the 11 original items whose Summon gets the item as Self since 4e358c7 (besides
    // Throne Aligned and Bone Bow, which have their own tests). Each is equipped for real (paid, from the hand) and its Summon's
    // effect is checked in the match state against the card text; effects that last "this turn" or "until your next turn" are
    // checked to end then. A failure lists every attribute the equip changed on the wielder.
    public static class ItemSummonEffectTests
    {
        private const int Mudcrab = 620729069, Leviathan = 1427457192, Anklesnapper = -602835722;
        private const int AssassinsBow = 1120164086, DragonPriestMask = 566291003, EbonthreadCloak = 904674213, EmbassyDisguise = -2080011094,
            EnchantedRing = 1563575948, Gavel = -30508510, HorseArmor = 1377641776, RingOfImaginaryMight = -1787424156, SixthHouseAmulet = -342045322,
            TreasureMap = -1007280623, TreasureMapAlt = 1192359657;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            // "Summon: Give the wielder Cover at the end of turn."
            test("item-effect-assassins-bow-cover-at-end-of-turn", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    Dictionary<AttributeType, int> before = Snapshot(wielder);
                    Equip(f, AssassinsBow, wielder, me);
                    string changed = Diff(before, Snapshot(wielder));
                    f.EndTurn();
                    Require(Stat(wielder, AttributeType.Cover) > 0, "Assassin's Bow: no Cover after the turn ended. Equip changed: " + changed);
                }
            });
            // "Summon: Trigger the wielder's summon ability." (Mudcrab Anklesnapper: "Summon: Deal 1 damage to your opponent.")
            test("item-effect-dragon-priest-mask-repeats-the-wielders-summon", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Anklesnapper, me, GameZoneName.CreatureBoard, 0);
                    int health = f.Avatar(1 - me).CurrentHealth;
                    Equip(f, DragonPriestMask, wielder, me);
                    Require(f.Avatar(1 - me).CurrentHealth == health - 1,
                        "Dragon Priest Mask: the opponent went from " + health + " to " + f.Avatar(1 - me).CurrentHealth + " health; the wielder's Summon deals 1.");
                }
            });
            // "Summon: Your opponent can't target the wielder with actions until your next turn."
            test("item-effect-ebonthread-cloak-untargetable-until-your-next-turn", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    Dictionary<AttributeType, int> before = Snapshot(wielder);
                    Equip(f, EbonthreadCloak, wielder, me);
                    string changed = Diff(before, Snapshot(wielder));
                    Require(Stat(wielder, AttributeType.ImmuneToEnemyActionTargeting) > 0, "Ebonthread Cloak: the wielder can be targeted by enemy actions. Equip changed: " + changed);
                    f.EndTurn();
                    Require(Stat(wielder, AttributeType.ImmuneToEnemyActionTargeting) > 0, "Ebonthread Cloak: the protection ended before the opponent's turn.");
                    f.EndTurn();
                    Require(Stat(wielder, AttributeType.ImmuneToEnemyActionTargeting) == 0, "Ebonthread Cloak: the protection lasts past the start of your next turn.");
                }
            });
            // "Summon: Draw a card. The wielder has Cover until it attacks."
            test("item-effect-embassy-disguise-draws-and-covers-until-it-attacks", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                    ServerCard victim = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0);
                    f.EndTurn(); f.EndTurn();
                    Dictionary<AttributeType, int> before = Snapshot(wielder);
                    ServerCard item = f.Create(EmbassyDisguise, me, GameZoneName.Hand);
                    int hand = f.HandCount(me);
                    Equip(f, item, wielder, me);
                    string changed = Diff(before, Snapshot(wielder));
                    Require(f.HandCount(me) == hand, "Embassy Disguise: hand " + hand + " -> " + f.HandCount(me) + "; equipping takes one and the Summon draws one.");
                    Require(Stat(wielder, AttributeType.Cover) > 0, "Embassy Disguise: no Cover. Equip changed: " + changed);
                    f.Attack(wielder, victim, me);
                    Require(Stat(wielder, AttributeType.Cover) == 0, "Embassy Disguise: Cover stayed after the wielder attacked.");
                }
            });
            // "Summon: Equip the wielder with all copies of Enchanted Ring from your discard pile. Then if the wielder has three or more items, draw a card."
            foreach (int copies in new int[] { 1, 2 })
            {
                int inDiscard = copies;
                test("item-effect-enchanted-ring-equips-" + inDiscard + "-copies-from-discard", delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                    {
                        int me = Me(f);
                        ServerCard wielder = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                        for (int n = 0; n < inDiscard; n++) f.Create(EnchantedRing, me, GameZoneName.Cemetery);
                        f.Create(EnchantedRing, 1 - me, GameZoneName.Cemetery);   // the opponent's copy never comes back
                        ServerCard item = f.Create(EnchantedRing, me, GameZoneName.Hand);
                        int hand = f.HandCount(me);
                        Equip(f, item, wielder, me);
                        int items = Items(f, wielder, me);
                        Require(items == inDiscard + 1, "Enchanted Ring: the wielder has " + items + " items; it should have " + (inDiscard + 1) + ".");
                        int expectedHand = hand - 1 + (inDiscard + 1 >= 3 ? 1 : 0);
                        Require(f.HandCount(me) == expectedHand, "Enchanted Ring: hand " + hand + " -> " + f.HandCount(me) + ", expected " + expectedHand + ".");
                        Require(f.CemeteryHas(1 - me, EnchantedRing), "Enchanted Ring: the opponent's copy left their discard pile.");
                    }
                });
            }
            // "Summon: The wielder is immune to damage this turn."
            test("item-effect-gavel-of-the-ordinator-immune-this-turn-only", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                    ServerCard victim = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                    f.EndTurn(); f.EndTurn();
                    Dictionary<AttributeType, int> before = Snapshot(wielder);
                    Equip(f, Gavel, wielder, me);
                    Dictionary<AttributeType, int> after = Snapshot(wielder);
                    string changed = Diff(before, after);
                    int health = wielder.CurrentHealth;
                    f.Attack(wielder, victim, me);
                    Require(wielder.CurrentHealth == health, "Gavel of the Ordinator: the wielder took damage (" + health + " -> " + wielder.CurrentHealth + "). Equip changed: " + changed);
                    f.EndTurn();
                    string left = Lingering(before, after, Snapshot(wielder));
                    Require(left.Length == 0, "Gavel of the Ordinator: still there after the turn ended: " + left);
                }
            });
            // "Summon: The wielder becomes premium."
            test("item-effect-horse-armor-wielder-becomes-premium", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    wielder.Premium = false;
                    ServerCard item = f.Create(HorseArmor, me, GameZoneName.Hand);
                    item.Premium = false;
                    Equip(f, item, wielder, me);
                    Require(wielder.Premium, "Horse Armor: the wielder is not premium" + (item.Premium ? " (the item became premium instead)." : "."));
                }
            });
            // "+0/+2. Summon: The wielder's power becomes equal to its health."
            test("item-effect-ring-of-imaginary-might-power-equals-health", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    int health = wielder.CurrentHealth + 2;
                    Equip(f, RingOfImaginaryMight, wielder, me);
                    Require(wielder.CurrentHealth == health && Stat(wielder, AttributeType.Attack) == health,
                        "Ring of Imaginary Might: the wielder is " + Stat(wielder, AttributeType.Attack) + "/" + wielder.CurrentHealth + ", expected " + health + "/" + health + ".");
                }
            });
            // "+1/+1. Summon: If the wielder has 5 power or more, it gains a Ward."
            test("item-effect-sixth-house-amulet-ward-only-at-5-power", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                {
                    int me = Me(f);
                    ServerCard strong = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0), weak = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1);
                    Require(Stat(strong, AttributeType.Attack) >= 4 && Stat(weak, AttributeType.Attack) <= 3, "Setup: the wielders' power differs from expected.");
                    Equip(f, SixthHouseAmulet, strong, me);
                    Equip(f, SixthHouseAmulet, weak, me);
                    Require(Stat(strong, AttributeType.Ward) > 0, "Sixth House Amulet: a wielder with " + Stat(strong, AttributeType.Attack) + " power has no Ward.");
                    Require(Stat(weak, AttributeType.Ward) == 0, "Sixth House Amulet: a wielder with " + Stat(weak, AttributeType.Attack) + " power got a Ward.");
                }
            });
            // "+1/+1. Summon: Draw a card. If the wielder has Treasure Hunt, draw something they are hunting for instead." (no hunter here)
            foreach (int id in new int[] { TreasureMap, TreasureMapAlt })
            {
                int map = id;
                test("item-effect-treasure-map-" + map + "-draws-a-card", delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = Fixture(config))
                    {
                        int me = Me(f);
                        ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                        ServerCard item = f.Create(map, me, GameZoneName.Hand);
                        int hand = f.HandCount(me), deck = f.DeckCount(me);
                        Equip(f, item, wielder, me);
                        Require(f.HandCount(me) == hand && f.DeckCount(me) == deck - 1,
                            "Treasure Map: hand " + hand + " -> " + f.HandCount(me) + ", deck " + deck + " -> " + f.DeckCount(me) + "; it should draw one card.");
                    }
                });
            }
        }

        private static OriginalTargetedSummonTests.LifecycleFixture Fixture(GameConfiguration config) { return new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab); }
        private static int Me(OriginalTargetedSummonTests.LifecycleFixture f) { return f.Sim._turnStateStack.Peek().ActivePlayerIndex; }

        private static void Equip(OriginalTargetedSummonTests.LifecycleFixture f, int id, ServerCard wielder, int me) { Equip(f, f.Create(id, me, GameZoneName.Hand), wielder, me); }
        private static void Equip(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard item, ServerCard wielder, int me)
        {
            f.Mana(me, 30); f.Refresh(me);
            f.PlayEquip(item, wielder, me);
            Require(item.ItemTarget == wielder.InstanceId && item.CurrentGameZoneName == GameZoneName.ItemBoard, "Setup: " + item.GetCardName() + " did not equip.");
        }

        private static int Items(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard wielder, int me)
        {
            return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.ItemTarget == wielder.InstanceId; }, f.Sim.Players[me].NetId, GameZoneName.ItemBoard).Count;
        }

        private static int Stat(ServerCard c, AttributeType a) { return c.QueryAttribute(a).Value; }

        private static Dictionary<AttributeType, int> Snapshot(ServerCard c)
        {
            Dictionary<AttributeType, int> values = new Dictionary<AttributeType, int>();
            foreach (AttributeType a in Enum.GetValues(typeof(AttributeType)))
            {
                int v;
                try { v = c.QueryAttribute(a).Value; } catch (Exception) { continue; }
                values[a] = v;
            }
            return values;
        }

        private static string Diff(Dictionary<AttributeType, int> before, Dictionary<AttributeType, int> after)
        {
            List<string> parts = new List<string>();
            foreach (KeyValuePair<AttributeType, int> p in after)
            {
                int old; before.TryGetValue(p.Key, out old);
                if (old != p.Value) parts.Add(p.Key + " " + old + "->" + p.Value);
            }
            return parts.Count == 0 ? "nothing" : string.Join(", ", parts.ToArray());
        }

        // Attributes (not power or health) that the equip changed and that still differ from before it.
        private static string Lingering(Dictionary<AttributeType, int> before, Dictionary<AttributeType, int> equipped, Dictionary<AttributeType, int> now)
        {
            List<string> parts = new List<string>();
            foreach (KeyValuePair<AttributeType, int> p in equipped)
            {
                if (p.Key == AttributeType.Attack || p.Key == AttributeType.MaxHealth) continue;
                int old, cur; before.TryGetValue(p.Key, out old); now.TryGetValue(p.Key, out cur);
                if (old != p.Value && cur != old) parts.Add(p.Key + " " + old + "->" + p.Value + "->" + cur);
            }
            return string.Join(", ", parts.ToArray());
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
