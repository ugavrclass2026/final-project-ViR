(() => {
const { OPTIONS, normalizeAvatar } = window.ViRAvatarModel;
// Shared sphere geometry: outward winding, smooth normals, reusable in GLB.
const positions = [], normals = [], indices = [];
const columns = 16, rows = 12;
for (let y = 0; y <= rows; y++) for (let x = 0; x <= columns; x++) {
  const phi = Math.PI * y / rows, theta = Math.PI * 2 * x / columns;
  const nx = Math.sin(phi) * Math.cos(theta), ny = Math.cos(phi), nz = Math.sin(phi) * Math.sin(theta);
  positions.push(nx, ny, nz);
  normals.push(nx, ny, nz);
}
for (let y = 0; y < rows; y++) for (let x = 0; x < columns; x++) {
  const a = y * (columns + 1) + x, b = a + columns + 1;
  if (y > 0) indices.push(a, a + 1, b);
  if (y < rows - 1) indices.push(b, a + 1, b + 1);
}
const geometry = { positions: new Float32Array(positions), normals: new Float32Array(normals), indices: new Uint16Array(indices), min:[-1,-1,-1], max:[1,1,1] };
// Two hemispheres separated by a straight cylinder. Duplicate the equator so
// the side wall has radial normals at both ends rather than a rounded taper.
const cp = [], cn = [], ci = [];
const ringAngles = Array.from({length:rows+2}, (_, i) => Math.PI * (i <= rows/2 ? i : i-1) / rows);
for (let y=0; y<ringAngles.length; y++) for (let x=0; x<=columns; x++) {
  const phi=ringAngles[y], theta=2*Math.PI*x/columns;
  const nx=Math.sin(phi)*Math.cos(theta), ny=Math.cos(phi), nz=Math.sin(phi)*Math.sin(theta);
  cp.push(nx, ny + (y<=rows/2 ? 1 : -1), nz); cn.push(nx,ny,nz);
}
for(let y=0;y<ringAngles.length-1;y++) for(let x=0;x<columns;x++) {
  const a=y*(columns+1)+x,b=a+columns+1;
  if(y>0)ci.push(a,a+1,b);
  if(y<ringAngles.length-2)ci.push(b,a+1,b+1);
}
// Capped cylinder with separate rim vertices for crisp, flat end normals.
const yp=[], yn=[], yi=[];
for (const y of [1,-1]) for(let x=0;x<=columns;x++) {
  const theta=2*Math.PI*x/columns, nx=Math.cos(theta), nz=Math.sin(theta);
  yp.push(nx,y,nz); yn.push(nx,0,nz);
}
for(let x=0;x<columns;x++) {const a=x,b=x+columns+1;yi.push(a,a+1,b,b,a+1,b+1);}
for(const y of [1,-1]) {
  const center=yp.length/3;yp.push(0,y,0);yn.push(0,y,0);
  for(let x=0;x<=columns;x++) {const t=2*Math.PI*x/columns;yp.push(Math.cos(t),y,Math.sin(t));yn.push(0,y,0);}
  for(let x=0;x<columns;x++) {
    const a=center+1+x,b=a+1;
    if(y===1)yi.push(center,b,a);else yi.push(center,a,b);
  }
}
const geometries = { cylinder:{positions:new Float32Array(yp),normals:new Float32Array(yn),indices:new Uint16Array(yi),min:[-1,-1,-1],max:[1,1,1]}, sphere:geometry, capsule:{positions:new Float32Array(cp),normals:new Float32Array(cn),indices:new Uint16Array(ci),min:[-1,-2,-1],max:[1,2,1]} };
// The supplied FBX is bundled as classic-script data so file:// previews work.
if (window.ViRImportedAvatar) for (const part of window.ViRImportedAvatar.parts) {
  const p=part.positions, min=[0,1,2].map(k=>Math.min(...p.filter((_,i)=>i%3===k))), max=[0,1,2].map(k=>Math.max(...p.filter((_,i)=>i%3===k)));
  geometries['imported_'+part.name]={positions:new Float32Array(p),normals:new Float32Array(part.normals),indices:new Uint16Array(part.indices),uv:new Float32Array(part.uv),min,max};
}
// Procedural face/hair have their own UVs; imported body parts retain their atlas.
for(const g of Object.values(geometries)) if(!g.uv) {
  const uv=[];
  for(let i=0;i<g.positions.length;i+=3) {
    const [x,y,z]=g.positions.slice(i,i+3);
    uv.push(.5+Math.atan2(z,x)/(2*Math.PI),(y-g.min[1])/(g.max[1]-g.min[1]));
  }
  g.uv=new Float32Array(uv);
}
function color(hex) { return hex.match(/\w\w/g).map(v => { const c = parseInt(v, 16) / 255; return c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4; }); }
function buildAvatar(value) {
  const settings = normalizeAvatar(value), nodes = [], materials = [];
  const palette = { skin: OPTIONS.skin[settings.skin], hair: OPTIONS.hair[settings.hair], eyes: OPTIONS.eyes[settings.eyes], shirt: OPTIONS.shirt[settings.shirt], pants:'#3d454b', shoes:'#29332f', white:'#ffffff', dark:'#292424', mouth:'#754b3e' };
  for (const [name, hex] of Object.entries(palette)) materials.push({ name, color:color(hex) });
  const add = (name, parent, translation, scale, material, shape = 'sphere') => {
    const index = nodes.length;
    nodes.push({name, translation, scale, children:[], ...(material ? {material:Object.keys(palette).indexOf(material),shape} : {})});
    if (parent !== null) nodes[parent].children.push(index);
    return index;
  };
  const root = add('AvatarRoot', null, [0,0,0], [1,1,1]);
  const h = settings.height / 100;
  const body = add('Body', root, [0,0,0], [1,h,1]);
  add('Torso',body,[0,.65,0],[.22,.25,.145],'shirt','cylinder');
  add('Neck',body,[0,.945,0],[.085,.10,.08],'skin');
  for (const [side, x] of [['Left',.087],['Right',-.087]]) {
    const leg = add(side+'Leg',body,[x,.31,0],[1,1,1]);
    add(side+'Trouser',leg,[0,-.09,0],[.088,.09,.09],'pants','capsule');
    add(side+'Shoe',leg,[0,-.245,.045],[.087,.065,.15],'shoes');
    // Independent tracking pivots; the Unity adapter connects shoulders to hands.
    const hand = add(side+'Hand',root,[Math.sign(x)*.285,.45*h,.015],[1,1,1]);
    add(side+'Mitten',hand,[0,0,0],[.085,.10,.075],'skin');
    add(side+'Thumb',hand,[-Math.sign(x)*.055,.015,.04],[.037,.05,.04],'skin');
    add(side+'Shoulder',body,[Math.sign(x)*.235,.85,0],[1,1,1]);
    add(side+'Arm',root,[Math.sign(x)*.27,.65*h,.008],[.065,.10*h,.065],'skin','capsule');
    add(side+'Sleeve',body,[Math.sign(x)*.235,.82,0],[.095,.065,.12],'shirt','capsule');
  }
  const head = add('Head',root,[0,1.17*h,0],[1,1,1]);
  add('Face',head,[0,0,0],[.30,.285,.265],'skin');
  add('LeftEar',head,[.295,-.015,0],[.052,.075,.055],'skin');
  add('RightEar',head,[-.295,-.015,0],[.052,.075,.055],'skin');
  for (const x of [-.13,.13]) {
    add('EyeWhite',head,[x,.025,.24],[.069,.069,.028],'white');
    add('Iris',head,[x,.023,.265],[.045,.045,.014],'eyes');
    add('Pupil',head,[x,.023,.277],[.026,.026,.009],'dark');
    add('EyeGlint',head,[x-.01,.043,.284],[.010,.010,.005],'white');
    add('Brow',head,[x,.125,.239],[.059,.012,.012],'hair');
  }
  add('Nose',head,[0,-.044,.269],[.036,.044,.042],'skin');
  for (let i = 0; i < 7; i++) {
    const x = (i-3)*.017;
    add('Smile',head,[x,-.138+Math.pow(x/.07,2)*.025,.234],[.012,.009,.009],'mouth');
  }
  const style = settings.hairstyle;
  if (style !== 'none') {
    add('HairCap',head,[0,.174,-.022],[.305,.145,.259],'hair');
    // Hair remains behind the face; fringe is modeled separately.
    add('HairBack',head,[0,.045,-.19],[.28,style==='bob'?.28:.18,.12],'hair');
    if (style==='curls') {
      for (let i=0;i<9;i++) { const t=i*Math.PI/8; add('Curl',head,[Math.cos(t)*.255,.17+Math.sin(t)*.12,.09],[.087,.084,.09],'hair'); }
    } else {
      for (let i=0;i<5;i++) {
        const x=(i-2)*.105;
        add('Fringe',head,[x,.19-(style==='sweep'?(i*.022):0),.17],[.09,style==='sweep'?.09:.065,.09],'hair');
      }
    }
    if (style==='bob') for (const x of [-.26,.26]) add('BobSide',head,[x,-.04,-.015],[.065,.24,.20],'hair');
    if (style==='bun') add('HairBun',head,[0,.30,-.17],[.13,.13,.13],'hair');
  }
  if(window.ViRImportedAvatar) {
    const source=window.ViRImportedAvatar;
    const features=nodes[head].children.map(i=>nodes[i]).filter(n=>!['Face','LeftEar','RightEar'].includes(n.name));
    nodes.length=0;
    const r=add('AvatarRoot',null,[0,0,0],[1,1,1]);
    const b=add('Body',r,[0,0,0],[1,h,1]);
    const hd=add('Head',r,[source.headCenter[0],source.headCenter[1]*h,source.headCenter[2]],[1,1,1]);
    for(const part of source.parts) {
      const onHead=['head','ears'].includes(part.name);
      const t=part.translation.map((v,i)=>onHead?v-source.headCenter[i]:v);
      add('Imported_'+part.name,onHead?hd:b,t,[1,1,1],part.role,'imported_'+part.name);
    }
    for(const n of features) {
      const t=n.translation.map(v=>v*.85);
      if(/Eye|Iris|Pupil|Brow|Nose|Smile/.test(n.name))t[2]+=.026;
      add(n.name,hd,t,n.scale.map(v=>v*.85),Object.keys(palette)[n.material],n.shape);
    }
  }
  return {nodes, materials, geometry, geometries, settings};
}
function exportGLB(value) {
  const model = buildAvatar(value);
  const chunks = [], views = [], accessors = [];
  let length=0;
  function buffer(data, target, type, componentType, min, max) {
    const bytes = new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
    views.push({buffer:0,byteOffset:length,byteLength:bytes.length,target});
    chunks.push({offset:length,bytes}); length += (bytes.length+3)&~3;
    accessors.push({bufferView:views.length-1,componentType,count:data.length/({VEC3:3,VEC2:2}[type]||1),type,...(min?{min,max}:{})});
    return accessors.length-1;
  }
  const attributes = Object.entries(geometries).map(([shape, g]) => ({shape,
    pos:buffer(g.positions,34962,'VEC3',5126,g.min,g.max),
    normal:buffer(g.normals,34962,'VEC3',5126),uv:buffer(g.uv,34962,'VEC2',5126),index:buffer(g.indices,34963,'SCALAR',5123)}));
  const meshIndex = n => attributes.findIndex(a=>a.shape===n.shape)*model.materials.length+n.material;
  const doc={asset:{version:'2.0',generator:'ViR procedural arcade avatar'},scene:0,scenes:[{nodes:[0]}],
    nodes:model.nodes.map(n=>({name:n.name,translation:n.translation,scale:n.scale,...(n.children.length?{children:n.children}:{}),...(n.material!==undefined?{mesh:meshIndex(n)}:{})})),
    meshes:attributes.flatMap(a=>model.materials.map((m,i)=>({name:a.shape+'_'+m.name,primitives:[{attributes:{POSITION:a.pos,NORMAL:a.normal,TEXCOORD_0:a.uv},indices:a.index,material:i}]}))),
    materials:model.materials.map(m=>({name:m.name,pbrMetallicRoughness:{baseColorFactor:[...m.color,1],metallicFactor:0,roughnessFactor:.85}})),
    buffers:[{byteLength:length}],bufferViews:views,accessors,extras:{avatar:model.settings,units:'meters',forward:'+Z',rig:window.ViRImportedAvatar?'unrigged supplied FBX with separate appearance features':'rigid parts; Head, LeftHand, RightHand tracking pivots'}};
  const json=new TextEncoder().encode(JSON.stringify(doc)), jsonLength=(json.length+3)&~3;
  const out=new ArrayBuffer(12+8+jsonLength+8+length), view=new DataView(out), bytes=new Uint8Array(out);
  [0x46546c67,2,out.byteLength,jsonLength,0x4e4f534a].forEach((v,i)=>view.setUint32(i*4,v,true));
  bytes.fill(32,20,20+jsonLength); bytes.set(json,20);
  view.setUint32(20+jsonLength,length,true); view.setUint32(24+jsonLength,0x004e4942,true);
  for(const c of chunks) bytes.set(c.bytes,28+jsonLength+c.offset);
  return out;
}

class AvatarPreview {
  constructor(canvas) {
    this.canvas=canvas; this.yaw=.24; this.pitch=.08;
    const gl=this.gl=canvas.getContext('webgl',{antialias:true,alpha:false});
    if(!gl) throw new Error('3D preview needs WebGL. You can still customize and export the model.');
    const shader=(type,source)=>{const s=gl.createShader(type);gl.shaderSource(s,source);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));return s;};
    const program=this.program=gl.createProgram();
    gl.attachShader(program,shader(gl.VERTEX_SHADER,`attribute vec3 position; attribute vec3 normal; uniform vec3 offset; uniform vec3 size; uniform vec2 turn; uniform float aspect; varying vec3 n;
      vec3 rotate(vec3 p) { float c=cos(turn.x),s=sin(turn.x);p=vec3(c*p.x+s*p.z,p.y,-s*p.x+c*p.z);c=cos(turn.y);s=sin(turn.y);return vec3(p.x,c*p.y-s*p.z,s*p.y+c*p.z); }
      void main(){vec3 p=rotate(position*size+offset-vec3(0.,.78,0.));gl_Position=vec4(p.x/(.98*aspect),p.y/.98,-p.z/4.,1.);n=rotate(normal/size);}`));
    gl.attachShader(program,shader(gl.FRAGMENT_SHADER,`precision mediump float; uniform vec3 color; varying vec3 n; void main(){float light=.48+.52*max(dot(normalize(n),normalize(vec3(-.5,.8,1.))),0.);vec3 c=color*light;gl_FragColor=vec4(pow(c,vec3(1./2.2)),1.);}`));
    gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));gl.useProgram(program);
    this.resources=[];this.buffers={};
    for(const [shape,g] of Object.entries(geometries)) {
      const make=(target,data)=>{const b=gl.createBuffer();gl.bindBuffer(target,b);gl.bufferData(target,data,gl.STATIC_DRAW);this.resources.push(b);return b;};
      this.buffers[shape]={position:make(gl.ARRAY_BUFFER,g.positions),normal:make(gl.ARRAY_BUFFER,g.normals),indices:make(gl.ELEMENT_ARRAY_BUFFER,g.indices),count:g.indices.length};
    }
    this.uniforms={};for(const key of ['offset','size','turn','aspect','color']) this.uniforms[key]=gl.getUniformLocation(program,key);
    gl.enable(gl.DEPTH_TEST);gl.enable(gl.CULL_FACE);gl.clearColor(.898,.929,.859,1);
    canvas.addEventListener('pointerdown',e=>{this.drag=[e.clientX,e.clientY];canvas.setPointerCapture(e.pointerId);});
    canvas.addEventListener('pointermove',e=>{if(!this.drag)return;this.yaw+=(e.clientX-this.drag[0])*.012;this.pitch=Math.max(-.5,Math.min(.5,this.pitch+(e.clientY-this.drag[1])*.008));this.drag=[e.clientX,e.clientY];this.draw();});
    canvas.addEventListener('pointerup',()=>this.drag=null);canvas.addEventListener('pointercancel',()=>this.drag=null);
    canvas.addEventListener('keydown',e=>{if(!['ArrowLeft','ArrowRight','ArrowUp','ArrowDown','Home'].includes(e.key))return;e.preventDefault();if(e.key==='Home'){this.yaw=.24;this.pitch=.08;}else if(e.key==='ArrowLeft')this.yaw-=.15;else if(e.key==='ArrowRight')this.yaw+=.15;else this.pitch=Math.max(-.5,Math.min(.5,this.pitch+(e.key==='ArrowUp'?-.1:.1)));this.draw();});
    canvas.addEventListener('webglcontextlost',e=>{e.preventDefault();});
    canvas.addEventListener('webglcontextrestored',()=>{window.location.reload();});
    this.resize=new ResizeObserver(()=>this.draw());this.resize.observe(canvas);
  }
  update(value){this.model=buildAvatar(value);this.draw();}
  draw(){
    if(!this.model)return;
    const {canvas,gl,uniforms:u}=this, ratio=Math.min(window.devicePixelRatio||1,2);
    const w=Math.max(1,Math.round(canvas.clientWidth*ratio)),h=Math.max(1,Math.round(canvas.clientHeight*ratio));
    if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h;}
    gl.viewport(0,0,w,h);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);gl.useProgram(this.program);
    gl.uniform2f(u.turn,this.yaw,this.pitch);gl.uniform1f(u.aspect,w/h);
    const walk=(i,t=[0,0,0],s=[1,1,1])=>{const n=this.model.nodes[i],offset=n.translation.map((v,k)=>t[k]+v*s[k]),size=n.scale.map((v,k)=>v*s[k]);
      if(n.material!==undefined){
        const buffers=this.buffers[n.shape];
        for(const name of ['position','normal']) {gl.bindBuffer(gl.ARRAY_BUFFER,buffers[name]);const loc=gl.getAttribLocation(this.program,name);gl.enableVertexAttribArray(loc);gl.vertexAttribPointer(loc,3,gl.FLOAT,false,0,0);}
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,buffers.indices);
        gl.uniform3fv(u.offset,offset);gl.uniform3fv(u.size,size);gl.uniform3fv(u.color,this.model.materials[n.material].color);gl.drawElements(gl.TRIANGLES,buffers.count,gl.UNSIGNED_SHORT,0);}
      n.children.forEach(child=>walk(child,offset,size));};walk(0);
  }
  dispose(){this.resize.disconnect();for(const b of this.resources)this.gl.deleteBuffer(b);this.gl.deleteProgram(this.program);}
}
window.ViRAvatar3D=Object.freeze({buildAvatar,exportGLB,AvatarPreview});
})();
