using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-138: a file path named in a mod's own files must stay inside the mod's folder. Per loader: a path above the mod
    // ("../") and one into a sibling folder whose name starts with the mod's ("../<mod>-other/...") are refused with one
    // problem line naming the mod and the field, while a normal path still loads and the rest of the mod's content still
    // loads. The refused files exist, so the refusal is the only reason they are not taken. Everything a test adds to the
    // loaders' shared lists is removed again at its end.
    public static class ModPathTests
    {
        private const string Mod = "eng138-test";
        private static string R, M, S;   // the test root, the mod folder, its sibling "<mod>-other"

        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("mod-paths-helper-exact", delegate {
                Setup(output);
                string ok = Path.Combine(M, "art/ok.png");
                Require(OfflineModPaths.Join(M, M, "art/ok.png") == Path.GetFullPath(ok) && OfflineModPaths.Join(M, M, "art/../art/ok.png") == Path.GetFullPath(ok)
                    && OfflineModPaths.Join(M, M, ok) == Path.GetFullPath(ok), "A path inside the mod was refused.");
                string[] outside = { "../up.png", "..\\up.png", "art/../../up.png", "../eng138-mod-other/sib.png", Path.Combine(R, "up.png"), Path.Combine(S, "sib.png"),
                    "Z:\\up.png", "Z:up.png", "\\up.png", "/up.png", "\\\\server\\share\\up.png", "x\0.png", "", null };
                foreach (string rel in outside)
                    Require(OfflineModPaths.Join(M, M, rel) == null, "Not refused: " + (rel == null ? "null" : rel.Replace("\0", "\\0")));
                Require(!OfflineModPaths.Inside(M, M) && !OfflineModPaths.Inside(M + Path.DirectorySeparatorChar, Path.Combine(S, "sib.png"))
                    && OfflineModPaths.Inside(M + Path.DirectorySeparatorChar, ok) && OfflineModPaths.Inside(M, ok), "Inside() is not exact.");
                Require(OfflinePremiumArt.Inside(M, ok) && !OfflinePremiumArt.Inside(M, Path.Combine(S, "sib.png")), "Premium art does not use the shared check.");
                List<string> problems = new List<string>();
                Require(OfflineModPaths.Join(M, M, "../up.png", Mod, "field x", problems) == null && OfflineModPaths.Join(M, M, "../up.png", Mod, "field x", problems) == null
                    && problems.Count == 1 && problems[0] == Mod + ": field x path is outside the mod folder, refused: ../up.png", "Refusal line wrong: " + Join(problems));
                List<string> heard = new List<string>();
                Application.LogCallback hear = delegate(string msg, string trace, LogType type) { if (type == LogType.Warning && msg.Contains("eng138 log check")) heard.Add(msg); };
                Application.logMessageReceived += hear;
                try { OfflineModPaths.Refuse(Mod + ": eng138 log check", "../up.png", null); }
                finally { Application.logMessageReceived -= hear; }
                Require(heard.Count == 1 && heard[0].StartsWith("OFFLINE MODS problem: " + Mod + ": eng138 log check"), "No single log line without a problem list.");
            });

            test("mod-paths-music", delegate {
                Setup(output);
                Put("music/ok.ogg");
                Text("music/music.json", "{\"tracks\":[" + Item("slug", "ok", "file", "ok.ogg") + "," + Item("slug", "up", "file", Up(1, "up.ogg")) + ","
                    + Item("slug", "sib", "file", Sib(1, "sib.ogg")) + "]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineMusic.Load(Mod, Path.Combine(M, "music"), problems);
                    List<string> keys = OfflineMusic.Tracks.FindAll(delegate(OfflineMusic.Track t) { return t.Key.StartsWith(Mod + "/"); }).ConvertAll(delegate(OfflineMusic.Track t) { return t.Key; });
                    Require(keys.Count == 1 && keys[0] == Mod + "/ok", "Music tracks loaded: " + string.Join(",", keys.ToArray()));
                    Refused(problems, "music up file", Up(1, "up.ogg"), "music sib file", Sib(1, "sib.ogg"));
                }
                finally { OfflineMusic.Tracks.RemoveAll(delegate(OfflineMusic.Track t) { return t.Key.StartsWith(Mod + "/"); }); }
            });

            test("mod-paths-boards", delegate {
                Setup(output);
                Put("boards/ok.png");
                // the refused boards carry edits, so they still load (without the picture)
                Text("boards/boards.json", "{\"boards\":[" + Item("slug", "ok", "image", "ok.png") + ","
                    + "{\"slug\":\"up\",\"image\":\"" + Up(1, "up.png") + "\",\"edits\":{}},{\"slug\":\"sib\",\"image\":\"" + Sib(1, "sib.png") + "\",\"edits\":{}}]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineBoards.Load(Mod, Path.Combine(M, "boards"), problems);
                    OfflineBoards.Board ok = OfflineBoards.Boards.Find(delegate(OfflineBoards.Board b) { return b.Key == Mod + "/ok"; });
                    OfflineBoards.Board up = OfflineBoards.Boards.Find(delegate(OfflineBoards.Board b) { return b.Key == Mod + "/up"; });
                    OfflineBoards.Board sib = OfflineBoards.Boards.Find(delegate(OfflineBoards.Board b) { return b.Key == Mod + "/sib"; });
                    Require(ok != null && ok.Image == Path.GetFullPath(Path.Combine(M, "boards/ok.png")), "Normal board picture not loaded.");
                    Require(up != null && sib != null && up.Image == null && sib.Image == null, "A refused picture was taken, or its board did not load.");
                    Refused(problems, "board up image", Up(1, "up.png"), "board sib image", Sib(1, "sib.png"));
                }
                finally { OfflineBoards.Boards.RemoveAll(delegate(OfflineBoards.Board b) { return b.Mod == Mod; }); }
            });

            test("mod-paths-board-textures-and-models", delegate {
                Setup(output);
                Png("boards/ok.png");
                MethodInfo loadTex = AccessTools.Method(typeof(OfflineBoardEdits), "LoadTex");
                OfflineBoards.Board board = new OfflineBoards.Board { Key = Mod + "/edit", Mod = Mod, Slug = "edit", Dir = Path.Combine(M, "boards") };
                int before = OfflineBoardEdits.Problems.Count;
                try
                {
                    Texture2D tex = (Texture2D)loadTex.Invoke(null, new object[] { board, "ok.png" });
                    Require(tex != null, "Normal board texture not loaded: " + Join(OfflineBoardEdits.Problems));
                    UnityEngine.Object.Destroy(tex);
                    Require(loadTex.Invoke(null, new object[] { board, Up(1, "up.png") }) == null && loadTex.Invoke(null, new object[] { board, Sib(1, "sib.png") }) == null,
                        "A board texture outside the mod was loaded.");
                    List<string> added = OfflineBoardEdits.Problems.GetRange(before, OfflineBoardEdits.Problems.Count - before);
                    Require(added.Count == 2 && added[0] == Mod + "/edit: " + OfflineModPaths.Refusal("texture", Up(1, "up.png"))
                        && added[1] == Mod + "/edit: " + OfflineModPaths.Refusal("texture", Sib(1, "sib.png")), "Board texture refusals wrong: " + Join(added));
                }
                finally { OfflineBoardEdits.Problems.RemoveRange(before, OfflineBoardEdits.Problems.Count - before); }
                // Models (OBJ): the mtllib and the material's maps resolve inside the mod folder only.
                const string tri = "v 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl a\nf 1 2 3\n";
                Text("boards/models/ok/ok.mtl", "newmtl a\nKd 1 0 0\n");
                Text("boards/models/ok/ok.obj", "mtllib ok.mtl\n" + tri);
                Text("boards/models/ok/up.obj", "mtllib " + Up(3, "up.mtl") + "\n" + tri);
                Text("boards/models/ok/sib.obj", "mtllib " + Sib(3, "sib.mtl") + "\n" + tri);
                Text("boards/models/ok/map.mtl", "newmtl a\nmap_Kd " + Up(3, "up.png") + "\n");
                Text("boards/models/ok/map.obj", "mtllib map.mtl\n" + tri);
                File.WriteAllText(Path.Combine(R, "up.mtl"), "newmtl a\nKd 0 1 0\n");
                File.WriteAllText(Path.Combine(S, "sib.mtl"), "newmtl a\nKd 0 0 1\n");
                GameObject model = OfflineModels.Load(Path.Combine(M, "boards/models/ok/ok.obj"), null, M);
                Require(model != null, "Normal model not loaded.");
                UnityEngine.Object.Destroy(model);
                foreach (string name in new string[] { "up", "sib", "map" })
                {
                    string why = null;
                    try { GameObject g = OfflineModels.Load(Path.Combine(M, "boards/models/ok/" + name + ".obj"), null, M); if (g != null) UnityEngine.Object.Destroy(g); }
                    catch (InvalidOperationException e) { why = e.Message; }
                    Require(why != null && why.Contains("path is outside the mod folder, refused"), "Model " + name + " with an outside file was not refused: " + why);
                }
            });

            test("mod-paths-sounds-and-card-voices", delegate {
                Setup(output);
                Put("audio/ok.ogg"); Put("ok-voice.ogg");
                Text("audio/audio.json", "{\"replace\":[{\"target\":\"eng138/ok\",\"files\":[\"ok.ogg\"]},{\"target\":\"eng138/up\",\"files\":[\"" + Up(1, "up.ogg") + "\"]},"
                    + "{\"target\":\"eng138/sib\",\"files\":[\"" + Sib(1, "sib.ogg") + "\"]}]}");
                List<string> problems = new List<string>();
                Card card = new Card { Name = "ENG-138 voice test", ResourceId = new UniqueResourceId { Id = OfflineMods.StableId("eng138-voice-test"), UniqueName = "voice-card" } };
                try
                {
                    OfflineAudio.Load(Mod, M, problems);
                    Require(OfflineAudio.Replacements.ContainsKey("eng138/ok") && !OfflineAudio.Replacements.ContainsKey("eng138/up") && !OfflineAudio.Replacements.ContainsKey("eng138/sib"),
                        "Sound replacements wrong.");
                    Refused(problems, "audio eng138/up file", Up(1, "up.ogg"), "audio eng138/sib file", Sib(1, "sib.ogg"));
                    problems.Clear();
                    OfflineAudio.RegisterCard(Mod, M, card, FullSerializer.fsJsonParser.Parse("{\"audio\":{\"Play\":\"ok-voice.ogg\",\"Attack\":\"" + Up(0, "up.ogg")
                        + "\",\"Death\":\"" + Sib(0, "sib.ogg") + "\"}}").AsDictionary, config, problems);
                    OfflineAudio.ModCard mc = OfflineAudio.Cards[card.ResourceId.Id];
                    Require(mc.Lines.Count == 1 && mc.Lines.ContainsKey("Play"), "Card voice lines wrong: " + string.Join(",", new List<string>(mc.Lines.Keys).ToArray()));
                    Refused(problems, "card voice-card voice Attack", Up(0, "up.ogg"), "card voice-card voice Death", Sib(0, "sib.ogg"));
                }
                finally
                {
                    OfflineAudio.Replacements.Remove("eng138/ok"); OfflineAudio.Replacements.Remove("eng138/up"); OfflineAudio.Replacements.Remove("eng138/sib");
                    OfflineAudio.Cards.Remove(card.ResourceId.Id);
                }
            });

            test("mod-paths-opponents", delegate {
                Setup(output);
                Put("opponents/ok.png");
                Text("opponents/opponents.json", "{\"opponents\":[" + Item("slug", "ok", "portrait", "ok.png") + "," + Item("slug", "up", "portrait", Up(1, "up.png")) + ","
                    + Item("slug", "sib", "portrait", Sib(1, "sib.png")) + "]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineOpponents.Load(config, Mod, M, problems);
                    Require(OfflineOpponents.All.FindAll(delegate(OfflineOpponents.Opponent o) { return o.Mod == Mod; }).Count == 3, "A refused portrait dropped its opponent.");
                    AiOpponent ok = config.AiOpponents.Find(delegate(AiOpponent a) { return a.ResourceId.UniqueName == "MOD:opponent:" + Mod + "/ok"; });
                    AiOpponent up = config.AiOpponents.Find(delegate(AiOpponent a) { return a.ResourceId.UniqueName == "MOD:opponent:" + Mod + "/up"; });
                    Require(ok != null && ok.Image == OfflineMods.ImagePrefix + Mod + "/opponents/ok" && up != null && up.Image != OfflineMods.ImagePrefix + Mod + "/opponents/up",
                        "Opponent portraits wrong.");
                    Refused(problems, "opponent portrait", Up(1, "up.png"), "opponent portrait", Sib(1, "sib.png"));
                }
                finally
                {
                    config.AiOpponents.RemoveAll(delegate(AiOpponent a) { return a.ResourceId.UniqueName.StartsWith("MOD:opponent:" + Mod + "/"); });
                    OfflineOpponents.All.RemoveAll(delegate(OfflineOpponents.Opponent o) { return o.Mod == Mod; });
                }
            });

            test("mod-paths-card-packs", delegate {
                Setup(output);
                Put("packs/ok.png");
                Text("packs/packs.json", "{\"packs\":[{\"slug\":\"ok\",\"art\":\"ok.png\",\"pool\":\"all\"},{\"slug\":\"up\",\"art\":\"" + Up(1, "up.png") + "\",\"pool\":\"all\"},"
                    + "{\"slug\":\"sib\",\"art\":\"" + Sib(1, "sib.png") + "\",\"pool\":\"all\"}]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineModPacks.Load(config, Mod, M, problems);
                    List<OfflineModPacks.Pack> mine = OfflineModPacks.All.FindAll(delegate(OfflineModPacks.Pack p) { return p.Mod == Mod; });
                    Require(mine.Count == 3, "A refused art path dropped its pack (" + mine.Count + "): " + Join(problems));
                    Require(mine.Find(delegate(OfflineModPacks.Pack p) { return p.Slug == "ok"; }).Image == OfflineMods.ImagePrefix + Mod + "/packs/ok"
                        && mine.Find(delegate(OfflineModPacks.Pack p) { return p.Slug == "up"; }).Image != OfflineMods.ImagePrefix + Mod + "/packs/up", "Pack art wrong.");
                    Refused(problems, "pack art", Up(1, "up.png"), "pack art", Sib(1, "sib.png"));
                }
                finally { OfflineModPacks.All.RemoveAll(delegate(OfflineModPacks.Pack p) { return p.Mod == Mod; }); }
            });

            test("mod-paths-game-modes", delegate {
                Setup(output);
                Put("modes/ok.png");
                Text("modes/modes.json", "{\"modes\":[" + Item("slug", "ok", "image", "modes/ok.png") + "," + Item("slug", "up", "image", Up(0, "up.png")) + ","
                    + Item("slug", "sib", "image", Sib(0, "sib.png")) + "]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineModes.Load(Mod, M, problems);
                    OfflineModes.Mode ok = OfflineModes.Find(Mod + "/ok"), up = OfflineModes.Find(Mod + "/up"), sib = OfflineModes.Find(Mod + "/sib");
                    Require(ok != null && up != null && sib != null, "A refused image dropped its mode.");
                    Require(ok.Image == Path.GetFullPath(Path.Combine(M, "modes/ok.png")) && up.Image == null && sib.Image == null, "Mode images wrong.");
                    Refused(problems, Mod + "/up image", Up(0, "up.png"), Mod + "/sib image", Sib(0, "sib.png"));
                }
                finally { OfflineModes.Modes.RemoveAll(delegate(OfflineModes.Mode m) { return m.Mod == Mod; }); }
            });

            test("mod-paths-menus", delegate {
                Setup(output);
                Put("ui/ok.png");
                Text("ui/menus.json", "{\"entries\":[{\"id\":\"ok\",\"action\":\"modes\",\"image\":\"ok.png\"},{\"id\":\"up\",\"action\":\"modes\",\"image\":\"" + Up(1, "up.png") + "\"},"
                    + "{\"id\":\"sib\",\"action\":\"modes\",\"image\":\"" + Sib(1, "sib.png") + "\"}]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineNativeUi.Load(Mod, M, problems);
                    List<OfflineNativeUi.Entry> mine = OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo).FindAll(delegate(OfflineNativeUi.Entry e) { return e.Owner == Mod; });
                    Require(mine.Count == 3, "A refused image dropped its menu entry (" + mine.Count + "): " + Join(problems));
                    foreach (OfflineNativeUi.Entry e in mine)
                        Require(e.Id.EndsWith("/ok") ? e.Image == Path.GetFullPath(Path.Combine(M, "ui/ok.png")) : e.Image == null, "Menu image wrong for " + e.Id);
                    Refused(problems, "menu image", Up(1, "up.png"), "menu image", Sib(1, "sib.png"));
                }
                finally { OfflineNativeUi.RemoveOwner(Mod); }
            });

            test("mod-paths-stories", delegate {
                Setup(output);
                Put("stories/s1/ok.png");
                List<string> problems = new List<string>();
                object ctx = StoryCtx(problems);
                MethodInfo img = AccessTools.Method(typeof(OfflineStories), "Img");
                Require((string)img.Invoke(null, new object[] { ctx, "ok.png", "fallback" }) == OfflineMods.ImagePrefix + Mod + "/stories/s1/ok", "Normal story image not loaded: " + Join(problems));
                Require((string)img.Invoke(null, new object[] { ctx, Up(2, "up.png"), "fallback" }) == "fallback" && (string)img.Invoke(null, new object[] { ctx, Sib(2, "sib.png"), "fallback" }) == "fallback",
                    "A story image outside the mod was taken.");
                Refused(problems, Mod + "/s1 image", Up(2, "up.png"), Mod + "/s1 image", Sib(2, "sib.png"));
            });

            test("mod-paths-replacements-and-card-backs", delegate {
                Setup(output);
                Put("replace/ok.png");
                Text("replace/replace.json", "{\"images\":[{\"asset\":\"eng138/ok-asset\",\"file\":\"ok.png\",\"width\":10},{\"asset\":\"eng138/up-asset\",\"file\":\"" + Up(1, "up.png")
                    + "\",\"width\":10},{\"asset\":\"eng138/sib-asset\",\"file\":\"" + Sib(1, "sib.png") + "\",\"width\":10}]}");
                // card backs: only the refusals here (the normal path is the fixture's mod-cardbacks-registered-owned-and-sold)
                Text("cardbacks/cardbacks.json", "{\"cardbacks\":[" + Item("slug", "up", "image", Up(1, "up.png")) + "," + Item("slug", "sib", "image", Sib(1, "sib.png")) + "]}");
                int before = OfflineMods.Problems.Count, backs = OfflineMods.CardBackKeys.Count;
                try
                {
                    int count = (int)AccessTools.Method(typeof(OfflineMods), "LoadReplacements").Invoke(null, new object[] { Mod, Path.Combine(M, "replace") });
                    Require(count == 1 && OfflineMods.Replaced.Contains("eng138/ok-asset") && !OfflineMods.Replaced.Contains("eng138/up-asset") && !OfflineMods.Replaced.Contains("eng138/sib-asset"),
                        "Image replacements wrong (" + count + ").");
                    AccessTools.Method(typeof(OfflineMods), "LoadCardBacks").Invoke(null, new object[] { config, Mod, Path.Combine(M, "cardbacks") });
                    Require(OfflineMods.CardBackKeys.Count == backs, "A card back with an outside picture was registered.");
                    Refused(OfflineMods.Problems.GetRange(before, OfflineMods.Problems.Count - before), "replacement eng138/up-asset file", Up(1, "up.png"),
                        "replacement eng138/sib-asset file", Sib(1, "sib.png"), "card back up image", Up(1, "up.png"), "card back sib image", Sib(1, "sib.png"));
                }
                finally
                {
                    OfflineMods.Problems.RemoveRange(before, OfflineMods.Problems.Count - before);
                    OfflineMods.Replaced.Remove("eng138/ok-asset");
                    foreach (string field in new string[] { "artFiles", "spriteShape" })
                    {
                        System.Collections.IDictionary d = (System.Collections.IDictionary)AccessTools.Field(typeof(OfflineMods), field).GetValue(null);
                        d.Remove("eng138/ok-asset");
                    }
                }
            });

            test("mod-paths-story-voices", delegate {
                Setup(output);
                Put("stories/s1/ok.ogg");
                List<string> problems = new List<string>();
                object ctx = StoryCtx(problems);
                const string path = Mod + "/s1/intro";
                List<Dictionary<string, FullSerializer.fsData>> lines = new List<Dictionary<string, FullSerializer.fsData>>();
                foreach (string v in new string[] { "ok.ogg", Up(2, "up.ogg"), Sib(2, "sib.ogg") })
                    lines.Add(FullSerializer.fsJsonParser.Parse("{\"text\":\"line\",\"voice\":\"" + v + "\"}").AsDictionary);
                System.Collections.IDictionary voices = (System.Collections.IDictionary)AccessTools.Field(typeof(OfflineStories), "voices").GetValue(null);
                List<string> preload = (List<string>)AccessTools.Field(typeof(OfflineAudio), "extraFiles").GetValue(null);
                try
                {
                    StoryDialogueModal modal = (StoryDialogueModal)AccessTools.Method(typeof(OfflineStories), "Modal").Invoke(null, new object[] { ctx, path, "Intro", lines, null });
                    Require(modal.DialogueDataEvents.Count == 3, "A refused voice dropped its line.");
                    Require(!string.IsNullOrEmpty(modal.DialogueDataEvents[0].DialogueAudio) && string.IsNullOrEmpty(modal.DialogueDataEvents[1].DialogueAudio)
                        && string.IsNullOrEmpty(modal.DialogueDataEvents[2].DialogueAudio), "Story voices wrong.");
                    Refused(problems, path + " voice", Up(2, "up.ogg"), path + " voice", Sib(2, "sib.ogg"));
                }
                finally
                {
                    foreach (string k in new List<string>(Keys(voices))) if (k.Contains(path)) voices.Remove(k);
                    preload.RemoveAll(delegate(string f) { return f.StartsWith(Path.GetFullPath(R), StringComparison.OrdinalIgnoreCase); });
                }
            });

            test("mod-paths-gltf-buffers", delegate {
                Setup(output);
                File.WriteAllBytes(Path.Combine(R, "up.bin"), new byte[4]); File.WriteAllBytes(Path.Combine(S, "sib.bin"), new byte[4]);
                Put("boards/models/g/ok.bin");
                foreach (string[] c in new string[][] { new string[] { "ok", "ok.bin" }, new string[] { "up", Up(3, "up.bin") }, new string[] { "sib", Sib(3, "sib.bin") } })
                    Text("boards/models/g/" + c[0] + ".gltf", "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"uri\":\"" + c[1] + "\",\"byteLength\":4}]}");
                foreach (string name in new string[] { "ok", "up", "sib" })
                {
                    string why = null;
                    try { GameObject g = OfflineModels.Load(Path.Combine(M, "boards/models/g/" + name + ".gltf"), null, M); if (g != null) UnityEngine.Object.Destroy(g); }
                    catch (Exception e) { why = (e is TargetInvocationException && e.InnerException != null ? e.InnerException : e).Message; }
                    bool refused = why != null && why.Contains("path is outside the mod folder, refused");
                    Require(name == "ok" ? !refused : refused, "glTF " + name + ": " + (why ?? "loaded"));
                }
            });

            test("mod-paths-avatars-and-emotes", delegate {
                Setup(output);
                Put("avatars/ok.png"); Put("avatars/ok-circle.png"); Put("avatars/ok.wav");
                string e = "{\"Hello\":{\"text\":\"hi\",\"audio\":\"ok.wav\"},\"Taunt\":{\"text\":\"t\",\"audio\":\"" + Up(1, "up.ogg") + "\"},\"Sorry\":{\"text\":\"s\",\"audio\":\"" + Sib(1, "sib.ogg") + "\"}}";
                string x = "[{\"slug\":\"x-ok\",\"text\":\"a\",\"audio\":\"ok.wav\"},{\"slug\":\"x-up\",\"text\":\"b\",\"audio\":\"" + Up(1, "up.ogg") + "\"},"
                    + "{\"slug\":\"x-sib\",\"text\":\"c\",\"audio\":\"" + Sib(1, "sib.ogg") + "\"}]";
                Text("avatars/avatars.json", "{\"avatars\":[{\"slug\":\"ok\",\"image\":\"ok.png\",\"circle\":\"ok-circle.png\",\"emotes\":" + e + ",\"extra_emotes\":" + x + "},"
                    + Item("slug", "circ-up", "image", "ok.png").TrimEnd('}') + ",\"circle\":\"" + Up(1, "up.png") + "\"},"
                    + Item("slug", "circ-sib", "image", "ok.png").TrimEnd('}') + ",\"circle\":\"" + Sib(1, "sib.png") + "\"},"
                    + Item("slug", "up", "image", Up(1, "up.png")) + "," + Item("slug", "sib", "image", Sib(1, "sib.png")) + "]}");
                AvatarCollection real = config.AvatarCollection, fake = new AvatarCollection();
                int before = OfflineMods.Problems.Count, extras = OfflineMods.ExtraEmotes;
                System.Collections.IDictionary art = (System.Collections.IDictionary)AccessTools.Field(typeof(OfflineMods), "artFiles").GetValue(null);
                config.AvatarCollection = fake;
                try
                {
                    int count = (int)AccessTools.Method(typeof(OfflineMods), "LoadAvatars").Invoke(null, new object[] { config, Mod, "ENG-138 test", Path.Combine(M, "avatars") });
                    List<string> slugs = fake.Avatars.ConvertAll(delegate(AvatarData a) { return a.ResourceId.UniqueName; });
                    Require(count == 3 && slugs.Count == 3 && slugs.Contains("mod." + Mod + ".avatar.ok") && slugs.Contains("mod." + Mod + ".avatar.circ-up")
                        && slugs.Contains("mod." + Mod + ".avatar.circ-sib"), "Avatars loaded: " + string.Join(",", slugs.ToArray()));
                    AvatarData ok = fake.Avatars.Find(delegate(AvatarData a) { return a.ResourceId.UniqueName.EndsWith(".ok"); });
                    AvatarData circUp = fake.Avatars.Find(delegate(AvatarData a) { return a.ResourceId.UniqueName.EndsWith(".circ-up"); });
                    Require((string)art[ok.CircularImage] == Path.GetFullPath(Path.Combine(M, "avatars/ok-circle.png")) && (string)art[circUp.CircularImage] == (string)art[circUp.Image]
                        && (string)art[circUp.Image] == Path.GetFullPath(Path.Combine(M, "avatars/ok.png")), "Avatar circles wrong (a refused circle uses the portrait).");
                    AvatarEmotePackage package = OfflineEmotes.Package(fake, ok.EmotePackage.resourceId);
                    Require(package != null, "Avatar emote package missing.");
                    Func<UserEmoteType, string> audio = delegate(UserEmoteType t) { AvatarEmoteData d = package.EmoteData.Find(delegate(AvatarEmoteData y) { return y.EmoteType == t; }); return d == null ? null : d.EmoteAudio; };
                    Require(!string.IsNullOrEmpty(audio(UserEmoteType.Hello)) && audio(UserEmoteType.Taunt) == "" && audio(UserEmoteType.Sorry) == "", "Avatar emote audio wrong.");
                    Func<string, string> extra = delegate(string slug) { AvatarEmoteData d = package.EmoteData.Find(delegate(AvatarEmoteData y) { return y.EmoteString.RawKey.Contains(".extra.avatar-ok." + slug + "."); }); return d == null ? null : d.EmoteAudio; };
                    Require(OfflineExtraEmotes.For(package).Count == 3 && !string.IsNullOrEmpty(extra("x-ok")) && extra("x-up") == "" && extra("x-sib") == "", "Extra emote audio wrong.");
                    Refused(OfflineMods.Problems.GetRange(before, OfflineMods.Problems.Count - before),
                        "avatar ok emote Taunt audio", Up(1, "up.ogg"), "avatar ok emote Sorry audio", Sib(1, "sib.ogg"),
                        "extra emote x-up audio", Up(1, "up.ogg"), "extra emote x-sib audio", Sib(1, "sib.ogg"),
                        "avatar circ-up circle", Up(1, "up.png"), "avatar circ-sib circle", Sib(1, "sib.png"),
                        "avatar up image", Up(1, "up.png"), "avatar sib image", Sib(1, "sib.png"));
                }
                finally
                {
                    config.AvatarCollection = real;
                    OfflineMods.Problems.RemoveRange(before, OfflineMods.Problems.Count - before);
                    Predicate<UniqueResourceId> mine = delegate(UniqueResourceId r) { return r.UniqueName.StartsWith("mod." + Mod + "."); };
                    foreach (AvatarEmotePackage p in fake.EmotePackages) OfflineExtraEmotes.ByPackage.Remove(p.ResourceId.Id);
                    OfflineMods.Avatars.RemoveAll(delegate(AvatarData a) { return mine(a.ResourceId); });
                    OfflineMods.AvatarPages.RemoveAll(delegate(AvatarRaceData a) { return mine(a.ResourceId); });
                    OfflineMods.EmotePackages.RemoveAll(delegate(AvatarEmotePackage a) { return mine(a.ResourceId); });
                    OfflineMods.ExtraEmotes = extras;
                }
            });

            test("eng151-mod-card-without-art-gets-a-blank-picture", delegate {
                // A card path with no art file is served a blank picture (old shape: the load fell through to the original
                // catalog and the client kept another card's picture); a path with art is untouched.
                HashSet<string> none = (HashSet<string>)AccessTools.Field(typeof(OfflineMods), "noArtCards").GetValue(null);
                string path = OfflineMods.ImagePrefix + "eng151-test/no-art-card";
                none.Add(path);
                bool saved = OfflineMods.BlankForNoArt;
                try
                {
                    AssetBundles.AssetBundleLoadAssetOperation op = null;
                    OfflineMods.BlankForNoArt = false;
                    Require(OfflineMods.LoadAssetPrefix(path, typeof(Sprite), ref op), "Old shape: the load was already answered.");
                    OfflineMods.BlankForNoArt = true; op = null;
                    Require(!OfflineMods.LoadAssetPrefix(path, typeof(Sprite), ref op) && op != null && op.GetAsset<Sprite>() == OfflineMods.BlankCardSprite(), "No blank sprite served.");
                    op = null;
                    Require(!OfflineMods.LoadAssetPrefix(path, typeof(Texture2D), ref op) && op != null && op.GetAsset<Texture2D>() == OfflineMods.BlankCardSprite().texture, "No blank texture served.");
                    Require(OfflineMods.IsBlankCardArt(path) && !OfflineMods.IsBlankCardArt(OfflineMods.ImagePrefix + "eng151-test/other"), "Blank art marking wrong.");
                }
                finally { OfflineMods.BlankForNoArt = saved; none.Remove(path); }
            });

            test("mod-paths-card-back-store", delegate {
                Setup(output);
                Put("cardbacks/ok.png");
                Text("cardbacks/cardbacks.json", "{\"cardbacks\":[" + Item("slug", "st-up", "image", "ok.png").TrimEnd('}') + ",\"store\":\"" + Up(1, "up.png") + "\"},"
                    + Item("slug", "st-sib", "image", "ok.png").TrimEnd('}') + ",\"store\":\"" + Sib(1, "sib.png") + "\"}]}");
                int before = OfflineMods.Problems.Count;
                FieldInfo next = AccessTools.Field(typeof(OfflineMods), "nextCardBackType");
                object nextBefore = next.GetValue(null);
                Dictionary<int, CardBackType> lookup = (Dictionary<int, CardBackType>)AccessTools.Field(typeof(CardSharedGraphics), "_cardBackHashLookup").GetValue(null);
                string[] keys = { "mod." + Mod + ".cardback.st-up", "mod." + Mod + ".cardback.st-sib" };
                try
                {
                    AccessTools.Method(typeof(OfflineMods), "LoadCardBacks").Invoke(null, new object[] { config, Mod, Path.Combine(M, "cardbacks") });
                    Require(OfflineMods.CardBackKeys.Contains(keys[0]) && OfflineMods.CardBackKeys.Contains(keys[1]), "A refused store picture dropped its card back.");
                    System.Collections.IDictionary store = (System.Collections.IDictionary)AccessTools.Field(typeof(OfflineMods), "cardBackStoreArt").GetValue(null);
                    Require(!store.Contains(keys[0]) && !store.Contains(keys[1]), "A store picture outside the mod was taken.");
                    Refused(OfflineMods.Problems.GetRange(before, OfflineMods.Problems.Count - before), "card back st-up store", Up(1, "up.png"), "card back st-sib store", Sib(1, "sib.png"));
                }
                finally
                {
                    OfflineMods.Problems.RemoveRange(before, OfflineMods.Problems.Count - before);
                    foreach (string k in keys)
                    {
                        lookup.Remove(MurmurHash3.Hash(k));
                        OfflineMods.CardBackKeys.Remove(k);
                        foreach (string f in new string[] { "cardBackPrices", "cardBackNames", "cardBackStoreArt", "cardBackMod" })
                            ((System.Collections.IDictionary)AccessTools.Field(typeof(OfflineMods), f).GetValue(null)).Remove(k);
                    }
                    config.CardSharedGraphics.CardBackDataList.RemoveAll(delegate(CardBackData d) { return d.VisualAsset != null && d.VisualAsset.StartsWith(OfflineMods.ImagePrefix + Mod + "/"); });
                    System.Collections.IDictionary tex = (System.Collections.IDictionary)AccessTools.Field(typeof(OfflineMods), "cardBackTextures").GetValue(null);
                    foreach (string k in new List<string>(Keys(tex))) if (k.StartsWith(OfflineMods.ImagePrefix + Mod + "/")) tex.Remove(k);
                    next.SetValue(null, nextBefore);
                }
            });

            try { if (R != null && Directory.Exists(R)) Directory.Delete(R, true); } catch (Exception) { }
        }

        // A story context for <mod>/stories/s1, as OfflineStories.LoadStory makes it.
        private static object StoryCtx(List<string> problems)
        {
            Type ctxType = typeof(OfflineStories).GetNestedType("Ctx", BindingFlags.NonPublic);
            object ctx = Activator.CreateInstance(ctxType, true);
            string dir = Path.Combine(M, "stories/s1");
            AccessTools.Field(ctxType, "ModId").SetValue(ctx, Mod); AccessTools.Field(ctxType, "Key").SetValue(ctx, Mod + "/s1");
            AccessTools.Field(ctxType, "Dir").SetValue(ctx, dir); AccessTools.Field(ctxType, "Problems").SetValue(ctx, problems);
            AccessTools.Field(ctxType, "Root").SetValue(ctx, OfflineModPaths.RootOf(OfflineModPaths.RootOf(dir)));
            Require(Path.GetFullPath((string)AccessTools.Field(ctxType, "Root").GetValue(ctx)) == Path.GetFullPath(M), "Story root is not the mod folder.");
            return ctx;
        }

        private static List<string> Keys(System.Collections.IDictionary d) { List<string> k = new List<string>(); foreach (object o in d.Keys) k.Add((string)o); return k; }

        // Exactly these refusals (pairs of field, path) and nothing else in the list.
        private static void Refused(List<string> problems, params string[] fieldAndPath)
        {
            List<string> want = new List<string>();
            for (int i = 0; i < fieldAndPath.Length; i += 2) want.Add(Mod + ": " + OfflineModPaths.Refusal(fieldAndPath[i], fieldAndPath[i + 1]));
            Require(problems.Count == want.Count && want.TrueForAll(delegate(string w) { return problems.Contains(w); }), "Problems: " + Join(problems) + " | wanted: " + Join(want));
        }

        private static void Setup(string output)
        {
            R = Path.Combine(output, "eng138-paths");
            M = Path.Combine(R, "eng138-mod"); S = M + "-other";
            if (Directory.Exists(R)) Directory.Delete(R, true);
            Directory.CreateDirectory(M); Directory.CreateDirectory(S);
            byte[] png = PngBytes();
            foreach (string f in new string[] { "up.png", "up.ogg" }) File.WriteAllBytes(Path.Combine(R, f), png);
            foreach (string f in new string[] { "sib.png", "sib.ogg" }) File.WriteAllBytes(Path.Combine(S, f), png);
            Png("art/ok.png");
        }

        // From a folder <depth> levels below the mod folder: a file just above the mod, and one in its sibling folder.
        private static string Up(int depth, string file) { string s = ""; for (int i = 0; i <= depth; i++) s += "../"; return s + file; }
        private static string Sib(int depth, string file) { return Up(depth, "eng138-mod-other/" + file); }

        private static string Item(string k1, string v1, string k2, string v2) { return "{\"" + k1 + "\":\"" + v1 + "\",\"" + k2 + "\":\"" + v2 + "\"}"; }
        private static void Text(string rel, string text) { string f = Path.Combine(M, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); }
        private static void Put(string rel) { Png(rel); }
        private static void Png(string rel) { string f = Path.Combine(M, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, PngBytes()); }
        private static byte[] PngBytes()
        {
            Texture2D t = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            Color32[] px = new Color32[64];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32((byte)(i * 4), 90, 160, 255);
            t.SetPixels32(px); t.Apply();
            byte[] bytes = ImageConversion.EncodeToPNG(t);
            UnityEngine.Object.Destroy(t);
            return bytes;
        }
        private static string Join(List<string> list) { return string.Join(" | ", list.ToArray()); }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
