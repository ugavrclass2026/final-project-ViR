const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const ctx=vm.createContext({window:{},TextEncoder});
for(const f of ['avatar-model.js','imported-avatar.js','avatar-3d.js'])vm.runInContext(fs.readFileSync(`${__dirname}/${f}`,'utf8'),ctx);
const source=ctx.window.ViRImportedAvatar;
assert.equal(source.parts.length,10);
assert.equal(new Set(source.parts.map(p=>p.sourcePart)).size,8);
for(const [name,role] of [['arms_shirt','shirt'],['arms_skin','skin'],['torso_pants','pants'],['torso_shirt','shirt']]) assert.equal(source.parts.find(p=>p.name===name).role,role);
for(const p of source.parts){
 const index=p.tile;
 assert.equal(p.positions.length,p.normals.length);assert.equal(p.uv.length,p.positions.length/3*2);
 for(let k=0;k<p.normals.length;k+=3) assert.ok(Math.abs(Math.hypot(...p.normals.slice(k,k+3))-1)<1e-4,'unit normals');
 for(let k=0;k<p.uv.length;k+=2){
  assert.ok(p.uv[k]>=(index%4)/4 && p.uv[k]<=(index%4+1)/4);
  assert.ok(p.uv[k+1]>=Math.floor(index/4)/2 && p.uv[k+1]<=(Math.floor(index/4)+1)/2);
 }
}
for(const hairstyle of Object.keys(ctx.window.ViRAvatarModel.OPTIONS.hairstyle))for(const height of [85,100,115]){
 const model=ctx.window.ViRAvatar3D.buildAvatar({hairstyle,height});
 assert.equal(model.nodes.filter(n=>n.name.startsWith('Imported_')).length,10);
 assert.equal(model.nodes.find(n=>n.name==='Head').scale[1],1);
 const bytes=ctx.window.ViRAvatar3D.exportGLB({hairstyle,height}),v=new DataView(bytes),size=v.getUint32(12,true),doc=JSON.parse(new TextDecoder().decode(new Uint8Array(bytes,20,size)));
 assert.equal(v.getUint32(8,true),bytes.byteLength);
 for(const mesh of doc.meshes)assert.ok(mesh.primitives[0].attributes.TEXCOORD_0!==undefined);
 for(const b of doc.bufferViews)assert.ok(b.byteOffset+b.byteLength<=doc.buffers[0].byteLength);
 if(hairstyle==='none')assert.ok(!model.nodes.some(n=>n.name==='HairCap'));
}
console.log('Passed imported model normals, eight padded UV tiles, preserved parts, and 18 customizable UV-equipped exports.');
