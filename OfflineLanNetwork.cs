using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace OfflineEngine
{
    [Serializable]
    public class LanBeacon
    {
        public string app;
        public string id;
        public string name;
        public string build;
        public int port;
        public string state;
    }

    [Serializable]
    public class LanMessage
    {
        public string from;
        public string type;
        public string requestId;
        public string deck;
        public string key;
        public string matchId;
        public int port;
    }

    public class LanPeer
    {
        public string Id;
        public string Name;
        public string Build;
        public string State;
        public int Port;
        public IPAddress Address;
        public List<string> Addresses = new List<string>();
        public DateTime Seen;
    }

    /// <summary>Finds other players on the local network (UDP) and carries short messages between them (TCP).</summary>
    public class OfflineLanNetwork
    {
        private const string App = "tesl-lan-1";
        private const int DiscoveryPort = 47350;
        private const int MaxMessage = 65536;

        public readonly string Id = Guid.NewGuid().ToString();
        public readonly int Port;
        public volatile string Announcement;
        public Action<LanMessage, IPAddress> Received;

        private readonly string friendIp;
        private readonly TcpListener listener;
        private readonly UdpClient discovery;
        private readonly Dictionary<string, LanPeer> peers = new Dictionary<string, LanPeer>();
        private volatile bool closed;

        public OfflineLanNetwork(string friendIp)
        {
            this.friendIp = friendIp;
            listener = new TcpListener(IPAddress.Any, 0);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            discovery = new UdpClient();
            discovery.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            discovery.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            Run(AnnounceLoop);
            Run(DiscoverLoop);
            Run(AcceptLoop);
        }

        /// <summary>Ends the threads. The game cannot exit while one of them still waits on a socket.</summary>
        public void Close()
        {
            closed = true;
            listener.Stop();
            discovery.Close();
        }

        public static string Encode(string id, string name, string build, int port, string state)
        {
            return JsonUtility.ToJson(new LanBeacon { app = App, id = id, name = name, build = build, port = port, state = state });
        }

        public List<LanPeer> Online()
        {
            lock (peers)
            {
                var online = new List<LanPeer>();
                foreach (LanPeer p in peers.Values)
                    if (DateTime.UtcNow - p.Seen < TimeSpan.FromSeconds(10)) online.Add(p);
                return online;
            }
        }

        public LanPeer Find(string id)
        {
            return Online().Find(p => p.Id == id);
        }

        /// <summary>True once the other game has taken the message. Blocks for up to a few seconds.</summary>
        public bool Send(LanPeer peer, LanMessage message)
        {
            message.from = Id;
            try
            {
                using (var client = new TcpClient())
                {
                    IAsyncResult connecting = client.BeginConnect(peer.Address, peer.Port, null, null);
                    if (!connecting.AsyncWaitHandle.WaitOne(3000, false)) return false;
                    client.EndConnect(connecting);
                    NetworkStream stream = client.GetStream();
                    stream.ReadTimeout = stream.WriteTimeout = 5000;
                    byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(message) + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                    return stream.ReadByte() == 1;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("OFFLINE LAN: could not send '" + message.type + "' to " + peer.Name + ": " + e.Message);
                return false;
            }
        }

        public static bool IsLocalNetwork(IPAddress address)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = address.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] < 32)
                || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }

        public static string CleanName(string name)
        {
            var clean = new StringBuilder();
            foreach (char c in name ?? "")
                if (!char.IsControl(c) && c != '<' && c != '>' && clean.Length < 32) clean.Append(c);
            return clean.Length == 0 ? "Player" : clean.ToString();
        }

        private static void Run(ThreadStart loop)
        {
            new Thread(loop) { IsBackground = true, Name = "TESL LAN" }.Start();
        }

        private void AnnounceLoop()
        {
            while (!closed)
            {
                string text = Announcement;
                if (text != null)
                {
                    byte[] data = Encoding.UTF8.GetBytes(text);
                    try
                    {
                        // One broadcast per adapter: Windows would otherwise pick a single one, often a virtual adapter.
                        foreach (IPAddress local in Dns.GetHostAddresses(Dns.GetHostName()))
                            if (IsLocalNetwork(local)) SendDatagram(local, IPAddress.Broadcast, data);
                    }
                    catch (Exception e) { Debug.LogWarning("OFFLINE LAN: announce: " + e.Message); }
                    IPAddress friend;
                    if (IPAddress.TryParse(friendIp, out friend) && IsLocalNetwork(friend)) SendDatagram(IPAddress.Any, friend, data);
                    foreach (LanPeer p in Online()) SendDatagram(IPAddress.Any, p.Address, data);
                }
                Thread.Sleep(2000);
            }
        }

        private static void SendDatagram(IPAddress from, IPAddress to, byte[] data)
        {
            try
            {
                using (var client = new UdpClient(new IPEndPoint(from, 0)))
                {
                    client.EnableBroadcast = true;
                    client.Send(data, data.Length, new IPEndPoint(to, DiscoveryPort));
                }
            }
            catch (SocketException) { } // an adapter without a network; the next round tries again
        }

        private void DiscoverLoop()
        {
            while (!closed)
            {
                try
                {
                    var sender = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = discovery.Receive(ref sender);
                    if (data.Length > 4096 || !IsLocalNetwork(sender.Address)) continue;
                    var beacon = JsonUtility.FromJson<LanBeacon>(Encoding.UTF8.GetString(data));
                    if (beacon == null || beacon.app != App || string.IsNullOrEmpty(beacon.id) || beacon.id == Id) continue;
                    lock (peers)
                    {
                        LanPeer peer;
                        if (!peers.TryGetValue(beacon.id, out peer))
                        {
                            peers[beacon.id] = peer = new LanPeer { Id = beacon.id };
                            Debug.Log("OFFLINE LAN: found " + CleanName(beacon.name) + " at " + sender.Address);
                        }
                        peer.Name = CleanName(beacon.name);
                        peer.Build = beacon.build;
                        peer.State = beacon.state;
                        peer.Port = beacon.port;
                        peer.Address = sender.Address;
                        peer.Seen = DateTime.UtcNow;
                        if (!peer.Addresses.Contains(sender.Address.ToString())) peer.Addresses.Add(sender.Address.ToString());
                    }
                }
                catch (Exception e)
                {
                    if (closed) return;
                    Debug.LogWarning("OFFLINE LAN: discovery: " + e.Message);
                    Thread.Sleep(1000);
                }
            }
        }

        private void AcceptLoop()
        {
            while (!closed)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => Read(client));
                }
                catch (Exception e)
                {
                    if (closed) return;
                    Debug.LogWarning("OFFLINE LAN: accept: " + e.Message);
                    Thread.Sleep(1000);
                }
            }
        }

        private void Read(TcpClient client)
        {
            using (client)
            {
                try
                {
                    IPAddress address = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
                    if (!IsLocalNetwork(address)) return;
                    NetworkStream stream = client.GetStream();
                    stream.ReadTimeout = stream.WriteTimeout = 5000;
                    var bytes = new List<byte>();
                    int b;
                    while ((b = stream.ReadByte()) != '\n')
                    {
                        if (b < 0 || bytes.Count >= MaxMessage) return;
                        bytes.Add((byte)b);
                    }
                    var message = JsonUtility.FromJson<LanMessage>(Encoding.UTF8.GetString(bytes.ToArray()));
                    LanPeer peer = message == null ? null : Find(message.from);
                    bool known = peer != null && peer.Addresses.Contains(address.ToString());
                    stream.WriteByte((byte)(known ? 1 : 0));
                    if (known) Received(message, address);
                }
                catch (Exception e) { Debug.LogWarning("OFFLINE LAN: message: " + e.Message); }
            }
        }
    }
}
