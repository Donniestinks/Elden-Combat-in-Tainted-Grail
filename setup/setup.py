"""One-time setup: makes this mod's animations, timings and sounds from the player's own copy of
ELDEN RING. It only reads from ELDEN RING, and writes only to the mod's own folder.
Run by "Elden Ring Combat Setup.bat"."""
import json, os, re, shutil, sys, tempfile, time, traceback
from pathlib import Path

HERE = Path(__file__).resolve().parent
for p in (HERE / 'lib', HERE / 'er', HERE): sys.path.insert(0, str(p))
ER, TG, NAME = 'Game/oo2core_6_win64.dll', 'Fall of Avalon_Data', 'ERCombatTG'
STEPS = 9


class Stop(Exception): pass


def registry(key, name):
    try: import winreg
    except ImportError: return None
    for root in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
        for view in (winreg.KEY_WOW64_32KEY, winreg.KEY_WOW64_64KEY):
            try:
                with winreg.OpenKey(root, key, 0, winreg.KEY_READ | view) as k: return Path(winreg.QueryValueEx(k, name)[0])
            except OSError: pass


def libraries():
    """Every place Steam keeps games in."""
    found = [Path(r'C:\Program Files (x86)\Steam'), Path(r'C:\Steam')]
    for name in ('InstallPath', 'SteamPath'):
        p = registry(r'SOFTWARE\Valve\Steam', name)
        if p: found.insert(0, p)
    for p in list(found):
        try: found += [Path(m.replace('\\\\', '\\')) for m in re.findall(r'"path"\s+"([^"]+)"', (p / 'steamapps/libraryfolders.vdf').read_text(encoding='utf-8', errors='replace'))]
        except OSError: pass
    return list(dict.fromkeys(p / 'steamapps/common' for p in found))


def find(game, mark, places):
    for p in places:
        for p in (p, p.parent) if p else ():
            if (p / mark).exists(): return p
    print('\nI could not find %s on this PC.' % game)
    while True:
        said = input('Drag its folder into this window and press Enter (or just Enter to stop): ').strip().strip('"')
        if not said: raise Stop('Stopped. Nothing was changed.')
        for p in (Path(said), Path(said).parent):
            if (p / mark).exists(): return p
        print('That folder has no "%s" in it.' % mark.replace('/', '\\'))


def step(n, text): print('\n[%d/%d] %s' % (n, STEPS, text), flush=True)


class Quiet:
    """What the readers print is kept for the error report."""
    said = []
    def write(self, text): Quiet.said.append(text)
    def flush(self): pass
    def __enter__(self): self.before = sys.stdout; sys.stdout = self
    def __exit__(self, *_): sys.stdout = self.before


