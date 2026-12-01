"""Rig the supplied, UV-mapped avatar while retaining separate color/hair renderers."""
import bpy, math, json, bmesh
import numpy as np
from pathlib import Path
from mathutils import Vector, Matrix
R=Path(__file__).resolve().parents[1];OUT=R/'unity/Avatar/Customizable/Rigged';OUT.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str(OUT.parent/'avatar-player.blend'))
meshes=[o for o in bpy.context.scene.objects if o.type=='MESH']
hair_groups=[o for o in bpy.context.scene.objects if o.name.startswith('Hair_')]
original_parents={o:o.parent for o in meshes}
head_meshes=set()
for o in meshes:
 if o.parent in hair_groups or not o.name.startswith('Imported_') or o.name in ['Imported_head','Imported_ears']:head_meshes.add(o)
worlds={o:o.matrix_world.copy() for o in meshes}
for o in meshes:
 o.hide_set(False);o.hide_viewport=False;o.hide_render=False
 o.parent=None;o.matrix_world=worlds[o];o.data=o.data.copy()
 bpy.ops.object.select_all(action='DESELECT');o.select_set(True);bpy.context.view_layer.objects.active=o
 bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
# Player-only smoothing: edit copies loaded above; leave the source and web model intact.
triangles_before=sum(len(face.vertices)-2 for o in meshes for face in o.data.polygons)
for o in meshes:
 if not o.name.startswith('Imported_'):continue
 bpy.context.view_layer.objects.active=o
 bpy.ops.object.select_all(action='DESELECT');o.select_set(True)
 if o.data.has_custom_normals:bpy.ops.mesh.customdata_custom_splitnormals_clear()
 if o.name in ['Imported_head','Imported_ears','Imported_hands']:
  # Weld duplicated GLB seam vertices without changing per-loop UV coordinates.
  bm=bmesh.new();bm.from_mesh(o.data);bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=1e-6);bm.to_mesh(o.data);bm.free()
 if o.name=='Imported_head':
  center=sum((v.co for v in o.data.vertices),Vector())/len(o.data.vertices)
  radius=sum((v.co-center).length for v in o.data.vertices)/len(o.data.vertices)
  mod=o.modifiers.new('Player head silhouette','SUBSURF');mod.subdivision_type='SIMPLE';mod.levels=1
  bpy.ops.object.modifier_apply(modifier=mod.name)
  for v in o.data.vertices:v.co=center+(v.co-center).normalized()*radius
 elif o.name in ['Imported_ears','Imported_hands']:
  mod=o.modifiers.new('Player soft edges','BEVEL');mod.width=.009 if o.name=='Imported_ears' else .012
  mod.segments=2;mod.limit_method='ANGLE';mod.angle_limit=math.radians(25)
  bpy.ops.object.modifier_apply(modifier=mod.name)
 for face in o.data.polygons:face.use_smooth=True
 o.data.update()
# Match normals across material splits; sleeves and waist keep their shared cuts.
for prefix in ['Imported_arms_','Imported_torso_']:
 parts=[o for o in meshes if o.name.startswith(prefix)]
 accumulated={}
 def key(v):return tuple(round(c,6) for c in v.co)
 for o in parts:
  for face in o.data.polygons:
   for vi in face.vertices:
    k=key(o.data.vertices[vi]);accumulated[k]=accumulated.get(k,Vector())+face.normal*face.area
 for o in parts:
  normals=[accumulated[key(o.data.vertices[loop.vertex_index])].normalized() for loop in o.data.loops]
  o.data.normals_split_custom_set(normals)
triangles_after=sum(len(face.vertices)-2 for o in meshes for face in o.data.polygons)
for o in list(bpy.context.scene.objects):
 if o.type=='EMPTY' and o not in hair_groups:bpy.data.objects.remove(o,do_unlink=True)
for o in hair_groups:o.parent=None;o.matrix_world=Matrix.Identity(4);o.hide_viewport=False;o.hide_render=False;o.hide_set(False)
arm=bpy.data.armatures.new('AvatarSkeleton');rig=bpy.data.objects.new('AvatarSkeleton',arm);bpy.context.collection.objects.link(rig)
size_root=bpy.data.objects.new('AppearanceScale',None);bpy.context.collection.objects.link(size_root);rig.parent=size_root
visuals=bpy.data.objects.new('HeadVisuals',None);bpy.context.collection.objects.link(visuals);visuals.parent=rig
for group in hair_groups:group.parent=visuals
bpy.ops.object.select_all(action='DESELECT');rig.select_set(True);bpy.context.view_layer.objects.active=rig;bpy.ops.object.mode_set(mode='EDIT')
def p(x,y,z):return (x,-z,y) # Y-up model to Blender Z-up
specs={}
def bone(name,head,tail,parent=None):
 b=arm.edit_bones.new('VR_'+name);b.head=p(*head);b.tail=p(*tail)
 if parent:b.parent=arm.edit_bones['VR_'+parent]
 specs[name]={'head':head,'tail':tail,'parent':parent}
