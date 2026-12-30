// Skinning layout and native clip playback from the original grenade workbench.
// Only the projection and presentation use these poses; the motor owns release physics.
// Keep mesh and pose samplers separate from the map pass (units 0¨C2).
const poseUnit = 8;
const channels = ["colorMap","normalMap","ormMap","occlusionMap"];
const attributes = [
  ["position",3,0],["normal",3,12],["uv",2,24],
  ["tangent",4,32],["joints",4,48],["weights",4,64]
];
const cross = (a,b) => [a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
const unit = a => {const length=Math.hypot(...a)||1; return a.map(x=>x/length);};
const clamp = (x,min,max) => Math.max(min,Math.min(max,x));

function makeProgram(gl){
  const program=gl.createProgram();
  for(const [type,source] of [[gl.VERTEX_SHADER,`#version 300 es
    precision highp float;precision highp int;
    in vec3 position,normal;in vec2 uv;in vec4 tangent,joints,weights;
    uniform sampler2D poses;uniform int boneOffset;
    uniform vec3 eye,right,up,back;
    uniform float aspect;uniform vec3 offset;
    out vec2 texcoord;out vec3 worldNormal,worldTangent,worldPosition;out float handedness;
    mat4 pose(int b){int x=(b+boneOffset)*4;return mat4(texelFetch(poses,ivec2(x,0),0),texelFetch(poses,ivec2(x+1,0),0),texelFetch(poses,ivec2(x+2,0),0),texelFetch(poses,ivec2(x+3,0),0));}
    vec3 world(vec3 v){return right*v.x+up*v.y+back*v.z;}
    vec3 camera(vec3 p){return vec3(-p.y,p.z,-p.x);}
    void main(){
      mat4 skin=pose(int(joints.x))*weights.x+pose(int(joints.y))*weights.y+pose(int(joints.z))*weights.z+pose(int(joints.w))*weights.w;
      vec3 p=camera((skin*vec4(position,1.0)).xyz+offset);
      gl_Position=vec4(p.x/(.505881*aspect),p.y/.505881,-1.0002*p.z-.20002,-p.z);
      worldNormal=world(camera(mat3(skin)*normal));worldTangent=world(camera(mat3(skin)*tangent.xyz));handedness=tangent.w;
      worldPosition=eye+world(p);texcoord=uv;
    }`],[gl.FRAGMENT_SHADER,`#version 300 es
    precision highp float;
    uniform sampler2D colorMap,normalMap,ormMap,occlusionMap;
    uniform vec4 color;uniform bool additive;uniform float opacity;
    in vec2 texcoord;in vec3 worldNormal,worldTangent,worldPosition;in float handedness;out vec4 pixel;
    uniform vec3 eye;
    const vec3 sunDir=vec3(.505,-.350,.789);
    const vec3 sunColor=vec3(1.52,1.33,1.03);
    vec3 ambientLight(vec3 n){
      return mix(vec3(.29,.24,.21),vec3(.56,.63,.77),.5+.5*n.z);
    }
    vec3 displayColor(vec3 rgb){
      return pow(max(vec3(0.),rgb*1.18/(1.+.35*rgb)),vec3(1./2.2));
    }
    void main(){
      vec4 albedo=texture(colorMap,texcoord);vec3 base=albedo.rgb*color.rgb;
      vec3 normalData=texture(normalMap,texcoord).rgb,orm=texture(ormMap,texcoord).rgb;
      vec3 n=normalize(worldNormal),t=normalize(worldTangent-n*dot(n,worldTangent)),b=cross(n,t)*handedness;
      vec3 mapNormal=normalData*2.0-1.0;
      n=normalize(mat3(t,b,n)*mapNormal);
      float rough=clamp(orm.g,.12,1.0),metal=orm.b,ao=texture(occlusionMap,texcoord).r;
      vec3 v=normalize(eye-worldPosition),h=normalize(sunDir+v);
      float diffuse=max(dot(n,sunDir),0.0),power=mix(128.0,4.0,rough*rough);
      vec3 f0=mix(vec3(.04),base,metal),fresnel=f0+(1.0-f0)*pow(1.0-max(dot(v,h),0.0),5.0);
      vec3 lit=base*ambientLight(n)*mix(.6,1.0,ao)*(1.0-metal*.65);
      lit+=sunColor*(base*(1.0-metal)*diffuse+fresnel*pow(max(dot(n,h),0.0),power)*(1.0-rough*.65));
      pixel=vec4(displayColor(additive?base:lit),albedo.a*color.a*opacity);
    }`]]){
    const shader=gl.createShader(type);gl.shaderSource(shader,source);gl.compileShader(shader);
    if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS)){
      const message=gl.getShaderInfoLog(shader);
      gl.deleteShader(shader);
      gl.deleteProgram(program);
      throw Error(message);
    }
    gl.attachShader(program,shader);gl.deleteShader(shader);
  }
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program,gl.LINK_STATUS)) {
    const message=gl.getProgramInfoLog(program);
    gl.deleteProgram(program);
    throw Error(message);
  }
  return program;
}

