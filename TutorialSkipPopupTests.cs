using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-23 part 2: who is offered the first-start choice. Every existing test profile in fixtures/ that has any progress
    // is never offered it; a brand-new profile is. (The popup itself, its buttons and Escape are shown in hidden frames.)
    public static class TutorialSkipPopupTests
    {
        public static void Run(Action<string, Action> test, string output)
        {
            test("tutorial-skip-choice-offered", delegate {
                Require(OfflineTutorialSkipPopup.Offered(new OfflinePlayerStateData()), "A brand-new profile was not offered the choice.");
                string fixtures = Path.Combine(OfflinePaths.EngineRoot(), "fixtures");
                string[] files = Directory.GetFiles(fixtures, "*player-state*.json");
                Require(files.Length >= 40, "Expected the engine's test profiles in " + fixtures + ", found " + files.Length);
                List<string> offered = new List<string>();
                foreach (string file in files)
                {
                    OfflinePlayerStateData d = JsonUtility.FromJson<OfflinePlayerStateData>(File.ReadAllText(file));
                    if (d != null && OfflineTutorialSkipPopup.Offered(d)) offered.Add(Path.GetFileName(file));
                }
                // The one test profile with no progress at all is the new player's.
                Require(offered.Count == 1 && offered[0] == "native-new-player-player-state.json",
                    "Offered to: " + string.Join(", ", offered.ToArray()) + " (of " + files.Length + ")");
            });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
