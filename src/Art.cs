using Awaken.TG.MVC.Events;
using Awaken.TG.Main.Heroes.Statuses.Duration;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Fights.NPCs;
using Awaken.TG.Main.Fights.Factions;
using Awaken.TG.Main.Character;
using Awaken.TG.Main.Cameras.CameraStack;
using Awaken.TG.Main.Animations.FSM.Heroes.States.Block;
using Awaken.TG.Main.AI.Grid;
using Awaken.TG.Main.AI.Combat.Behaviours.BaseBehaviours;
using Awaken.TG.Main.AI.Combat.Attachments;
using System.Reflection;
using System;
using System.Collections.Generic;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Fights.DamageInfo;
using Awaken.TG.Main.General.StatTypes;
using Awaken.TG.Main.Heroes;
using Awaken.TG.MVC;
using UnityEngine;

namespace ERCombatTG
{
    /// Weapon skills, as ELDEN RING's ashes of war: one for each sort of weapon, on a button of their own and paid for with mana.
    /// The game plays them as heavy attacks; what they look like, when they hit and how often comes from ELDEN RING.
    internal static class Art
    {
        internal const string Set = "AW/"; const float Remember = 0.6f;
        struct Skill { internal float Cost, Power, Round; internal Skill(float cost, float power, float round = 0) { Cost = cost; Power = power; Round = round; } }
        // What ELDEN RING asks for each, in its focus points; how hard one blow of it is beside a heavy attack; and what every further round costs.
        static readonly Dictionary<string, Skill> Skills = new Dictionary<string, Skill>
        {
            { "LionsClaw", new Skill(20, 1.6f) }, { "Stamp", new Skill(13, 1.5f) }, { "SpinningSlash", new Skill(6, 0.8f) }, { "SpinningSlash2", new Skill(12, 0.7f) },
            { "WildStrikes", new Skill(4, 0.55f, 2) }, { "WildStrikesLight", new Skill(6, 0.65f) }, { "WildStrikesHeavy", new Skill(10, 0.9f) },
            { "SpinningStrikes", new Skill(4, 0.45f, 2) }, { "SpinningStrikesLight", new Skill(6, 0.65f) }, { "SpinningStrikesHeavy", new Skill(10, 0.9f) },
            { "ChargeForth", new Skill(16, 0.35f) }, { "SpinningWeapon", new Skill(12, 0.3f) }, { "Endure", new Skill(9, 0) }, { "Quickstep", new Skill(3, 0) }, { "MightyShot", new Skill(6, 1.6f) },
            { "GiantHunt", new Skill(16, 1.7f) }, { "PrelatesCharge", new Skill(7, 0.3f, 3) }, { "BarbaricRoar", new Skill(16, 0) },
            { "LorettasSlash", new Skill(14, 1.1f) }, { "StormAssault", new Skill(22, 1.4f) }, { "BloodTax", new Skill(14, 0.45f) }, { "ImpalingThrust", new Skill(9, 1.4f) }, { "PiercingFang", new Skill(16, 1.7f) },
            { "SwordDance", new Skill(6, 0.75f) }, { "SwordDance2", new Skill(6, 1.1f) }, { "DoubleSlash", new Skill(6, 0.65f) }, { "DoubleSlash2", new Skill(3, 0.5f) }, { "DoubleSlash3", new Skill(3, 1f) },
            { "Stormcaller", new Skill(9, 0.6f) }, { "SquareOff", new Skill(0, 0) }, { "SquareOffLight", new Skill(6, 1.3f) }, { "SquareOffHeavy", new Skill(8, 1.7f) }, { "BloodhoundsStep", new Skill(5, 0) },
            { "TransientMoonlight", new Skill(0, 0) }, { "TransientMoonlightLight", new Skill(15, 0.7f) }, { "TransientMoonlightHeavy", new Skill(20, 0.9f) }, { "MoonlightGreatsword", new Skill(20, 0) },
        };
        static bool _off; static float _asked = -10, _step = -10, _firm = -10, _shot = -10; static bool _held, _mighty; static float _roar = -100; static string _feet = "Quickstep";
        const float Firm = 5f, Softer = 0.65f, Roar = 40f, Fiercer = 1.15f;

        internal static bool Wanted { get { return !_off && Plugin.Skills.Value && Library.Moves.ContainsKey(Set + "LionsClaw"); } }
        internal static bool Asked { get { return Time.unscaledTime - _asked < Remember; } }
        internal static void Ask() { if (Wanted) { _asked = Time.unscaledTime; Trace.Note("skill", "pressed", "", ""); } }
        internal static void Hold(bool held) { _held = held; }
        internal static void Forget() { _asked = -10; _held = false; }
        internal static void Fail(Exception e) { _off = true; Forget(); Plugin.Log.LogError("Weapon skills: OFF. " + e); }
        internal static bool Is(Move m) { return m != null && m.Set == Set; }
        static string Of(Move m) { return m.Name.Substring(Set.Length); }

