using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // Nexus reports on TESL Forge 1.0.3 (FRG-10, FRG-11, FRG-12): cards made by Forge's no-code rule editor play as written.
    // The fixture mod fixtures/mods/forge-rules-test was made with Forge's own composer (tesl_suite.rules.compose).
    public static class ForgeRulesTests
    {
        private const int GroveKeeper = 1205010407, BloodHound = -759537790, DrillSergeant = -1183575520, Sapper = 1329636864, KennelMaster = 937642063;
        private const int WarChief = 2083827163, DarkHarvester = -1117244397, NightToRemember = -781718501;
        private const int Plain = 620729069, ColovianTrooper = 1403480832;   // a vanilla creature; a Guard 2/2

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("forge-rules-frg10-action-play-effect-on-a-creature-is-summon", delegate {
                // Grove Keeper: Blessing of the Grove's "When played" (gain 2 health for each friendly creature) as a Summon
                Card card = config.FindCardById(GroveKeeper);
                Require(card != null && card.TriggeredEffects.Count == 1 && card.ActionPlayInformation.Count == 0, "Grove Keeper missing or still with action play info.");
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Plain))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    f.CreateIn(Plain, me, GameZoneName.CreatureBoard, 0); f.CreateIn(Plain, me, GameZoneName.CreatureBoard, 1);
                    ServerCard keeper = f.Create(GroveKeeper, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    int before = f.Avatar(me).CurrentHealth, friends = f.BoardCount(me) + 1;
                    f.PlayCreatureLane(keeper, 0, me);
                    Require(keeper.CurrentGameZoneName == GameZoneName.CreatureBoard, "Grove Keeper was not summoned.");
                    Require(f.Avatar(me).CurrentHealth == before + 2 * friends, "Summon healed " + (f.Avatar(me).CurrentHealth - before) + ", expected " + 2 * friends + ".");
                }
            });
            test("forge-rules-frg10-a-night-to-remember-repeats-the-summon", delegate {
                // A Night to Remember (its own AI data gives targets with a Summon a bonus): the creature leaves and returns in
                // the other lane, so its Summon happens again. Dark Harvester (an original, gain 4) is the control.
                foreach (int id in new int[] { DarkHarvester, GroveKeeper })
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Plain))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        ServerCard creature = f.Create(id, me, GameZoneName.Hand), night = f.Create(NightToRemember, me, GameZoneName.Hand);
                        f.Mana(me, 30); f.Refresh(me);
                        int start = f.Avatar(me).CurrentHealth;
                        f.PlayCreatureLane(creature, 0, me);
                        int once = f.Avatar(me).CurrentHealth - start;
                        f.Refresh(me);
                        f.Play(night, creature, me);
                        f.DrainEffects();
                        int twice = f.Avatar(me).CurrentHealth - start;
                        Require(f.LaneCount(me, 0) == 0 && f.LaneCount(me, 1) == 1, id + " did not return in the other lane (" + f.LaneCount(me, 0) + "/" + f.LaneCount(me, 1) + ").");
                        Require(once > 0 && twice == 2 * once, id + ": the Summon gave " + once + ", then " + (twice - once) + " after A Night to Remember.");
                    }
            });
            test("forge-rules-frg11-ignores-guards", delegate {
                Card card = config.FindCardById(BloodHound);
                Require(card != null, "Blood Hound missing.");
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Plain))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, them = 1 - me;
                    ServerCard hound = f.CreateIn(BloodHound, me, GameZoneName.CreatureBoard, 0);
                    ServerCard plain = f.CreateIn(Plain, me, GameZoneName.CreatureBoard, 0);
                    f.CreateIn(ColovianTrooper, them, GameZoneName.CreatureBoard, 0);
                    ServerCard open = f.CreateIn(Plain, them, GameZoneName.CreatureBoard, 0);
                    f.EndTurn(); f.EndTurn();   // back on my turn: both can attack
                    Require(hound.QueryAttribute(AttributeType.IgnoreTaunt).Value > 0, "Blood Hound lost Ignores Guards.");
                    CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Func<ServerCard, bool> canHit = delegate(ServerCard attacker) {
                        return CommandRestoration.ValidateDecision(new Decision { Type = CcgRpc.DecisionType.Attack, CommandUid = list.ListUid, ActorCardNetUid = attacker.NetUid.Id, TargetCardNetUid = open.NetUid.Id },
                            list, s.CardCatalog, s.Players[me]); };
                    Require(!canHit(plain), "A creature without Ignores Guards could attack past a Guard (the check proves nothing).");
                    Require(canHit(hound), "Blood Hound cannot attack past the Guard.");
                }
            });
            test("forge-rules-frg15-summon-names-a-mod-card", delegate {
                // Kennel Master: Pack Wolf's Summon with its card changed to the mod card Blood Hound
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Plain))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard kennel = f.Create(KennelMaster, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    f.PlayCreatureLane(kennel, 0, me);
                    List<ServerCard> hounds = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == BloodHound; }, s.Players[me].NetId, GameZoneName.CreatureBoard);
                    Require(kennel.CurrentGameZoneName == GameZoneName.CreatureBoard && hounds.Count == 1, "Kennel Master summoned " + hounds.Count + " Blood Hound(s), not 1.");
                    Require(hounds[0].QueryAttribute(AttributeType.IgnoreTaunt).Value > 0, "The summoned mod card lost its keyword.");
                }
            });
            test("forge-rules-frg12-times-applied-multiplies-the-change", delegate {
                // War Chief: Orc Clan Captain's aura, Times applied 3 and Power change 4; Drill Sergeant then adds 2 once
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Plain))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    int basePower = f.CreateIn(Plain, me, GameZoneName.CreatureBoard, 1).QueryAttribute(AttributeType.Attack).Value;
                    f.CreateIn(WarChief, me, GameZoneName.CreatureBoard, 0);
                    ServerCard a = f.Create(Plain, me, GameZoneName.Hand), b = f.Create(Plain, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    f.PlayCreatureLane(a, 0, me);
                    int aura = a.QueryAttribute(AttributeType.Attack).Value - basePower;
                    f.CreateIn(DrillSergeant, me, GameZoneName.CreatureBoard, 1);
                    f.Refresh(me);
                    f.PlayCreatureLane(b, 0, me);
                    int both = b.QueryAttribute(AttributeType.Attack).Value - basePower;
                    Require(aura == 12 && both == 14, "The aura gave " + aura + " power (3 x 4 = 12), both effects " + both + " (14).");
                }
            });
            test("forge-rules-frg12-signed-stat-changes", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Plain))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    int basePower = f.CreateIn(Plain, me, GameZoneName.CreatureBoard, 1).QueryAttribute(AttributeType.Attack).Value;   // before any buff source
                    f.CreateIn(DrillSergeant, me, GameZoneName.CreatureBoard, 0);
                    ServerCard a = f.Create(Plain, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);   // after the card is in hand: the command list offers it
                    f.PlayCreatureLane(a, 0, me);
                    Require(a.QueryAttribute(AttributeType.Attack).Value == basePower + 2, "Drill Sergeant gave " + (a.QueryAttribute(AttributeType.Attack).Value - basePower) + " power, not +2.");
                    f.CreateIn(Sapper, me, GameZoneName.CreatureBoard, 1);
                    ServerCard b = f.Create(Plain, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    f.PlayCreatureLane(b, 1, me);
                    Require(b.QueryAttribute(AttributeType.Attack).Value == basePower + 2 - 1, "Drill Sergeant and Sapper gave " + (b.QueryAttribute(AttributeType.Attack).Value - basePower) + " power, not +1 (+2 and -1).");
                }
            });
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
