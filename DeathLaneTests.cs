using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-37: "when a creature in this lane dies" (compiled rules) must work in both lanes. Each case is one real death through the
    // native lifecycle. Every compiled card with this rule form is tested here: Grim Champion and Waiting Generator.
    public static class DeathLaneTests
    {
        private const int Mudcrab = 620729069, GrimChampion = 1329094148, WaitingGenerator = -1346805516, Javelin = -751645406;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int champion in new int[] { 0, 1 })
                foreach (int death in new int[] { 0, 1 })
                {
                    int mine = champion, dies = death;
                    test("death-lane-grim-champion-lane" + mine + "-death-lane" + dies, delegate {
                        using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                        {
                            int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                            ServerCard grim = f.CreateIn(GrimChampion, me, GameZoneName.CreatureBoard, mine);
                            ServerCard crab = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, dies);
                            int before = grim.QueryAttribute(AttributeType.Attack).Value;
                            Kill(f, crab, me);
                            int after = grim.QueryAttribute(AttributeType.Attack).Value, expected = before + (mine == dies ? 1 : 0);
                            Require(after == expected, "A Champion in lane " + mine + " has " + after + " power after a death in lane " + dies + ", expected " + expected + ".");
                        }
                    });
                }
            // "When an enemy creature in this lane dies on your turn, gain +1 max magicka."
            test("death-lane-waiting-generator-both-lanes-both-turns", delegate {
                List<string> wrong = new List<string>();
                int cases = 0, gains = 0;
                foreach (bool second in new bool[] { false, true })          // the first or the second player's turn
                    foreach (bool own in new bool[] { true, false })         // the Generator belongs to the player whose turn it is, or not
                        foreach (bool enemy in new bool[] { true, false })   // the dead creature is the Generator's enemy, or its friend
                            foreach (int lane in new int[] { 0, 1 })
                                foreach (int dies in new int[] { 0, 1 })
                                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                                    {
                                        if (second) f.EndTurn();
                                        int active = f.Sim._turnStateStack.Peek().ActivePlayerIndex, owner = own ? active : 1 - active;
                                        f.CreateIn(WaitingGenerator, owner, GameZoneName.CreatureBoard, lane);
                                        ServerCard crab = f.CreateIn(Mudcrab, enemy ? 1 - owner : owner, GameZoneName.CreatureBoard, dies);
                                        int before = MaxMagicka(f, owner), other = MaxMagicka(f, 1 - owner);
                                        Kill(f, crab, active);
                                        int gained = MaxMagicka(f, owner) - before, expected = own && enemy && lane == dies ? 1 : 0;
                                        cases++; gains += gained;
                                        if (gained != expected || MaxMagicka(f, 1 - owner) != other)
                                            wrong.Add((second ? "second" : "first") + " player's turn, Generator " + (own ? "theirs" : "the opponent's") + " in lane " + lane + ", "
                                                + (enemy ? "enemy" : "friendly") + " death in lane " + dies + ": gained " + gained + " of " + expected);
                                    }
                Require(wrong.Count == 0 && cases == 32 && gains == 4, wrong.Count + " of " + cases + " cases wrong (" + gains + " gains): " + string.Join("; ", wrong.ToArray()));
            });
        }

        // The max magicka enchantments themselves: the queried value stays cached until a turn starts.
        private static int MaxMagicka(OriginalTargetedSummonTests.LifecycleFixture f, int owner)
        {
            int total = 0;
            foreach (EnchantmentInstance e in f.Avatar(owner).Enchantments)
                foreach (EnchantmentAttributeModification m in e.Enchantment.AttributeModifications) if (m.AttributeName == AttributeType.MaxMana) total += m.Value * Math.Max(1, e.Stacks);
            return total;
        }

        private static void Kill(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard target, int player)
        {
            ServerCard javelin = f.Create(Javelin, player, GameZoneName.Hand);
            f.Mana(player, 12); f.Refresh(player);
            f.Play(javelin, target, player);
            Require(target.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: the creature did not die.");
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
