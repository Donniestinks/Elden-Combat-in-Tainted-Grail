using System;
using System.Collections.Generic;
using System.Linq;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Development.WyrdPowers;
using Awaken.TG.Main.Utility;
using Awaken.TG.Main.Utility.UI;
using Awaken.TG.Main.Utility.UI.Keys;
using Awaken.TG.MVC;
using Awaken.TG.MVC.UI;
using Awaken.TG.MVC.UI.Events;
using Rewired;
using UnityEngine;

namespace ERCombatTG
{
    /// ELDEN RING's gamepad layout. The buttons are really rebound, in the controller library the game uses, so its
    /// on-screen prompts follow. Nothing is stored: the game's own bindings are put back whenever it saves its settings.
    internal static class Pad
    {
        static readonly Dictionary<string, int> Layout = new Dictionary<string, int>
        {
            { "Attack", GamepadTemplate.elementId_rightBumper }, { "AttackHeavy", GamepadTemplate.elementId_rightTrigger },
            { "Block", GamepadTemplate.elementId_leftBumper }, { "UseWyrdSkillsSlot", GamepadTemplate.elementId_leftTrigger },
            { "Dash", GamepadTemplate.elementId_b }, { "Sprint", GamepadTemplate.elementId_b }, { "Jump", GamepadTemplate.elementId_a },
            { "Interact", GamepadTemplate.elementId_y }, { "TakeItem", GamepadTemplate.elementId_y }, { "Dismount", GamepadTemplate.elementId_y },
            { "Crouch", GamepadTemplate.elementId_leftStickButton }, { "QuickUseWheel", GamepadTemplate.elementId_dPadLeft },
        };
        struct Was { internal int Element; internal ControllerElementType Type; internal AxisRange Range; }
        static readonly Dictionary<string, Was> Own = new Dictionary<string, Was>();
        static float _next; static bool _told;
        /// The layout is on the pad that is being held.
        internal static bool Ready { get; private set; }

        static string Key(ControllerMap m, int action) { return m.controllerId + "/" + m.categoryId + "/" + m.layoutId + "/" + action; }

