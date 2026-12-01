const fs=require('node:fs'), vm=require('node:vm'), path=require('node:path'), os=require('node:os');
const root=path.resolve(__dirname,'..'), ctx=vm.createContext({window:{},TextEncoder});
for(const f of ['avatar-model.js','imported-avatar.js','avatar-3d.js'])vm.runInContext(fs.readFileSync(path.join(root,'website/avatar',f),'utf8'),ctx);
for(const hairstyle of Object.keys(ctx.window.ViRAvatarModel.OPTIONS.hairstyle)){
 const bytes=Buffer.from(ctx.window.ViRAvatar3D.exportGLB({hairstyle}));
 fs.writeFileSync('/tmp/vir-source-'+hairstyle+'.glb',bytes);
 if(hairstyle==='sweep')fs.writeFileSync(path.join(root,'unity/Avatar/Customizable/avatar-with-features.glb'),bytes);
}
console.log('Exported customized model and temporary hairstyle inputs for Blender packaging.');
