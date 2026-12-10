# PZA's Wildlife for Meitou: bakes the Frogillo (the Swamp frog, Mire colours) on Mesh2Motion's fox rig (CC0 1.0, https://mesh2motion.org).
# Author: PZA. Licence: GPLv3 or later.
#   python bake_frogillo.py <mesh2motion-app static/assets/fox folder> <out dir> [--model source/frogillo_mire.glb] [--motionlab <folder>]
#                           [--gifs <dir>]
# The model is PZA's (Meshy, from PZA's concept sheet; recoloured to the Mire variant and cut to 4,000 faces by model/mire_recolour.py and
# model/reduce_bake.py). The recipe (the Mire Stilt's): a landmark on the mesh for every fox bone, weights by the limb a vertex is on
# (nearest bone chain), blended over the mesh's edges, bound against the fox's SIT pose (hind legs folded, chest up on straight front legs:
# the Frogillo's own rest). A clip is the fox's world rotations as deltas from that sit, plus PZA's own pose layers:
#   idle  the sit, breathing, a slow look to each side, the jaw working (2.4 s loop)
#   hop   the fox jump's spring (0.25-0.55 s) out of and back into the sit
#   leap  the fox jump from its crouch through its stretch (held: its own dive curls the spine into a flip), the body tipped level, arms
#         reaching forward, legs trailing (the concept sheet's mid-leap)
#   swim  the sit tipped belly-down and level, arms folded back, both hind legs pushing together (user 2026-11-27: the first swim "looks
#         scary")
# Every clip is IN PLACE: the mod's FrogCore moves the frog (the hop's and leap's arcs, the leap's pitch, the dive). Units: 1 = 10 cm, the
# Frogillo sits SIT_UNITS tall at scale 1, nose to +z, centred on x / z, the sit's lowest point at y = 0.
# Writes <out>/frogillo.pzaf (FroxAsset's layout, magic "PZAFROG1": deflate( int vertices, int indices, float length, 3 floats (unused
# speeds), uv floats, uint32 indices, int clips; per clip: byte name length, name, float seconds, int frames, frames x vertices x (3 halfs
# position, 3 sbytes normal) )) and <out>/textures/mire.png (512 px, alpha = gloss: the skin matte, the eyes wet).
import argparse, math, os, struct, sys, tempfile, zlib
import numpy as np

SIT_UNITS = 3.0                 # 30 cm sitting at scale 1 (the brief: 0.35 m; the mod scales 0.9 to 1.3)
SKIN_GLOSS, EYE_GLOSS = 51, 230 # FrogSkin's: Meitou's debris light reads the diffuse alpha as gloss
EYES = [(0.25, 0.70), (-0.25, 0.70)]   # the eye slits under the brows (model x, y)
TEX_PX = 512
SMOOTH_PASSES = 4
CLIPS = [('idle', 2.4, 24), ('hop', 0.6, 12), ('leap', 1.0, 20), ('swim', 1.1, 12)]   # name, seconds, frames (FrogClip order)

# landmarks (model units: the model is 1.79 tall, front +z, the fox's _l side at +x)
LANDMARKS = {'root': [0, -0.87, -0.2], 'hips': [0, -0.30, -0.45], 'spine_1': [0, -0.10, -0.45], 'spine_2': [0, 0.10, -0.42],
             'spine_3': [0, 0.30, -0.35], 'spine_4': [0, 0.45, -0.22], 'spine_5': [0, 0.55, -0.05], 'head': [0, 0.60, 0.12],
             'nose': [0, 0.65, 0.45], 'head_tip': [0, 0.60, 0.80], 'mouth': [0, 0.40, 0.20], 'mouth_tip': [0, 0.30, 0.75],
             'chest': [0, 0.15, -0.05], 'chest_tip': [0, -0.05, 0.10], 'stomach': [0, -0.15, -0.20], 'stomach_tip': [0, -0.35, -0.10]}
