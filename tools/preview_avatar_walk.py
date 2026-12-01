"""Render a demonstration walk from the player's actual skinned rig."""
import bpy,math
from pathlib import Path
from mathutils import Vector,Quaternion
R=Path(__file__).resolve().parents[1]/'unity/Avatar/Customizable/Rigged'
OUT=R/'WalkingPreview';OUT.mkdir(exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str(R/'avatar-player-rigged.blend'))
rig=next(o for o in bpy.context.scene.objects if o.type=='ARMATURE')
for o in bpy.context.scene.objects:
 if o.name.startswith('HairPart_') and not o.name.startswith('HairPart_sweep_'):o.hide_render=True
 if o.name.startswith('Hair_') and o.name not in ['Hair_sweep','Hair_none']:o.hide_render=True
scene=bpy.context.scene;scene.render.engine='CYCLES';scene.cycles.device='CPU';scene.cycles.samples=12
scene.world=bpy.data.worlds.new('WalkWorld');scene.world.color=(.4,.4,.4)
scene.view_settings.view_transform='Standard'
scene.render.resolution_x=480;scene.render.resolution_y=560;scene.render.resolution_percentage=100
scene.render.fps=24;scene.frame_start=1;scene.frame_end=32
scene.render.image_settings.file_format='PNG'
# Pose rotations are stored relative to each bone's real rest basis.
def rotate(name,axis,angle):
 b=rig.pose.bones['VR_'+name];rest=b.bone.matrix_local.to_quaternion()
 b.rotation_mode='QUATERNION';b.rotation_quaternion=rest.inverted()@Quaternion(axis,angle)@rest
for frame in range(1,34):
 phase=2*math.pi*(frame-1)/32
 for side,sign in [('Left',1),('Right',-1)]:
  s=math.sin(phase if side=='Left' else phase+math.pi)
  thigh=-.34*s;calf=.60*max(s,0)
  rotate(side+'UpperLeg',(1,0,0),thigh)
  rotate(side+'LowerLeg',(1,0,0),calf)
  rotate(side+'Foot',(1,0,0),-thigh-calf)
  b=rig.pose.bones['VR_'+side+'UpperArm'];rest=b.bone.matrix_local.to_quaternion()
  b.rotation_mode='QUATERNION';b.rotation_quaternion=rest.inverted()@(Quaternion((1,0,0),.28*s)@Quaternion((0,1,0),sign*.45))@rest
  rotate(side+'LowerArm',(1,0,0),-.12-.10*max(-s,0))
  for suffix in ['UpperLeg','LowerLeg','Foot','UpperArm','LowerArm']:
   rig.pose.bones['VR_'+side+suffix].keyframe_insert(data_path='rotation_quaternion',frame=frame)
 hips=rig.pose.bones['VR_Hips'];hips.location=(0,.012*math.cos(phase*2),0)
 hips.keyframe_insert(data_path='location',frame=frame)
scene.frame_set(1)
# Save a separate demonstration file; never overwrite the player asset/package.
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'walking-demo.blend'))
bpy.ops.object.camera_add(location=(2.6,-5,2.0));cam=bpy.context.object
cam.rotation_euler=(Vector((0,0,.80))-cam.location).to_track_quat('-Z','Y').to_euler();cam.data.type='ORTHO';cam.data.ortho_scale=1.97;scene.camera=cam
for pos,power in [((2,-4,5),450),((-3,-1,2),190)]:
 bpy.ops.object.light_add(type='AREA',location=pos);o=bpy.context.object;o.data.energy=power;o.data.size=4;o.rotation_euler=(Vector((0,0,.8))-o.location).to_track_quat('-Z','Y').to_euler()
bpy.ops.mesh.primitive_plane_add(size=200,location=(0,0,-.015));floor=bpy.context.object
mat=bpy.data.materials.new('Preview floor');mat.diffuse_color=(.37,.41,.37,1);floor.data.materials.append(mat)
scene.render.filepath=str(OUT/'frame-');bpy.ops.render.render(animation=True)
print('WALK_PREVIEW_RENDERED',OUT)
