# Building

**The mod** is one C# class library, `ERCombatTG.dll`, made from every file in `src`. Reference the DLLs in the game's
`Fall of Avalon_Data/Managed` (mono branch), and `BepInEx.dll` and `0Harmony.dll` from `BepInEx/core`. Language version 9, no standard library.

**The setup** is plain Python 3.11 (`setup/setup.py`). For the download, put next to it:
- `python/`: a 64-bit Windows Python 3.11
- `lib/`: `numpy==1.26.4`, `miniaudio`, `zstandard`, `cffi`, `pycparser`

The download is a folder `ERCombatTG` with the DLL, the `.bat`, the manual and `Setup/`.
