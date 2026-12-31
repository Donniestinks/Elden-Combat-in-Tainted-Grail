"""The mod's sounds, mixed from ELDEN RING's own recordings: footsteps, parries and critical hits, war cries.
Each file: a number, how many, then for each its name and a .wav."""
import io, random, struct, wave
import numpy as np
import wem, wwise
RATE, MAGIC = 44100, 0x50535245
SOUND, FLOOR = 129, 8
MAIN, SMALL, VOICE = 'enus/cs_main.bnk', 'cs_smain.bnk', 'enus/vcmain.bnk'
STEPS = {1000: 7, 2000: 7, 3000: 4, 3100: 4}      # walking, running, landing, landing hard: how many versions
GROUND = {'rock': [(2, 0)], 'wood': [(4, 0)], 'dirt': [(5, 0)], 'sand': [(3, 0)], 'water': [(21, 0)], 'mud': [(44, 0)], 'metal': [(11, 0)], 'gravel': [(2, -3), (5, -1)], 'snow': [(13, 0)], 'cloth': [(43, 0)]}
HIT = 999999999
CRITS = {'parry': [(999999980, 0)], 'parry_swing-shield': [(104960201, 1/3)], 'parry_swing-weapon': [(102050000, 0), (102060000, 13/30)], 'crit_start': [(999999998, 0), (999999992, 0.05)], 'crit_stab': [(HIT, 0)]}
for kind, pull in dict(sword=102361000, great=102561000, axe=103060200, club=103261000, fist=104261000).items(): CRITS['crit_final-'+kind] = [(999999995, 0), (pull, 1/30), (HIT, 0.1)]
CRY = 'Play_c100008300'
MEN = [4125736032, 796581537, 2162366833, 3620047616, 4273476389, 295111150]; WOMEN = [429143349, 3149468745, 566507121, 3254283044, 3164388358, 2613061584]
BOOM, READY, BREATH = 'Play_s000440151', 'Play_s000440150', 'Play_c000006800'
CLOTH = {wwise.fnv1('PlayerShoes'): wwise.fnv1('Cloth')}


def choices(bank, oid):
    """What a switch container plays for each switch."""
    n = bank.objects[oid]; c = struct.pack('<I', len(n.children))+b''.join(struct.pack('<I', x) for x in sorted(n.children)); q = n.body.find(c)+len(c); k, = struct.unpack_from('<I', n.body, q); q += 4; out = {}
    for _ in range(k): s, m = struct.unpack_from('<II', n.body, q); out[s] = struct.unpack_from('<%dI' % m, n.body, q+8); q += 8+4*m
    return out


