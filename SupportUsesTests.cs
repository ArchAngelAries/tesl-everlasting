using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-79: a support with a limited number of uses shows "uses left" on the card as TotalUsesAllowed minus the
    // TotalAbilityUses of the newest copy of the card the client received. An activation must therefore send the card again
    // after it counts the use; otherwise the client keeps showing the old number while the server counts correctly.
    public static class SupportUsesTests
    {
        private const int Mudcrab = 620729069;
        // Elixirs of Deflection, the Defender, Lightfoot and Vigor: three uses each
        private static readonly int[] Elixirs = { 539510398, -646559647, -387279246, 1705848025 };
        private static readonly System.Reflection.FieldInfo Messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");

        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("support-activation-sends-uses-left", delegate {
                foreach (int id in Elixirs)
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        ServerCard support = f.Create(id, me, GameZoneName.SupportBoard);
                        ServerCard creature = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                        int allowed = support.QueryAttribute(AttributeType.TotalUsesAllowed).Value;
                        Require(allowed > 1, "Card " + id + " is not a support with several uses (" + allowed + ").");
                        f.Refresh(me);
                        int start = ((IList)Messages.GetValue(s.HistoryLog)).Count;
                        f.Activate(support, creature, me);
                        Require(support.TotalAbilityUse == 1, "Server counted " + support.TotalAbilityUse + " uses for " + id + ".");
                        IList log = (IList)Messages.GetValue(s.HistoryLog);
                        int sent = -1; string where = "";
                        for (int i = start; i < log.Count; i++)
                        {
                            HistoryItem item = (HistoryItem)log[i];
                            if (item == null) continue;
                            foreach (HistoryCard c in item.AffectedCardsArray)
                                if (c.CardNetUid == support.NetUid.Id) { sent = c.TotalAbilityUses; where = item.Type.ToString(); }
                        }
                        Require(sent == 1, "After one activation of " + id + " the newest copy of the support sent to the client has "
                            + (sent < 0 ? "not been sent at all" : sent + " uses (" + where + ")") + "; the client would show " + (allowed - Math.Max(0, sent)) + " uses left, not " + (allowed - 1) + ".");
                    }
            });
            test("support-uses-cards-listed", delegate {
                // Every card whose uses-left number the client draws (the cards ENG-79 affects): exports/support-uses-cards.tsv
                System.Text.StringBuilder tsv = new System.Text.StringBuilder("id\tname\tuses\tsubtypes\tproduction\n");
                int all = 0, production = 0;
                foreach (CardSet set in config.CardCollection)
                    foreach (Card card in set.Cards)
                    {
                        if (card == null || !card.ActivatedAbility.IsValidAbility()) continue;
                        int uses = card.GetIntegerAttribute(AttributeType.TotalUsesAllowed);
                        if (uses <= 0) continue;
                        all++; if (card.Production) production++;
                        tsv.Append(card.ResourceId.Id).Append('\t').Append(card.ResourceId.UniqueName).Append('\t').Append(uses).Append('\t')
                           .Append(string.Join(",", card.Subtypes.ConvertAll(delegate(CardSubtype t) { return t.ToString(); }).ToArray())).Append('\t').Append(card.Production).Append('\n');
                    }
                System.IO.File.WriteAllText(System.IO.Path.Combine(output, "support-uses-cards.tsv"), tsv.ToString());
                Require(all > 0, "No card with a limited number of uses found.");
            });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