        // --- Weapons with a skill of their own ------------------------------------
        // By the weapon's name, letters only; the name on the screen or the one the game has for its files, whichever fits.
        static readonly string[][] Own = { new[] { "giantssword", "GiantHunt" }, new[] { "galahadsmace", "PrelatesCharge" }, new[] { "galahadmace", "PrelatesCharge" }, new[] { "maceofgalahad", "PrelatesCharge" }, new[] { "ravencrestexecutioner", "BarbaricRoar" },
            new[] { "crescenthalberd", "LorettasSlash" }, new[] { "stormleapaxe", "StormAssault" }, new[] { "cursedbloodblade", "BloodTax" }, new[] { "spearofanancienthero", "ImpalingThrust" }, new[] { "bloodoath", "SwordDance" },
            new[] { "oldsteelsword", "DoubleSlash" }, new[] { "duelistssword", "SquareOff" }, new[] { "duelistsblade", "SquareOff" }, new[] { "shadowblade", "BloodhoundsStep" }, new[] { "tidepiercer", "TransientMoonlight" }, new[] { "arondight", "MoonlightGreatsword" } };
        /// A skill pressed again as it ends goes on into its next part.
        static readonly Dictionary<string, string> Next = new Dictionary<string, string> { { "SpinningSlash", "SpinningSlash2" }, { "SwordDance", "SwordDance2" }, { "DoubleSlash", "DoubleSlash2" }, { "DoubleSlash2", "DoubleSlash3" } };
        static bool Step(string name) { return name == "Quickstep" || name == "BloodhoundsStep"; }
        static readonly Dictionary<Awaken.TG.Main.Heroes.Items.ItemTemplate, string> Known = new Dictionary<Awaken.TG.Main.Heroes.Items.ItemTemplate, string>(); static List<string[]> _chosen;
        static string Letters(string s) { var b = new System.Text.StringBuilder(); foreach (char c in s ?? "") if (char.IsLetter(c)) b.Append(char.ToLowerInvariant(c)); return b.ToString(); }
        static string Unique(string set)
        {
            var item = Hero.Current?.MainHandItem; var t = item?.Template; if (!t || set == "FS/") return null; if (Known.TryGetValue(t, out var name)) return name;
            if (_chosen == null)
            {
                _chosen = new List<string[]>();
                foreach (var pair in (Plugin.SkillChoice.Value ?? "").Split(';'))
                {
                    var two = pair.Split('='); if (two.Length != 2 || Letters(two[0]).Length == 0) continue; string want = null;
                    foreach (var s in Skills.Keys) if (Letters(s) == Letters(two[1]) && s != "MightyShot" && !char.IsDigit(s[s.Length - 1]) && !s.EndsWith("Light") && !s.EndsWith("Heavy")) want = s;
                    if (want == null) Plugin.Log.LogWarning("[Skills] Choose: there is no skill called \"" + two[1].Trim() + "\""); else _chosen.Add(new[] { Letters(two[0]), want });
                }
            }
            string shown = Letters(item.DisplayName), file = Letters(t.name);
            foreach (var c in _chosen) if (name == null && (shown == c[0] || file.EndsWith(c[0]))) name = c[1];
            if (Plugin.UniqueSkills.Value) foreach (var o in Own) if (name == null && (shown.Contains(o[0]) || file.Contains(o[0]))) name = o[1];
            if (name != null && !Step(name) && !Library.Moves.ContainsKey(Set + name)) name = null;
            Plugin.Log.LogInfo("Skill of \"" + item.DisplayName + "\" (" + t.name + "): " + (name ?? For(set) ?? "none") + (name != null ? ", its own" : "")); return Known[t] = name;
        }