bone('Root',(0,0,0),(0,.15,0))
bone('Hips',(0,.60,0),(0,.76,0),'Root')
bone('Spine',(0,.76,0),(0,.94,0),'Hips')
bone('Chest',(0,.94,0),(0,1.09,0),'Spine')
bone('Neck',(0,1.09,0),(0,1.23,0),'Chest')
bone('Head',(0,1.34812,0),(0,1.58,0),'Neck')
for side,s in [('Left',1),('Right',-1)]:
 bone(side+'Shoulder',(s*.07,1.02,0),(s*.18,1.02,-.014),'Chest')
 bone(side+'UpperArm',(s*.18,1.02,-.014),(s*.31,.85,-.014),side+'Shoulder')
 bone(side+'LowerArm',(s*.31,.85,-.014),(s*.445,.686,-.009),side+'UpperArm')
 bone(side+'Hand',(s*.445,.686,-.009),(s*.49,.63,-.009),side+'LowerArm')
 bone(side+'UpperLeg',(s*.116,.60,0),(s*.116,.34,0), 'Hips')
 bone(side+'LowerLeg',(s*.116,.34,0),(s*.116,.09,0),side+'UpperLeg')
 bone(side+'Foot',(s*.116,.09,0),(s*.116,.05,.15),side+'LowerLeg')
bpy.ops.object.mode_set(mode='OBJECT');rig.show_in_front=True
for o in meshes:
 name=o.name.split('.')[0];groups={}
 def weight(i,joint,v):
  if v<=1e-7:return
  joint='VR_'+joint
  if joint not in groups:groups[joint]=o.vertex_groups.new(name=joint)
  groups[joint].add([i],float(v),'REPLACE')
 for v in o.data.vertices:
  x,y,z=v.co.x,v.co.z,-v.co.y;side='Left' if x>=0 else 'Right'
  if o in head_meshes:weight(v.index,'Head',1)
  elif name.startswith('Imported_arms'):
   # Continuous weights across both shirt and skin copies of the cut rings.
   t=max(0.,min(1.,(y-.80)/.10));weight(v.index,side+'UpperArm',t);weight(v.index,side+'LowerArm',1-t)
  elif name=='Imported_hands':weight(v.index,side+'Hand',1)
  elif name=='Imported_feet':weight(v.index,side+'Foot',1)
  elif name=='Imported_legs':
   t=max(0.,min(1.,(y-.29)/.10));weight(v.index,side+'UpperLeg',t);weight(v.index,side+'LowerLeg',1-t)
  elif name=='Imported_neck':weight(v.index,'Neck',1)
  elif name.startswith('Imported_torso'):
   if y<.80:
    t=max(0.,min(1.,(y-.62)/.18));weight(v.index,'Hips',1-t);weight(v.index,'Spine',t)
   else:
    t=max(0.,min(1.,(y-.80)/.18));weight(v.index,'Spine',1-t);weight(v.index,'Chest',t)
  else:raise RuntimeError('Unmapped part '+name)
 # Preserve hairstyle groups for the existing appearance component.
 o.parent=original_parents[o] if original_parents[o] in hair_groups else (visuals if o in head_meshes else rig)
 if original_parents[o] in hair_groups:o.name='HairPart_'+original_parents[o].name[5:]+'_'+o.name
 elif o in head_meshes:o.name='HeadPart_'+o.name
 mod=o.modifiers.new('VR Skin','ARMATURE');mod.object=rig
 assert o.data.uv_layers,o.name
 for v in o.data.vertices:assert abs(sum(g.weight for g in v.groups)-1)<1e-5
# Basic deformation checks on the actual evaluated skinned geometry.
def evaluated():
 bpy.context.view_layer.update();dg=bpy.context.evaluated_depsgraph_get();parts=[]
 for o in meshes:
  e=o.evaluated_get(dg);m=e.to_mesh();parts.append(np.array([v.co[:] for v in m.vertices]));e.to_mesh_clear()
 return np.concatenate(parts)
rest=evaluated();checks={}
for joint in ['Head','LeftUpperArm','RightLowerArm','LeftLowerLeg']:
 b=rig.pose.bones['VR_'+joint];b.rotation_mode='XYZ';b.rotation_euler.x=math.radians(25)
 checks[joint]=float(np.max(np.linalg.norm(evaluated()-rest,axis=1)));assert checks[joint]>.01
 b.rotation_euler=(0,0,0)
assert np.max(np.abs(evaluated()-rest))<1e-5
bpy.ops.object.select_all(action='SELECT');bpy.context.view_layer.objects.active=rig
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'avatar-player-rigged.blend'))
bpy.ops.export_scene.fbx(filepath=str(OUT/'avatar-player-rigged.fbx'),use_selection=True,object_types={'MESH','ARMATURE','EMPTY'},use_visible=False,bake_anim=False,add_leaf_bones=False,axis_forward='-Z',axis_up='Y')
bpy.ops.export_scene.gltf(filepath=str(OUT/'avatar-player-rigged.glb'),export_format='GLB',use_selection=True,export_skins=True,export_animations=False)
(OUT/'validation.json').write_text(json.dumps({'bones':len(arm.bones),'meshes':len(meshes),'weights':'normalized','uvs':'preserved','pose_displacement_meters':checks,'rest_restored':True,'skeleton':specs,'smoothing':{'scope':'rigged player only','head':'one simple subdivision plus sphere projection','ears_hands':'two-segment bevel','body':'smooth shading with matched clothing-boundary normals','triangles_before':triangles_before,'triangles_after':triangles_after}},indent=2)+'\n')
print('RIG_OK',len(arm.bones),len(meshes),checks)
