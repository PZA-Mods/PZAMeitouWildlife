# PZA's Wildlife for Meitou: the Mire Stilt's crane moves. Author: PZA. Licence: GPLv3 or later.
# The landing, the wade, the strike and the running start, traced by hand from the user's own 15 s crane clip (side view, 24 fps; the
# frame numbers below are its). What is traced: the ankle's path and the foot's angle through a swing, the stance's length and share of
# the stride, the head's reach and hold, the neck's shape through the strike, the wing beats and the body's pitch. What is not in the
# clip and is PZA's: sideways motion, the held coil before the strike, the swallow, everything after the feet leave the water.
#   refit()  joints measured on the two Meshy meshes and weights along the bone chains (the first rig's shins were glued to the body and
#            its wing roots sat in the beak: legs and wings tore)
#   Pose     world turns per bone away from the bind pose; the legs are solved to ankle targets, so planted feet stay planted
import math, numpy as np
import stilt_rig as R
from motionlab import mathx as mx

D = math.pi / 180
xrot, yrot, zrot = R.xrot, R.yrot, R.zrot
def sm(x): x = min(1.0, max(0.0, x)); return x * x * (3 - 2 * x)
def vsm(x): x = np.clip(x, 0, 1); return x * x * (3 - 2 * x)

def keys(t, table):
    """A smooth curve through (time, value...) keys (monotone cubic: it never overshoots a key), held outside them."""
    T = [k[0] for k in table]; Y = np.array([k[1:] for k in table], float)
    if t <= T[0]: return Y[0]
    if t >= T[-1]: return Y[-1]
    i = max(k for k in range(len(T) - 1) if T[k] <= t)
    h = T[i + 1] - T[i]; u = (t - T[i]) / h
    def slope(k):
        if k == 0 or k == len(T) - 1: return np.zeros(Y.shape[1])
        a = (Y[k] - Y[k - 1]) / (T[k] - T[k - 1]); b = (Y[k + 1] - Y[k]) / (T[k + 1] - T[k])
        return np.where(a * b > 0, 2 * a * b / np.where(a + b == 0, 1, a + b), 0)
    m0, m1 = slope(i) * h, slope(i + 1) * h
    return (2*u**3 - 3*u*u + 1) * Y[i] + (u**3 - 2*u*u + u) * m0 + (3*u*u - 2*u**3) * Y[i + 1] + (u**3 - u*u) * m1

# ---------------- the refit ----------------
def chain_weights(V, joints, names, blend):
    """Each vertex to the bone whose segment is nearest, shared with the neighbour within blend (m) of the joint. -> (n, bones), dist."""
    P = np.array(joints, float); n = len(P) - 1
    d = np.full((len(V), n), np.inf); along = np.zeros((len(V), n)); ln = np.zeros(n)
    for i in range(n):
        ab = P[i + 1] - P[i]; ln[i] = np.linalg.norm(ab)
        t = np.clip((V - P[i]) @ ab / (ln[i] ** 2), 0, 1); along[:, i] = t * ln[i]
        d[:, i] = np.linalg.norm(V - P[i] - t[:, None] * ab, axis=1)
    k = d.argmin(1); start = np.r_[0, np.cumsum(ln)]
    s = start[k] + along[np.arange(len(V)), k]
    W = np.zeros((len(V), n)); W[:, 0] = 1
    for i in range(1, n):
        b = min(blend, 0.45 * ln[i - 1], 0.45 * ln[i]); f = vsm((s - start[i] + b) / (2 * b))
        W[:, i] = f; W[:, :i] *= (1 - f)[:, None]
    return W, d.min(1)

def install(mesh, L, W):
    """New landmarks (m) and weights (vertex x bone) into the mesh, four bones a vertex."""
    mesh.L = {n: p / mesh.mpu for n, p in L.items()}
    order = np.argsort(-W, axis=1)[:, :4]; w = np.take_along_axis(W, order, 1); w /= w.sum(1, keepdims=True)
    mesh.J, mesh.Wt = order, w
    mesh.bind_inv = []
    for n in R.NAMES:
        M = np.eye(4); M[:3, :3] = mesh.Rb[n]; M[:3, 3] = mesh.L[n]; mesh.bind_inv.append(np.linalg.inv(M))

IX = {n: i for i, n in enumerate(R.NAMES)}
def put(W, sub, names, share):
    for j, n in enumerate(names): W[:, IX[n]] += sub[:, j] * share

SPINE = ['hips', 'spine_0', 'spine_1', 'spine_2', 'spine_3', 'neck_1', 'neck_2', 'neck_3', 'head']
LEG = ['UpperLeg', 'AnkleLeg', 'Foot']

