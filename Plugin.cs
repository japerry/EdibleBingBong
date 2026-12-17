using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

namespace EdibleBingBong
{
    [BepInPlugin(Guid, "Edible Bing Bong", "1.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "japerry.peak.ediblebingbong";

        internal static ManualLogSource Log;
        internal static ConfigEntry<float> HungerRestored;
        internal static ConfigEntry<float> EatTime;
        internal static ConfigEntry<string> Prompt;
        internal static ConfigEntry<bool> Haunt;
        internal static ConfigEntry<float> HauntInterval;
        internal static ConfigEntry<bool> GhostTranslucent;

        private void Awake()
        {
            Log = Logger;
            HungerRestored = Config.Bind("General", "HungerRestored", 1f,
                "How much of the hunger bar eating Bing Bong clears. 1 = all of it; a normal snack is about 0.1.");
            EatTime = Config.Bind("General", "EatTime", 1.5f,
                "Seconds the secondary-use button has to be held to eat Bing Bong.");
            Prompt = Config.Bind("General", "Prompt", "eat",
                "Text of the secondary-use prompt shown while holding Bing Bong.");
            Haunt = Config.Bind("Ghost", "Haunt", true,
                "After being eaten, Bing Bong's ghost follows whoever ate him.");
            HauntInterval = Config.Bind("Ghost", "HauntInterval", 30f,
                "Seconds between the ghost's voice lines.");
            GhostTranslucent = Config.Bind("Ghost", "GhostTranslucent", true,
                "Draw the ghost see-through. Turn off to use Bing Bong's normal materials if the ghost looks wrong.");

            new Harmony(Guid).PatchAll(typeof(Patches));
        }
    }

    internal static class Patches
    {
        // Every Bing Bong, on every client, gets the component; it only acts for
        // the local player holding it, so the mod is needed only by the eater.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Item), "Awake")]
        private static void ItemAwake(Item __instance)
        {
            if (!__instance.itemTags.HasFlag(Item.ItemTags.BingBong)
                && __instance.GetComponent<Action_AskBingBong>() == null)
            {
                return;
            }
            if (__instance.GetComponent<EdibleBingBongBehaviour>() == null)
            {
                __instance.gameObject.AddComponent<EdibleBingBongBehaviour>();
            }
        }

        // The prompt is looked up in the localisation table; an unknown key
        // renders as "LOC: KEY", so answer for our item directly.
        [HarmonyPostfix]
        [HarmonyPatch(typeof(GUIManager), nameof(GUIManager.GetSecondaryInteractPrompt))]
        private static void SecondaryPrompt(Item item, ref string __result)
        {
            if (item != null && item.GetComponent<EdibleBingBongBehaviour>() != null)
            {
                __result = Plugin.Prompt.Value;
            }
        }
    }

    public sealed class EdibleBingBongBehaviour : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Item, float> OverrideProgress =
            AccessTools.FieldRefAccess<Item, float>("overrideProgress");

        private static readonly AccessTools.FieldRef<Item, bool> OverrideForceProgress =
            AccessTools.FieldRefAccess<Item, bool>("overrideForceProgress");

        // Chewing animation and sound, borrowed from a real food item.
        private static bool foodFeedbackSearched;
        private static string eatAnimation;
        private static SFX_Instance eatSfx;

        private Item item;
        private float heldFor;
        private bool chewing;
        private bool eaten;

        private void Awake()
        {
            item = GetComponent<Item>();
            if (item.UIData == null)
            {
                return;
            }
            if (item.UIData.hasSecondInteract || item.canUseOnFriend)
            {
                Plugin.Log.LogWarning("Bing Bong already has a secondary action; eating replaces its prompt.");
            }
            item.UIData.hasSecondInteract = true;
            item.UIData.hideSecondInteract = false;
            item.UIData.secondaryInteractPrompt = "EAT";
        }

        private void Update()
        {
            if (eaten)
            {
                return;
            }
            Character holder = item.holderCharacter;
            bool eating = holder != null
                && holder == Character.localCharacter
                && item.itemState == ItemState.Held
                && item.isUsingSecondary;

            if (!eating)
            {
                if (chewing)
                {
                    StopChewing(Character.localCharacter);
                }
                return;
            }

            if (!chewing)
            {
                StartChewing(holder);
            }
            heldFor += Time.deltaTime;
            float eatTime = Mathf.Max(0.05f, Plugin.EatTime.Value);
            OverrideProgress(item) = Mathf.Clamp01(heldFor / eatTime);
            if (heldFor >= eatTime)
            {
                Eat(holder);
            }
        }

        private void OnDisable()
        {
            if (chewing && !eaten)
            {
                StopChewing(Character.localCharacter);
            }
        }

        private void StartChewing(Character holder)
        {
            chewing = true;
            heldFor = 0f;
            OverrideForceProgress(item) = true;
            FindFoodFeedback();
            if (!string.IsNullOrEmpty(eatAnimation))
            {
                holder.refs.animator.SetBool(eatAnimation, true);
            }
            // The game's own squish-and-squeak RPC ("spamming" = no voice line),
            // so everyone hears him protest, modded or not.
            if (GetComponent<Action_AskBingBong>() != null)
            {
                item.photonView.RPC("Ask", RpcTarget.All, 0, true);
            }
        }

        private void StopChewing(Character holder)
        {
            chewing = false;
            heldFor = 0f;
            OverrideProgress(item) = 0f;
            OverrideForceProgress(item) = false;
            if (holder != null && !string.IsNullOrEmpty(eatAnimation))
            {
                holder.refs.animator.SetBool(eatAnimation, false);
            }
        }

        private void Eat(Character holder)
        {
            eaten = true;
            StopChewing(holder);
            if (eatSfx != null)
            {
                eatSfx.Play(item.transform.position, holder.refs.carryPosRef);
            }
            holder.refs.afflictions.SubtractStatus(
                CharacterAfflictions.STATUSTYPE.Hunger, Mathf.Max(0f, Plugin.HungerRestored.Value));
            if (Plugin.Haunt.Value)
            {
                try
                {
                    BingBongGhost.Spawn(item, holder);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("Bing Bong's ghost failed to rise: " + e);
                }
            }
            // Vanilla consume path: removes him from the slot and hides him for everyone.
            item.StartCoroutine(item.ConsumeDelayed());
            Plugin.Log.LogInfo("Bing Bong has been eaten.");
        }

        private static void FindFoodFeedback()
        {
            if (foodFeedbackSearched)
            {
                return;
            }
            foodFeedbackSearched = true;
            try
            {
                const Item.ItemTags food = Item.ItemTags.PackagedFood | Item.ItemTags.Berry;
                foreach (Item candidate in SingletonAsset<ItemDatabase>.Instance.itemLookup.Values)
                {
                    if (candidate == null || (candidate.itemTags & food) == 0)
                    {
                        continue;
                    }
                    ItemUseFeedback feedback = candidate.GetComponent<ItemUseFeedback>();
                    if (feedback != null && !string.IsNullOrEmpty(feedback.useAnimation))
                    {
                        eatAnimation = feedback.useAnimation;
                        eatSfx = feedback.sfxUsed;
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("No eating animation found, eating silently: " + e.Message);
            }
        }
    }
}