        internal static void Ensure()
        {
            if (Time.unscaledTime < _next) return; _next = Time.unscaledTime + 0.5f;
            bool bow = Bow(); if (bow != _bow) { _bow = bow; if (Ready) Pictures(); }
            if (!Plugin.PadLayout.Value) { if (Ready) { Restore(); Ready = false; } return; }
            try
            {
                int changed = 0, held = 0;
                foreach (var map in Maps())
                {
                    var template = map.controller?.GetTemplate(GamepadTemplate.typeGuid);
                    if (template == null) { if (!_told) { _told = true; Plugin.Log.LogWarning("Controller layout: \"" + map.controller?.name + "\" is not a kind the library knows; it keeps the game's own buttons."); } continue; }
                    foreach (var e in map.AllMaps.ToArray())
                    {
                        var action = ReInput.mapping.GetAction(e.actionId); if (action == null || !Layout.TryGetValue(action.name, out int want)) continue;
                        var target = Target(template, want); if (target == null || !target.hasTarget) continue;
                        held++; if (e.elementIdentifierId == target.elementIdentifierId) continue;
                        string key = Key(map, e.actionId); if (!Own.ContainsKey(key)) Own[key] = new Was { Element = e.elementIdentifierId, Type = e.elementType, Range = e.axisRange };
                        if (map.ReplaceElementMap(e.id, e.actionId, e.axisContribution, target.elementIdentifierId, target.elementType, AxisRange.Positive, false)) changed++;
                        else held--;
                    }
                }
                Ready = held >= Layout.Count;
                if (changed > 0) { Refresh(); Plugin.Log.LogInfo("Controller layout: " + changed + " buttons set" + (Ready ? "" : ", but not all of them; the game's own way of attacking and dodging stays")); }
            }
            catch (Exception e) { Plugin.Log.LogError("Controller layout: OFF. " + e); Plugin.PadLayout.Value = false; Restore(); Ready = false; }
        }
        static List<ControllerMap> Maps() { return RewiredHelper.Player.controllers.maps.GetAllMaps(ControllerType.Joystick).ToList(); }
        static IControllerElementTarget Target(IControllerTemplate template, int id)
        {
            var e = template.GetElement(id);
            if (e is IControllerTemplateAxis axis) return axis.source?.fullTarget;
            return e is IControllerTemplateButton button ? button.source?.target : null;
        }
        static void Restore()
        {
            try
            {
                foreach (var map in Maps())
                {
                    var template = map.controller?.GetTemplate(GamepadTemplate.typeGuid); if (template == null) continue;
                    foreach (var e in map.AllMaps.ToArray())
                    {
                        var action = ReInput.mapping.GetAction(e.actionId); if (action == null || !Layout.TryGetValue(action.name, out int ours) || !Own.TryGetValue(Key(map, e.actionId), out var was)) continue;
                        if (e.elementIdentifierId == Target(template, ours)?.elementIdentifierId) map.ReplaceElementMap(e.id, e.actionId, e.axisContribution, was.Element, was.Type, was.Range, false);
                    }
                }
                Own.Clear(); Refresh();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Controller layout could not be put back: " + e.Message); }
        }
        /// The game keeps its own list of which button does what, and the pictures for its prompts.
        static void Refresh() { World.Any<GameUI>()?.RefreshMaps(); Pictures(); }

        // --- The keys and buttons shown on the screen ------------------------
        /// The pictures are looked up again, and every prompt on the screen draws itself anew. It is a service, not a model.
        internal static void Pictures() { if (Plugin.Prompts.Value) World.Services?.TryGet<UIKeyMapping>(false)?.RefreshMapping(); }
        internal static System.Reflection.FieldInfo Cache, KeyPictures, MousePictures, Elements;
        static bool _bow; static string _shown;
        static void Put(System.Collections.IDictionary all, KeyBindings what, ControlScheme scheme, object picture)
        {
            if (picture == null) return; var entry = all[what]; if (entry == null) return;
            ((Array)Elements.GetValue(entry)).SetValue(picture, (int)scheme);
        }
        static object Get(System.Collections.IDictionary all, KeyBindings what, ControlScheme scheme) { var entry = all[what]; return entry == null ? null : ((Array)Elements.GetValue(entry)).GetValue((int)scheme); }
        /// The picture of a key or a mouse button, or null if the game has none.
        static object Picture(UIKeyMapping icons, KeyCode key)
        {
            int at; Array of;
            if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6)
            {
                var ids = ReInput.controllers.Mouse?.ButtonElementIdentifiers; int n = key - KeyCode.Mouse0; if (ids == null || n >= ids.Count) return null;
                at = ids[n].id; of = (Array)MousePictures.GetValue(icons);
            }
            else { if (key == KeyCode.None) return null; at = (int)ControllerKey.GetKeyboard(key); of = (Array)KeyPictures.GetValue(icons); }
            return of != null && at >= 0 && at < of.Length ? of.GetValue(at) : null;
        }
        /// The game has just worked out which picture belongs to which action, from its own bindings. Where this mod answers for
        /// a key instead, the picture is that key's.
        internal static void PicturesPostfix(UIKeyMapping __instance)
        {
            if (!Plugin.Prompts.Value) return;
            try
            {
                if (!ReInput.isReady) return; var all = (System.Collections.IDictionary)Cache.GetValue(__instance); if (all == null) return;
                if (Plugin.EldenKeys.Value)
                {
                    var s = ControlScheme.KeyboardAndMouse; var run = Picture(__instance, Plugin.DodgeKey.Value);
                    Put(all, KeyBindings.Gameplay.Dash, s, run); Put(all, KeyBindings.Gameplay.Sprint, s, run);
                    if (Keys.Fighting) { Put(all, KeyBindings.Gameplay.AttackHeavy, s, Picture(__instance, Plugin.PowerKey.Value)); Put(all, KeyBindings.Gameplay.Block, s, Picture(__instance, Plugin.GuardKey.Value)); }
                }
                if (Ready && _bow && !Art.Wanted) Put(all, KeyBindings.Gameplay.UseWyrdSkillsSlot, ControlScheme.Gamepad, Get(all, KeyBindings.Gameplay.AttackHeavy, ControlScheme.Gamepad));      // see WyrdPrefix
                Tell(__instance);
            }
            catch (Exception e) { Plugin.Prompts.Value = false; Plugin.Log.LogError("Button prompts: OFF. " + e); }
        }
        static void Tell(UIKeyMapping icons)
        {
            var s = ControlSchemes.Current(); var b = new System.Text.StringBuilder(s.ToString());
            foreach (var k in new[] { KeyBindings.Gameplay.Attack, KeyBindings.Gameplay.AttackHeavy, KeyBindings.Gameplay.Block, KeyBindings.Gameplay.Dash, KeyBindings.Gameplay.Sprint, KeyBindings.Gameplay.Jump, KeyBindings.Gameplay.Crouch, KeyBindings.Gameplay.Interact, KeyBindings.Gameplay.UseWyrdSkillsSlot })
                b.Append("; ").Append(k.EnumName).Append(" = ").Append(icons.GetDisplayNameOf(k, false, s) ?? "none");
            string now = b.ToString(); if (now == _shown) return; _shown = now; Plugin.Log.LogInfo("Button prompts: " + now);
        }