LIMBS = [('front_leg_shoulder', [0.30, 0.42, -0.30]), ('front_leg_upper', [0.58, 0.38, 0.0]), ('front_leg_lower', [0.82, -0.12, 0.10]),
         ('front_leg_ankle', [0.76, -0.60, 0.45]), ('front_leg_foot', [0.74, -0.78, 0.50]), ('front_leg_tip', [0.74, -0.84, 0.64]),
         # a frog's hind leg: the thigh forward to the knee beside the belly, the shin back to the heel, the foot forward again
         ('back_leg_pelvis', [0.12, -0.25, -0.45]), ('back_leg_upper', [0.28, -0.28, -0.50]), ('back_leg_lower', [0.58, -0.42, -0.20]),
         ('back_leg_ankle', [0.45, -0.55, -0.65]), ('back_leg_foot', [0.45, -0.82, -0.52]), ('back_leg_toe', [0.50, -0.86, -0.30]),
         ('back_leg_tip', [0.55, -0.87, -0.12])]
ARM_REACH, LEAP_HOLD, LEAP_LEVEL = 1.75, 0.72, 1.15
THIGH_SWING, KNEE_OPEN, ANKLE_OPEN = 0.2, 1.2, 0.8
BELLY = ['chest', 'chest_tip', 'stomach', 'stomach_tip']   # the fox's belly sags in its jump: the Frogillo's keeps its shape
SWIM_PITCH, SWIM_HEAD, SWIM_ARM, SWIM_ELBOW, SWIM_KICK = 1.0, -0.6, 0.9, 0.6, 1.1


def _m3_to_wxyz(R):
    tr = R[0, 0] + R[1, 1] + R[2, 2]
    if tr > 0:
        S = math.sqrt(tr + 1.0) * 2; return np.array([0.25 * S, (R[2, 1] - R[1, 2]) / S, (R[0, 2] - R[2, 0]) / S, (R[1, 0] - R[0, 1]) / S])
    if R[0, 0] > R[1, 1] and R[0, 0] > R[2, 2]:
        S = math.sqrt(1.0 + R[0, 0] - R[1, 1] - R[2, 2]) * 2; return np.array([(R[2, 1] - R[1, 2]) / S, 0.25 * S, (R[0, 1] + R[1, 0]) / S, (R[0, 2] + R[2, 0]) / S])
    if R[1, 1] > R[2, 2]:
        S = math.sqrt(1.0 + R[1, 1] - R[0, 0] - R[2, 2]) * 2; return np.array([(R[0, 2] - R[2, 0]) / S, (R[0, 1] + R[1, 0]) / S, 0.25 * S, (R[1, 2] + R[2, 1]) / S])
    S = math.sqrt(1.0 + R[2, 2] - R[0, 0] - R[1, 1]) * 2; return np.array([(R[1, 0] - R[0, 1]) / S, (R[0, 2] + R[2, 0]) / S, (R[1, 2] + R[2, 1]) / S, 0.25 * S])


def _qmul(a, b):
    aw, ax, ay, az = a[:, 0], a[:, 1], a[:, 2], a[:, 3]; bw, bx, by, bz = b[:, 0], b[:, 1], b[:, 2], b[:, 3]
    return np.c_[aw * bw - ax * bx - ay * by - az * bz, aw * bx + ax * bw + ay * bz - az * by,
                 aw * by - ax * bz + ay * bw + az * bx, aw * bz + ax * by - ay * bx + az * bw]


def _qconj(q): return q * np.array([1, -1, -1, -1])


def _qrot(q, v):
    return _qmul(_qmul(q, np.c_[np.zeros(len(v)), v]), _qconj(q))[:, 1:]


def sm(x):
    x = min(1.0, max(0.0, x)); return x * x * (3 - 2 * x)


