using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using Pixelplacement;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // FRG-17 hidden diagnostics (no input, no window): frames in pairs about 1 s apart, so moving premium layers show as a
    // difference between the two, and a list of every visible 3D card's material (premium-views.tsv).
    //   -Menu premium-collection: the collection filtered by a search word (the client's own search field), then the card
    //     detail popup of the first premium mod card (the collection's own left-click handler), then a second search, so the
    //     same card views show other cards (the reuse path: CardFullView.DisposeAssets puts the base material back).
    //   -Menu premium-match: a practice match whose step frames each get a second frame 1 s later.
    public static class OfflinePremiumDiagnostic
    {
        public static string FirstSearch = "housecarl", OwnPresetSearch = "draugr", SecondSearch = "aela";
        private static readonly StringBuilder views = new StringBuilder("label\tview\tactive\tmaterial\tshader\timage_tex\n");

        public static IEnumerator Pair(string prefix, string label)
        {
            yield return new WaitForEndOfFrame();
            OfflineStoryDiagnostic.Capture(prefix + label + "-0s.png");
            Views(prefix, label);
            yield return new WaitForSeconds(1f);
            yield return new WaitForEndOfFrame();
            OfflineStoryDiagnostic.Capture(prefix + label + "-1s.png");
        }

        public static void Views(string prefix, string label)
        {
            try
            {
                int n = 0;
                foreach (SPTESL.CardFullView v in UnityEngine.Object.FindObjectsOfType<SPTESL.CardFullView>())
                {
                    MeshRenderer r = v.CardBaseMeshRenderer;
                    if (r == null) continue;
                    Material m = r.sharedMaterial;
                    Texture t = m != null && m.HasProperty("_ImageTex") ? m.GetTexture("_ImageTex") : null;
                    views.Append(label).Append('\t').Append(n++).Append('\t').Append(v.gameObject.activeInHierarchy).Append('\t')
                        .Append(m == null ? "-" : m.name).Append('\t').Append(m == null || m.shader == null ? "-" : m.shader.name).Append('\t')
                        .Append(t == null ? "-" : t.name).Append('\n');
                }
                File.WriteAllText(prefix + "premium-views.tsv", views.ToString());
                Values(prefix);
            }
            catch (Exception e) { Debug.LogError("PREMIUM DIAGNOSTIC: views: " + e); }
        }

        // The live values of every premium mod material on screen (once per material): its mask texture and the shader
        // values a card's premium block can set, as the engine holds them (premium-values.tsv). Lets a check compare what
        // Forge wrote with what the game draws.
        private static readonly string[] Floats = { "_AddOverlayStrength", "_AddOverlayRadial", "_Brightness" };
        private static readonly string[] Vectors = { "_PanSpeed", "_HSVStrength", "_DistortionFocus", "_OverlayPan", "_OverlayTint", "_AddOverlayTint", "_AdditivePanTint" };
        private static readonly Dictionary<string, string> valueRows = new Dictionary<string, string>();

        private static void Values(string prefix)
        {
            foreach (SPTESL.CardFullView v in UnityEngine.Object.FindObjectsOfType<SPTESL.CardFullView>())
            {
                MeshRenderer r = v.CardBaseMeshRenderer;
                Material m = r == null ? null : r.sharedMaterial;
                if (m == null || m.shader == null || m.shader.name != "Card/Special/Premium" || valueRows.ContainsKey(m.name)) continue;
                StringBuilder row = new StringBuilder(m.name);
                Texture mask = m.HasProperty("_ImageMask") ? m.GetTexture("_ImageMask") : null;
                row.Append('\t').Append(mask == null ? "-" : mask.name + " " + mask.width + "x" + mask.height);
                foreach (string f in Floats)
                    row.Append('\t').Append(m.HasProperty(f) ? m.GetFloat(f).ToString("R", CultureInfo.InvariantCulture) : "-");
                foreach (string f in Vectors)
                {
                    if (!m.HasProperty(f)) { row.Append("\t-"); continue; }
                    Vector4 x = m.GetVector(f);
                    row.Append('\t').Append(x.x.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(x.y.ToString("R", CultureInfo.InvariantCulture))
                        .Append(',').Append(x.z.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(x.w.ToString("R", CultureInfo.InvariantCulture));
                }
                valueRows[m.name] = row.ToString();
            }
            StringBuilder all = new StringBuilder("material\tmask");
            foreach (string f in Floats) all.Append('\t').Append(f);
            foreach (string f in Vectors) all.Append('\t').Append(f);
            all.Append('\n');
            foreach (string row in valueRows.Values) all.Append(row).Append('\n');
            File.WriteAllText(prefix + "premium-values.tsv", all.ToString());
            Slots(prefix);
        }

        // The four moving texture slots of every premium material on screen (once per material): texture name, size, wrap
        // mode, tiling (scale) and offset (premium-slots.tsv), and how many views show it. Lets a check see a mod's own
        // textures (or the preset's) as the engine holds them, and that they repeat.
        public static readonly string[] MovingSlots = { "_Overlay", "_AddOverlay", "_AddPan", "_Distortion" };
        private static readonly Dictionary<string, string> slotRows = new Dictionary<string, string>();

        private static void Slots(string prefix)
        {
            Dictionary<string, int> shown = new Dictionary<string, int>();
            foreach (SPTESL.CardFullView v in UnityEngine.Object.FindObjectsOfType<SPTESL.CardFullView>())
            {
                MeshRenderer r = v.CardBaseMeshRenderer;
                Material m = r == null ? null : r.sharedMaterial;
                if (m == null || m.shader == null || m.shader.name != "Card/Special/Premium") continue;
                int k; shown.TryGetValue(m.name, out k); shown[m.name] = k + 1;
                if (slotRows.ContainsKey(m.name)) continue;
                StringBuilder row = new StringBuilder(m.name);
                foreach (string f in MovingSlots)
                {
                    Texture t = m.HasProperty(f) ? m.GetTexture(f) : null;
                    if (t == null) { row.Append("\t-"); continue; }
                    Vector2 sc = m.GetTextureScale(f), of = m.GetTextureOffset(f);
                    row.Append('\t').Append(t.name).Append(' ').Append(t.width).Append('x').Append(t.height).Append(' ').Append(t.wrapMode)
                        .Append(" scale=").Append(Num(sc.x)).Append(',').Append(Num(sc.y)).Append(" offset=").Append(Num(of.x)).Append(',').Append(Num(of.y));
                }
                slotRows[m.name] = row.ToString();
            }
            StringBuilder all = new StringBuilder("material");
            foreach (string f in MovingSlots) all.Append('\t').Append(f);
            all.Append("\tviews_now\n");
            foreach (KeyValuePair<string, string> row in slotRows)
            {
                int k; shown.TryGetValue(row.Key, out k);
                all.Append(row.Value).Append('\t').Append(k).Append('\n');
            }
            File.WriteAllText(prefix + "premium-slots.tsv", all.ToString());
        }

        private static string Num(float f) { return f.ToString("R", CultureInfo.InvariantCulture); }

        // Count test: frame time (mean and worst per 5 s) and memory (Unity's allocated and the managed heap) while the
        // diagnostic runs, in premium-perf.tsv. Hidden batch-mode runs draw offscreen, so the numbers compare runs with each
        // other (premium on against off on the same build and copy), not with a player's window.
        public static IEnumerator Perf(string prefix)
        {
            StringBuilder tsv = new StringBuilder("seconds\tframes\tmean_ms\tmax_ms\tunity_allocated_mb\tmanaged_mb\tmaterials\ttextures\n");
            float start = Time.realtimeSinceStartup, windowStart = start, max = 0f; int frames = 0;
            while (true)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime * 1000f; frames++; if (dt > max) max = dt;
                float now = Time.realtimeSinceStartup;
                if (now - windowStart < 5f) continue;
                tsv.Append((now - start).ToString("0")).Append('\t').Append(frames).Append('\t').Append(((now - windowStart) * 1000f / frames).ToString("0.0"))
                   .Append('\t').Append(max.ToString("0.0")).Append('\t').Append((UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576.0).ToString("0.0"))
                   .Append('\t').Append((GC.GetTotalMemory(false) / 1048576.0).ToString("0.0"))
                   .Append('\t').Append(Resources.FindObjectsOfTypeAll<Material>().Length).Append('\t').Append(Resources.FindObjectsOfTypeAll<Texture2D>().Length).Append('\n');
                try { File.WriteAllText(prefix + "premium-perf.tsv", tsv.ToString()); } catch (Exception) { }
                windowStart = now; max = 0f; frames = 0;
            }
        }

        // Count test in the collection: one search showing a page of count-test cards, held for 40 s, with a frame pair.
        public static IEnumerator CountCollection(string prefix)
        {
            yield return new WaitForSeconds(4f);
            SPTESL.MainMenuCardCollection collection = UnityEngine.Object.FindObjectOfType<SPTESL.MainMenuCardCollection>();
            if (collection == null) { Debug.LogError("PREMIUM DIAGNOSTIC: no collection"); Done(prefix); yield break; }
            yield return Search(collection, "count");
            yield return Pair(prefix, "count-collection");
            yield return new WaitForSeconds(40f);
            Views(prefix, "count-collection-end");
            Done(prefix);
        }

        public static IEnumerator Collection(string prefix)
        {
            yield return new WaitForSeconds(4f);
            SPTESL.MainMenuCardCollection collection = UnityEngine.Object.FindObjectOfType<SPTESL.MainMenuCardCollection>();
            if (collection == null) { Debug.LogError("PREMIUM DIAGNOSTIC: no collection"); Done(prefix); yield break; }
            yield return Search(collection, FirstSearch);
            yield return Pair(prefix, "collection");
            SPTESL.DeckCard pick = null;
            foreach (SPTESL.DeckCard c in UnityEngine.Object.FindObjectsOfType<SPTESL.DeckCard>())
            {
                Card card = c.isActiveAndEnabled ? GameManager.Instance.GetCard(c.GetCardId) : null;
                if (card != null && c.IsPremium && card.Image != null && card.Image.StartsWith(OfflineMods.ImagePrefix, StringComparison.OrdinalIgnoreCase)) { pick = c; break; }
            }
            if (pick == null) Debug.LogError("PREMIUM DIAGNOSTIC: no premium mod card shown for \"" + FirstSearch + "\"");
            else
            {
                Debug.Log("PREMIUM DIAGNOSTIC: card detail of " + GameManager.Instance.GetCard(pick.GetCardId).Name + " (premium)");
                AccessTools.Method(typeof(SPTESL.MainMenuCardCollection), "HandleDeckCardPressed").Invoke(collection, new object[] { pick, false });
                yield return new WaitForSeconds(3f);
                yield return Pair(prefix, "detail");
                try
                {   // the popup's own close button (as a click on its X)
                    UIPopupWindow popup = Singleton<WinManager>.Instance.Popup;
                    UnityEngine.UI.Button close = (UnityEngine.UI.Button)AccessTools.Field(typeof(UIPopupWindow), "_buttonClose").GetValue(popup);
                    if (close != null && close.isActiveAndEnabled) close.onClick.Invoke(); else popup.Hide();
                    Debug.Log("PREMIUM DIAGNOSTIC: card detail closed");
                }
                catch (Exception e) { Debug.LogError("PREMIUM DIAGNOSTIC: popup: " + e.Message); }
                yield return new WaitForSeconds(3f);
            }
            yield return Search(collection, OwnPresetSearch);
            yield return Pair(prefix, "collection-own-preset");
            yield return Search(collection, SecondSearch);
            yield return Pair(prefix, "reuse");
            yield return Search(collection, FirstSearch);
            yield return Pair(prefix, "again");
            Done(prefix);
        }

        // A clip: the collection searched for the test card, then 90 frames on a fixed 30 fps game clock
        // (Time.captureFramerate), so the shader's _Time advances exactly 1/30 s per frame however long a capture takes.
        // With TESL_PREMIUM_SEARCH set to words separated by ';' (a survey), each word gets its own search and 60 frames
        // (clip-<word>-NNN.png), and premium-views.tsv lists each page's materials under the label clip-<word>.
        public static IEnumerator Clip(string prefix)
        {
            yield return new WaitForSeconds(4f);
            SPTESL.MainMenuCardCollection collection = UnityEngine.Object.FindObjectOfType<SPTESL.MainMenuCardCollection>();
            if (collection == null) { Debug.LogError("PREMIUM DIAGNOSTIC: no collection"); Done(prefix); yield break; }
            string list = Environment.GetEnvironmentVariable("TESL_PREMIUM_SEARCH");
            string[] words = string.IsNullOrEmpty(list) ? new string[] { FirstSearch } : list.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            bool survey = !string.IsNullOrEmpty(list);
            foreach (string word in words)
            {
                yield return Search(collection, word);
                yield return new WaitForSeconds(2f);
                string label = survey ? "clip-" + word : "clip";
                int copies;
                if (int.TryParse(Environment.GetEnvironmentVariable("TESL_PREMIUM_COPIES") ?? "", out copies) && copies > 1)
                    yield return Copies(prefix, copies);
                Views(prefix, label);
                Time.captureFramerate = 30;
                int count = survey ? 60 : 90;
                for (int i = 0; i < count; i++)
                {
                    yield return new WaitForEndOfFrame();
                    OfflineStoryDiagnostic.Capture(prefix + label + "-" + i.ToString("000") + ".png");
                }
                Time.captureFramerate = 0;
            }
            Done(prefix);
        }

        // Count test for one card (TESL_PREMIUM_COPIES=n): the first premium mod card shown gets n-1 more views beside it
        // (copies of its card view, 2 rows of 5), and each copy asks the asset catalog for the card's premium material the
        // way the client does (LoadAssetFromPathAsync of its premium path). premium-count.tsv: views showing that material,
        // and how many Material and Texture2D objects carry the card's name (its premium material; its art, mask and own
        // textures), against all materials and textures loaded.
        private static IEnumerator Copies(string prefix, int n)
        {
            SPTESL.DeckCard pick = null; Card card = null;
            foreach (SPTESL.DeckCard c in UnityEngine.Object.FindObjectsOfType<SPTESL.DeckCard>())
            {
                Card k = c.isActiveAndEnabled ? GameManager.Instance.GetCard(c.GetCardId) : null;
                if (k != null && c.IsPremium && k.Image != null && k.Image.StartsWith(OfflineMods.ImagePrefix, StringComparison.OrdinalIgnoreCase)) { pick = c; card = k; break; }
            }
            SPTESL.CardFullView view = pick == null ? null : pick.GetComponentInChildren<SPTESL.CardFullView>();
            if (view == null || view.CardBaseMeshRenderer == null) { Debug.LogError("PREMIUM DIAGNOSTIC: copies: no premium mod card view"); yield break; }
            Vector3 size = view.CardBaseMeshRenderer.bounds.size;
            string path = OfflinePremiumArt.MaterialPath(card.Image);
            for (int i = 1; i < n; i++)
            {
                GameObject copy = (GameObject)UnityEngine.Object.Instantiate(view.gameObject, view.transform.parent);
                copy.transform.position = view.transform.position + new Vector3(size.x * 1.05f * (i % 5), -size.y * 1.05f * (i / 5), 0f);
                AssetBundles.AssetBundleLoadAssetOperation op = null;
                try { op = AssetCatalog.Instance.LoadAssetFromPathAsync(path, typeof(Material), "mat"); }
                catch (Exception e) { Debug.LogError("PREMIUM DIAGNOSTIC: copies: " + e.Message); }
                while (op != null && !op.IsDone()) yield return null;
                Material m = op == null ? null : op.GetAsset<Material>();
                MeshRenderer r = copy.GetComponent<SPTESL.CardFullView>().CardBaseMeshRenderer;
                if (m != null && r != null) r.sharedMaterial = m;
            }
            yield return new WaitForSeconds(1f);
            string slug = System.IO.Path.GetFileName(card.Image), matName = slug + "_premium";
            Material shown = view.CardBaseMeshRenderer.sharedMaterial;
            int views = 0, mats = 0, texs = 0;
            foreach (SPTESL.CardFullView v in UnityEngine.Object.FindObjectsOfType<SPTESL.CardFullView>())
                if (v.CardBaseMeshRenderer != null && v.CardBaseMeshRenderer.sharedMaterial == shown) views++;
            Material[] allMats = Resources.FindObjectsOfTypeAll<Material>();
            Texture2D[] allTex = Resources.FindObjectsOfTypeAll<Texture2D>();
            StringBuilder names = new StringBuilder();
            foreach (Material m in allMats) if (m.name.StartsWith(matName, StringComparison.OrdinalIgnoreCase)) mats++;
            foreach (Texture2D t in allTex)
                if (t.name.StartsWith(slug, StringComparison.OrdinalIgnoreCase)) { texs++; names.Append(names.Length == 0 ? "" : ",").Append(t.name); }
            File.WriteAllText(prefix + "premium-count.tsv", "card\t" + card.Image + "\nviews_showing_its_material\t" + views + "\nmaterials_named_" + matName + "\t" + mats
                + "\ntextures_named_" + slug + "*\t" + texs + "\t" + names + "\nall_materials\t" + allMats.Length + "\nall_textures\t" + allTex.Length + "\nserved\t" + OfflinePremiumArt.Served + "\n");
            Debug.Log("PREMIUM DIAGNOSTIC: copies " + n + ", views " + views + ", materials " + mats + ", textures " + texs);
        }

        private static IEnumerator Search(SPTESL.MainMenuCardCollection collection, string word)
        {
            try { collection.SearchTextFilter.SearchInput.text = word; Debug.Log("PREMIUM DIAGNOSTIC: search \"" + word + "\""); }
            catch (Exception e) { Debug.LogError("PREMIUM DIAGNOSTIC: search: " + e.Message); }
            yield return new WaitForSeconds(4f);
        }

        private static void Done(string prefix)
        {
            Debug.Log("PREMIUM DIAGNOSTIC: done; premium materials served " + OfflinePremiumArt.Served);
            File.WriteAllText(prefix + "premium-done.txt", "served\t" + OfflinePremiumArt.Served + "\n");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }
    }
}
