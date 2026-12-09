using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace OfflineEngine
{
    // FRG-16: a mod story's own picture as the background of its episode screen (EpisodeSelectWin). The client loads a
    // story's EpisodeSelectSkin with Resources.LoadAsync and puts the prefab under the window; for a mod story with a
    // "background" picture, this hook builds that object from the picture instead. Without the hook (or if the picture
    // can't be loaded) the client finds nothing for the marker and shows its plain episode screen, as for a story without
    // a skin.
    public static class OfflineStoryBackdrop
    {
        public const string Marker = "everlasting-mod-backdrop:";   // never a resource path, so Resources.LoadAsync finds nothing
        private sealed class Picture { public string Asset, File, Fallback; public bool Panel; }
        public const string PlaceScreen = "screen", PlacePanel = "panel";   // story.json "background_place" (default screen)
        private static readonly Dictionary<int, Picture> pictures = new Dictionary<int, Picture>();
        private static FieldInfo skinsField;
        private static bool unavailable;   // the client lacks the members the hook needs: stories keep their skins

        public static void Install(Harmony harmony)
        {
            MethodInfo load = AccessTools.Method(typeof(EpisodeSelectWin), "LoadCustomSkin");
            skinsField = AccessTools.Field(typeof(EpisodeSelectWin), "_customSkins");
            if (load == null || skinsField == null)
            {   // cosmetic: a client without these members keeps its plain episode screen
                Debug.LogWarning("OFFLINE STORIES: story backgrounds off; the client has no " + (load == null ? "EpisodeSelectWin.LoadCustomSkin" : "EpisodeSelectWin._customSkins"));
                unavailable = true;
                return;
            }
            harmony.Patch(load, new HarmonyMethod(typeof(OfflineStoryBackdrop).GetMethod("LoadPrefix")), null, null, null, null);
        }

        // A story's "background" value: a picture file in the story folder. Returns the skin to store: the marker for a
        // usable picture, else the skin it had. `image` registers the file as mod art and returns its asset path (null if
        // the file is missing, with a problem added).
        public static string FromStory(string skin, int campaignId, string background, string storyDir, string key, Func<string, string> image, List<string> problems)
        {
            return FromStory(skin, campaignId, background, PlaceScreen, storyDir, key, image, problems);
        }

        // `place`: "screen" (the picture fills the screen in place of the skin) or "panel" (the story's skin stays as the
        // client draws it, and only its far background is the picture). A story without a skin always fills the screen.
        public static string FromStory(string skin, int campaignId, string background, string place, string storyDir, string key, Func<string, string> image, List<string> problems)
        {
            pictures.Remove(campaignId);   // a story reloaded without a picture loses its old one
            if (string.IsNullOrEmpty(background) || unavailable) return skin;
            if (background.StartsWith("asset:", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add(key + ": background must be a picture file in the story folder");
                return skin;
            }
            if (place != null && place != PlaceScreen && place != PlacePanel)
            {
                problems.Add(key + ": background_place must be \"" + PlaceScreen + "\" or \"" + PlacePanel + "\"");
                place = PlaceScreen;
            }
            string asset = image(background);
            if (asset == null) return skin;
            pictures[campaignId] = new Picture { Asset = asset, File = Path.Combine(storyDir, background), Fallback = skin ?? "",
                Panel = place == PlacePanel && !string.IsNullOrEmpty(skin) };
            return Marker + asset;
        }

        private static FieldInfo SkinsField()
        {
            if (skinsField == null) skinsField = AccessTools.Field(typeof(EpisodeSelectWin), "_customSkins");
            return skinsField;
        }

        public static bool Has(int campaignId) { return pictures.ContainsKey(campaignId); }
        public static string AssetFor(int campaignId) { Picture p; return pictures.TryGetValue(campaignId, out p) ? p.Asset : null; }
        public static bool BehindPanel(int campaignId) { Picture p; return pictures.TryGetValue(campaignId, out p) && p.Panel; }

        // Every skin but the marker goes to the client untouched (nothing is read or drawn for stories without a picture).
        // The picture is read before the hook takes over; if it is missing or unreadable, the story gets back the skin it
        // would have had without a picture, and the client loads that as usual (or shows its plain screen for none).
        public static bool LoadPrefix(EpisodeSelectWin __instance, SPTESL.Campaign campaignContent, Action onLoadComplete, ref IEnumerator __result)
        {
            if (campaignContent == null || campaignContent.EpisodeSelectSkin == null || !campaignContent.EpisodeSelectSkin.StartsWith(Marker, StringComparison.Ordinal)) return true;
            int id = campaignContent.ResourceId.Id;
            Picture p;
            Sprite sprite = null;
            string why = null;
            if (!pictures.TryGetValue(id, out p)) why = "no picture was loaded for it";
            else
                try
                {
                    why = NotAPicture(p.File);
                    if (why == null) sprite = OfflineMods.SpriteFor(p.Asset, p.File);
                    if (sprite != null && (sprite.texture.width < 16 || sprite.texture.height < 16))
                    {   // the engine's image loader turns unreadable data into a tiny placeholder instead of failing
                        why = "the picture could not be read (" + sprite.texture.width + "x" + sprite.texture.height + ")";
                        sprite = null;
                    }
                }
                catch (Exception e) { why = e.Message; }
            if (sprite == null)
            {
                string fallback = p == null ? "" : p.Fallback;
                Debug.LogWarning("OFFLINE STORIES: episode screen background for " + campaignContent.ResourceId.UniqueName + " not shown (" + why + "); showing "
                    + (fallback.Length == 0 ? "the plain episode screen" : "its skin " + fallback));
                campaignContent.EpisodeSelectSkin = fallback;   // later visits go straight to the client
                pictures.Remove(id);
                if (fallback.Length > 0) return true;           // the client loads the skin itself
                __result = Done(onLoadComplete);
                return false;
            }
            __result = p.Panel ? BehindPanel(__instance, campaignContent, p.Fallback, sprite, onLoadComplete) : Build(__instance, campaignContent, sprite, onLoadComplete);
            return false;
        }

        // "panel": the client's own loader loads the story's skin (the marker is swapped for the skin while it starts, so
        // this hook lets it through), then the picture goes onto the skin's far background. The callback comes once.
        internal static IEnumerator BehindPanel(EpisodeSelectWin win, SPTESL.Campaign campaign, string skin, Sprite sprite, Action onLoadComplete)
        {
            string marker = campaign.EpisodeSelectSkin;
            IEnumerator inner = null;
            bool called = false;
            Action done = delegate {
                if (called) return;
                called = true;
                Place(win, campaign, sprite);
                onLoadComplete();
            };
            campaign.EpisodeSelectSkin = skin;
            try { inner = (IEnumerator)AccessTools.Method(typeof(EpisodeSelectWin), "LoadCustomSkin").Invoke(win, new object[] { campaign, done }); }
            catch (Exception e) { Debug.LogError("OFFLINE STORIES: the skin " + skin + " for " + campaign.ResourceId.UniqueName + " did not start loading: " + e); }
            bool restored = inner == null;
            if (restored) campaign.EpisodeSelectSkin = marker;
            while (true)
            {
                bool more;
                try { more = inner != null && inner.MoveNext(); }
                catch (Exception e) { Debug.LogError("OFFLINE STORIES: the skin " + skin + " for " + campaign.ResourceId.UniqueName + " failed to load: " + e); more = false; }
                finally { if (!restored) { campaign.EpisodeSelectSkin = marker; restored = true; } }   // the loader has read the skin by now
                if (!more) break;
                yield return inner.Current;
            }
            done();   // a loader that ended without calling back
        }

        // Puts the picture on the loaded skin's far background ("BG", the opaque plane with a "_Diffuse" texture), cropped
        // to that plane's shape from the middle. A skin without one, or no skin at all, gets the full-screen picture.
        private static void Place(EpisodeSelectWin win, SPTESL.Campaign campaign, Sprite sprite)
        {
            int id = campaign.ResourceId.Id;
            try
            {
                Dictionary<int, GameObject> skins = (Dictionary<int, GameObject>)SkinsField().GetValue(win);
                if (skins == null) return;
                GameObject loaded;
                Renderer bg = null;
                if (skins.TryGetValue(id, out loaded) && loaded != null)
                    foreach (Renderer r in loaded.GetComponentsInChildren<Renderer>(true))
                        if (r.name == "BG" && r.sharedMaterial != null && r.sharedMaterial.HasProperty(PanelSlot)) { bg = r; break; }
                if (bg != null)
                {
                    Material m = bg.material;   // this skin's own copy; the prefab's material is untouched
                    m.SetTexture(PanelSlot, sprite.texture);
                    Vector2 scale, offset;
                    Crop(PlaneAspect(bg), (float)sprite.texture.width / sprite.texture.height, out scale, out offset);
                    m.SetTextureScale(PanelSlot, scale); m.SetTextureOffset(PanelSlot, offset);
                    loaded.AddComponent<MaterialOwner>().Material = m;
                    Debug.Log("OFFLINE STORIES: episode screen background for " + campaign.ResourceId.UniqueName + " behind its panel (" + sprite.texture.width + "x" + sprite.texture.height
                        + ", crop " + scale.ToString("F3") + " at " + offset.ToString("F3") + ")");
                    return;
                }
                Debug.LogWarning("OFFLINE STORIES: the skin of " + campaign.ResourceId.UniqueName + " has " + (loaded == null ? "not loaded" : "no background plane") + "; its picture fills the screen");
                if (loaded != null) { skins.Remove(id); UnityEngine.Object.Destroy(loaded); }
                skins.Add(id, MakeBackdrop(win.transform, sprite));
            }
            catch (Exception e) { Debug.LogError("OFFLINE STORIES: episode screen background for " + campaign.ResourceId.UniqueName + " not shown: " + e); }
        }

        public const string PanelSlot = "_Diffuse";   // the texture of the client skins' far background (Shader Forge/Unlit)

        // The far background plane's width : height as drawn (its mesh bounds through its transform).
        private static float PlaneAspect(Renderer bg)
        {
            MeshFilter f = bg.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null) return 16f / 9f;
            Vector3 size = bg.transform.TransformVector(f.sharedMesh.bounds.size);
            float w = Mathf.Abs(size.x), h = Mathf.Abs(size.y) > 0.0001f ? Mathf.Abs(size.y) : Mathf.Abs(size.z);
            return h > 0f ? w / h : 16f / 9f;
        }

        // Texture tiling that shows the middle of a picture on a plane of another shape, never stretched.
        public static void Crop(float planeAspect, float pictureAspect, out Vector2 scale, out Vector2 offset)
        {
            if (planeAspect <= 0f || pictureAspect <= 0f) { scale = Vector2.one; offset = Vector2.zero; return; }
            if (pictureAspect < planeAspect) { float h = pictureAspect / planeAspect; scale = new Vector2(1f, h); offset = new Vector2(0f, (1f - h) / 2f); }
            else { float w = planeAspect / pictureAspect; scale = new Vector2(w, 1f); offset = new Vector2((1f - w) / 2f, 0f); }
        }

        // Frees the skin's own material copy with the skin.
        public class MaterialOwner : MonoBehaviour
        {
            public Material Material;
            private void OnDestroy() { if (Material != null) Destroy(Material); }
        }

        // A PNG or JPEG file by its first bytes, or why not.
        private static string NotAPicture(string file)
        {
            if (!File.Exists(file)) return "the picture file is missing: " + file;
            byte[] head = new byte[4];
            int n;
            using (FileStream f = File.OpenRead(file)) n = f.Read(head, 0, 4);
            bool png = n == 4 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47;
            bool jpeg = n >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
            return png || jpeg ? null : "not a PNG or JPEG picture: " + file;
        }

        private static IEnumerator Done(Action onLoadComplete)
        {
            yield return null;
            onLoadComplete();
        }

        internal static IEnumerator Build(EpisodeSelectWin win, SPTESL.Campaign campaign, Sprite sprite, Action onLoadComplete)
        {
            yield return null;
            int id = campaign.ResourceId.Id;
            try
            {
                Dictionary<int, GameObject> skins = (Dictionary<int, GameObject>)SkinsField().GetValue(win);
                if (skins != null && !skins.ContainsKey(id))
                {
                    GameObject go = MakeBackdrop(win.transform, sprite);
                    skins.Add(id, go);
                    Debug.Log("OFFLINE STORIES: episode screen background for " + campaign.ResourceId.UniqueName + " (" + sprite.texture.width + "x" + sprite.texture.height + "); " + Layers(win.transform));
                }
            }
            catch (Exception e) { Debug.LogError("OFFLINE STORIES: episode screen background for " + campaign.ResourceId.UniqueName + " not shown: " + e); }
            onLoadComplete();   // exactly once; without an entry the client shows its plain episode screen
        }

        public const int UiLayer = 5;           // the layer of the client's own skin renderers (drawn by the UI camera)
        public const float SkinDepth = 100f;    // the client's skin root sits this far behind the window (local z)
        public const int OpaqueQueue = 2000;    // the client's skin background is opaque, drawn before the canvas

        // A full-screen picture behind the episode screen, built like the client's own skins: a plain (non-canvas) mesh on
        // the UI layer, behind the window's plane, so every canvas element (the panel, the nav bar with the back arrow,
        // settings and friends) draws over it exactly as over a client skin. Scaled to cover the screen without stretching.
        internal static GameObject MakeBackdrop(Transform parent, Sprite sprite)
        {
            GameObject root = new GameObject("ModStoryBackdrop");
            root.layer = UiLayer;
            root.transform.SetParent(parent, false);
            root.transform.localPosition = new Vector3(0f, 0f, SkinDepth);
            Mesh quad = new Mesh();
            quad.name = "ModStoryBackdropQuad";
            quad.vertices = new Vector3[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f) };
            quad.uv = new Vector2[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            quad.triangles = new int[] { 0, 1, 2, 0, 2, 3 };   // faces the UI camera (which looks along +z)
            quad.RecalculateNormals();
            quad.RecalculateBounds();
            root.AddComponent<MeshFilter>().sharedMesh = quad;
            Shader shader = Shader.Find("Unlit/Texture");
            if (shader == null) throw new InvalidOperationException("the shader Unlit/Texture is missing");
            Material material = new Material(shader);
            material.name = "ModStoryBackdrop";
            material.mainTexture = sprite.texture;
            material.renderQueue = OpaqueQueue;
            MeshRenderer renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            BackdropFit fit = root.AddComponent<BackdropFit>();
            fit.Aspect = sprite.texture.height > 0 ? (float)sprite.texture.width / sprite.texture.height : 16f / 9f;
            fit.Mesh = quad; fit.Material = material;
            fit.Fit();
            root.transform.SetAsFirstSibling();   // as a client skin: only the window's own scripts see the order
            root.SetActive(false);                // the client shows it (PlayEnterAnimation sets it active)
            return root;
        }

        // The smallest size with the picture's shape that covers a w x h view (the picture is cropped, never stretched).
        public static Vector2 Cover(float aspect, float w, float h)
        {
            if (aspect <= 0f) aspect = 16f / 9f;
            return w / aspect >= h ? new Vector2(w, w / aspect) : new Vector2(h * aspect, h);
        }

        // Keeps the picture covering the UI camera's view (cropped, never stretched), also when the window size changes.
        public class BackdropFit : MonoBehaviour
        {
            public float Aspect = 16f / 9f;
            public Mesh Mesh;
            public Material Material;
            private float lastW, lastH;

            public Camera ViewCamera()
            {
                Canvas canvas = GetComponentInParent<Canvas>();
                if (canvas != null && canvas.rootCanvas != null && canvas.rootCanvas.worldCamera != null) return canvas.rootCanvas.worldCamera;
                return null;
            }

            // The view's size in world units, or false when there is no orthographic UI camera (left as it is).
            public bool View(out float w, out float h)
            {
                Camera cam = ViewCamera();
                w = h = 0f;
                if (cam == null || !cam.orthographic) return false;
                h = 2f * cam.orthographicSize;
                w = h * cam.aspect;
                return w > 0f && h > 0f;
            }

            public void Fit()
            {
                float w, h;
                if (!View(out w, out h) || (w == lastW && h == lastH)) return;
                lastW = w; lastH = h;
                Vector2 cover = Cover(Aspect, w, h);
                Vector3 parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
                if (parentScale.x == 0f || parentScale.y == 0f) return;
                transform.localScale = new Vector3(cover.x / parentScale.x, cover.y / parentScale.y, 1f);
            }

            private void OnEnable() { lastW = lastH = 0f; Fit(); }
            private void LateUpdate() { Fit(); }

            private void OnDestroy()
            {
                if (Material != null) Destroy(Material);
                if (Mesh != null) Destroy(Mesh);
            }
        }

        // The window's children in drawing order, for the log (later siblings draw on top).
        private static string Layers(Transform t)
        {
            StringBuilder sb = new StringBuilder("window children: ");
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                Image img = c.GetComponent<Image>();
                Renderer r = c.GetComponent<Renderer>();
                sb.Append(i).Append('=').Append(c.name).Append(c.GetComponent<Canvas>() != null ? " (canvas)" : "")
                  .Append(r != null ? " (renderer layer " + c.gameObject.layer + " z " + c.localPosition.z.ToString("0") + " scale " + c.localScale.x.ToString("0") + "x" + c.localScale.y.ToString("0") + ")" : "")
                  .Append(img != null ? " (image a=" + img.color.a.ToString("0.00") + ")" : "").Append("; ");
            }
            return sb.ToString();
        }
    }
}
