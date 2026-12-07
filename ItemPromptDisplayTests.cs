using System;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // An equipped item's prompt belongs to the item, and names its wielder only as the card the client aims from
    // (CardCommandState.SourceOverrideNetUid, read by BoardInputController.Targeting_Force). The client then answers as the wielder. Needs a
    // version in which Bone Bow asks (the Bone Bow-only fix, or the wider ENG-43 version).
    public static class ItemPromptDisplayTests
    {
        private const int Mudcrab = 620729069, Knight = 1150554134, BoneBow = 266932556;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (bool asWielder in new bool[] { true, false })
            {
                bool wielderAnswers = asWielder;
                test("item-prompt-aims-from-the-wielder-answered-as-the-" + (wielderAnswers ? "wielder" : "item"), delegate { Answer(config, wielderAnswers); });
            }
            test("item-prompt-a-creatures-own-prompt-has-no-override", delegate { Own(config); });
        }

        private static CardCommandList Prompt(Simulation s)
        {
            if (s._turnStateStack.Count < 2 || s._turnStateStack.Peek().CurrentCommandItem == null) return null;
            CardCommandList l = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            return l.ValidCommands.Count == 1 && (l.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0 && l.ValidCommands[0].PlayTargets.Count > 0 ? l : null;
        }

        private static void Answer(GameConfiguration config, bool asWielder)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(Knight, me, GameZoneName.CreatureBoard, 0), enemy = f.CreateIn(Knight, 1 - me, GameZoneName.CreatureBoard, 0), bow = f.Create(BoneBow, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.AutoAnswerTargets = false;
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = bow.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = wielder.NetUid.Id });
                f.Until(delegate { return Prompt(s) != null; });
                CardCommandList p = Prompt(s);
                CardCommandState c = p.ValidCommands[0];
                Require(c.CardNetUid == bow.NetUid.Id, "The prompt does not belong to the item.");
                Require(c.SourceOverrideNetUid == wielder.NetUid.Id, "The prompt aims from " + c.SourceOverrideNetUid + ", not the wielder " + wielder.NetUid.Id + ".");
                Require(!c.PlayTargets.Contains(wielder.NetUid.Id) && c.PlayTargets.Contains(enemy.NetUid.Id), "The targets are wrong.");
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = p.ListUid, ActorCardNetUid = asWielder ? wielder.NetUid.Id : bow.NetUid.Id,
                    TargetCardNetUid = enemy.NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                Require(CommandRestoration.ValidateDecision(d, p, s.CardCatalog, s.Players[me]), "The answer is refused.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                Require(enemy.Silenced && !wielder.Silenced && bow.ItemTarget == wielder.InstanceId, "Enemy silenced " + enemy.Silenced + ", wielder silenced " + wielder.Silenced + ".");
            }
        }

        private static void Own(GameConfiguration config)
        {
            const int messenger = -1118032492;   // Summon: Deal 2 damage to a creature.
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                f.CreateIn(Knight, 1 - me, GameZoneName.CreatureBoard, 0);
                ServerCard card = f.Create(messenger, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.AutoAnswerTargets = false;
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 });
                f.Until(delegate { return Prompt(s) != null; });
                CardCommandState c = Prompt(s).ValidCommands[0];
                Require(c.CardNetUid == card.NetUid.Id && c.SourceOverrideNetUid == 0, "A creature's own prompt: card " + c.CardNetUid + ", override " + c.SourceOverrideNetUid + ".");
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