def refit_stand(m):
    V = m.V * m.mpu; L = {n: p * m.mpu for n, p in m.L.items()}
    joints = {'L': [(.10, -.12, .05), (.105, -.54, .01), (.12, -.965, .13)], 'R': [(-.10, -.12, .02), (-.105, -.54, -.035), (-.11, -.965, .035)]}
    W = np.zeros((len(V), len(R.NAMES))); left = np.ones(len(V))
    for side, sgn in (('L', 1), ('R', -1)):
        K, H, A = (np.array(p) for p in joints[side]); T = A + [0.02 * sgn, -.06, .27]
        L[f'UpperLeg_{side}'], L[f'AnkleLeg_{side}'], L[f'Foot_{side}'] = K, H, A
        L[f'LowerLeg_{side}'] = K + (H - K) * .3; L[f'Toes_{side}'] = A + (T - A) * .5; L[f'Toes_tip_{side}'] = T
        sub, _ = chain_weights(V, [K, H, A], None, .05)
        mine = sgn * V[:, 0] > 0
        cz = np.interp(V[:, 1], [A[1], H[1], K[1]], [A[2], H[2], K[2]]); cx = np.interp(V[:, 1], [A[1], H[1], K[1]], [A[0], H[0], K[0]])
        near = np.hypot(V[:, 0] - cx, V[:, 2] - cz) < np.where(V[:, 1] > -.36, .085, .075)
        foot = mine & (V[:, 1] < -.91) & (V[:, 2] > -.25)
        w = np.where(foot, 1.0, np.where(mine & near, vsm((-.22 - V[:, 1]) / .14), 0.0))
        f = np.where(mine, vsm((-.90 - V[:, 1]) / .07), 0)
        s3 = np.c_[sub[:, 0] * (1 - f), sub[:, 1] * (1 - f), f]
        put(W, s3, [f'{b}_{side}' for b in LEG], w); left -= w
    neck, dist = chain_weights(V, [L[n] for n in SPINE] + [L['mouth_upper_tip']], None, .07)
    rigid = np.maximum(vsm((np.abs(V[:, 0]) - .13) / .08), vsm((dist - .15) / .14)) * (1 - vsm((V[:, 1] - .42) / .12))    # the folded wings, the rump: they ride the trunk
    rigid = np.maximum(rigid, vsm((.24 - V[:, 1]) / .12))[:, None]
    trunk = np.zeros_like(neck); trunk[:, 1] = 1
    neck = neck * (1 - rigid) + trunk * rigid
    put(W, neck, SPINE, left); install(m, L, W)          # the beak stays shut: its two halves share their triangles

LEG_SCALE = .80           # the flight model's legs are a quarter longer than the standing one's: brought to its length, so the swap holds
def refit_fly(m):
    V = m.V * m.mpu; L = {n: p * m.mpu for n, p in m.L.items()}
    def cut(sgn, z):       # the leg's centre at this z: its lowest cluster on that side
        s = V[(sgn * V[:, 0] > .02) & (np.abs(V[:, 0]) < .4) & (np.abs(V[:, 2] - z) < .07) & (V[:, 1] < -.30 - .45 * (-.6 - z))]
        return s.mean(0)
    legs = {}
    for side, sgn in (('L', 1), ('R', -1)): legs[side] = (np.array([sgn * .13, -.24, -.33]), cut(sgn, -.89), cut(sgn, -1.27))
    W = np.zeros((len(V), len(R.NAMES))); left = np.ones(len(V))
    for side, sgn in (('L', 1), ('R', -1)):
        K, H, A = legs[side]; T = A + (A - H) / np.linalg.norm(A - H) * .36
        sub, dist = chain_weights(V, [K, H, A, T], None, .06)
        s = (V - K) @ (H - K) / ((H - K) @ (H - K))
        mine = (sgn * V[:, 0] > .01) & (V[:, 1] < -.2)
        line = np.interp(V[:, 2], [T[2], A[2], H[2], K[2]], [T[1], A[1], H[1], K[1]])
        w = np.where(mine & np.where(V[:, 2] < -1.15, V[:, 1] < -.55, V[:, 1] < line + .10) & (dist < np.where(V[:, 2] < -.75, .22, .13)), vsm((s - .12) / .3), 0.0)
        put(W, sub, [f'{b}_{side}' for b in LEG], w); left -= w
        V += ((V - K) * (LEG_SCALE - 1)) * w[:, None]
        H, A, T = (K + (p - K) * LEG_SCALE for p in (H, A, T))
        L[f'UpperLeg_{side}'], L[f'AnkleLeg_{side}'], L[f'Foot_{side}'] = K, H, A
        L[f'LowerLeg_{side}'] = K + (H - K) * .3; L[f'Toes_{side}'] = A + (T - A) * .5; L[f'Toes_tip_{side}'] = T
        S, E, Wr = np.array([sgn * .12, .06, .02]), np.array([sgn * .45, .31, .0]), np.array([sgn * 1.08, .88, .09])
        tip = np.array([sgn * 2.6, .85, -.15])
        P = [S, E, Wr, Wr + (tip - Wr) * .35, Wr + (tip - Wr) * .65, tip]
        x = np.abs(V[:, 0]); at = [abs(p[0]) for p in P]; sub = np.zeros((len(V), 5)); sub[:, 0] = 1
        for i in range(1, 5):
            f = vsm((x - at[i] + .14) / .28); sub[:, i] = f; sub[:, :i] *= (1 - f)[:, None]
        w = np.where((sgn * V[:, 0] > 0) & (V[:, 1] > -.16) & (V[:, 2] < .35), vsm((x - .10) / .16), 0.0) * left
        put(W, sub, [f'wing_{i}_{side}' for i in range(1, 6)], w); left -= w
        for i, n in enumerate(['wing_1', 'wing_2', 'wing_3', 'wing_4', 'wing_5', 'wing_tip']): L[f'{n}_{side}'] = P[i]
    for n, p in {'hips': (0, -.12, -.40), 'spine_0': (0, -.08, -.2), 'spine_1': (0, -.06, 0), 'spine_2': (0, -.12, .30), 'spine_3': (0, -.20, .53),
                 'neck_1': (0, -.10, .68), 'neck_2': (0, .03, .71), 'neck_3': (0, .13, .69), 'head': (0, .15, .78), 'mouth_upper': (0, .04, .98)}.items(): L[n] = np.array(p, float)
    tip = V[np.argmax(V[:, 2])]; L['mouth_upper_tip'] = tip.copy(); L['mouth_lower'] = L['mouth_upper'] + [0, -.02, 0]; L['mouth_lower_tip'] = tip + [0, -.01, -.02]
    neck, _ = chain_weights(V, [L[n] for n in SPINE] + [L['mouth_upper_tip']], None, .07)
    put(W, neck, SPINE, left); m.V = V / m.mpu; install(m, L, W)

