![Elden Combat in Tainted Grail](docs/banner.jpg)

# Elden Combat in Tainted Grail

ELDEN RING style combat for **Tainted Grail: The Fall of Avalon**, in third person.

**[Download the latest version](../../releases)**

> This download has **no ELDEN RING files** in it. A setup tool makes the animations and sounds on your PC from your own copy of ELDEN RING.

## What it does

- ELDEN RING attacks, stances and timing for swords, greatswords, daggers, axes, maces, hammers, polearms, fists, bows, staves and wands
- One-handed, two-handed and dual wield movesets, including two great weapons at once
- Rolls by armour weight, jump attacks, guard counters, charged and running heavies
- Parries, ripostes and backstabs
- Weapon skills, with special ones for unique weapons
- Target lock and free movement in any direction
- ELDEN RING controls for controller and keyboard, with matching button prompts
- Spell casting, falling, dying, resting and footsteps

Enemies and bosses fight as the game made them. First person is left alone. Nearly everything can be switched off in `BepInEx/config/ercombattg.cfg`.

![Fighting an ogre](docs/ogre.jpg)

## You need

- Tainted Grail: The Fall of Avalon on Steam's **mono** branch (right-click the game, Properties, Betas)
- [BepInEx](https://github.com/BepInEx/BepInEx/releases) 5.4.23.5 or a newer 5.x, x64 (not version 6)
- Your own installed copy of ELDEN RING. The DLC is not needed.
- Windows, and about 3 GB of free space during setup

## Install

1. Download `ERCombatTG-0.38.1.zip` from [Releases](../../releases). Don't use the green "Code" button: that is the source code, not the mod.
2. Extract it into the game's `BepInEx\plugins` folder, so that you have `BepInEx\plugins\ERCombatTG`. Vortex works too.
3. With the game closed, open that folder and double-click `Elden Ring Combat Setup.bat`. It takes about five to ten minutes, once.
4. Start the game.

If the setup fails, it writes `Setup error.txt`. Please open an [issue](../../issues) and paste it there.

## Controller

| Button | Does |
|---|---|
| RB / R1 | Light attack |
| RT / R2 | Power attack, hold to charge |
| LB / L1 | Block, tap to parry |
| LT / L2 | Weapon skill |
| B / Circle | Tap to dodge, hold to sprint |
| A / Cross | Jump |
| Right stick click | Lock on |
| Y + LT | Wyrd power |
| Y + RB | Change grip |
| Y + LB | Two great weapons at once |

Keyboard controls and every setting are in the [manual](docs/MANUAL.txt).

## Known issues

- Some weapon skills are new and have had little testing against enemies.
- Some skills have fewer visual effects than in ELDEN RING.
- Game updates may break the mod until it is updated.

## What the setup tool does

It opens ELDEN RING's archives on your PC, reads the player animations, timings and sounds, converts them, and writes the result to `BepInEx\ERCombatTG`. It never changes ELDEN RING, never goes online, and removes its temporary files. The download includes Python so that you don't have to install it. All of its code is in [setup](setup).

**Please don't share the files the setup makes.** They come from your copy of ELDEN RING.

## Made with AI

Most of the code was written by Claude, Anthropic's AI, directed and tested in game by Donniestinks.

## Credits

- [Funny-Bones' ELDEN-RING-Combat-Rewrite](https://github.com/Funny-Bones) (MIT): combat rules and the ELDEN RING file readers
- ww2ogg by Adam Gashlin (BSD)
- BepInEx, Harmony, Python, NumPy, miniaudio and zstandard

Details are in [THIRD_PARTY.md](THIRD_PARTY.md). This is a fan project, not made or approved by FromSoftware, Bandai Namco, Awaken Realms or Questline.
