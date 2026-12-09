using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace OfflineEngine
{
    // FRG-16: a mod story's own picture behind its episode screen. Checks the story's "background" value, that the hook
    // leaves every other skin to the client, and the object it builds in a (never shown) episode window.
    public static class StoryBackdropTests
    {
        public static void Run(Action<string, Action> test, string output)
        {
            test("mod-story-background", delegate {
                string dir = Path.Combine(output, "story-background-test");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                Picture(Path.Combine(dir, "wide.png"), 64, 36);
                Picture(Path.Combine(dir, "square.png"), 40, 40);
                List<string> problems = new List<string>();
                Func<string, string> image = delegate(string value) {
                    string file = Path.Combine(dir, value);
                    if (!File.Exists(file)) { problems.Add("image missing: " + value); return null; }
                    string asset = OfflineMods.ImagePrefix + "frg16-test/stories/s/" + Path.GetFileNameWithoutExtension(value);
                    OfflineMods.AddArt(asset, file);
                    return asset;
                };
                const int wide = -1601601, square = -1601602, missing = -1601603, installed = -1601604, broken = -1601605, gone = -1601606, cut = -1601607, panel = -1601608;
                GameObject host = null;
                try {
                    // The value: a picture in the story folder gives the marker; anything else keeps the skin it had.
                    Require(OfflineStoryBackdrop.FromStory("Skins/Template", missing, null, dir, "t/none", image, problems) == "Skins/Template"
                        && OfflineStoryBackdrop.FromStory("", missing, "", dir, "t/none", image, problems) == ""
                        && problems.Count == 0 && !OfflineStoryBackdrop.Has(missing), "A story without a picture changed.");
                    Require(OfflineStoryBackdrop.FromStory("Skins/Template", installed, "asset:Some/Picture", dir, "t/asset", image, problems) == "Skins/Template"
                        && problems.Count == 1 && problems[0].Contains("t/asset") && !OfflineStoryBackdrop.Has(installed), "An installed picture should be refused with a problem.");
                    Require(OfflineStoryBackdrop.FromStory("Skins/Template", missing, "gone.png", dir, "t/gone", image, problems) == "Skins/Template"
                        && problems.Count == 2 && !OfflineStoryBackdrop.Has(missing), "A missing picture should keep the skin, with a problem.");
                    string wideSkin = OfflineStoryBackdrop.FromStory("Skins/Template", wide, "wide.png", dir, "t/wide", image, problems);
                    string squareSkin = OfflineStoryBackdrop.FromStory("", square, "square.png", dir, "t/square", image, problems);
                    Require(problems.Count == 2 && wideSkin == OfflineStoryBackdrop.Marker + OfflineStoryBackdrop.AssetFor(wide)
                        && squareSkin.StartsWith(OfflineStoryBackdrop.Marker) && OfflineStoryBackdrop.Has(wide) && OfflineStoryBackdrop.Has(square),
                        "A story picture did not give the marker skin.");
                    Require(Resources.Load(wideSkin) == null, "The marker skin must never be a loadable resource.");
                    // A story reloaded without its picture loses it.
                    Require(OfflineStoryBackdrop.FromStory("Skins/Template", square, null, dir, "t/square", image, problems) == "Skins/Template"
                        && !OfflineStoryBackdrop.Has(square), "A reloaded story kept its old picture.");
                    OfflineStoryBackdrop.FromStory("", square, "square.png", dir, "t/square", image, problems);

                    // The hook: every skin but the marker goes to the client unchanged.
                    host = new GameObject("FRG16-EpisodeSelectWin-test");
                    host.SetActive(false);   // never shown: Awake (which needs the window's own parts) does not run
                    EpisodeSelectWin win = host.AddComponent<EpisodeSelectWin>();
                    int calls = 0;
                    Action done = delegate { calls++; };
                    foreach (string skin in new string[] { null, "", "Skins/Template", "Prefabs/EpisodeSelect/CustomSkin" })
                    {
                        IEnumerator untouched = null;
                        Require(OfflineStoryBackdrop.LoadPrefix(win, Campaign(wide, skin), done, ref untouched) && untouched == null,
                            "The hook took over the skin '" + skin + "'.");
                    }
                    IEnumerator none = null;
                    Require(OfflineStoryBackdrop.LoadPrefix(win, null, done, ref none) && none == null && calls == 0, "The hook took over a missing story.");
                    IEnumerator run = null;
                    Require(!OfflineStoryBackdrop.LoadPrefix(win, Campaign(wide, wideSkin), done, ref run) && run != null, "The hook did not take the marker skin.");
                    Drain(run);
                    Dictionary<int, GameObject> skins = (Dictionary<int, GameObject>)AccessTools.Field(typeof(EpisodeSelectWin), "_customSkins").GetValue(win);
                    Require(calls == 1 && skins.Count == 1 && skins.ContainsKey(wide), "Expected one background and one callback, got " + skins.Count + " and " + calls + ".");
                    GameObject made = skins[wide];
                    // Built like the client's own skins: a plain mesh on the UI layer behind the window, never a canvas element
                    // (so the nav bar and every other canvas element draw over it), hidden until the client shows it.
                    Require(made.name == "ModStoryBackdrop" && made.transform.parent == host.transform && made.transform.GetSiblingIndex() == 0 && !made.activeSelf
                        && made.layer == OfflineStoryBackdrop.UiLayer && Mathf.Abs(made.transform.localPosition.z - OfflineStoryBackdrop.SkinDepth) < 0.001f
                        && made.GetComponent<RectTransform>() == null && made.GetComponentInChildren<Graphic>(true) == null && made.GetComponentInChildren<Canvas>(true) == null,
                        "Background object not a hidden, non-canvas object on the UI layer behind the window.");
                    MeshRenderer pic = made.GetComponent<MeshRenderer>();
                    MeshFilter quad = made.GetComponent<MeshFilter>();
                    OfflineStoryBackdrop.BackdropFit fit = made.GetComponent<OfflineStoryBackdrop.BackdropFit>();
                    Require(pic != null && pic.sharedMaterial != null && pic.sharedMaterial.mainTexture != null && pic.sharedMaterial.mainTexture.width == 64
                        && pic.sharedMaterial.mainTexture.height == 36 && pic.sharedMaterial.renderQueue == OfflineStoryBackdrop.OpaqueQueue
                        && quad != null && quad.sharedMesh != null && quad.sharedMesh.vertexCount == 4
                        && fit != null && Mathf.Abs(fit.Aspect - 64f / 36f) < 0.001f, "Picture, queue or 16:9 cover wrong.");
                    // The cover: a view wider than the picture fills its width; a taller one fills its height (never stretched).
                    Vector2 a = OfflineStoryBackdrop.Cover(16f / 9f, 20f, 10f);   // a 2:1 view: 20 x 11.25
                    Vector2 b = OfflineStoryBackdrop.Cover(16f / 9f, 15f, 10f);   // a 3:2 view: 17.78 x 10
                    Vector2 c = OfflineStoryBackdrop.Cover(1f, 20f, 10f);         // a square picture: 20 x 20
                    Require(Mathf.Abs(a.x - 20f) < 0.01f && Mathf.Abs(a.y - 11.25f) < 0.01f && Mathf.Abs(b.x - 160f / 9f) < 0.01f && Mathf.Abs(b.y - 10f) < 0.01f
                        && Mathf.Abs(c.x - 20f) < 0.01f && Mathf.Abs(c.y - 20f) < 0.01f, "The picture does not cover the view: " + a + " " + b + " " + c);
                    // Shown again: the client keeps its entry; nothing is added twice, and the callback still comes once.
                    run = null; OfflineStoryBackdrop.LoadPrefix(win, Campaign(wide, wideSkin), done, ref run); Drain(run);
                    Require(calls == 2 && skins.Count == 1 && host.transform.childCount == 1, "A second load added another background.");
                    // A square picture covers the window too (cropped, not stretched).
                    run = null; OfflineStoryBackdrop.LoadPrefix(win, Campaign(square, squareSkin), done, ref run); Drain(run);
                    OfflineStoryBackdrop.BackdropFit squareFit = skins.ContainsKey(square) ? skins[square].GetComponent<OfflineStoryBackdrop.BackdropFit>() : null;
                    Require(calls == 3 && squareFit != null && Mathf.Abs(squareFit.Aspect - 1f) < 0.001f && skins[square].transform.GetSiblingIndex() == 0,
                        "Square picture not built as a cover.");
                    // A marker without a loaded picture: the plain screen (no skin), the callback once, nothing added.
                    SPTESL.Campaign orphan = Campaign(missing, OfflineStoryBackdrop.Marker + "nothing");
                    run = null; Require(!OfflineStoryBackdrop.LoadPrefix(win, orphan, done, ref run), "A marker without a picture went to the client."); Drain(run);
                    Require(calls == 4 && skins.Count == 2 && !skins.ContainsKey(missing) && orphan.EpisodeSelectSkin == "", "A marker without a picture added something or lost the callback.");
                    // A broken picture file: the story gets its own skin back and the client loads that, as without a picture.
                    File.WriteAllBytes(Path.Combine(dir, "broken.png"), new byte[] { 1, 2, 3, 4 });
                    SPTESL.Campaign bad = Campaign(broken, OfflineStoryBackdrop.FromStory("Skins/Template", broken, "broken.png", dir, "t/broken", image, problems));
                    run = null;
                    Require(OfflineStoryBackdrop.LoadPrefix(win, bad, done, ref run) && run == null && bad.EpisodeSelectSkin == "Skins/Template" && !OfflineStoryBackdrop.Has(broken)
                        && calls == 4 && skins.Count == 2, "A broken picture should give the story its skin back.");
                    // A PNG cut short (right signature, broken data): the same.
                    File.WriteAllBytes(Path.Combine(dir, "cut.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0 });
                    SPTESL.Campaign half = Campaign(cut, OfflineStoryBackdrop.FromStory("Skins/Other", cut, "cut.png", dir, "t/cut", image, problems));
                    run = null;
                    Require(OfflineStoryBackdrop.LoadPrefix(win, half, done, ref run) && run == null && half.EpisodeSelectSkin == "Skins/Other" && calls == 4 && skins.Count == 2,
                        "A PNG cut short should give the story its skin back.");
                    // A picture deleted after loading, in a story whose skin is none: the plain screen, the callback once.
                    Picture(Path.Combine(dir, "gone.png"), 32, 18);
                    SPTESL.Campaign lost = Campaign(gone, OfflineStoryBackdrop.FromStory("", gone, "gone.png", dir, "t/gone", image, problems));
                    File.Delete(Path.Combine(dir, "gone.png"));
                    run = null; Require(!OfflineStoryBackdrop.LoadPrefix(win, lost, done, ref run), "A lost picture went to the client with the marker."); Drain(run);
                    Require(calls == 5 && skins.Count == 2 && lost.EpisodeSelectSkin == "" && problems.Count == 2, "A lost picture added something or lost the callback.");

                    // "background_place": panel keeps the story's skin (a story without one fills the screen); anything else is a problem.
                    string panelSkin = OfflineStoryBackdrop.FromStory("Skins/Template", panel, "wide.png", OfflineStoryBackdrop.PlacePanel, dir, "t/panel", image, problems);
                    Require(panelSkin.StartsWith(OfflineStoryBackdrop.Marker) && OfflineStoryBackdrop.BehindPanel(panel) && problems.Count == 2, "A panel picture was not registered behind the panel.");
                    OfflineStoryBackdrop.FromStory("", panel, "wide.png", OfflineStoryBackdrop.PlacePanel, dir, "t/panel", image, problems);
                    Require(OfflineStoryBackdrop.Has(panel) && !OfflineStoryBackdrop.BehindPanel(panel), "A story without a skin must fill the screen.");
                    OfflineStoryBackdrop.FromStory("Skins/Template", panel, "wide.png", null, dir, "t/panel", image, problems);
                    Require(!OfflineStoryBackdrop.BehindPanel(panel) && problems.Count == 2, "No place must mean the whole screen.");
                    OfflineStoryBackdrop.FromStory("Skins/Template", panel, "wide.png", "sideways", dir, "t/odd", image, problems);
                    Require(!OfflineStoryBackdrop.BehindPanel(panel) && problems.Count == 3 && problems[2].Contains("t/odd") && problems[2].Contains("background_place"),
                        "An unknown place should be a problem and fill the screen.");
                    // The crop on the skin's 2.1 : 1 background plane: a 16:9 picture keeps its width, top and bottom cut evenly.
                    Vector2 scale, offset;
                    OfflineStoryBackdrop.Crop(2.1f, 16f / 9f, out scale, out offset);
                    Vector2 scale2, offset2;
                    OfflineStoryBackdrop.Crop(1.5f, 16f / 9f, out scale2, out offset2);
                    Require(Mathf.Abs(scale.x - 1f) < 0.001f && Mathf.Abs(scale.y - 0.8466f) < 0.001f && Mathf.Abs(offset.y - 0.0767f) < 0.001f && offset.x == 0f
                        && Mathf.Abs(scale2.x - 0.84375f) < 0.001f && scale2.y == 1f && Mathf.Abs(offset2.x - 0.078125f) < 0.001f, "Crop wrong: " + scale + offset + " " + scale2 + offset2);
                    // A loaded skin without a background plane: the picture fills the screen instead, the skin is removed.
                    GameObject plain = new GameObject("PlainSkin");
                    plain.transform.SetParent(host.transform, false);
                    skins.Add(panel, plain);
                    SPTESL.Campaign noPlane = Campaign(panel, panelSkin);
                    AccessTools.Method(typeof(OfflineStoryBackdrop), "Place").Invoke(null, new object[] { win, noPlane, SpriteOf(dir) });
                    Require(skins.ContainsKey(panel) && skins[panel] != plain && skins[panel].name == "ModStoryBackdrop", "A skin without a plane should give the full-screen picture.");
                    UnityEngine.Object.DestroyImmediate(skins[panel]); skins.Remove(panel);
                    if (plain != null) UnityEngine.Object.DestroyImmediate(plain);
                    // End to end with the client's own Dark Brotherhood skin, through the client's own loader: the skin is
                    // loaded as the client loads it, and only its far background shows the picture.
                    string dbh = null;
                    foreach (SPTESL.Campaign story in SPTESL.GameManager.Instance.Config.Campaigns)   // the installed stories (the story service may not have listed them yet)
                        if (story != null && !string.IsNullOrEmpty(story.EpisodeSelectSkin) && !story.EpisodeSelectSkin.StartsWith(OfflineStoryBackdrop.Marker) && story.EpisodeSelectSkin.Contains("DBH")) dbh = story.EpisodeSelectSkin;
                    Require(dbh != null, "The Dark Brotherhood skin was not found in the stories.");
                    SPTESL.Campaign withSkin = Campaign(panel, OfflineStoryBackdrop.FromStory(dbh, panel, "wide.png", OfflineStoryBackdrop.PlacePanel, dir, "t/panel", image, problems));
                    string markerSkin = withSkin.EpisodeSelectSkin;
                    int before = calls;
                    run = null;
                    Require(!OfflineStoryBackdrop.LoadPrefix(win, withSkin, done, ref run) && run != null, "The hook did not take the panel story.");
                    Drain(run);
                    GameObject skinGo = skins.ContainsKey(panel) ? skins[panel] : null;
                    Renderer bgr = null;
                    if (skinGo != null) foreach (Renderer r in skinGo.GetComponentsInChildren<Renderer>(true)) if (r.name == "BG") bgr = r;
                    Require(calls == before + 1 && skinGo != null && skinGo.name.StartsWith("DBH") && bgr != null && withSkin.EpisodeSelectSkin == markerSkin,
                        "The client did not load the skin once, with the marker kept: calls " + (calls - before) + ", skin " + (skinGo == null ? "-" : skinGo.name));
                    Texture onPlane = bgr.sharedMaterial.GetTexture(OfflineStoryBackdrop.PanelSlot);
                    Require(onPlane != null && onPlane.width == 64 && onPlane.height == 36 && bgr.sharedMaterial.GetTextureScale(OfflineStoryBackdrop.PanelSlot).y < 1f
                        && skinGo.GetComponent<OfflineStoryBackdrop.MaterialOwner>() != null && skinGo.GetComponentInChildren<OfflineStoryBackdrop.BackdropFit>(true) == null,
                        "The picture is not on the skin's background plane.");
                    UnityEngine.Object.DestroyImmediate(skinGo); skins.Remove(panel);
                }
                finally {
                    if (host != null) UnityEngine.Object.DestroyImmediate(host);
                    foreach (int id in new int[] { wide, square, missing, installed, broken, gone, cut, panel }) OfflineStoryBackdrop.FromStory("", id, null, dir, "t", image, problems);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
            });
        }

        private static SPTESL.Campaign Campaign(int id, string skin)
        {
            SPTESL.Campaign c = new SPTESL.Campaign();
            c.ResourceId = new SPTESL.UniqueResourceId { Id = id, UniqueName = "MOD:frg16-test/" + id };
            c.EpisodeSelectSkin = skin;
            return c;
        }

        private static Sprite SpriteOf(string dir)
        {
            Texture2D t = new Texture2D(2, 2);
            t.LoadImage(File.ReadAllBytes(Path.Combine(dir, "wide.png")));
            return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f));
        }

        private static void Picture(string file, int w, int h)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color[] px = new Color[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = new Color((i % w) / (float)w, (i / w) / (float)h, 0.5f, 1f);
            t.SetPixels(px); t.Apply();
            File.WriteAllBytes(file, t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
        }

        private static void Drain(IEnumerator run)
        {
            for (int guard = 0; run != null && run.MoveNext() && guard < 10; guard++) { }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