refit_stand(R.stand); refit_fly(R.fly)

# ---------------- poses ----------------
def turns(mesh, E):
    """Bone world matrices (mesh units) from world turns away from the bind; a bone without one turns with its parent."""
    A, out = {}, {}
    for n in R.ORDER:
        p = R.PARENT[n]; A[n] = E.get(n, A[p] if p else np.eye(3))
        pos = mesh.L[n].copy() if p is None else out[p][:3, 3] + A[p] @ (mesh.L[n] - mesh.L[p])
        M = np.eye(4); M[:3, :3] = A[n] @ mesh.Rb[n]; M[:3, 3] = pos; out[n] = M
    return out

def ang(v): return math.atan2(v[2], -v[1])          # a leg part's angle: 0 straight down, + forward

class Legs:
    """One mesh's leg lengths and bind angles (side view)."""
    def __init__(s, m):
        s.m = m; s.p = {}; s.low = {}
        for sd in 'LR':
            K, H, A, T = (m.L[f'{b}_{sd}'] * m.mpu for b in ('UpperLeg', 'AnkleLeg', 'Foot', 'Toes_tip'))
            f = lambda v: math.hypot(v[1], v[2])
            s.p[sd] = (K, f(H - K), f(A - H), ang(H - K), ang(A - H), ang(T - A), f(T - A))
    def clear(s, sd, c):
        """The least ankle height (m) that keeps every vertex of the foot out of the ground at this foot angle (deg)."""
        if sd not in s.low:
            m = s.m; w = (m.Wt * (m.J == IX[f'Foot_{sd}'])).sum(1) > .9; s.low[sd] = (m.V[w] - m.L[f'Foot_{sd}']) * m.mpu
        q = s.low[sd]; a = -(c * D - s.p[sd][5]); return -float((q[:, 1] * math.cos(a) - q[:, 2] * math.sin(a)).min())
    def heel(s, sd, flat, c):
        """How far the ankle comes forward (m) as the heel lifts from flat to c (deg) over toes that stay where they are."""
        s.clear(sd, c); q = s.low[sd]
        def at(c, v=None):
            a = -(c * D - s.p[sd][5]); y = q[:, 1] * math.cos(a) - q[:, 2] * math.sin(a); z = q[:, 1] * math.sin(a) + q[:, 2] * math.cos(a)
            return z[np.argmin(y) if v is None else v], np.argmin(y)
        if c >= flat - .01: return 0.0
        n = max(2, int((flat - c) / 2)); d = 0.0; cs = np.linspace(flat - 1, c, n)     # it rolls over the toes: the touching point moves along them
        for a, b in zip(cs[:-1], cs[1:]): z, v = at(a); d += z - at(b, v)[0]
        return float(d)
STAND, FLY = Legs(R.stand), Legs(R.fly)

