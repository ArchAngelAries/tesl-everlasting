using System;
using SPTESL;

namespace OfflineEngine
{
    // ENG-118: the board-safe art frame for new mod cards (OfflineModBoardFrame): its arithmetic and its card filter.
    public static class ModBoardFrameTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("mod-board-frame-arithmetic", delegate {
                float bs, bx, by, top, bottom;
                // Forge's new-card frame before FRG-29: the board window runs past the picture's top and can't fit at 1.12.
                BoardWindow(1.12f, -0.064f, 0.003f, out top, out bottom);
                Require(top < 0f && bottom - top > 1f, "Old frame should overrun the picture on the board: " + top + ".." + bottom);
                Require(OfflineModBoardFrame.BoardFrame(1.12f, -0.064f, 0.003f, out bs, out bx, out by), "Old frame was left as it is.");
                Require(Near(bs, 1.04f) && Near(bx, -0.023f) && Near(by, -0.013f), "Old frame -> " + bs + "/" + bx + "/" + by + ", expected Forge's checked 1.04/-0.023/-0.013");
                Inside(bs, bx, by, "old frame fixed");
                // Same horizontal centre at the new scale.
                Require(Near(0.503f + 0.505f * (bs - 1f) + bx, 0.503f + 0.505f * 0.12f - 0.064f), "Horizontal centre moved.");
                // An original-style frame fits: left exactly as it is.
                Require(!OfflineModBoardFrame.BoardFrame(1f, 0f, 0f, out bs, out bx, out by) && bs == 1f && bx == 0f && by == 0f, "1/0/0 was changed.");
                Require(!OfflineModBoardFrame.BoardFrame(1.025f, 0.01f, -0.02f, out bs, out bx, out by), "A fitting 1.025 frame was changed.");
                // Shift only: scale 1.0 pushed up so the board's top runs out; the scale stays, the window moves down.
                Require(OfflineModBoardFrame.BoardFrame(1f, 0.02f, 0.08f, out bs, out bx, out by) && bs == 1f && Near(bx, 0.02f) && by < 0.08f,
                    "Top overrun at 1.0 -> " + bs + "/" + bx + "/" + by);
                Inside(bs, bx, by, "top overrun at 1.0");
                // Bottom overrun: pushed down; moved up, scale kept.
                Require(OfflineModBoardFrame.BoardFrame(1f, 0f, -0.12f, out bs, out bx, out by) && bs == 1f && by > -0.12f, "Bottom overrun at 1.0 -> " + bs + "/" + by);
                Inside(bs, bx, by, "bottom overrun at 1.0");
                // A large scale that can't fit is brought to 1.04 around the same horizontal centre.
                Require(OfflineModBoardFrame.BoardFrame(1.3f, 0.05f, 0f, out bs, out bx, out by) && Near(bs, 1.04f), "1.3 not brought to 1.04: " + bs);
                Inside(bs, bx, by, "scale 1.3");
            });
            test("mod-board-frame-touches-only-new-mod-cards", delegate {
                int originals = 0, mod = 0;
                foreach (CardSet set in config.CardCollection)
                    foreach (Card card in set.Cards)
                    {
                        if (card == null) continue;
                        int id = card.ResourceId.Id;
                        bool isMod = OfflineMods.CardIds.Contains(id);
                        Require(OfflineModBoardFrame.IsNewModCard(id) == isMod, "Filter wrong for " + id + " " + card.Name + " (mod card: " + isMod + ")");
                        if (isMod) mod++; else originals++;
                    }
                Require(originals > 1000, "Too few original cards seen: " + originals);
                Require(mod == OfflineMods.CardIds.Count, "Mod cards in the collection " + mod + ", loaded " + OfflineMods.CardIds.Count);
            });
        }

        private static void BoardWindow(float s, float x, float y, out float top, out float bottom) { OfflineModBoardFrame.BoardWindow(s, x, y, out top, out bottom); }

        private static void Inside(float s, float x, float y, string what)
        {
            float top, bottom;
            BoardWindow(s, x, y, out top, out bottom);
            Require(top >= -0.0005f && bottom <= 1.0005f, what + ": board window " + top + ".." + bottom + " not inside the picture");
        }

        private static bool Near(float a, float b) { return Math.Abs(a - b) < 0.0015f; }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
