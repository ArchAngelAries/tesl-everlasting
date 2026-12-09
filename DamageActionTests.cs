using System;
using System.Collections.Generic;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-126 (player report: "The Ice Spike action does not have any discount while Destruction Tutor is in play."). Destruction
    // Tutor's original aura: friendly Spells that pass CardConditionals.IsDamageAction cost 2 less. Ancano's original aura: the same
    // check gives them Breakthrough. The check now answers from the card's original graph (OfflineDamageActionRule).
    public static class DamageActionTests
    {
        private const int Mudcrab = 620729069, Tutor = -1672027986, Ancano = 755762199, HealingPotion = -30507580;
        // The 49 production actions whose original graph passes IsDamageAction (ENG-126 census, run 229).
        private static readonly int[] DamageActions = { 1916654634, 1507002611, -891364239, -1226235166, 1744549196, 1185654238, -1912323229,
            -1879015996, 1095134115, -1576564883, -1865755971, 1293352672, 1690856288, -1571294504, -759393216, 41830377, 1751468685, 1128555061,
            1055804545, -294235279, -775726033, -2039499331, 1468435563, 1801637084, 1348920722, -1399785843, -1858021931, 2132112103, 1099918958,
            541962062, -1676793170, -305974074, -1632350176, 1076126643, -987206472, -1094245595, -503969220, -543916079, 834379060, 460285173,
            415692908, -6593036, -2098382750, 716521723, 924699813, 1530234366, 465767870, 1900529745, -1913127003 };
        // The five that missed the discount before the fix: Ice Spike (staged rule), Crushing Grasp, Drain Life, Thievery, Blood Sacrament.
        private static readonly int[] Missed = { 1690856288, -1912323229, -1879015996, 1468435563, -987206472 };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("eng126-check-answers-from-the-original-graph-census", delegate { Disagreements(config); });
            for (int s = 0; s < 2; s++)
            {
                int seat = s;
                test("eng126-destruction-tutor-discounts-every-original-damage-action-seat" + seat, delegate { Census(config, seat); });
                foreach (int id in Missed)
                {
                    int card = id;
                    test("eng126-destruction-tutor-" + Slug(card) + "-seat" + seat, delegate { Aura(config, seat, new int[] { card }, Tutor, true); });
                }
                test("eng126-ancano-breakthrough-on-the-five-seat" + seat, delegate { Aura(config, seat, Missed, Ancano, true); });
                test("eng126-healing-potion-not-a-damage-action-seat" + seat, delegate { Aura(config, seat, new int[] { HealingPotion }, Tutor, false); Aura(config, seat, new int[] { HealingPotion }, Ancano, false); });
            }
        }

        // Every production card with an original graph: the check must give the original graph's answer. Logged: the cards where the
        // installed rule and the original graph disagree (those whose answer this fix changes), in each direction.
        private static void Disagreements(GameConfiguration config)
        {
            List<string> gain = new List<string>(), lose = new List<string>(), wrong = new List<string>();
            int checkedCards = 0;
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production) continue;
                    Card original = OriginalGraphRules.Original(card.ResourceId.Id);
                    if (original == null || !OriginalGraphRules.HasRules(original)) continue;
                    checkedCards++;
                    bool installed = OfflineDamageActionRule.IsDamage(card), graph = OfflineDamageActionRule.IsDamage(original);
                    bool answer = CardConditionals.IsDamageAction.StaticExecute(card, CardConditionals.IsDamageAction.Requirement.Is);
                    string name = card.Name + " (" + card.ResourceId.Id + (card.HasSubtype(CardSubtype.Spell) ? ", Spell" : "") + ")";
                    if (answer != graph) wrong.Add(name);
                    if (graph && !installed) gain.Add(name);
                    if (!graph && installed) lose.Add(name);
                }
            string log = "ENG-126 INSTALLED VS ORIGINAL: " + checkedCards + " production cards with an original graph; now a damage action (installed rule said no) "
                + gain.Count + ": " + string.Join("; ", gain.ToArray()) + " | no longer a damage action (installed rule said yes) " + lose.Count + ": " + string.Join("; ", lose.ToArray());
            UnityEngine.Debug.Log(log);
            Require(wrong.Count == 0, "The check differs from the original graph for " + wrong.Count + ": " + string.Join("; ", wrong.ToArray()));
        }

        private static string Slug(int id) { return GameManager.Instance.GetCard(id).Name.ToLowerInvariant().Replace("'", "").Replace(' ', '-'); }

        private static OriginalTargetedSummonTests.LifecycleFixture Seat(GameConfiguration config, int seat)
        {
            OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab);
            if (seat == 1) f.EndTurn();
            return f;
        }

        private static void Census(GameConfiguration config, int seat)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = Seat(config, seat))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                List<ServerCard> hand = new List<ServerCard>(); List<int> before = new List<int>();
                foreach (int id in DamageActions)
                    if (GameManager.Instance.GetCard(id) != null) hand.Add(f.Create(id, me, GameZoneName.Hand));
                Settle(f);
                foreach (ServerCard c in hand) before.Add(Cost(c));
                f.Create(Tutor, me, GameZoneName.CreatureBoard); Settle(f);
                StringBuilder census = new StringBuilder("ENG-126 CENSUS (seat " + seat + "): id, name, installed rule is a damage action, original graph is, the check answers, cost without -> with Destruction Tutor\n");
                List<string> wrong = new List<string>();
                for (int i = 0; i < hand.Count; i++)
                {
                    Card card = GameManager.Instance.GetCard(hand[i].CardId);
                    bool answer = CardConditionals.IsDamageAction.StaticExecute(card, CardConditionals.IsDamageAction.Requirement.Is);
                    int after = Cost(hand[i]), expected = Math.Max(0, before[i] - 2);
                    census.Append(hand[i].CardId).Append('\t').Append(card.Name).Append('\t').Append(OfflineDamageActionRule.IsDamage(card)).Append('\t')
                        .Append(OfflineDamageActionRule.IsDamage(OriginalGraphRules.Original(card.ResourceId.Id))).Append('\t').Append(answer).Append('\t')
                        .Append(before[i]).Append(" -> ").Append(after).Append(after == expected ? "" : "\tWRONG, expected " + expected).Append('\n');
                    if (after != expected || !answer) wrong.Add(card.Name + " (" + hand[i].CardId + ") " + before[i] + " -> " + after + ", check " + answer);
                }
                census.Append(hand.Count).Append(" of ").Append(DamageActions.Length).Append(" actions present\n");
                UnityEngine.Debug.Log(census.ToString());
                Require(hand.Count == DamageActions.Length, "Fixture: only " + hand.Count + " of " + DamageActions.Length + " actions exist.");
                Require(wrong.Count == 0, "Destruction Tutor (seat " + seat + "): " + wrong.Count + " of " + hand.Count + " damage actions not discounted by 2: " + string.Join("; ", wrong.ToArray()));
            }
        }

        // The cards in hand, then the aura card on the board: Destruction Tutor -2 cost, Ancano Breakthrough. expected: whether they get it.
        private static void Aura(GameConfiguration config, int seat, int[] ids, int source, bool expected)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = Seat(config, seat))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                List<ServerCard> hand = new List<ServerCard>(); List<int> costs = new List<int>(), breaks = new List<int>();
                foreach (int id in ids) hand.Add(f.Create(id, me, GameZoneName.Hand));
                Settle(f);
                foreach (ServerCard c in hand) { costs.Add(Cost(c)); breaks.Add(c.QueryAttribute(AttributeType.Breakthrough).Value); }
                f.Create(source, me, GameZoneName.CreatureBoard); Settle(f);
                StringBuilder log = new StringBuilder("ENG-126 " + GameManager.Instance.GetCard(source).Name + " (seat " + seat + "):");
                List<string> wrong = new List<string>();
                for (int i = 0; i < hand.Count; i++)
                {
                    int cost = Cost(hand[i]), breakthrough = hand[i].QueryAttribute(AttributeType.Breakthrough).Value;
                    bool got = source == Tutor ? cost == Math.Max(0, costs[i] - 2) && costs[i] > 0 : breakthrough > 0 && breaks[i] == 0;
                    bool unchanged = cost == costs[i] && breakthrough == breaks[i];
                    log.Append(' ').Append(GameManager.Instance.GetCard(hand[i].CardId).Name).Append(": cost ").Append(costs[i]).Append(" -> ").Append(cost)
                        .Append(", Breakthrough ").Append(breaks[i]).Append(" -> ").Append(breakthrough).Append(';');
                    if (expected ? !got : !unchanged) wrong.Add(GameManager.Instance.GetCard(hand[i].CardId).Name);
                }
                UnityEngine.Debug.Log(log.ToString());
                Require(wrong.Count == 0, (expected ? "Did not get " : "Got ") + GameManager.Instance.GetCard(source).Name + "'s aura: " + string.Join(", ", wrong.ToArray()) + ". " + log);
            }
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
