using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-38: the original "when you sacrifice a creature" rules require the death event's value to be 1. Real sacrifices and deaths
    // through the native lifecycle, and a census of every loaded rule that could notice the value.
    public static class SacrificeValueTests
    {
        private const int Mudcrab = 620729069, EagerTorturer = -987666800, Javelin = -751645406, Sacrament = -987206472;
        private static readonly int[] Purification = { 641984668, 1905043211 };

        public static void Run(GameConfiguration config, string directory, Action<string, Action> test)
        {
            test("sacrifice-value-eager-torturer-betray", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard torturer = f.CreateIn(EagerTorturer, me, GameZoneName.CreatureBoard, 0), fodder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1);
                    ServerCard spell = f.Create(Sacrament, me, GameZoneName.Hand);
                    int before = Attack(torturer);
                    f.Mana(me, 12); f.Refresh(me);
                    f.Play(spell, null, me);
                    f.Betray(spell, fodder, me);
                    Require(Attack(torturer) == before + 2, "Torturer has " + Attack(torturer) + " power after a Betray sacrifice, expected " + (before + 2) + ".");
                }
            });
            test("sacrifice-value-eager-torturer-full-lane-replacement", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard torturer = f.CreateIn(EagerTorturer, me, GameZoneName.CreatureBoard, 0), replaced = null;
                    for (int n = 0; n < 4; n++) replaced = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1);
                    ServerCard played = f.Create(Mudcrab, me, GameZoneName.Hand);
                    int before = Attack(torturer);
                    f.Mana(me, 12); f.Refresh(me);
                    CcgRpc.CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    CcgRpc.Decision d = new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = played.NetUid.Id, LaneIndex = 1 };
                    d.DiscardCardNetUids.Add(replaced.NetUid.Id);
                    Require(CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me]), "The full-lane replacement is not a valid play.");
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                    Require(Attack(torturer) == before + 2, "Torturer has " + Attack(torturer) + " power after a full-lane sacrifice, expected " + (before + 2) + ".");
                }
            });
            // A card effect's sacrifice (native Destroy with Sacrifice) counts; the same effect without it, and the opponent's sacrifice, do not.
            foreach (int kind in new int[] { 0, 1, 2 })
            {
                int which = kind;
                test("sacrifice-value-eager-torturer-effect-" + (which == 0 ? "sacrifice" : which == 1 ? "destroy" : "opponents-sacrifice"), delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, owner = which == 2 ? 1 - me : me;
                        ServerCard torturer = f.CreateIn(EagerTorturer, me, GameZoneName.CreatureBoard, 0), fodder = f.CreateIn(Mudcrab, owner, GameZoneName.CreatureBoard, 1);
                        int before = Attack(torturer);
                        f.Event(delegate { CardActions.Destroy.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), new List<ServerCard> { fodder }, f.Avatar(owner), -1, which != 1); });
                        f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && fodder.CurrentGameZoneName != GameZoneName.CreatureBoard; });
                        int expected = before + (which == 0 ? 2 : 0);
                        Require(Attack(torturer) == expected, "Torturer has " + Attack(torturer) + " power, expected " + expected + ".");
                    }
                });
            }
            test("sacrifice-value-eager-torturer-ignores-other-deaths", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard torturer = f.CreateIn(EagerTorturer, me, GameZoneName.CreatureBoard, 0);
                    ServerCard friend = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1), enemy = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 1);
                    int before = Attack(torturer);
                    Kill(f, friend, me);
                    Kill(f, enemy, me);
                    Require(Attack(torturer) == before, "Torturer gained power from deaths that were not sacrifices: " + before + " -> " + Attack(torturer) + ".");
                }
            });
            test("sacrifice-value-census", delegate { Census(config, Path.Combine(directory, "death-event-value-census.tsv")); });
        }

        // Every loaded rule that reacts to a death, wherever it sits (also inside abilities and enchantments it grants), and
        // whether anything in it can read the event's value.
        private static void Census(GameConfiguration config, string path)
        {
            StringBuilder rows = new StringBuilder("where\tid\tname\tproduction\tdeath_rules\treads_value\n");
            int cards = 0, rules = 0; List<string> readers = new List<string>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                    if (card != null) { cards++; Add(rows, readers, ref rules, "card", card.ResourceId.Id, card.Name, card.Production, card); }
            foreach (Scenario s in config.Scenarios)
                if (s != null) Add(rows, readers, ref rules, "scenario", s.ResourceId.Id, s.ResourceId.UniqueName, true, s.TriggeredEffects);
            if (config.LaneTriggers != null)
                for (int i = 0; i < config.LaneTriggers.Length; i++) Add(rows, readers, ref rules, "lane", i, ((CardLaneType)i).ToString(), true, config.LaneTriggers[i]);
            foreach (CardDefinition definition in config.CardDefinitions)
                if (definition != null) Add(rows, readers, ref rules, "definition", 0, definition.Name, true, definition.TriggeredEffects);
            foreach (int id in Purification)
            {
                Card card = config.FindCardById(id);
                rows.Append("purification\t").Append(id).Append('\t').Append(card == null ? "(not in this game's card data)" : card.Name + ", " + card.TriggeredEffects.Count + " triggers loaded")
                    .Append('\t').Append(card != null && card.Production).Append("\t\t\n");
            }
            File.WriteAllText(path, rows.ToString());
            Require(cards > 1000 && rules > 20, "The census is incomplete: " + cards + " cards, " + rules + " death rules.");
            Require(readers.Exists(delegate(string r) { return r.Contains("Eager Torturer"); }), "The census does not see that Eager Torturer reads the value.");
        }

        private static void Add(StringBuilder rows, List<string> readers, ref int rules, string where, int id, string name, bool production, object root)
        {
            List<string> uses = new List<string>(); int found = 0;
            Walk(root, false, uses, ref found, new List<object>(), 0);
            if (found == 0) return;
            rules += found;
            if (uses.Count > 0) readers.Add(where + " " + name);
            rows.Append(where).Append('\t').Append(id).Append('\t').Append(name).Append('\t').Append(production).Append('\t').Append(found).Append('\t').Append(string.Join(", ", uses.ToArray())).Append('\n');
        }

        private static void Walk(object o, bool inDeath, List<string> uses, ref int found, List<object> path, int depth)
        {
            if (o == null || depth > 40) return;
            Type type = o.GetType();
            if (type.IsPrimitive || type.IsEnum || o is string || o is UnityEngine.Object) return;
            if (!type.IsValueType) foreach (object seen in path) if (Object.ReferenceEquals(seen, o)) return;
            path.Add(o);
            TriggeredEffect effect = o as TriggeredEffect;
            if (effect != null)
            {   // a nested trigger has its own event: it only sees the death event's value if it is a death rule itself
                inDeath = effect.TriggerType == EffectTriggerType.WhenCardDies;
                if (inDeath) found++;
            }
            if (inDeath)
            {
                if (o is TriggerConditionals.TriggerValue) uses.Add("TriggerValue condition");
                if (o is CardActions.RunDirectTrigger || o is CardActions.RunDirectTriggerOfTarget || o is CardActions.UpdateItemEnchants) uses.Add(type.Name + " action");
            }
            IEnumerable list = o as IEnumerable;
            if (list != null) foreach (object item in list) Walk(item, inDeath, uses, ref found, path, depth + 1);
            else if (type.Namespace == "SPTESL" || (type.DeclaringType != null && type.DeclaringType.Namespace == "SPTESL"))
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    object value = field.GetValue(o);
                    if (inDeath && value is Enum && value.ToString() == "TriggerValue" && field.Name.IndexOf("Method", StringComparison.Ordinal) >= 0) uses.Add(type.Name + " formula");
                    else if (!(value is Delegate)) Walk(value, inDeath, uses, ref found, path, depth + 1);
                }
            path.RemoveAt(path.Count - 1);
        }

        private static void Kill(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard target, int player)
        {
            ServerCard javelin = f.Create(Javelin, player, GameZoneName.Hand);
            f.Mana(player, 12); f.Refresh(player);
            f.Play(javelin, target, player);
            Require(target.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: the creature did not die.");
        }

        private static int Attack(ServerCard c) { return c.QueryAttribute(AttributeType.Attack).Value; }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
