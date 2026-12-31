using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using HarmonyLib;
using UnityEngine;

namespace ERCombatTG
{
    /// Getting along with other mods.
    internal static class Others
    {
        /// Visible Sheathed Gear hangs the weapons themselves on the body, on points named VSG_... . Whenever the game needs the hands
        /// free at once (eating and drinking with another mod, a conch, a talk) it tells every weapon to vanish, and that mod then takes
        /// them off the back on purpose. But a weapon on the back is in nobody's way: for it there is nothing to be done.
        /// This has to come before that mod's own look at the order, so the order itself is made a harmless one, and then not carried out.
        [HarmonyPriority(Priority.First)]
        internal static bool HidePrefix(CharacterHandBase __instance, ref Hero.HideWeaponData hideWeaponData)
        {
            if (!Plugin.KeepSheathed.Value || !__instance || !__instance.gameObject.activeSelf || __instance.HasBeenDiscarded || !Hung(__instance.transform)) return true;
            hideWeaponData = Hero.HideWeaponData.Default; Trace.Note("sheathed", "kept", __instance.name, ""); return false;
        }
        static bool Hung(Transform t) { for (int i = 0; i < 4 && (t = t.parent); i++) if (t.name.StartsWith("VSG_", System.StringComparison.Ordinal)) return true; return false; }
    }
}
