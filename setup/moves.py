"""Puts ELDEN RING's movements on Tainted Grail's hero, and writes them for the mod.

Each file: "ERTG", version, bones, moves; the bones' names; then for every move its name, timing, blows and frames.
A frame is the way travelled (right, forward), the hips' place, and one rotation for every bone."""
import json, struct
from pathlib import Path
import numpy as np
from clips import first, frame, timing


def mat(q):
    x, y, z, w = np.asarray(q, float) / np.linalg.norm(q)
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])


def quat(m):
    k = np.array([[m[0,0]-m[1,1]-m[2,2], 0, 0, 0], [m[0,1]+m[1,0], m[1,1]-m[0,0]-m[2,2], 0, 0], [m[0,2]+m[2,0], m[1,2]+m[2,1], m[2,2]-m[0,0]-m[1,1], 0], [m[2,1]-m[1,2], m[0,2]-m[2,0], m[1,0]-m[0,1], m[0,0]+m[1,1]+m[2,2]]])
    return np.linalg.eigh(k)[1][:, -1]


def slerp(q0, q1, t):
    if q0 @ q1 < 0: q1 = -q1
    d = min(1, q0 @ q1); th = np.arccos(d)
    return q0 if th < 1e-5 else (np.sin((1-t)*th)*q0 + np.sin(t*th)*q1) / np.sin(th)


I = np.array([0, 0, 0, 1.])
def qm(a, b): return quat(mat(a) @ mat(b))
def twist(q): t = np.array([0, q[1], 0, q[3]]); n = np.linalg.norm(t); return t/n if n > 1e-6 else I
def Rx(t): c, s = np.cos(t), np.sin(t); return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])
def turn(a, b):      # the shortest way to turn direction a onto b
    a = a/np.linalg.norm(a); b = b/np.linalg.norm(b); v = np.cross(a, b); k = a @ b
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]); return np.eye(3)+K+K@K/(1+k)


# --- Which bone is which, and how their axes lie to one another ---------------
def axes(*to): return np.array([np.eye(3)[a]*s for a, s in to]).T      # Tainted Grail's axes, written in ELDEN RING's
X, Y, Zz = 0, 1, 2
W = np.diag([-1., 1, -1])
SP = axes((Y,-1),(X,1),(Zz,1)); CL = axes((Y,1),(X,1),(Zz,-1)); AL = axes((Zz,-1),(X,1),(Y,-1)); AR = axes((Zz,1),(X,1),(Y,1)); WP = axes((Zz,-1),(Y,1),(X,1))
_a = np.radians(14); FT = np.array([[0, np.sin(_a), -np.cos(_a)], [-1, 0, 0], [0, np.cos(_a), np.sin(_a)]]); HEAD = SP @ Rx(np.radians(40))
hip = 'Root/Hips'; s2 = hip+'/Spine/Spine1/Spine2'
MAP = {hip: ('Pelvis', SP), hip+'/Spine': ('Spine', SP), hip+'/Spine/Spine1': ('Spine1', SP), s2: ('Spine2', SP), s2+'/Neck': ('Neck', SP), s2+'/Neck/Head': ('Head', HEAD)}
for S, s, A in (('Left', 'L', AL), ('Right', 'R', AR)):
    p = s2+f'/{S}Shoulder'; MAP[p] = (s+'_Clavicle', CL); p += f'/{S}Arm'; MAP[p] = (s+'_UpperArm', A); p += f'/{S}ForeArm'; MAP[p] = (s+'_Forearm', A); p += f'/{S}Hand'; MAP[p] = (s+'_Hand', A)
    p = hip+f'/{S}UpLeg'; MAP[p] = (s+'_Thigh', SP); p += f'/{S}Leg'; MAP[p] = (s+'_Calf', SP); p += f'/{S}Foot'; MAP[p] = (s+'_Foot', FT); MAP[p+f'/{S}ToeBase'] = (s+'_Toe0', SP)
RH = s2+'/RightShoulder/RightArm/RightForeArm/RightHand'; WPN = RH+'/RightHandSlot'; MAP[WPN] = ('R_Weapon', WP)
LA = s2+'/LeftShoulder/LeftArm'; LF = LA+'/LeftForeArm'; LH = LF+'/LeftHand'; LS = LH+'/LeftHandSlot'; MAP[LS] = ('L_Weapon', axes((Zz,1),(Y,-1),(X,1)))
SIZE = 1.375      # how much larger the game shows its hero than his bones are
SIDES = ('Front', 'Back', 'Left', 'Right')


