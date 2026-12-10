# Frogillo: recolour Meshy's base colour into the Mire variant (the user's pick from the concept sheet, 2026-11-27): dark swamp-green
# skin, a rusty-orange belly and throat sac with darker spots. Masks come from the mesh (belly = front of the torso, throat = front under
# the jaw), splatted into texture space; the original's light and dark detail is kept as luminance. Author: PZA. Local tool.
#   python mire_recolour.py model.glb base_color.png out.png
import os, sys, numpy as np
sys.path.insert(0, os.environ.get('PZA_MOTIONLAB', os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', '..', '..', 'PZAKenshiMotionLab')))
from motionlab import gltf
from PIL import Image, ImageFilter

m = gltf.load_glb(sys.argv[1]); tex = np.asarray(Image.open(sys.argv[2]).convert('RGB'), np.float32) / 255
H, W = tex.shape[:2]
V, Nv, T, UV = m.verts, m.normals, m.tris, m.uvs
def smooth(a, b, v): t = np.clip((v - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
# sample points: a barycentric lattice on every triangle (15 points), so masks land only inside the triangles' own UV islands
B = np.array([(i / 4, j / 4, 1 - (i + j) / 4) for i in range(5) for j in range(5 - i)], np.float32)
P = np.einsum('sk,tkc->tsc', B, V[T]).reshape(-1, 3).astype(np.float32)
N = np.einsum('sk,tkc->tsc', B, Nv[T]).reshape(-1, 3).astype(np.float32)
U = np.einsum('sk,tkc->tsc', B, UV[T]).reshape(-1, 2).astype(np.float32)
x, y, z, nz, ny = P[:, 0], P[:, 1], P[:, 2], N[:, 2], N[:, 1]
front = smooth(0.05, 0.45, nz)
side = smooth(-0.1, 0.25, nz) * smooth(0.55, 0.40, np.abs(x))
belly = np.maximum(front * smooth(0.40, 0.25, np.abs(x)), side * 0.85) * smooth(-0.55, -0.40, y) * smooth(0.20, 0.08, y) * smooth(-0.35, -0.15, z)
under = smooth(-0.2, -0.6, ny) * smooth(0.40, 0.25, np.abs(x)) * smooth(-0.55, -0.40, y) * smooth(0.15, 0.0, y)   # belly seen from below
throat = smooth(-0.2, 0.3, nz) * smooth(0.40, 0.28, np.abs(x)) * smooth(0.05, 0.16, y) * smooth(0.50, 0.40, y) * smooth(0.05, 0.25, z)
def raster(val):
    acc = np.zeros((H, W), np.float32); cnt = np.zeros((H, W), np.float32)
    px = np.clip((U[:, 0] % 1) * W, 0, W - 1).astype(int); py = np.clip((U[:, 1] % 1) * H, 0, H - 1).astype(int)
    np.add.at(acc, (py, px), val); np.add.at(cnt, (py, px), 1)
    img = np.where(cnt > 0, acc / np.maximum(cnt, 1), 0).astype(np.float32)
    # small holes only: a 3x3 mean over covered texels, never past an island's edge by more than a texel
    def uniform3(q):
        p = np.pad(q, 1); return sum(p[1 + dy:1 + dy + H, 1 + dx:1 + dx + W] for dy in (-1, 0, 1) for dx in (-1, 0, 1)) / 9
    a = uniform3(img * (cnt > 0)); c = uniform3((cnt > 0).astype(np.float32))
    return np.where(cnt > 0, img, np.where(c > 0, a / np.maximum(c, 1e-6), 0))
# UV v up or down? test both by how well the throat mask lands on reddish texels
red = np.clip((tex[..., 0] - tex[..., 1]) * 6, 0, 1)
mb, mt = raster(np.maximum(belly, under)), raster(throat)
if (mt * red).sum() < (np.flipud(mt) * red).sum(): mb, mt = np.flipud(mb), np.flipud(mt); print('v flipped')
L = tex @ np.array([0.3, 0.59, 0.11], np.float32)
d = (L - np.median(L)) / (np.std(L) + 1e-6)          # local light / dark detail
skin = np.array([0.15, 0.19, 0.13]); belly_c = np.array([0.72, 0.42, 0.18]); spot_c = np.array([0.50, 0.24, 0.10]); throat_c = np.array([0.66, 0.34, 0.20])
def tone(c, k): return np.clip(c[None, None] * (1 + k * d[..., None]), 0, 1)
out = tone(skin, 0.35)
# belly spots: the original's darker blotches inside the belly
spots = np.clip(-d * 1.2 - 0.3, 0, 1)[..., None]
bel = tone(belly_c, 0.18) * (1 - spots) + tone(spot_c, 0.15) * spots
mb3, mt3 = mb[..., None], mt[..., None]
out = out * (1 - mb3) + bel * mb3
thr = tone(throat_c, 0.30) * np.maximum(mt3, red[..., None] * 0.0)
out = out * (1 - mt3) + thr
# the sheet's rusty knuckles and brow: the original's reddish texels outside the throat keep a rust tint
rust = (red * (1 - mt))[..., None] * 0.6
out = out * (1 - rust) + tone(np.array([0.42, 0.22, 0.12]), 0.3) * rust
# skull a little lighter and greyer than the body (the sheet's mire skull)
Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8)).save(sys.argv[3])
Image.fromarray((np.dstack([mb, mt, np.zeros_like(mb)]) * 255).astype(np.uint8)).save(sys.argv[3].replace('.png', '_masks.png'))
print('belly texels', int((mb > 0.5).sum()), 'throat texels', int((mt > 0.5).sum()), 'throat on red', float((mt * red).sum() / max(red.sum(), 1)))