class Frogillo:
    """The rigged model: weights, bind, pose and skin (positions in game units)."""

    def __init__(self, gltf, bake, mx, model_path, fox_glb, clip_path):
        self.gltf, self.bake, self.mx, self.clip_path = gltf, bake, mx, clip_path
        self.bk = gltf.load_glb(fox_glb).skeleton
        self.names = self.bk.names
        self.parent = {n: (self.names[p] if p >= 0 else None) for n, p in zip(self.names, self.bk.parents)}
        L = dict(LANDMARKS)
        for s, k in (('l', 1), ('r', -1)):
            for n, p in LIMBS: L[f'{n}_{s}'] = [k * p[0], p[1], p[2]]
        L = {n: np.array(v, float) for n, v in L.items()}
        P0 = {n: self.bk.world_rest()[self.bk.index(n)][:3, 3] for n in self.names}
        for n in self.names:                       # tail and ears: tiny, inside the rump / skull, never weighted
            if n not in L: L[n] = L[self.parent[n]] + (P0[n] - P0[self.parent[n]]) * 0.02
        self.L = L
        self.unweighted = {n for n in self.names if n.startswith(('tail', 'ear')) or n == 'root'}
        self.kids = {}
        for n in self.names:
            if self.parent[n]: self.kids.setdefault(self.parent[n], []).append(n)
        self._clips = {}
        self.SW = self.fox_world('sit', 1.0)
        self.m = gltf.load_glb(model_path)
        self.V = self.m.verts.astype(float)
        self.upm = SIT_UNITS / float(self.V[:, 1].max() - self.V[:, 1].min())    # game units per model unit
        self._weights()

    # ---- the fox's clips
    def clip(self, name):
        if name not in self._clips:
            c = self.gltf.read_clips(self.clip_path(name)); nd = next(iter(c.values()))
            self._clips[name] = (nd, max(float(ch['times'][-1]) for ch in nd.values() if 'times' in ch))
        return self._clips[name]

    def fox_world(self, name, t):
        nd, ln = self.clip(name); return self.bk.world(self.bake.sample_read_clip(self.bk, nd, min(max(t, 0.0), ln)))

    # ---- weights
    def segment(self, n):
        a = self.L[n]; c = [k for k in self.kids.get(n, []) if k not in self.unweighted]
        return a, (self.L[c[0]] if c else a + (a - self.L[self.parent[n]]) * 0.3)

    def region(self, v):
        """The limb a vertex is on: the hind feet by place (they lie beside the fists), the middle and the head by place, the rest by the
        nearest bone chain of its side."""
        x, y, z = v; sd = 'l' if x >= 0 else 'r'; ax = abs(x)
        if y < -0.68 and z < 0.22 and ax < 0.85: return 'leg_' + sd
        if ax < 0.18 or (y > 0.45 and z > 0.15): return 'body'
        def dist(g):
            best = 9.0
            for a_, b_ in self._segs[g]:
                ab = b_ - a_; t = np.clip(np.dot(v - a_, ab) / max(np.dot(ab, ab), 1e-12), 0, 1)
                best = min(best, float(np.linalg.norm(v - (a_ + t * ab))))
            return best
        return min(('arm_' + sd, 'leg_' + sd, 'body'), key=dist)

    def _weights(self):
        self._segs = {'body': [self.segment(n) for n in ('hips', 'spine_1', 'spine_2', 'spine_3', 'spine_4', 'spine_5', 'head', 'nose', 'mouth', 'chest', 'stomach')]}
        for sd in 'lr':
            self._segs['arm_' + sd] = [self.segment(f'front_leg_{n}_{sd}') for n in ('upper', 'lower', 'ankle', 'foot')]
            self._segs['leg_' + sd] = [self.segment(f'back_leg_{n}_{sd}') for n in ('upper', 'lower', 'ankle', 'foot', 'toe')]
        bones = [n for n in self.names if n not in self.unweighted]
        group = lambda n: ('arm_' + n[-1]) if n.startswith('front_leg') else ('leg_' + n[-1]) if n.startswith('back_leg') else 'body'
        groups = np.array([group(n) for n in bones]); bones_a = np.array(bones)
        attach = {'arm_l': ['spine_3', 'spine_4'], 'arm_r': ['spine_3', 'spine_4'], 'leg_l': ['hips', 'spine_1'], 'leg_r': ['hips', 'spine_1']}
        idx = {n: i for i, n in enumerate(self.names)}
        A = np.array([self.segment(n)[0] for n in bones]); B = np.array([self.segment(n)[1] for n in bones])
        AB = B - A; den = np.maximum((AB * AB).sum(1), 1e-12)
        nv, nb = len(self.V), len(self.names)
        W = np.zeros((nv, nb)); self.regions = []
        for vi, v in enumerate(self.V):
            t = np.clip(((v - A) * AB).sum(1) / den, 0, 1)
            d = np.linalg.norm(v - (A + t[:, None] * AB), axis=1)
            g = self.region(v); self.regions.append(g)
            dd = np.where((groups == g) | np.isin(bones_a, attach.get(g, [])), d, np.inf); o = np.argsort(dd)[:3]
            w = 1 / (dd[o] ** 4 + 1e-9); w /= w.sum()
            for k in range(3): W[vi, idx[bones[o[k]]]] += w[k]
        # the forearm rests on the thigh and the model fuses the two there: the triangles joining an arm to a leg are dropped, or they
        # stretch into a web whenever the limbs part
        T = self.m.tris
        keep = [i for i, t in enumerate(T) if not (any(self.regions[v].startswith('arm') for v in t) and any(self.regions[v].startswith('leg') for v in t))]
        self.dropped = len(T) - len(keep); self.m.tris = T[keep]
        # the seams blended over the mesh's own edges (UV-seam copies of a vertex joined), then the three largest kept
        T = self.m.tris; E = np.r_[T[:, [0, 1]], T[:, [1, 2]], T[:, [2, 0]]]; E = np.r_[E, E[:, ::-1]]
        key = {tuple(np.round(v, 5)): i for i, v in enumerate(self.V)}
        same = np.array([key[tuple(np.round(v, 5))] for v in self.V])
        deg = np.bincount(E[:, 0], minlength=nv).astype(float)
        for _ in range(SMOOTH_PASSES):
            acc = np.zeros_like(W); np.add.at(acc, E[:, 0], W[E[:, 1]])
            W = 0.5 * W + 0.5 * acc / np.maximum(deg, 1)[:, None]
            tot = np.zeros_like(W); np.add.at(tot, same, W); cnt = np.bincount(same, minlength=nv)
            W = tot[same] / cnt[same][:, None]
        o = np.argsort(-W, axis=1)[:, :3]
        self.J = o; w = np.take_along_axis(W, o, 1); self.Wt = w / np.maximum(w.sum(1, keepdims=True), 1e-9)
        self.Rb = {n: self.rot(self.SW[self.bk.index(n)]) for n in self.names}
        self.bind_inv = []
        for n in self.names:
            M = np.eye(4); M[:3, :3] = self.Rb[n]; M[:3, 3] = self.L[n]; self.bind_inv.append(np.linalg.inv(M))

    # ---- posing
    @staticmethod
    def rot(M): R = M[:3, :3]; return R / np.linalg.norm(R, axis=0)

    def xrot(self, a): return self.mx.q_to_m3(self.mx.q_axis_angle(np.array([1.0, 0, 0]), a))
    def yrot(self, a): return self.mx.q_to_m3(self.mx.q_axis_angle(np.array([0, 1.0, 0]), a))

    def pose(self, W, extra=None, root_shift=None):
        extra = extra or {}; acc, out = {}, {}
        for n in self.names:                       # glTF order: parents first
            p = self.parent[n]
            E = (acc[p] if p else np.eye(3)) @ extra.get(n, np.eye(3)); acc[n] = E
            pos = self.L[n].copy() if p is None else out[p][:3, 3] + out[p][:3, :3] @ self.Rb[p].T @ (self.L[n] - self.L[p])
            M = np.eye(4); M[:3, :3] = E @ self.rot(W[self.bk.index(n)]); M[:3, 3] = pos; out[n] = M
        if root_shift is not None:
            for n in out: out[n][:3, 3] += root_shift
        return out

    def skin(self, posed):
        """Dual-quaternion skinning (the bake is offline, so the game never skins): a joint turned far (the hind legs go from folded to
        trailing in the leap) keeps its volume, where linear blending pinched the groin and left the belly looking hollow (user
        2026-11-27)."""
        S = np.array([posed[n] @ self.bind_inv[i] for i, n in enumerate(self.names)])
        R = S[:, :3, :3]; t = S[:, :3, 3]
        # rotation matrices to quaternions (w, x, y, z)
        q = np.zeros((len(S), 4))
        for i in range(len(S)):
            q[i] = _m3_to_wxyz(R[i])
        # the dual part: 0.5 * (0, t) * q
        d = 0.5 * _qmul(np.c_[np.zeros(len(t)), t], q)
        hp = self.V
        Q = np.zeros((len(hp), 4)); D = np.zeros((len(hp), 4))
        q0 = q[self.J[:, 0]]
        for k in range(3):
            qk, dk = q[self.J[:, k]], d[self.J[:, k]]
            sgn = np.sign((qk * q0).sum(1)); sgn[sgn == 0] = 1          # the shorter way round
            w = self.Wt[:, k:k + 1] * sgn[:, None]
            Q += w * qk; D += w * dk
        n = np.linalg.norm(Q, axis=1, keepdims=True); Q /= n; D /= n
        P = _qrot(Q, hp) + 2 * _qmul(D, _qconj(Q))[:, 1:]
        N = _qrot(Q, self.m.normals)
        return P * self.upm, N / np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)

    def blend(self, Wa, Wb, u):
        mx = self.mx; out = []
        for i in range(len(self.names)):
            M = np.eye(4); M[:3, :3] = mx.q_to_m3(mx.q_slerp(mx.m3_to_q(self.rot(Wa[i])), mx.m3_to_q(self.rot(Wb[i])), u))
            M[:3, 3] = Wa[i][:3, 3] * (1 - u) + Wb[i][:3, 3] * u; out.append(M)
        return np.array(out)

    def keep_to_hips(self, W, bones):
        """W with these bones' world rotations set to the sit's, carried along by W's hips (they keep the sit's angle to the body)."""
        W = W.copy(); h = self.bk.index('hips')
        carry = self.rot(W[h]) @ self.rot(self.SW[h]).T
        for n in bones:
            i = self.bk.index(n); W[i] = W[i].copy(); W[i][:3, :3] = carry @ self.rot(self.SW[i])
        return W

    def about_hips(self, R):
        h = self.L['hips'] - self.L['root']; return h - R @ h

    def ground(self, posed):
        """The model-unit lift that puts this pose's lowest point where the sit's is (the ground)."""
        if not hasattr(self, '_sit_low'): self._sit_low = float(self.skin(self.pose(self.SW))[0][:, 1].min())
        return (self._sit_low - float(self.skin(posed)[0][:, 1].min())) / self.upm

    # ---- the clips, in place (FrogCore moves the frog)
    def idle(self, t, seconds):
        b = math.sin(2 * math.pi * t / 1.2); look = 0.35 * math.sin(2 * math.pi * t / seconds)
        e = {'spine_2': self.xrot(0.02 * b), 'spine_5': self.yrot(0.5 * look), 'head': self.yrot(0.5 * look) @ self.xrot(-0.03 * b),
             'mouth': self.xrot(0.04 * max(0, math.sin(2 * math.pi * t / 0.6)))}
        return self.pose(self.SW, e)

    def hop(self, u):
        W = self.blend(self.SW, self.fox_world('jump', 0.25 + 0.3 * u), math.sin(math.pi * u))
        return self.pose(W, root_shift=np.array([0, self.ground(self.pose(W)), 0]))

    def leap(self, u):
        t = 0.30 + 1.0 * u                                     # the fox's crouch (0.30-0.45 s) and flight (0.45-1.30 s)
        W = self.fox_world('jump', min(t, LEAP_HOLD))
        if t < 0.45: W = self.blend(self.SW, W, sm((t - 0.30) / 0.15))
        R = self.xrot(LEAP_LEVEL * sm((t - 0.42) / 0.2))
        reach = sm((t - 0.45) / 0.15) * (1 - 0.6 * sm((t - 1.05) / 0.25))
        # the thighs keep the sit's angle to the hips (the fox's legs swing ~180 degrees from the frog's forward thigh to trailing, which
        # dragged the belly skin through itself: user 2026-11-27 "his stomach looks empty"); only a THIGH_SWING back, the knee and ankle
        # opening out so the shins and feet trail (the sheet's long mid-leap line)
        W = self.keep_to_hips(W, [f'back_leg_{n}_{sd}' for sd in 'lr' for n in ('pelvis', 'upper', 'lower', 'ankle', 'foot', 'toe', 'tip')] + BELLY)
        e = {'root': R}
        for sd in 'lr':
            e[f'front_leg_upper_{sd}'] = self.xrot(-ARM_REACH * reach); e[f'front_leg_lower_{sd}'] = self.xrot(-0.5 * reach)
            e[f'back_leg_upper_{sd}'] = self.xrot(THIGH_SWING * reach); e[f'back_leg_lower_{sd}'] = self.xrot(KNEE_OPEN * reach)
            e[f'back_leg_ankle_{sd}'] = self.xrot(ANKLE_OPEN * reach)
        shift = self.about_hips(R)
        if t <= 0.45: self._leap_ground = self.ground(self.pose(W, e, root_shift=shift))
        return self.pose(W, e, root_shift=shift + np.array([0, self._leap_ground, 0]))

    def swim(self, u):
        push = sm(u / 0.3) if u < 0.3 else 1 - sm((u - 0.3) / 0.7)
        R = self.xrot(SWIM_PITCH)
        e = {'root': R, 'spine_5': self.xrot(SWIM_HEAD * 0.5), 'head': self.xrot(SWIM_HEAD * 0.5)}
        for sd in 'lr':
            e[f'front_leg_upper_{sd}'] = self.xrot(SWIM_ARM); e[f'front_leg_lower_{sd}'] = self.xrot(SWIM_ELBOW)
            e[f'back_leg_upper_{sd}'] = self.xrot(SWIM_KICK * push); e[f'back_leg_lower_{sd}'] = self.xrot(-0.9 * SWIM_KICK * push)
            e[f'back_leg_ankle_{sd}'] = self.xrot(0.6 * SWIM_KICK * push)
        return self.pose(self.SW, e, root_shift=self.about_hips(R))

    def frames(self, name, seconds, count):
        out = []
        for f in range(count):
            u = f / count if name in ('idle', 'swim') else f / (count - 1)     # loops leave out the end frame (it is the first)
            posed = self.idle(u * seconds, seconds) if name == 'idle' else getattr(self, name)(u)
            out.append(self.skin(posed))
        return out