async function fetchAsset(name) {
  const response=await fetch("/viewmodel/"+encodeURIComponent(name),{cache:"no-store"});
  if (!response.ok) throw Error(name+": "+await response.text());
  return response;
}

// Resolve and decode everything before touching the active scene's GL bindings.
async function load() {
  const manifest=await (await fetchAsset("manifest.json")).json();
  const {animations,materials}=manifest;
  const [mesh,...poses]=await Promise.all(["mesh",...Object.keys(animations)]
    .map(async key=>(await fetchAsset(key+".bin")).arrayBuffer()));
  for (const [i,[kind,a]] of Object.entries(animations).entries()) {
    if (poses[i].byteLength!==a.bones*a.frames*64) throw Error("Invalid pose data: "+kind);
    a.poses=new Float32Array(poses[i]);
    a.current=new Float32Array(a.bones*16);
    a.from=new Float32Array(a.current.length);
  }
  const images=new Map();
  const names=new Set(materials.flatMap(m=>channels.map(c=>m[c])).filter(Boolean));
  const decoded=await Promise.allSettled([...names].map(async name=>{
    const options={premultiplyAlpha:"none",colorSpaceConversion:"none",imageOrientation:"none"};
    const bitmap=await createImageBitmap(await (await fetchAsset(name)).blob(),options);
    images.set(name,bitmap);
  }));
  const failed=decoded.find(result=>result.status==="rejected");
  if (failed) {
    for (const bitmap of images.values()) bitmap.close();
    throw failed.reason;
  }
  return {...manifest,images,mesh};
}

function clipTiming(animations,kind,strength) {
  const {clips}=animations[kind];
  const shot=clips[strength===0?"throw_underhand":"throw_overhand"];
  const durations=Object.fromEntries(Object.entries(clips).map(([name,c])=>[name,c.duration]));
  const draw=Math.min(durations.draw,.5);
  const pull=Math.min(durations.pullpin,kind==="molotov" ? .6 : .5);
  const mark=shot.events.find(e=>e.className==="CNmSoundEvent" && e.id?.endsWith(".Throw"));
  if (!mark) throw Error("Missing release marker: "+kind);
  // Align the visual cue with the 100 ms scheduling gate without moving the physics tick.
  const release=.1,throwLead=release-mark.startTime;
  return {...durations,draw,pull,release,throwLead,throw:shot.duration+throwLead,
    drawRate:durations.draw/draw,pullRate:durations.pullpin/pull};
}

