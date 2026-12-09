using System;
using System.Collections.Generic;
using System.IO;
using AssetBundles;
using FullSerializer;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // FRG-17: premium (animated) art for mod cards, in the game's own premium look.
    //
    // A premium copy of a card is drawn with a per-card Material on the shader Card/Special/Premium: cloud, fire, snow,
    // electric and light layers that pan and distort over the art (_ImageTex), weighted per layer by the four channels of
    // _ImageMask. The client asks for it as  GetPremiumCardDataPath(card.Image) + file name + "_premium"  (the image's
    // directory lowercased + "/Premium/"), so a mod card asks for "mods/<mod>/Premium/<slug>_premium". Without this, that
    // path is not in the asset map: AssetCatalog logs an error and the card keeps its normal face under the premium frame.
    //
    // Here that request is answered with a copy of an original card's premium material (the preset) whose _ImageTex is
    // the mod card's own art (the same texture as its normal face: the art file is never changed), with the author's mask
    // or a soft default mask, and any values the author set. The client then puts it on the card, sets the card's own art
    // placement (_CardImageScale/Adjust*) and puts the base material back when the view is reused (CardFullView).
    //
    // The card's JSON may hold a "premium" block (all keys optional):
    //   "premium": { "preset": "<original card's name or unique name>", "mask": "art/<file>.png",
    //                "values": { "_UPanSpeed": 0.02, "_PanSpeed": [0, -0.06, 0.5, 0.1], "_OverlayTint": [1, 1, 1, 1] },
    //                "textures": { "overlay": "art/<slug>-premium-overlay.png", "light": "...", "pan": "...", "ripple": "...",
    //                              "tiling": { "overlay": [2, 1], "light": [3, 3, 0.5, 0] } },
    //                "off": false }
    // "textures" (FRG-17, make their own): a mod's own pictures for the four moving slots, in place of the preset's:
    //   overlay = _Overlay (drifting clouds/smoke; needs transparency), light = _AddOverlay (added light and sparkles),
    //   pan = _AddPan (colour shift and panning light), ripple = _Distortion (a red/green flow map that warps the art).
    // Each is loaded once per card, repeating (the shader scrolls and spins them past their edges), mipmapped. "tiling"
    // sets a slot's [scale x, scale y] or [scale x, scale y, offset x, offset y]; without it the slot keeps the preset's.
    // A slot whose file is missing, outside the mod, unreadable, not square, not a power of two (16-2048) or, for the
    // overlay, without any transparency keeps the preset's texture, with one log line; the card is never refused for it.
    // Without a block (or without "preset") the card gets DefaultPreset. "off": true keeps today's look (normal face).
    // An unknown preset, a missing mask file or a preset material that does not load fall back to today's look, with a
    // problem in the mod report and no exception.
    //
    // Left open for animated sources (FRG-17 B, video): Spec keeps one entry per card image and MaterialFor hands out one
    // material per card, so a later VideoPlayer (MaterialOverride on the shown renderer, targetMaterialProperty
    // "_ImageTex") or a frame atlas can be added per card without changing the request path.
    public static class OfflinePremiumArt
    {
        // Default: Cartel Arcanist's premium layers (clouds with white and blue electric light), weighted by a soft
        // edge mask so the effect stays at the card's edges, away from the subject in the centre.
        public const string DefaultPreset = "Cartel Arcanist";
        public const string MaskSuffix = "#premium-mask";

        public sealed class Spec
        {
            public string Mod, Image, ArtFile, Preset, PresetPath, MaskFile;
            public Dictionary<string, fsData> Values = new Dictionary<string, fsData>();
            public Dictionary<string, string> TextureFiles = new Dictionary<string, string>();   // shader slot -> file
            public Dictionary<string, Vector4> Tiling = new Dictionary<string, Vector4>();        // shader slot -> scale.xy, offset.xy
        }

        // The block's slot words and the shader's texture slots they fill.
        public static readonly string[,] TextureSlots = { { "overlay", "_Overlay" }, { "light", "_AddOverlay" }, { "pan", "_AddPan" }, { "ripple", "_Distortion" } };
        public static string ShaderSlot(string word)
        {
            for (int i = 0; i < TextureSlots.GetLength(0); i++) if (string.Equals(TextureSlots[i, 0], word, StringComparison.OrdinalIgnoreCase)) return TextureSlots[i, 1];
            return null;
        }

        private static readonly Dictionary<string, Spec> specs = new Dictionary<string, Spec>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Material> made = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> presetPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static Texture2D defaultMask;
        private static readonly Dictionary<string, Texture2D> slotTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> slotRefused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static int Served, SlotLoads;

        public static int Count { get { return specs.Count; } }
        public static Spec SpecFor(string image) { Spec s; return image != null && specs.TryGetValue(image, out s) ? s : null; }

        // The original premium material of an original card (by display name or unique name), as the client builds it.
        public static string PresetPath(GameConfiguration config, string preset)
        {
            if (string.IsNullOrEmpty(preset)) return null;
            string path;
            if (presetPaths.TryGetValue(preset, out path)) return path;
            path = null;
            if (config != null && config.CardCollection != null)
                foreach (CardSet set in config.CardCollection)
                {
                    if (set == null || set.Cards == null) continue;
                    foreach (Card c in set.Cards)
                        if (c != null && !string.IsNullOrEmpty(c.Image) && !c.Image.StartsWith(OfflineMods.ImagePrefix, StringComparison.OrdinalIgnoreCase)
                            && (string.Equals(c.Name, preset, StringComparison.OrdinalIgnoreCase) || string.Equals(c.ResourceId.UniqueName, preset, StringComparison.OrdinalIgnoreCase)))
                        { path = MaterialPath(c.Image); break; }
                    if (path != null) break;
                }
            presetPaths[preset] = path;
            return path;
        }

        // CardAssetManager.GetPremiumCardDataPath + Path.GetFileName(image) + "_premium" (CardPremiumMaterialAssetManager).
        public static string MaterialPath(string image)
        {
            return Path.GetDirectoryName(image).ToLower().Replace("\\", "/") + "/Premium/" + Path.GetFileName(image) + "_premium";
        }

        // The card image a premium material request is for, or null when the path is not a mod card's premium material.
        public static string ImageFor(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith(OfflineMods.ImagePrefix, StringComparison.OrdinalIgnoreCase)) return null;
            int i = path.LastIndexOf("/Premium/", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            string name = path.Substring(i + "/Premium/".Length);
            if (name.Length <= "_premium".Length || !name.EndsWith("_premium", StringComparison.OrdinalIgnoreCase) || name.IndexOf('/') >= 0) return null;
            return path.Substring(0, i) + "/" + name.Substring(0, name.Length - "_premium".Length);
        }

        // Called for each mod card with art. Returns a problem text, or null.
        public static string Register(GameConfiguration config, string mod, string dir, Card card, string artFile, Dictionary<string, fsData> raw)
        {
            Spec s = new Spec { Mod = mod, Image = card.Image, ArtFile = artFile, Preset = DefaultPreset };
            if (raw != null && raw.ContainsKey("premium") && raw["premium"].IsDictionary)
            {
                Dictionary<string, fsData> p = raw["premium"].AsDictionary;
                if (p.ContainsKey("off") && p["off"].IsBool && p["off"].AsBool) return null;
                if (p.ContainsKey("preset") && p["preset"].IsString && p["preset"].AsString.Trim() != "") s.Preset = p["preset"].AsString.Trim();
                if (p.ContainsKey("mask") && p["mask"].IsString)
                {
                    string mask = Path.GetFullPath(Path.Combine(dir, p["mask"].AsString));
                    if (!Inside(dir, mask))
                        return card.ResourceId.UniqueName + ": premium mask " + p["mask"].AsString + " is outside the mod's folder (normal face kept)";
                    if (!File.Exists(mask))
                        return card.ResourceId.UniqueName + ": premium mask " + p["mask"].AsString + " not found (normal face kept)";
                    s.MaskFile = mask;
                }
                if (p.ContainsKey("values") && p["values"].IsDictionary)
                    foreach (KeyValuePair<string, fsData> v in p["values"].AsDictionary) s.Values[v.Key] = v.Value;
                if (p.ContainsKey("textures") && p["textures"].IsDictionary) ReadTextures(s, dir, card.ResourceId.UniqueName, p["textures"].AsDictionary);
            }
            s.PresetPath = PresetPath(config, s.Preset);
            if (s.PresetPath == null) return card.ResourceId.UniqueName + ": premium preset \"" + s.Preset + "\" is not an original card (normal face kept)";
            specs[s.Image] = s;
            made.Remove(s.Image);
            foreach (string slot in new string[] { "_Overlay", "_AddOverlay", "_AddPan", "_Distortion" })
            { slotTextures.Remove(s.Image + "#premium" + slot); slotRefused.Remove(s.Image + "#premium" + slot); }
            return null;
        }

        // True when file lies inside the mod's folder dir: its full path starts with dir's full path plus a separator, so
        // "../<mod>-other/x.png" (a sibling folder whose name starts with the mod's) and "../x.png" are outside.
        public static bool Inside(string dir, string file)
        {
            return OfflineModPaths.Inside(dir, file);   // ENG-138: one rule for every mod loader
        }

        private static void ReadTextures(Spec s, string dir, string name, Dictionary<string, fsData> t)
        {
            foreach (KeyValuePair<string, fsData> e in t)
            {
                if (string.Equals(e.Key, "tiling", StringComparison.OrdinalIgnoreCase)) continue;
                string slot = ShaderSlot(e.Key);
                if (slot == null || !e.Value.IsString) { Debug.LogWarning("OFFLINE MODS: " + name + ": premium texture \"" + e.Key + "\" is not overlay, light, pan or ripple (ignored)"); continue; }
                string file = Path.GetFullPath(Path.Combine(dir, e.Value.AsString));
                if (!Inside(dir, file))
                { Debug.LogWarning("OFFLINE MODS: " + name + ": premium " + e.Key + " texture " + e.Value.AsString + " is outside the mod's folder (the preset's is kept)"); continue; }
                if (!File.Exists(file))
                { Debug.LogWarning("OFFLINE MODS: " + name + ": premium " + e.Key + " texture " + e.Value.AsString + " not found (the preset's is kept)"); continue; }
                s.TextureFiles[slot] = file;
            }
            if (!t.ContainsKey("tiling") || !t["tiling"].IsDictionary) return;
            foreach (KeyValuePair<string, fsData> e in t["tiling"].AsDictionary)
            {
                string slot = ShaderSlot(e.Key);
                List<fsData> v = e.Value.IsList ? e.Value.AsList : null;
                if (slot == null || v == null || (v.Count != 2 && v.Count != 4)) { Debug.LogWarning("OFFLINE MODS: " + name + ": premium tiling for \"" + e.Key + "\" must be [x, y] or [x, y, offset x, offset y] (ignored)"); continue; }
                float[] f = new float[4];
                for (int i = 0; i < v.Count; i++) f[i] = v[i].IsInt64 ? v[i].AsInt64 : v[i].IsDouble ? (float)v[i].AsDouble : 0f;
                s.Tiling[slot] = new Vector4(f[0], f[1], f[2], f[3]);
            }
        }

        // A mod's own texture for one moving slot, loaded once per card (cached by card image and slot), repeating and
        // mipmapped; null (the preset's texture stays) when it fails the checks, logged once.
        public static Texture2D SlotTexture(Spec s, string slot)
        {
            string file, key = s.Image + "#premium" + slot;
            if (!s.TextureFiles.TryGetValue(slot, out file)) return null;
            Texture2D tex;
            if (slotTextures.TryGetValue(key, out tex) && tex != null) return tex;
            if (slotRefused.Contains(key)) return null;
            string why = null;
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            try { if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(file), false)) why = "is not a readable image"; }
            catch (Exception e) { why = "could not be read (" + e.Message + ")"; }
            int w = tex.width, h = tex.height;
            if (why == null && (w != h || w < 16 || w > 2048 || (w & (w - 1)) != 0)) why = "is " + w + "x" + h + "; it must be square, a power of two from 16 to 2048";
            if (why == null && slot == "_Overlay")
            {
                bool clear = false;
                foreach (Color32 c in tex.GetPixels32()) if (c.a < 250) { clear = true; break; }
                if (!clear) why = "has no transparency; the overlay's alpha says where it covers the art";
            }
            if (why != null)
            {
                slotRefused.Add(key);
                UnityEngine.Object.Destroy(tex);
                Debug.LogWarning("OFFLINE MODS: premium " + slot + " texture for " + s.Image + " " + why + " (the preset's is kept): " + file);
                return null;
            }
            tex.name = Path.GetFileNameWithoutExtension(file);
            tex.wrapMode = TextureWrapMode.Repeat;   // the shader scrolls and spins these past their edges
            tex.Apply(true, false);
            if (w % 4 == 0) tex.Compress(false);
            tex.Apply(false, true);
            slotTextures[key] = tex;
            SlotLoads++;
            return tex;
        }

        // Puts a card's own moving textures and tiling on its material; slots without one keep the preset's.
        public static void ApplyTextures(Material m, Spec s)
        {
            for (int i = 0; i < TextureSlots.GetLength(0); i++)
            {
                string slot = TextureSlots[i, 1];
                if (!m.HasProperty(slot)) continue;
                Texture2D t = SlotTexture(s, slot);
                if (t != null) m.SetTexture(slot, t);
                Vector4 tiling;
                if (s.Tiling.TryGetValue(slot, out tiling))
                {
                    m.SetTextureScale(slot, new Vector2(tiling.x, tiling.y));
                    m.SetTextureOffset(slot, new Vector2(tiling.z, tiling.w));
                }
            }
        }

        // The LoadAssetFromPathAsync prefix's branch: true when the request was answered.
        public static bool Serve(string path, Type type, ref AssetBundleLoadAssetOperation result)
        {
            if (type == null || !typeof(Material).IsAssignableFrom(type)) return false;
            string image = ImageFor(path);
            Spec s;
            if (image == null || !specs.TryGetValue(image, out s)) return false;
            result = new PremiumOperation(s);
            return true;
        }

        public sealed class PremiumOperation : AssetBundleLoadAssetOperation
        {
            private readonly Spec spec;
            private readonly AssetBundleLoadAssetOperation baseOp;
            private bool logged;
            public PremiumOperation(Spec spec)
            {
                this.spec = spec;
                Material ready;
                if (made.TryGetValue(spec.Image, out ready) && ready != null) return;
                try { baseOp = AssetCatalog.Instance.LoadAssetFromPathAsync(spec.PresetPath, typeof(Material), "mat"); }
                catch (Exception e) { Debug.LogError("OFFLINE MODS: premium preset " + spec.Preset + " for " + spec.Image + " did not load: " + e.Message); }
            }
            public override bool Update() { return baseOp != null && !baseOp.IsDone(); }
            public override bool IsDone() { return baseOp == null || baseOp.IsDone(); }
            public override T GetAsset<T>()
            {
                Material m = MaterialFor(spec, baseOp);
                if (m != null && !logged) { logged = true; Served++; Debug.Log("OFFLINE MODS: premium material for " + spec.Image + " (preset " + spec.Preset + (spec.MaskFile != null ? ", own mask" : ", default mask") + ")"); }
                return m as T;
            }
        }

        // One material per card image, made once from the preset; null (the client keeps the normal face) if anything fails.
        private static Material MaterialFor(Spec s, AssetBundleLoadAssetOperation baseOp)
        {
            Material m;
            if (made.TryGetValue(s.Image, out m) && m != null) return m;
            if (baseOp == null || !baseOp.IsDone()) return null;
            try
            {
                Material source = baseOp.GetAsset<Material>();
                if (source == null) { Debug.LogWarning("OFFLINE MODS: premium preset material missing for " + s.Image + ": " + s.PresetPath); return null; }
                m = new Material(source);
                m.name = Path.GetFileName(s.Image) + "_premium";
                m.SetTexture("_ImageTex", OfflineMods.TextureFor(s.Image, s.ArtFile));
                m.SetTextureScale("_ImageTex", Vector2.one); m.SetTextureOffset("_ImageTex", Vector2.zero);
                if (m.HasProperty("_ImageMask")) m.SetTexture("_ImageMask", s.MaskFile != null ? OfflineMods.TextureFor(s.Image + MaskSuffix, s.MaskFile) : DefaultMask());
                foreach (KeyValuePair<string, fsData> v in s.Values) SetValue(m, s.Image, v.Key, v.Value);
                ApplyTextures(m, s);
                made[s.Image] = m;
                return m;
            }
            catch (Exception e) { Debug.LogError("OFFLINE MODS: premium material for " + s.Image + " not made: " + e.Message); return null; }
        }

        private static void SetValue(Material m, string image, string name, fsData v)
        {
            if (!m.HasProperty(name)) { Debug.LogWarning("OFFLINE MODS: premium value " + name + " is not a premium shader property (" + image + ")"); return; }
            if (v.IsDouble || v.IsInt64) { m.SetFloat(name, v.IsInt64 ? v.AsInt64 : (float)v.AsDouble); return; }
            if (v.IsList && v.AsList.Count == 4)
            {
                float[] f = new float[4];
                for (int i = 0; i < 4; i++) { fsData e = v.AsList[i]; f[i] = e.IsInt64 ? e.AsInt64 : e.IsDouble ? (float)e.AsDouble : 0f; }
                if (name.EndsWith("Tint") || name.EndsWith("Color") || name.StartsWith("_CardColor")) m.SetColor(name, new Color(f[0], f[1], f[2], f[3]));
                else m.SetVector(name, new Vector4(f[0], f[1], f[2], f[3]));
                return;
            }
            Debug.LogWarning("OFFLINE MODS: premium value " + name + " must be a number or 4 numbers (" + image + ")");
        }

        // A soft edge mask (all four layer channels): 0 inside an oval around the centre, rising to 0.6 at the edges.
        public static Texture2D DefaultMask()
        {
            if (defaultMask != null) return defaultMask;
            const int n = 128;
            Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            tex.name = "everlasting-premium-default-mask"; tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x - (n - 1) / 2f) / (n / 2f), dy = (y - (n - 1) / 2f) / (n / 2f);
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    byte a = (byte)(Mathf.Clamp01((r - 0.55f) / 0.5f) * 0.6f * 255f);
                    px[y * n + x] = new Color32(a, a, a, a);
                }
            tex.SetPixels32(px); tex.Apply(false, false);   // kept readable: the engine test checks it
            defaultMask = tex;
            return tex;
        }
    }
}
