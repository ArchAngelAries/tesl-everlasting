using System;
using System.Collections.Generic;
using HarmonyLib;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-118: a creature on the board shows a taller part of its card picture than the hand does, with the same three
    // frame values (ImageScale, ImageOffsetX, ImageOffsetY) on the same card material (CardFullView.LoadCardAssets sets
    // them once; SetLayoutStyle only switches the layout mask). Measured by Forge (FRG-29, edge-marked pictures in hidden
    // matches): the board's window is as wide as the hand's, starts 0.076*scale above the hand window and is 0.946*scale
    // tall. Mod cards framed with the hand window at the picture's top therefore run past the picture on the board, and the
    // game smears the top row into a band.
    //
    // Fix, for NEW mod cards on the Board layout only: give the material a board-safe frame computed from the card's own
    // values (the window moved down as little as needed; scaled down around the same centre only when the board window
    // can't fit the picture's height at the card's scale). Every other layout gets the card's own values back. Original
    // cards and changed original cards are never touched (OfflineMods.ModOfCard knows only new mod card ids; ids that exist
    // are refused there), and a mod card whose board window already stays inside the picture is left exactly as it is.
    public static class OfflineModBoardFrame
    {
        // Hand window, in picture fractions (y down from the top), as Forge measured it (tesl_suite/framing.py).
        public const float H0 = 0.645f, CX0 = 0.503f, CX1 = 0.505f, CY0 = 0.432f, CY1 = -0.566f;
        public const float BoardAbove = 0.076f, BoardHeight = 0.946f;   // board window: starts BoardAbove*scale above, BoardHeight*scale tall
        public const float Margin = 0.01f;       // room kept inside the picture's edge (the measurement is about +-0.01)
        public const float FitScale = 1.04f;     // the scale used when the board window can't fit at the card's own scale

        // The card each view shows (CardFullView keeps no card field). Set on every SetCardData, so a pooled view that is
        // reused for another card never keeps the previous card's frame.
        private static readonly Dictionary<int, Card> shown = new Dictionary<int, Card>();

        public static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(CardFullView), "SetCardData"),
                new HarmonyMethod(typeof(OfflineModBoardFrame), "RememberCard"), null, null, null, null);
            harmony.Patch(AccessTools.Method(typeof(CardFullView), "SetLayoutStyle"),
                null, new HarmonyMethod(typeof(OfflineModBoardFrame), "Apply"), null, null, null);
            // LoadCardAssets (a coroutine) sets the three values from the card and then calls UpdateFontRenderQueue; a postfix
            // there runs after them whichever comes last, the layout switch or the art load.
            harmony.Patch(AccessTools.Method(typeof(CardFullView), "UpdateFontRenderQueue"),
                null, new HarmonyMethod(typeof(OfflineModBoardFrame), "Apply"), null, null, null);
        }

        private static void RememberCard(CardFullView __instance, ClientCard card)
        {
            if (__instance == null) return;
            Card baseCard = card == null ? null : card.BaseCard;
            if (baseCard != null && IsNewModCard(baseCard.ResourceId.Id)) shown[__instance.GetInstanceID()] = baseCard;
            else shown.Remove(__instance.GetInstanceID());
        }

        public static bool IsNewModCard(int id) { return OfflineMods.ModOfCard(id) != null; }

        private static void Apply(CardFullView __instance)
        {
            try
            {
                Card card;
                if (__instance == null || shown.Count == 0 || !shown.TryGetValue(__instance.GetInstanceID(), out card)) return;
                MeshRenderer renderer = __instance.CardBaseMeshRenderer;
                if (renderer == null) return;
                float s = card.ImageScale, x = card.ImageOffsetX, y = card.ImageOffsetY;
                float bs, bx, by;
                if (!BoardFrame(s, x, y, out bs, out bx, out by)) return;   // the board already stays inside the picture
                bool board = __instance.GetLayoutStyle() == CardVisualLayoutType.Board;
                Material m = renderer.material;
                m.SetFloat("_CardImageScale", board ? bs : s);
                m.SetFloat("_CardImageAdjustHorizontally", board ? bx : x);
                m.SetFloat("_CardImageAdjustVertical", board ? by : y);
            }
            catch (Exception e) { Debug.LogWarning("OFFLINE MODS: board frame not applied: " + e.Message); }
        }

        // The board window (top, bottom) of a frame, in picture heights from the picture's top.
        public static void BoardWindow(float s, float x, float y, out float top, out float bottom)
        {
            float cy = CY0 + CY1 * (s - 1f) - y;
            top = cy - H0 * s / 2f - BoardAbove * s;
            bottom = top + BoardHeight * s;
        }

        // False (and the card's own values) when the board window already stays inside the picture; otherwise true and a
        // frame whose board window does: same horizontal centre, the hand window's centre moved as little as possible (or
        // centred when the scale leaves no room), and the scale lowered to FitScale only when the card's own can't fit.
        public static bool BoardFrame(float s, float x, float y, out float bs, out float bx, out float by)
        {
            bs = s; bx = x; by = y;
            float top, bottom;
            BoardWindow(s, x, y, out top, out bottom);
            if (top >= 0f && bottom <= 1f) return false;
            if (BoardHeight * s > 1f && s > FitScale) bs = FitScale;
            float cx = CX0 + CX1 * (s - 1f) + x, cy = CY0 + CY1 * (s - 1f) - y;
            float h = H0 * bs;
            float lo = h / 2f + BoardAbove * bs + Margin;                         // board top just inside the picture's top
            float hi = 1f - BoardHeight * bs + h / 2f + BoardAbove * bs - Margin;   // board bottom just inside its bottom
            float cy2 = lo > hi ? (lo + hi) / 2f : Mathf.Min(Mathf.Max(cy, lo), hi);
            bx = cx - (CX0 + CX1 * (bs - 1f));
            by = (CY0 + CY1 * (bs - 1f)) - cy2;
            return true;
        }
    }
}