class Count:
    """How far along the conversion is."""
    def __init__(self, whole): self.whole, self.done, self.last = whole, 0, -1
    def __call__(self, _=None):
        self.done += 1; now = min(99, 100*self.done//self.whole)
        if now != self.last: self.last = now; print('\r  %d%%' % now, end='', flush=True)
    def end(self): print('\r  done')


def main():
    os.system(''); print('Elden Ring Combat for Tainted Grail: setup\n==========================================\nThis reads your own copy of ELDEN RING and makes the mod\'s animations and sounds\nfrom it. ELDEN RING is not changed. It takes around ten minutes; leave this window open.')
    if sys.maxsize < 2**32: raise Stop('This needs 64-bit Windows.')
    steam = libraries()
    er = find('ELDEN RING', ER, [Path(os.environ['ER_DIR'])] if 'ER_DIR' in os.environ else [p / 'ELDEN RING' for p in steam])
    if 'ERTG_OUT' in os.environ: out = Path(os.environ['ERTG_OUT'])      # a trial run beside the installed files
    else:
        tg = find('Tainted Grail: The Fall of Avalon', TG, [Path(os.environ['TG_DIR'])] if 'TG_DIR' in os.environ else [*HERE.parents][:5]+[p / 'Tainted Grail FoA' for p in steam])
        if (tg / 'GameAssembly.dll').exists(): raise Stop('Tainted Grail is not on its "mono" branch, which this mod needs.\nIn Steam: right-click the game, Properties, Betas, and choose the mono branch. Then run this again.')
        if not (tg / 'BepInEx/core').exists(): raise Stop('BepInEx 5 is not in Tainted Grail\'s folder. Install it first, then run this again:\n  %s' % tg)
        out = tg / 'BepInEx' / NAME
        if not list((tg / 'BepInEx/plugins').glob('**/ERCombatTG.dll')): print('\nNote: the mod itself (ERCombatTG.dll) is not in BepInEx\\plugins yet. This goes on, but install it too.')
    print('\nELDEN RING: %s\nGoes to:    %s' % (er, out))
    with tempfile.TemporaryDirectory(prefix='ERCombatTG-', ignore_cleanup_errors=True) as work:
        work = Path(work)
        if shutil.disk_usage(work).free < 3 << 30: raise Stop('The temporary folder\'s drive needs 3 GB free: %s' % work)
        make(er / 'Game', work, out)


def make(game, work, out):
    files = work / 'er-files'; (files / 'chr').mkdir(parents=True); new = work / 'new'; (new / 'sounds').mkdir(parents=True)
    os.environ['ER_FILES'] = str(files); os.environ['ER_GAME_DIR'] = str(game)
    import er_archives, erfmt
    step(1, 'Reading ELDEN RING\'s player animations')
    missing = [p for p in er_archives.unpack(game / 'Data3', 'Data3', {p: p[1:] for p in er_archives.PLAYER}, files) if 'dlc' not in p]
    if missing: raise Stop('These were not in ELDEN RING\'s files. Is the game up to date?\n  ' + ', '.join(missing))
    er_archives.regulation(game, files, erfmt.bnd4)
    raw, tables = {}, {}
    for f in sorted((files / 'chr').glob('*.anibnd.dcx')):
        for _, name, d in erfmt.open_bnd(f):
            n = name.replace('\\', '/').split('/')[-1].lower()
            if n.endswith('.hkx'): raw.setdefault(n[:-4], d)
            elif n.endswith('.tae'): tables.setdefault(n[:-4], d)

    step(2, 'Reading attack timings')
    import extract, er_to_json
    extract.OUT = work / 'extracted.rs'
    with Quiet(): extract.main()
    table = er_to_json.convert(extract.OUT.read_text(encoding='utf-8')); (work / 'moves.json').write_text(json.dumps(table, separators=(',', ':')), encoding='utf-8')

    from clips import Clips
    from moves import Hero
    clips = Clips(raw, tables); count = Count(690); hero = Hero(clips, None, HERE / 'skeleton.json', table, count)
    step(3, 'Attacks, stances, rolls and the rest (the long part)')
    main_moves = hero.main(); hero.save(new / 'moves_tg.bin', main_moves); count.end()
    for n, text, whole, parts in ((4, 'Two great weapons, critical hits, staffs', 118, (('pairs_tg.bin', lambda: (hero.great_pairs(),)), ('hurts_tg.bin', lambda: (hero.hurts(),)), ('crits_tg.bin', lambda: (hero.crits(),)), ('staff_tg.bin', lambda: hero.staffs(new / 'moves_tg.bin')))),
                                  (5, 'Spells', 38, (('casts_tg.bin', lambda: (hero.casts(),)),)), (6, 'Weapon skills', 42, (('arts_tg.bin', lambda: (hero.arts(),)),))):
        step(n, text); count = hero.say = Count(whole)
        for name, what in parts: hero.save(new / name, *what())
        count.end()

    step(7, 'Footsteps and slides')
    import sounds
    (new / 'steps_tg.txt').write_text(sounds.footfalls(clips, main_moves), encoding='utf-8', newline='\n'); (new / 'slides_tg.txt').write_text(sounds.slides(hero, main_moves), encoding='utf-8', newline='\n')

    step(8, 'Making the sounds'); without = noises(game, files, work, new / 'sounds', sounds, er_archives)

    step(9, 'Putting it all in the mod\'s folder')
    made = sorted(p for p in new.rglob('*') if p.is_file())
    for p in made:      # everything under another name first, so that a full disk or a running game leaves the old files whole
        to = out / p.relative_to(new); to.parent.mkdir(parents=True, exist_ok=True); shutil.copyfile(p, str(to)+'.new')
    for p in made: to = out / p.relative_to(new); os.replace(str(to)+'.new', to)
    print('  %d files, %.0f MB' % (len(made), sum(p.stat().st_size for p in made)/1e6))
    print('\nDone. You can start the game.' if not without else '\nDone, but without: %s. Everything else works.' % ', '.join(without))
    print('These files come from your own ELDEN RING. Please do not share or upload them.')


def noises(game, files, work, out, sounds, A):
    """Rolls, footsteps, critical hits and war cries. The mod does without any that cannot be made."""
    without = []; names = {**A.SOUNDS, '/enus/vcmain.bnk': 'sd/enus/vcmain.bnk'}
    def attempt(what, do):
        try: do(); print('  %s' % what, flush=True)
        except (Exception, SystemExit) as e: Quiet.said.append(traceback.format_exc()); without.append(what); print('  no %s this time (%s)' % (what, e), flush=True)
    try:
        missing = A.unpack(game / 'sd/sd', 'sd', names, files)
        if missing: raise OSError('not in the sound archive: '+', '.join(missing))
        archive = A.index(str(game / 'sd/sd')+'.bhd', A.KEYS['sd'])
        def archived(ids):
            want = {}
            for m in ids:
                path = next((p for p in ('/wem/%s/%d.wem' % (str(m)[:2], m), '/enus/wem/%s/%d.wem' % (str(m)[:2], m), '/wem/%d.wem' % m, '/enus/wem/%d.wem' % m) if A.path_hash(p) in archive), None)
                if path: want[path] = 'wem/%d.wem' % m
            if want: A.unpack(game / 'sd/sd', 'sd', want, files)
            return {m: f.read_bytes() for m in ids for f in [files / ('wem/%d.wem' % m)] if f.exists()}
        s = sounds.Sounds({n[3:]: (files / n).read_bytes() for n in names.values()}, archived); s.prepare()
    except Exception as e: Quiet.said.append(traceback.format_exc()); print('  No sounds this time (%s).' % e); return ['sounds']
    def rolls():
        import rolls as r
        with Quiet(): r.main(str(HERE / 'er'), str(work / 'moves.json'), str(out))
    attempt('roll sounds', rolls)
    for what, make_it, name in (('footsteps', s.steps, 'steps.pak'), ('critical hit sounds', s.crits, 'crits.pak'), ('war cries', s.shouts, 'shouts.pak')): attempt(what, lambda: make_it(out / name))
    return without


if __name__ == '__main__':
    t = time.time(); code = 1
    try: main(); code = 0; print('(%d minutes)' % max(1, round((time.time()-t)/60)))
    except Stop as e: print('\n%s' % e)
    except KeyboardInterrupt: print('\nStopped. Nothing was changed.')
    except (Exception, SystemExit) as e:
        text = traceback.format_exc(); print('\nIt did not work: %s' % e); report = HERE.parent / 'Setup error.txt'
        try: report.write_text(text+'\n'+''.join(Quiet.said)[-20000:], encoding='utf-8'); print('Nothing was changed. The details are in:\n  %s' % report)
        except OSError: print(text)
    sys.exit(code)
