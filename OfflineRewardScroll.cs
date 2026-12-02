using HarmonyLib;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-31: the story scroll's opening animation ends with its roller and paper across the reward it just gave. Once an opened
    // scroll receives its contents, those solid parts are hidden; the reward and the opening effect stay. The contents are added
    // to the same container afterwards, so only parts of the scroll itself can be found here. A scroll whose reward shows nothing
    // (an already claimed pass) stays as it was, so the page is never empty. The container, the contents and the saved reward do
    // not change.
    public static class OfflineRewardScroll
    {
        private static readonly System.Reflection.FieldInfo Model = AccessTools.Field(typeof(RewardContainer), "_rewardContainer");

        public static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(RewardContainer), "SetContents"), null,
                new HarmonyMethod(typeof(OfflineRewardScroll).GetMethod("ContentsPostfix")), null, null, null);
        }

        // What the reward screen can show for a claimed reward: Rewards3dFactory's models and cards, and RewardsWin's windows.
        public static bool ShowsSomething(SparkleServices.Rewards.AcceptRewardResponse.AcceptRewardResult contents)
        {
            if (contents == null) return false;
            if (contents.gold > 0 || contents.gems > 0 || contents.tickets > 0) return true;
            return contents.items != null && contents.items.Exists(delegate(SparkleServices.Rewards.AcceptRewardResponse.AcceptRewardResult.ItemType x)
            { return x != null && (x.type == "card" || x.type == "inventory" || x.type == "deck" || x.type == "campaignact"); });
        }

        public static void ContentsPostfix(RewardContainer __instance, SparkleServices.Rewards.AcceptRewardResponse.AcceptRewardResult rewardContents)
        {
            if (__instance.GetContainerType() != SparkleServices.Rewards.RewardContainer.StoryScroll || !ShowsSomething(rewardContents)) return;
            GameObject model = (GameObject)Model.GetValue(__instance);
            // SetContents writes a title on a container that has a text surface (the title scroll). This one has none, and a title
            // shows in its own window; if it ever had one, hiding the scroll would hide the title.
            if (model == null || __instance.GetComponentInChildren<DynamicTextTexture>(true) != null) return;
            int hidden = 0;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                if (r is SkinnedMeshRenderer || r is MeshRenderer) { r.enabled = false; hidden++; }
            Debug.Log("OFFLINE REWARDS: opened story scroll hidden (" + hidden + " parts)");
        }
    }
}
