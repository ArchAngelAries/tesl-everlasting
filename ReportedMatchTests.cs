using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    // Player reports on 1.0.11: a Mobilize Recruit the client never showed (ENG-144), Covenant Oathman's hand choice the client never offered (ENG-145), Skyforge that did not become Underforge after its third use (ENG-146), Dark Rift's Storm Atronach (ENG-150). Server and history assertions only.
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
            test("eng145-covenant-oathman-choice-answered-buffs-the-chosen-item", delegate {
                int gained = OathmanBuffed(config);
                Require(gained == 2, "The chosen Steel Dagger gained " + gained + " power, expected +2.");
            });
            test("eng145-oathman-condition-reported-once-while-the-choice-waits", delegate {
                int old = OathmanConditionReports(config, false);
                Require(old > 4, "Old shape: the Endurance check was reported only " + old + " times; the test no longer shows the repeat.");
                int now = OathmanConditionReports(config, true);
                Require(now >= 1 && now <= 2, "The Endurance check was reported " + now + " times while the choice waited (expected 1 or 2).");
            });
            test("eng150-dark-rift-fifth-use-summons-storm-atronach", delegate {
                Require(DarkRiftAtronachs(config, false) == 0, "Old shape: the Storm Atronach was already summoned; the test no longer shows the bug.");
                int n = DarkRiftAtronachs(config, true);
                Require(n == 1, "Dark Rift's fifth use summoned " + n + " Storm Atronachs, expected 1.");
            });
            test("eng149-hannibal-traven-learns-a-cast-action-and-casts-it-on-last-gasp", delegate {
                string old = HannibalChain(config, false);
                Require(old.Contains("links=0") && old.Contains("damage=0"), "Old shape: Hannibal Traven already learned the action; the test no longer shows the bug (" + old + ").");
                string now = HannibalChain(config, true);
                Require(now.Contains("links=1 ") && now.Contains("copies=1 ") && !now.Contains("damage=0") && now.Contains("betray=offered-from-cemetery replayed"),
                    "Hannibal Traven's chain differs: " + now);
            });
            test("eng155-ulfrics-uprising-runs-the-summon-of-the-copy-doppelganger-becomes", delegate {
                // Original walkthrough (Unite the Houses): Gentleman Jim Stacey ("Summon: your opponent gives you a random card from
                // their hand") and a Doppelganger already on the board; Ulfric's Uprising triggers both Summons, the Doppelganger copies
                // Jim, and the copy's Summon takes a second card. Each part is checked on its own.
                string now = JimUprising(config);
                Require(now.StartsWith("jim summon 1, copied jim, copy summon 1"), "Ulfric's Uprising with Jim and a Doppelganger: " + now + "; played from hand: " + HandDoppelganger(config));
            });
            test("eng163-kynreeve-champion-deals-the-damage-it-takes-to-the-opponent", delegate {
                // "When Kynreeve Champion takes damage, it deals that much damage to your opponent." Firebolt (2) on it, and a fight.
                string now = Kynreeve(config);
                Require(now == "firebolt 2 fight 2", "Kynreeve Champion: " + now);
            });
            test("eng160-caius-cosades-guess-is-offered-once-and-can-be-answered", delegate {
                // Caius Cosades: "Summon: Look at two of your opponent's cards. Guess the one in their hand. If you're right, give all
                // creatures in your hand +1/+1." The original card, played for real: one choice, answered with its first option.
                string now = CaiusGuess(config);
                Require(now.StartsWith("windows 1 answered settled", StringComparison.Ordinal), "Caius Cosades's guess: " + now);
            });
            test("eng156-mushroom-tower-offers-betray-for-a-played-action", delegate {
                // Mushroom Tower: "Your actions have Betray." Firebolt cast at a foe with a friendly Mudcrab to sacrifice.
                string now = TowerBetray(config);
                Require(now == "offered", "Mushroom Tower's Betray: " + now);
            });
            test("eng157-abnur-tharn-uses-a-summon-that-summons-a-creature-each-time", delegate {
                // Abnur Tharn: "uses the summon ability of a creature". Two Abnurs aimed at Northpoint Captain ("Summon: Summon a 0/4
                // Northpoint Herald with Guard") summon a Herald each.
                string now = AbnurHeralds(config);
                Require(now == "heralds 1 then 2", "Abnur Tharn using Northpoint Captain's Summon: " + now);
            });
            test("eng128-zoo-lane-played-creature-becomes-an-animal-that-runs-its-summon-once", delegate {
                // Original order (recording T8cdPm4_pg0, head's frames): the played creature's Summon, then the Zoo change, then the new
                // Animal's Summon. Camlorn Hero ("Summon: deal 2 damage to your opponent") becomes Merchant's Camel, whose Summon is a
                // choice ("look at the top three cards of your deck, draw one, discard the others").
                string old = ZooPlay(config, false), now = ZooPlay(config, true);
                Require(now == "animal foe=2 hand=+1 deck=-3 discard=+2", "A creature played into the Zoo lane: " + now + " (old shape: " + old + ").");
            });
            test("eng146-skyforge-third-use-becomes-underforge", delegate {
                Require(SkyforgeAfterThreeUses(config, false) != Underforge, "Old shape: Skyforge already became Underforge; the test no longer shows the bug.");
                int got = SkyforgeAfterThreeUses(config, true);
                Require(got == Underforge, "After its third use Skyforge's support slot holds " + got + ", expected Underforge " + Underforge + ".");
            });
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

        // ENG-145: the player's own answer to Covenant Oathman's hand choice (the cheaper Steel Dagger, so no automatic pick
        // could pass) buffs that item only, and no history event is left open.
        private static int OathmanBuffed(GameConfiguration config)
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
                    for (int i = 0; i < 100; i++) LifecycleRestoration.FixedUpdate(s);
                    TurnState t = s._turnStateStack.Peek();
                    Require(s._turnStateStack.Count >= 2 && t.CurrentCommandItem != null, "Oathman's choice is not waiting.");
                    CardCommandState c = t.CurrentCommandItem.CommandList.ValidCommands[0];
                    Require(c.PlayTargets.Contains(dagger.NetUid.Id) && c.PlayTargets.Contains(sword.NetUid.Id), "Both items in hand must be offered.");
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = t.CurrentCommandItem.CommandList.ListUid,
                        ActorCardNetUid = c.CardNetUid, TargetCardNetUid = dagger.NetUid.Id });
                    for (int i = 0; i < 100; i++) LifecycleRestoration.FixedUpdate(s);
                    Require(sword.QueryAttribute(AttributeType.Attack).Value == power, "The item not chosen was buffed.");
                    Require((int)open.GetValue(s.HistoryLog) == 0, "A history event was left open.");
                    return dagger.QueryAttribute(AttributeType.Attack).Value - daggerPower;
                }
                finally { s.Players[me].IsHuman = human; }
            }
        }

        // ENG-145: how often Covenant Oathman's "Endurance card in play" check reaches the history while its hand choice
        // waits for the player (200 ticks).
        private static int OathmanConditionReports(GameConfiguration config, bool fix)
        {
            bool quiet = LifecycleRestoration.QuietWaitingConditions; LifecycleRestoration.QuietWaitingConditions = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    bool human = s.Players[me].IsHuman; s.Players[me].IsHuman = true;
                    try
                    {
                        f.Create(IronSword, me, GameZoneName.Hand);
                        ServerCard oathman = f.Create(Oathman, me, GameZoneName.Hand);
                        f.CreateIn(ArcheinElite, me, GameZoneName.CreatureBoard, 1);
                        f.Mana(me, 30); f.Refresh(me); f.AutoAnswerTargets = false;
                        int start = ((IList)messages.GetValue(s.HistoryLog)).Count;
                        CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                            ActorCardNetUid = oathman.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 });
                        for (int i = 0; i < 200; i++) LifecycleRestoration.FixedUpdate(s);
                        Require(s._turnStateStack.Count >= 2, "Oathman's choice is not waiting.");
                        IList log = (IList)messages.GetValue(s.HistoryLog);
                        int n = 0;
                        for (int i = start < log.Count ? start : 0; i < log.Count; i++)
                        {
                            HistoryItem h = (HistoryItem)log[i];
                            if (h != null && h.Type == HistoryType.ConditionCountOfSubtypeInZonetypeSuccess && h.ActorCardNetUid == oathman.NetUid.Id) n++;
                        }
                        return n;
                    }
                    finally { s.Players[me].IsHuman = human; }
                }
            }
            finally { LifecycleRestoration.QuietWaitingConditions = quiet; }
        }

        // ENG-150 (Nexus report on 1.0.11): Dark Rift used five times is sacrificed and summons a Storm Atronach. Returns the
        // number of Storm Atronachs on the player's board afterwards.
        // ENG-149: Hannibal Traven learns a cast action (a TravenAction link to its discard copy) and casts it again on his Last Gasp;
        // a Betray action cast beside him is still offered and replayed. Reports each link of the chain.
        private static string HannibalChain(GameConfiguration config, bool fix)
        {
            const int Hannibal = -962046104, Firebolt = -1865755971, DrainBlood = 6794648;
            bool saved = DecisionRestoration.LearnersSeeDiscardCopy; DecisionRestoration.LearnersSeeDiscardCopy = fix;
            try
            {
                string chain;
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    ServerCard mage = f.CreateIn(Hannibal, me, GameZoneName.CreatureBoard, 0);
                    ServerCard big = f.CreateIn(Leviathan, enemy, GameZoneName.CreatureBoard, 0);
                    ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    f.Play(bolt, big, me);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    int links = mage.GetLinkedCards(LinkType.TravenAction, LinkedCard.LinkRole.Target).Count + mage.GetLinkedCards(LinkType.TravenAction, LinkedCard.LinkRole.Source).Count;
                    int copies = s.CardCatalog.GatherCardList(delegate(ServerCard x) { return x.CardId == Firebolt && x.OwnerNetId == s.Players[me].NetId && x.CurrentGameZoneType == GameZoneType.Cemetery; }).Count;
                    int afterCast = big.CurrentHealth;
                    chain = "cast=" + (8 - afterCast) + " original=" + bolt.CurrentGameZoneType + " links=" + links + " copies=" + copies + " counter=" + mage.QueryAttribute(RareAttributeType.HarshConditionCounter).Value + " ";
                    f.Event(delegate { mage.ModifyCurrentHealth(-mage.CurrentHealth, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                    // His Last Gasp offers each learned action in the play window (Play only); the player aims it at the Leviathan.
                    int last = -1, windows = 0;
                    for (int tick = 0; tick < 600; tick++)
                    {
                        LifecycleRestoration.FixedUpdate(s);
                        TurnState top = s._turnStateStack.Peek();
                        if (top.Phase == TurnPhase.Interrupt && top.ActivePlayerIndex == me && top.CurrentCommandItem != null && top.CurrentCommandItem.CommandList.ListUid != last)
                        {
                            CardCommandList list = top.CurrentCommandItem.CommandList; last = list.ListUid;
                            foreach (CardCommandState c in list.ValidCommands)
                                if (c.PlayTargets.Contains(big.NetUid.Id))
                                {
                                    windows++;
                                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = c.CardNetUid,
                                        TargetCardNetUid = big.NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 });
                                    break;
                                }
                        }
                        if (tick > 60 && s._turnStateStack.Count == 1 && OriginalTargetedSummonTests.Ready(s)) break;
                    }
                    chain += "windows=" + windows + " ";
                    int dealt = big.CurrentGameZoneType != GameZoneType.Board ? afterCast : afterCast - big.CurrentHealth;
                    chain += "mage=" + mage.CurrentGameZoneType + " damage=" + dealt + " ";
                }
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    f.CreateIn(Hannibal, me, GameZoneName.CreatureBoard, 1);
                    ServerCard fodder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    ServerCard foe = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                    ServerCard spell = f.Create(DrainBlood, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    f.Play(spell, foe, me);
                    CardCommandList offer = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    ServerCard offered = offer.ValidCommands.Count == 1 && (offer.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0
                        ? s.CardCatalog.FindDynamicCard(new CardNetUid(offer.ValidCommands[0].CardNetUid)) : null;
                    if (offered == null || offered.CurrentGameZoneType != GameZoneType.Cemetery) return chain + "betray=not-offered";
                    chain += "betray=offered-from-cemetery";
                    int before = foe.CurrentHealth;
                    f.Betray(offered, fodder, me);
                    f.Play(offered, foe, me);
                    chain += foe.CurrentHealth < before || foe.CurrentGameZoneType != GameZoneType.Board ? " replayed" : " not-replayed";
                }
                return chain;
            }
            finally { DecisionRestoration.LearnersSeeDiscardCopy = saved; }
        }

        // ENG-128: Archein Elite (no Summon of its own) is played into a Zoo lane whose only Animal is Afflicted Alit ("Summon: deal 2
        // damage to each player"); returns whether it changed and what each player lost.
        // Jim and a Doppelganger on the board, Ulfric's Uprising played: how many cards each Summon took, and what the Doppelganger became.
        private static string JimUprising(GameConfiguration config)
        {
            const int Jim = -378786266, UlfricsUprising = 979115819, Doppelganger = -1775714845;
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard jim = f.CreateIn(Jim, me, GameZoneName.CreatureBoard, 0);
                ServerCard dopp = f.CreateIn(Doppelganger, me, GameZoneName.CreatureBoard, 0);
                for (int i = 0; i < 4; i++) f.Create(Mudcrab, 1 - me, GameZoneName.Hand);
                ServerCard up = f.Create(UlfricsUprising, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                Func<int> hand = delegate { return s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, s.Players[me].NetId, GameZoneName.Hand).Count; };
                int before = hand() - 1, afterJim = -1;
                string error = "", prompt = ""; int depth = 0, lastPrompt = -1; List<string> queued = new List<string>();
                try
                {
                    CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Decision cast = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = up.NetUid.Id,
                        TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                    Require(CommandRestoration.ValidateDecision(cast, list, s.CardCatalog, s.Players[me]), "SETUP: Ulfric's Uprising can't be played.");
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(cast);
                    f.Until(delegate {
                        if (afterJim < 0 && dopp.CurrentGameZoneType != GameZoneType.Board) afterJim = hand();
                        depth = Math.Max(depth, s._turnStateStack.Count);
                        foreach (TurnState ts in s._turnStateStack)
                        {
                            List<ServerEffectUtilities.TriggerContext> all = new List<ServerEffectUtilities.TriggerContext>(ts.EffectTriggerQueues.Active);
                            all.AddRange(ts.EffectTriggerQueues.Pending);
                            foreach (ServerEffectUtilities.TriggerContext c in all)
                            {
                                string seen = (c.EffectOwner == null ? "?" : c.EffectOwner.GetCardName()) + "/" + c.TriggeredEffect.TriggerType;
                                if (!queued.Contains(seen)) queued.Add(seen);
                            }
                        }
                        if (s._turnStateStack.Count >= 2 && s._turnStateStack.Peek().CurrentCommandItem != null && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != lastPrompt)
                        {
                            CardCommandList l = s._turnStateStack.Peek().CurrentCommandItem.CommandList; lastPrompt = l.ListUid; prompt += " [prompt: " + l.ValidCommands.Count + " commands";
                            foreach (CardCommandState c in l.ValidCommands)
                            {
                                ServerCard actor = s.CardCatalog.FindDynamicCard(new CardNetUid(c.CardNetUid));
                                prompt += "; " + (actor == null ? "?" : actor.GetCardName()) + " mask " + c.ValidCardCommandMask + " targets " + c.PlayTargets.Count + (c.PlayTargets.Contains(jim.NetUid.Id) ? " incl. Jim" : "");
                            }
                            prompt += "]";
                        }
                        TurnState top = s._turnStateStack.Peek();
                        CardCommandList open = s._turnStateStack.Count >= 2 && top.CurrentCommandItem != null && top.CurrentSequence == null ? top.CurrentCommandItem.CommandList : null;
                        CardCommandState copy = null;
                        if (open != null) foreach (CardCommandState c in open.ValidCommands) if (c.CardNetUid == dopp.NetUid.Id && c.PlayTargets.Contains(jim.NetUid.Id)) copy = c;
                        // The copy prompt is optional; the player answers it with Jim, as in the walkthrough.
                        if (copy != null) { if (s.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Count == 0) s.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Enqueue(new Decision {
                            Type = CcgRpc.DecisionType.Play, CommandUid = open.ListUid, ActorCardNetUid = dopp.NetUid.Id, TargetCardNetUid = jim.NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id }); }
                        else f.AnswerTargetPrompt();
                        return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                }
                catch (Exception e) { error = " (" + e.GetType().Name + ": " + e.Message + ")"; }
                int after = hand();
                if (afterJim < 0) afterJim = after;
                return "jim summon " + (afterJim - before) + ", " + (s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Jim; }, s.Players[me].NetId, GameZoneName.CreatureBoard).Count == 2 ? "copied jim" : "doppelganger in " + dopp.CurrentGameZoneName) + ", copy summon " + (after - afterJim) + error + (prompt == "" ? " [no prompt]" : prompt) + " depth " + depth + " queued " + string.Join(",", queued.ToArray());
            }
        }

        // Diagnostic only: a Doppelganger played from the hand beside Jim, its prompt answered with Jim.
        private static string HandDoppelganger(GameConfiguration config)
        {
            const int Jim = -378786266, Doppelganger = -1775714845;
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard jim = f.CreateIn(Jim, me, GameZoneName.CreatureBoard, 0);
                ServerCard dopp = f.Create(Doppelganger, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                string how = "";
                foreach (CardCommandState c in list.ValidCommands) if (c.CardNetUid == dopp.NetUid.Id) how = "mask " + c.ValidCardCommandMask + " targets " + c.PlayTargets.Count + (c.PlayTargets.Contains(jim.NetUid.Id) ? " incl. Jim" : "");
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = dopp.NetUid.Id, TargetCardNetUid = jim.NetUid.Id,
                    EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 1 };
                bool valid = CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me]);
                if (!valid) { d.TargetCardNetUid = CardNetUid.GetInvalid().Id; valid = CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me]); how += valid ? " (no target at play)" : " (invalid)"; }
                if (!valid) return how;
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                int prompts = 0;
                try
                {
                    f.Until(delegate {
                        TurnState top = s._turnStateStack.Peek();
                        if (s._turnStateStack.Count >= 2 && top.CurrentCommandItem != null && top.CurrentSequence == null && s.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Count == 0)
                            foreach (CardCommandState c in top.CurrentCommandItem.CommandList.ValidCommands)
                                if (c.PlayTargets.Contains(jim.NetUid.Id)) { prompts++; s.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play,
                                    CommandUid = top.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = c.CardNetUid, TargetCardNetUid = jim.NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id }); break; }
                        return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                }
                catch (Exception e) { how += " (" + e.GetType().Name + ")"; }
                return how + ", prompts answered " + prompts + ", now " + dopp.GetCardName() + " in " + dopp.CurrentGameZoneName;
            }
        }

        // The opponent's health lost when Kynreeve Champion takes Firebolt's 2 damage, and when it attacks a Mudcrab (2 power).
        private static string Kynreeve(GameConfiguration config)
        {
            const int Champion = -1480308540, Firebolt = -1865755971;
            string text = "";
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard champion = f.CreateIn(Champion, me, GameZoneName.CreatureBoard, 0);
                ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                int start = f.Avatar(1 - me).CurrentHealth;
                try { f.Play(bolt, champion, me); } catch (Exception e) { text = "(" + e.GetType().Name + ") "; }
                text += "firebolt " + (start - f.Avatar(1 - me).CurrentHealth);
            }
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard champion = f.CreateIn(Champion, me, GameZoneName.CreatureBoard, 0);
                ServerCard crab = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0);
                f.EndTurn(); f.EndTurn(); f.Refresh(me);
                int start = f.Avatar(1 - me).CurrentHealth, power = crab.QueryAttribute(AttributeType.Attack).Value;
                try { f.Attack(champion, crab, me); } catch (Exception e) { text += " (" + e.GetType().Name + ": " + e.Message + ")"; }
                text += " fight " + (start - f.Avatar(1 - me).CurrentHealth) + (power != 2 ? " (crab power " + power + ")" : "");
            }
            return text;
        }

        private static string CaiusGuess(GameConfiguration config)
        {
            const int Caius = -462749801;
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard caius = f.Create(Caius, me, GameZoneName.Hand), crab = f.Create(Mudcrab, me, GameZoneName.Hand);
                for (int i = 0; i < 3; i++) { f.Create(Mudcrab, 1 - me, GameZoneName.Hand); f.Create(Leviathan, 1 - me, GameZoneName.Deck); }
                f.Mana(me, 30); f.Refresh(me);
                int power = crab.QueryAttribute(AttributeType.Attack).Value;
                CardCommandList before = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = before.ListUid, ActorCardNetUid = caius.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 };
                if (!CommandRestoration.ValidateDecision(d, before, s.CardCatalog, s.Players[me])) return "Caius refused";
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                int windows = 0, last = before.ListUid; bool answered = false, settled = false;
                for (int tick = 0; tick < 800 && !settled; tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    TurnState t = s._turnStateStack.Peek();
                    if (t.CurrentCommandItem != null && t.CurrentCommandItem.CommandList != null && t.CurrentSequence == null && t.CurrentCommandItem.CommandList.ListUid != last)
                    {
                        Decision choice = OfflineConsumeChoices.Choose(t.CurrentCommandItem.CommandList);
                        if (choice != null)
                        {
                            last = t.CurrentCommandItem.CommandList.ListUid; windows++;
                            if (!answered) { answered = true; s.PlayerServiceClients[t.ActivePlayerIndex]._decisionMessages.Enqueue(choice); }
                            continue;
                        }
                    }
                    settled = tick > 30 && answered && OriginalTargetedSummonTests.Ready(s);
                }
                return "windows " + windows + (answered ? " answered" : " unanswered") + (settled ? " settled" : " not settled") + ", hand creature +" + (crab.QueryAttribute(AttributeType.Attack).Value - power)
                    + ", Caius in " + caius.CurrentGameZoneName;
            }
        }

        private static string TowerBetray(GameConfiguration config)
        {
            const int Tower = -1793472012, Firebolt = -1865755971;
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                f.CreateIn(Tower, me, GameZoneName.SupportBoard, 0);
                f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                ServerCard foe = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                CardCommandList before = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = before.ListUid, ActorCardNetUid = bolt.NetUid.Id, TargetCardNetUid = foe.NetUid.Id };
                if (!CommandRestoration.ValidateDecision(d, before, s.CardCatalog, s.Players[me])) return "Firebolt refused";
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                for (int tick = 0; tick < 500; tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    TurnState t = s._turnStateStack.Peek();
                    if (t.CurrentCommandItem == null || t.CurrentCommandItem.CommandList == null || t.CurrentCommandItem.CommandList.ListUid == before.ListUid || t.CurrentSequence != null) continue;
                    foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands)
                        if ((c.ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0) return "offered";
                    if (OriginalTargetedSummonTests.Ready(s)) return "no offer (Firebolt in " + bolt.CurrentGameZoneName + ")";
                }
                return "did not settle";
            }
        }

        private static string AbnurHeralds(GameConfiguration config)
        {
            const int Captain = 1322155544, Abnur = -1828217923;
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                f.CreateIn(Captain, me, GameZoneName.CreatureBoard, 0);
                ServerCard a1 = f.Create(Abnur, me, GameZoneName.Hand), a2 = f.Create(Abnur, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                Func<int> heralds = delegate { return s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return x.GetCardName() == "Northpoint Herald"; }, s.Players[me].NetId, GameZoneName.CreatureBoard).Count; };
                string text = "heralds ";
                try
                {
                    f.PlayCreatureLane(a1, 1, me); f.Until(delegate { f.AnswerTargetPrompt(); return OriginalTargetedSummonTests.Ready(s); });
                    text += heralds();
                    f.Refresh(me);
                    f.PlayCreatureLane(a2, 1, me); f.Until(delegate { f.AnswerTargetPrompt(); return OriginalTargetedSummonTests.Ready(s); });
                    text += " then " + heralds();
                }
                catch (Exception e) { text += " (" + e.GetType().Name + ": " + e.Message + ")"; }
                return text;
            }
        }

        private static string ZooPlay(GameConfiguration config, bool fix)
        {
            const int CamlornHero = -554006585, Camel = -1693406656;
            bool saved = StoryLaneRules.ZooAnimalSummons; StoryLaneRules.ZooAnimalSummons = fix;
            int[] pool = null;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    StoryLaneRules.Install(config.LaneTriggers, config);
                    pool = StoryLaneRules.SwapZooAnimals(new int[] { Camel });
                    ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(s, s._turnStateStack.Peek());
                    foreach (PlayerState p in s.Players)
                        PlayerActions.ChangeLaneType.StaticExecute(gs.Log, s.CardCatalog, p, s.CardCatalog.QueryCreatureBoardLaneType(p.NetId, 0), CardLaneType.Zoo);
                    ServerCard hero = f.Create(CamlornHero, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    Func<GameZoneName, int> count = delegate(GameZoneName z) { return s.CardCatalog.FindCardCount(z, s.Players[me].NetId); };
                    int foe = f.Avatar(1 - me).CurrentHealth, hand = count(GameZoneName.Hand) - 1, deck = count(GameZoneName.Deck), discard = count(GameZoneName.Cemetery);
                    f.Play(hero, null, me);
                    f.Until(delegate { f.AnswerTargetPrompt(); return OriginalTargetedSummonTests.Ready(s); });
                    bool animal = hero.CurrentGameZoneName != GameZoneName.CreatureBoard
                        && s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return x.CardId == Camel; }, s.Players[me].NetId, GameZoneName.CreatureBoard).Count == 1;
                    Func<int, string> signed = delegate(int n) { return (n >= 0 ? "+" : "") + n; };
                    return (animal ? "animal" : "unchanged, hero in " + hero.CurrentGameZoneName) + " foe=" + (foe - f.Avatar(1 - me).CurrentHealth)
                        + " hand=" + signed(count(GameZoneName.Hand) - hand) + " deck=" + signed(count(GameZoneName.Deck) - deck) + " discard=" + signed(count(GameZoneName.Cemetery) - discard);
                }
            }
            finally { StoryLaneRules.ZooAnimalSummons = saved; if (pool != null) StoryLaneRules.SwapZooAnimals(pool); }
        }

        private static int DarkRiftAtronachs(GameConfiguration config, bool fix)
        {
            const int DarkRift = -644848433, StormAtronach = -419298251;
            bool saved = DecisionRestoration.AfterUseWaits; DecisionRestoration.AfterUseWaits = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard rift = f.Create(DarkRift, me, GameZoneName.SupportBoard);
                    f.EndTurn(); f.EndTurn(); f.Mana(me, 20); f.Refresh(me);
                    for (int n = 0; n < 5; n++)
                    {
                        CardCommandState c = OriginalTargetedSummonTests.Command(s._turnStateStack.Peek().CurrentCommandItem.CommandList, rift);
                        if (c == null || (c.ValidCardCommandMask & (int)CardCommand.ActiveAbility) == 0)
                        {
                            if (n == 4 && !fix) break;   // old shape may already have lost it
                            throw new InvalidOperationException("Dark Rift cannot be activated (use " + (n + 1) + ").");
                        }
                        f.Activate(rift, null, me);
                        f.EndTurn(); f.EndTurn(); f.Mana(me, 20); f.Refresh(me);
                    }
                    Require(!fix || rift.CurrentGameZoneType != GameZoneType.Board, "Dark Rift is still in play after five uses.");
                    return s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return x.CardId == StormAtronach; }, s.Players[me].NetId, GameZoneName.CreatureBoard).Count;
                }
            }
            finally { DecisionRestoration.AfterUseWaits = saved; }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
