using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using BepInEx;
using CcgRpc;
using HarmonyLib;
using Pixelplacement;
using SparkleServices;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    /// <summary>
    /// Home network play: two people on the same local network duel through the game's own friends list. Off unless the player
    /// turns it on ([LAN] Enabled in BepInEx/config/local.tesl.offline.cfg): it listens on the network and shows this
    /// player's name to it. The challenger's game runs the match server (OfflineLanMatch), without cheats: the F10 match cheats
    /// need OfflineNativeMatch.CurrentSimulation, which a duel never sets.
    /// </summary>
    public class OfflineLan : MonoBehaviour
    {
        public static OfflineLan Instance { get; private set; }   // null while home network play is off

        private class Pending
        {
            public string RequestId;
            public string Friend;
            public string Deck;
        }

        private static string hostAddress; // the one remote PC this game may join, while a match with it is on

        private readonly Queue<Action> mainThread = new Queue<Action>();
        private OfflineLanNetwork network;
        private volatile string myState = "";
        private float announceAt;
        private string shownFriends = "";
        private Pending pending;     // my own challenge or answer, waiting for the match
        private string challengedBy; // the friend whose challenge is open
        private bool inMatch;
        private float hostedAt;

        public static void Install(Harmony harmony, BaseUnityPlugin host, OfflineLocalServices services)
        {
            bool enabled = host.Config.Bind("LAN", "Enabled", false,
                "Play against a friend on the same home network. Both PCs need this on, and the same version and mods.").Value;
            string friendIp = host.Config.Bind("LAN", "FriendIp", "",
                "Only if your friend does not show up by themselves: the IP address of their PC, for example 192.168.1.20.").Value;
            if (!enabled) return;
            OfflineLanNetwork network;
            try { network = new OfflineLanNetwork(friendIp); }
            catch (System.Net.Sockets.SocketException e)
            {
                Debug.LogError("OFFLINE LAN: home network play is off, the network could not be opened: " + e.Message);
                return;
            }
            Application.runInBackground = true; // the host's game is the server; it must not pause behind another window
            OfflineLan lan = host.gameObject.AddComponent<OfflineLan>();
            lan.network = network;
            network.Received = (message, address) => lan.OnMain(() => lan.OnMessage(message, address));
            services.Register("beamsocial/v3/friends", (m, p, body) => lan.FriendsList());
            services.Register("beampresence/v1/presence", (m, p, body) =>
            {
                lan.myState = JsonUtility.FromJson<Presence.PostPresenceBody>(body).custom_data ?? "";
                return OfflineLocalServices.PresenceOk;
            });
            services.Register("matching/respondchallenge", (m, p, body) =>
            {
                var answer = JsonUtility.FromJson<Matching.ClientChallengeRequest>(body);
                lan.OnMain(() => lan.Answer(answer));
                return Result(ResultCode.Ok);
            });
            harmony.Patch(AccessTools.Method(typeof(GameNetworkManager), "AttemptConnection"), new HarmonyMethod(typeof(OfflineLan), "NoReconnectAfterResult"), null, null, null, null);
            Instance = lan;
            Debug.Log("OFFLINE LAN: ready on port " + network.Port + ".");
        }

        /// <summary>The one remote PC a match connection may go to: the friend whose challenge was accepted, while that match is on.</summary>
        public static bool IsFriend(string host)
        {
            return hostAddress != null && host == hostAddress;
        }

        /// <summary>The player started or cancelled something else (OfflineNativeMatch).</summary>
        internal void Forget()
        {
            OnMain(() => pending = null);
        }

        // Not OnApplicationQuit: that also runs when the player then cancels the quit.
        private void OnDestroy()
        {
            network.Close();
        }

        private void Update()
        {
            if (Time.realtimeSinceStartup >= announceAt)
            {
                announceAt = Time.realtimeSinceStartup + 1f;
                network.Announcement = OfflineLanNetwork.Encode(network.Id, EverlastingHost.PlayerName, Build(), network.Port, myState);
                RefreshFriends();
            }
            while (true)
            {
                Action action;
                lock (mainThread)
                {
                    if (mainThread.Count == 0) break;
                    action = mainThread.Dequeue();
                }
                try { action(); }
                catch (Exception e) { Debug.LogError("OFFLINE LAN: " + e); }
            }
            if (inMatch) WatchMatch();
        }

        /// <summary>With its friends panel closed the game asks only every 80 seconds; ask at once when somebody comes or goes.</summary>
        private void RefreshFriends()
        {
            string now = "";
            foreach (LanPeer peer in network.Online()) now += peer.Id;
            ServicesManager services = Singleton<ServicesManager>.Instance;
            if (now == shownFriends || services == null || !services.IsReady()) return;
            shownFriends = now;
            services.Friends.GetFriends();
        }

        // ---- the game's web requests (these run on the local services thread)

        private string FriendsList()
        {
            var list = new Friends.FriendsResponse
            {
                code = 200,
                response = new Friends.FriendsResponse.Response { friend_list = new List<Friends.FriendsResponse.Response.Item>() }
            };
            foreach (LanPeer peer in network.Online()) list.response.friend_list.Add(Entry(peer));
            list.response.total_count = list.response.friend_list.Count;
            return JsonUtility.ToJson(list);
        }

        private Friends.FriendsResponse.Response.Item Entry(LanPeer peer)
        {
            bool same = peer.Build == build;
            return new Friends.FriendsResponse.Response.Item
            {
                buid = peer.Id,
                username = same ? peer.Name : peer.Name + " (different version or mods)",
                presence = new Friends.FriendsResponse.Response.Item.Presence
                {
                    status_info = new List<Friends.FriendsResponse.Response.Item.Presence.StatusInfo>
                    {
                        new Friends.FriendsResponse.Response.Item.Presence.StatusInfo
                        {
                            product_id = BNETAuthUtilities.ProductId_,
                            custom_data = same ? peer.State : "" // empty shows as offline, so no challenge button
                        }
                    }
                }
            };
        }

        internal string Challenge(Matching.ClientMatchRequest request)
        {
            LanPeer friend = network.Find(request.friendBuid);
            if (friend == null || friend.Build != build) return Result(ResultCode.ChallengeFriendInMatch);
            OnMain(() => Begin(request, friend));
            return JsonUtility.ToJson(new Matching.ClientMatchRequestResult
            {
                resultCode = ResultCode.Ok,
                requestId = request.requestId,
                poolName = "lan",
                estimatedWaitSeconds = 1,
                refreshPeriodSeconds = 3600 // the match is pushed when both are ready; nothing to poll
            });
        }

        private static string Result(ResultCode code)
        {
            return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = code });
        }

        // ---- the challenge (main thread)

        /// <summary>I picked a deck: either I challenge this friend, or I answer their challenge.</summary>
        private void Begin(Matching.ClientMatchRequest request, LanPeer friend)
        {
            string deck;
            try { deck = OfflineLanMatch.DescribeMe(request.deckId); }
            catch (Exception e)
            {
                Debug.LogError("OFFLINE LAN: " + e);
                Send(friend, new LanMessage { type = "cancel" }, null);
                Notify(friend.Id, "busy");
                return;
            }
            pending = new Pending { RequestId = request.requestId, Friend = friend.Id, Deck = deck };
            LanMessage message = challengedBy == friend.Id
                ? new LanMessage { type = "join", requestId = request.requestId, deck = deck }
                : new LanMessage { type = "request" };
            Send(friend, message, sent => { if (!sent) Fail(friend.Id); });
        }

        /// <summary>I answered or withdrew a challenge in the game's own windows.</summary>
        private void Answer(Matching.ClientChallengeRequest answer)
        {
            if (answer.type != "accept")
            {
                if (challengedBy == answer.friendBuid) challengedBy = null;
                if (pending != null && pending.Friend == answer.friendBuid) pending = null;
            }
            LanPeer friend = network.Find(answer.friendBuid);
            if (friend != null) Send(friend, new LanMessage { type = answer.type }, null);
        }

        private void OnMessage(LanMessage message, IPAddress address)
        {
            LanPeer friend = network.Find(message.from);
            if (friend == null) return;
            bool waiting = pending != null && pending.Friend == friend.Id;
            Debug.Log("OFFLINE LAN: '" + message.type + "' from " + friend.Name + ".");
            switch (message.type)
            {
                case "request":
                    // The game answers "busy" to anyone who is not in its list yet.
                    List<Friends.FriendsResponse.Response.Item> known = Singleton<ServicesManager>.Instance.Friends.List;
                    if (!known.Exists(f => f.buid == friend.Id)) known.Add(Entry(friend));
                    challengedBy = friend.Id;
                    Notify(friend.Id, message.type);
                    break;
                case "accept":
                    if (waiting) Notify(friend.Id, message.type);
                    break;
                case "decline":
                case "busy":
                case "locked":
                case "cancel":
                    if (challengedBy == friend.Id) challengedBy = null;
                    if (waiting) pending = null;
                    Notify(friend.Id, message.type);
                    break;
                case "join":
                    if (waiting && challengedBy != friend.Id) Host(friend, message);
                    else Send(friend, new LanMessage { type = "cancel" }, null);
                    break;
                case "ready":
                    if (waiting && challengedBy == friend.Id) Join(friend, message, address);
                    break;
            }
        }

        private void Host(LanPeer friend, LanMessage join)
        {
            string mine = pending.RequestId;
            Matching.MatchReady[] ready;
            try
            {
                new Guid(join.requestId); // the match server only takes GUIDs
                ready = OfflineLanMatch.Host(
                    new[] { OfflineLanMatch.ReadFriend(pending.Deck, OfflineLanNetwork.CleanName(EverlastingHost.PlayerName)), OfflineLanMatch.ReadFriend(join.deck, friend.Name) },
                    new[] { mine, join.requestId },
                    new[] { friend.Id, network.Id });
            }
            catch (Exception e)
            {
                Debug.LogError("OFFLINE LAN: " + e);
                Send(friend, new LanMessage { type = "cancel" }, null);
                Fail(friend.Id);
                return;
            }
            pending = null;
            hostedAt = Time.realtimeSinceStartup;
            Debug.Log("OFFLINE LAN: Hosting a match against " + friend.Name + " on port " + ready[1].port + ".");
            var message = new LanMessage { type = "ready", requestId = join.requestId, key = ready[1].encryptionKeyBase64, matchId = ready[1].matchId, port = ready[1].port };
            Send(friend, message, sent =>
            {
                if (sent) StartCoroutine(Enter(ready[0]));
                else Fail(friend.Id); // the game then cancels, and OfflineNativeMatch.Cancel stops the unused server
            });
        }

        private void Join(LanPeer friend, LanMessage ready, IPAddress address)
        {
            OfflineLanMatch.PrepareRules();
            hostAddress = address.ToString();
            hostedAt = 0f;
            Debug.Log("OFFLINE LAN: Joining " + friend.Name + " at " + hostAddress + ":" + ready.port + ".");
            StartCoroutine(Enter(new Matching.MatchReady
            {
                requestId = pending.RequestId,
                encryptionKeyBase64 = ready.key,
                ip = hostAddress,
                port = ready.port,
                matchId = ready.matchId,
                spectatorId = string.Empty,
                opponentAvatarName = string.Empty
            }));
            pending = null;
            challengedBy = null;
        }

        /// <summary>Hands the match to the game, once the game has handled the answer to its own request.</summary>
        private IEnumerator Enter(Matching.MatchReady ready)
        {
            Matching matching = Singleton<ServicesManager>.Instance.Matching;
            var request = AccessTools.Field(typeof(Matching), "_addRequest");
            float giveUp = Time.realtimeSinceStartup + 30f;
            while (request.GetValue(matching) != null && Time.realtimeSinceStartup < giveUp) yield return null;
            PubSub.CreatePushNotification("matchready", JsonUtility.ToJson(ready));
            inMatch = !GameNetworkManager.Instance.IsOutsideOfMatch();
            if (!inMatch)
            {
                hostAddress = null;
                OfflineLanMatch.ReleaseRules();
                Debug.LogWarning("OFFLINE LAN: The game did not take the match; it was probably cancelled.");
            }
            Singleton<ServicesManager>.Instance.Rewards.SetCurrentMatchIdForRewards(null); // duels give no rewards, so don't wait for any
        }

        private void WatchMatch()
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            if (game.IsOutsideOfMatch())
            {
                inMatch = false;
                hostAddress = null;
                OfflineLanMatch.ReleaseRules();
                Debug.Log("OFFLINE LAN: Match over.");
                return;
            }
            if (hostedAt == 0f || Time.realtimeSinceStartup < hostedAt + 60f) return;
            hostedAt = 0f;
            object simulation = AccessTools.Field(typeof(GameNetworkManager), "_embeddedMatchServer").GetValue(game);
            if (simulation == null) return;
            var state = (GameState)AccessTools.Field(typeof(Simulation), "_gameState").GetValue(simulation);
            if (state.GamePhase == GamePhase.GatherPlayers) // the friend never connected: show the game's own "no opponent" message
                AccessTools.Field(typeof(GameNetworkManager), "_rejectReason").SetValue(game, RejectReason.RejectNoOpponent);
        }

        private void Fail(string friend)
        {
            pending = null;
            if (challengedBy == friend) challengedBy = null;
            Notify(friend, "busy");
        }

        /// <summary>Feeds the game's own challenge windows, as the original server did.</summary>
        private static void Notify(string friend, string type)
        {
            PubSub.CreatePushNotification("challenge", JsonUtility.ToJson(new FriendsWin.ChallengeMessage { buid = friend, type = type }));
        }

        private void Send(LanPeer friend, LanMessage message, Action<bool> done)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool sent = network.Send(friend, message);
                if (done != null) OnMain(() => done(sent));
            });
        }

        private void OnMain(Action action)
        {
            lock (mainThread) mainThread.Enqueue(action);
        }

        // ---- both players need the same rules

        private volatile string build = "";

        private string Build()
        {
            var text = new StringBuilder(typeof(OfflineLan).Module.ModuleVersionId.ToString());
            foreach (EverlastingHost.ModInfo mod in EverlastingHost.Mods()) text.Append('/').Append(mod.Id);
            return build = text.ToString();
        }

        /// <summary>When the host leaves the result screen the server is gone; the guest must not report a lost connection.</summary>
        public static bool NoReconnectAfterResult()
        {
            return hostAddress == null || Singleton<SettingsManager>.Instance.GameCompletionType == SettingsData.EndGameType.None;
        }
    }
}