def solve(legs, sd, K, ankle, foot):
    """Turns that take the ankle to (z, y) from the hip K with the hock bent back; the foot at its own angle (rad)."""
    _, a, b, ta, tb, tf, _ = legs.p[sd]
    v = np.array([0, ankle[1] - K[1], ankle[0] - K[2]]); d = min(math.hypot(v[1], v[2]), (a + b) * .9985); d = max(d, abs(a - b) * 1.05 + .02)
    th = ang(v); inner = math.acos(max(-1, min(1, (a * a + d * d - b * b) / (2 * a * d))))
    t1 = th - inner; H = np.array([math.sin(t1) * a, -math.cos(t1) * a]); F = np.array([math.sin(th) * d, -math.cos(th) * d])
    t2 = math.atan2(F[0] - H[0], -(F[1] - H[1]))
    return {f'UpperLeg_{sd}': xrot(-(t1 - ta)), f'AnkleLeg_{sd}': xrot(-(t2 - tb)), f'Foot_{sd}': xrot(-(foot - tf))}

NECK_KEYS = ['spine_2', 'spine_3', 'neck_1', 'neck_2', 'neck_3', 'head']
def build(legs, body, neck, hip, feet, extra=None, tail=0.0):
    """body: nose-down pitch (deg); neck: world pitches of the six neck bones (deg); hip: where the hip joints' middle is, (y, z) in metres over the
    ground (feet at y 0): the body pitches about it; feet: side -> (z, y, foot angle in deg) of the ankles, or None to let a leg follow `hang` (tibia, shin, foot)."""
    m = legs.m; E = {'root': np.eye(3), 'hips': xrot(body * D), 'tail_1': xrot((body + tail) * D)}
    for n, a in zip(NECK_KEYS, neck): E[n] = xrot(a * D)
    hips = m.L['hips'] * m.mpu; mid = (legs.p['L'][0] + legs.p['R'][0]) / 2 - hips
    at = np.array([0, hip[0], hip[1]]) - E['hips'] @ (mid * [0, 1, 1])
    for sd in 'LR':
        z, y, c = feet[sd][:3]
        K = at + E['hips'] @ (legs.p[sd][0] - hips)
        if len(feet[sd]) > 3:                                                # a hanging leg: angles, not a target
            _, _, _, ta, tb, tf, _ = legs.p[sd]
            E.update({f'UpperLeg_{sd}': xrot(-(z * D - ta)), f'AnkleLeg_{sd}': xrot(-(y * D - tb)), f'Foot_{sd}': xrot(-(c * D - tf))})
        else: E.update(solve(legs, sd, K, (z, max(y, legs.clear(sd, c))), c * D))
    if extra: E.update(extra)
    out = turns(m, E); shift = at / m.mpu - out['hips'][:3, 3]
    for n in out: out[n][:3, 3] += shift
    return out

# the standing mesh's own rest, over the ground
GROUND = float((R.stand.V * R.stand.mpu)[:, 1].min())
HIP_Y = float(STAND.p['L'][0][1]) - GROUND; HIP_Z = float(STAND.p['L'][0][2] + STAND.p['R'][0][2]) / 2
FLAT = {sd: STAND.p[sd][5] / D for sd in 'LR'}                                # the foot's angle when it lies flat
ANKLE_Y = {sd: float(R.stand.L[f'Foot_{sd}'][1] * R.stand.mpu) - GROUND for sd in 'LR'}
ANKLE_Z = {sd: float(R.stand.L[f'Foot_{sd}'][2] * R.stand.mpu) for sd in 'LR'}
LEG_LEN = STAND.p['L'][1] + STAND.p['L'][2]

# a swing, traced f141-f176: share of the swing, share of the way forward, the ankle's height (leg lengths), the foot's angle
SWING = [(0, 0, .00, 90), (.09, .02, .10, 25), (.26, .10, .24, -5), (.43, .30, .30, 8), (.60, .60, .30, 28), (.77, .83, .21, 63), (.94, .97, .06, 78), (1, 1, 0, 90)]
def swing(u, z0, z1, sd, high=1.0):
    way, h, c = keys(u, SWING)
    c = c * FLAT[sd] / 90 if c > 60 else c
    y = max(ANKLE_Y[sd] + h * LEG_LEN * high, STAND.clear(sd, c) + .04 * sm(u / .2) * sm((1 - u) / .15))      # the toes skim the bottom, never drag
    return z0 + (z1 - z0) * way, y, c

