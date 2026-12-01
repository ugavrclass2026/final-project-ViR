"""Separate elbow-flexion preview of the player's actual skinned mesh."""
import bpy,math
from pathlib import Path
from mathutils import Vector,Quaternion
R=Path(__file__).resolve().parents[1]/'unity/Avatar/Customizable/Rigged'
OUT=R/'ElbowPreview';OUT.mkdir(exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str(R/'avatar-player-rigged.blend'))
rig=next(o for o in bpy.context.scene.objects if o.type=='ARMATURE')
for o in bpy.context.scene.objects:
 if o.name.startswith('HairPart_') and not o.name.startswith('HairPart_sweep_'):o.hide_render=True
 if o.name.startswith('Hair_') and o.name not in ['Hair_sweep','Hair_none']:o.hide_render=True
scene=bpy.context.scene;scene.render.engine='CYCLES';scene.cycles.device='CPU';scene.cycles.samples=12
scene.world=bpy.data.worlds.new('ElbowWorld');scene.world.color=(.4,.4,.4)
scene.view_settings.view_transform='Standard'
scene.render.resolution_x=560;scene.render.resolution_y=480;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='PNG';scene.render.fps=24;scene.frame_start=1;scene.frame_end=32
# Hold upper arm slightly away from the torso. Only the elbow flexes in the loop.
upper=rig.pose.bones['VR_LeftUpperArm'];basis=upper.bone.matrix_local.to_quaternion()
upper.rotation_mode='QUATERNION';upper.rotation_quaternion=basis.inverted()@Quaternion((0,1,0),.35)@basis
lower=rig.pose.bones['VR_LeftLowerArm'];lower.rotation_mode='QUATERNION'
bpy.context.view_layer.update()
# Build the hinge from the posed forearm and the character's forward (-Y)
# direction, rather than assuming the imported bone's local X is anatomical.
forearm=(lower.tail-lower.head).normalized()
forward=Vector((0,-1,0))
hinge=forearm.cross(forward).normalized()
local_hinge=lower.matrix.to_quaternion().inverted()@hinge
rest_hand=rig.pose.bones['VR_LeftHand'].head.copy()
for frame in range(1,34):
 angle=math.radians(100)*(.5-.5*math.cos(2*math.pi*(frame-1)/32))
 lower.rotation_quaternion=Quaternion(local_hinge,angle);lower.keyframe_insert(data_path='rotation_quaternion',frame=frame)
scene.frame_set(17);bpy.context.view_layer.update()
assert (rig.pose.bones['VR_LeftHand'].head-rest_hand).dot(forward)>.1, 'Hand must move forward'
scene.frame_set(1)
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'elbow-demo.blend'))
# View the left arm from the front and side; keep the shoulder, elbow, and wrist visible.
bpy.ops.object.camera_add(location=(3.2,-4.5,1.9));cam=bpy.context.object
cam.rotation_euler=(Vector((.20,-.07,1.05))-cam.location).to_track_quat('-Z','Y').to_euler();cam.data.type='ORTHO';cam.data.ortho_scale=1.30;scene.camera=cam
for pos,power in [((2,-4,5),450),((-3,-1,2),190)]:
 bpy.ops.object.light_add(type='AREA',location=pos);o=bpy.context.object;o.data.energy=power;o.data.size=4;o.rotation_euler=(Vector((0,0,1))-o.location).to_track_quat('-Z','Y').to_euler()
scene.render.filepath=str(OUT/'frame-');bpy.ops.render.render(animation=True)
print('ELBOW_PREVIEW_RENDERED')
