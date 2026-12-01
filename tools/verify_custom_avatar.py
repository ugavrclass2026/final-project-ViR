import bpy
from pathlib import Path
R=Path(__file__).resolve().parents[1]/'unity/Avatar/Customizable'
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(R/'avatar-player.fbx'))
for style in ['crop','sweep','curls','bob','bun']:
 group=next(o for o in bpy.context.scene.objects if o.name=='Hair_'+style)
 assert len([c for c in group.children if c.type=='MESH'])>0,style
assert next(o for o in bpy.context.scene.objects if o.name=='Body')
assert next(o for o in bpy.context.scene.objects if o.name=='Head')
assert not any(o.type=='ARMATURE' for o in bpy.context.scene.objects)
for o in bpy.context.scene.objects:
 if o.type=='MESH':assert o.data.uv_layers,o.name
print('FBX_ROUND_TRIP_OK all hair choices, UVs, Body/Head, and no added skeleton')
