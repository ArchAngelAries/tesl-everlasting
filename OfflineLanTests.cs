using System;
using System.Net;

namespace OfflineEngine
{
    public static class OfflineLanTests
    {
        public static void Run(Action<string, Action> test)
        {
            test("lan-only-private-addresses", delegate {
                foreach (string ip in new string[] { "10.0.0.5", "127.0.0.1", "172.16.0.1", "172.31.255.1", "192.168.1.20", "169.254.3.4" })
                    Require(OfflineLanNetwork.IsLocalNetwork(IPAddress.Parse(ip)), ip + " was refused.");
                foreach (string ip in new string[] { "8.8.8.8", "172.15.0.1", "172.32.0.1", "192.169.1.1", "11.0.0.1", "::1" })
                    Require(!OfflineLanNetwork.IsLocalNetwork(IPAddress.Parse(ip)), ip + " was accepted.");
            });
            test("lan-names-cannot-carry-markup", delegate {
                Require(OfflineLanNetwork.CleanName("<b>Ann</b>\n") == "bAnn/b", "Markup or a control character stayed.");
                Require(OfflineLanNetwork.CleanName(null) == "Player" && OfflineLanNetwork.CleanName("<>") == "Player", "An empty name stayed empty.");
                Require(OfflineLanNetwork.CleanName(new string('a', 100)).Length == 32, "A long name was not cut.");
            });
            test("lan-no-remote-match-without-a-challenge", delegate {
                Require(!OfflineLan.IsFriend("192.168.1.20") && !OfflineLan.IsFriend(null), "A remote match is allowed without an accepted challenge.");
            });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
