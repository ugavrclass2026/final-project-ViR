import bpy,math
from pathlib import Path
from mathutils import Vector
R=Path(__file__).resolve().parents[1]/'unity/Avatar/Customizable/Rigged'
for extension in ['fbx','glb']:
 bpy.ops.wm.read_factory_settings(use_empty=True)
 path=str(R/('avatar-player-rigged.'+extension))
 if extension=='fbx':bpy.ops.import_scene.fbx(filepath=path)
 else:bpy.ops.import_scene.gltf(filepath=path)
 rig=next(o for o in bpy.context.scene.objects if o.type=='ARMATURE')
 assert len(rig.data.bones)==20
 meshes=[o for o in bpy.context.scene.objects if o.type=='MESH' and any(m.type=='ARMATURE' for m in o.modifiers)]
 assert len(meshes)==70
 for o in meshes:
  assert o.data.uv_layers,o.name
  for v in o.data.vertices:assert abs(sum(g.weight for g in v.groups)-1)<1e-4,o.name
 for style in ['crop','sweep','curls','bob','bun']:
  group=next(o for o in bpy.context.scene.objects if o.name=='Hair_'+style)
  assert any(o.name.startswith('HairPart_'+style+'_') for o in meshes),style
 print('RIG_ROUND_TRIP_OK',extension,len(rig.data.bones),len(meshes))
# Render a mild test pose, preserving the exported rest pose on disk.
for group in bpy.context.scene.objects:
 if (group.name.startswith('Hair_') and group.name not in ['Hair_sweep','Hair_none']) or (group.name.startswith('HairPart_') and not group.name.startswith('HairPart_sweep_')):
  group.hide_render=True
  for child in group.children:child.hide_render=True
rig.pose.bones['VR_LeftUpperArm'].rotation_mode='XYZ'
rig.pose.bones['VR_LeftUpperArm'].rotation_euler.x=.45
rig.pose.bones['VR_LeftLowerArm'].rotation_mode='XYZ'
rig.pose.bones['VR_LeftLowerArm'].rotation_euler.x=.65
scene=bpy.context.scene;scene.render.engine='CYCLES';scene.cycles.device='CPU';scene.cycles.samples=16
scene.world=bpy.data.worlds.new('PreviewWorld');scene.world.color=(.3,.3,.3)
scene.view_settings.view_transform='Standard'
scene.render.resolution_x=640;scene.render.resolution_y=640;scene.render.resolution_percentage=100
bpy.ops.object.camera_add(location=(2.2,-5,2.1));camera=bpy.context.object
camera.rotation_euler=(Vector((0,0,.82))-camera.location).to_track_quat('-Z','Y').to_euler();camera.data.type='ORTHO';camera.data.ortho_scale=2.1;scene.camera=camera
for pos,power in [((2,-4,5),450),((-3,-1,2),170)]:
 bpy.ops.object.light_add(type='AREA',location=pos);o=bpy.context.object;o.data.energy=power;o.data.size=4;o.rotation_euler=(Vector((0,0,.8))-o.location).to_track_quat('-Z','Y').to_euler()
scene.render.filepath=str(R/'rigged-preview.png');bpy.ops.render.render(write_still=True)