        static string For(string set)
        {
            switch (set)
            {
                case "": case "S2/": case "PS/": return "SpinningSlash";
                case "GS/": case "G1/": case "BG/": case "CS/": case "C1/": case "BC/": return "Stamp";
                case "AX/": case "X2/": case "PA/": case "CL/": case "M2/": case "PC/": return "WildStrikes";
                case "GA/": case "A1/": case "BA/": case "GH/": case "H1/": case "BH/": return "LionsClaw";
                case "SP/": case "E1/": return "ChargeForth"; case "PH/": case "P1/": return "SpinningStrikes";
                case "WA/": case "W2/": return "SpinningWeapon"; case "DG/": case "D2/": case "PD/": return "Quickstep"; case "FS/": return "Endure";
                default: return null;
            }
        }
        static float _told = -10;
        static bool Pay(float cost)
        {
            var hero = Hero.Current; cost *= Mathf.Max(0, Plugin.SkillCost.Value); if (cost <= 0) return true;
            if (hero.Mana.ModifiedValue < cost) { if (Time.unscaledTime - _told < 0.6f) return false; _told = Time.unscaledTime; hero.Trigger(Hero.Events.StatUseFail, CharacterStatType.Mana); Trace.Note("skill", "no mana", hero.Mana.ModifiedValue.ToString("0"), ""); return false; }
            hero.Mana.DecreaseBy(cost, null); return true;
        }
        /// The skill to play now, paid for, or null. `now` is the move he is in the middle of.
        internal static string Take(string set, Move now)
        {
            if (!Asked) return null; string name = Unique(set) ?? For(set); _asked = -10; if (name == null) return null;
            if (Step(name)) { if (Hero.Current.Mana.ModifiedValue >= Skills[name].Cost * Plugin.SkillCost.Value) { _step = Time.time; _feet = name; Hooks.AskDodge(); } else Pay(Skills[name].Cost); return null; }      // a dodge, with other feet
            if (Is(now) && Next.TryGetValue(Of(now), out var more) && (Of(now) == name || Of(now).StartsWith(name) && char.IsDigit(Of(now)[Of(now).Length - 1]))) name = more;
            if (!Library.Moves.ContainsKey(Set + name) || !Pay(Skills[name].Cost)) return null;
            if (name == "Endure") _firm = Time.time; Trace.Note("skill", name, set, ""); return Set + name;
        }
        /// The dodge that is starting is a quickstep.
        internal static string Stepping() { if (Time.time - _step > 0.7f || !Library.Moves.ContainsKey(Set + _feet + "(Front)") || !Pay(Skills[_feet].Cost)) return null; _step = -10; return Set + _feet; }

        // --- The ones that go on for as long as the button is held --------------
        /// A stance: it only waits, for as long as the button is held, and answers an attack at once.
        internal static bool Waiting(Move m) { return Is(m) && (Of(m) == "SquareOff" || Of(m) == "TransientMoonlight"); }
        internal static bool Held { get { return _held; } }
        /// At the end of a round: true for another one.
        internal static bool Again(Move m)
        {
            if (!_held || !Is(m) || !Skills.TryGetValue(Of(m), out var s)) return false; if (Waiting(m)) return true;
            if (Hero.Current.Stamina.ModifiedValue <= 0 || !Pay(s.Round)) return false;
            Hero.Current.Stamina.DecreaseBy(6, null); return true;
        }
        /// Attack or power attack in the middle of it: the blow it ends with, or null.
        internal static string Ending(Move m, bool light, bool heavy)
        {
            string name = heavy ? Of(m) + "Heavy" : light ? Of(m) + "Light" : null; if (name == null || !Skills.TryGetValue(name, out var s) || !Library.Moves.ContainsKey(Set + name) || !Pay(s.Cost)) return null;
            Trace.Note("skill", name, "", ""); return Set + name;
        }

        static readonly List<NpcElement> Near = new List<NpcElement>();
        /// An enemy so close in front of him that a leap would carry him over or round the man.
        internal static bool Reached(Transform body)
        {
            try
            {
                Near.Clear(); foreach (var n in World.Services.Get<NpcGrid>().GetNpcsInSphere(body.position, 4f)) Near.Add(n); bool met = false;
                foreach (var n in Near)
                {
                    if (n == null || n.HasBeenDiscarded || !n.IsAlive || n.IsDying || n.IsUnconscious || !n.IsHostileToHero()) continue;
                    var to = n.Coords - body.position; if (Mathf.Abs(to.y) > 2f) continue; to.y = 0;
                    if (to.magnitude < 1.25f + Mathf.Max(0, n.Radius - 0.4f) && Vector3.Angle(body.forward, to) < 75) { met = true; break; }
                }
                Near.Clear(); return met;
            }
            catch (Exception e) { Near.Clear(); Fail(e); return false; }
        }

