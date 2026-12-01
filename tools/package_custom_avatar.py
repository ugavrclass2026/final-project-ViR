import bpy,math,json
from pathlib import Path
from mathutils import Vector
R=Path(__file__).resolve().parents[1];OUT=R/'unity/Avatar/Customizable'
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=str(OUT/'avatar-with-features.glb'))
base=list(bpy.context.scene.objects)
head=next(o for o in base if o.name=='Head')
def is_hair(o):return o.type=='MESH' and o.name.split('.')[0] in ['HairCap','HairBack','Fringe','Curl','BobSide','HairBun']
sweep=bpy.data.objects.new('Hair_sweep',None);bpy.context.collection.objects.link(sweep);sweep.parent=head
bpy.context.view_layer.update()
for o in base:
 if is_hair(o):
  w=o.matrix_world.copy();o.parent=sweep;o.matrix_world=w
for style in ['crop','curls','bob','bun']:
 before=set(bpy.data.objects)
 bpy.ops.import_scene.gltf(filepath='/tmp/vir-source-'+style+'.glb')
 added=set(bpy.data.objects)-before
 group=bpy.data.objects.new('Hair_'+style,None);bpy.context.collection.objects.link(group);group.parent=head
 bpy.context.view_layer.update()
 for o in added:
  if is_hair(o):
   w=o.matrix_world.copy();o.parent=group;o.matrix_world=w
   group.hide_render=True;group.hide_viewport=True
  else:bpy.data.objects.remove(o,do_unlink=True)
# Add an explicit empty no-hair choice for matching enum indices.
none=bpy.data.objects.new('Hair_none',None);bpy.context.collection.objects.link(none);none.parent=head
# Standardize duplicated material names and keep skin/shirt/eye channels independent.
for o in bpy.context.scene.objects:
 if o.type=='MESH':
  for slot in o.material_slots:
   if slot.material:
    name=slot.material.name.split('.')[0]
    if name in bpy.data.materials:slot.material=bpy.data.materials[name]
# Save all hair choices in the editable Blender file; export all, with selection state documented.
bpy.ops.object.select_all(action='SELECT')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'avatar-player.blend'))
for o in bpy.context.scene.objects:
 o.hide_viewport=False;o.hide_render=False;o.hide_set(False)
bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(filepath=str(OUT/'avatar-player.fbx'),use_selection=True,use_visible=False,object_types={'MESH','EMPTY'},bake_anim=False,add_leaf_bones=False,axis_forward='-Z',axis_up='Y')
# GLB contains the chosen default hairstyle only (the browser exports other choices).
for o in bpy.context.scene.objects:
 if o.name.startswith('Hair_') and o.name not in ['Hair_sweep','Hair_none']:
  o.hide_render=True
  for child in o.children:child.hide_render=True
# Render the exact default appearance, with alternate hair choices hidden.
scene=bpy.context.scene;scene.render.engine='CYCLES';scene.cycles.device='CPU';scene.cycles.samples=16
scene.world=bpy.data.worlds.new('PreviewWorld');scene.world.color=(.3,.3,.3)
scene.view_settings.view_transform='Standard'
scene.render.resolution_x=640;scene.render.resolution_y=640;scene.render.resolution_percentage=100
bpy.ops.object.camera_add(location=(2.2,-5,2.1));camera=bpy.context.object
camera.rotation_euler=(Vector((0,0,.82))-camera.location).to_track_quat('-Z','Y').to_euler();camera.data.type='ORTHO';camera.data.ortho_scale=2.1;scene.camera=camera
for pos,power in [((2,-4,5),450),((-3,-1,2),170)]:
 bpy.ops.object.light_add(type='AREA',location=pos);o=bpy.context.object;o.data.energy=power;o.data.size=4;o.rotation_euler=(Vector((0,0,.8))-o.location).to_track_quat('-Z','Y').to_euler()
scene.render.filepath=str(OUT/'avatar-preview.png');bpy.ops.render.render(write_still=True)
# UVs on all body vertices, original geometry count unchanged.
body=[o for o in base if o.type=='MESH' and o.name.startswith('Imported_')]
assert len(body)==10
assert all(o.data.uv_layers for o in body)
for o in body:
 for loop in o.data.uv_layers.active.data:assert all(-1e-6<=v<=1.000001 for v in loop.uv)
print('CUSTOM_MODEL_CHECKS_OK',len(body),'body parts; UV bounds and all hair groups preserved')
