using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-43: Mentor's Ring copies keywords from the creature "equipped with Self", so its Summon needs the item as Self; other
    // item Summons run as the wielder. Real paid equips of the Ring, and a table of what every item's Summon does on one board
    // (compare two builds' tables).
    public static class ItemSummonSelfTests
    {
        private const int Mudcrab = 620729069, Leviathan = 1427457192, MentorsRing = -325303670, GreenheartKnight = 1150554134, IronSword = -1808851552;

        public static void Run(GameConfiguration config, string directory, Action<string, Action> test)
        {
            test("item-summon-self-mentors-ring-gives-the-wielders-keywords-to-friends", delegate { Ring(config, false); });
            test("item-summon-self-mentors-ring-ignores-another-creatures-item", delegate { Ring(config, true); });
            test("item-summon-self-mentors-ring-wielder-without-keywords", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0), friend = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, 1);
                    ServerCard ring = f.Create(MentorsRing, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me); f.PlayEquip(ring, wielder, me);
                    Require(ring.ItemTarget == wielder.InstanceId, "The ring is not equipped.");
                    Require(Keywords(wielder) == "[]" && Keywords(friend) == "[Charge ]", "Keywords changed: wielder " + Keywords(wielder) + ", friend " + Keywords(friend));
                }
            });
            test("item-summon-self-mentors-ring-without-other-friends", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, 0), enemy = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0);
                    ServerCard ring = f.Create(MentorsRing, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me); f.PlayEquip(ring, wielder, me);
                    Require(ring.ItemTarget == wielder.InstanceId, "The ring is not equipped.");
                    Require(Keywords(wielder) == "[Charge ]" && Keywords(enemy) == "[]", "Keywords changed: wielder " + Keywords(wielder) + ", enemy " + Keywords(enemy));
                }
            });
            test("item-summon-self-outcome-table", delegate { Outcomes(config, Path.Combine(directory, "item-summon-outcomes.tsv")); });
        }

        private static void Ring(GameConfiguration config, bool otherItem)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, 0), same = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0),
                    other = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1), enemy = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0);
                f.Event(delegate {
                    ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek());
                    wielder.AddEnchantment(gs, new EnchantmentInstance(EnchantmentUtilities.CreateKeywordEnchantment(AttributeType.Deathtouch), 1, 0, wielder), wielder);
                    other.AddEnchantment(gs, new EnchantmentInstance(EnchantmentUtilities.CreateKeywordEnchantment(AttributeType.Drain), 1, 0, other), other);
                    wielder.RecalculateEnchantmentsWithTriggers(gs, wielder); other.RecalculateEnchantmentsWithTriggers(gs, other);
                });
                // the triggers those changes queued resolve before the ring is played
                for (int i = 0; i < 32; i++) LifecycleRestoration.FixedUpdate(f.Sim);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
                f.Mana(me, 30);
                if (otherItem)
                {
                    ServerCard sword = f.Create(IronSword, me, GameZoneName.Hand);
                    f.Refresh(me); f.PlayEquip(sword, other, me);
                }
                ServerCard ring = f.Create(MentorsRing, me, GameZoneName.Hand);
                f.Refresh(me); f.PlayEquip(ring, wielder, me);
                Require(ring.ItemTarget == wielder.InstanceId && ring.CurrentGameZoneName == GameZoneName.ItemBoard, "The ring is not equipped (" + ring.CurrentGameZoneName + ").");
                string got = "wielder " + Keywords(wielder) + "; same lane " + Keywords(same) + "; other lane " + Keywords(other) + "; enemy " + Keywords(enemy);
                Require(Has(wielder, AttributeType.Charge) && Has(wielder, AttributeType.Deathtouch) && !Has(wielder, AttributeType.Drain), "The wielder's keywords changed: " + got);
                Require(Has(same, AttributeType.Charge) && Has(same, AttributeType.Deathtouch) && !Has(same, AttributeType.Drain), "The friend in the same lane did not get exactly the wielder's keywords: " + got);
                Require(Has(other, AttributeType.Charge) && Has(other, AttributeType.Deathtouch) && Has(other, AttributeType.Drain), "The friend in the other lane did not get the wielder's keywords: " + got);
                Require(!Has(enemy, AttributeType.Charge) && !Has(enemy, AttributeType.Deathtouch), "An enemy got keywords: " + got);
            }
        }

        private static readonly AttributeType[] Shown = { AttributeType.Taunt, AttributeType.Charge, AttributeType.Breakthrough, AttributeType.Drain, AttributeType.Ward,
            AttributeType.Regenerate, AttributeType.Deathtouch, AttributeType.Rally, AttributeType.Cover, AttributeType.Freeze };
        private static bool Has(ServerCard c, AttributeType a) { return c.QueryAttribute(a).Value > 0; }
        private static string Keywords(ServerCard c)
        {
            StringBuilder s = new StringBuilder("[");
            foreach (AttributeType a in Shown) if (Has(c, a)) s.Append(a).Append(' ');
            return s.Append(']').ToString();
        }

        // One row per obtainable item with a Summon or Last Gasp rule: the whole state after it is equipped, and after its wielder then
        // dies. The board, seed and targets are the same for each, so two builds' tables differ only where an item behaves differently.
        private static void Outcomes(GameConfiguration config, string path)
        {
            StringBuilder rows = new StringBuilder("card_id\titem\tequipped\tafter_wielder_death\n");
            int count = 0;
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production || !card.HasSubtype(CardSubtype.Item)) continue;
                    if (!card.TriggeredEffects.Exists(delegate(TriggeredEffect t) { return t.TriggerType == EffectTriggerType.Summon || t.TriggerType == EffectTriggerType.LastGaspTrigger; })) continue;
                    string equipped = "", dead = "";
                    try
                    {
                        using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                        {
                            Simulation s = f.Sim;
                            int me = s._turnStateStack.Peek().ActivePlayerIndex;
                            ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, 1);
                            f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1); f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                            f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 1); f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                            ServerCard item = f.Create(card.ResourceId.Id, me, GameZoneName.Hand);
                            f.Mana(me, 30); f.Refresh(me);
                            string before = State(s);
                            equipped = "before " + before + " -> ";
                            f.PlayEquip(item, wielder, me);
                            equipped += State(s);
                            f.Event(delegate { wielder.ModifyCurrentHealth(-wielder.CurrentHealth - 20, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                            for (int i = 0; i < 64; i++) LifecycleRestoration.FixedUpdate(s);
                            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                            dead = State(s);
                        }
                    }
                    catch (Exception e) { dead += " error " + e.GetType().Name + ": " + e.Message.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }
                    rows.Append(card.ResourceId.Id).Append('\t').Append(card.Name).Append('\t').Append(equipped).Append('\t').Append(dead).Append('\n');
                    count++;
                }
            File.WriteAllText(path, rows.ToString());
            Require(count > 30, "Only " + count + " items with a Summon or Last Gasp were found.");
        }

        private static string State(Simulation s)
        {
            StringBuilder b = new StringBuilder();
            foreach (PlayerState p in s.Players)
            {
                ServerCard avatar = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, p.NetId, GameZoneName.AvatarBoard);
                b.Append("P").Append(s.Players.IndexOf(p)).Append(" hp ").Append(avatar == null ? -1 : avatar.CurrentHealth).Append(" mana ").Append(p.QueryAttribute(AttributeType.Mana).Value)
                    .Append('/').Append(p.QueryAttribute(AttributeType.MaxMana).Value).Append(" deck ").Append(s.CardCatalog.FindCardCountInDeck(p.NetId)).Append(" {");
                foreach (GameZoneName zone in new GameZoneName[] { GameZoneName.CreatureBoard, GameZoneName.SupportBoard, GameZoneName.ItemBoard, GameZoneName.Hand, GameZoneName.Cemetery })
                {
                    b.Append(' ').Append(zone).Append(':');
                    foreach (ServerCard c in s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, p.NetId, zone))
                        b.Append(' ').Append(c.CurrentLaneIndex).Append('=').Append(c.CardId).Append(' ').Append(c.QueryAttribute(AttributeType.Attack).Value).Append('/').Append(c.CurrentHealth)
                            .Append('@').Append(c.QueryAttribute(AttributeType.ManaCost).Value).Append(Keywords(c));
                }
                b.Append("} ");
            }
            return b.ToString();
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