# ---------------- the wade: f126-f226, one stride ----------------
WADE_LEN, STANCE = 3.4, .66            # s (the clip's 4.2 s, a little brisker), the share of the stride a foot is down (f127-f192)
FRONT, BACK = .37, -.47                # m ahead of and behind the hip (the clip: .43 and .60 of a leg, held to what this leg can reach)
WADE_SPEED = (FRONT - BACK) / (STANCE * WADE_LEN)
def wade(t):
    p = (t / WADE_LEN) % 1; feet = {}
    for sd, off in (('L', 0.0), ('R', .5)):
        q = (p + off) % 1
        if q < STANCE:
            roll = sm((q / STANCE - .86) / .14)                              # the heel comes up last, the toes still down
            c = FLAT[sd] - 40 * roll; feet[sd] = (FRONT + (BACK - FRONT) * q / STANCE + STAND.heel(sd, FLAT[sd], c), ANKLE_Y[sd], c)
        else:
            u = (q - STANCE) / (1 - STANCE); z, y, c = swing(u, BACK + STAND.heel(sd, FLAT[sd], FLAT[sd] - 40), FRONT, sd)
            k = 1 - sm(u / .12); feet[sd] = (z, y, c if u > .12 else (FLAT[sd] - 40) * k + c * (1 - k))
    # the head: thrown forward while a foot swings, then held over the water as the body walks under it (f122 back, f147 forward, twice a stride)
    s = math.sin(4 * math.pi * (p - .345)); reach = s + .18 * math.sin(8 * math.pi * (p - .345))
    lean = 9 * reach; bob = .010 * math.cos(4 * math.pi * p)
    neck = [2 + .3 * lean, 3 + .8 * lean, 3 + 1.2 * lean, 1.0 * lean, .6 * lean, 2]
    e = {'neck_3': zrot(1.5 * D * math.sin(2 * math.pi * p)) @ xrot(neck[4] * D)}
    return build(STAND, 2 + .8 * math.sin(4 * math.pi * p), neck, (HIP_Y - .075 + bob, HIP_Z), feet, e, tail=1.5 * math.sin(4 * math.pi * p))

# ---------------- the hunt: f210-f270 with a held coil and a swallow ----------------
HUNT_LEN, STRIKE = 5.4, 2.9
# time, body, hips' drop (m), spine_2 .. head (deg)
HUNT = [(0.0, 0, 0, 0, 0, 0, 0, 0, 0),
        (0.9, 5, .02, 12, 16, 16, 14, 16, 26),       # f216: the head tips to the water
        (1.7, 7, .03, 24, 30, 26, 16, 14, 24),       # it leans out over it, slowly
        (2.35, 9, .05, 26, 34, 18, -8, -6, 34),      # f222: the neck folds into the coil
        (2.68, 9, .05, 24, 32, 14, -14, -10, 38),    # held (PZA's)
        (2.80, 20, .09, 70, 88, 84, 66, 58, 50),    # f228
        (2.90, 30, .13, 104, 124, 124, 108, 90, 56),# f234: the beak is in
        (3.08, 31, .13, 106, 126, 126, 108, 90, 58),
        (3.45, 24, .10, 84, 100, 84, 46, 30, 48),    # f240: drawn back up, the neck folding first
        (3.75, 12, .05, 46, 56, 36, 8, 2, 20),       # f246
        (4.05, 4, .02, 14, 18, 8, -6, -10, -2),      # f252
        (4.25, 0, 0, 0, 0, -4, -14, -26, -44),      # the beak to the sky (PZA's)
        (4.62, 0, 0, 0, 0, -4, -12, -24, -40),
        (5.4, 0, 0, 0, 0, 0, 0, 0, 0)]
def hunt(t):
    k = keys(t, HUNT); w = sm(t / .8) * sm((5.3 - t) / .6)
    scan = 5 * math.sin(2 * math.pi * t / 1.9) * sm((t - .7) / .4) * sm((2.3 - t) / .3)
    shake = 5 * math.sin(2 * math.pi * 6 * (t - 3.0)) * sm((t - 3.0) / .05) * sm((3.35 - t) / .15)
    gulp = 5 * math.sin(2 * math.pi * 3.5 * (t - 4.25)) * sm((t - 4.2) / .1) * sm((4.7 - t) / .15)
    neck = list(k[2:8]); neck[2] += gulp; neck[3] -= gulp
    e = {'neck_3': yrot((scan + shake) * D) @ xrot(neck[4] * D), 'head': yrot((1.4 * scan + shake) * D) @ xrot(neck[5] * D)}
    feet = {sd: (ANKLE_Z[sd], ANKLE_Y[sd], FLAT[sd]) for sd in 'LR'}
    late = keys(t - .09, HUNT)[0]
    return build(STAND, k[0], neck, (HIP_Y - k[1], HIP_Z - .10 * k[0] / 30 * w), feet, e, tail=.6 * (late - k[0]))

