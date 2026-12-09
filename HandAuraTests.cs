using System;
using System.Collections.Generic;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-134 (Nexus bug 1188542, "The Spoils of War action does not have any discount after being empowered"). Cards whose
    // original aura says "Self is in Board, Hand" (or Hand only) discount themselves in the hand. OfflineAuraRestoration took
    // aura sources from the board only; a card in the hand now is a source for exactly those auras. Per card: the cost before,
    // after each unit of the condition (never below 0), and back when the condition ends; both seats.
    public static class HandAuraTests
    {
        private const int Mudcrab = 620729069, Leviathan = 1427457192, Wisp = -1865310602, Bolt = -759393216, Ancano = 755762199;

        private sealed class Spec
        {
            public int Id; public int Discount; public int Units; public bool TurnEnds;
            public Action<OriginalTargetedSummonTests.LifecycleFixture, int, int, List<ServerCard>> Unit;   // (fixture, me, unit index, made cards)
        }

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            List<Spec> specs = Specs(config);
            for (int s = 0; s < 2; s++)
            {
                int seat = s;
                foreach (Spec spec in specs)
                {
                    Spec one = spec;
                    test("eng134-hand-aura-" + Slug(one.Id) + "-" + one.Id + "-seat" + seat, delegate { Card(config, seat, one); });
                }
                test("eng134-hand-auras-reach-only-their-own-card-census-seat" + seat, delegate { Census(config, seat); });
            }
        }

        private static string Slug(int id) { return GameManager.Instance.GetCard(id).Name.ToLowerInvariant().Replace("'", "").Replace(' ', '-'); }

        private static List<Spec> Specs(GameConfiguration config)
        {
            List<Spec> list = new List<Spec>();
            // Creatures summoned this turn (played from the hand).
            list.Add(new Spec { Id = 1147296054, Discount = 1, Units = 7, TurnEnds = true, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                ServerCard crab = Fresh(f, Mudcrab, me); f.PlayCreatureLane(crab, i % 2, me); } });
            // Unique creatures in my discard pile (Ancano).
            list.Add(Cemetery(2132112103, 1, 14, Ancano));
            // Empower: each Lightning Bolt to the opponent's face.
            foreach (int id in new int[] { 1638037568, 944213266, -1288223944 })
                list.Add(new Spec { Id = id, Discount = 1, Units = 4, TurnEnds = true, Unit = Face });
            // Friendly Wounded creatures: a Swamp Leviathan hit by Lightning Bolt.
            list.Add(new Spec { Id = -1364113169, Discount = 3, Units = 3, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                ServerCard big = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, i % 2); made.Add(big);
                f.Play(Fresh(f, Bolt, me), big, me); } });
            // One creature of each attribute in play (-2 each; Neutral too).
            List<int> attributes = new List<int>();
            foreach (CardSubtype a in new CardSubtype[] { CardSubtype.Strength, CardSubtype.Intelligence, CardSubtype.Willpower, CardSubtype.Agility, CardSubtype.Endurance, CardSubtype.Neutral })
            {
                Card c = OneAttribute(config, a);
                if (c != null) attributes.Add(c.ResourceId.Id);
            }
            list.Add(new Spec { Id = 1029378508, Discount = 2, Units = attributes.Count, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                made.Add(f.CreateIn(attributes[i], me, GameZoneName.CreatureBoard, i % 2)); } });
            // Creatures in my discard pile.
            list.Add(Cemetery(834038609, 1, 8, Mudcrab));
            // Actions played this turn (Fingers of the Mountain's hand-only aura).
            list.Add(new Spec { Id = -1676793170, Discount = 1, Units = 7, TurnEnds = true, Unit = Face });
            // Friendly creatures with 5 or more health.
            list.Add(new Spec { Id = -785934136, Discount = 2, Units = 5, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                made.Add(f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, i % 2)); } });
            // Pilfer or Drain this turn: a ready Will-o-the-Wisp (Drain) attacks the opponent's face.
            list.Add(new Spec { Id = 573251342, Discount = 3, Units = 4, TurnEnds = true, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                f.Attack(made[i], f.Avatar(1 - me), me); } });
            // Creatures that died this turn: Lightning Bolt on an enemy Enraged Mudcrab.
            list.Add(new Spec { Id = -1458382572, Discount = 1, Units = 4, TurnEnds = true, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                ServerCard crab = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, i % 2); f.Play(Fresh(f, Bolt, me), crab, me); } });
            // Dragons in my discard pile.
            Card dragon = null;
            foreach (CardSet set in config.CardCollection) foreach (Card c in set.Cards)
                if (dragon == null && c != null && c.Production && c.HasSubtype(CardSubtype.Creature) && c.HasSubtype(CardSubtype.Dragon)) dragon = c;
            foreach (int id in new int[] { -1185235201, 1149132623 }) list.Add(Cemetery(id, 2, 11, dragon == null ? 0 : dragon.ResourceId.Id));
            return list;
        }

        private static void Face(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made)
        { f.Play(Fresh(f, Bolt, me), f.Avatar(1 - me), me); }

        // A new card in my hand, with the command list refreshed so it can be played.
        private static ServerCard Fresh(OriginalTargetedSummonTests.LifecycleFixture f, int id, int me)
        {
            ServerCard c = f.Create(id, me, GameZoneName.Hand);
            f.Mana(me, 99); f.Refresh(me);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            return c;
        }

        private static Spec Cemetery(int id, int discount, int units, int card)
        {
            return new Spec { Id = id, Discount = discount, Units = units, Unit = delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int i, List<ServerCard> made) {
                Require(card != 0, "Fixture: no card for the discard pile."); made.Add(f.Create(card, me, GameZoneName.Cemetery)); } };
        }

        private static Card OneAttribute(GameConfiguration config, CardSubtype attribute)
        {
            CardSubtype[] all = { CardSubtype.Strength, CardSubtype.Intelligence, CardSubtype.Willpower, CardSubtype.Agility, CardSubtype.Endurance, CardSubtype.Neutral };
            foreach (CardSet set in config.CardCollection)
                foreach (Card c in set.Cards)
                {
                    if (c == null || !c.Production || !c.HasSubtype(CardSubtype.Creature) || !c.HasSubtype(attribute)) continue;
                    int count = 0; foreach (CardSubtype a in all) if (c.HasSubtype(a)) count++;
                    if (count == 1 && c.TriggeredEffects.Count == 0 && (c.Auras == null || c.Auras.Count == 0)) return c;
                }
            return null;
        }

        private static void Card(GameConfiguration config, int seat, Spec spec)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                if (seat == 1) f.EndTurn();
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                List<ServerCard> made = new List<ServerCard>();
                if (spec.Id == 573251342)
                {   // ready Wisps for the Drain attacks
                    for (int i = 0; i < spec.Units; i++) made.Add(f.CreateIn(Wisp, me, GameZoneName.CreatureBoard, i % 2));
                    f.EndTurn(); f.EndTurn();
                }
                ServerCard card = f.Create(spec.Id, me, GameZoneName.Hand);
                f.Mana(me, 99); f.Refresh(me); Settle(f);
                int before = Cost(card);
                StringBuilder log = new StringBuilder(GameManager.Instance.GetCard(spec.Id).Name + " (" + spec.Id + "), seat " + seat + ": cost in hand " + before);
                List<string> wrong = new List<string>();
                for (int i = 1; i <= spec.Units; i++)
                {
                    spec.Unit(f, me, i - 1, made);
                    f.Mana(me, 99); f.Refresh(me); Settle(f);
                    int cost = Cost(card), expected = Math.Max(0, before - i * spec.Discount);
                    log.Append("; after ").Append(i).Append(": ").Append(cost);
                    if (card.CurrentGameZoneName != GameZoneName.Hand) wrong.Add("left the hand after " + i);
                    else if (cost != expected) wrong.Add("after " + i + " cost " + cost + ", expected " + expected);
                }
                if (spec.TurnEnds) { f.EndTurn(); f.EndTurn(); }
                else
                    foreach (ServerCard c in made)
                        if (c.CurrentGameZoneType == GameZoneType.Board || c.CurrentGameZoneType == GameZoneType.Cemetery) Move(f, c, GameZoneType.Deck);
                f.Mana(me, 99); f.Refresh(me); Settle(f);
                int back = Cost(card);
                log.Append("; condition ended (" + (spec.TurnEnds ? "next turn" : "cards removed") + "): ").Append(back);
                if (back != before) wrong.Add("cost not back: " + back);
                if (Math.Max(0, before - spec.Units * spec.Discount) != 0) log.Append(" (never-below-0 not reached: ").Append(spec.Units).Append(" units)");
                UnityEngine.Debug.Log("ENG-134 HAND AURA: " + log);
                Require(wrong.Count == 0, string.Join("; ", wrong.ToArray()) + ". " + log);
            }
        }

        // Every production card in the hand, with conditions met for most of the 13 (creatures and a Wounded one on my board,
        // creatures, a Unique and a Dragon in my discard pile, the opponent damaged): no aura applied from a card in the hand
        // reaches any card but its own source, in any zone.
        private static void Census(GameConfiguration config, int seat)
        {
            List<int> ids = new List<int>();
            foreach (CardSet set in config.CardCollection) foreach (Card c in set.Cards)
                if (c != null && c.Production && !ids.Contains(c.ResourceId.Id)) ids.Add(c.ResourceId.Id);
            List<string> leaks = new List<string>(); Dictionary<int, int> sources = new Dictionary<int, int>();
            for (int start = 0; start < ids.Count; start += 150)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    if (seat == 1) f.EndTurn();
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0); f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1);
                    f.Create(Mudcrab, me, GameZoneName.Cemetery); f.Create(Ancano, me, GameZoneName.Cemetery);
                    for (int i = start; i < Math.Min(ids.Count, start + 150); i++) f.Create(ids[i], me, GameZoneName.Hand);
                    f.Mana(me, 99); f.Refresh(me);
                    Face(f, me, 0, null); Settle(f);
                    foreach (ServerCard target in f.Sim.CardCatalog.GatherCardList(delegate(ServerCard x) { return true; }))
                        foreach (EnchantmentInstance e in target.AuraEnchantments)
                        {
                            ServerCard source = f.Sim.CardCatalog.GatherCardList(delegate(ServerCard x) { return x.InstanceId == e.SourceId; }).Find(delegate(ServerCard x) { return true; });
                            if (source == null || source.CurrentGameZoneType != GameZoneType.Hand) continue;
                            int n; sources.TryGetValue(source.CardId, out n); sources[source.CardId] = n + 1;
                            if (source.InstanceId != target.InstanceId)
                                leaks.Add(GameManager.Instance.GetCard(source.CardId).Name + " (" + source.CardId + ", hand) -> " + GameManager.Instance.GetCard(target.CardId).Name + " (" + target.CurrentGameZoneType + ")");
                        }
                }
            StringBuilder log = new StringBuilder("ENG-134 CENSUS seat " + seat + ": " + ids.Count + " production cards; hand sources with an applied aura:");
            foreach (KeyValuePair<int, int> p in sources) log.Append(' ').Append(GameManager.Instance.GetCard(p.Key).Name).Append(" (").Append(p.Key).Append(") x").Append(p.Value).Append(';');
            log.Append(" leaks ").Append(leaks.Count);
            UnityEngine.Debug.Log(log.ToString());
            Require(leaks.Count == 0, "Hand auras reached other cards: " + string.Join("; ", leaks.ToArray()));
        }

        private static void Move(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard c, GameZoneType to)
        {
            f.Event(delegate { ServerCardCatalog.MoveCard(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), new GameZoneId(c.OwnerNetId, c.CurrentGameZoneType),
                new GameZoneId(c.OwnerNetId, to), c.InstanceId, 0, CardInsertionType.Bottom, ServerCardCatalog.MoveOperationType.Untyped); });
        }
        private static int Cost(ServerCard card) { return card.QueryAttribute(AttributeType.ManaCost).Value; }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
