"""ELDEN RING's player animations, read when they are asked for: where every bone is, 30 times a second, and what happens when."""
import struct
import numpy as np
import hkanim, hkx, tae
FPS = 30


class Clips:
    """clips['a000_000000/rot'] and so on, for whichever animation there is."""

    def __init__(self, raw, tables):
        self.raw, self.tables, self.made, self.kept = raw, tables, {}, {}
        names, parents, rest = hkanim.skeleton(raw['skeleton']); self.rest = rest
        self.names = [str(n) for n in names]; self.parents = np.array(parents, 'i2')
        self.rest_pos = np.array([p for p, _ in rest], 'f4'); self.rest_rot = np.array([r for _, r in rest], 'f4')

    def __contains__(self, key):
        c = key.split('/')[0]; return c in self.made or c in self.raw

    def __getitem__(self, key):
        c, part = key.split('/')
        if c not in self.made:
            if len(self.made) > 400: self.made = {k: v for k, v in self.made.items() if k in self.kept}
            self.made[c] = self.read(c)
        return self.made[c][part]

    def add(self, name, parts): self.made[name] = self.kept[name] = parts

    def read(self, c):
        a = hkanim.Animation(self.raw[c]); n = max(1, round(a.duration * FPS)) + 1
        rot = np.tile(np.array([r for _, r in self.rest], 'f4'), (n, 1, 1)); pos = np.tile(np.array([p for p, _ in self.rest], 'f4'), (n, 1, 1))
        bones = [b for b in a.bones if b < len(self.names)]
        for f in range(n):
            for b, (p, q) in zip(bones, a.sample_seconds(min(f / FPS, a.duration))): pos[f, b] = p; rot[f, b] = q
        moving = np.where(np.abs(pos - self.rest_pos).max((0, 2)) > 5e-4)[0]; way = hkx.root_motion(self.raw[c])
        travel = np.array(way[1], 'f4') if way else np.zeros((n, 4), 'f4')
        size = np.linalg.norm(rot, axis=2, keepdims=True); size[size == 0] = 1
        return {'rot': np.round(rot / size * 32767).astype('i2'), 'posb': moving.astype('i2'), 'pos': pos[:, moving], 'travel': travel}

    def table(self, number):
        """The timing table of one kind of weapon, spell or skill, by its number."""
        for n in ('a%02d' % number, 'a%d' % number, 'a%03d' % number):
            if n in self.tables:
                if not isinstance(self.tables[n], dict): self.tables[n] = tae.parse(self.tables[n])
                return self.tables[n]
        raise KeyError('no timing table %d' % number)


frame = lambda t: round(t * 30, 1)


def first(anim, *flags):
    s = [frame(e.start) for e in anim.events if e.type == 0 and e.s32(0) in flags]; return min(s) if s else 9999.


def timing(clips, c):
    a = clips.table(int(c[1:4]))[int(c[5:])]
    return dict(light=first(a, 115, 4), heavy=first(a, 116, 4), dodge=first(a, 26), guard=first(a, 22), move=first(a, 11), hits=sorted((frame(e.start), frame(e.end)) for e in a.events if e.type == 1))
