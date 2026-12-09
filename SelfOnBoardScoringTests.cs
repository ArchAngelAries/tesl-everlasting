using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 scorer reading A: the strategic AI casts the actions whose original effects carry "Self is on the board"
    // (they scored 0 while the card was in the hand), at the right kind of target, and does not cast them at its own creatures or
    // when nothing is worth hitting. Board "enemy-big": the AI's Mudcrab (made this turn) against an enemy Swamp Leviathan 8/8, both
    // in the left lane; "enemy-ahead": two enemy Mudcrabs in each lane, the AI none. 30 magicka; the rest of the hand cannot be
    // played (Siege fixture deck).
    public static class SelfOnBoardScoringTests
    {
        private const int Crab = 620729069, Siege = -1921374145, Leviathan = 1427457192;
        // id, name, board, expected target: "enemy" creature/avatar, "mine" (own creature), "none" (no target)
        private static readonly object[][] Cast = {
            new object[] { 936894568, "Edict of Azura", "enemy-big", "enemy" },
            // Calm is "-4/-0 this turn": it matters only if a creature of the AI's attacks this turn, so its board has the AI's Rampaging
            // Minotaur 3/2 Charge against an enemy Senche-Tiger 4/7 Guard (attacking alone, the Minotaur dies; Calmed, it lives).
            new object[] { -1143757804, "Calm", "ready-vs-guard", "enemy" },
            new object[] { 1916654634, "Arrow in the Knee", "enemy-big", "enemy" },
            new object[] { -775726033, "Rapid Shot", "enemy-big", "enemy" },
            new object[] { -294235279, "Ransack", "enemy-big", "enemy" },
            new object[] { -1676793170, "Fingers of the Mountain", "enemy-big", "enemy" },
            new object[] { -520245669, "Greybeard Thu'um", "enemy-big", "enemy" },
            // Cruel Firebloom sacrifices one of the AI's creatures to deal 5 to a random enemy creature: against the 8/8 that kills
            // nothing (-9.5, rightly not cast), so its board is one Mudcrab each.
            new object[] { -891364239, "Cruel Firebloom", "one-crab-each", "mine" },
            new object[] { 1456667394, "Healing Hands", "enemy-big", "mine" },
            new object[] { 560485052, "Leafwater Blessing", "enemy-big", "mine" },
            new object[] { -1576564883, "Fireball", "enemy-ahead", "none" },   // A + C1 stack: its Damage selector is SubtypeCount
            new object[] { 973170196, "Winter's Grasp", "enemy-ahead", "none" },
            // Shadow Shift: "Move a friendly creature. Draw a card." The move scores nothing; the draw carries it. Only at its own creature.
            new object[] { -1661653182, "Shadow Shift", "enemy-big", "mine" },
        };
        // Negative, one per effect kind: board "mine-only" (the AI's Mudcrab, no enemy creature) or "enemy-only" (an enemy
        // Leviathan, no creature of the AI's): never cast at the AI's own creature, and not cast with nothing worth hitting.
        private static readonly object[][] Not = {
            new object[] { 1916654634, "Arrow in the Knee", "mine-only", "damage and shackle" },
            new object[] { 973170196, "Winter's Grasp", "mine-only", "shackle" },
            new object[] { -1143757804, "Calm", "mine-only", "debuff" },
            new object[] { 936894568, "Edict of Azura", "mine-only", "destroy" },
            new object[] { 560485052, "Leafwater Blessing", "enemy-only", "buff" },
            new object[] { 1456667394, "Healing Hands", "enemy-only", "heal and buff" },
            new object[] { -1661653182, "Shadow Shift", "enemy-only", "move (no creature of its own to move)" },
        };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (object[] r in Cast) { object[] row = r; test("agt10-self-on-board-cast-" + Slug((string)row[1]), delegate { Expect(config, row, true); }); }
            foreach (object[] r in Not) { object[] row = r; test("agt10-self-on-board-not-cast-" + Slug((string)row[1]) + "-" + (string)row[2], delegate { Expect(config, row, false); }); }
        }

        private static string Slug(string name) { return name.ToLowerInvariant().Replace("'", "").Replace(' ', '-'); }

        private static void Expect(GameConfiguration config, object[] row, bool cast)
        {
            int id = (int)row[0]; string name = (string)row[1], board = (string)row[2];
            Card card = config.FindCardById(id);
            Require(card != null && card.Name == name, "Setup: " + id + " is not " + name + ".");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                if (board == "enemy-big" || board == "mine-only" || board == "one-crab-each") f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                if (board == "one-crab-each") f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, 0);
                if (board == "ready-vs-guard") { f.CreateIn(-1951249314, me, GameZoneName.CreatureBoard, 0); f.CreateIn(134431766, 1 - me, GameZoneName.CreatureBoard, 0); }
                if (board == "enemy-big" || board == "enemy-only") f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                if (board == "enemy-ahead") for (int lane = 0; lane < 2; lane++) { f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, lane); f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, lane); }
                ServerCard held = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                ServerCard target = d.TargetCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.TargetCardNetUid));
                string at = target == null ? "none" : target.OwnerNetId == s.Players[me].NetId ? "mine" : "enemy";
                string said = (played ? "cast at " + (target == null ? "no target" : at + " " + target.GetCardName()) : "not cast (" + d.Type + ")") + " on " + board;
                UnityEngine.Debug.Log("AGT-10 SELF-ON-BOARD: " + name + ": " + said);
                if (cast)
                {
                    string want = (string)row[3];
                    Require(played, name + " should be cast on " + board + ": " + said);
                    Require(want == "none" ? target == null || at == "enemy" : at == want, name + " cast at the wrong target (want " + want + "): " + said);
                }
                else Require(!played, name + " (" + (string)row[3] + ") cast at the AI's own creature or with nothing worth hitting: " + said);
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
