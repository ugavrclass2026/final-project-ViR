"""Normalize the supplied FBX and create packed UVs plus offline web geometry."""
import bpy, math, json
from pathlib import Path
from mathutils import Matrix, Vector
import numpy as np
R=Path(__file__).resolve().parents[1];OUT=R/'unity/Avatar/Customizable';OUT.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(R/'unity/Avatar/avatar.fbx'))
meshes=[o for o in bpy.context.scene.objects if o.type=='MESH']
# Source faces +X with Z up. Rotate so Blender's front is -Y, then floor-center.
turn=Matrix.Rotation(-math.pi/2,4,'Z')
points=[turn@o.matrix_world@v.co for o in meshes for v in o.data.vertices]
z0=min(p.z for p in points); height=max(p.z for p in points)-z0
scale=1.6/height
mapping={'arms':'skin','ears':'skin','feet':'shoes','hands':'skin','head':'skin','legs':'pants','neck':'skin','torso':'shirt'}
colors={'skin':'#e8b38e','shirt':'#406c57','pants':'#3d454b','shoes':'#29332f'}
def linear(c):
 c=int(c,16)/255
 return c/12.92 if c<=.04045 else ((c+.055)/1.055)**2.4
objects=[]
data={'parts':[],'headCenter':None}
size=1024
atlas=np.ones((size,size,4),dtype=np.float32)
wire=np.ones((size,size,4),dtype=np.float32)
wire[:,:,:3]=.96
for index,o in enumerate(sorted(meshes,key=lambda o:o.name)):
 name=o.name
 world=turn@o.matrix_world
 coords=[world@v.co for v in o.data.vertices]
 # Use existing face bands, never cut or rebuild the source mesh.
 face_roles=[]
 for polygon in o.data.polygons:
  center=sum((coords[i] for i in polygon.vertices),Vector())/len(polygon.vertices)
  if name=='arms':face_roles.append('shirt' if center.z-abs(center.x)>2.19 else 'skin')
  elif name=='torso':face_roles.append('pants' if center.z<2.46 else 'shirt')
  else:face_roles.append(mapping[name])
 o.parent=None;o.matrix_world=Matrix.Identity(4)
 for v,p in zip(o.data.vertices,coords):v.co=(p-Vector((0,0,z0)))*scale
 o.data.update()
 roles=list(dict.fromkeys(face_roles))
 o.data.materials.clear()
 for role in roles:
  mat=bpy.data.materials.new('Avatar_'+name+'_'+role);mat.use_nodes=True
  rgb=[linear(colors[role][i:i+2]) for i in [1,3,5]]
  mat.node_tree.nodes.get('Principled BSDF').inputs['Base Color'].default_value=(*rgb,1)
  mat.diffuse_color=(*rgb,1)
  o.data.materials.append(mat)
 for polygon,role in zip(o.data.polygons,face_roles):polygon.material_index=roles.index(role)
 bpy.ops.object.select_all(action='DESELECT');o.select_set(True);bpy.context.view_layer.objects.active=o
 bpy.ops.object.mode_set(mode='EDIT');bpy.ops.mesh.select_all(action='SELECT')
 bpy.ops.uv.smart_project(angle_limit=math.radians(66),island_margin=.035,scale_to_bounds=True)
 bpy.ops.object.mode_set(mode='OBJECT')
 uv=o.data.uv_layers.active;uv.name='AvatarUV'
 col=index%4;row=index//4
 # Each original part retains its atlas tile. Clothing/skin bands get
 # distinct padded subtiles, so painting and texture filtering do not bleed.
 for ri,role in enumerate(roles):
  loop_indices=[li for poly in o.data.polygons if poly.material_index==ri for li in poly.loop_indices]
  values=[uv.data[li].uv.copy() for li in loop_indices]
  lo=[min(v[k] for v in values) for k in [0,1]];hi=[max(v[k] for v in values) for k in [0,1]]
  for li in loop_indices:
   v=uv.data[li].uv.copy()
   u=(v.x-lo[0])/max(hi[0]-lo[0],1e-8);w=(v.y-lo[1])/max(hi[1]-lo[1],1e-8)
   uv.data[li].uv=(((u*.92+.04+ri)/len(roles)+col)/4,(w*.92+.04+row)/2)
  srgb=[int(colors[role][i:i+2],16)/255 for i in [1,3,5]]
  left=col*256+ri*256//len(roles);right=col*256+(ri+1)*256//len(roles)
  atlas[row*512:(row+1)*512,left:right,:3]=srgb
 for poly in o.data.polygons:
  coords=[uv.data[i].uv for i in poly.loop_indices]
  for a,b in zip(coords,coords[1:]+coords[:1]):
   a=np.array(a)*(size-1);b=np.array(b)*(size-1);n=max(2,int(np.max(np.abs(b-a)))+1)
   pts=np.clip(np.rint(np.linspace(a,b,n)).astype(int),0,size-1)
   wire[pts[:,1],pts[:,0],:3]=.12
 # Triangulate only the web copy; editable FBX retains its topology.
 o.data.calc_loop_triangles()
 center=sum((v.co for v in o.data.vertices),Vector())/len(o.data.vertices)
 t=[center.x,center.z,-center.y]
 if name=='head':data['headCenter']=t
 for ri,role in enumerate(roles):
  pos=[];norm=[];uvs=[];indices=[]
  for tri in o.data.loop_triangles:
   if o.data.polygons[tri.polygon_index].material_index!=ri:continue
   for li in tri.loops:
    loop=o.data.loops[li];v=o.data.vertices[loop.vertex_index]
    p=v.co-center;n=loop.normal
    pos.extend([p.x,p.z,-p.y]);norm.extend([n.x,n.z,-n.y]);uvs.extend(uv.data[li].uv);indices.append(len(indices))
  part_name=name+'_'+role if len(roles)>1 else name
  data['parts'].append({'name':part_name,'sourcePart':name,'tile':index,'role':role,'translation':t,'positions':pos,'normals':norm,'uv':uvs,'indices':indices})
 objects.append(o)
