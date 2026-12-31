using System;
using System.Collections.Generic;
using System.Reflection;
using Awaken.TG.Main.Character.Features;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Combat;
using Awaken.TG.Main.Heroes.FootSteps;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.Stats.Utils;
using Awaken.TG.Main.Utility.Animations;
using Awaken.TG.Main.Utility.Audio;
using Awaken.TG.Main.Character;
using FMODUnity;
using UnityEngine;

namespace ERCombatTG
{
    /// Swings and rolls, heard when they happen. The recordings are the game's own; its light swings are very quiet and
    /// placed for its own clips, so here they are raised and timed to pass when the weapon does.
    internal static class Sound
    {
        const float Fps = 30f, SwingGain = 2.4f;
        internal static MethodInfo Step;
        static bool _swingsOff, _rollsOff; static Move _move; static int _played; static bool _spent;
        static readonly Dictionary<string, EventReference> Known = new Dictionary<string, EventReference>();

        // where a roll meets the ground: the shoulder, then the foot he rises on
        static readonly Dictionary<string, int[]> Contact = new Dictionary<string, int[]> {
            { "Roll(Light, Front)", new[] { 11, 18 } }, { "Roll(Light, Back)", new[] { 10, 16 } }, { "Roll(Light, Left)", new[] { 13, 21 } }, { "Roll(Light, Right)", new[] { 13, 21 } },
            { "Roll(Medium, Front)", new[] { 11, 18 } }, { "Roll(Medium, Back)", new[] { 10, 16 } }, { "Roll(Medium, Left)", new[] { 13, 23 } }, { "Roll(Medium, Right)", new[] { 13, 23 } },
            { "Roll(Heavy, Front)", new[] { 12, 25 } }, { "Roll(Heavy, Back)", new[] { 10, 28 } }, { "Roll(Heavy, Left)", new[] { 11, 26 } }, { "Roll(Heavy, Right)", new[] { 11, 26 } },
            { "CrouchRoll(Light, Front)", new[] { 11, 17 } }, { "CrouchRoll(Light, Back)", new[] { 9, 16 } }, { "CrouchRoll(Light, Left)", new[] { 12, 22 } }, { "CrouchRoll(Light, Right)", new[] { 12, 21 } },
            { "CrouchRoll(Medium, Front)", new[] { 11, 17 } }, { "CrouchRoll(Medium, Back)", new[] { 9, 16 } }, { "CrouchRoll(Medium, Left)", new[] { 12, 23 } }, { "CrouchRoll(Medium, Right)", new[] { 13, 23 } },
            { "CrouchRoll(Heavy, Front)", new[] { 14, 29 } }, { "CrouchRoll(Heavy, Back)", new[] { 16, 20 } }, { "CrouchRoll(Heavy, Left)", new[] { 11, 29 } }, { "CrouchRoll(Heavy, Right)", new[] { 11, 29 } },
            { "Backstep", new[] { -1, 13 } }, { "AW/Quickstep(Front)", new[] { -1, 12 } }, { "AW/Quickstep(Back)", new[] { -1, 12 } }, { "AW/Quickstep(Left)", new[] { -1, 12 } }, { "AW/Quickstep(Right)", new[] { -1, 12 } },
            { "AW/BloodhoundsStep(Front)", new[] { -1, 14 } }, { "AW/BloodhoundsStep(Back)", new[] { -1, 14 } }, { "AW/BloodhoundsStep(Left)", new[] { -1, 14 } }, { "AW/BloodhoundsStep(Right)", new[] { -1, 14 } } };

        /// `spent`: a blow carried over from the air has been heard already.
        internal static void Start(Move move, bool spent) { _move = move; _played = 0; _spent = spent; }
        internal static bool Heard { get { return _spent || _played != 0; } }
        /// A blow that comes round again is heard again; one that is left out is not heard at all.
        internal static void Mark(int cue, bool heard) { if (heard) _played |= 1 << cue; else _played &= ~(1 << cue); }
        static bool Due(int cue, float f, float at) { if ((_played & (1 << cue)) != 0 || f < at) return false; _played |= 1 << cue; return true; }