class Hero:
    def __init__(self, clips, table, skeleton, moves, say=print):
        self.Z, self.table, self.say = clips, table, say; known = json.loads(Path(skeleton).read_text()); self.moves = moves
        self.T = {k: tuple(np.array(x, float) for x in v) for k, v in known['bones'].items()}; T = self.T
        missing = [k for k in MAP if k not in T]
        if missing: raise ValueError('the skeleton lacks ' + ', '.join(missing))
        self.GRIP = set()      # clips held in both hands
        # Small bones round the joints follow them: (which, joint, how, rest)
        self.HELP = []
        for S in ('Left', 'Right'):
            arm = s2+f'/{S}Shoulder/{S}Arm'; fa = arm+f'/{S}ForeArm'; leg = hip+f'/{S}UpLeg'
            for p, j, k, tw in ((arm+f'/{S}ElbowFixBack', fa, .5, 0), (arm+f'/{S}ElbowFixFront', fa, 1, 0), (fa+f'/{S}Wrist', fa+f'/{S}Hand', 1, 1), (leg+f'/{S}KneeFixFront', leg+f'/{S}Leg', .5, 0), (leg+f'/{S}Leg/{S}KneeFixBack', leg+f'/{S}Leg', -.5, 0)):
                if p in T:
                    def how(q, k=k, tw=tw): r = twist(q) if tw else q; return slerp(I, r, k) if k > 0 else slerp(I, np.array([-r[0], -r[1], -r[2], r[3]]), -k)
                    self.HELP.append((p, j, how, np.array(known['help'][p])))
        self.ORDER = sorted((k for k in MAP if k != LS), key=lambda k: k.count('/')) + [h[0] for h in self.HELP] + [LS]
        self.E = {n: i for i, n in enumerate(clips.names)}.__getitem__; E = self.E; RP = clips.rest_pos
        leg = np.linalg.norm(T[hip+'/LeftUpLeg/LeftLeg'][0]) + np.linalg.norm(T[hip+'/LeftUpLeg/LeftLeg/LeftFoot'][0])
        self.SC = leg / (np.linalg.norm(RP[E('L_Calf')]) + np.linalg.norm(RP[E('L_Foot')]))
        here = self.world_tg({}); there = self.world_er('a000_000000', 0)
        self.LIFT = .5*(here[hip+'/LeftUpLeg/LeftLeg/LeftFoot'][0][1]+here[hip+'/RightUpLeg/RightLeg/RightFoot'][0][1]) - .5*(there[E('L_Foot')][0][1]+there[E('R_Foot')][0][1])*self.SC
        self.UP = .5*(T[hip+'/LeftUpLeg'][0]+T[hip+'/RightUpLeg'][0])

    # --- Where the bones are ---
    def world_er(self, c, f):
        Z = self.Z; pos = Z.rest_pos.copy(); pos[Z[c+'/posb']] = Z[c+'/pos'][f]; rot = Z[c+'/rot'][f]/32767.; out = []
        for i, par in enumerate(Z.parents):
            m = mat(rot[i]); out.append((pos[i], m) if par < 0 else (out[par][0]+out[par][1]@pos[i], out[par][1]@m))
        return out

    def world_tg(self, over):
        w = {}
        for k, (p, q, s) in self.T.items():
            p, q = over.get(k, (p, q)); par = k.rsplit('/', 1)[0] if '/' in k else None; a, m = w[par] if par else (np.zeros(3), np.eye(3)); w[k] = (a+m@p, m@mat(q))
        return w

    def pose(self, c, f):
        E = self.E; w = self.world_er(c, f); R = {k: W@w[E(b)][1]@L for k, (b, L) in MAP.items()}; out = {}
        for k in MAP: out[k] = (self.T[k][0], quat(R.get(k.rsplit('/', 1)[0], np.eye(3)).T@R[k]))
        at = W@(.5*(w[E('L_Thigh')][0]+w[E('R_Thigh')][0]))*self.SC + np.array([0, self.LIFT, 0]) - R[hip]@self.UP; out[hip] = (at, out[hip][1])
        if c in self.GRIP: self.grip(out, w)
        for p, j, how, rest in self.HELP: out[p] = (self.T[p][0], qm(how(out[j][1]), rest))
        return out

    def grip(self, out, w):
        """Bends the left arm so that the hand holds the weapon where ELDEN RING's does, and lets go where it does."""
        E = self.E; Re = W@w[E('R_Weapon')][1]@WP; o = Re.T@(W@(w[E('L_Hand')][0]-w[E('R_Weapon')][0])); k = float(np.clip((.24-np.hypot(o[0], o[2]))/.09, 0, 1)); k = k*k*(3-2*k)
        if k <= 0 or not -.6 < o[1] < .9: return
        t = self.world_tg(out); q, m = t[WPN]; A, F, H = t[LA][0], t[LF][0], t[LH][0]; G = H+(q+m@o-H)*k
        a, b = np.linalg.norm(F-A), np.linalg.norm(H-F); d = G-A; D = min(np.linalg.norm(d), (a+b)*.998); d = d/np.linalg.norm(d); G = A+d*D
        x = (a*a-b*b+D*D)/(2*D); h = np.sqrt(max(a*a-x*x, 0)); n = (F-A)-((F-A)@d)*d; n /= np.linalg.norm(n); F2 = A+d*x+n*h
        RA = turn(F-A, F2-A)@t[LA][1]; RF = turn(H-F, G-F2)@t[LF][1]; par = t[LA.rsplit('/', 1)[0]][1]
        out[LA] = (out[LA][0], quat(par.T@RA)); out[LF] = (out[LF][0], quat(RA.T@RF)); out[LH] = (out[LH][0], quat(RF.T@t[LH][1]))

    def travel(self, c): t = self.Z[c+'/travel']; return np.stack([-t[:, 0]*self.SC, -t[:, 2]*self.SC], 1)      # right, forward
    def size(self, c): return len(self.Z[c+'/rot'])
    def has(self, c): return c+'/rot' in self.Z

    def clip(self, c):
        n = self.size(c); H, R = [], []
        for i in range(n): p = self.pose(c, i); H.append(p[hip][0]); R.append([p[b][1]/np.linalg.norm(p[b][1]) for b in self.ORDER])
        return self.travel(c).astype(float), np.array(H), np.array(R)

    # --- Writing ---
    def save(self, path, moves, whole=()):
        """`moves`: (name, dict(d = clip or its name, timing)); `whole`: moves of another file, taken over as they are."""
        text = lambda s: struct.pack('<H', len(s))+s.encode(); part = Path(str(path)+'.part')
        with open(part, 'wb') as f:
            f.write(b'ERTG'+struct.pack('<iii', 3, len(self.ORDER), len(moves)+len(whole))+b''.join(map(text, self.ORDER)))
            for k, v in whole: f.write(text(k)+v)
            for k, a in moves:
                tr, H, R = self.clip(a['d']) if isinstance(a['d'], str) else a['d']; R = R.copy(); n = len(tr); hs = a.get('blows') or []; charge = a.get('charge') or (-1, -1)
                for i in range(1, n): s = (R[i]*R[i-1]).sum(1) < 0; R[i][s] *= -1
                f.write(text(k)+struct.pack('<i10fB', n, min(a.get('total', n-1), n-1), a.get('start', -1), a.get('end', -1), a['chain'], a['dodge'], a['guard'], a['walk'], *charge, a.get('safe', 0), len(hs))+b''.join(struct.pack('<2fB', *x) for x in hs))
                f.write(np.concatenate([tr, H, R.reshape(n, -1)], 1).astype('<f4').tobytes()); self.say(k)
        part.replace(path)

    # --- The fighting itself ----------------------------------------------------
    def near(self, c, h, hand=False):
        """How far ELDEN RING's own line of the blow lies from the right and the left weapon. It is on one of them."""
        E = self.E; d = []; s = np.array([1, 1, -1])
        for i, b in enumerate(h['blade']):
            w = self.world_er(c, min(int(h['from'])+i, self.size(c)-1)); b = np.array(b)
            if hand: d.append([min(np.linalg.norm(w[E(n)][0]*np.array(m)-b[:3]) for m in ((1,1,1),(-1,1,1),(1,1,-1),(-1,1,-1))) for n in ('R_Weapon', 'L_Weapon')]); continue
            r = []
            for n, g in (('R_Weapon', 1), ('L_Weapon', -1)): p = w[E(n)][0]*s; q = w[E(n)][1][:, 1]*g*s; r.append(np.mean([np.linalg.norm(v-p-q*((v-p)@q)) for v in (b[:3], b[3:])]))
            d.append(r)
        d = np.mean(d, 0); return 1 if d[0] < d[1] else 2

    def attacks(self, kind, two): return [a for a in self.moves['attacks'] if a['weapon'] == kind and a['two_hand'] == two]
    def aerial(self, kind, two, paired=False): return [a for a in self.moves['air'] if a['weapon'] == kind and a['two_hand'] == two and bool(a.get('paired')) == paired]
    @staticmethod
    def of(d, blows=None, last=False):
        h = d.get('hits') or []; return dict(d=d['source'], total=d['total'], start=h[0]['from'] if h else -1, end=h[-1 if last else 0]['to'] if h else -1, chain=d['cancel_light'], dodge=d['cancel_dodge'], guard=d['cancel_guard'], walk=d['cancel_move'], charge=d['charge'], safe=d['iframes'][1], blows=blows)
    def still(self, c, v=0): return dict(d=c, chain=v, dodge=v, guard=v, walk=v)
    def jump(self, a, c=None): c = c or a['source']; return dict(source=c, hits=[a], charge=None, total=self.size(c)-1, cancel_light=9999, cancel_dodge=9999, cancel_guard=9999, cancel_move=9999, iframes=[0, 0])

    def sit_down(self, meet=30, over=12):
        """Down on a hand, then the getting up played backwards to the seat, slower as he settles."""
        Z = self.Z; a, b, to = 'a000_068010', 'a000_068012', 'a000_068910'; ra = Z[a+'/rot'].astype(float); rb = Z[b+'/rot'].astype(float); pb = Z[b+'/posb']; pa = list(Z[a+'/posb']); rest = Z.rest_pos
        P = np.stack([Z[a+'/pos'][:, pa.index(x)] if x in pa else np.repeat(rest[x][None], len(ra), 0) for x in pb], 1); unit = lambda x: x/np.linalg.norm(x)
        back = np.concatenate([np.arange(meet, 8, -1.0), 8*(1-np.linspace(0, 1, 14)[1:])**1.5]); R = [*ra]; Q = [*P]
        for i, f in enumerate(back):
            j = int(f); u = f-j; k = min(j+1, len(rb)-1); r = np.array([slerp(unit(x), unit(y), u)*32767 for x, y in zip(rb[j], rb[k])]); p = Z[b+'/pos'][j]*(1-u)+Z[b+'/pos'][k]*u; w = min(1, (i+1)/over); w = w*w*(3-2*w)
            if w < 1: r = np.array([slerp(unit(x), unit(y), w)*32767 for x, y in zip(ra[-1], r)]); p = P[-1]*(1-w)+p*w
            R.append(r); Q.append(p)
        Z.add(to, {'rot': np.array(R), 'posb': pb, 'pos': np.array(Q), 'travel': np.zeros((len(R), 4))})

    def main(self):
        """Every weapon's attacks, the ways of standing and moving, rolls, crouching, resting, dying."""
        m = self.moves; A = {}; plain = {}
        for d in [x['def'] for x in m['attacks']]+m['air']:      # an axe has no light jump attack of its own: it plays the club's
            if d['source'] in ('a030_031030', 'a030_031070', 'a030_031071'): d['source'] = d['source'].replace('a030', 'a033')
        sword = m['default_weapon']; own = {a['kind']: a['def'] for a in self.attacks(sword, False)}
        for k in 'Light1 Light2 Light3 Light4 Light5 RunLight RunHeavy Heavy1Charge Heavy2Charge Heavy1 Heavy2 RollAttack BackstepAttack GuardCounter'.split(): plain[k] = own[k]
        for k in ['Backstep']+[f'Roll({w}, {d})' for w in ('Light', 'Medium', 'Heavy') for d in SIDES]: plain[k] = m['base'][k]
        for k in ('JumpLightLand', 'JumpLightLandShort', 'JumpHeavyLand', 'JumpHeavyLandShort'): plain[k] = own[k]
        for a in self.aerial(sword, False): plain['JumpHeavy' if a['heavy'] else 'JumpLight'] = self.jump(a)
        known = set(plain)|{'Light6'}
        def ways(cat, c=None):
            c = c or (lambda n: 'a%03d_%06d' % (cat, n)); return dict(Idle=c(0), Sprint=c(20200), **{x+d: c(n+i) for x, n in (('Walk', 20000), ('Run', 20100), ('Stop', 22100)) for i, d in enumerate(SIDES)})
        def leaps(cat):
            c = lambda n: 'a%03d_%06d' % (cat, n)
            return dict(StopSprint=c(22200), **{x+d: c(n+i) for x, n in (('JumpWalk', 202010), ('JumpRun', 202020)) for i, d in enumerate(SIDES)}, JumpStand=c(202000), JumpSprint=c(202030), LandLight=c(202100), Fall=c(202040), LandMedium=c(202130), LandHard=c(202140), LandRun=c(202127))
        L = {**ways(0), **leaps(0), 'Guard': 'a010_000100', 'GuardShield': 'a000_000100', 'GuardHit': 'a010_019200', 'GuardHitShield': 'a000_019200'}
        for k, d in plain.items(): A[k] = self.of(d)
        for k, c in L.items(): A[k] = self.still(c)
        kept = {}
        def take(pre, kind, two, fix):
            for a in self.attacks(kind, two):
                if a['kind'] not in known or a['kind'] == 'Backstep': continue
                d = dict(a['def'])
                if fix:
                    if not self.has(d['source']): d['source'] = d['source'].replace('a030_033', 'a033_033')
                    if d['hits']: d['cancel_light'] = max(d['cancel_light'], d['hits'][-1]['to']+2)      # never out of a blow before it has landed
                if self.has(d['source']): kept[pre+a['kind']] = d
            for a in self.aerial(kind, two):
                c = a['source']; c = c if self.has(c) else c.replace('a030_033', 'a033_033'); kept[pre+('JumpHeavy' if a['heavy'] else 'JumpLight')] = self.jump(a, c)
        for pre, kind, two in (('GS/',2,True),('CS/',3,True),('DG/',0,False),('AX/',7,False),('GA/',16,True),('CL/',6,False),('GH/',14,True),('PH/',9,True),('SP/',8,True),('FS/',20,True)): take(pre, kind, two, False)
        kept.update({k: d for k, d in plain.items()}); PAIR = dict(Light1='PairedLight1', Light2='PairedLight2', Light3='PairedLight3', Light4='PairedLight4', RunLight='PairedRun', RollAttack='PairedRoll', BackstepAttack='PairedBackstep', JumpLightLand='PairedJumpLand', JumpLightLandShort='PairedJumpLandShort',
            Heavy1Charge='Heavy1Charge', Heavy2Charge='Heavy2Charge', Heavy1='Heavy1', Heavy2='Heavy2', GuardCounter='GuardCounter', JumpHeavyLand='JumpHeavyLand', JumpHeavyLandShort='JumpHeavyLandShort'); self.PAIR = PAIR
        # Two weapons at once: both strike in the light chain, the right one alone in the heavy attacks.
        for p, one, kind in (('PD/','DG/',0),('PS/','',1),('PA/','AX/',7),('PC/','CL/',6)):
            D = {a['kind']: a['def'] for a in self.attacks(kind, False)}
            for k, c in PAIR.items():
                d = dict(D[c], cancel_guard=D[c]['cancel_guard'] if D[c]['cancel_guard'] < 999 else D[c]['cancel_dodge']+3)
                if not self.has(d['source']): d['source'] = d['source'].replace('a033', 'a030')
                kept[p+k] = d
            kept[p+'JumpHeavy'] = kept[one+'JumpHeavy']; j = self.aerial(kind, False, True)[0]; kept[p+'JumpLight'] = dict(kept[one+'JumpLight'], source=j['source'], hits=[j], total=self.size(j['source'])-1)
        for pre, kind, two in (('S2/',1,True),('D2/',0,True),('X2/',7,True),('M2/',6,True),('G1/',2,False),('C1/',3,False),('A1/',16,False),('H1/',14,False),('P1/',9,False),('E1/',8,False)): take(pre, kind, two, True)
        for k, d in kept.items():
            if k in plain: continue
            pre, bare = k[:3], k[3:]; blows = None
            if pre in ('PD/','PS/','PA/','PC/','FS/'):
                blows = [(x['from'], x['to'], self.near(d['source'], x, pre == 'FS/') if x.get('blade') and bare not in ('JumpLight', 'JumpHeavy') else 1 if pre[0] == 'P' and bare == 'JumpHeavy' else 3) for x in d['hits']]
            elif pre in ('S2/','D2/','X2/','M2/'): blows = [(x['from'], x['to'], 1) for x in d['hits']]
            A[k] = self.of(d, blows, pre in ('PD/','PS/','PA/','PC/','FS/','PH/'))
        for pre, cat in (('ST/', 10), ('SL/', 2), ('SQ/', 3), ('S13/', 13), ('S12/', 12)):
            for k, c in {**ways(cat), 'Guard': 'a%03d_000100' % cat, 'GuardHit': 'a%03d_019200' % cat}.items(): A[pre+k] = self.still(c)
        for k, c in (('GripA', 'a000_029040'), ('GripB', 'a000_029050')): A[k] = self.still(c)
        for p in ('SF/', 'SD/'): A[p+'Guard'] = A['GuardShield']; A[p+'GuardHit'] = A['GuardHitShield']
        c = lambda n: 'a000_%06d' % n
        for k, n in dict(CIdle=300000, CSprint=320200, CStopSprint=322200, CDown=390000, CUp=390001, **{x+d: b+i for x, b in (('CWalk', 320000), ('CRun', 320100), ('CStop', 322100)) for i, d in enumerate(SIDES)}).items(): A[k] = self.still(c(n))
        for k, d in m['base'].items():
            if k.startswith('CrouchRoll('): A[k] = self.of(d)
        for k, n in dict(Kneel=17002, Hard=17042, Behind=17013, HardBehind=17033, Side=17022, Fly0=17050, Fly1=17051, Fly2=17052, Fly3=17053, Fall=17060).items(): A['Die/'+k] = self.still(c(n), 9999)
        self.sit_down()
        for k, n in dict(Down=68910, Loop=68011, Up=68012).items(): A['Rest/'+k] = self.still(c(n), 9999)
        for k, n in {**ways(14), **leaps(14), 'BowDraw': 'a044_036010', 'BowRedraw': 'a044_036011', 'BowAim': 'a044_036020', 'BowLoose': 'a044_036000'}.items(): A['S14/'+k] = self.still(n)
        self.GRIP.update(a['d'] for k, a in A.items() if k[:3] in ('GS/','CS/','GA/','GH/','S12','S13','PH/','SP/','S2/','D2/','X2/','M2/','ST/') or k in ('Guard', 'GuardHit')); self.A = A; return list(A.items())

    def great_pairs(self):
        """Two great weapons at once."""
        out = []
        for p, kind in (('BG/',2),('BC/',3),('BA/',16),('BH/',14)):
            D = {a['kind']: a['def'] for a in self.attacks(kind, False)}; src = lambda c: c if self.has(c) else c.replace('a035', 'a032')      # paired great hammers move as paired great axes do
            for k, c in self.PAIR.items():
                if k == 'Light4': continue
                d = dict(D[c]); d['source'] = src(d['source'])
                if d['cancel_guard'] > 999: d['cancel_guard'] = d['cancel_dodge']+3
                if d['hits']: d['cancel_light'] = max(d['cancel_light'], max(x['to'] for x in d['hits'])+2)
                hs = [(x['from'], x['to'], self.near(d['source'], x) if x.get('blade') else 3 if 'Paired' in c else 1) for x in d['hits']]; out.append((p+k, self.span(self.of(d, hs), hs)))
            for k, pr, hv in (('JumpLight', True, False), ('JumpHeavy', False, True)):
                j = next(a for a in self.aerial(kind, False, pr) if bool(a['heavy']) == hv); hs = [(j['from'], j['to'], 3 if pr else 1)]; out.append((p+k, self.span(self.of(self.jump(j, src(j['source'])), hs), hs)))
        return out
    @staticmethod
    def span(a, hs): a.update(start=min(x[0] for x in hs) if hs else -1, end=max(x[1] for x in hs) if hs else -1); return a

    def hurts(self): return [('Hurt/Riposte', self.still('a000_070000', 9999)), ('Hurt/Backstab', self.still('a000_070010', 9999))]

    def plan(self, c, back, D):
        """Where he stands through a backstab or riposte so that his feet do not slide, and where the enemy has to be for the blade to go through him."""
        n = self.size(c); t = self.travel(c).astype(float); st, fin = (26, 98) if back else (16, 61); H = np.zeros((n,2)); F = np.zeros((n,2,3)); PT = np.zeros((n,2,2,2)); YY = np.zeros((n,2,2))
        for f in range(n):
            w = self.world_tg(self.pose(c, f)); H[f] = w[hip][0][[0,2]]
            for i, s in enumerate(('Left', 'Right')):
                foot = hip+f'/{s}UpLeg/{s}Leg/{s}Foot'; a = w[foot][0]; b = w[foot+f'/{s}ToeBase'][0]; PT[f,i,0] = a[[0,2]]; PT[f,i,1] = b[[0,2]]; YY[f,i] = a[1], b[1]; F[f,i] = np.where([1,0,1], (a+b)/2, min(a[1], b[1]+.03))
        low = np.minimum(F[:,:,1].min(0), .09); plant = np.clip(1-(F[:,:,1]-low)/.10, 0, 1)**2; lo = YY.min(0); down = np.clip(1-(YY-lo-.015)/.05, 0, 1); mv = PT[1:]-PT[:-1]; use = mv.mean(2); out = np.zeros((n,2)); hold = range(st-4, min(fin-(36 if back else 2), n-1))
        for _ in range(12):
            for ax in (0, 1):
                A, b = [], []
                def row(i, v):
                    r = np.zeros(n)
                    for j, x in i: r[j] = x
                    A.append(r); b.append(v)
                for f in range(n-1):
                    for i in (0, 1):
                        p = min(plant[f,i], plant[f+1,i])*25
                        if p > 0: row([(f+1,p),(f,-p)], -p*use[f,i,ax])
                    row([(f+1,1.5),(f,-1.5)], 0)
                    if f in hold: row([(f+1,12),(f,-12)], 12*(t[f+1,ax]-t[f,ax]))      # blade and enemy keep together
                    if 0 < f < n-1: row([(f-1,6),(f,-12),(f+1,6)], 0)                    # smooth
                for f in range(n): row([(f,.12)], -.12*H[f,ax])                          # and the body over where he stands
                for f in [*range(4), *range(n-6, n)]: row([(f,60)], -60*H[f,ax])
                out[:,ax] = np.linalg.lstsq(np.array(A), np.array(b), rcond=None)[0]
            sp = np.linalg.norm(mv+(out[1:]-out[:-1])[:,None,None], axis=3)+(1-np.minimum(down[1:], down[:-1]))*.05      # a foot may turn on its heel or its toe
            w0 = np.exp(-sp/.006); w0 /= w0.sum(2, keepdims=True); use = .5*use+.5*(mv*w0[...,None]).sum(2)
        return out, np.array([0, D])+(out-t)[st:st+12].mean(0)

    def crits(self):
        out = [(k, dict(d=c, chain=22, dodge=20, guard=24, walk=24)) for k, c in (('ParryShield', 'a692_040000'), ('Parry', 'a692_042000'))]
        for pre, a, (r1, r2) in (('','a023',(85,118)),('CS/','a025',(85,118)),('AX/','a030',(92,125)),('CL/','a032',(92,125)),('FS/','a042',(88,125))):
            for k, c, r, back in ((pre+'Riposte', a+'_031710', r1, False), (pre+'Backstab', a+'_031700', r2, True)):
                off, V = self.plan(c, back, .9 if back else .95); tr, H, R = self.clip(c); H[:,0] += off[:,0]; H[:,2] += off[:,1]      # he stands still; the travel tells where the enemy has to be
                out.append((k, dict(d=(np.repeat(V[None], len(tr), 0), H, R), chain=r, dodge=r, guard=r, walk=r+6)))
        return out

    def staffs(self, main):
        """A staff's own light attacks; for the rest it moves as a club does."""
        raw = open(main, 'rb').read(); _, nb, nk = struct.unpack_from('<iii', raw, 4); o = 16; club = {}
        for _ in range(nb): o += 2+struct.unpack_from('<H', raw, o)[0]
        for _ in range(nk):
            l, = struct.unpack_from('<H', raw, o); n = raw[o+2:o+2+l].decode(); s = o+2+l; f, = struct.unpack_from('<i', raw, s); o = s+45+9*raw[s+44]+f*(20+16*nb)
            if n[:3] in ('CL/', 'M2/'): club[n] = raw[s:o]
        out = []
        for p, b in (('WA/', 30000), ('W2/', 32000)):
            for k, i, c in (('Light1',b,41),('Light2',b+10,41),('Light3',b+20,41),('JumpHeavy',b+1230,23),('JumpHeavyLand',b+1270,23),('JumpHeavyLandShort',b+1271,23)):
                src = 'a%03d_%06d' % (c, i); t = timing(self.Z, 'a041_%06d' % i); hs = t['hits']
                if p == 'W2/': self.GRIP.add(src)
                out.append((p+k, dict(d=src, start=hs[0][0] if hs else -1, end=hs[-1][1] if hs else -1, chain=t['light'], dodge=t['dodge'], guard=t['guard'], walk=t['move'], blows=[(x, y, 1) for x, y in hs] if p == 'W2/' else None)))
        mine = {k for k, _ in out}; rest = [({'CL/': 'WA/', 'M2/': 'W2/'}[n[:3]]+n[3:], v) for n, v in club.items() if n[3:] not in ('Light4', 'Light5')]; return out, [(k, v) for k, v in rest if k not in mine]

    def casts(self):
        out = []; flag = lambda a, x: min((frame(e.start) for e in a.events if e.type == 0 and e.s32(0) == x), default=-1.)
        for p, h in (('KR/', 0), ('KL/', 100)):
            for k, c, i in (('BoltWind',401,45000),('Bolt1',401,45010),('Bolt2',401,45020),('Bolt3',401,45030),('ChargeWind',402,45000),('ChargeHold',402,45010),('Charge1',402,45011),('PrayWind',433,45000),('Pray1',433,45010),('ChargeHold2',402,45020),('Charge2',402,45021),('ChargeHold3',402,45030),('Charge3',402,45031),('FireWind',417,45000),('FireHold',417,45010),('Fire1',417,45011),('FlowWind',423,45000),('FlowHold',423,45010),('Flow1',423,45011)):
                i += h; src = 'a%03d_%06d' % (c, i); cast = k[-1] in '123' and 'Hold' not in k; a = self.Z.table(c)[i] if cast else None
                gone = 1. if k == 'Flow1' else min(frame(e.start) for e in a.events if e.type in (64, 2, 330)) if cast else -1.
                out.append((p+k, dict(d=src, start=gone, end=gone, chain=9999, dodge=flag(a, 26) if cast else 9999., guard=9999, walk=flag(a, 11) if cast else 9999.)))
        return out

    # --- Weapon skills ---
    def arts(self):
        out = {}; t = lambda c: timing(self.Z, c)
        def join(a, b, m):      # a, then b from its first frame, the last m frames of a going over into it
            ta, ha, ra = a; tb, hb, rb = b
            if m == 0: return np.concatenate([ta, tb[1:]-tb[0]+ta[-1]]), np.concatenate([ha, hb[1:]]), np.concatenate([ra, rb[1:]])
            k = np.linspace(0, 1, m+2)[1:-1]; k = k*k*(3-2*k); n = len(ta)-m; da = np.diff(ta, axis=0, prepend=ta[:1]); db = np.diff(tb, axis=0, prepend=tb[:1])
            h = ha[n:]*(1-k)[:,None]+hb[:m]*k[:,None]; rbm = rb[:m].copy(); s = (rbm*ra[n:]).sum(2) < 0; rbm[s] *= -1; r = ra[n:]*(1-k)[:,None,None]+rbm*k[:,None,None]; r /= np.linalg.norm(r, axis=2, keepdims=True)
            return np.cumsum(np.concatenate([da[:n], da[n:]*(1-k)[:,None]+db[:m]*k[:,None], db[m:]]), 0), np.concatenate([ha[:n], h, hb[m:]]), np.concatenate([ra[:n], r, rb[m:]])
        def put(name, d, hits, chain, dodge, guard, walk, loop=(-1, -1), safe=0, quiet=False):
            tr, H, R = d; hs = [] if quiet else hits; out[name] = dict(d=(tr-tr[0], H, R), start=hs[0][0] if hs else 1 if quiet else -1, end=hs[-1][1] if hs else 2 if quiet else -1, chain=chain, dodge=dodge, guard=guard, walk=walk, charge=loop, safe=safe, blows=[(x, y, 1) for x, y in hs] or ([(9990, 9991, 1)] if quiet else None))
        def one(name, c, hits=None, **more): x = t(c); put(name, self.clip(c), x['hits'] if hits is None else hits, **{**dict(chain=min(x['light'], x['heavy']), dodge=x['dodge'], guard=x['guard'], walk=x['move']), **more})
        def loop(name, c, s, l, e, quiet=False):
            # The start goes over into the round; the one that can be repeated is a second, clean one: b1 to b2.
            A, L, B = (self.clip(f'{c}_{i:06d}') for i in (s, l, e)); m = 6; T = [t(f'{c}_{i:06d}') for i in (s, l, e)]; o = len(A[0])-m; p = len(L[0])-1; b1 = o+p; b2 = b1+p; sh = lambda x, k: [(a+k, b+k) for a, b in x['hits']]
            h = sorted(set([x for x in sh(T[0], 0) if x[0] < o]+[(max(x, o), y) for x, y in sh(T[1], o) if y > o+3]+sh(T[1], b1)+sh(T[2], b2))); h = [x for i, x in enumerate(h) if i == 0 or x[0] > h[i-1][1]-1]
            put(name, join(join(join(A, L, m), L, 0), B, 0), h, b2+min(T[2]['light'], T[2]['heavy']), o, o, b2+T[2]['move'], (b1, b2), quiet=quiet)
        one('LionsClaw', 'a600_040000', [(48., 56.)]); one('SpinningSlash', 'a603_040000'); one('SpinningSlash2', 'a603_040010')
        A, B = self.clip('a606_040000'), self.clip('a606_040010'); o = 12; x = t('a606_040010'); put('Stamp', join(tuple(v[:18] for v in A), B, 6), [(a+o, b+o) for a, b in x['hits']], o+min(x['light'], x['heavy']), o+x['dodge'], o+x['guard'], o+x['move'])
        for n, c in (('WildStrikes', 'a610'), ('SpinningStrikes', 'a611')): loop(n, c, 40050, 40051, 40053); one(n+'Light', c+'_040060'); one(n+'Heavy', c+'_040070')
        one('ChargeForth', 'a605_040000'); one('SpinningWeapon', 'a620_040000'); one('Endure', 'a750_040000', quiet=True); one('GiantHunt', 'a616_040000'); one('BarbaricRoar', 'a741_040000', quiet=True); loop('PrelatesCharge', 'a613', 40000, 40003, 40004)
        for d, i in zip(SIDES, range(80, 84)): one(f'Quickstep({d})', 'a755_0400%d' % i, safe=11)
        one('LorettasSlash', 'a618_040000', [(19., 25.), (44., 51.)]); one('StormAssault', 'a622_040000', [(21., 26.), (49., 55.)])
        for n, c in (('BloodTax','a608_040000'),('ImpalingThrust','a601_040000'),('PiercingFang','a602_040000'),('SwordDance','a624_040000'),('SwordDance2','a624_040010'),('DoubleSlash','a612_040000'),('DoubleSlash2','a612_040010'),('DoubleSlash3','a612_040020'),('Stormcaller','a623_040000')): one(n, c)
        for n, c in (('SquareOff', 'a615'), ('TransientMoonlight', 'a614')): loop(n, c, 40050, 40051, 40053, True); one(n+'Light', c+'_040060'); one(n+'Heavy', c+'_040070')
        one('MoonlightGreatsword', 'a808_040000', quiet=True, chain=62., dodge=58., guard=62., walk=66.)
        for d, i in zip(SIDES, range(80, 84)): one(f'BloodhoundsStep({d})', 'a756_0400%d' % i, safe=12)
        return [('AW/'+k, v) for k, v in out.items()]
