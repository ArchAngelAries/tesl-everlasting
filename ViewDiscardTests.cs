using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-142 (GitHub issue 9, Dres Spy): "Look at the top card of your deck. You may discard it." After Discard, the card that
    // was shown stayed in the middle of the screen. The choice group destroys the card in the View zone; DiscardCards sent that
    // as MoveCards at its Cemetery position, and the client's MoveCards only lists a Cemetery destination in the discard pile and
    // leaves the shown card's view in place. A Deathrattle destination removes the view (as for a hand discard, ENG-114), so a
    // View discard now takes the hand path: MoveCards at the owner's Deathrattle position, then AddToDiscard at its Cemetery
    // position. Keep (back to the deck) is unchanged.
    public static class ViewDiscardTests
    {
        private const int Mudcrab = 620729069, DresSpy = 1729297035;
        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("view-discard-dres-spy-discard-moves-the-shown-card-to-deathrattle-then-add-to-discard", delegate {
                // the old shape first, so this shows the test reaches the path the fix changes
                DecisionRestoration.ViewDiscardAsHand = false;
                try { Case(config, 2); } finally { DecisionRestoration.ViewDiscardAsHand = true; }
                Case(config, 1);
            });
            test("view-discard-dres-spy-keep-unchanged", delegate { Case(config, 0); });
        }

        private static void Case(GameConfiguration config, int option)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard spy = f.Create(DresSpy, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                CardCommandList prompt = PlayToWindow(f, spy, me);
                List<ServerCard> shown = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, s.Players[me].NetId, GameZoneName.View);
                Require(shown.Count == 1, "Setup: " + shown.Count + " cards in the View zone at the choice.");
                ServerCard top = shown[0]; int uid = top.NetUid.Id;
                int before = Log(s).Count;
                Answer(s, prompt, option == 2 ? 1 : option);
                List<string> seen = new List<string>();
                int move = -1, added = -1, deathrattle = -1;
                for (int i = before; i < Log(s).Count; i++)
                {
                    HistoryItem item = Log(s)[i];
                    foreach (HistoryCard c in item.AffectedCardsArray)
                    {
                        if (c.CardNetUid != uid || c.CurrentPosition == null) continue;
                        seen.Add(item.Type + " " + (GameZoneType)c.CurrentPosition.GameZoneType);
                        if (item.Type == HistoryType.ActionMoveCards && move < 0) move = i;
                        if (item.Type == HistoryType.ActionMoveCards && c.CurrentPosition.GameZoneType == (int)GameZoneType.Deathrattle
                            && c.CurrentPosition.GameZoneName == (int)GameZoneName.Deathrattle && c.CurrentPosition.OwningPlayerUid == top.OwnerNetId.Id) deathrattle = i;
                        if (item.Type == HistoryType.ActionAddToDiscard && c.CurrentPosition.GameZoneType == (int)GameZoneType.Cemetery) added = i;
                    }
                }
                string got = string.Join(", ", seen.ToArray());
                if (option == 2)
                    Require(top.CurrentGameZoneType == GameZoneType.Cemetery && move >= 0 && deathrattle < 0,
                        "Setup: with the old shape the shown card's MoveCards was not at its Cemetery position, so this test does not reach the fix; got: " + got);
                else if (option == 1)
                {
                    Require(top.CurrentGameZoneType == GameZoneType.Cemetery, "Discard: the shown card must end in the Cemetery on the server (" + top.CurrentGameZoneType + ").");
                    Require(deathrattle >= 0 && deathrattle == move, "Discard: the shown card's first MoveCards must carry it at its owner's Deathrattle position; got: " + got);
                    Require(added > deathrattle && seen.FindAll(delegate(string x) { return x.StartsWith("ActionAddToDiscard"); }).Count == 1,
                        "Discard: expected MoveCards (Deathrattle), then one AddToDiscard (Cemetery); got: " + got);
                }
                else
                {
                    Require(top.CurrentGameZoneType == GameZoneType.Deck, "Keep: the shown card must be back in the deck (" + top.CurrentGameZoneType + ").");
                    Require(move >= 0 && deathrattle < 0 && added < 0, "Keep: expected only a MoveCards back to the deck; got: " + got);
                }
            }
        }

        private static CardCommandList PlayToWindow(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card, int me)
        {
            Simulation s = f.Sim;
            CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id,
                TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 };
            Require(CommandRestoration.ValidateDecision(play, list, s.CardCatalog, s.Players[me]), "Setup: Dres Spy can't be played.");
            s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
            for (int tick = 0; tick < 700; tick++)
            {
                LifecycleRestoration.FixedUpdate(s);
                TurnState top = s._turnStateStack.Peek();
                if (top.CurrentSequence == null && top.CurrentCommandItem != null)
                {
                    CardCommandList now = top.CurrentCommandItem.CommandList;
                    if (now.ValidCommands.Count == 1 && now.ValidCommands[0].CustomCardUiEnum == (int)CustomCardUiType.DiscardViewZone) return now;
                }
            }
            throw new InvalidOperationException("No Keep / Discard window opened; Dres Spy is in " + card.CurrentGameZoneName + ".");
        }

        private static void Answer(Simulation s, CardCommandList prompt, int option)
        {
            int who = s._turnStateStack.Peek().ActivePlayerIndex;
            s.PlayerServiceClients[who]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.CustomChoice, CommandUid = prompt.ListUid, CustomChoice = option });
            for (int tick = 0; tick < 500; tick++)
            {
                LifecycleRestoration.FixedUpdate(s);
                if (s.PlayerServiceClients[who]._decisionMessages.Count == 0 && s._turnStateStack.Peek().CurrentCommandItem != null
                    && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != prompt.ListUid) return;
            }
            throw new InvalidOperationException("The answer " + option + " was never taken.");
        }

        private static List<HistoryItem> Log(Simulation s) { return (List<HistoryItem>)messages.GetValue(s.HistoryLog); }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