# ---------------- wings of the flight mesh ----------------
def wings(k, body):
    """k: how high the upper arm, the forearm and the hand point (deg over level), how far each is swept back (deg)."""
    e = {}
    for sd, sg in (('L', 1), ('R', -1)):
        base = xrot(body * D)
        for bones, el, sw, rest in ((('wing_1',), k[0], k[3], 37), (('wing_2',), k[1], k[4], 42), (('wing_3', 'wing_4', 'wing_5'), k[2], k[5], 0)):
            for n in bones: e[f'{n}_{sd}'] = base @ yrot(sg * sw * D) @ zrot(sg * (el - rest) * D)
    return e

def mix(A, B, w):
    """Two sets of world turns, w of the way from A to B; a missing bone takes its parent's turn first."""
    def full(E):
        F = {}
        for n in R.ORDER: F[n] = E.get(n, F[R.PARENT[n]] if R.PARENT[n] else np.eye(3))
        return F
    A, B = full(A), full(B)
    return {n: mx.q_to_m3(mx.q_slerp(mx.m3_to_q(A[n]), mx.m3_to_q(B[n]), w)) for n in A}

TUCK = np.array([-12, -28, -34, -26, -8, 0.])      # the flight model's neck drawn up like the standing one's, for the swap
FOLD = (0, 5, -15, 65, -30, 88)
FLY_FLAT = 80
AIR_K = (float((R.fly.L['UpperLeg_L'][1]) * R.fly.mpu), float(R.fly.L['UpperLeg_L'][2] * R.fly.mpu))       # the hips in the flight clips' own frame
AIR_BASE = 5.0                          # m: the flap and glide clips are baked this high over their origin (StiltCore reads their lows)

# ---------------- the landing: f0-f84 ----------------
FLY_V, RUN_V = 9.0, .9                  # m/s: the glide's speed, and at touchdown (StiltPreset.FlySpeed, LandRunSpeed)
TOUCH, RUN = 1.45, 1.10                 # s: the feet touch (f28); then it runs out to a stop (StiltPreset.LandTouch, LandRun)
LAND_SWAP, LAND_LEN = 3.2, 3.6          # s: the standing mesh takes over (f70); the end
def land_travel(t):
    """How far the bird has come (m), the same law as StiltCore.LandTravel."""
    a = min(max(t, 0), TOUCH); d = FLY_V * a - (FLY_V - RUN_V) * a * a / (2 * TOUCH)
    g = min(max(t - TOUCH, 0), RUN); return d + RUN_V * g - RUN_V * g * g / (2 * RUN)
def fr(f): return TOUCH + (f - 28) / 24
LAND_WING = [(0, 37, 42, 0, 0, 0, 0), (fr(0), 40, 45, 30, 10, 10, 20), (fr(4), 5, 0, 10, 0, 0, 0), (fr(8), -20, -25, -35, -10, -10, -5), (fr(12), -30, -35, -50, -20, -15, -5),
             (fr(16), 25, 5, -40, 10, -5, 10), (fr(20), 55, 35, 0, 25, 10, 50), (fr(24), 50, 50, 35, 25, 30, 45), (fr(28), 45, 48, 40, 20, 25, 35), (fr(32), 38, 40, 40, 15, 20, 25),
             (fr(36), 5, 10, 30, 10, 5, 10), (fr(40), 8, -5, -22, -5, -10, -10), (fr(44), 35, 15, -32, 10, 0, 10), (fr(50), 55, 40, 0, 30, 10, 60), (fr(56), 50, 45, 10, 35, 15, 75),
             (fr(62), 30, 25, 0, 50, 0, 85), (LAND_SWAP,) + FOLD]
