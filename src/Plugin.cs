using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Animancer;
using Awaken.TG.Main.Animations.FSM.Heroes.Base;
using Awaken.TG.Main.Animations.FSM.Heroes.Machines;
using Awaken.TG.Main.Animations.FSM.Heroes.States.Melee;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Animations;
using Awaken.TG.Main.Heroes.MovementSystems;
using Awaken.TG.Main.Utility;
using Awaken.TG.Main.Utility.Animations;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ERCombatTG
{
    /// Shown for a while after starting, until the setup has been run.
    internal class SetupNote : MonoBehaviour
    {
        GUIStyle _style;
        void OnGUI()
        {
            if (Time.realtimeSinceStartup > 180) { Destroy(this); return; }
            if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _style.fontSize = Mathf.Max(14, Screen.height / 45); float w = Screen.width * 0.5f, h = Screen.height * 0.16f;
            GUI.Box(new Rect((Screen.width - w) / 2, Screen.height * 0.04f, w, h), "Elden Ring Combat is installed, but its animations are not made yet.\nClose the game and run \"Elden Ring Combat Setup.bat\" in the folder\nBepInEx\\plugins\\ERCombatTG. It needs your own copy of ELDEN RING.", _style);
        }
    }

    /// Elden Ring style combat for Tainted Grail: The Fall of Avalon (Mono branch).
    /// The rules (commit, buffer, cancel in recovery) follow Funny-Bones'
    /// ELDEN-RING-Combat-Rewrite (MIT). No Elden Ring data is contained here.
    [BepInPlugin("ercombattg", "Elden Combat in Tainted Grail", "0.38.1")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> StepSounds, Resting, KeepSheathed, Prompts, Parries, ParryForAll, ParrySlow, Criticals, Backstabs, Reactions, CritSounds, EldenSwings, Grips, GripHands, HoldPolearms, HoldWeapons, Staves, Casts, GroundRoll, Skills, UniqueSkills, PairedWeapons, GreatPairs, PairFromBag, PairWeight, AnyStamina, DodgeOnPress, ThirdPersonOnly, AllWeapons, Commit, BufferDodge, SlowMove, Recorder, Animations, Lunge, Rolls, Stand, Extra;
        internal static ConfigEntry<float> SprintCameraSpeed, SkillCost, SkillDamage, StepVolume, TwoHandDamage, ParryWindow, CritDamage, CritVolume; internal static ConfigEntry<string> Great, SkillChoice; internal static ConfigEntry<bool> Daggers, Bows, Axes, Blunt, RunHeavy, SprintCamera, Directional, LockOn, LockFirst, LockNext, PadLayout, FollowThrough, Unarmed, Crouch, QuickHeavy, CloseHits, Falls, SwingSounds, RollSounds, Finishers, Deaths, Fists, Paired; internal static ConfigEntry<string> Polearms; internal static ConfigEntry<float> TurnSpeed, LockRange; internal static ConfigEntry<KeyCode> SkillKey, LockKey, DodgeKey, PowerKey, GuardKey; internal static ConfigEntry<bool> EldenKeys, Console; internal static ConfigEntry<KeyCode> ConsoleKey; internal static ConfigEntry<int> RoarVoice; internal static ConfigEntry<bool> Beams; internal static ConfigEntry<float> BeamGlow; internal static ConfigEntry<string> BladeLook; internal static ConfigEntry<float> RoarVolume; internal static ConfigEntry<float> TapTime; internal static ConfigEntry<string> LockPad;
        internal static ConfigEntry<float> SwingVolume, RollVolume, RecoveryEnd, DodgeWindow, SwingMove, ChargeMove, LungeScale;
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        Harmony _harmony;

        void Awake()
        {
            Log = Logger;
            ThirdPersonOnly = Config.Bind("General", "ThirdPersonOnly", true, "Leave first person exactly as the game made it.");
            AllWeapons = Config.Bind("General", "AllMeleeWeapons", false, "Rules only: also commit swings of weapons that have no ELDEN RING moves yet.");
            Animations = Config.Bind("Animations", "Enabled", true, "Play the converted ELDEN RING moves (third person, one-handed swords). Needs moves_tg.bin.");
            Lunge = Config.Bind("Animations", "StepForward", true, "Attacks carry the hero forward as they do in ELDEN RING.");
            LungeScale = Config.Bind("Animations", "StepLength", 1f, "How far they carry, as a share of the real distance.");
            Rolls = Config.Bind("Animations", "Rolls", true, "Dodges are ELDEN RING rolls, and a backstep when standing still (third person, any weapon). Light, medium or heavy by armour weight.");
            Stand = Config.Bind("Animations", "Stance", true, "Stand, walk, run and sprint as in ELDEN RING while a one-handed sword is out (third person).");
            Extra = Config.Bind("Animations", "SpecialAttacks", true, "Attack right after a blocked hit is a guard counter; hold attack in the air for the heavy jump attack (one-handed swords).");
            EldenKeys = Config.Bind("Controls", "EldenRingKeys", true, "Keyboard and mouse as in ELDEN RING, with the keys below. false = the game's own keys.");
            PadLayout = Config.Bind("Controls", "EldenRingController", true, "ELDEN RING's gamepad layout: RB attack, RT power attack, LB block, LT Wyrd power, B dodge and sprint, A jump, Y interact, left stick crouch, right stick lock on, D-pad left quick wheel. false = the game's own buttons.");
            DodgeKey = Config.Bind("Controls", "DodgeSprintKey", KeyCode.LeftShift, "Tap to dodge, hold to sprint. The game's own dodge key works as well.");
            PowerKey = Config.Bind("Controls", "PowerAttackKey", KeyCode.Mouse1, "Power attack with a melee weapon; hold to charge (Mouse1 is the right button).");
            GuardKey = Config.Bind("Controls", "BlockKey", KeyCode.F, "Hold to block. With a spell in the left hand this key casts it.");
            StepSounds = Config.Bind("Sounds", "Footsteps", true, "ELDEN RING's footsteps for the ground underfoot, when its animations set the feet down. false = the game's own.");
            StepVolume = Config.Bind("Sounds", "FootstepVolume", 1f, "How loud: 0.5 is half as loud, 1.5 half as loud again.");
            Resting = Config.Bind("Animations", "Resting", true, "Third person: he sits down to rest, as at a Site of Grace, at a campfire or with the rest window, and gets up afterwards.");
            KeepSheathed = Config.Bind("Other mods", "KeepSheathedWeapons", true, "With the Visible Sheathed Gear mod: weapons on the back or hip stay there while the hero eats, drinks or needs his hands for something else.");
            Prompts = Config.Bind("Controls", "ButtonPrompts", true, "The keys and buttons shown on the screen are the ones this mod uses.");
            DodgeOnPress = Config.Bind("Controls", "DodgeOnPress", false, "true = dodge the moment the button goes down, not when it is let go. Sprinting then always begins with a dodge.");
            TapTime = Config.Bind("Controls", "TapSeconds", 0.22f, "Letting go sooner than this is a dodge; holding longer is a sprint.");
            Directional = Config.Bind("Camera", "DirectionalMovement", true, "Third person: the hero turns to where he is going and the camera moves freely around him. false = he always faces where the camera looks, as the game made it.");
            TurnSpeed = Config.Bind("Camera", "TurnSpeed", 720f, "How fast he turns, degrees a second.");
            RunHeavy = Config.Bind("Animations", "RunningHeavy", true, "A power attack while sprinting is ELDEN RING's running heavy, straight out of the run. false = he stops and winds up first.");
            SprintCamera = Config.Bind("Camera", "SprintFollow", true, "While sprinting without a locked target the camera slowly comes round behind the hero. Moving the camera yourself always comes first. Needs the directional movement above.");
            SprintCameraSpeed = Config.Bind("Camera", "SprintFollowSpeed", 55f, "How fast it turns when running straight to the side, in degrees a second.");
            LockOn = Config.Bind("Camera", "TargetLock", true, "Lock on to an enemy with the button below; flick the camera left or right for the next one.");
            LockKey = Config.Bind("Camera", "LockKey", KeyCode.Mouse2, "Keyboard key or mouse button to lock on (Mouse2 is the middle button).");
            LockPad = Config.Bind("Camera", "LockPad", "RightStick", new ConfigDescription("Gamepad button to lock on.", new AcceptableValueList<string>("RightStick", "LeftStick", "DPadUp", "DPadDown", "DPadLeft", "DPadRight", "LeftBumper", "None")));
            LockFirst = Config.Bind("Camera", "LockBeforePrompts", true, "With a weapon out or in a fight the lock button only locks on, and does not open the journal or an item from a message on the screen.");
            LockNext = Config.Bind("Camera", "LockNext", true, "When the target dies, lock on to the next enemy in view.");
            LockRange = Config.Bind("Camera", "LockRange", 28f, "How near an enemy must be, in the game's metres.");
            Unarmed = Config.Bind("Animations", "Unarmed", true, "ELDEN RING's standing, walking and running with the weapon put away too.");
            Crouch = Config.Bind("Animations", "Crouch", true, "ELDEN RING's crouching, sneaking and crouched rolls.");
            QuickHeavy = Config.Bind("Animations", "QuickHeavy", true, "Tapping the power attack swings a quick heavy at once; held, it swings by itself when fully charged. false = the game's own: a long wind-up, held until the button is let go.");
            SwingSounds = Config.Bind("Sounds", "Swings", true, "Weapon swings are heard as the blow passes. false = the game's own timing and loudness.");
            EldenSwings = Config.Bind("Sounds", "EldenRingSwings", true, "Swings sound as in ELDEN RING, once its sounds have been fetched. false = this game's own recordings.");
            SwingVolume = Config.Bind("Sounds", "SwingVolume", 1f, "How loud swings are. 0.5 = half, 2 = double.");
            RollSounds = Config.Bind("Sounds", "Rolls", true, "Rolls and backsteps are heard: pushing off, hitting the ground, coming up.");
            RollVolume = Config.Bind("Sounds", "RollVolume", 1f, "How loud rolls are. 0.5 = half, 2 = double.");
            Falls = Config.Bind("Animations", "Falls", true, "Falling, and landing from a height, as in ELDEN RING. false = the game's own.");
            CloseHits = Config.Bind("Animations", "CloseHits", true, "Swings also hit enemies pressed right up against the hero, whom the weapon itself passes by.");
            Deaths = Config.Bind("Animations", "Deaths", true, "Dying as in ELDEN RING. false = the game's ragdoll.");
            Finishers = Config.Bind("Animations", "Killmoves", true, "The game's own special kills, when a blow up close would finish somebody. false = he just dies from the blow, as in ELDEN RING.");
            FollowThrough = Config.Bind("Animations", "FollowThrough", true, "A blow that lands stops for a moment and then carries through, as in ELDEN RING. false = the game's own, which ends the swing on the enemy.");
            Polearms = Config.Bind("Weapons", "Polearms", "Auto", new ConfigDescription("Polearms fight as an ELDEN RING halberd (sweeps) or spear (thrusts). Auto goes by the weapon's name; Off leaves them to the game.", new AcceptableValueList<string>("Auto", "Halberd", "Spear", "Off")));
            Fists = Config.Bind("Weapons", "Fists", true, "Fists and gauntlets have ELDEN RING's two-fisted attacks.");
            Parries = Config.Bind("Criticals", "Parry", true, "Tapping block is ELDEN RING's parry: with the shield if there is one, else with the weapon. Holding it blocks. false = the game's own parry.");
            ParryForAll = Config.Bind("Criticals", "ParryWithoutSkill", true, "Parrying works from the start, as in ELDEN RING. false = only once the game's own skill for it is learnt.");
            ParryWindow = Config.Bind("Criticals", "ParrySeconds", 0.3f, "How long a parry can catch a blow. Higher is easier.");
            ParrySlow = Config.Bind("Criticals", "ParrySlowMotion", false, "The game's own slow motion after a parry.");
            Criticals = Config.Bind("Criticals", "Riposte", true, "A light attack in front of somebody parried or staggered is ELDEN RING's riposte. false also turns backstabs off.");
            Backstabs = Config.Bind("Criticals", "Backstab", true, "A light attack from right behind an enemy is ELDEN RING's backstab. Only for those who can be staggered.");
            Reactions = Config.Bind("Criticals", "EnemyReactions", true, "People hit by a riposte or backstab are run through and thrown down as in ELDEN RING. false = the game's own stagger, as for beasts and monsters.");
            CritDamage = Config.Bind("Criticals", "Damage", 3f, "A critical hit does at least this many times a normal blow's damage.");
            CritSounds = Config.Bind("Criticals", "Sounds", true, "ELDEN RING's sounds for them, once they have been fetched. false = the game's own.");
            CritVolume = Config.Bind("Criticals", "Volume", 1f, "How loud they are. 0.5 = half, 2 = double.");
            Grips = Config.Bind("Weapons", "Grips", true, "Hold interact and press attack: the weapon changes grip, one hand or both, with ELDEN RING's moves for it.");
            TwoHandDamage = Config.Bind("Weapons", "TwoHandDamage", 1.15f, "Blows with a weapon held in both hands do this many times the damage. 1 = no difference.");
            HoldWeapons = Config.Bind("Weapons", "HoldWeapons", true, "The same for every other weapon: heavy attacks, backstabs and landings do not push it out of the hand.");
            HoldPolearms = Config.Bind("Weapons", "HoldPolearms", true, "Spears and halberds stay in the hand during ELDEN RING moves, instead of where the game's own animation pushes them.");
            GripHands = Config.Bind("Weapons", "GripHands", true, "Any weapon in both hands: the left hand is fitted to the length of its handle and closed round it.");
            Casts = Config.Bind("Weapons", "SpellCasting", true, "Spells held in one hand are cast with ELDEN RING's movements (third person). The spells themselves are unchanged.");
            Skills = Config.Bind("Skills", "Enabled", true, "Weapon skills as in ELDEN RING, on the left trigger. The Wyrd power is then interact and the left trigger together.");
            UniqueSkills = Config.Bind("Skills", "UniqueSkills", true, "Some named weapons have a skill of their own: the Giant's Sword, Galahad's Mace, the Ravencrest Executioner.");
            SkillChoice = Config.Bind("Skills", "Choose", "", "Give a weapon any skill you like: its name, = and the skill, with ; between. For example: Highland Axe = GiantHunt; Oldsteel Sword = Quickstep. Skills: LionsClaw, Stamp, SpinningSlash, WildStrikes, SpinningStrikes, ChargeForth, SpinningWeapon, Endure, Quickstep, GiantHunt, PrelatesCharge, BarbaricRoar, LorettasSlash, StormAssault, BloodTax, ImpalingThrust, PiercingFang, SwordDance, DoubleSlash, Stormcaller, SquareOff, BloodhoundsStep, TransientMoonlight, MoonlightGreatsword.");
            Beams = Config.Bind("Skills", "Waves", true, "Transient Moonlight and Moonlight Greatsword send waves of light.");
            BeamGlow = Config.Bind("Skills", "WaveBrightness", 1f, "How bright the light is that the waves throw around them.");
            BladeLook = Config.Bind("Skills", "BladeEffect", "MagicFlames", new ConfigDescription("What is on the blade while it shines: the magic flames the game has on its Magic Sword, its mist, a plain shine, or nothing.", new AcceptableValueList<string>("MagicFlames", "Mist", "Shine", "None")));
            RoarVoice = Config.Bind("Skills", "RoarVoice", 1, new ConfigDescription("ELDEN RING's shout for Barbaric Roar: a woman's for a woman, a man's for a man. There are six voices for each, 1 to 6. 0 = the game's own voice.", new AcceptableValueRange<int>(0, 6)));
            RoarVolume = Config.Bind("Skills", "RoarVolume", 1f, "How loud the shout is.");
            SkillKey = Config.Bind("Skills", "SkillKey", KeyCode.Mouse3, "Keyboard key or mouse button for the weapon skill (Mouse3 is the first side button).");
            SkillCost = Config.Bind("Skills", "ManaCost", 1f, "How much mana they take. 1 = what ELDEN RING asks, 0.5 = half, 0 = nothing.");
            SkillDamage = Config.Bind("Skills", "Damage", 1f, "Their damage, times this.");
            Staves = Config.Bind("Weapons", "Staves", true, "Staves and wands are swung with ELDEN RING's staff moves, in one hand or both. Spells stay the game's own.");
            GreatPairs = Config.Bind("Weapons", "PairedGreatWeapons", true, "Hold interact and press block: a second two-handed sword, axe or hammer of the same kind goes in the left hand, if you have one.");
            PairFromBag = Config.Bind("Weapons", "PairFromBag", true, "The second one may lie in the bag. false = it has to be in another weapon slot.");
            PairWeight = Config.Bind("Weapons", "PairWeight", true, "Two great weapons at once count towards the light, medium and heavy load, as armour does.");
            PairedWeapons = Config.Bind("Weapons", "PairedWeapons", true, "Two swords, axes or maces at once have ELDEN RING's paired attacks. With an unlike pair the right hand's weapon decides.");
            Paired = Config.Bind("Weapons", "PairedDaggers", true, "Two daggers at once have ELDEN RING's paired attacks.");
            Daggers = Config.Bind("Weapons", "Daggers", true, "A dagger in the main hand uses ELDEN RING's dagger moves. Two daggers at once are still the game's own.");
            Bows = Config.Bind("Weapons", "Bows", true, "Carry, draw, aim and loose a bow as in ELDEN RING (third person). Shooting itself is unchanged.");
            Axes = Config.Bind("Weapons", "Axes", true, "One-handed and two-handed axes use ELDEN RING's axe and greataxe moves.");
            Blunt = Config.Bind("Weapons", "Blunt", true, "Clubs, maces and hammers, one-handed and two-handed, use ELDEN RING's hammer and great hammer moves.");
            Great = Config.Bind("Weapons", "Greatswords", "Greatsword", new ConfigDescription("How two-handed swords fight: as an ELDEN RING greatsword (Claymore), as a slower colossal sword, or Off for the game's own.", new AcceptableValueList<string>("Greatsword", "Colossal", "Off")));
            Commit = Config.Bind("Commitment", "Enabled", true, "A swing cannot be cancelled by block or dodge until its recovery begins.");
            RecoveryEnd = Config.Bind("Commitment", "RecoveryEnd", 0.9f, "How much of the swing animation plays before returning to idle, 0-1. The game uses 0.75.");
            BufferDodge = Config.Bind("Dodge", "Buffer", true, "A dodge pressed during a swing comes out as soon as recovery allows it.");
            GroundRoll = Config.Bind("Dodge", "RollFromGround", true, "Knocked to the ground, a dodge rolls you out of it (third person).");
            DodgeWindow = Config.Bind("Dodge", "BufferSeconds", 0.6f, "How long a pressed dodge is remembered.");
            if (Mathf.Approximately(DodgeWindow.Value, 0.4f)) DodgeWindow.Value = 0.6f;      // the old standard value
            AnyStamina = Config.Bind("Dodge", "AnyStamina", true, "As in ELDEN RING, any stamina left is enough to dodge. false = the game's rule: the whole cost or nothing.");
            SlowMove = Config.Bind("Movement", "SlowDuringSwing", true, "Slow walking and running while a swing is committed.");
            SwingMove = Config.Bind("Movement", "SwingSpeed", 0.35f, "Movement speed while swinging, as a share of normal.");
            ChargeMove = Config.Bind("Movement", "ChargeSpeed", 0.5f, "Movement speed while charging a heavy, as a share of normal.");
            Console = Config.Bind("Debug", "Console", false, "Open the game's own developer console with a key. Using it marks the save as cheated: use a separate save.");
            ConsoleKey = Config.Bind("Debug", "ConsoleKey", KeyCode.F10, "The key for it.");
            Recorder = Config.Bind("Debug", "Recorder", false, "Write states, clips, animation events and hits to BepInEx/ERCombatTG. Changes nothing in the game.");

            _harmony = new Harmony("ercombattg");
            var melee = typeof(MeleeFSM);
            var move = typeof(HumanoidMovementBase);
            Module("Commitment", () => {
                Hooks.WantToBlock = Getter<MeleeFSM>(melee, "get_WantToBlock");
                var swap = Own(nameof(Hooks.SwapWantToBlock));
                Hook(Find(melee, "LightAttackStateUpdate"), transpiler: swap);
                Hook(Find(melee, "HeavyAttackStateUpdate"), transpiler: swap);
                var cut = Own(nameof(Hooks.SwapRecoveryEnd));
                foreach (var t in new[] { typeof(LightAttack), typeof(LightAttackInitial), typeof(LightAttackForward), typeof(HeavyAttackEnd) })
                    Hook(Find(t, "OnUpdate"), transpiler: cut);
            });
            Module("Dodge", () => {
                Hooks.CanDash = Getter<HumanoidMovementBase>(move, "get_CanDash");
                Hooks.PayDashCost = Getter<HumanoidMovementBase>(move, "PayDashCost");
                Hooks.DashVector = (Func<HumanoidMovementBase, Vector2>)Delegate.CreateDelegate(typeof(Func<HumanoidMovementBase, Vector2>), Find(move, "GetDashInputVector"));
                Hooks.Dash = (Action<HumanoidMovementBase, Vector2>)Delegate.CreateDelegate(typeof(Action<HumanoidMovementBase, Vector2>), Find(move, "Dash"));
                Hooks.InDashAttack = Field(move, "_inDashAttack");
                Hooks.IsDashing = Field(move, "_isDashing"); Driver.DashCooldown = Field(move, "_dashCooldown"); Hooks.DashCost = (Func<HumanoidMovementBase, float>)Delegate.CreateDelegate(typeof(Func<HumanoidMovementBase, float>), Find(move, "get_DashCost"));
                Hooks.FinishDash = (Action<HumanoidMovementBase>)Delegate.CreateDelegate(typeof(Action<HumanoidMovementBase>), Find(move, "FinishDashing"));
                Hook(Find(move, "get_DashAllowedByStamina"), Own(nameof(Hooks.DashStaminaPrefix)));
                Hook(Find(move, "PayDashCost"), Own(nameof(Hooks.DashPayPrefix)));
                Hook(Find(move, "get_CanDash"), postfix: Own(nameof(Hooks.CanDashPostfix)));
                Hook(Find(move, "HandleDashing"), Own(nameof(Hooks.HandleDashingPrefix)), Own(nameof(Hooks.HandleDashingPostfix)));
                Hook(Find(move, "Dash"), postfix: Own(nameof(Hooks.DashPostfix)));
            });
            Module("Movement", () => {
                Hooks.IsDashing = Field(move, "_isDashing");
                Hook(Find(move, "GetModifiedTargetSpeed"), postfix: Own(nameof(Hooks.TargetSpeedPostfix)));
            });
            Module("Animations", () => {
                var file = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "moves_tg.bin");
                if (!File.Exists(file)) { Driver.Off = true; Log.LogWarning("No moves_tg.bin: attacks keep the game's own animations. Run \"Elden Ring Combat Setup.bat\" in BepInEx\\plugins\\ERCombatTG."); gameObject.AddComponent<SetupNote>(); return; }
                Library.Load(file); { var hurts = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "hurts_tg.bin"); if (File.Exists(hurts)) Library.Load(hurts); } { var crits = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "crits_tg.bin"); if (File.Exists(crits)) Library.Load(crits); else Log.LogWarning("No crits_tg.bin: no parries, ripostes or backstabs of ELDEN RING's."); } Driver.LoadSlides(Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "slides_tg.txt")); Log.LogInfo(Library.Moves.Count + " moves loaded");
                Hook(Find(typeof(MeleeAttackAnimatorState), "OnUpdate"), postfix: Mine("MeleeUpdatePostfix"));
                Hook(Find(typeof(MeleeAttackAnimatorState), "get_CanPerformNewAction"), postfix: Mine("CanActPostfix"));
                Hook(Find(typeof(HeavyAttackStart), "OnUpdate"), postfix: Mine("HeavyStartPostfix"));
                Hook(Find(typeof(HeavyAttackWait), "OnUpdate"), postfix: Mine("HeavyWaitPostfix"));
                Hook(Find(typeof(HeroAnimatorState), "OnNodeLoaded"), postfix: Own(nameof(Hooks.EnteredPostfix)));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.CharacterWeapon), "AttachUpdates"), postfix: Mine("WeaponPostfix"));
                Hook(Find(move, "LungeDash"), Mine("LungePrefix"));
                Hook(Find(move, "ApplyWalkMovement"), postfix: Mine("WalkPostfix"));
                Hooks.InDashAttack = Field(move, "_inDashAttack"); Hooks.IsDashing = Field(move, "_isDashing"); Driver.DashCooldown = Field(move, "_dashCooldown");
                Hook(Find(move, "Dash"), Mine("DashPrefix"), Mine("DashPostfix"));
                Hook(Find(move, "HandleDashing"), postfix: Own(nameof(Hooks.RollPostfix)));
                Hook(Find(move, "ApplyLinearMovement"), postfix: Mine("LinearPostfix"));
                Hook(Find(move, "ApplyAirMovement"), postfix: Mine("AirPostfix"));
                Hook(Find(move, "get_CanJump"), postfix: Mine("CanJumpPostfix"));
                Hook(Find(melee, "GeneralStateUpdate"), Mine("GeneralUpdatePrefix"));
                Driver.WantsLight = Getter<MeleeFSM>(melee, "get_WantToPerformLightAttack"); Driver.CanHeavy = Getter<MeleeFSM>(melee, "get_CanUseHeavyAttacks");
                Hook(Find(typeof(BowFSM), "GeneralStateUpdate"), Mine("BowUpdatePrefix"));
                Hook(Find(melee, "BlockStateUpdate"), Mine("BlockUpdatePrefix"));
                Hook(Find(melee, "HitStop"), Mine("HitStopPrefix")); Driver.ChargeTime = Field(melee, "_heavyAttackChargeDuration");
                Hook(Find(typeof(FinisherHandlingElement), "TryTriggerFinisherBeforeAttack"), Mine("FinisherPrefix"));
                Hook(Find(typeof(DualHandedFSM), "get_Restriction"), postfix: Mine("RestrictionPostfix"));
                Hook(Find(typeof(TwoHandedFSM), "get_Restriction"), postfix: Mine("RestrictionPostfix"));
                Hook(Find(typeof(DualHandedFSM), "get_IsInDualHandedAttack"), postfix: Mine("DualAttackPostfix"));
                Hook(Find(typeof(HeroAnimatorSubstateMachine), "get_LightAttackCost"), postfix: Mine("LightCostPostfix"));
                Hook(Find(typeof(HeroWeaponEvents), "TriggerAnimancerEvent", typeof(ARAnimationEventData)), Mine("EventPrefix"));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.CharacterWeapon), "ProcessUpdate"), Mine("SweepPrefix"));
                Hook(Find(typeof(CameraShakesFSM), "DashCamera"), Mine("DashCameraPrefix"));
                Hook(Find(melee, "get_ShouldUseForwardAttack"), postfix: Mine("ForwardPostfix"));
                Hook(Find(typeof(Awaken.Kandra.KandraRendererManager), "OnPreLateUpdateEnd"), Mine("BodyReadPrefix"));
            });
            Module("Criticals", () => {
                var parry = typeof(Awaken.TG.Main.Heroes.Combat.HeroParry); var state = typeof(Awaken.TG.Main.Animations.FSM.Heroes.States.Block.BlockParry); var enemy = typeof(Awaken.TG.Main.AI.Combat.Attachments.EnemyBaseClass);
                Crit.Make = parry.GetConstructors(Any).First(c => c.GetParameters().Length == 1); Crit.Interrupt = Find(enemy, "InterruptBehaviourWith"); Crit.Leaving = Field(typeof(Awaken.TG.Main.AI.Combat.Behaviours.BaseBehaviours.StaggerBehaviour), "_isExiting"); Crit.Left = Field(typeof(Awaken.TG.Main.AI.Combat.Behaviours.BaseBehaviours.StaggerBehaviour), "_durationRemaining");
                MethodInfo C(string n) { return typeof(Crit).GetMethod(n, Any); }
                Hook(Find(parry, "Parry"), C("ParryPrefix"));
                Hook(Find(parry, "OnTakingDamage"), C("BlowPrefix"), C("BlowPostfix")); Hook(Find(parry, "OnTakingDamage"), postfix: C("MetPostfix"));
                Hook(Find(typeof(Awaken.TG.Main.Fights.Modifiers.SlowDownTime), "SlowTime"), C("SlowPrefix"));
                Hook(Find(typeof(Awaken.TG.Main.AudioSystem.FMODManager), "PlayBlockAudio"), C("BlockAudioPrefix"));
                Hook(Find(typeof(Awaken.TG.Main.Fights.NPCs.NpcElement), "EnterParriedState"), postfix: C("ParriedPostfix"));
                Hook(Find(state, "OnUpdate"), postfix: C("ParryUpdatePostfix")); Hook(Find(state, "get_CanPerformNewAction"), postfix: C("ParryActPostfix"));
                Hook(Find(typeof(MeleeFSM), "BackStabStateUpdate"), Mine("BackStabPrefix"));
            });
            Module("Enemy steps", () => { Hook(Find(typeof(Awaken.TG.Main.AI.Movement.Controllers.NpcController), "OnAnimatorMoved"), typeof(Victim).GetMethod("RootPrefix", Any)); });
            Module("Facing", () => {
                var camera = typeof(Awaken.TG.Main.Heroes.Combat.HeroCamera);
                Facing.TurnBy = AccessTools.FieldRefAccess<Awaken.TG.Main.Heroes.Combat.HeroCamera, float>("_rotationVelocity");
                Facing.Assisted = AccessTools.FieldRefAccess<Awaken.TG.Main.Heroes.Combat.HeroCamera, Transform>("_lockedTarget");
                Facing.SetYaw = (Action<Awaken.TG.Main.Heroes.Combat.HeroCamera, float>)Delegate.CreateDelegate(typeof(Action<Awaken.TG.Main.Heroes.Combat.HeroCamera, float>), Find(camera, "SetFreeLookYaw"));
                Facing.SetPitch = (Action<Awaken.TG.Main.Heroes.Combat.HeroCamera, float>)Delegate.CreateDelegate(typeof(Action<Awaken.TG.Main.Heroes.Combat.HeroCamera, float>), Find(camera, "set_CinemachineTargetPitch"));
                Facing.DropAssist = (Action<Awaken.TG.Main.Heroes.Combat.HeroCamera>)Delegate.CreateDelegate(typeof(Action<Awaken.TG.Main.Heroes.Combat.HeroCamera>), Find(camera, "DisableLockToTarget"));
                Hook(Find(camera, "UpdateFreeLook"), typeof(Facing).GetMethod("FreeLookPrefix", Any));
                Hook(Find(move, "GetBaseTargetSpeed"), typeof(Facing).GetMethod("BaseSpeedPrefix", Any));
                Hook(Find(move, "SprintingRequirementsMet"), typeof(Facing).GetMethod("SprintPrefix", Any));
                Hook(Find(move, "GetInputVector"), postfix: typeof(Facing).GetMethod("InputPostfix", Any));
                gameObject.AddComponent<LockDot>(); gameObject.AddComponent<Beam>();
                Effects.HitEffect = typeof(Awaken.TG.Main.AI.Fights.Projectiles.ProjectileVisualData).GetField("hitVFX", Any); Effects.TrailOf = typeof(Awaken.TG.Main.Heroes.Combat.CharacterWeapon).GetField("_weaponTrail", Any); Effects.TrailMaterial = typeof(XftWeapon.XWeaponTrail).GetField("MyMaterial", Any);
                Hook(Find(typeof(Awaken.TG.Main.UI.ButtonSystem.Prompt), "Accept"), typeof(Buttons).GetMethod("PromptPrefix", Any));
            });
            Module("Sounds", () => {
                Sound.Step = Find(typeof(Awaken.TG.Main.Heroes.FootSteps.VHeroFootsteps), "FootStep");
                Hook(Find(typeof(HeroWeaponEvents), "PlayItemAudio"), typeof(Sound).GetMethod("ItemAudioPrefix", Any));
                Hook(Find(typeof(HeroDash), "PlayDashAudio"), typeof(Sound).GetMethod("DashAudioPrefix", Any));
            });
            Module("Handles", () => {
                Hook(Find(typeof(Awaken.ECS.DrakeRenderer.Authoring.DrakeLodGroup), "Spawn"), typeof(Grip).GetMethod("MeshPrefix", Any));
                Hook(Find(typeof(Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer), "Spawn"), typeof(Grip).GetMethod("LoneMeshPrefix", Any));
            });
            Module("Both weapons", () => {
                var dealing = typeof(Awaken.TG.Main.Heroes.Combat.CharacterDealingDamage);
                Hook(Find(dealing, "AlreadyDealtDamageWithItem"), Mine("AlreadyPrefix")); Hook(Find(dealing, "AddDamageDealtTo"), postfix: Mine("StruckPostfix")); Hook(Find(dealing, "OnAttackBegun"), postfix: Mine("AnewPostfix"));
            });
            Module("Great pairs", () => {
                var weapon = typeof(Awaken.TG.Main.Heroes.Combat.CharacterWeapon); var pairs = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "pairs_tg.bin");
                Pair.Sweeping = Find(weapon, "ProcessUpdate"); Pair.Attack = Field(weapon, "_currentAttackParameters"); Pair.Pivot = Field(weapon, "<ColliderPivot>k__BackingField");
                if (File.Exists(pairs) && Library.Ready) Library.Load(pairs); else Log.LogWarning("No pairs_tg.bin: two great weapons cannot be held at once.");
            });
            Module("Rolling off the ground", () => Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.HeroKnockdown), "OnUpdate"), postfix: typeof(Ground).GetMethod("UpdatePostfix", Any)));
            Module("Casting", () => {
                var casts = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "casts_tg.bin");
                if (File.Exists(casts) && Library.Ready) Library.Load(casts); else Log.LogWarning("No casts_tg.bin: spells are cast as the game has it.");
            });
            Module("Staves", () => {
                var staff = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "staff_tg.bin");
                if (File.Exists(staff) && Library.Ready) Library.Load(staff); else Log.LogWarning("No staff_tg.bin: staves are swung as clubs.");
            });
            Module("Weight of a pair", () => {
                var load = typeof(Awaken.TG.Main.Heroes.Items.ArmorWeight); Hook(Find(load, "CalculateCurrentEquipmentWeight"), postfix: typeof(Pair).GetMethod("WeightPostfix", Any)); Pair.Recount = Find(load, "CalculateArmorWeight");
            });
            Module("Two-handing damage", () => { Hook(Find(typeof(Awaken.TG.Main.Character.HealthElement), "TakeDamage"), typeof(Grip).GetMethod("HarderPrefix", Any)); });
            Module("Weapon skills", () => {
                var arts = Path.Combine(Paths.BepInExRootPath, "ERCombatTG", "arts_tg.bin"); if (File.Exists(arts) && Library.Ready) Library.Load(arts); else Log.LogWarning("No arts_tg.bin: no weapon skills.");
                Hook(Find(typeof(Awaken.TG.Main.Character.HealthElement), "TakeDamage"), typeof(Art).GetMethod("DamagePrefix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.HeroKnockdown), "EnterKnockdown"), typeof(Art).GetMethod("KnockdownPrefix", Any));
            });
            Module("Grips", () => {
                Hook(Find(typeof(OneHandedFSM), "get_UseBlockWithoutShield"), postfix: typeof(Grip).GetMethod("NoShieldPostfix", Any));
                Hook(Find(typeof(OneHandedFSM), "get_CanBlock"), postfix: typeof(Grip).GetMethod("CanBlockPostfix", Any));
                Hook(Find(typeof(MagicOffHandFSM), "GeneralStateUpdate"), typeof(Grip).GetMethod("CastPrefix", Any));
                Hook(Find(typeof(DualHandedFSM), "get_IsUsingMainHand"), postfix: typeof(Grip).GetMethod("MainHandPostfix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.HeroBlock), "GetStatsItem"), postfix: typeof(Grip).GetMethod("BlockItemPostfix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.HeroBlock), "GetBlockingWeapon"), postfix: typeof(Grip).GetMethod("BlockWeaponPostfix", Any));
            });
            Module("Close hits", () => {
                var weapon = typeof(Awaken.TG.Main.Heroes.Combat.CharacterWeapon); Close.Attack = Field(weapon, "_currentAttackParameters"); Close.Land = Find(weapon, "OnBoxCastHit");
                Hook(Find(weapon, "ProcessUpdate"), postfix: typeof(Close).GetMethod("SweepPostfix", Any));
            });
            Module("Death", () => {
                var rag = typeof(DeathRagdollHeroBehaviour); Death.Toggle = Find(rag, "ToggleComponents");
                Hook(Find(rag, "OnDeath"), typeof(Death).GetMethod("OnDeathPrefix", Any));
                Hook(Find(rag, "DisableRagdoll"), typeof(Death).GetMethod("RevivePrefix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.VHeroController), "SetWeaponHold"), typeof(Death).GetMethod("WeaponPrefix", Any));
            });
            Module("Death screen", () => {
                var step = typeof(HeroDeath).GetNestedTypes(Any).First(t => t.Name.StartsWith("<ShowDeathUI>"));
                Hook(Find(step, "MoveNext"), transpiler: typeof(Death).GetMethod("ScreenLater", Any));
            });
            Module("Controls", () => {
                var input = typeof(PlayerInput); var any = typeof(HeroAnimatorSubstateMachine);
                Keys.Inverse = Getter<HeroAnimatorSubstateMachine>(any, "get_InverseHands");
                foreach (var pair in new[] { "Down", "Held", "LongHeld", "Up", "LongPressUp" })
                    Hook(Find(input, "GetButton" + pair), postfix: typeof(Keys).GetMethod(pair + "Postfix", Any));
                Hook(Find(any, "IsAttackHeld"), postfix: typeof(Keys).GetMethod("AttackHeldPostfix", Any));
                Hook(Find(any, "IsAttackDown"), postfix: typeof(Keys).GetMethod("AttackDownPostfix", Any));
                Hook(Find(any, "IsAttackUp"), postfix: typeof(Keys).GetMethod("AttackUpPostfix", Any));
                Hook(Find(any, "IsAttackLongHeld"), postfix: typeof(Keys).GetMethod("AttackLongPostfix", Any));
                Hook(Find(move, "ResolveSprintingState"), typeof(Keys).GetMethod("SprintStatePrefix", Any));
            });
            Module("Footsteps", () => {
                Hook(Find(typeof(Awaken.TG.Main.Heroes.FootSteps.VHeroFootsteps), "FootStep"), typeof(Steps).GetMethod("FootStepPrefix", Any));
                Hook(Find(typeof(Awaken.TG.Main.AudioSystem.FMODManager), "PlayOneShot", typeof(FMODUnity.EventReference), typeof(Vector3), typeof(UnityEngine.Object), typeof(FMODUnity.FMODParameter[])), typeof(Steps).GetMethod("PlayPrefix", Any));
            });
            Module("Resting", () => {
                var fire = typeof(Awaken.TG.Main.Locations.StartFireplaceBaseAction);
                Hook(Find(fire, "PlayHeroAnimation"), postfix: typeof(Rest).GetMethod("FirePostfix", Any)); Hook(Find(fire, "EndHeroAnimation"), postfix: typeof(Rest).GetMethod("FireEndPostfix", Any));
            });
            Module("Other mods", () => { Hook(Find(typeof(Awaken.TG.Main.Heroes.Combat.CharacterHandBase), "HideWeapon"), typeof(Others).GetMethod("HidePrefix", Any)); });
            Module("Button prompts", () => {
                var icons = typeof(Awaken.TG.Main.Utility.UI.Keys.UIKeyMapping); Pad.Cache = Field(icons, "_cache"); Pad.KeyPictures = Field(icons, "keyboard"); Pad.MousePictures = Field(icons, "mouse");
                Pad.Elements = Field(Pad.Cache.FieldType.GetGenericArguments()[1], "_elements");
                Hook(Find(icons, "RefreshCache"), postfix: typeof(Pad).GetMethod("PicturesPostfix", Any));
            });
            if (Console.Value) Module("Console", () => {
                var cheats = typeof(Awaken.TG.Debugging.Cheats.CheatController); var qc = typeof(QFSW.QC.QuantumConsole);
                Con.TurnOn = Find(cheats, "TurnCheatsOn"); ConHelp.IsOn = Find(cheats, "get_CheatsOn"); Con.KeysOf = Field(qc, "_keyConfig"); Con.State = Field(qc, "_supportedState");
                Con.Give = Find(typeof(Awaken.TG.Debugging.Cheats.QuantumConsoleTools.QCTemplateTools), "GiveItem", typeof(Awaken.TG.Main.Heroes.Items.ItemTemplate), typeof(int), typeof(int));
                Hook(Find(qc, "InvokeCommand", typeof(string)), typeof(Con).GetMethod("InvokePrefix", Any));
                gameObject.AddComponent<Con>();
            });
            Module("Controller", () => {
                Hook(Find(typeof(Awaken.TG.Main.Settings.Gameplay.QuickUseWheelSetting), "get_HoldEnabled"), postfix: typeof(Pad).GetMethod("WheelHoldPostfix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Settings.Controls.GameControls), "SaveAll"), typeof(Pad).GetMethod("SavePrefix", Any), typeof(Pad).GetMethod("SavePostfix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Heroes.Development.WyrdPowers.WyrdSkillActivation), "Handle"), typeof(Pad).GetMethod("WyrdPrefix", Any));
                Hook(Find(typeof(Awaken.TG.Main.Stories.Quests.QuestTracker), "Handle"), typeof(Pad).GetMethod("QuestPrefix", Any));
            });
            Module("Recorder", () => {
                Hook(Find(typeof(HeroAnimatorState), "OnNodeLoaded"), postfix: typeof(Trace).GetMethod("NodePostfix", Any));
                Hook(Find(typeof(HeroWeaponEvents), "TriggerAnimancerEvent", typeof(ARAnimationEventData)), postfix: typeof(Trace).GetMethod("EventPostfix", Any));
            });
        }

        void LateUpdate() { Trace.Input(); Trace.Tick(); }
        void OnApplicationQuit() { Trace.Close(); }

        void Module(string name, Action install)
        {
            try { install(); Log.LogInfo(name + ": ready"); }
            catch (Exception e) { Log.LogError(name + ": OFF, the game code it needs was not as expected. " + e); Hooks.Off(name); }
        }

        void Hook(MethodBase target, MethodInfo prefix = null, MethodInfo postfix = null, MethodInfo transpiler = null)
        {
            _harmony.Patch(target, prefix == null ? null : new HarmonyMethod(prefix), postfix == null ? null : new HarmonyMethod(postfix), transpiler == null ? null : new HarmonyMethod(transpiler));
        }

        internal static MethodInfo Find(Type type, string name, params Type[] args)
        {
            var m = args.Length == 0 ? type.GetMethod(name, Any) : type.GetMethod(name, Any, null, args, null);
            return m ?? throw new MissingMethodException(type.FullName, name);
        }
        static MethodInfo Mine(string name) { return typeof(Driver).GetMethod(name, Any); }
        static MethodInfo Own(string name) { return typeof(Hooks).GetMethod(name, Any); }
        static FieldInfo Field(Type type, string name) { return type.GetField(name, Any) ?? throw new MissingFieldException(type.FullName, name); }
        static Func<T, bool> Getter<T>(Type type, string name) { return (Func<T, bool>)Delegate.CreateDelegate(typeof(Func<T, bool>), Find(type, name)); }
    }

    /// What the hero's melee state machine is doing, refreshed by the game's own
    /// per-frame attack updates, so it can never outlive an attack.
    internal static class Swing
    {
        static int _frame = -10;
        static bool _committed, _charging, _eligible;
        internal static MeleeFSM Fsm, LastFsm;

        internal static void Observe(MeleeFSM fsm)
        {
            Fsm = fsm; _frame = Time.frameCount;
            _eligible = Eligible(fsm);
            var state = fsm.CurrentAnimatorState;
            bool swing = state is MeleeAttackAnimatorState;
            _committed = _eligible && swing && !state.CanPerformNewAction;
            _charging = _eligible && !swing;
        }
        internal static bool IsPilot(MeleeFSM fsm) { LastFsm = fsm; return Driver.SetOf(fsm) != null; }
        static bool Eligible(MeleeFSM fsm)
        {
            if (Plugin.ThirdPersonOnly.Value && !Hero.TppActive) return false;
            if (Plugin.AllWeapons.Value) return true;
            return Driver.SetOf(fsm) != null;
        }
        static bool Fresh { get { return Time.frameCount - _frame <= 1; } }
        internal static bool Active { get { return Fresh && _eligible; } }
        internal static bool Committed { get { return Fresh && _committed; } }
        internal static bool NoBlock { get { return Fresh && _eligible && Driver.Playing ? !Driver.CanBlock && !_charging : Committed; } }
        internal static bool NoDodge { get { return Driver.Rolling ? !Driver.CanDodge : Fresh && _eligible && Driver.Playing ? !Driver.CanDodge && !_charging : Committed; } }
        internal static bool Charging { get { return Fresh && _charging; } }
    }

    internal static class Hooks
    {
        internal static Func<MeleeFSM, bool> WantToBlock;
        internal static Func<HumanoidMovementBase, bool> CanDash, PayDashCost;
        internal static Func<HumanoidMovementBase, Vector2> DashVector;
        internal static Action<HumanoidMovementBase, Vector2> Dash;
        internal static FieldInfo InDashAttack, IsDashing;
        static bool _commitOff, _dodgeOff, _moveOff;
        static float _dodgePressed = float.NegativeInfinity;

        internal static void Off(string module)
        {
            if (module == "Commitment") _commitOff = true;
            if (module == "Dodge") _dodgeOff = true;
            if (module == "Movement") _moveOff = true;
            if (module == "Animations") Driver.Off = true;
            if (module == "Grips") Plugin.Grips.Value = false;
            if (module == "Footsteps") Plugin.StepSounds.Value = false;
            if (module == "Resting") Plugin.Resting.Value = false;
            if (module == "Death") Plugin.Deaths.Value = false;
            if (module == "Controls") Plugin.EldenKeys.Value = Plugin.PadLayout.Value = false;
            if (module == "Controller") Plugin.PadLayout.Value = false;
            if (module == "Facing") Plugin.Directional.Value = Plugin.LockOn.Value = false;
        }

        // --- Commitment ---------------------------------------------------
        internal static bool BlockUnlessCommitted(MeleeFSM fsm)
        {
            Swing.Observe(fsm);
            if (!_commitOff && Plugin.Commit.Value && Swing.NoBlock) return false;
            return WantToBlock(fsm);
        }
        internal static float RecoveryEndPoint(float original)
        {
            if (_commitOff || !Plugin.Commit.Value || !Swing.Active) return original;
            return Mathf.Clamp(Plugin.RecoveryEnd.Value, 0.5f, 0.98f);
        }
        internal static IEnumerable<CodeInstruction> SwapWantToBlock(IEnumerable<CodeInstruction> code)
        {
            int n = 0; var list = new List<CodeInstruction>(code);
            foreach (var c in list)
                if (c.operand is MethodInfo m && m.Name == "get_WantToBlock") { c.opcode = OpCodes.Call; c.operand = Plugin.Find(typeof(Hooks), nameof(BlockUnlessCommitted)); n++; }
            if (n != 1) throw new InvalidOperationException("block check found " + n + " times, expected 1");
            return list;
        }
        internal static IEnumerable<CodeInstruction> SwapRecoveryEnd(IEnumerable<CodeInstruction> code)
        {
            int n = 0; var list = new List<CodeInstruction>();
            foreach (var c in code)
            {
                list.Add(c);
                if (c.opcode == OpCodes.Ldc_R4 && c.operand is float f && f == 0.75f)
                { list.Add(new CodeInstruction(OpCodes.Call, Plugin.Find(typeof(Hooks), nameof(RecoveryEndPoint)))); n++; }
            }
            if (n != 1) throw new InvalidOperationException("recovery end found " + n + " times, expected 1");
            return list;
        }

        internal static void EnteredPostfix(HeroAnimatorState __instance)
        {
            if (__instance.Type == HeroStateType.HeavyAttackStart || __instance.Type == HeroStateType.HeavyAttackEnd) Keys.PowerDone();
            if (Driver.Off || __instance.CurrentState == null || __instance.ParentModel == null || __instance.ParentModel.CurrentAnimatorState != __instance) return;
            try { Driver.Entered(__instance); } catch (Exception e) { Driver.Off = true; Plugin.Log.LogError("Animations: OFF. " + e); }
        }

        // --- Dodge --------------------------------------------------------
        internal static void CanDashPostfix(ref bool __result)
        {
            if (__result && (Stance.Rooted || (!_dodgeOff && Plugin.Commit.Value && Swing.NoDodge))) __result = false;
        }
        /// Every press is remembered for a while, whatever stood in its way: a swing, the last roll, a landing, a bump in the ground.
        internal static void HandleDashingPrefix(HumanoidMovementBase __instance)
        {
            if (_dodgeOff) return;
            var input = Hero.Current?.VHeroController?.Input; bool pressed = input != null && input.GetButtonDown(KeyBindings.Gameplay.Dash);
            if (pressed || (Ground.Due && !_rose)) { _dodgePressed = Time.time; _dodgeWhy = null; }
            if (!Ground.Rising) _rose = false;
            if (!Driver.RollWanted) return;
            Driver.DashCooldown?.SetValue(__instance, 0f);      // stamina, not a timer, limits dodging
            // The game's dash under a finished roll, or under a running attack, may still be going when the next dodge is due.
            if (Wanted && !Swing.NoDodge && (bool)IsDashing.GetValue(__instance)) { FinishDash(__instance); Driver.DashCooldown?.SetValue(__instance, 0f); }
        }
        /// A dodge asked for by something other than its button.
        internal static void AskDodge() { _dodgePressed = Time.time; _dodgeWhy = null; }
        static bool _rose;      // the dodge asked for on the ground has been given
        internal static void ForgetDodge() { _dodgePressed = float.NegativeInfinity; }
        static string _dodgeWhy;
        static bool Wanted { get { return Time.time - _dodgePressed <= (Plugin.BufferDodge.Value ? Plugin.DodgeWindow.Value : 0f); } }
        internal static void HandleDashingPostfix(HumanoidMovementBase __instance)
        {
            if (_dodgeOff || float.IsNegativeInfinity(_dodgePressed)) return;
            if (!Wanted) { Trace.Note("nododge", _dodgeWhy ?? "?", "", ""); _dodgePressed = float.NegativeInfinity; return; }
            if (Swing.NoDodge) { _dodgeWhy = Driver.Rolling ? "rolling" : "swinging"; return; }
            var hero = Hero.Current; if (hero == null) return;
            if (hero.Stamina.ModifiedValue <= 0) { _dodgeWhy = "no stamina"; return; }
            if (!CanDash(__instance)) { _dodgeWhy = Stance.Rooted ? "landing" : !hero.Grounded ? "in the air" : hero.VHeroController.Encumbered ? "overloaded" : "busy"; return; }
            if (PayDashCost(__instance)) Dash(__instance, DashVector(__instance)); else _dodgeWhy = "no stamina";
        }
        internal static Action<HumanoidMovementBase> FinishDash; internal static Func<HumanoidMovementBase, float> DashCost;
        /// In ELDEN RING any stamina at all is enough for a dodge; what it lacks is simply gone.
        internal static bool DashStaminaPrefix(ref bool __result)
        {
            if (_dodgeOff || !Plugin.AnyStamina.Value || !Driver.RollWanted) return true;
            var hero = Hero.Current; if (hero.Stamina.ModifiedValue <= 0) return true;      // the game says so in its own way
            __result = !hero.VHeroController.Encumbered; return false;
        }
        internal static bool DashPayPrefix(HumanoidMovementBase __instance, ref bool __result)
        {
            if (_dodgeOff || !Plugin.AnyStamina.Value || !Driver.RollWanted) return true;
            var stamina = Hero.Current.Stamina; float left = stamina.ModifiedValue; if (left <= 0 || left >= DashCost(__instance)) return true;
            stamina.DecreaseBy(left, null); __result = true; return false;
        }
        internal static void RollPostfix(HumanoidMovementBase __instance, float deltaTime) { Driver.RollTick(__instance, deltaTime); }
        /// Dodging out of recovery ends the swing, so the arms do not finish it mid-dodge.
        internal static void DashPostfix(HumanoidMovementBase __instance)
        {
            if ((bool)InDashAttack.GetValue(__instance)) return; if (Ground.Rising) _rose = true; _dodgePressed = float.NegativeInfinity;
            if (_dodgeOff || !Plugin.Commit.Value || !Swing.Active) return;
            if (Swing.Fsm.CurrentAnimatorState is MeleeAttackAnimatorState) Swing.Fsm.SetCurrentState(HeroStateType.Idle, 0.1f);
        }

        // --- Movement -----------------------------------------------------
        internal static void TargetSpeedPostfix(HumanoidMovementBase __instance, ref float __result)
        {
            if (Stance.Rooted) { __result = 0f; return; }
            if (_moveOff || !Plugin.SlowMove.Value || (bool)IsDashing.GetValue(__instance)) return;
            if (Driver.AirAttack) return;
            if (Driver.Rooted) __result = 0f;
            else if (Swing.Committed) __result *= Mathf.Clamp01(Plugin.SwingMove.Value);
            else if (Swing.Charging) __result *= Mathf.Clamp01(Plugin.ChargeMove.Value);
        }
    }

    /// Read-only log of what combat does, plus one dump of the hero skeleton.
    internal static class Trace
    {
        static StreamWriter _out; static float _flush; static bool _dead, _skeleton;
        static string Dir { get { return Path.Combine(Paths.BepInExRootPath, "ERCombatTG"); } }

        static void NodePostfix(HeroAnimatorState __instance)
        {
            if (!On) return;
            try
            {
                var s = __instance.CurrentState; if (s == null || __instance.ParentModel == null) return;
                var clip = s.Clip;
                Line("state", __instance.ParentModel.GetType().Name, __instance.Type.ToString(), clip ? clip.name : s.GetType().Name, F(s.Length), F(s.Speed), Item(__instance.ParentModel));
                if (!_skeleton && Hero.TppActive && __instance is MeleeAttackAnimatorState) Skeleton();
            }
            catch (Exception e) { Stop(e); }
        }
        static void EventPostfix(ARAnimationEventData eventData)
        {
            if (!On) return;
            try
            {
                var s = Swing.Fsm?.CurrentAnimatorState;
                Line("event", eventData.actionType.ToString(), eventData.attackType.ToString(), s == null ? "" : s.Type.ToString(), s == null ? "" : F(s.TimeElapsedNormalized), "", "");
            }
            catch (Exception e) { Stop(e); }
        }
        internal static void Note(string kind, string a, string b, string c) { if (!On) return; try { Line(kind, a, b, c); } catch (Exception e) { Stop(e); } }
        /// Where the hero stands when a move starts and ends, to measure its step.
        internal static void Move(string name, Animator a)
        {
            if (!On || !a) return;
            try { var v = Hero.Current.VHeroController.Transform.position; Line("move", name, F(v.x), F(v.y), F(v.z), F(a.transform.lossyScale.y)); } catch (Exception e) { Stop(e); }
        }
        static readonly FieldInfo Held = typeof(HeroAnimatorSubstateMachine).GetField("_attackHeld", BindingFlags.Instance | BindingFlags.NonPublic), Long = typeof(HeroAnimatorSubstateMachine).GetField("_attackLongHeld", BindingFlags.Instance | BindingFlags.NonPublic);
        internal static bool LongHeld(MeleeFSM fsm) { return Long != null && (bool)Long.GetValue(fsm); }
        static bool _held, _long;
        /// When the attack button goes down, counts as a hold, and comes up.
        internal static void Input()
        {
            var fsm = Swing.LastFsm; if (!On || fsm == null || Held == null || Long == null) return;
            try
            {
                bool h = (bool)Held.GetValue(fsm), l = (bool)Long.GetValue(fsm);
                if (h != _held) Line("button", h ? "down" : "up"); if (l && !_long) Line("button", "hold");
                _held = h; _long = l;
            }
            catch (Exception e) { Stop(e); }
        }
        static string Item(HeroAnimatorSubstateMachine fsm) { return fsm is MeleeFSM ? fsm.StatsItem?.DisplayName ?? "" : ""; }
        static bool On { get { return !_dead && Plugin.Recorder.Value; } }
        static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static void Line(params string[] cells)
        {
            if (_out == null) { Directory.CreateDirectory(Dir); _out = new StreamWriter(Path.Combine(Dir, "trace.csv"), false); _out.WriteLine("time,view,kind,a,b,c,d,e,f"); }
            var b = new StringBuilder(F(Time.time)).Append(Hero.TppActive ? ",tpp" : ",fpp");
            foreach (var c in cells) b.Append(',').Append((c ?? "").Replace(',', ';').Replace('\n', ' '));
            _out.WriteLine(b);
        }
        static readonly HashSet<string> _dumped = new HashSet<string>();
        /// The game's own pose at one moment, to check the converted one against.
        internal static void DumpOnce(string name) { if (!On || !_dumped.Add(name)) return; try { Skeleton("hero_skeleton_" + name + ".csv"); } catch (Exception e) { Stop(e); } }
        static readonly HashSet<string> _seen = new HashSet<string>();
        /// How another body is put together, to see whether ELDEN RING's own reactions could be fitted to it. One of each kind.
        internal static void DumpNpc(Awaken.TG.Main.Fights.NPCs.NpcElement npc)
        {
            if (!On || !npc.ParentTransform) return;
            try
            {
                string kind = npc.Template ? npc.Template.name : "npc"; if (_seen.Count >= 6 || !_seen.Add(kind)) return; var a = npc.ParentTransform.GetComponentInChildren<Animator>(); if (!a) return;
                foreach (char c in Path.GetInvalidFileNameChars()) kind = kind.Replace(c, '_'); Body(a, "npc_skeleton_" + kind + ".csv");
            }
            catch (Exception e) { Plugin.Log.LogInfo("Body not noted: " + e.Message); }
        }
        static void Skeleton(string file = "hero_skeleton_tpp.csv")
        {
            if (file == "hero_skeleton_tpp.csv") _skeleton = true;
            var a = Hero.Current?.VHeroController?.HeroAnimator; if (a) Body(a, file);
        }
        static void Body(Animator a, string file)
        {
            var b = new StringBuilder("# humanoid=").Append(a.isHuman).Append(" avatar=").Append(a.avatar ? a.avatar.name : "none").Append(" root=").Append(a.name).Append("\npath,px,py,pz,qx,qy,qz,qw,sx,sy,sz\n");
            foreach (var t in a.GetComponentsInChildren<Transform>(true))
            {
                string path = t.name; for (var p = t; p != a.transform && p.parent; p = p.parent) if (p.parent != a.transform) path = p.parent.name + "/" + path;
                Vector3 v = t.localPosition, z = t.localScale; var q = t.localRotation;
                b.Append(path.Replace(',', ';')); foreach (var x in new[] { v.x, v.y, v.z, q.x, q.y, q.z, q.w, z.x, z.y, z.z }) b.Append(',').Append(x.ToString("R", CultureInfo.InvariantCulture)); b.Append('\n');
            }
            Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, file), b.ToString());
        }
        internal static void Tick() { if (_out != null && Time.unscaledTime > _flush) { _flush = Time.unscaledTime + 1f; try { _out.Flush(); } catch (Exception e) { Stop(e); } } }
        static void Stop(Exception e) { _dead = true; Plugin.Log.LogWarning("Recorder stopped: " + e); }
        internal static void Close() { try { _out?.Dispose(); } catch { } _out = null; _dead = true; }
    }
}
