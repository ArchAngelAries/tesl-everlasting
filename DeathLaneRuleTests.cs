using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-42: the Graveyard, Reanimation and Inner Fire lanes react to a creature dying in that lane. Each case is a real death
    // (DecisionRestoration.DiscardCards, the engine's own death path), in each lane, with only one lane of the special type.
    public static class DeathLaneRuleTests
    {
        private const int Mudcrab = 620729069;
        private const int WindyScenario = 1569860756; // TFH_Act2_Chapter9, only used to install the story lane rules
        private static readonly CardLaneType[] Types = { CardLaneType.Graveyard, CardLaneType.Reanimation, CardLaneType.Inner_Fire };

        public static void Run(GameConfiguration config, string directory, Action<string, Action> test)
        {
            foreach (CardLaneType t in Types)
                foreach (int s in new int[] { 0, 1 })
                    foreach (int d in new int[] { 0, 1 })
                    {
                        CardLaneType type = t; int special = s, dies = d;
                        test("death-lane-rule-" + type.ToString().ToLowerInvariant() + "-special-lane" + special + "-death-lane" + dies, delegate { Death(config, type, special, dies); });
                    }
            test("death-lane-rule-scenarios", delegate { Scenarios(config, Path.Combine(directory, "death-lane-scenarios.tsv")); });
        }

        private static void Death(GameConfiguration config, CardLaneType type, int special, int dies)
        {
            using (StoryScenarioRules.Prepare(config, WindyScenario))
            {
                StoryLaneRules.ResetMatch();
                EngineTests.Fixture f = new EngineTests.Fixture(config);
                string lanes = f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 0) + "/" + f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 1);
                foreach (PlayerState p in f.Players)
                    PlayerActions.ChangeLaneType.StaticExecute(f.State.Log, f.Catalog, p, f.Catalog.QueryCreatureBoardLaneType(p.NetId, special), type);
                Require(f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, special) == type && f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 1 - special) != type,
                    "Fixture: the lanes were " + lanes + " and are now " + f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 0) + "/" + f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 1));
                ServerCard crab = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, dies, f.One);
                int hand = Cards(f, GameZoneName.Hand, -1);
                DecisionRestoration.DiscardCards(f.State, new List<ServerCard> { crab }, -1, false);
                f.DrainTriggers();
                Require(crab.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: the creature did not die.");
                int expected = special == dies ? 1 : 0;
                int here = Cards(f, GameZoneName.CreatureBoard, special), other = Cards(f, GameZoneName.CreatureBoard, 1 - special), drawn = Cards(f, GameZoneName.Hand, -1) - hand;
                string state = "special lane " + special + ", death in lane " + dies + ": creatures in the special lane " + here + ", in the other " + other + ", cards added to the hand " + drawn;
                UnityEngine.Debug.Log("OFFLINE DEATH LANE: " + type + ", " + state);
                bool ok = type == CardLaneType.Inner_Fire ? drawn == expected && here + other == 0 : here == expected && other == 0 && drawn == 0;
                Require(ok, (expected == 1 ? "The lane did not react to its own death: " : "The lane reacted to a death in the other lane: ") + state);
            }
        }

        private static int Cards(EngineTests.Fixture f, GameZoneName zone, int lane)
        { return f.Catalog.GatherCardsInZone(delegate(ServerCard c) { return lane < 0 || c.CurrentLaneIndex == lane; }, f.One.NetId, zone).Count; }

        // Installed scenarios whose creature lanes start as one of the three types, and the lane order in each.
        private static void Scenarios(GameConfiguration config, string path)
        {
            StringBuilder rows = new StringBuilder("scenario\tid\tzone\tlanes\n"); int found = 0;
            foreach (Scenario s in config.Scenarios)
            {
                if (s == null || s.GameZoneOverrides == null) continue;
                foreach (GameZoneOverrideList list in s.GameZoneOverrides)
                    foreach (GameZoneOverride zone in list.ZoneList)
                    {
                        List<string> names = new List<string>(); bool match = false;
                        foreach (LaneOverride lane in zone.LaneOverrides)
                        {
                            SizedCardLane sized = lane.Lane as SizedCardLane;
                            if (sized == null) continue;
                            names.Add(sized.LaneType.ToString());
                            if (Array.IndexOf(Types, sized.LaneType) >= 0) match = true;
                        }
                        if (!match) continue;
                        found++;
                        rows.Append(s.ResourceId.UniqueName).Append('\t').Append(s.ResourceId.Id).Append('\t').Append(zone.ZoneToOverride).Append('\t').Append(string.Join("/", names.ToArray())).Append('\n');
                    }
            }
            File.WriteAllText(path, rows.ToString());
            UnityEngine.Debug.Log("OFFLINE DEATH LANE: " + found + " scenario zones use these lanes");
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