        // --- The game saves its settings: it must not take our buttons for the player's own
        internal static void SavePrefix() { if (Ready) Restore(); }
        internal static void SavePostfix() { _next = 0; Ready = false; }

        // --- The quick wheel, on D-pad left -----------------------------------
        /// The left thumb cannot hold the D-pad and pick with the stick, so there the wheel opens and closes by a press.
        internal static void WheelHoldPostfix(ref bool __result) { if (Ready && RewiredHelper.IsGamepad) __result = false; }
        static float _wheel = -1; static bool _shut;
        /// In a menu the D-pad also moves the selection, and the game gives a button to one of the two only: it never
        /// heard the wheel being closed. So that is watched here.
        internal static void Wheel()
        {
            WyrdIcon();
            if (!Ready || !RewiredHelper.IsGamepad) { _wheel = -1; return; }
            var view = World.Any<Awaken.TG.Main.Heroes.CharacterSheet.QuickUseWheels.QuickUseWheelUI>()?.View<Awaken.TG.Main.Heroes.CharacterSheet.QuickUseWheels.VQuickUseWheelUI>();
            if (!view) { _wheel = -1; return; }
            if (_wheel < 0) { _wheel = Time.unscaledTime; _shut = false; }
            if (_shut || Time.unscaledTime - _wheel < 0.2f) return;
            var player = RewiredHelper.Player; if (player.GetButtonDown("QuickUseWheel") || player.GetButtonDown("Cancel")) { _shut = true; view.Close(); }
        }