        // --- Swings ----------------------------------------------------------
        // ELDEN RING's own, each on the frames its animation puts them: the swing, a blow into the ground, the follow-through.
        struct Cue { internal float At; internal string Name; }
        static readonly Dictionary<string, Cue[]> Cues = new Dictionary<string, Cue[]>(); static bool _cuesOff;
        static void ReadCues(string path)
        {
            if (!System.IO.File.Exists(path)) return; var c = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in System.IO.File.ReadAllLines(path))
            {
                var w = line.Split('\t'); var cues = new List<Cue>();
                for (int i = 1; i < w.Length; i++) { var p = w[i].Split(':'); if (_own.ContainsKey("swing" + p[1])) cues.Add(new Cue { At = float.Parse(p[0], c), Name = "swing" + p[1] }); }
                if (cues.Count > 0) Cues[w[0]] = cues.ToArray();
            }
        }
        static bool Elden(Move move) { if (_cuesOff || !Plugin.EldenSwings.Value) return false; if (_own == null) Load(); return Cues.ContainsKey(move.Name); }
        /// The move has gone on from one frame to another.
        internal static void Cross(Move move, float before, float f)
        {
            if (_swingsOff || !Plugin.SwingSounds.Value || f <= before) return;
            try
            {
                if (!Elden(move)) return;
                foreach (var c in Cues[move.Name]) if (c.At > before && c.At <= f) { Recording(c.Name, 0.6f * Plugin.SwingVolume.Value, true); Trace.Note("sound", move.Name, c.Name, "elden"); }
            }
            catch (Exception e) { _cuesOff = true; Plugin.Log.LogError("ELDEN RING's swings: OFF. " + e); }
        }
        internal static void Swing(Move move, float f)
        {
            if (_swingsOff || _spent || !Plugin.SwingSounds.Value || move != _move || move.HitFrom <= 0 || Elden(move)) return;
            try
            {
                bool heavy = move.Name.Contains("Heavy") || move.Name.Contains("GuardCounter") || move.Name.EndsWith("LionsClaw") || move.Name.EndsWith("Stamp") || move.Name.EndsWith("GiantHunt") || move.Name.EndsWith("StormAssault") || move.Name.EndsWith("LorettasSlash") || move.Name.EndsWith("PiercingFang"); float lead = heavy ? 6 : 3;      // a recording swells for this long before it passes
                if (move.Blows.Length == 0) { if (Due(0, f, move.HitFrom - lead)) Whoosh(move, heavy, 1); return; }
                for (int i = 0; i < move.Blows.Length && i < 30; i++) if (Due(i, f, move.Blows[i].From - lead)) Whoosh(move, heavy, move.Blows[i].Hand);
            }
            catch (Exception e) { Stop(e); }
        }
        static void Whoosh(Move move, bool heavy, int hand)
        {
            var hero = Hero.Current; var weapon = hand == 2 ? hero.OffHandWeapon : hero.MainHandWeapon; var item = weapon ? weapon.Item : null;
            var sound = default(EventReference); string from = "weapon";
            if (item != null) { try { sound = (heavy ? ItemAudioType.MeleeSwingHeavy : ItemAudioType.MeleeSwing).RetrieveFrom(item); } catch (NullReferenceException) { } }
            if (sound.IsNull) { from = "class"; sound = Named(Class(move.Set) + (heavy && move.Set != "FS/" ? "Heavy" : "")); }
            bool ok = Play(sound, SwingGain * Plugin.SwingVolume.Value); Trace.Note("sound", move.Name, ok ? from : "none", "");
        }
        static string Class(string set)
        {
            const string W = "event:/SFX/Weapon/";
            switch (set)
            {
                case "GS/": case "G1/": case "BG/": return W + "SwordHeavy/SFX_Weapon_SwordHeavy_Swing"; case "CS/": case "C1/": case "BC/": return W + "SwordVeryHeavy/SFX_Weapon_SwordVeryHeavy_Swing";
                case "DG/": case "PD/": case "D2/": return W + "DaggerLight/SFX_Weapon_DaggerLight_Swing"; case "AX/": case "PA/": case "X2/": return W + "AxeMedium/SFX_Weapon_AxeMedium_Swing"; case "GA/": case "A1/": case "BA/": return W + "AxeHeavy/SFX_Weapon_AxeHeavy_Swing";
                case "CL/": case "WA/": case "W2/": case "PC/": case "M2/": return W + "ClubMedium/SFX_Weapon_ClubMedium_Swing"; case "GH/": case "H1/": case "BH/": return W + "HammerHeavy/SFX_Weapon_HammerHeavy_Swing"; case "PH/": case "SP/": case "P1/": case "E1/": return W + "PolearmMedium/SFX_Weapon_PolearmMedium_Swing";
                case "FS/": return W + "Fist/SFX_Fist_Swing"; default: return W + "SwordMedium/SFX_Weapon_SwordMedium_Swing";
            }
        }
        /// The game's own swing sound, for the length of a move whose swing is heard from here.
        internal static bool ItemAudioPrefix(ARAnimationEventData eventData)
        {
            if (_swingsOff || !Plugin.SwingSounds.Value || !Driver.Striking) return true;
            try { foreach (var t in eventData.ItemAudio) if (t == ItemAudioType.MeleeSwing || t == ItemAudioType.MeleeSwingHeavy) return false; } catch (Exception e) { Stop(e); }
            return true;
        }

