using System;
using HarmonyLib;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-23 part 2: the choice at a brand-new profile's first start, in the game's own popup window (WinManager's pooled
    // UIPopupWindow, as the welcome message and the name entry use). It opens where the client's onboarding takes its
    // first step (MenuOnboardingProgress.GoToNextState, before the intro video), only for a profile with no progress at
    // all (OfflineTutorialSkip.WhyNot). An existing profile never sees it.
    // - PLAY THE TUTORIAL is the first (confirm) button. Escape, the close button and a click beside the window only close
    //   it, and closing plays the tutorial too, so nobody skips by accident.
    // - SKIP TO THE MAIN MENU writes nothing yet: the client goes on with its intro video and its own avatar screen. Only
    //   when the client would start the first tutorial match (MenuOnboardingProgress.TryStartFirstMatchFlow, after the
    //   avatar pick) is the skip written (OfflineTutorialSkip.Skip, one save after a copy of the profile); the client then
    //   fetches profile and story progress again and takes its next onboarding step, which is the main menu. The name
    //   entry follows there as for every new player (OfflineNameEntry). Closing the game before that point leaves the
    //   profile untouched, so the next start offers the choice again.
    // - If the skip cannot be written, the tutorial starts as usual (and the log says why).
    public static class OfflineTutorialSkipPopup
    {
        public const string Title = "WELCOME TO THE ELDER SCROLLS: LEGENDS";
        public const string TopText = "New to the game? The tutorial teaches the basics in a few short matches.";
        public const string BodyText = "If you skip, you get everything the tutorial gives. The rest of The Forgotten Hero stays in Story.";
        public const string PlayLabel = "PLAY THE TUTORIAL", SkipLabel = "SKIP TO THE MAIN MENU";

        private static OfflinePlayerState state;
        private static bool decided, showing, skipPending;
        public static bool IsShowing { get { return showing; } }
        public static bool SkipPending { get { return skipPending; } }

        public static void Install(Harmony harmony, OfflinePlayerState playerState)
        {
            state = playerState;
            harmony.Patch(AccessTools.Method(typeof(MenuOnboardingProgress), "GoToNextState"), new HarmonyMethod(typeof(OfflineTutorialSkipPopup).GetMethod("BeforeNextStep")), null, null, null, null);
            harmony.Patch(AccessTools.Method(typeof(MenuOnboardingProgress), "TryStartFirstMatchFlow"), new HarmonyMethod(typeof(OfflineTutorialSkipPopup).GetMethod("BeforeFirstMatch")), null, null, null, null);
        }

        // Whether the choice is offered for this profile (engine tests call it with the test profiles).
        public static bool Offered(OfflinePlayerStateData d) { return OfflineTutorialSkip.WhyNot(d) == null; }

        public static bool BeforeNextStep(MenuOnboardingProgress __instance)
        {
            if (decided || state == null) return true;
            if (showing) return false;   // the choice is open: the next step waits for it
            if (!Offered(state.Snapshot())) { decided = true; return true; }
            try { Show(__instance); return false; }
            catch (Exception e) { decided = true; Debug.LogError("OFFLINE TUTORIAL SKIP: the choice could not be shown; the tutorial plays: " + e); return true; }
        }

        private static void Show(MenuOnboardingProgress onboarding)
        {
            string choice = null;
            UIPopupWindow popup = Pixelplacement.Singleton<WinManager>.Instance.Popup;
            popup.Show(Title, TopText, BodyText, UIPopupWindow.GenericImageType.NoImage, PlayLabel, SkipLabel, true, true,
                delegate { choice = PlayLabel; }, delegate { choice = SkipLabel; },
                delegate {
                    showing = false; decided = true;
                    skipPending = choice == SkipLabel;   // closed, Escape or Play: the tutorial
                    Debug.Log("OFFLINE TUTORIAL SKIP: first-start choice: " + (skipPending ? "skip (written after the avatar pick)" : choice == null ? "closed (tutorial)" : "tutorial"));
                    onboarding.GoToNextState();
                });
            Pixelplacement.Singleton<WinManager>.Instance.SetWindowAsLastSibling(popup.gameObject);
            showing = true;
            Debug.Log("OFFLINE TUTORIAL SKIP: first-start choice shown");
        }

        // The client is about to start the first tutorial match (the avatar is chosen): write the skip instead, then let
        // the client fetch the profile and story progress and take its next onboarding step (the main menu).
        public static bool BeforeFirstMatch(MenuOnboardingProgress __instance)
        {
            if (!skipPending || state == null) return true;
            skipPending = false;
            try { OfflineTutorialSkip.Skip(state, DateTime.UtcNow.ToString("yyyy-MM-dd")); }
            catch (Exception e) { Debug.LogError("OFFLINE TUTORIAL SKIP: not written; the tutorial plays: " + e); return true; }
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            bool profile = false, campaign = false;
            Action next = delegate {
                if (!profile || !campaign) return;
                Debug.Log("OFFLINE TUTORIAL SKIP: profile and story progress fetched again; onboarding flags " + services.Profile.ProfileDescription.onboardingProgressFlags);
                __instance.GoToNextState();
            };
            services.Profile.Refresh(delegate { profile = true; next(); });
            services.Campaign.Refresh(delegate { campaign = true; next(); });
            return false;
        }
    }
}
