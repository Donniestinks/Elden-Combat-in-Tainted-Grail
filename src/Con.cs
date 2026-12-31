using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Awaken.TG.Debugging.Cheats;
using Awaken.TG.Debugging.Cheats.QuantumConsoleTools;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Templates;
using Awaken.TG.MVC;
using QFSW.QC;
using UnityEngine;

namespace ERCombatTG
{
    /// The game's own developer console on a key. It is opened the game's way, so the save is marked as cheated and scores
    /// are no longer uploaded, exactly as with the developers' own code. Off unless [Debug] Console is set.
    public class Con : MonoBehaviour
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        internal static MethodInfo TurnOn, Give; internal static FieldInfo KeysOf, State;
        static bool _off; static float _asked = -100; static string _say; static float _sayUntil; GUIStyle _style;

        void Update()
        {
            if (_off || !Plugin.Console.Value) return;
            try { if (Rewired.ReInput.isReady && Keys.Down(Plugin.ConsoleKey.Value)) Press(); }
            catch (Exception e) { _off = true; Say("The console could not be opened. See LogOutput.log."); Plugin.Log.LogError("Console: " + e); }
        }

        static void Press()
        {
            var qc = QuantumConsole.Instance;
            if (qc && qc.IsActive) { qc.Deactivate(); return; }
            if (Hero.Current == null) { Say("Load a save first, then open the console."); return; }
            var cheats = World.Any<CheatController>(); if (cheats == null) { Say("The game's console is not there yet."); return; }
            if (!cheats.CheatsEnabledNow())
            {
                if (Time.unscaledTime - _asked > 6) { _asked = Time.unscaledTime; Say("Opening the console marks this save as cheated.\nPress " + Plugin.ConsoleKey.Value + " again to go on."); return; }
                if (!qc && !(qc = Wake())) { Say("This version of the game has no console."); Plugin.Log.LogWarning("Console: the game has none loaded."); _off = true; return; }
                CheatController.CheatShortcutsEnabled = false;       // the developers' one-key cheats: Backspace alone would kill everything around
                TurnOn.Invoke(cheats, null);
                // One key opens and closes it. Its own might be Escape, which is the pause menu's.
                if (KeysOf.GetValue(qc) is QuantumKeyConfig keys) { ModifierKeyCombo none = KeyCode.None; keys.ShowConsoleKey = none; keys.HideConsoleKey = none; keys.ToggleConsoleVisibilityKey = none; }
                Plugin.Log.LogInfo("Console: on, the save is marked as cheated from here");
            }
            if (!qc) qc = QuantumConsole.Instance; if (!qc) return;
            _say = null; qc.Activate();
            qc.LogToConsole("give NAME = get an item, e.g. give galahads mace     find NAME = look for items     " + Plugin.ConsoleKey.Value + " = close", true);
        }

        /// The console switches itself off outside development builds if it was set up so.
        static QuantumConsole Wake()
        {
            foreach (var c in Resources.FindObjectsOfTypeAll<QuantumConsole>())
            {
                if (!c.gameObject.scene.IsValid()) continue;
                State.SetValue(c, Enum.ToObject(State.FieldType, 0)); c.enabled = false; c.enabled = true; if (!c.gameObject.activeSelf) c.gameObject.SetActive(true);
                if (QuantumConsole.Instance) return QuantumConsole.Instance;
            }
            return null;
        }

        static void Say(string what) { _say = what; _sayUntil = Time.unscaledTime + 6; }
        void OnGUI()
        {
            if (_say == null) return; if (Time.unscaledTime > _sayUntil) { _say = null; return; }
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _style.fontSize = Mathf.Max(14, Screen.height / 45); float w = Screen.width * 0.5f, h = Screen.height * 0.12f;
            GUI.Box(new Rect((Screen.width - w) / 2, Screen.height * 0.12f, w, h), _say, _style);
        }