for name,pixels in [('avatar-base-color',atlas),('avatar-uv-template',wire)]:
 image=bpy.data.images.new(name,width=size,height=size,alpha=True);image.pixels.foreach_set(pixels.ravel());image.filepath_raw=str(OUT/(name+'.png'));image.file_format='PNG';image.save();image.pack()
# Keep tiled color atlas connected; Unity can replace it with white for tinting.
image=bpy.data.images.get('avatar-base-color')
for o in objects:
 for mat in o.data.materials:
  bsdf=mat.node_tree.nodes.get('Principled BSDF');bsdf.inputs['Base Color'].default_value=(1,1,1,1)
  tex=mat.node_tree.nodes.new('ShaderNodeTexImage');tex.image=image;mat.node_tree.links.new(tex.outputs['Color'],bsdf.inputs['Base Color'])
for o in list(bpy.context.scene.objects):
 if o.type=='EMPTY':bpy.data.objects.remove(o,do_unlink=True)
bpy.ops.object.select_all(action='DESELECT')
for o in objects:o.select_set(True)
bpy.context.view_layer.objects.active=objects[0]
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'avatar-customizable.blend'))
bpy.ops.export_scene.fbx(filepath=str(OUT/'avatar-customizable.fbx'),use_selection=True,object_types={'MESH'},add_leaf_bones=False,bake_anim=False,axis_forward='-Z',axis_up='Y',path_mode='COPY',embed_textures=True)
bpy.ops.export_scene.gltf(filepath=str(OUT/'avatar-customizable.glb'),export_format='GLB',use_selection=True)
(R/'website/avatar/imported-avatar.js').write_text('window.ViRImportedAvatar = '+json.dumps(data,separators=(',',':'))+';\n')
report={'source':'avatar.fbx','source_vertices':sum(len(o.data.vertices) for o in objects),'parts':[{'name':o.name,'roles':[m.name.rsplit('_',1)[-1] for m in o.data.materials]} for o in objects],'height_meters':1.6,'rigged':False,'uv':'8 separate padded tiles in 0-1','head_center':data['headCenter']}
(OUT/'validation.json').write_text(json.dumps(report,indent=2)+'\n')
print('PREPARED',json.dumps(report))
