using System;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

[assembly: AssemblyVersion("1.0.3.0")]
[assembly: AssemblyFileVersion("1.0.3.0")]
[assembly: AssemblyInformationalVersion("1.0.3")]

namespace GeneratorFuelRate
{
    public enum Language { English, Chinese, Turkish }

    [BepInPlugin("bug.dsp.generatorfuelrate", "GeneratorFuelRate", "1.0.3")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "bug.dsp.generatorfuelrate";
        private static Text rateText, curText;
        private static ConfigEntry<bool> showCurrent, showMax;
        private static ConfigEntry<Language> language;
        private const float BaseCurWidth = 56f, HeatCurWidth = 72f;  // room for 5-6 digits without left overflow
        private static readonly string[] perMin = { "/ min", "/ 分钟", "/ dk" };
        private static readonly string[] heatPerMin = { "Heat / min", "热量 / 分钟", "Isı / dk" };
        private static readonly string[] maxWord = { "max", "最大", "maks" };
        private Harmony harmony;

        // Dirty-flag cache to avoid per-frame string allocations when nothing changed.
        private static PowerSystem lastPowerSystem;
        private static int lastGenId = -1, lastFuelId = -1, lastMask = -1, lastLang = -1;
        private static long lastCurEnergy = -1, lastMaxEnergy = -1, lastGenEnergy = -1, lastUseFuel = -1;
        private static byte lastInc;
        private static bool lastProd, lastShowCur, lastShowMax, hasCache;

        private void Awake()
        {
            showCurrent = Config.Bind("Display", "ShowCurrent", true, "Show fuel items per minute at the plant's current output.");
            showMax = Config.Bind("Display", "ShowMax", true, "Show fuel items per minute the plant would burn at full load (max).");
            language = Config.Bind("General", "Language", Language.English, "Text language: English, Chinese or Turkish.");
            harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Plugin));
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                try { harmony.UnpatchSelf(); } catch (Exception) { }
                harmony = null;
            }
            if (rateText != null) { Destroy(rateText.gameObject); rateText = null; }
            if (curText != null) { Destroy(curText.gameObject); curText = null; }
            lastPowerSystem = null;
            hasCache = false;
        }

        // Same drain as PowerGeneratorComponent.GenEnergyByFuel for `energy` J/tick, scaled to items per minute.
        public static double FuelPerMinute(in PowerGeneratorComponent g, long energy, long heatValue)
        {
            if (heatValue <= 0 || g.genEnergyPerTick <= 0 || energy <= 0) return 0;
            int inc = g.fuelIncLevel;
            bool useInc = g.productive && inc >= 0 && inc < Cargo.incFastDivisionNumerator.Length && Cargo.incFastDivisionNumerator[inc] > 0;
            double drain = useInc
                ? (double)energy * g.useFuelPerTick * 40 / ((double)g.genEnergyPerTick * Cargo.incFastDivisionNumerator[inc])
                : (double)energy * g.useFuelPerTick / g.genEnergyPerTick;
            return drain * 3600 / heatValue;
        }

        public static string FormatRate(double rate) =>
            rate > 0 && rate < 0.005 ? "<0.01" : rate.ToString("0.##", CultureInfo.InvariantCulture);

        // Covers every fuel-burning generator (Fuel Cell, Fission, Artificial Star, Artificial Photonix...): group2 is the game's fuel panel.
        [HarmonyPostfix, HarmonyPatch(typeof(UIPowerGeneratorWindow), "_OnUpdate")]
        private static void OnUpdate(UIPowerGeneratorWindow __instance)
        {
            var pool = __instance.powerSystem?.genPool;
            int id = __instance.generatorId;
            if (id <= 0 || pool == null || id >= pool.Length || __instance.group2 == null || !__instance.group2.gameObject.activeSelf || __instance.fuelText2 == null) return;
            if (rateText == null || curText == null)
            {
                if (rateText != null) Destroy(rateText.gameObject);
                if (curText != null) Destroy(curText.gameObject);
                // Clone the efficiency label so font and colour match; left-aligned under it so it clears the centred alarm button.
                rateText = Instantiate(__instance.fuelText2, __instance.fuelText2.transform.parent.parent);
                rateText.name = "fuel-rate-text";
                rateText.alignment = TextAnchor.MiddleLeft;
                rateText.horizontalOverflow = HorizontalWrapMode.Overflow;
                rateText.raycastTarget = false;
                var rt = rateText.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.sizeDelta = new Vector2(180f, 20f);
                // The changing number gets its own right-aligned text ending where the fixed words start, so they stand still.
                curText = Instantiate(rateText, rateText.transform.parent);
                curText.name = "fuel-rate-current";
                curText.alignment = TextAnchor.MiddleRight;
                curText.rectTransform.pivot = new Vector2(1f, 0.5f);
                hasCache = false;
            }
            ref var g = ref pool[id];
            int fuelId = g.curFuelId != 0 ? g.curFuelId : g.fuelId;
            long curEnergy = g.generateCurrentTick;
            long maxEnergy = g.capacityCurrentTick;
            // Pre-ignition: curFuelId is still 0 until the first tick burns fuel, so probe full capacity with the queued fuel.
            if (g.curFuelId == 0 && g.fuelCount > 0 && g.fuelId > 0)
            {
                var probe = g;
                probe.curFuelId = g.fuelId;
                long probed = probe.EnergyCap_Fuel();
                if (probed > maxEnergy) maxEnergy = probed;
            }
            bool sCur = showCurrent.Value, sMax = showMax.Value;
            int l = (int)language.Value;
            if (l < 0 || l >= perMin.Length) l = 0;

            if (hasCache && ReferenceEquals(__instance.powerSystem, lastPowerSystem) && id == lastGenId && fuelId == lastFuelId && g.fuelMask == lastMask
                && curEnergy == lastCurEnergy && maxEnergy == lastMaxEnergy && g.genEnergyPerTick == lastGenEnergy && g.useFuelPerTick == lastUseFuel
                && g.fuelIncLevel == lastInc && g.productive == lastProd && sCur == lastShowCur && sMax == lastShowMax && l == lastLang)
                return;

            lastPowerSystem = __instance.powerSystem;
            lastGenId = id; lastFuelId = fuelId; lastMask = g.fuelMask;
            lastCurEnergy = curEnergy; lastMaxEnergy = maxEnergy; lastGenEnergy = g.genEnergyPerTick; lastUseFuel = g.useFuelPerTick;
            lastInc = g.fuelIncLevel; lastProd = g.productive; lastShowCur = sCur; lastShowMax = sMax; lastLang = l;
            hasCache = true;

            var fuel = LDB.items.Select(fuelId);
            if (fuel == null) { rateText.text = curText.text = ""; return; }

            bool isIncinerator = g.fuelMask == 32;  // BUG_Reclamation Incinerator burns virtual Heat units
            float curWidth = isIncinerator ? HeatCurWidth : BaseCurWidth;
            curText.rectTransform.anchoredPosition = new Vector2(curWidth - 40f, -70f);
            rateText.rectTransform.anchoredPosition = new Vector2(sCur ? curWidth - 36f : -40f, -70f);

            string unit = isIncinerator ? heatPerMin[l] : perMin[l];
            string cur = FormatRate(FuelPerMinute(g, curEnergy, fuel.HeatValue));
            string max = FormatRate(FuelPerMinute(g, maxEnergy, fuel.HeatValue));
            curText.text = sCur ? cur : "";
            rateText.text = sCur && sMax ? unit + "  (" + maxWord[l] + " " + max + ")"
                : sCur ? unit
                : sMax ? maxWord[l] + " " + max + " " + unit : "";
        }
    }
}
