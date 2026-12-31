"""Makes the plugin's sounds from your own ELDEN RING files.

    er_sounds.py path/to/ELDEN-RING-Combat-Rewrite/tools moves.json out_folder

ER_FILES names the unpacked files, with sd/enus/cs_main.bnk and sd/cs_smain.bnk among them.
Each roll's sounds are mixed as its animation times them, a few versions of each. The miniaudio
package is needed. Do not share what this makes."""
import json
import random
import sys
import wave
from pathlib import Path

import numpy as np

RATE = 44100
SOUND, CHARACTER, FLOOR, ARMOUR = 129, 1, 8, 15
FLOOR_OF, ARMOUR_OF = 5, 55      # earth, leather
CLIPS = {'roll_light': 'Roll(Light, Front)', 'roll_medium': 'Roll(Medium, Front)', 'roll_heavy': 'Roll(Heavy, Front)', 'backstep': 'Backstep'}
VERSIONS = 4


def decode(ogg):
    import miniaudio
    return miniaudio.decode(ogg, output_format=miniaudio.SampleFormat.FLOAT32, nchannels=1, sample_rate=RATE).samples


def main(tools, table, out):
    sys.path.insert(0, tools)
    import erfmt, paths, tae, wem, wwise
    root = paths.er_files(); out = Path(out); out.mkdir(parents=True, exist_ok=True)
    banks = [wwise.Bank((root / n).read_bytes()) for n in ('sd/enus/cs_main.bnk', 'sd/cs_smain.bnk')]
    switches = {wwise.fnv1('PlayerShoes'): wwise.fnv1('Cloth')}
    base = json.load(open(table, encoding='utf-8'))['base']; events = None
    for f in sorted((root / 'chr').glob('*.anibnd*')):
        for _, name, data in erfmt.open_bnd(f):
            if name.replace('\\', '/').split('/')[-1].lower() == 'a00.tae': events = tae.parse(data)
    heard = {}

    def recording(media):
        if media not in heard:
            data = next(b.media[media] for b in banks if media in b.media)
            raw = decode(wem.to_ogg(data))
            heard[media] = np.array(raw, np.float32)
        return heard[media]

    def play(tree, dice):
        if tree[0] == 'media':
            mix = tree[2]; x = recording(tree[1])
            db = mix.volume + dice.uniform(*mix.volume_range); speed = 2 ** ((mix.pitch + dice.uniform(*mix.pitch_range)) / 1200)
            at = np.arange(0, len(x) - 1, speed); return [np.interp(at, np.arange(len(x)), x) * 10 ** (db / 20)]
        return play(dice.choice(tree[1]), dice) if tree[0] == 'random' else [s for t in tree[1] for s in play(t, dice)]

    def tree_of(kind, sound):
        number = {FLOOR: sound - sound % 100 + FLOOR_OF, ARMOUR: sound + ARMOUR_OF}.get(kind, sound)
        return next((t for t in (b.event_tree('Play_c%09d' % number, switches) for b in banks) if t), None)

    made = {}
    for name, action in CLIPS.items():
        clip = base[action]['source']; dice = random.Random(name)
        # Steps after the roll are the game's own.
        parts = [(e.start, tree_of(e.s32(0), e.s32(1))) for e in events[int(clip[5:])].events
                 if e.type == SOUND and len(e.params) >= 8 and e.s32(0) in (CHARACTER, FLOOR, ARMOUR) and not (e.s32(0) == FLOOR and e.s32(1) // 1000 == 1) and e.start < 1.0]
        for n in range(1, VERSIONS + 1):
            track = np.zeros(RATE * 4)
            for start, tree in parts:
                for s in play(tree, dice) if tree else []:
                    a = round(start * RATE); s = s[:len(track) - a]; track[a:a + len(s)] += s
            made[name, n] = track
        print('%-12s %s, %d sounds in it' % (name, clip, sum(1 for p in parts if p[1])))
    # All by the same measure, so that heavy stays heavier than light.
    gain = 0.8 / max(abs(t).max() for t in made.values())
    for (name, n), track in made.items():
        track = track * gain; end = np.nonzero(abs(track) > 0.002)[0][-1] + 1; track = track[:end]; fade = min(2000, end); track[-fade:] *= np.linspace(1, 0, fade)
        with wave.open(str(out / ('%s_%d.wav' % (name, n))), 'wb') as f:
            f.setnchannels(1); f.setsampwidth(2); f.setframerate(RATE); f.writeframes((track * 32767).astype('<i2').tobytes())


if __name__ == '__main__': main(*sys.argv[1:])