        // --- Rolls -------------------------------------------------------------
        internal static void Roll(Move move, float f)
        {
            if (_rollsOff || !Plugin.RollSounds.Value || move != _move || !Contact.TryGetValue(move.Name, out var at)) return;
            try
            {
                if (Own)
                {
                    if (Due(0, f, 0)) Recording(move.Name == "Backstep" ? "backstep" : move.Name.Contains("Heavy") ? "roll_heavy" : move.Name.Contains("Medium") ? "roll_medium" : "roll_light", 1f * Plugin.RollVolume.Value);
                    if (Due(4, f, 9)) { _channel.isPlaying(out bool on); _channel.getAudibility(out float heard); Trace.Note("heard", on ? "playing" : "not playing", heard.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), ""); }
                    if (Due(3, f, at[1]) && !Plugin.StepSounds.Value) Foot();      // the recording leaves the steps after a roll to the game
                    return;
                }
                float v = Plugin.RollVolume.Value; bool heavy = move.Name.Contains("Heavy"), medium = move.Name.Contains("Medium");
                if (Due(0, f, 0.5f)) { Foot(); Clothes(0.9f * v, medium, heavy); }                                                                   // pushing off
                if (at[0] > 0 && Due(1, f, at[0] - 4)) Play(Named("event:/SFX/Player/SFX_Player_Anim_Knockdown_HitGround"), (heavy ? 0.8f : medium ? 0.5f : 0.35f) * v);      // the shoulder; the recording lands a moment in
                if (at[0] > 0 && Due(2, f, at[0] - 1)) Clothes((heavy ? 1.1f : 0.8f) * v, medium, heavy);                                            // rolling over what he wears
                if (Due(3, f, at[1])) { Foot(); Clothes(0.5f * v, medium, heavy); }                                                                  // and up
                if (heavy && Due(4, f, at[1] + 4)) Foot();
            }
            catch (Exception e) { StopRolls(e); }
        }
        internal static void Rustle() { if (_rollsOff || !Plugin.RollSounds.Value) return; try { Clothes(0.8f, false, false); } catch (Exception e) { StopRolls(e); } }
        /// What he wears, as it moves: the chest piece's own sound, or cloth without one.
        static void Clothes(float volume, bool medium, bool heavy)
        {
            var hero = Hero.Current; var worn = hero.Inventory?.EquippedItem(EquipmentSlotType.Cuirass); var sound = default(EventReference);
            if (worn != null) { try { sound = ArmorAudioType.BodyMovementFast.RetrieveFrom(worn); } catch (NullReferenceException) { } }
            if (sound.IsNull) sound = Named("event:/SFX/Player/SFX_Foley_" + (worn == null ? "Cloth" : heavy ? "Armor" : "Leather") + "_Move_Fast");
            Play(sound, volume);
        }
        /// A step, on whatever ground is there.
        static VHeroFootsteps _feet;
        static void Foot()
        {
            if (!_feet) _feet = Hero.Current.VHeroController.GetComponentInChildren<VHeroFootsteps>(true) ?? UnityEngine.Object.FindFirstObjectByType<VHeroFootsteps>();
            if (_feet) Steps.Own(() => Step.Invoke(_feet, new object[] { 0 }));
        }
        /// The game's own step: it looks at the ground and tells whoever may hear.
        internal static void GameStep(int low) { if (!_feet) _feet = Hero.Current.VHeroController.GetComponentInChildren<VHeroFootsteps>(true) ?? UnityEngine.Object.FindFirstObjectByType<VHeroFootsteps>(); if (_feet) Step.Invoke(_feet, new object[] { low }); }
        internal static void Critical(string name, float volume) { if (!Plugin.CritSounds.Value || !Has(name)) return; try { Recording(name, volume * Plugin.CritVolume.Value); } catch (Exception e) { Plugin.CritSounds.Value = false; Plugin.Log.LogError("Critical sounds: OFF. " + e); } }
        internal static bool Has(string name) { if (_own == null) Load(); return _own.ContainsKey(name); }

        // --- ELDEN RING's own rolls, made on this computer from the player's own copy; each is timed to its clip from the first frame.
        static Dictionary<string, List<FMOD.Sound>> _own; static bool _grouped; static FMOD.ChannelGroup _group; static int _last = -1; static FMOD.Channel _channel;
        static bool Own { get { if (_own == null) Load(); return _own.ContainsKey("roll_light") && _own.ContainsKey("roll_medium") && _own.ContainsKey("roll_heavy") && _own.ContainsKey("backstep"); } }
        static void Load()
        {
            _own = new Dictionary<string, List<FMOD.Sound>>(); int n = 0; string dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "ERCombatTG", "sounds");
            if (System.IO.Directory.Exists(dir))
                foreach (var file in System.IO.Directory.GetFiles(dir, "*.wav"))
                {
                    string name = System.IO.Path.GetFileNameWithoutExtension(file); int cut = name.LastIndexOf('_'); if (cut < 1) continue;
                    var got = RuntimeManager.CoreSystem.createSound(file, FMOD.MODE.CREATESAMPLE | FMOD.MODE._2D | FMOD.MODE.LOOP_OFF, out FMOD.Sound sound);
                    if (got != FMOD.RESULT.OK) { Plugin.Log.LogWarning("Could not read " + file + ": " + got); continue; }
                    if (!_own.TryGetValue(name.Substring(0, cut), out var list)) _own[name.Substring(0, cut)] = list = new List<FMOD.Sound>(); list.Add(sound); n++;
                }
            foreach (var pack in new[] { System.IO.Path.Combine(dir, "steps.pak"), System.IO.Path.Combine(dir, "crits.pak"), System.IO.Path.Combine(dir, "swings.pak"), System.IO.Path.Combine(dir, "shouts.pak") })      // the footsteps, all in one; and parries and critical hits
            if (System.IO.File.Exists(pack))
                using (var r = new System.IO.BinaryReader(System.IO.File.OpenRead(pack)))
                {
                    int count = r.ReadInt32() == 0x50535245 ? r.ReadInt32() : 0;
                    for (int i = 0; i < count; i++)
                    {
                        string name = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())); var data = r.ReadBytes(r.ReadInt32());
                        var info = new FMOD.CREATESOUNDEXINFO { length = (uint)data.Length }; info.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(info);
                        if (RuntimeManager.CoreSystem.createSound(data, FMOD.MODE.OPENMEMORY | FMOD.MODE.CREATESAMPLE | FMOD.MODE._2D | FMOD.MODE.LOOP_OFF, ref info, out FMOD.Sound sound) != FMOD.RESULT.OK) continue;
                        name = name.Substring(0, name.LastIndexOf('_')); if (!_own.TryGetValue(name, out var list)) _own[name] = list = new List<FMOD.Sound>(); list.Add(sound); n++;
                    }
                }
            try { ReadCues(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dir), "swings_tg.txt")); } catch (Exception e) { Cues.Clear(); Plugin.Log.LogWarning("Swing timings: " + e.Message); }
            Plugin.Log.LogInfo(n + " ELDEN RING sounds loaded" + (Cues.Count > 0 ? ", swings for " + Cues.Count + " moves" : ""));
        }
        internal static void Recording(string name, float volume, bool quiet = false)
        {
            if (!_own.TryGetValue(name, out var list)) return; int pick = UnityEngine.Random.Range(0, list.Count); if (pick == _last && list.Count > 1) pick = (pick + 1) % list.Count; _last = pick;
            // Among the game's own effects, so that its volume setting holds for these too; failing that, straight out at the same volume.
            if (!_grouped)
            {
                _grouped = true; _group = default;
                try
                {
                    if (Awaken.TG.Main.AudioSystem.BusGroup.SFX.TryGetBus(out var bus) && bus.lockChannelGroup() == FMOD.RESULT.OK && RuntimeManager.StudioSystem.flushCommands() == FMOD.RESULT.OK && bus.getChannelGroup(out var group) == FMOD.RESULT.OK) _group = group;
                }
                catch (Exception e) { Plugin.Log.LogWarning("Effects channel: " + e.Message); }
                if (!_group.hasHandle()) Plugin.Log.LogWarning("Rolls play outside the game's effects channel");
            }
            if (!_group.hasHandle()) volume *= Setting(Awaken.TG.Main.AudioSystem.AudioGroup.SFX) * Setting(Awaken.TG.Main.AudioSystem.AudioGroup.MASTER);
            var how = RuntimeManager.CoreSystem.playSound(list[pick], _group, true, out FMOD.Channel channel);
            if (how != FMOD.RESULT.OK && _group.hasHandle()) { _group = default; how = RuntimeManager.CoreSystem.playSound(list[pick], _group, true, out channel); }
            if (how == FMOD.RESULT.OK) { channel.setVolume(volume); channel.setPaused(false); }
            if (quiet) return; _channel = channel; Trace.Note("sound", name, how.ToString(), _group.hasHandle() ? "effects" : "direct");
        }
        static float Setting(Awaken.TG.Main.AudioSystem.AudioGroup group) { return group.TryGetVCA(out var vca) && vca.getVolume(out float v) == FMOD.RESULT.OK ? v : 1f; }
        /// The game's dash has a sound of its own, which a roll does not want.
        internal static bool DashAudioPrefix(bool attack)
        {
            try { return attack || _rollsOff || !Plugin.RollSounds.Value || !Driver.RollWanted || !Own; } catch (Exception e) { StopRolls(e); return true; }
        }

        // The game does not ship the names of its sounds, only their numbers.
        static readonly Dictionary<string, string> Ids = new Dictionary<string, string> {
            { "event:/SFX/Weapon/SwordHeavy/SFX_Weapon_SwordHeavy_Swing", "f70de10c-dcdd-49c7-ba08-beda89b9141c" },
            { "event:/SFX/Weapon/SwordHeavy/SFX_Weapon_SwordHeavy_SwingHeavy", "3f0bae06-3066-4639-b83a-afdce0cbe878" },
            { "event:/SFX/Weapon/SwordVeryHeavy/SFX_Weapon_SwordVeryHeavy_Swing", "8b57455e-7993-42e9-88f5-c329aa12a69b" },
            { "event:/SFX/Weapon/SwordVeryHeavy/SFX_Weapon_SwordVeryHeavy_SwingHeavy", "cbaf12d3-2e23-4134-bec9-28eb8c9d9a00" },
            { "event:/SFX/Weapon/DaggerLight/SFX_Weapon_DaggerLight_Swing", "75e5deba-6d83-419d-b46c-2c25a5cd7353" },
            { "event:/SFX/Weapon/DaggerLight/SFX_Weapon_DaggerLight_SwingHeavy", "905c4b25-34b0-4dc7-a018-61d916a991a1" },
            { "event:/SFX/Weapon/AxeMedium/SFX_Weapon_AxeMedium_Swing", "e25848f7-1914-45b3-aa43-d3ce54c6210b" },
            { "event:/SFX/Weapon/AxeMedium/SFX_Weapon_AxeMedium_SwingHeavy", "d58d821e-bdda-41a4-830a-4979fcc5820f" },
            { "event:/SFX/Weapon/AxeHeavy/SFX_Weapon_AxeHeavy_Swing", "3d821547-bb9c-4ee8-968c-e75ddd06f7a3" },
            { "event:/SFX/Weapon/AxeHeavy/SFX_Weapon_AxeHeavy_SwingHeavy", "55c4cfdd-bb39-495e-95d7-7b8afe447439" },
            { "event:/SFX/Weapon/ClubMedium/SFX_Weapon_ClubMedium_Swing", "5954a587-dbe7-4faf-96c4-d3be2d784b4f" },
            { "event:/SFX/Weapon/ClubMedium/SFX_Weapon_ClubMedium_SwingHeavy", "49d0371d-3a91-4c7f-8a47-dd191efa68a6" },
            { "event:/SFX/Weapon/HammerHeavy/SFX_Weapon_HammerHeavy_Swing", "317a92e2-b092-4f9f-ab60-e876a76715c3" },
            { "event:/SFX/Weapon/HammerHeavy/SFX_Weapon_HammerHeavy_SwingHeavy", "401cbc40-b532-4401-bc94-27d60c3e055f" },
            { "event:/SFX/Weapon/PolearmMedium/SFX_Weapon_PolearmMedium_Swing", "3e67c48c-b7fb-4881-b910-e5b150733d0c" },
            { "event:/SFX/Weapon/PolearmMedium/SFX_Weapon_PolearmMedium_SwingHeavy", "080ac22f-471a-4c15-a4b9-b51c29865157" },
            { "event:/SFX/Weapon/Fist/SFX_Fist_Swing", "390bc8f2-d5ba-4503-8483-5940fc6a8582" },
            { "event:/SFX/Weapon/SwordMedium/SFX_Weapon_SwordMedium_Swing", "e2324f4a-739f-47ed-8035-51caa956a92b" },
            { "event:/SFX/Weapon/SwordMedium/SFX_Weapon_SwordMedium_SwingHeavy", "c0150d8f-979a-4cac-8c5a-c1730d0cb069" },
            { "event:/SFX/Player/SFX_Player_Anim_Knockdown_HitGround", "7ce0f6e8-f443-4c29-866e-facb07b50c52" },
            { "event:/SFX/Player/SFX_Foley_Cloth_Move_Fast", "a3f62c16-262d-471d-94fe-b0f2d1508675" },
            { "event:/SFX/Player/SFX_Foley_Armor_Move_Fast", "53d7e05d-69c9-4b32-893c-baacde24781c" },
            { "event:/SFX/Player/SFX_Foley_Leather_Move_Fast", "e10e3bdb-7de8-4d6f-ae15-429cf366567f" },
        };

        // --- Out loud ------------------------------------------------------------
        static bool _shouted;
        /// The gathering of breath before it.
        internal static void Ready() { if (Has("roar_ready")) Recording("roar_ready", Plugin.RoarVolume.Value); }
        /// The hero's own voice, the loudest of it there is.
        internal static void Shout()
        {
            var hero = Hero.Current; string which = "none";
            // ELDEN RING's own shout, a woman's or a man's as the hero is.
            if (Plugin.RoarVoice.Value > 0)
            {
                bool woman = WithBodyFeatureExtension.GetGender(hero) == Awaken.TG.Main.Fights.NPCs.Gender.Female; string name = "shout-" + (woman ? "woman" : "man") + Mathf.Clamp(Plugin.RoarVoice.Value, 1, 6);
                if (Has(name)) { Recording(name, Plugin.RoarVolume.Value); if (!_shouted) { _shouted = true; Plugin.Log.LogInfo("Shouts with ELDEN RING's voice: " + name); } return; }
            }
            foreach (var kind in new[] { AliveAudioType.SpecialAttack, AliveAudioType.SpecialRelease, AliveAudioType.Attack, AliveAudioType.Hurt })
            {
                var sound = default(EventReference); try { sound = kind.RetrieveFrom(hero); } catch (NullReferenceException) { }
                if (!sound.IsNull && Play(sound, 2f)) { which = kind.EnumName; break; }
            }
            if (!_shouted) { _shouted = true; Plugin.Log.LogInfo("Shouts with the hero's voice for: " + which); }
        }
        static EventReference Named(string path)
        {
            if (!Known.TryGetValue(path, out var r)) { r = Ids.TryGetValue(path, out var id) ? new EventReference { Guid = FMOD.GUID.Parse(id) } : default; Known[path] = r; }
            return r;
        }
        static bool Play(EventReference sound, float volume)
        {
            var body = Hero.Current?.VHeroController; if (sound.IsNull || !body || volume <= 0) return false;
            if (!RuntimeManager.TryCreateInstance(sound, out FMOD.Studio.EventInstance voice, null)) return false;
            var at = body.CinemachineHeadTarget; voice.setVolume(volume);
            RuntimeManager.AttachInstanceToGameObject(voice, at ? at.transform : body.Transform, false, null); voice.start(); RuntimeManager.ReleaseInstance(voice); return true;
        }
        static void Stop(Exception e) { _swingsOff = true; Plugin.Log.LogError("Swing sounds: OFF. " + e); }
        static void StopRolls(Exception e) { _rollsOff = true; Plugin.Log.LogError("Roll sounds: OFF. " + e); }
    }
}
