using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-71: a played creature gets its own Wax or Wane by the game's WaxWaneCheck, once; effect summons and the other side don't;
    // cards that already react to Wax/Wane another way (Lunar Sway, Frazzled Alfiq) do it once; Rebellious General is counted once.
    public static class WaxWaneTests
    {
        private const int Crab = 620729069, Suthay = 1937298575, Illusionist = 1244028749, Bishop = 1547461038, Frazzled = -1304683131,
            General = -397801362, LunarSway = -2022683313, MoonGate = 1287927542, Leviathan = 1427457192;
        private const PlayerConditionals.WaxWaneCheck.Requirement Wax = PlayerConditionals.WaxWaneCheck.Requirement.Wax, Wane = PlayerConditionals.WaxWaneCheck.Requirement.Wane;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("wax-wane-played-creature-odd-and-even-turns", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard plain = f.CreateIn(Suthay, me, GameZoneName.CreatureBoard, 1);   // not played: its own stats
                    bool first = true;
                    for (int round = 0; round < 2; round++)
                    {
                        int turn = s.Players[me].QueryAttribute(AttributeType.TurnCount).Value;
                        bool wax = turn % 2 == 1;
                        Require(OfflineWaxWane.Is(s.Players[me], Wax) == wax && OfflineWaxWane.Is(s.Players[me], Wane) == !wax, "WaxWaneCheck on own turn " + turn);
                        if (round == 1) Require(wax != first, "two own turns in a row had the same parity");
                        first = wax;
                        ServerCard card = f.Create(Suthay, me, GameZoneName.Hand);
                        f.Mana(me, 30); f.Refresh(me);
                        int deck = f.DeckCount(me);
                        f.PlayCreatureLane(card, 0, me);
                        if (wax) Require(Attack(card) == Attack(plain) + 1 && card.CurrentHealth == plain.CurrentHealth + 1 && Has(card, AttributeType.Drain) && f.DeckCount(me) == deck,
                            "Wax (turn " + turn + "): " + Stats(card) + " vs " + Stats(plain) + ", deck " + deck + " -> " + f.DeckCount(me));
                        else Require(Attack(card) == Attack(plain) && card.CurrentHealth == plain.CurrentHealth && !Has(card, AttributeType.Drain) && f.DeckCount(me) == deck - 1,
                            "Wane (turn " + turn + "): " + Stats(card) + ", deck " + deck + " -> " + f.DeckCount(me));
                        Require(Attack(plain) == 2 && plain.CurrentHealth == 2 && !Has(plain, AttributeType.Drain), "a creature that was not played changed: " + Stats(plain));
                        f.EndTurn(); f.EndTurn();
                    }
                }
            });
            test("wax-wane-moon-gate-gives-both", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard gate = f.CreateIn(MoonGate, me, GameZoneName.SupportBoard, 0);
                    f.Mana(me, 30); f.Refresh(me);
                    f.Activate(gate, null, me);
                    Require(OfflineWaxWane.Is(s.Players[me], Wax) && OfflineWaxWane.Is(s.Players[me], Wane), "Moon Gate did not give both: override " + s.Players[me].QueryAttribute(AttributeType.WaxWaneOverride).Value);
                    ServerCard card = f.Create(Suthay, me, GameZoneName.Hand);
                    f.Refresh(me);
                    int deck = f.DeckCount(me);
                    f.PlayCreatureLane(card, 0, me);
                    Require(Attack(card) == 3 && card.CurrentHealth == 3 && Has(card, AttributeType.Drain) && f.DeckCount(me) == deck - 1,
                        "Moon Gate: " + Stats(card) + ", deck " + deck + " -> " + f.DeckCount(me));
                }
            });
            test("wax-wane-effect-summon-and-other-side-get-nothing", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - me;
                    Turn(f, me, true);
                    ServerCard theirs = f.CreateIn(Bishop, foe, GameZoneName.CreatureBoard, 0);
                    int theirHealth = theirs.CurrentHealth;
                    // Alfiq Illusionist's Wax summons another in the other lane; that copy is summoned, not played, so it doesn't Wax again
                    ServerCard alfiq = f.Create(Illusionist, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    f.PlayCreatureLane(alfiq, 0, me);
                    int copies = Count(s, me, Illusionist);
                    Require(copies == 2, "Alfiq Illusionist: " + copies + " on the board, expected the played one and one copy");
                    Require(theirs.CurrentHealth == theirHealth, "the foe's Moon Bishop changed: " + theirHealth + " -> " + theirs.CurrentHealth);
                    // the foe's own play on the foe's turn follows the foe's own count
                    f.EndTurn();
                    ServerCard foeCard = f.Create(Suthay, foe, GameZoneName.Hand);
                    f.Mana(foe, 30); f.Refresh(foe);
                    bool foeWax = OfflineWaxWane.Is(s.Players[foe], Wax);
                    int foeDeck = f.DeckCount(foe);
                    f.PlayCreatureLane(foeCard, 1, foe);
                    Require(foeWax ? Attack(foeCard) == 3 && Has(foeCard, AttributeType.Drain) && f.DeckCount(foe) == foeDeck : Attack(foeCard) == 2 && f.DeckCount(foe) == foeDeck - 1,
                        "foe's play (" + (foeWax ? "Wax" : "Wane") + "): " + Stats(foeCard) + ", deck " + foeDeck + " -> " + f.DeckCount(foe));
                    Require(Count(s, me, Illusionist) == 2, "my Illusionists changed on the foe's play");
                }
            });
            test("wax-wane-lunar-sway-and-frazzled-alfiq-once", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - me;
                    Turn(f, me, true);
                    // Lunar Sway (an action that checks Wax/Wane itself): one creature into the hand, not two
                    ServerCard sway = f.Create(LunarSway, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    int raht = Raht(s, me);
                    f.Play(sway, null, me);
                    Require(Raht(s, me) == raht + 1, "Lunar Sway put " + (Raht(s, me) - raht) + " creatures into the hand");
                    // Frazzled Alfiq on the board reacts once to another creature played Waxed (1 damage); the played Suthay Waxes once
                    f.CreateIn(Leviathan, foe, GameZoneName.CreatureBoard, 0);
                    ServerCard watcher = f.CreateIn(Frazzled, me, GameZoneName.CreatureBoard, 1);
                    Dictionary<ServerCard, int> before = Healths(s);
                    ServerCard card = f.Create(Suthay, me, GameZoneName.Hand);
                    f.Refresh(me);
                    f.PlayCreatureLane(card, 0, me);
                    int dealt = Damage(before);
                    Require(dealt == 1, "Frazzled Alfiq's reaction dealt " + dealt + " damage, expected 1");
                    Require(Attack(card) == 3 && card.CurrentHealth == 3, "Suthay Waxed more than once: " + Stats(card));
                    // a second Frazzled Alfiq played Waxed: its own Wax (1) and the first one's reaction (1), each once
                    before = Healths(s);
                    ServerCard second = f.Create(Frazzled, me, GameZoneName.Hand);
                    f.Refresh(me);
                    f.PlayCreatureLane(second, 1, me);
                    dealt = Damage(before);
                    Require(dealt == 2, "Frazzled Alfiq played Waxed with another on the board dealt " + dealt + " damage, expected 2");
                }
            });
            test("wax-wane-rebellious-general-counted-once", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    Turn(f, me, true);
                    ActiveQuest quest = new ActiveQuest { Owner = s.Players[me].NetId, Quest = new Quest() };
                    quest.Quest.Goal.Type = QuestGoalType.WaxWaneTriggerCount; quest.Quest.Goal.Value = 99;
                    s.ActiveQuests.Add(quest);
                    ServerCard bishop = f.CreateIn(Bishop, me, GameZoneName.CreatureBoard, 1);
                    int bishopHealth = bishop.CurrentHealth;
                    ServerCard general = f.Create(General, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    int basePower = Attack(general);
                    f.PlayCreatureLane(general, 0, me);
                    Require(Attack(general) == basePower + 1, "Rebellious General's Wax: power " + basePower + " -> " + Attack(general));
                    Require(bishop.CurrentHealth == bishopHealth + 4, "Moon Bishop's Wax through the General: health " + bishopHealth + " -> " + bishop.CurrentHealth);
                    Require(quest.GetValueAddedDuringMatch() == 2, "creatures Waxed counted " + quest.GetValueAddedDuringMatch() + ", expected 2 (the General once, Moon Bishop once)");
                }
            });
        }

        // brings the human to an own turn with the wanted Wax parity (no override)
        private static void Turn(OriginalTargetedSummonTests.LifecycleFixture f, int me, bool wax)
        {
            for (int guard = 0; OfflineWaxWane.Is(f.Sim.Players[me], Wax) != wax; guard++) { Require(guard < 2, "no Wax turn reached"); f.EndTurn(); f.EndTurn(); }
        }
        private static int Count(Simulation s, int owner, int id)
        { return s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, s.Players[owner].NetId, GameZoneName.CreatureBoard).Count; }
        private static int Raht(Simulation s, int owner)
        { return s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.GetCardName().EndsWith("-raht", StringComparison.Ordinal); }, s.Players[owner].NetId, GameZoneName.Hand).Count; }
        private static Dictionary<ServerCard, int> Healths(Simulation s)
        {
            Dictionary<ServerCard, int> h = new Dictionary<ServerCard, int>();
            foreach (PlayerState p in s.Players)
                foreach (GameZoneName z in new GameZoneName[] { GameZoneName.CreatureBoard, GameZoneName.AvatarBoard })
                    foreach (ServerCard c in s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, p.NetId, z)) h[c] = c.CurrentHealth;
            return h;
        }
        private static int Damage(Dictionary<ServerCard, int> before)
        {
            int dealt = 0;
            foreach (KeyValuePair<ServerCard, int> e in before)
            {
                int now = e.Key.CurrentGameZoneType == GameZoneType.Board ? e.Key.CurrentHealth : 0;
                if (now < e.Value) dealt += e.Value - Math.Max(0, now);
            }
            return dealt;
        }
        private static int Attack(ServerCard c) { return c.QueryAttribute(AttributeType.Attack).Value; }
        private static bool Has(ServerCard c, AttributeType a) { return c.QueryAttribute(a).Value > 0; }
        private static string Stats(ServerCard c) { return Attack(c) + "/" + c.CurrentHealth + (Has(c, AttributeType.Drain) ? " Drain" : ""); }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