        // --- Light on the blade ---
        const float Moon = 45f; static float _moon = -100; static Awaken.TG.Main.Heroes.Items.Item _moonlit;
        static bool Moonlit { get { return Time.time - _moon < Moon && _moonlit != null && Hero.Current?.MainHandItem == _moonlit; } }
        internal static string WaveOf(Hero hero) { return Moonlit ? Effects.KnightWave : Effects.TideWave; }
        internal static bool Shining { get { return !_off && (Moonlit || (Driver.Playing && Is(Driver.Now) && Of(Driver.Now).StartsWith("TransientMoonlight") && Driver.At > 8 && (Waiting(Driver.Now) ? Driver.At < Driver.Now.ChargeTo : Driver.At < 26))); } }
        /// What happens on a certain frame of a skill.
        internal static void Cross(Move m, float before, float f)
        {
            if (_off || m == null) return;
            // While the moon is on the blade, every power attack on the ground sends a wave.
            if (Moonlit && !Is(m) && m.Name.Contains("Heavy") && !m.Name.Contains("Charge") && !m.Name.Contains("Jump") && !m.Name.Contains("Fall") && m.HitFrom > 0 && before < m.HitFrom && f >= m.HitFrom) Beam.Fire(Effects.KnightWave, 0.8f, 1.15f, 18, 60);
            if (!Is(m)) return;
            if (Of(m) == "TransientMoonlightLight" && before < 13 && f >= 13) { Beam.Fire(Effects.TideWave, 0.9f, 1.2f, 16, -8); return; }
            if (Of(m) == "TransientMoonlightHeavy" && before < 16 && f >= 16) { Beam.Fire(Effects.TideWave, 1.3f, 1.35f, 22, 88); return; }
            if (Of(m) == "MoonlightGreatsword" && before < 42 && f >= 42) { _moon = Time.time; _moonlit = Hero.Current.MainHandItem; Trace.Note("skill", "moonlit", "", ""); Sound.Ready(); return; }
            if (Of(m) != "BarbaricRoar") return;
            if (before < 8 && f >= 8) try { if (Plugin.RoarVoice.Value > 0) Sound.Ready(); } catch (Exception e) { Fail(e); }
            if (before >= 16 || f < 16) return;
            try { _roar = Time.time; Sound.Shout(); Hero.Current.Trigger(CameraShakesFSM.Events.ShakeHeroCamera, Awaken.TG.Main.Animations.FSM.Heroes.Modifiers.CameraShakeType.MediumAllDirection); Trace.Note("skill", "roared", "", ""); } catch (Exception e) { Fail(e); }
        }

        // --- What they do -------------------------------------------------------
        /// Standing firm: after Endure, and while the foot is planted for the stamp.
        static bool Steady { get { return !_off && (Time.time - _firm < Firm || (Driver.Playing && Is(Driver.Now) && Of(Driver.Now) == "Stamp" && Driver.At < 46)); } }
        internal static bool KnockdownPrefix() { try { if (!Steady) return true; Trace.Note("skill", "stood firm", "", ""); return false; } catch (Exception e) { Fail(e); return true; } }
        internal static void DamagePrefix(Damage damage)
        {
            if (_off || damage == null) return;
            try
            {
                var hero = Hero.Current; if (hero == null) return;
                if (damage.Target == hero) { if (Steady) damage.RawData.MultiplyMultModifier(Softer); return; }
                if (damage.DamageDealerPure != hero || damage.IsDamageOverTime || damage.IsPush) return; var item = damage.Item; if (item == null) return;
                if (item.IsRanged) { if (Time.time - _shot < 6) { _shot = -10; damage.RawData.MultiplyMultModifier(Skills["MightyShot"].Power * Plugin.SkillDamage.Value); Trace.Note("skill", "mighty shot landed", "", ""); } return; }
                if (Moonlit && item == _moonlit && !damage.Parameters.IsFromProjectile) damage.RawData.MultiplyMultModifier(1.1f);
                if (Time.time - _roar < Roar && item == hero.MainHandItem && !damage.Parameters.IsFromProjectile) damage.RawData.MultiplyMultModifier(Fiercer);
                if (!Driver.Playing || !Is(Driver.Now) || item != hero.MainHandItem || damage.Parameters.IsFromProjectile || !Skills.TryGetValue(Of(Driver.Now), out var s) || s.Power <= 0) return;
                string of = Of(Driver.Now); float power = of == "ChargeForth" && Driver.At > 58 ? 1.1f : of == "PrelatesCharge" && Driver.At > Driver.Now.ChargeTo + 15 ? 1.2f : s.Power;      // the last thrust is the one that counts
                damage.RawData.MultiplyMultModifier(power * Plugin.SkillDamage.Value);
                if (of == "BloodTax" && damage.Target is NpcElement) { hero.Health.IncreaseBy(hero.MaxHealth.ModifiedValue * 0.03f, null); Trace.Note("skill", "blood taken", "", ""); }
            }
            catch (Exception e) { Fail(e); }
        }

        // --- The bow: the next arrow is a mighty one ------------------------------
        internal static void Bow() { if (!Wanted || _mighty) return; try { if (!Pay(Skills["MightyShot"].Cost)) return; _mighty = true; Sound.Rustle(); Trace.Note("skill", "mighty shot", "", ""); } catch (Exception e) { Fail(e); } }
        internal static void Seen(HeroStateType state) { if (state == HeroStateType.BowRelease && _mighty) { _mighty = false; _shot = Time.time; } }
    }
}