        // --- The Wyrd power's button on the screen: two of them now ------------
        static float _look; static bool _iconOff, _iconTold; static readonly System.Reflection.FieldInfo IconData = HarmonyLib.AccessTools.Field(typeof(Awaken.TG.Main.Utility.UI.Keys.Components.KeyIcon), "_data");
        class Two { internal RectTransform Icon; internal UnityEngine.UI.Image First; internal TMPro.TextMeshProUGUI Plus; internal bool On, Checked; internal float Since; internal string Shown; internal Awaken.TG.Assets.SpriteReference Loaded; }
        static readonly List<Two> Icons = new List<Two>();
        static void WyrdIcon()
        {
            if (_iconOff || !Plugin.Prompts.Value) return; bool on = Art.Wanted && Ready && RewiredHelper.IsGamepad;
            try
            {
                bool look = Time.unscaledTime >= _look; if (look) _look = Time.unscaledTime + 1.5f;
                Icons.RemoveAll(t => { if (t.Icon && t.First) return false; t.Loaded?.Release(); return true; });
                if (on && look)
                    foreach (var icon in UnityEngine.Object.FindObjectsByType<Awaken.TG.Main.Utility.UI.Keys.Components.KeyIcon>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (!(icon.transform is RectTransform at) || Icons.Exists(t => t.Icon == at)) continue;
                        var data = (Awaken.TG.Main.Utility.UI.Keys.Components.KeyIcon.Data)IconData.GetValue(icon);
                        if (data.GamepadKey == KeyBindings.Gameplay.UseWyrdSkillsSlot) Icons.Add(Make(icon, at));
                    }
                foreach (var t in Icons)
                {
                    if (t.On != on) { t.On = on; t.First.gameObject.SetActive(on); t.Plus.gameObject.SetActive(on); }
                    if (!on || !look) continue; Picture(t);
                    if (!t.Checked && Time.unscaledTime - t.Since > 4f) { t.Checked = true; Describe(t); }
                }
            }
            catch (Exception e) { _iconOff = true; Plugin.Log.LogError("Wyrd power's prompt: OFF. " + e); }
        }
        /// The interact button's picture, from where the game has it for its own prompts.
        static void Picture(Two t)
        {
            // The game answers with a new object every time, so it is by name that a picture is known to be shown already. Loading it anew made it blink.
            var icons = World.Services?.TryGet<UIKeyMapping>(false); if (!icons) return; string name = icons.GetDisplayNameOf(KeyBindings.Gameplay.Interact, false, ControlScheme.Gamepad) + " " + ReInput.controllers.GetLastActiveController(ControllerType.Joystick)?.hardwareTypeGuid;
            if (name == t.Shown) return; var icon = icons.GetIconOf(KeyBindings.Gameplay.Interact, false, ControlScheme.Gamepad) as SpriteIcon; var sprite = icon?.Sprite;
            if (sprite == null || !sprite.IsSet) return;
            t.Shown = name; t.Loaded?.Release(); t.Loaded = sprite.DeepCopy(); t.Loaded.SetSprite(t.First, (image, _) => { if (image) { image.enabled = true; image.color = Color.white; } });
        }
        /// Both hang from the trigger's own picture, to the left of it, so that they are seen wherever and whenever that is.
        static Two Make(Awaken.TG.Main.Utility.UI.Keys.Components.KeyIcon icon, RectTransform at)
        {
            var size = at.rect.size; float wide = Mathf.Max(Mathf.Min(size.x, size.y), 12); var two = new Two { Icon = at, On = true, Since = Time.unscaledTime };
            RectTransform Hang(string name, float x, float w)
            {
                var go = new GameObject(name, typeof(RectTransform)) { layer = icon.gameObject.layer }; var r = (RectTransform)go.transform; r.SetParent(at, false);
                go.AddComponent<UnityEngine.UI.LayoutElement>().ignoreLayout = true; r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = new Vector2(w, wide); r.anchoredPosition = new Vector2(x, 0); r.localScale = Vector3.one; return r;
            }
            two.First = Hang("ERCombatTG interact", -wide * 1.7f, wide).gameObject.AddComponent<UnityEngine.UI.Image>(); two.First.preserveAspect = true; two.First.raycastTarget = false; two.First.enabled = false;
            var text = Hang("ERCombatTG plus", -wide * 0.8f, wide).gameObject.AddComponent<TMPro.TextMeshProUGUI>(); two.Plus = text;
            var like = at.GetComponentInChildren<TMPro.TextMeshProUGUI>(true); foreach (var one in at.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)) if (one != text && one.font) { like = one; break; }
            if (!like || !like.font || like == text) foreach (var one in UnityEngine.Object.FindObjectsByType<TMPro.TextMeshProUGUI>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (one != text && one.font) { like = one; break; }
            if (like && like.font) text.font = like.font;
            text.text = "+"; text.alignment = TMPro.TextAlignmentOptions.CenterGeoAligned; text.fontSize = wide * 0.75f; text.color = Color.white; text.raycastTarget = false; text.overflowMode = TMPro.TextOverflowModes.Overflow;
            return two;
        }
        /// Written down once, in case they still do not show.
        static void Describe(Two t)
        {
            if (_iconTold) return; _iconTold = true; var b = new System.Text.StringBuilder("Wyrd power's prompt: ");
            b.Append(t.First.sprite ? t.First.sprite.name : "no picture").Append(t.First.isActiveAndEnabled ? " on" : " off").Append(", plus ").Append(t.Plus.font ? t.Plus.font.name : "no font").Append(t.Plus.isActiveAndEnabled ? " on" : " off").Append(", at ").Append(t.First.transform.position).Append(" beside ").Append(t.Icon.position).Append("; ");
            int i = 0; for (Transform p = t.Icon; p && i < 7; p = p.parent, i++) b.Append(p.name).Append(" [").Append(string.Join(" ", p.GetComponents<Component>().Where(c => c && !(c is Transform)).Select(c => c.GetType().Name))).Append(p is RectTransform r ? "] " + r.rect.size : "]").Append(" < ");
            Plugin.Log.LogInfo(b.ToString());
        }

        // --- Two buttons that had to give way --------------------------------
        static bool Bow() { return Hero.Current != null && Hero.Current.IsWeaponEquipped && Stance.All.Any(m => m is BowFSM && !m.HasBeenDiscarded && m.IsLayerActive); }
        static bool _asked;
        /// With a bow the left trigger aims, so the Wyrd power moves to the right one.
        internal static bool WyrdPrefix(ref UIResult __result)
        {
            // The trigger is the weapon skill's; together with interact it is still the Wyrd power.
            if (Art.Wanted && !_asked && Ready && RewiredHelper.IsGamepad) { if (RewiredHelper.Player.GetButton("Interact")) return true; __result = UIResult.Ignore; return false; }
            if (_asked || !Ready || !RewiredHelper.IsGamepad || !Bow()) return true; __result = UIResult.Ignore; return false;
        }
        internal static void TriggerPressed()
        {
            if (!Bow()) return; var power = World.Any<WyrdSkillActivation>(); if (power == null) return;
            _asked = true; try { power.Handle(new UIKeyDownAction()); } finally { _asked = false; }
        }
        /// D-pad left opens the quick wheel now, not the quest marker.
        internal static bool QuestPrefix(ref UIResult __result) { if (!Ready || !RewiredHelper.IsGamepad) return true; __result = UIResult.Ignore; return false; }
    }
}