def gloss_texture(rig, image):
    """The model's colours at TEX_PX with the gloss in the alpha: the skin SKIN_GLOSS, the eyes (EYES, in texture space through the mesh's
    triangles) EYE_GLOSS."""
    from PIL import Image
    img = Image.fromarray((np.clip(image, 0, 1) * 255).astype(np.uint8)).convert('RGB').resize((TEX_PX, TEX_PX), Image.LANCZOS)
    V, T, UV = rig.V, rig.m.tris, rig.m.uvs
    lat = np.array([(i / 6, j / 6, 1 - (i + j) / 6) for i in range(7) for j in range(7 - i)])
    P = np.einsum('sk,tkc->tsc', lat, V[T]).reshape(-1, 3); U = np.einsum('sk,tkc->tsc', lat, UV[T]).reshape(-1, 2)
    Nf = np.cross(V[T][:, 1] - V[T][:, 0], V[T][:, 2] - V[T][:, 0]); Nf = np.repeat(Nf / np.maximum(np.linalg.norm(Nf, axis=1, keepdims=True), 1e-12), len(lat), 0)
    eye = np.zeros(len(P), bool)
    for ex, ey in EYES:
        near = (np.abs(P[:, 0] - ex) < 0.07) & (np.abs(P[:, 1] - ey) < 0.045) & (Nf[:, 2] > 0.2)
        if near.any(): eye |= near & (P[:, 2] > P[near, 2].max() - 0.08)
    alpha = np.full((TEX_PX, TEX_PX), SKIN_GLOSS, np.uint8)
    px = np.clip((U[eye, 0] % 1) * TEX_PX, 0, TEX_PX - 1).astype(int); py = np.clip((U[eye, 1] % 1) * TEX_PX, 0, TEX_PX - 1).astype(int)
    alpha[py, px] = EYE_GLOSS
    rgba = np.dstack([np.asarray(img), alpha])
    return Image.fromarray(rgba, 'RGBA'), int(eye.sum())


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    ap = argparse.ArgumentParser()
    ap.add_argument('fox'); ap.add_argument('out')
    ap.add_argument('--model', default=os.path.join(here, 'source', 'frogillo_mire.glb'))
    ap.add_argument('--motionlab', default=os.path.join(here, '..', '..', '..', '..', 'PZAKenshiMotionLab'))
    ap.add_argument('--gifs', default=None)
    a = ap.parse_args()
    sys.path.insert(0, os.path.abspath(a.motionlab)); sys.path.insert(0, os.path.join(here, '..', 'birds'))
    from motionlab import gltf, bake, mathx as mx
    import meshopt_decode
    tmp = tempfile.mkdtemp(prefix='pza_frogillo_')
    def plain(p):
        q = os.path.join(tmp, os.path.basename(p))
        if not os.path.exists(q): meshopt_decode.main(p, q)
        return q
    rig = Frogillo(gltf, bake, mx, a.model, plain(os.path.join(a.fox, 'model.glb')), lambda n: plain(os.path.join(a.fox, 'animations', n + '.glb')))

    baked = {name: (seconds, rig.frames(name, seconds, count)) for name, seconds, count in CLIPS}
    P_sit = rig.skin(rig.pose(rig.SW))[0]
    centre = np.array([(P_sit[:, 0].max() + P_sit[:, 0].min()) / 2, P_sit[:, 1].min(), (P_sit[:, 2].max() + P_sit[:, 2].min()) / 2])
    length = float(P_sit[:, 2].max() - P_sit[:, 2].min())

    V, I = len(rig.V), rig.m.tris.reshape(-1).astype(np.uint32)
    body = bytearray(struct.pack('<iif', V, len(I), length) + struct.pack('<fff', 0.0, 0.0, 0.0))
    body += np.asarray(rig.m.uvs, '<f4').tobytes() + I.astype('<u4').tobytes()
    body += struct.pack('<i', len(baked))
    for name, (seconds, frames) in baked.items():
        nb = name.encode('ascii')
        body += struct.pack('<B', len(nb)) + nb + struct.pack('<fi', seconds, len(frames))
        for P, N in frames:
            rec = np.zeros(V, dtype=[('p', '<f2', 3), ('n', 'i1', 3)])
            rec['p'] = (P - centre).astype(np.float16)
            rec['n'] = np.clip(np.round(N * 127), -127, 127).astype(np.int8)
            body += rec.tobytes()
    co = zlib.compressobj(9, zlib.DEFLATED, -15)
    data = co.compress(bytes(body)) + co.flush()
    os.makedirs(os.path.join(a.out, 'textures'), exist_ok=True)
    with open(os.path.join(a.out, 'frogillo.pzaf'), 'wb') as f:
        f.write(b'PZAFROG1'); f.write(data)
    tex, eye_points = gloss_texture(rig, rig.m.texture['image'])
    tex.save(os.path.join(a.out, 'textures', 'mire.png'), optimize=True)
    print('frogillo.pzaf: %d vertices, %d triangles (%d arm-leg triangles dropped), %s, %.0f KB; %.2f units long sitting; eyes %d points'
          % (V, len(I) // 3, rig.dropped, ', '.join('%s %d' % (k, len(v[1])) for k, v in baked.items()), (len(data) + 8) / 1024, length, eye_points))

    if a.gifs:
        from motionlab import render
        os.makedirs(a.gifs, exist_ok=True)
        for name, (seconds, frames) in baked.items():
            imgs = []
            for P, N in frames:
                m = gltf.load_glb(a.model); m.tris = rig.m.tris; m.verts = P - centre; m.normals = N
                imgs.append(render.Renderer(m, render.Camera(np.array([0, 1.4, 0]), 70, 10, 12, size=(320, 240))).frame(m.verts, m.normals, ground_y=0.0))
            render.save_gif(imgs, os.path.join(a.gifs, f'frogillo_{name}.gif'), fps=max(1, round(len(frames) / seconds)))


if __name__ == '__main__':
    main()
