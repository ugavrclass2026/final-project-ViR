const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const context = vm.createContext({ window: {}, TextEncoder });
for (const name of ['avatar-model.js', 'avatar-3d.js']) vm.runInContext(fs.readFileSync(`${__dirname}/${name}`, 'utf8'), context);
const { buildAvatar, exportGLB } = context.window.ViRAvatar3D;
const { OPTIONS } = context.window.ViRAvatarModel;
let checked = 0;
for (const style of Object.keys(OPTIONS.hairstyle)) for (const height of [85,100,115]) {
  const settings = { hairstyle:style,height,skin:'Deep',eyes:'Blue',shirt:'Coral' };
  const model = buildAvatar(settings), binary = exportGLB(settings), view = new DataView(binary);
  assert.equal(view.getUint32(0,true),0x46546c67);
  assert.equal(view.getUint32(4,true),2);
  assert.equal(view.getUint32(8,true),binary.byteLength);
  const size=view.getUint32(12,true), doc=JSON.parse(new TextDecoder().decode(new Uint8Array(binary,20,size)));
  assert.equal(view.getUint32(24+size,true),0x004e4942);
  assert.equal(doc.buffers[0].byteLength,view.getUint32(20+size,true));
  assert.equal(doc.extras.avatar.hairstyle,style);
  for(const pivot of ['AvatarRoot','Body','Head','LeftHand','RightHand']) assert.ok(doc.nodes.find(n=>n.name===pivot));
  const children = doc.nodes.flatMap(n=>n.children||[]);
  assert.equal(new Set(children).size,doc.nodes.length-1);
  assert.equal(children.length,doc.nodes.length-1);
  for(const n of doc.nodes) {
    assert.ok(n.translation.every(Number.isFinite));assert.ok(n.scale.every(v=>Number.isFinite(v)&&v>0));
    if(n.mesh!==undefined) assert.ok(doc.meshes[n.mesh]);
  }
  for(const b of doc.bufferViews) { assert.equal(b.byteOffset%4,0);assert.ok(b.byteOffset+b.byteLength<=doc.buffers[0].byteLength); }
  for (const geometry of Object.values(model.geometries)) {
  const {positions:p, indices:i} = geometry;
  for(let k=0;k<i.length;k+=3) {
    const a=Array.from(p.slice(i[k]*3,i[k]*3+3)),b=Array.from(p.slice(i[k+1]*3,i[k+1]*3+3)),c=Array.from(p.slice(i[k+2]*3,i[k+2]*3+3));
    const u=b.map((v,j)=>v-a[j]),v=c.map((v,j)=>v-a[j]),cross=[u[1]*v[2]-u[2]*v[1],u[2]*v[0]-u[0]*v[2],u[0]*v[1]-u[1]*v[0]];
    assert.ok(cross.reduce((s,v,j)=>s+v*a[j],0)>0,'outward, non-degenerate triangle');
  }
  }
  for (const part of ['LeftArm','RightArm','LeftTrouser','RightTrouser','LeftSleeve','RightSleeve']) {
    const n = model.nodes.find(n=>n.name===part);
    assert.equal(n.shape,'capsule');
    const exported = doc.nodes.find(n=>n.name===part);
    assert.ok(doc.meshes[exported.mesh].name.startsWith('capsule_'));
  }
  // The capsule has two equal-radius equators separated by a straight side.
  const c=model.geometries.capsule;
  assert.equal(c.positions[6*17*3+1],1);
  assert.equal(c.positions[7*17*3+1],-1);
  assert.equal(c.positions[6*17*3],c.positions[7*17*3]);
  checked++;
}
// Height affects body placement without scaling the head itself.
const short=buildAvatar({height:85}),tall=buildAvatar({height:115});
assert.equal(short.nodes.find(n=>n.name==='Face').scale[0],tall.nodes.find(n=>n.name==='Face').scale[0]);
assert.ok(short.nodes.find(n=>n.name==='Head').translation[1]<tall.nodes.find(n=>n.name==='Head').translation[1]);
assert.ok(buildAvatar({hairstyle:'none'}).nodes.every(n=>!n.name.startsWith('Hair')));
console.log(`Passed ${checked} hairstyle/height exports: GLB layout, hierarchy, bounds, winding, and proportions.`);
if(process.argv.includes('--write-example')) fs.writeFileSync(`${__dirname}/../../unity/Avatar/vir-avatar.glb`,Buffer.from(exportGLB({})));