export async function createViewmodel(gl) {
  const {models,materials,animations,mesh,images}=await load();
  const owned={textures:[],buffers:[],vaos:[]};
  let program,loc;
  function dispose(){
    for (const vao of owned.vaos) gl.deleteVertexArray(vao);
    for (const buffer of owned.buffers) gl.deleteBuffer(buffer);
    for (const tex of owned.textures) gl.deleteTexture(tex);
    if (program) gl.deleteProgram(program);
  }
  function createTexture(){
    const tex=gl.createTexture();
    owned.textures.push(tex);
    gl.bindTexture(gl.TEXTURE_2D,tex);
    return tex;
  }
  function texture(bitmap,srgb) {
    const tex=createTexture();
    if (Array.isArray(bitmap))
      gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA8,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(bitmap));
    else
      gl.texImage2D(gl.TEXTURE_2D,0,srgb?gl.SRGB8_ALPHA8:gl.RGBA8,gl.RGBA,gl.UNSIGNED_BYTE,bitmap);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.generateMipmap(gl.TEXTURE_2D);
    return tex;
  }

  function makeMeshes(){
    const vertices=gl.createBuffer(),indices=gl.createBuffer();
    owned.buffers.push(vertices,indices);
    gl.bindBuffer(gl.ARRAY_BUFFER,vertices);
    gl.bufferData(gl.ARRAY_BUFFER,mesh,gl.STATIC_DRAW);
    let uploaded=false;
    for (const model of Object.values(models)) {
      for (const part of model.meshes) {
        part.vao=gl.createVertexArray();
        owned.vaos.push(part.vao);
        gl.bindVertexArray(part.vao);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,indices);
        if (!uploaded) {
          gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,mesh,gl.STATIC_DRAW);
          uploaded=true;
        }
        for (const [name,size,offset] of attributes) {
          const a=gl.getAttribLocation(program,name);
          gl.enableVertexAttribArray(a);
          gl.vertexAttribPointer(a,size,gl.FLOAT,false,80,part.offset+offset);
        }
      }
    }
  }

  const prevVao=gl.getParameter(gl.VERTEX_ARRAY_BINDING);
  const prevBuffer=gl.getParameter(gl.ARRAY_BUFFER_BINDING);
  const prevTex=gl.getParameter(gl.TEXTURE_BINDING_2D);
  const timings=new Map();
  try {
    program=makeProgram(gl);
    const uniforms=["eye","right","up","back","poses","boneOffset","aspect","offset",
      "color","additive","opacity",...channels];
    loc=Object.fromEntries(uniforms.map(name=>[name,gl.getUniformLocation(program,name)]));
    const white=texture([255,255,255,255]);
    const defaults=[white,texture([128,128,255,255]),texture([255,190,0,255]),white];
    const textures=new Map();
    for (const m of materials) {
      m.textures=channels.map((channel,i)=>{
        const name=m[channel];
        if (!name) return defaults[i];
        const key=(i===0?"color:":"linear:")+name;
        if (!textures.has(key)) textures.set(key,texture(images.get(name),i===0));
        return textures.get(key);
      });
    }
    makeMeshes();
    for (const [kind,a] of Object.entries(animations)) {
      a.texture=createTexture();
      gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA32F,a.bones*4,1,0,gl.RGBA,gl.FLOAT,null);
      gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
      gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
      for (const strength of [0,.5,1]) timings.set(kind+":"+strength,clipTiming(animations,kind,strength));
    }
  } catch (error) {
    dispose();
    throw error;
  } finally {
    gl.bindVertexArray(prevVao);
    gl.bindBuffer(gl.ARRAY_BUFFER,prevBuffer);
    gl.bindTexture(gl.TEXTURE_2D,prevTex);
    for (const bitmap of images.values()) bitmap.close();
    images.clear();
  }
  const timing=(kind,strength=1)=>timings.get(kind+":"+strength);

  let lastKind,lastClip,lastYaw,lastPitch,lastClock,swayX,swayY,stride,bob,landing;
  let wasGrounded,fallSpeed,blendStart;
  function reset(){ lastKind=lastClip=null; }
  reset();

  function updatePose(model) {
    const {pose,kind,clock,yaw,pitch,grounded,speed=0,velocity}=model;
    const a=animations[kind],clip=a.clips[pose.clip];
    const key=pose.clip+":"+(pose.started??0);
    if (kind!==lastKind || clock<lastClock) {
      lastKind=kind;
      lastClip=key;
      lastYaw=yaw;
      lastPitch=pitch;
      lastClock=clock;
      blendStart=-Infinity;
      wasGrounded=grounded;
      swayX=swayY=stride=bob=landing=fallSpeed=0;
    } else if (key!==lastClip) {
      a.from.set(a.current);
      lastClip=key;
      blendStart=clock;
    }
    const age=Math.max(0,pose.age);
    const phase=clip.duration>0?(pose.loop?age%clip.duration:Math.min(age,clip.duration))/clip.duration:0;
    const frame=phase*(clip.frames-1);
    const i0=Math.floor(frame),i1=Math.min(clip.frames-1,i0+1);
    const lo=(clip.start+i0)*a.current.length,hi=(clip.start+i1)*a.current.length;
    const f=frame-i0;
    const t=clamp((clock-blendStart)/(pose.clip.startsWith("throw_") ? .045 : .085),0,1);
    const smooth=t*t*(3-2*t);
    for (let i=0;i<a.current.length;i++){
      const target=a.poses[lo+i]*(1-f)+a.poses[hi+i]*f;
      a.current[i]=a.from[i]+(target-a.from[i])*smooth;
    }

    // Gait is distance-based. In the air the arms lag the body, then settle on landing.
    const dt=clamp(clock-lastClock,0,.08), damping=1-Math.exp(-dt*16);
    const turn=(yaw-lastYaw)-360*Math.round((yaw-lastYaw)/360);
    const vz=velocity?.[2]??0;
    if (grounded && !wasGrounded) landing=clamp(-fallSpeed/450,0,.85);
    if (!grounded) fallSpeed=vz;
    wasGrounded=grounded;
    landing*=Math.exp(-dt*13);
    stride+=grounded?dt*speed*.051:0;
    bob+=(grounded?clamp(speed/245,0,1)-bob:-bob)*damping;
    swayX+=(clamp(-turn*.035,-.55,.55)-swayX)*damping;
    swayY+=(clamp((pitch-lastPitch)*.035-vz*.0018,-.68,.68)-swayY)*damping;
    lastClock=clock; lastYaw=yaw; lastPitch=pitch;
    gl.uniform3f(loc.offset,5,-2+swayX+Math.sin(stride)*.24*bob,
      -2+swayY+Math.sin(2*stride)*.19*bob-landing-(pose.lower??0)*18);
    gl.activeTexture(gl.TEXTURE0+poseUnit);
    gl.bindTexture(gl.TEXTURE_2D,a.texture);
    gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,a.bones*4,1,gl.RGBA,gl.FLOAT,a.current);
  }
  function drawModel(model,boneOffset){
    gl.uniform1i(loc.boneOffset,boneOffset);
    for (const mesh of model.meshes) {
      const m=materials[mesh.material];
      gl.uniform4fv(loc.color,m.color);
      gl.uniform1i(loc.additive,!!m.additive);
      gl.uniform1f(loc.opacity,m.opacity??1);
      if (m.transparent) {
        gl.enable(gl.BLEND);
        gl.blendFunc(gl.SRC_ALPHA,m.additive?gl.ONE:gl.ONE_MINUS_SRC_ALPHA);
        gl.depthMask(false);
      } else {
        gl.disable(gl.BLEND);
        gl.depthMask(true);
      }
      for (let i=0;i<channels.length;i++){
        gl.activeTexture(gl.TEXTURE0+poseUnit+1+i);
        gl.bindTexture(gl.TEXTURE_2D,m.textures[i]);
      }
      gl.bindVertexArray(mesh.vao);
      gl.drawElements(gl.TRIANGLES,mesh.count,gl.UNSIGNED_INT,mesh.indexOffset);
    }
  }
  // Last 3D pass. Only the depth attachment is cleared so walls cannot clip the arms.
  function draw(model) {
    if (!model?.pose) return;
    const {eye,forward,up,kind,pose}=model;
    const active=gl.getParameter(gl.ACTIVE_TEXTURE);
    const previousProgram=gl.getParameter(gl.CURRENT_PROGRAM);
    const previousVao=gl.getParameter(gl.VERTEX_ARRAY_BINDING);
    gl.useProgram(program);
    gl.uniform1f(loc.aspect,gl.drawingBufferWidth/gl.drawingBufferHeight);
    gl.uniform1i(loc.poses,poseUnit);
    for(let i=0;i<channels.length;i++)gl.uniform1i(loc[channels[i]],poseUnit+i+1);
    const r=unit(cross(forward,up));
    gl.uniform3fv(loc.eye,eye);
    gl.uniform3fv(loc.right,r);
    gl.uniform3fv(loc.up,cross(r,forward));
    gl.uniform3fv(loc.back,forward.map(x=>-x));
    updatePose(model);
    gl.disable(gl.CULL_FACE);
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(true);
    gl.clear(gl.DEPTH_BUFFER_BIT);
    drawModel(models.arms,0);
    if (pose.weapon!==false) drawModel(models[kind],models.arms.bones);
    gl.bindVertexArray(previousVao);
    gl.useProgram(previousProgram);
    for (let i=0;i<=channels.length;i++) {
      gl.activeTexture(gl.TEXTURE0+poseUnit+i);
      gl.bindTexture(gl.TEXTURE_2D,null);
    }
    gl.activeTexture(active);
    gl.disable(gl.BLEND);
    gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
    gl.depthMask(true);
  }
  return {draw,timing,dispose,reset};
}
