# Blender batch: decimate a Meshy GLB, unwrap the low mesh anew and bake the high mesh's base colour onto it (no seam tearing). Author: PZA.
#   blender -b --python reduce_bake.py -- <high.glb> <base_color.png> <out.glb> <target_faces> <tex_px>
import bpy, sys, os
a = sys.argv[sys.argv.index('--') + 1:]
src, texpath, dst, target, px = a[0], a[1], a[2], int(a[3]), int(a[4])
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=src)
hi = [o for o in bpy.context.scene.objects if o.type == 'MESH'][0]
img_hi = bpy.data.images.load(texpath)
for node in hi.active_material.node_tree.nodes:
    if node.type == 'TEX_IMAGE' and node.image and 'base' in (node.image.name.lower() + node.label.lower() + 'base'):
        # the first image wired to Base Color
        pass
bsdf = next(n for n in hi.active_material.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
link = bsdf.inputs['Base Color'].links[0]; link.from_node.image = img_hi; link.from_node.interpolation = 'Closest'
# low: a copy, decimated, smooth, new UVs
lo = hi.copy(); lo.data = hi.data.copy(); bpy.context.scene.collection.objects.link(lo); lo.name = 'frogillo'
for o in bpy.context.scene.objects: o.select_set(False)
bpy.context.view_layer.objects.active = lo; lo.select_set(True)
bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
bpy.ops.mesh.remove_doubles(threshold=0.0005)          # glTF splits vertices at every UV seam: join them so the mesh is one piece
bpy.ops.object.mode_set(mode='OBJECT')
print('welded', len(lo.data.vertices), 'verts')
m = lo.modifiers.new('dec', 'DECIMATE'); m.ratio = min(1.0, target / len(lo.data.polygons)); m.use_symmetry = True; m.symmetry_axis = 'X'
bpy.ops.object.modifier_apply(modifier='dec')
bpy.ops.object.shade_smooth()
while len(lo.data.uv_layers): lo.data.uv_layers.remove(lo.data.uv_layers[0])
lo.data.uv_layers.new(name='UVMap')
bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
bpy.ops.uv.smart_project(angle_limit=1.4, island_margin=0.006)
bpy.ops.object.mode_set(mode='OBJECT')
# low material: a new image to bake into
mat = bpy.data.materials.new('frogillo'); mat.use_nodes = True
nt = mat.node_tree; b2 = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
b2.inputs['Roughness'].default_value = 0.85
img = bpy.data.images.new('frogillo_mire', px, px); tn = nt.nodes.new('ShaderNodeTexImage'); tn.image = img
nt.links.new(tn.outputs['Color'], b2.inputs['Base Color']); nt.nodes.active = tn
lo.data.materials.clear(); lo.data.materials.append(mat)
# bake selected (hi) to active (lo)
sc = bpy.context.scene; sc.render.engine = 'CYCLES'; sc.cycles.samples = 4; sc.cycles.device = 'CPU'
sc.render.bake.use_pass_direct = False; sc.render.bake.use_pass_indirect = False; sc.render.bake.use_pass_color = True
sc.render.bake.use_selected_to_active = True; sc.render.bake.cage_extrusion = 0.02; sc.render.bake.max_ray_distance = 0.06; sc.render.bake.margin = 3
hi.select_set(True); lo.select_set(True); bpy.context.view_layer.objects.active = lo
bpy.ops.object.bake(type='DIFFUSE')
out_png = os.path.splitext(dst)[0] + '_base_color.png'
img.filepath_raw = out_png; img.file_format = 'PNG'; img.save()
bpy.data.objects.remove(hi)
bpy.ops.export_scene.gltf(filepath=dst, export_format='GLB', use_selection=False)
print('reduced', len(lo.data.polygons), 'faces', len(lo.data.vertices), 'verts ->', dst)