class Sounds:
    def __init__(self, banks, archived=None, say=print):
        """`banks`: {name: bytes}; `archived(ids)` gives the recordings that have a file of their own."""
        self.banks = {n: wwise.Bank(d) for n, d in banks.items()}; self.both = [self.banks[MAIN], self.banks[SMALL]]; self.whole, self.heard, self.lost, self.say = {}, {}, set(), say; self.archived = archived
    def tree(self, name, how=None): return next((t for t in (b.event_tree(name, how) for b in self.both) if t), None)
    def voices(self): b = self.banks[VOICE]; W = choices(b, b.play_targets(b.event(CRY))[0]); return {s: b.objects[b.objects[W[s][0]].children[0]].media for s in MEN+WOMEN if s in W}

    def prepare(self):
        want = [t for b in STEPS for ms in GROUND.values() for m, _ in ms for t in [self.tree('Play_c%09d' % (b+m))]]+[self.tree('Play_c%09d' % n, how) for parts in CRITS.values() for n, _ in parts for how in (None, CLOTH)]+[self.tree(n) for n in (BOOM, READY, BREATH)]
        ids = {m for t in want for m in wwise.media_ids(t)}
        try: ids |= set(self.voices().values())
        except Exception: pass
        self.whole = self.archived(sorted(ids)) if self.archived else {}

    def recording(self, m):
        if m not in self.heard:
            import miniaudio
            d = self.whole.get(m) or next((b.media[m] for b in self.banks.values() if m in b.media), None); self.heard[m] = None
            try: self.heard[m] = np.array(miniaudio.decode(wem.to_ogg(d), output_format=miniaudio.SampleFormat.FLOAT32, nchannels=1, sample_rate=RATE).samples, np.float32) if d else None
            except Exception: pass
            if self.heard[m] is None: self.lost.add(m)
        return self.heard[m]

    def play(self, tree, dice, wide=1.0):
        if tree[0] == 'media':
            x, mix = self.recording(tree[1]), tree[2]
            if x is None: return []
            db = mix.volume+wide*dice.uniform(*mix.volume_range); speed = 2**((mix.pitch+wide*dice.uniform(*mix.pitch_range))/1200); at = np.arange(0, len(x)-1, speed); return [np.interp(at, np.arange(len(x)), x)*10**(db/20)]
        return self.play(dice.choice(tree[1]), dice, wide) if tree[0] == 'random' else [s for t in tree[1] for s in self.play(t, dice, wide)]

    @staticmethod
    def wav(x):
        f = io.BytesIO()
        with wave.open(f, 'wb') as w: w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE); w.writeframes((x*32767).astype('<i2').tobytes())
        return f.getvalue()
    @staticmethod
    def tail(x, fade): end = np.nonzero(abs(x) > 0.002)[0][-1]+1; x = x[:end]; k = min(fade, end); x[-k:] *= np.linspace(1, 0, k); return x
    @staticmethod
    def pack(path, made):
        out = [struct.pack('<ii', MAGIC, len(made))]
        for name, d in made: n = name.encode(); out += [struct.pack('<i', len(n)), n, struct.pack('<i', len(d)), d]
        path.write_bytes(b''.join(out)); return len(made)

    def steps(self, path):
        made = []
        for b, n in STEPS.items():
            for g, ms in GROUND.items():
                d = random.Random(b*10+len(g))
                for i in range(n):
                    parts = [s*10**(v/20) for m, v in ms for t in [self.tree('Play_c%09d' % (b+m))] if t for s in [self.mixed(t, d)] if s is not None]
                    if not parts: continue
                    x = np.zeros(max(map(len, parts)))
                    for s in parts: x[:len(s)] += s
                    x = x*2.0; loud = np.nonzero(abs(x) > .0015)[0]
                    if not len(loud): continue
                    x = x[max(0, loud[0]-60):loud[-1]+1]; k = min(900, len(x)); x[-k:] *= np.linspace(1, 0, k); top = abs(x).max()
                    if top > .95: x *= .95/top
                    made.append(('step%d-%s_%d' % (b, g, i+1), self.wav(x)))
        return self.pack(path, sorted(made))
    def mixed(self, t, d):
        p = self.play(t, d, .4)
        if not p: return None
        o = np.zeros(max(map(len, p)))
        for s in p: o[:len(s)] += s
        return o

    def crits(self, path):
        made = []
        for name, parts in CRITS.items():
            d = random.Random(name); mine = []
            for n in range(1, 5):
                track = np.zeros(RATE*5)
                for number, start in parts:
                    t = self.tree('Play_c%09d' % number, CLOTH)
                    for s in self.play(t, d) if t else []: a = round(start*RATE); s = s[:len(track)-a]; track[a:a+len(s)] += s
                if abs(track).max() > .001: mine.append((n, track))
            if not mine: self.say('  without ' + name); continue
            gain = (.45 if name.startswith('parry_swing') else .85)/max(abs(t).max() for _, t in mine); made += [('%s_%d' % (name, n), self.wav(self.tail(t*gain, 2000))) for n, t in mine]
        return self.pack(path, made)

    def shouts(self, path):
        def one(ev):
            t = self.tree(ev)
            while t[0] != 'media': t = t[1][0]
            return self.recording(t[1])*10**(t[2].volume/20)
        def put(track, x): x = x[:len(track)]; track[:len(x)] += x
        made = []; W = self.voices(); under = [(y*min(1, .35/abs(y).max())) for ev in (BOOM, BREATH) for y in [one(ev)[:int(2.5*RATE)]]]
        for kind, L in (('man', MEN), ('woman', WOMEN)):
            for i, s in enumerate(L, 1):
                x = self.recording(W[s]); x = x/np.sqrt((x**2).mean())*.22; t = np.zeros(RATE*4); put(t, x)      # every voice as loud as the next
                for y in under: put(t, y)
                made.append(('shout-%s%d_1' % (kind, i), self.wav(self.tail(t*.9/abs(t).max(), 4000))))
        t = np.zeros(RATE*3); put(t, one(READY)); made.append(('roar_ready_1', self.wav(self.tail(t*.4/abs(t).max(), 4000)))); return self.pack(path, made)


def footfalls(clips, moves):
    """When a foot comes down in each move, and how: 'name<tab>frame:kind...'"""
    def heard(c, seen=()):
        if c in seen: return []
        try: a = clips.table(int(c[1:4]))[int(c[5:])]
        except KeyError: return []
        h = [(round(e.start, 4), e.s32(0), e.s32(1)) for e in a.events if e.type == SOUND and len(e.params) >= 8]
        if h or not a.import_from: return h
        i = a.import_from; return heard('%s_%06d' % (c[:4] if i < 1000000 else 'a%03d' % (i//1000000), i % 1000000), seen+(c,))
    rows = []
    for name, a in moves:
        if name.startswith('Die/'): continue
        if name == 'Rest/Down': rows.append('Rest/Down\t9:1000\t15:1000\t52:1000'); continue      # a movement put together from two
        out = []; mixed = name.startswith(('Roll(', 'CrouchRoll(', 'Backstep')) and name != 'BackstepAttack'      # the roll's own sound has these in it already
        for t, b in sorted({(round(t*30, 1), n-n % 100) for t, k, n in heard(a['d']) if k == FLOOR and n-n % 100 in STEPS}):
            if mixed and b != 1000 and t < 30: continue
            if out and t-out[-1][0] < 2:
                if b > out[-1][1]: out[-1] = (out[-1][0], b)
                continue
            out.append((t, b))
        if out: rows.append('\t'.join([name]+['%g:%d' % e for e in out]))
    return '\n'.join(rows)+'\n'


def slides(hero, moves):
    """How far a polearm slides through the right hand, frame by frame, in thousandths."""
    import moves as M
    E, W = hero.E, M.W; usual = np.array([.021, .088, .009]); rows = []
    for name, a in moves:
        if name.split('/')[0] not in ('SP', 'PH', 'E1', 'P1', 'S13', 'SQ'): continue
        c = a['d']; r = []
        for f in range(hero.size(c)):
            w = hero.world_er(c, f); r.append(((W@w[E('R_Weapon')][1]@M.WP).T@(W@(w[E('R_Weapon')][0]-w[E('R_Hand')][0])-(W@w[E('R_Hand')][1]@M.MAP[M.RH][1])@usual)))
        if abs(np.array(r)).max() > .03: rows.append(name+'\t'+' '.join('%d' % round((v[1]+.008)*1000) for v in r))
    return '\n'.join(rows)+'\n'
