using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-26 (Nexus, 1.0.6): Throne Aligned, "+3/+3, Guard. Summon: Shackle the wielder." Its original rule shackles the board
    // creature that "is equipped with Self", where Self is the item. Real paid equips from the hand in an ordinary match.
    public static class ThroneAlignedTests
    {
        private const int Mudcrab = 620729069, GreenheartKnight = 1150554134, ThroneAligned = 1619453542, IronSword = -1808851552;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int lane in new int[] { 0, 1 })
            {
                int where = lane;
                test("throne-aligned-shackles-only-its-wielder-lane" + where, delegate { Equip(config, where); });
            }
        }

        private static void Equip(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, lane);   // Charge: it could attack this turn
                ServerCard friend = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane), armed = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1 - lane),
                    enemy = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, lane);
                f.Mana(me, 30);
                // a creature that carries another item must not be taken for this item's wielder
                ServerCard sword = f.Create(IronSword, me, GameZoneName.Hand);
                f.Refresh(me); f.PlayEquip(sword, armed, me);
                Require(wielder.CanCardAttack(false), "Fixture: the Charge creature cannot attack before the equip.");
                int power = wielder.QueryAttribute(AttributeType.Attack).Value, health = wielder.CurrentHealth;
                ServerCard throne = f.Create(ThroneAligned, me, GameZoneName.Hand);
                f.Refresh(me); f.PlayEquip(throne, wielder, me);
                Require(throne.ItemTarget == wielder.InstanceId && throne.CurrentGameZoneName == GameZoneName.ItemBoard, "Throne Aligned is not equipped.");
                Require(wielder.QueryAttribute(AttributeType.Attack).Value == power + 3 && wielder.CurrentHealth == health + 3
                    && wielder.QueryAttribute(AttributeType.Taunt).Value > 0, "The wielder did not get +3/+3 and Guard.");
                Require(friend.QueryAttribute(AttributeType.Freeze).Value == 0 && armed.QueryAttribute(AttributeType.Freeze).Value == 0
                    && enemy.QueryAttribute(AttributeType.Freeze).Value == 0, "Another creature was shackled.");
                Require(wielder.QueryAttribute(AttributeType.Freeze).Value > 0, "The wielder has +3/+3 and Guard but is not shackled.");
                Require(!wielder.CanCardAttack(false), "The shackled wielder can still attack.");
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
