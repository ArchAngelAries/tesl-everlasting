using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace OfflineEngine
{
    // The rules file that ships with the engine (data/compiled-card-specs.json): 12 cards whose original rules our engine
    // can't fully run. A player's install, a development checkout and the engine tests all read this one file and check it
    // the same way. A copy anywhere else (exports, logs, .offline-user-data) is never read. If the file is missing or isn't
    // this exact file, no rules load and no match starts.
    // To change the file, update Sha256 too. Keep its line endings (.gitattributes).
    public static class OfflineRulesFile
    {
        public const string FileName = "compiled-card-specs.json";
        public const string Sha256 = "1295f669b01c3371afdf2e7e9ba20d97aa106a0d1549339df0faffb2d54f1883";

        public static string Location { get { return OfflinePaths.Data(FileName); } }
        // Why the last Load failed, or null. Shown to the player by ShowProblem.
        public static string Problem { get; private set; }
        private static bool showing;

        public static string Load()
        {
            Problem = null;
            try { return Read(Location); }
            catch (Exception ex) { Problem = ex.Message; throw; }
        }

        // The text of the file, after checking every byte of it.
        public static string Read(string path)
        {
            if (!File.Exists(path)) throw new InvalidOperationException("Rules file missing: " + path + ". Install TESL: Everlasting again.");
            byte[] bytes = File.ReadAllBytes(path);
            string hash = Hash(bytes);
            if (hash != Sha256)
                throw new InvalidOperationException("Rules file damaged or from another version: " + path + " (SHA-256 " + hash + ", expected " + Sha256 + "). Install TESL: Everlasting again.");
            return new UTF8Encoding(false, true).GetString(bytes);
        }

        public static string Hash(byte[] bytes)
        {
            using (SHA256Managed sha = new SHA256Managed())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        // Tells the player, in the game's own popup, once the main menu is open and no other popup is.
        public static IEnumerator ShowProblem()
        {
            if (Problem == null || showing) yield break;
            showing = true;
            while (true)
            {
                yield return new WaitForSeconds(1f);
                WinManager windows = Pixelplacement.Singleton<WinManager>.Instance;
                SPTESL.MainMenu menu = UnityEngine.Object.FindObjectOfType<SPTESL.MainMenu>();
                if (windows == null || menu == null || !menu.gameObject.activeInHierarchy || windows.PopupCount > 0) continue;
                UIPopupWindow popup = windows.Popup;
                popup.Show("PROBLEM WITH A GAME FILE", "",
                    "Matches can't start because a TESL: Everlasting file is missing or damaged:\n\ndata/" + FileName
                    + "\n\nClose the game, install TESL: Everlasting again, then start the game.",
                    (string)null, "OK", "", false, false, delegate { }, delegate { }, delegate { showing = false; });
                Debug.Log("OFFLINE RULES FILE: told the player. " + Problem);
                yield break;
            }
        }
    }
}