LAND_BODY = [(0, 0), (fr(0), -25), (fr(4), -10), (fr(8), 4), (fr(12), 4), (fr(16), -15), (fr(20), -28), (fr(24), -30), (fr(28), -32), (fr(32), -42), (fr(36), -45), (fr(40), -36), (fr(44), -32), (fr(56), -35), (fr(70), -40)]
LAND_HIP = [(0, AIR_BASE + AIR_K[0], AIR_K[1]), (.12, AIR_BASE + AIR_K[0] - .16, AIR_K[1]), (.45, 3.75, -.25), (.75, 2.35, -.18), (1.02, 1.55, -.1), (1.28, 1.12, -.02), (TOUCH, .93, HIP_Z), (1.68, HIP_Y - .13, HIP_Z), (2.1, HIP_Y - .06, HIP_Z), (2.6, HIP_Y - .04, HIP_Z), (3.5, HIP_Y, HIP_Z)]
def land(t):
    """-> (mesh, pose), in the frame of the moving bird."""
    here = land_travel(t); stop = land_travel(LAND_LEN); y, z = keys(t, LAND_HIP); body = float(keys(t, LAND_BODY)[0])
    legs = STAND if t >= LAND_SWAP else FLY; flat = FLAT if legs is STAND else {'L': FLY_FLAT, 'R': FLY_FLAT}
    if t < TOUCH:
        _, _, _, ta, tb, tf, _ = FLY.p['L']
        hang = [(0, ta / D, tb / D, tf / D), (fr(0), -28, -38, -25), (fr(4), -22, -36, -35), (fr(8), -8, -8, -20), (fr(12), -4, 14, 0), (fr(16), -40, 36, 15), (fr(20), -28, 45, 50), (fr(24), -10, 46, 68), (TOUCH, -9, 40, 80)]
        feet = {'L': (*keys(t - .02, hang), 1), 'R': (*keys(t + .02 * sm(t / .2), hang), 1)}
    else:
        spot = {'L': land_travel(TOUCH) + touch['L'], 'R': land_travel(TOUCH) + touch['R']}; feet = {}
        for sd, t0, t1 in (('L', 1.66, 2.12), ('R', 2.80, 3.45)):
            goal = stop + ANKLE_Z[sd]; u = (t - t0) / (t1 - t0)
            if u <= 0: zf, yf, c = spot[sd], 0, flat[sd] - 0 * u
            elif u >= 1: zf, yf, c = goal, 0, flat[sd]
            else:
                zf, yf, c = swing(u, spot[sd], goal, sd, .8); k = 1 - sm(u / .12); c = flat[sd] * k + c * (1 - k) if u < .12 else min(c, flat[sd])
            feet[sd] = (zf - here, yf, c)
    if legs is STAND:
        k = 1 - sm((t - LAND_SWAP) / (LAND_LEN - LAND_SWAP))
        return R.stand, build(STAND, 0, [3 * k] * 5 + [4 * k], (y, z), feet)
    n = sm(t / .3); neck = np.array([.6 * body, .3 * body, 6 * n, 4 * n, 0, 4 * n]) + TUCK * sm((t - 2.3) / (LAND_SWAP - 2.3))
    return R.fly, build(FLY, body, neck, (y, z), feet, wings(keys(t, LAND_WING), body), tail=-.35 * body * n)
touch = {'L': 0.0, 'R': 0.0}
def _touchdown():
    """Where the ankles are, ahead of the bird, the moment they touch: the feet stay there while it runs out."""
    global touch
    _, p = land(TOUCH - 1e-6); touch = {sd: float(p[f'Foot_{sd}'][2, 3] * R.fly.mpu) for sd in 'LR'}
_touchdown()

# ---------------- the running start: f289-f359, then PZA's lift-off into the flap clip ----------------
OFF_LEN, OFF_SWAP, LIFT = 2.3, .25, 1.40
OFF_V = 5.4                             # m/s at the end: 60% of the flight speed, gathered evenly (StiltCore.TakeOffStep)
def off_travel(t): return OFF_V * t * t / (2 * OFF_LEN)
OFF_WING = [(OFF_SWAP,) + FOLD, (.42, 35, 30, 0, 50, 0, 80), (.58, 70, 60, 50, 20, 20, 30), (.68, 62, 60, 60, 10, 10, 10), (.82, 5, 5, 20, -5, 0, 0), (.95, -8, -18, -5, -20, -10, 0),
            (1.08, 35, 10, -35, 10, 0, 15), (1.20, 65, 50, 0, 25, 10, 50), (1.32, 72, 65, 50, 10, 15, 20), (1.46, 20, 20, 40, 0, 0, 0), (1.60, -25, -35, -30, -20, -10, 0),
            (1.75, 30, 5, -50, 10, 0, 15), (1.88, 70, 60, 45, 15, 10, 20), (2.00, 10, 10, 25, 0, 0, 0), (2.10, -35, -40, -40, -15, -10, 0), (2.20, 40, 15, -30, 5, 0, 10), (2.30, 80, 80, 60, 0, 0, 0)]
OFF_BODY = [(0, -40), (.25, -31), (.6, -24), (1.0, -20), (1.35, -27), (1.8, -15), (2.3, 0)]
OFF_HIP = [(0, HIP_Y, HIP_Z), (.22, HIP_Y - .12, HIP_Z), (.8, HIP_Y - .09, HIP_Z), (1.22, HIP_Y - .10, HIP_Z), (LIFT, HIP_Y + .05, HIP_Z)]
STEPS = {'R': [(None, None, 0.0), (.12, .45, off_travel(.45) + .35), (.88, 1.12, off_travel(1.12) + .33)],
         'L': [(None, None, 0.0), (.45, .80, off_travel(.80) + .35), (1.12, 1.50, off_travel(1.50) + .30)]}
