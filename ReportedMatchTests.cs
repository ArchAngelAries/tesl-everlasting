using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    // Player reports on 1.0.11: a Mobilize Recruit the client never showed (ENG-144), Covenant Oathman's hand choice the client never offered (ENG-145, safeguard), Skyforge that did not become Underforge after its third use (ENG-146). Server and history assertions only.
    public static class ReportedMatchTests
    {
        private const int Mudcrab = 620729069, Leviathan = 1427457192, CovenantMail = -1308321544, Oathman = 2116050591, IronSword = -1808851552, SteelDagger = 939372786, ArcheinElite = 335189488;
        private const int Skyforge = 441756923, Underforge = 768649587;
        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("eng144-mobilize-recruit-creation-reaches-the-client", delegate {
                Require(MobilizeCreations(config, false) == 0, "Old shape: the Recruit's creation was already sent; the test no longer shows the bug.");
                int sent = MobilizeCreations(config, true);
                Require(sent == 1, "The Mobilize Recruit's creation was sent " + sent + " times, expected once.");
            });
            test("eng145-covenant-oathman-picks-the-item-for-the-player", delegate {
                Require(OathmanBuffed(config, false) == 0, "Old shape: the item was buffed with no answer; the test no longer shows the wait.");
                int gained = OathmanBuffed(config, true);
                Require(gained == 2, "The Iron Sword gained " + gained + " power, expected +2.");
            });
            test("eng146-skyforge-third-use-becomes-underforge", delegate {
                Require(SkyforgeAfterThreeUses(config, false) != Underforge, "Old shape: Skyforge already became Underforge; the test no longer shows the bug.");
                int got = SkyforgeAfterThreeUses(config, true);
                Require(got == Underforge, "After its third use Skyforge's support slot holds " + got + ", expected Underforge " + Underforge + ".");
            });
        }

        // ENG-145 safeguard: the player's Covenant Oathman buffs an item in the hand without waiting for the client: the most
        // expensive one (Iron Sword, 2) rather than the Steel Dagger (1). Old shape: the match waits on the prompt.
        private static int OathmanBuffed(GameConfiguration config, bool fix)
        {
            bool saved = DecisionRestoration.ChooseHandItemForPlayer; DecisionRestoration.ChooseHandItemForPlayer = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    bool human = s.Players[me].IsHuman; s.Players[me].IsHuman = true;
                    try
                    {
                        ServerCard sword = f.Create(IronSword, me, GameZoneName.Hand), dagger = f.Create(SteelDagger, me, GameZoneName.Hand);
                        ServerCard oathman = f.Create(Oathman, me, GameZoneName.Hand);
                        f.CreateIn(ArcheinElite, me, GameZoneName.CreatureBoard, 1);   // the choice is offered only with an Endurance card in play
                        int power = sword.QueryAttribute(AttributeType.Attack).Value, daggerPower = dagger.QueryAttribute(AttributeType.Attack).Value;
                        f.Mana(me, 30); f.Refresh(me); f.AutoAnswerTargets = false;
                        CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                            ActorCardNetUid = oathman.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 });
                        for (int i = 0; i < 200; i++) LifecycleRestoration.FixedUpdate(s);
                        Require(dagger.QueryAttribute(AttributeType.Attack).Value == daggerPower, "The cheaper item was buffed.");
                        Require(fix || s._turnStateStack.Count >= 2, "Old shape: Oathman asked for no item, so the test shows nothing.");
                        Require(!fix || (int)open.GetValue(s.HistoryLog) == 0, "A history event was left open.");
                        return sword.QueryAttribute(AttributeType.Attack).Value - power;
                    }
                    finally { s.Players[me].IsHuman = human; }
                }
            }
            finally { DecisionRestoration.ChooseHandItemForPlayer = saved; }
        }

        // ActionCreateToken items naming the Recruit, from playing Covenant Mail (Mobilize) into an empty lane.
        private static int MobilizeCreations(GameConfiguration config, bool fix)
        {
            bool saved = OfflineMobilize.SendRecruit; OfflineMobilize.SendRecruit = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard mail = f.Create(CovenantMail, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    int start = ((IList)messages.GetValue(s.HistoryLog)).Count;
                    f.PlayLane(mail, BoardLaneTarget.MyLeftLane, me);
                    List<ServerCard> left = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == 0; }, s.Players[me].NetId, GameZoneName.CreatureBoard);
                    Require(left.Count == 1 && left[0].HasSubtype(CardSubtype.Recruit), "Mobilize did not summon one Recruit.");
                    Require(mail.CurrentGameZoneName == GameZoneName.ItemBoard, "Covenant Mail is not equipped.");
                    Require((int)open.GetValue(s.HistoryLog) == 0, "A history event was left open.");
                    IList log = (IList)messages.GetValue(s.HistoryLog);
                    if (log.Count < start) start = 0;
                    int found = 0;
                    for (int i = start; i < log.Count; i++)
                    {
                        HistoryItem item = (HistoryItem)log[i];
                        if (item == null || item.Type != HistoryType.ActionCreateToken || item.AffectedCardsArray == null) continue;
                        foreach (HistoryCard card in item.AffectedCardsArray) if (card.CardNetUid == left[0].NetUid.Id) found++;
                    }
                    return found;
                }
            }
            finally { OfflineMobilize.SendRecruit = saved; }
        }

        // The card id in the player's support slot after Skyforge is used three times (0 if the slot is empty).
        private static int SkyforgeAfterThreeUses(GameConfiguration config, bool fix)
        {
            bool saved = DecisionRestoration.SupportsWait; DecisionRestoration.SupportsWait = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    ServerCard forge = f.Create(Skyforge, me, GameZoneName.SupportBoard);
                    f.EndTurn(); f.EndTurn(); f.Mana(me, 20); f.Refresh(me);
                    for (int n = 0; n < 3; n++)
                    {
                        CardCommandState c = OriginalTargetedSummonTests.Command(s._turnStateStack.Peek().CurrentCommandItem.CommandList, forge);
                        if (c == null || (c.ValidCardCommandMask & (int)CardCommand.ActiveAbility) == 0)
                        {
                            if (n == 2 && !fix) break;   // old shape may already have lost it
                            throw new InvalidOperationException("Skyforge cannot be activated (use " + (n + 1) + ").");
                        }
                        f.Activate(forge, c.ActiveAbilityTargets.Count > 0 ? s.CardCatalog.FindServerCard(new CardNetUid(c.ActiveAbilityTargets[0])) : null, me);
                        f.EndTurn(); f.EndTurn(); f.Mana(me, 20); f.Refresh(me);
                    }
                    List<ServerCard> supports = s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, s.Players[me].NetId, GameZoneName.SupportBoard);
                    return supports.Count == 1 ? supports[0].CardId : supports.Count == 0 ? 0 : -1;
                }
            }
            finally { DecisionRestoration.SupportsWait = saved; }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
