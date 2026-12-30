# PZA's Wildlife for Meitou: bakes the Mire Stilt's clips into frames the mod draws. Author: PZA. Licence: GPLv3 or later.
#
# The two meshes are the user's own Meshy models (Meshy Pro): the flight model (mire_stilt_v1) and the standing one made from its look
# with the membrane wings folded (mire_stilt_standing_v2). The skeleton, flap and glide are Mesh2Motion's CC0 bird plus PZA's neck
# bones (stilt_rig.py); the idle, wade, hunt, landing and running start are PZA's, posed after a crane (crane.py). Two bakes, one per mesh, in the froxlotl's format (FroxAsset, "PZAFROX1"):
#   stilt_ground.pzaf  idle, wade, hunt, takeoff_head (the crouch), land_tail (the last step, wings folded)
#   stilt_air.pzaf     takeoff_tail, flap, glide, land_head
# Both in game units (1 unit = 10 cm), +z forward, the origin on the ground under the standing bird; the take-off and landing carry the
# bird's own rise and fall, so the two meshes meet at the swap.
#   python bake_stilt.py <meshy mire_stilt folder> <m2m bird plain folder> <out dir>
# Writes <out>/stilt_ground.pzaf, <out>/stilt_air.pzaf, <out>/textures/ground.png and air.png (1024 px). Plain python (numpy, Pillow).
import os, sys, struct, zlib, math
import numpy as np

SRC, BIRD, OUT = sys.argv[1], sys.argv[2], sys.argv[3]
sys.argv = [sys.argv[0], SRC, BIRD, OUT, 'none']       # stilt_rig builds the rig at import; 'none' renders nothing
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import stilt_rig as R
import crane as C
from PIL import Image

UNIT = 10.0                                          # game units per metre


def frames_of(mesh, n, pose_at):
    """n frames, skinned, in game units."""
    out = []
    for k in range(n):
        P, N = mesh.skin(pose_at(k))
        out.append((P * UNIT, N))
    return out


def part(t0, t1, fps, clip):
    """clip(t) -> (mesh, pose) from t0 to t1; both the last frame before a swap and the first after it come from the same motion."""
    n = max(2, int(round((t1 - t0) * fps))); return (t1 - t0, frames_of(clip(t0)[0], n, lambda k: clip(t0 + (t1 - t0) * k / n)[1]))


def ground_clips():
    st = R.stand
    return {'idle': (C.IDLE_LEN, frames_of(st, 48, lambda k: C.rest(C.IDLE_LEN * k / 48))),
            'wade': (C.WADE_LEN, frames_of(st, 51, lambda k: C.wade(C.WADE_LEN * k / 51))),
            'hunt': (C.HUNT_LEN, frames_of(st, 81, lambda k: C.hunt(C.HUNT_LEN * k / 81))),
            'takeoff_head': part(0, C.OFF_SWAP - 1e-6, 20, C.takeoff),
            'land_tail': part(C.LAND_SWAP, C.LAND_LEN, 20, C.land)}


def air_clips():
    clips = {'takeoff_tail': part(C.OFF_SWAP, C.OFF_LEN, 24, C.takeoff)}
    for name in ('flap', 'glide'):
        nd, ln = R.clip(name); n = int(ln * 20)
        clips[name] = (ln, frames_of(R.fly, n, lambda k, nd=nd, ln=ln: C.flight(nd, ln * k / n)))
    clips['land_head'] = part(0, C.LAND_SWAP - 1e-6, 24, C.land)
    return clips


def write(path, mesh, clips, walk_speed):
    V = len(mesh.V); I = mesh.m.tris.reshape(-1).astype(np.uint32); T = mesh.m.uvs
    height = 2.1 * UNIT
    body = bytearray(struct.pack('<iif', V, len(I), height) + struct.pack('<fff', 0.0, walk_speed, 0.0))
    body += np.asarray(T, '<f4').tobytes() + I.astype('<u4').tobytes()
    body += struct.pack('<i', len(clips))
    for name, (length, frames) in clips.items():
        nb = name.encode('ascii')
        body += struct.pack('<B', len(nb)) + nb + struct.pack('<fi', length, len(frames))
        for P, N in frames:
            rec = np.zeros(V, dtype=[('p', '<f2', 3), ('n', 'i1', 3)])
            rec['p'] = P.astype(np.float16)
            rec['n'] = np.clip(np.round(N * 127), -127, 127).astype(np.int8)
            body += rec.tobytes()
    co = zlib.compressobj(9, zlib.DEFLATED, -15)
    data = co.compress(bytes(body)) + co.flush()
    with open(path, 'wb') as f:
        f.write(b'PZAFROX1'); f.write(data)
    print('%s: %d vertices, %d triangles, %s, %.0f KB' % (os.path.basename(path), V, len(I) // 3,
          ', '.join('%s %d (%.2f s)' % (k, len(v[1]), v[0]) for k, v in clips.items()), (len(data) + 8) / 1024))


os.makedirs(os.path.join(OUT, 'textures'), exist_ok=True)
g, a = ground_clips(), air_clips()
speed = C.WADE_SPEED * UNIT                          # the planted feet's own speed over the ground
print('wade ground speed %.2f units/s; flight mesh %.2f m/unit' % (speed, R.fly.mpu))
# the swap must meet: the standing mesh's last take-off-head frame and the flight mesh's first take-off-tail frame, lowest points
for (gn, gi), (an, ai) in ((('takeoff_head', -1), ('takeoff_tail', 0)), (('land_tail', 0), ('land_head', -1))):
    print('swap %s/%s: lowest point %.2f vs %.2f units' % (gn, an, g[gn][1][gi][0][:, 1].min(), a[an][1][ai][0][:, 1].min()))
write(os.path.join(OUT, 'stilt_ground.pzaf'), R.stand, g, speed)
write(os.path.join(OUT, 'stilt_air.pzaf'), R.fly, a, 0.0)
for src, dst in (('mire_stilt_standing_v2_base_color.png', 'ground.png'), ('mire_stilt_v1_base_color.png', 'air.png')):
    Image.open(os.path.join(SRC, src)).convert('RGBA').resize((1024, 1024), Image.LANCZOS).save(os.path.join(OUT, 'textures', dst), optimize=True)
print('textures: ground.png, air.png')
