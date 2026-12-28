using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using CcgRpc;
using Google.Protobuf;
using HarmonyLib;
using SparkleServices;
using SPTESL;

namespace OfflineEngine
{
    /// <summary>Starts the game's own match server with two human seats. Everything here runs on Unity's main thread.</summary>
    public static class OfflineLanMatch
    {
        private const int BaseAvatar = OrdinaryMatchRules.BaseAvatarId;

        /// <summary>The same rules setup as a practice match. The guest needs it too: its client reads the same tables.</summary>
        public static void PrepareRules()
        {
            OfflineNativeMatch.PrepareEngine();
            ReleaseRules();
            OfflineModes.Begin(null);
            OfflineNativeMatch.scope = OrdinaryMatchRules.Prepare(GameManager.Instance.Config);
        }

        public static void ReleaseRules()
        {
            if (OfflineNativeMatch.scope != null) OfflineNativeMatch.scope.Dispose();
            OfflineNativeMatch.scope = null;
        }

        /// <summary>This player's name, deck and cosmetics, as the match server wants them.</summary>
        public static string DescribeMe(long deckId)
        {
            OfflineNativeMatch.PrepareEngine();
            GameConfiguration config = GameManager.Instance.Config;
            var deck = OfflineNativeMatch.PlayerDeck(deckId);
            if (deck == null) throw new InvalidOperationException("The chosen deck is empty.");
            var me = OfflineNativeMatch.Describe(config, DefaultScenario(config), PlayerType.Normal, deck, false);
            me.Premium.Clear();
            me.Premium.AddRange(OfflineNativeMatch.PremiumFlags(me.Deck, deck));
            CheckDeck(me);
            return Convert.ToBase64String(me.ToByteArray());
        }

        public static PlayerDescription ReadFriend(string base64, string name)
        {
            PlayerDescription friend = PlayerDescription.Parser.ParseFrom(Convert.FromBase64String(base64));
            CheckDeck(friend);
            friend.PlayerName = name;
            return friend;
        }

        private static void CheckDeck(PlayerDescription player)
        {
            if (player.AvatarCardId != BaseAvatar || player.Deck.Count < 50 || player.Deck.Count > 100)
                throw new InvalidOperationException("Deck not allowed: " + player.Deck.Count + " cards.");
            foreach (int card in player.Deck)
                if (GameManager.Instance.Config.FindCardById(card) == null)
                    throw new InvalidOperationException("Unknown card in deck: " + card);
        }

        /// <summary>Starts the server; [0] is what the host connects with, [1] the guest. The guest fills in the host's address.</summary>
        public static Matching.MatchReady[] Host(PlayerDescription[] players, string[] requestIds, string[] opponentIds)
        {
            GameNetworkManager network = GameNetworkManager.Instance;
            if (!network.IsOutsideOfMatch()) throw new InvalidOperationException("Already in a match.");
            PrepareRules();
            var info = new MatchConfiguration.StartInfo
            {
                RandomNumberGenerator = new RandomIntegerGenerator(DateTime.UtcNow.GetHashCode()),
                ScenarioId = DefaultScenario(GameManager.Instance.Config).ResourceId.Id,
                MatchMode = MatchMode.PracticeBattle,
                MatchType = MatchType.Challenge
            };
            var ready = new Matching.MatchReady[2];
            string matchId = Guid.NewGuid().ToString("N");
            for (int i = 0; i < 2; i++)
            {
                byte[] key = TESLEncryption.GenerateKey();
                info.Users[i] = new MatchConfiguration.User
                {
                    CustomDeck = players[i],
                    Type = PlayerType.Normal,
                    EncryptionKey = key,
                    SecretKey = requestIds[i],
                    SpectatorKey = string.Empty,
                    Rank = 12,
                    AllowTP = false, // no cheat requests in a match between people
                    RetryInfo = new RetryInfo
                    {
                        MatchMode = (int)Matching.IMatchMode.PracticeBattle,
                        MatchType = (int)Matching.IMatchType.Challenge,
                        FriendBuid = opponentIds[i]
                    }
                };
                info.MatchStats.Add(new List<int>(new int[28]));
                ready[i] = new Matching.MatchReady
                {
                    requestId = requestIds[i],
                    encryptionKeyBase64 = Convert.ToBase64String(key),
                    ip = "127.0.0.1",
                    matchId = matchId,
                    spectatorId = string.Empty,
                    opponentAvatarName = string.Empty
                };
            }

            int bound;
            TcpNetworkServer server = OfflineNativeMatch.OpenListener(OfflineNativeMatch.Port, OfflineNativeMatch.PortTries, true, out bound);
            var simulation = new Simulation();
            try
            {
                ready[0].port = ready[1].port = OpenToNetwork(server);
                StoryLaneRules.ResetMatch();
                simulation.SetUseHeartbeats(false);
                simulation.SetDisableAi(false);
                simulation.SetDualSpectateTest(false);
                // shortcut: no turn timer, the offline engine does not end a turn that runs out; add that there first
                simulation.SetUseChallengeTurnTimers(false);
                simulation.Start(server, info);
            }
            catch
            {
                server.Stop();
                throw;
            }
            AccessTools.Field(typeof(GameNetworkManager), "_tcpServer").SetValue(network, server);
            AccessTools.Field(typeof(GameNetworkManager), "_embeddedMatchServer").SetValue(network, simulation);
            return ready;
        }

        /// <summary>Match servers listen on this PC only (OfflineNativeMatch.LoopbackListener); give this one a network listener.</summary>
        private static int OpenToNetwork(TcpNetworkServer server)
        {
            object data = AccessTools.Field(typeof(TcpNetworkServer), "_threadData").GetValue(server);
            System.Reflection.FieldInfo field = AccessTools.Field(data.GetType(), "Listener");
            var old = (TcpListener)field.GetValue(data);
            var open = new TcpListener(IPAddress.Any, 0);
            open.Start();
            field.SetValue(data, open);
            Thread.Sleep(50); // the server thread may still be using the old one
            old.Stop();
            return ((IPEndPoint)open.LocalEndpoint).Port;
        }

        private static Scenario DefaultScenario(GameConfiguration config)
        {
            return config.Scenarios.Find(s => s.ResourceId.Id == OrdinaryMatchRules.DefaultScenarioId);
        }
    }
}