FLAP0 = None
def takeoff(t):
    global FLAP0
    here = off_travel(t); legs = STAND if t < OFF_SWAP else FLY; flat = FLAT if legs is STAND else {'L': FLY_FLAT, 'R': FLY_FLAT}
    if t <= LIFT: y, z = keys(t, OFF_HIP)
    else: q = t - LIFT; y = HIP_Y + .05 + .9 * q + .8 * q * q; z = HIP_Z + (AIR_K[1] - HIP_Z) * sm(q / (OFF_LEN - LIFT))
    feet, trail = {}, {}
    for sd in 'LR':
        at = ANKLE_Z[sd]; yf, c = 0, flat[sd]; now = min(t, LIFT if sd == 'R' else 1.32)
        for t0, t1, goal in STEPS[sd][1:]:
            if now >= t1: at = goal
            elif now > t0:
                u = (now - t0) / (t1 - t0); at, yf, c = swing(u, at + legs.heel(sd, flat[sd], flat[sd] - 40), goal, sd, .9); k = 1 - sm(u / .12); c = (flat[sd] - 40) * k + c * (1 - k) if u < .12 else min(c, flat[sd]); break
            else:
                k = sm((now - t0 + .10) / .10); c = flat[sd] - 40 * k; at += legs.heel(sd, flat[sd], c); break      # the heel comes up before the foot goes
        else:
            if sd == 'R': c = flat[sd] - 60 * sm((now - LIFT + .14) / .14); at += legs.heel(sd, flat[sd], c)
        feet[sd] = (at - off_travel(now), yf if t <= LIFT else max(yf, legs.clear(sd, c)) + y - (HIP_Y + .05), c); trail[sd] = sm((t - now) / .45)
    body = float(keys(t, OFF_BODY)[0]); lean = sm(t / .3) * (1 - sm((t - LIFT) / .7))
    if legs is STAND: return R.stand, build(STAND, body + 40, [14 * lean, 22 * lean, 26 * lean, 14 * lean, 6 * lean, -2 * lean], (y, z), feet)
    neck = np.array([.6 * body + 8 * lean, .3 * body + 16 * lean, 22 * lean, 12 * lean, 4 * lean, 0]) + TUCK * .8 * (1 - sm((t - OFF_SWAP) / .35))
    ex = wings(keys(t, OFF_WING), body)
    pose = build(FLY, body, neck, (y, z), feet, ex, tail=-.35 * body)
    w = sm((t - 2.0) / (OFF_LEN - 2.0))
    if w > 0 or max(trail.values()) > 0:
        E = {n: pose[n][:3, :3] @ R.fly.Rb[n].T for n in pose}
        for sd in 'LR':
            for n in ('UpperLeg', 'LowerLeg', 'AnkleLeg', 'Foot', 'Toes', 'Toes_tip'):
                k = f'{n}_{sd}'; E[k] = mx.q_to_m3(mx.q_slerp(mx.m3_to_q(E[k]), mx.m3_to_q(xrot(body * D)), trail[sd]))
        if w > 0:
            if FLAP0 is None: rw = R.world_rots(R.bird_world(R.clip('flap')[0], 0)); FLAP0 = {n: rw[n] @ R.fly.Rb[n].T for n in rw}
            E = mix(E, FLAP0, w)
        pose = place(turns(R.fly, E), y, z)
    return R.fly, pose

def place(p, y, z):
    """The flight mesh with the middle of its hip joints at (y, z)."""
    mid = (p['UpperLeg_L'][:3, 3] + p['UpperLeg_R'][:3, 3]) / 2; d = np.array([0, y / R.fly.mpu - mid[1], z / R.fly.mpu - mid[2]])
    for n in p: p[n][:3, 3] += d
    return p
def flight(nd, t):
    """A flight clip of the bird's on the refitted mesh, its hips held at AIR_BASE (the body's own rise and fall kept)."""
    W = R.bird_world(nd, t); p = R.fly.pose(W); k = (R.STAND_M / R.fly.mpu) / R.BIRD_H
    dy = (W[R.HIPS][1, 3] - R.GW[R.HIPS][1, 3]) * k * R.fly.mpu
    return place(p, AIR_BASE + AIR_K[0] + dy, AIR_K[1])

IDLE_LEN = 4.0
def rest(t):
    """The idle: two breaths, a slow look to one side, then to the other; at 0 and at half its length it is the plain stance."""
    a = math.sin(2 * math.pi * t / IDLE_LEN); look = a * abs(a); br = math.sin(math.pi * 2 * t / (IDLE_LEN / 2)); br = br * abs(br)
    feet = {sd: (ANKLE_Z[sd], ANKLE_Y[sd], FLAT[sd]) for sd in 'LR'}
    e = {'neck_2': yrot(.35 * look * 16 * D) @ xrot(-.6 * br * D), 'neck_3': yrot(.7 * look * 16 * D) @ xrot(-.9 * br * D),
         'head': yrot(look * 16 * D) @ xrot(1.2 * br * D)}
    return build(STAND, -.7 * br, [-.7 * br, -.5 * br, 0, 0, 0, 0], (HIP_Y + .004 * (br - abs(br)), HIP_Z), feet, e, tail=1.2 * br)