        // --- Two commands that take the names seen in the game --------------
        internal static bool InvokePrefix(QuantumConsole __instance, string command, ref object __result)
        {
            var m = Regex.Match(command ?? "", @"^\s*(give|find)\s+(.+?)\s*$", RegexOptions.IgnoreCase); if (!m.Success) return true;
            string said;
            try { said = m.Groups[1].Value.ToLowerInvariant() == "give" ? GiveNamed(m.Groups[2].Value) : List(Look(m.Groups[2].Value), "Found"); }
            catch (Exception e) { said = "That went wrong: " + (e.InnerException ?? e).Message; Plugin.Log.LogError("Console: " + e); }
            __instance.LogToConsole("> " + command.Trim() + "\n" + said, true); __result = null; return false;
        }

        internal static string Plain(string s)
        {
            var b = new StringBuilder(); foreach (char c in Regex.Replace(s ?? "", "<[^>]*>", "").ToLowerInvariant()) { if (char.IsLetterOrDigit(c)) b.Append(c); else if ((char.IsWhiteSpace(c) || c == '-' || c == '_') && b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' '); }
            return b.ToString().Trim();
        }
        /// 0 = the very name, 1 = the words in this order, 2 = all words somewhere, -1 = not it.
        internal static int Fit(string name, string asked)
        {
            name = Plain(name); asked = Plain(asked); if (name.Length == 0 || asked.Length == 0) return -1;
            return name == asked ? 0 : name.Contains(asked) ? 1 : asked.Split(' ').All(name.Contains) ? 2 : -1;
        }
        static string Name(ItemTemplate t) { try { return Regex.Replace(t.ItemName ?? "", "<[^>]*>", ""); } catch { return ""; } }

        static List<ItemTemplate> Look(string asked)
        {
            var found = new List<KeyValuePair<int, ItemTemplate>>();
            foreach (var t in World.Services.Get<TemplatesProvider>().GetAllOfType<ItemTemplate>(TemplateTypeFlag.Regular))
            {
                if (!t) continue; int fit = Fit(Name(t), asked); if (fit < 0) { fit = Fit(t.name, asked); if (fit >= 0) fit += 3; }
                if (fit >= 0) found.Add(new KeyValuePair<int, ItemTemplate>(fit, t));
            }
            if (found.Count == 0) return new List<ItemTemplate>();
            int best = found.Min(f => f.Key); return found.Where(f => best > 0 || f.Key == 0).OrderBy(f => f.Key).Select(f => f.Value).ToList();
        }
        static string List(List<ItemTemplate> all, string head)
        {
            if (all.Count == 0) return "No item by that name. Try one word of it, e.g. find mace";
            return head + " " + all.Count + ":\n" + string.Join("\n", all.Take(25).Select(t => "  " + Name(t) + "   [" + t.name + "]")) + (all.Count > 25 ? "\n  ... and more" : "");
        }
        static string GiveNamed(string asked)
        {
            if (Hero.Current == null) return "Load a save first.";
            int count = 1; var m = Regex.Match(asked, @"^(.+?)\s+(\d{1,3})$"); if (m.Success && Look(asked).Count == 0) { asked = m.Groups[1].Value; count = Mathf.Max(1, int.Parse(m.Groups[2].Value)); }
            var all = Look(asked);
            if (all.Count == 0) return List(all, "");
            if (all.Select(t => Plain(Name(t))).Distinct().Count() > 1) return List(all, "Which one? Type more of the name. There are");
            var it = all.FirstOrDefault(t => t.IsWeapon); if (!it) it = all[0];
            Give.Invoke(null, new object[] { it, count, -1 });
            Plugin.Log.LogInfo("Console: gave " + count + " x " + Name(it) + " [" + it.name + "]");
            return "Gave " + count + " x " + Name(it) + "   [" + it.name + "]";
        }
    }

    static class ConHelp
    {
        internal static MethodInfo IsOn;
        internal static bool CheatsEnabledNow(this CheatController c) { return (bool)IsOn.Invoke(c, null); }
    }
}
