using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // The shipped rules file (OfflineRulesFile): exactly 12 cards, read from data/ and nowhere else, and refused if it is
    // missing or changed in any way.
    public static class RulesFileTests
    {
        // The file holds 12 cards; since ENG-59 Staff of Ice (-876842357) and Quicksilver Crossbow (2107660239) run their original
        // rules (prefer-original.tsv), so 10 of them use it.
        private static readonly int[] Twelve = { -2028696251, 1329094148, -433251899, -1476116893, 1655938757,
            -1346805516, -1798266156, 1664227168, -1179285674, -1450677719 };
        // Reconstruction Engine, the three Sweet Rolls and the two ENG-59 items use their original rules
        private static readonly int[] LeftOut = { 1693378422, 1843354014, -163092025, -2068621696, -876842357, 2107660239 };

        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("rules-file-exactly-the-12-cards", delegate {
                List<int> got = new List<int>(OriginalSpecRules.PreparedIds);
                List<string> wrong = new List<string>();
                foreach (int id in Twelve) if (!got.Contains(id)) wrong.Add("not prepared: " + id + " " + OriginalSpecRules.SkipReason(id));
                foreach (int id in got) if (Array.IndexOf(Twelve, id) < 0) wrong.Add("extra: " + id);
                Require(wrong.Count == 0 && got.Count == 10, got.Count + " cards use the rules file. " + string.Join("; ", wrong.ToArray()));
                // the rule report shows which rules each card really got
                Dictionary<int, string> report = new Dictionary<int, string>();
                foreach (string line in File.ReadAllLines(Path.Combine(output, "rule-import-results.tsv")))
                {
                    string[] f = line.Split('\t'); int id;
                    if (f.Length > 2 && int.TryParse(f[0], out id)) report[id] = report.ContainsKey(id) ? report[id] + "," + f[2] : f[2];
                }
                foreach (int id in Twelve) Require(report.ContainsKey(id) && report[id].Contains("reconstructed-spec-compiled"), "Rule report: " + id + " " + (report.ContainsKey(id) ? report[id] : "absent"));
                foreach (int id in LeftOut) Require(report.ContainsKey(id) && report[id].Contains("original-graph") && !report[id].Contains("reconstructed"), "Rule report: " + id + " " + (report.ContainsKey(id) ? report[id] : "absent"));
                int compiled = 0;
                foreach (string kind in report.Values) if (kind.Contains("reconstructed-spec-compiled")) compiled++;
                Require(compiled == 10, compiled + " cards are spec-compiled in the rule report.");
            });

            test("rules-file-is-in-the-shipped-data", delegate {
                string expected = Path.GetFullPath(Path.Combine(Path.Combine(OfflinePaths.EngineRoot(), "data"), OfflineRulesFile.FileName));
                Require(string.Equals(Path.GetFullPath(OfflineRulesFile.Location), expected, StringComparison.OrdinalIgnoreCase), "Read from " + OfflineRulesFile.Location + " instead of " + expected);
                Require(File.Exists(expected), "Missing: " + expected);
                Require(OfflineRulesFile.Hash(File.ReadAllBytes(expected)) == OfflineRulesFile.Sha256, "The shipped file isn't the approved one.");
                Require(OfflineRulesFile.Load() == Encoding.UTF8.GetString(File.ReadAllBytes(expected)), "Load returned other text.");
                Require(OfflineRulesFile.Problem == null, "A problem is set: " + OfflineRulesFile.Problem);
            });

            test("rules-file-old-copies-are-never-used", delegate {
                // an old file in each folder that was or could be searched: exports (logs in a player's install) and a data
                // folder beside it
                string used = Path.GetFullPath(OfflineRulesFile.Location);
                List<string> folders = new List<string>();
                foreach (string reports in new string[] { output, OfflinePaths.Exports() })
                {
                    string folder = Path.GetFullPath(reports).TrimEnd('/', '\\');
                    folders.Add(folder);
                    folders.Add(Path.Combine(Path.GetDirectoryName(folder), "data"));
                }
                List<string> files = new List<string>(), madeFolders = new List<string>();
                // only the folder of the file this build ships; where an old build reads is exactly what is tested
                string shipped = Path.GetFullPath(Path.Combine(Path.Combine(OfflinePaths.EngineRoot(), "data"), OfflineRulesFile.FileName));
                int old = 0;
                try
                {
                    foreach (string folder in folders)
                    {
                        string file = Path.Combine(folder, OfflineRulesFile.FileName);
                        if (string.Equals(file, shipped, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); madeFolders.Add(folder); }
                        if (!File.Exists(file)) { File.WriteAllText(file, "[ ]"); files.Add(file); }
                        old++;
                    }
                    Require(old >= 1, "No place for an old copy; this test shows nothing.");
                    string text = OfflineRulesFile.Load();
                    Require(OfflineRulesFile.Hash(Encoding.UTF8.GetBytes(text)) == OfflineRulesFile.Sha256, "An old copy was used (" + used + "): " + text.Length + " characters.");
                }
                finally
                {
                    foreach (string file in files) File.Delete(file);
                    foreach (string folder in madeFolders) Directory.Delete(folder);
                }
            });

            test("rules-file-missing-or-changed-is-refused", delegate {
                string good = Path.Combine(Path.Combine(OfflinePaths.EngineRoot(), "data"), OfflineRulesFile.FileName);
                string folder = Path.Combine(output, "rules-file-test");
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, OfflineRulesFile.FileName);
                try
                {
                    if (File.Exists(file)) File.Delete(file);
                    Refused(file, "missing", "missing");
                    File.WriteAllText(file, "[ ]");
                    Refused(file, "damaged", "no entries");
                    File.WriteAllBytes(file, new byte[0]);
                    Refused(file, "damaged", "an empty file");
                    byte[] bytes = File.ReadAllBytes(good);
                    byte[] changed = (byte[])bytes.Clone();
                    changed[changed.Length / 2] ^= 1;
                    File.WriteAllBytes(file, changed);
                    Refused(file, "damaged", "one changed bit");
                    File.WriteAllText(file, Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n"), new UTF8Encoding(false));
                    Refused(file, "damaged", "other line endings");
                    File.WriteAllText(file, Encoding.UTF8.GetString(bytes), new UTF8Encoding(true));
                    Refused(file, "damaged", "an added byte order mark");
                    // control: an exact copy is accepted
                    File.WriteAllBytes(file, bytes);
                    Require(OfflineRulesFile.Read(file) == Encoding.UTF8.GetString(bytes), "An exact copy was not read.");
                }
                finally { Directory.Delete(folder, true); }
            });
        }

        private static void Refused(string file, string word, string what)
        {
            string message = null;
            try { OfflineRulesFile.Read(file); }
            catch (InvalidOperationException ex) { message = ex.Message; }
            Require(message != null, "Accepted: " + what);
            Require(message.Contains(word) && message.Contains(file) && message.Contains("Install TESL: Everlasting again"), "The error for " + what + " isn't clear: " + message);
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
