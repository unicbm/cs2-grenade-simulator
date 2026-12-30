import {createViewmodel} from "./viewmodel.js";
const dot = (a,b) => a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
const sub = (a,b) => a.map((v,i)=>v-b[i]);
const cross = (a,b) => [a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0]];
const unit = a => {const d = Math.hypot(...a) || 1; return a.map(v=>v/d)};
const mix = (a,b,t) => a.map((v,i)=>v+(b[i]-v)*t);
const sun = unit([.52,-.36,.81]);
const lightX = unit(cross(sun,[0,0,1])), lightY = cross(sun,lightX);
const camera = `
  uniform vec3 eye, front, rightDir, upDir;
  uniform vec2 span;
  vec4 project(vec3 p){
    vec3 v=p-eye;
    float d=dot(v,front);
    return vec4(dot(v,rightDir)/span.x,dot(v,upDir)/span.y,d*1.000125-3.0002,d);
  }
`;
const lighting = `
  uniform vec3 sun, lightX, lightY, anchor;
  vec3 light(vec3 p){
    vec3 d=p-anchor;
    return vec3(dot(d,lightX)/3000.,dot(d,lightY)/3000.,-dot(d,sun)/11000.);
  }
`;

function program(gl,vertex,fragment){
  const p=gl.createProgram();
  for(const [type,src] of [[gl.VERTEX_SHADER,vertex],[gl.FRAGMENT_SHADER,fragment]]){
    const shader=gl.createShader(type);
    gl.shaderSource(shader,'#version 300 es\nprecision highp float;\n'+src);
    gl.compileShader(shader);
    if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(shader));
    gl.attachShader(p,shader);
    gl.deleteShader(shader);
  }
  gl.linkProgram(p);
  if(!gl.getProgramParameter(p,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(p));
  const u={};
  for(let i=0;i<gl.getProgramParameter(p,gl.ACTIVE_UNIFORMS);i++){
    const key=gl.getActiveUniform(p,i).name;
    u[key]=gl.getUniformLocation(p,key);
  }
  return {p,u};
}

function programs(gl) {
  const surface=program(gl,camera+`
    layout(location=0) in vec3 position;
    layout(location=1) in vec3 normal;
    layout(location=2) in vec2 uv;
    out vec3 world,n;
    out vec2 tex;
    void main(){world=position;n=normal;tex=uv;gl_Position=project(position);}
  `,lighting+`
    in vec3 world,n;
    in vec2 tex;
    uniform vec3 eye;
    uniform sampler2D albedo, tint;
    uniform highp sampler2DShadow depth;
    uniform vec4 color;
    uniform float cutoff;
    uniform bool ao,unlit,water;
    out vec4 pixel;
    float visibility(vec3 N){
      vec3 p=light(world+N*1.7)*.5+.5;
      float edge=max(abs(p.x-.5),abs(p.y-.5));
      if(edge>=.5)return 1.;
      p.z-=.000065;
      vec2 d=.6/vec2(textureSize(depth,0));
      float v=texture(depth,p+vec3(d,0.))+texture(depth,p-vec3(d,0.))
             +texture(depth,p+vec3(d.x,-d.y,0.))+texture(depth,p+vec3(-d.x,d.y,0.));
      return mix(v*.25,1.,smoothstep(.43,.5,edge));
    }
    void main(){
      vec4 sampleColor=texture(albedo,tex);
      float alpha=cutoff<0.?1.:color.a*sampleColor.a;
      if(alpha<cutoff)discard;
      vec3 diffuse=sampleColor.rgb*mix(vec3(1.),color.rgb,texture(tint,tex).r);
      vec3 N=water?vec3(0.,0.,1.):normalize(n)*(gl_FrontFacing?1.:-1.);
      float facing=max(0.,dot(N,sun));
      float shade=facing>0.?visibility(N):0.;
      vec3 sky=mix(vec3(.245,.205,.176),vec3(.49,.59,.73),N.z*.5+.5);
      vec3 lightColor=sky*(ao?mix(.25,1.,sampleColor.a):1.)+vec3(1.52,1.33,1.03)*shade*facing;
      if(water){
        float fresnel=pow(1.-abs(normalize(eye-world).z),3.);
        diffuse=mix(vec3(.034,.21,.23),vec3(.54,.76,.95),fresnel);
      }
      vec3 rgb=diffuse*(unlit?vec3(1.):lightColor);
      rgb=rgb*1.18/(1.+.35*rgb);
      float haze=1.-exp(-max(0.,distance(eye,world)-850.)*.000032);
      rgb=mix(rgb,vec3(.78,.82,.84),haze);
      vec3 srgb=pow(max(rgb,vec3(0.)),vec3(1./2.2));
      srgb=mix(vec3(dot(srgb,vec3(.2126,.7152,.0722))),srgb,1.13);
      pixel=vec4((srgb-.46)*1.10+.46,alpha);
    }
  `);
  const shadow=program(gl,lighting+`
    layout(location=0) in vec3 position;
    void main(){gl_Position=vec4(light(position),1.);}
  `,'void main(){}');
  const sky=program(gl,`
    out vec2 q;
    void main(){
      q=vec2(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.);
      gl_Position=vec4(q,1.,1.);
    }
  `,camera+`
    uniform vec3 sun;
    in vec2 q;
    out vec4 pixel;
    void main(){
      vec3 ray=normalize(front+rightDir*q.x*span.x+upDir*q.y*span.y);
      vec3 sky=mix(vec3(.91,.93,.96),vec3(.28,.59,.86),pow(max(0.,ray.z),.62));
      float f=max(dot(ray,sun),0.);
      pixel=vec4(sky+vec3(1.,.91,.74)*(.38*pow(f,35.)+.7*pow(f,2600.)),1.);
    }
  `);
  const trace=program(gl,`
    layout(location=0) in vec3 point;
    layout(location=1) in float along;
    out float dist;
    void main(){gl_Position=vec4(point,1.);dist=along;}
  `,`
    in float dist;
    uniform vec4 color;
    uniform bool hidden;
    out vec4 pixel;
    void main(){
      if(hidden&&mod(dist,11.)>6.)discard;
      pixel=color;
    }
  `);
  return {surface,shadow,sky,trace};
}

// CPU ray picking uses the same indexed mesh as the material pass, in Source units.
function picker(chunks,vertices,indices,materials){
  function hit(eye,dir){
    let best=24000;
    const [x,y,z]=eye, [dx,dy,dz]=dir;
    for(const c of chunks){
      if(materials[c.material].alpha==='BLEND')continue;
      let near=1.5,far=best;
      for(let i=0;i<3;i++){
        if(Math.abs(dir[i])<1e-8){
          if(eye[i]<c.min[i]||eye[i]>c.max[i]){far=-1;break;}
        }else{
          const a=(c.min[i]-eye[i])/dir[i],b=(c.max[i]-eye[i])/dir[i];
          near=Math.max(near,Math.min(a,b));far=Math.min(far,Math.max(a,b));
        }
      }
      if(near>far)continue;
      const end=c.offset/4+c.count;
      for(let i=c.offset/4;i<end;i+=3){
        const a=indices[i]*8,b=indices[i+1]*8,d=indices[i+2]*8;
        const ax=vertices[a],ay=vertices[a+1],az=vertices[a+2];
        const bx=vertices[b]-ax,by=vertices[b+1]-ay,bz=vertices[b+2]-az;
        const cx=vertices[d]-ax,cy=vertices[d+1]-ay,cz=vertices[d+2]-az;
        const px=dy*cz-dz*cy,py=dz*cx-dx*cz,pz=dx*cy-dy*cx;
        const det=px*bx+py*by+pz*bz;
        if((!materials[c.material].doubleSided&&det<0)||Math.abs(det)<1e-7)continue;
        const tx=x-ax,ty=y-ay,tz=z-az;
        const u=(tx*px+ty*py+tz*pz)/det;
        if(u<0||u>1)continue;
        const qx=ty*bz-tz*by,qy=tz*bx-tx*bz,qz=tx*by-ty*bx;
        const v=(dx*qx+dy*qy+dz*qz)/det;
        if(v<0||v+u>1)continue;
        const t=(cx*qx+cy*qy+cz*qz)/det;
        if(t>1.5&&t<best)best=t;
      }
    }
    return best===24000?null:best;
  }
  return hit;
}

function textureCache(gl,fetchFile,refresh) {
  const cache=new Map(),loading=new Set(),failed=new Set();
  const white=gl.createTexture();
  const aniso=gl.getExtension('EXT_texture_filter_anisotropic');
  const anisotropy=aniso?Math.min(4,gl.getParameter(aniso.MAX_TEXTURE_MAX_ANISOTROPY_EXT)):1;
  gl.bindTexture(gl.TEXTURE_2D,white);
  gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([255,255,255,255]));
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
  let bytes=0,dead=false,queue=[];
  const limit=384*1024*1024;
  async function upload({name,wrapS,wrapT,mask}){
    loading.add(name);
    let image;
    try {
      const blob=await (await fetchFile(name)).blob();
      const options={premultiplyAlpha:'none',colorSpaceConversion:'none'};
      image=await createImageBitmap(blob,options);
      if(Math.max(image.width,image.height)>768){
        const ratio=768/Math.max(image.width,image.height);
        const small=await createImageBitmap(image,{...options,resizeWidth:Math.max(1,Math.round(image.width*ratio)),resizeHeight:Math.max(1,Math.round(image.height*ratio))});
        image.close();image=small;
      }
      if(dead)return;
      const id=gl.createTexture();
      gl.activeTexture(gl.TEXTURE0);gl.bindTexture(gl.TEXTURE_2D,id);
      gl.texImage2D(gl.TEXTURE_2D,0,mask?gl.RGBA8:gl.SRGB8_ALPHA8,gl.RGBA,gl.UNSIGNED_BYTE,image);
      gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,wrapS||gl.REPEAT);
      gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,wrapT||gl.REPEAT);
      gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
      if(aniso)gl.texParameterf(gl.TEXTURE_2D,aniso.TEXTURE_MAX_ANISOTROPY_EXT,anisotropy);
      gl.generateMipmap(gl.TEXTURE_2D);
      const size=image.width*image.height*16/3;
      cache.set(name,{id,size});bytes+=size;
      while(bytes>limit&&cache.size>1){
        const [key,entry]=cache.entries().next().value;
        bytes-=entry.size;gl.deleteTexture(entry.id);cache.delete(key);
      }
      refresh();
    }catch(e){
      if(!dead){failed.add(name);console.warn('Map texture unavailable:',name,e);}
    }finally{
      image?.close();loading.delete(name);
      pump();
    }
  }
  function pump(){
    while(!dead&&queue.length&&loading.size<5){
      const item=queue.pop();
      if(!failed.has(item.name)&&!cache.has(item.name)&&!loading.has(item.name))void upload(item);
    }
  }
  return {
    visible(chunks,materials){
      const wanted=new Map();let cost=0;
      for(const chunk of chunks){
        const m=materials[chunk.material];
        for(const name of [m.texture,m.tintMask]){
          if(!name||wanted.has(name))continue;
          const entry=cache.get(name);
          cost+=entry?.size??768*768*16/3;
          if(cost>limit*.93)break;
          if(entry){cache.delete(name);cache.set(name,entry);}
          wanted.set(name,{name,mask:name===m.tintMask,wrapS:m.wrapS,wrapT:m.wrapT});
        }
        if(cost>limit*.93)break;
      }
      queue=[...wanted.values()].reverse();
      pump();
    },
    get(name){return cache.get(name)?.id??white;},
    dispose(){dead=true;gl.deleteTexture(white);for(const {id} of cache.values())gl.deleteTexture(id);}
  };
}

export function sample(path,progress,times){
  if(!path?.length)return null;
  if(path.length<2||progress<=0)return path[0];
  if(progress>=1)return path.at(-1);
  const timed=times?.length===path.length;
  const t=progress*(timed?times.at(-1):path.length-1);
  const i=timed?times.findIndex(x=>x>=t):Math.ceil(t);
  if(i<=0)return path[0];
  return mix(path[i-1],path[i],timed?(t-times[i-1])/Math.max(.00001,times[i]-times[i-1]):t-i+1);
}

export async function createScene(canvas,baseUrl,onProgress=()=>{}){
  const gl=canvas.getContext('webgl2',{antialias:true,alpha:false});
  if(!gl)throw Error('WebGL 2 is required. Enable hardware acceleration in your browser.');
  const abort=new AbortController();
  async function fetchFile(file){
    const r=await fetch(baseUrl+file,{signal:abort.signal});
    if(!r.ok)throw Error((await r.text()).slice(0,250)||file+' failed');
    return r;
  }
  const shaders=programs(gl);
  let hands=null;
  async function prepareHands(){
    hands=await createViewmodel(gl);
    textureRevision++;
  }
  // Keep input and release scheduling available on unsupported game builds.
  function timing(kind,strength){
    return hands?.timing(kind,strength) ?? {draw:.5,pull:kind==="molotov" ? .6 : .5,release:.1,
      throw:.85,throwLead:0,drawRate:1,pullRate:1};
  }
  onProgress('Loading local map materials…');
  const {materials,chunks:allChunks,vertexFloats}=await (await fetchFile('scene.json')).json();
  // Additive light-shaft quads have no opaque surface and cannot cast a shadow.
  const chunks=allChunks.filter(c=>!/^lightshaft/i.test(materials[c.material].name));
  onProgress('Loading 3D geometry…');
  const bytes=await (await fetchFile('geometry.bin')).arrayBuffer();
  if(bytes.byteLength<vertexFloats*4)throw Error('Incomplete map geometry');
  const vertices=new Float32Array(bytes,0,vertexFloats),indices=new Uint32Array(bytes,vertexFloats*4);
  const hit=picker(chunks,vertices,indices,materials);
  for(const c of chunks){
    c.center=mix(c.min,c.max,.5);
    c.radius=Math.hypot(...sub(c.max,c.min))*.5;
  }
  const vao=gl.createVertexArray(),traceVao=gl.createVertexArray();
  const vbo=gl.createBuffer(),ibo=gl.createBuffer(),trail=gl.createBuffer();
  gl.bindVertexArray(vao);
  gl.bindBuffer(gl.ARRAY_BUFFER,vbo);gl.bufferData(gl.ARRAY_BUFFER,vertices,gl.STATIC_DRAW);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,ibo);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,indices,gl.STATIC_DRAW);
  for(const [index,size,offset] of [[0,3,0],[1,3,12],[2,2,24]]){
    gl.enableVertexAttribArray(index);
    gl.vertexAttribPointer(index,size,gl.FLOAT,false,32,offset);
  }
  gl.bindVertexArray(traceVao);gl.bindBuffer(gl.ARRAY_BUFFER,trail);
  for(const [i,count,start] of [[0,3,0],[1,1,12]]){
    gl.enableVertexAttribArray(i);
    gl.vertexAttribPointer(i,count,gl.FLOAT,false,16,start);
  }
  const depth=gl.createTexture(),fbo=gl.createFramebuffer();
  const resolution=Math.min(3072,gl.getParameter(gl.MAX_TEXTURE_SIZE));
  gl.bindTexture(gl.TEXTURE_2D,depth);
  gl.texStorage2D(gl.TEXTURE_2D,1,gl.DEPTH_COMPONENT24,resolution,resolution);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_COMPARE_MODE,gl.COMPARE_REF_TO_TEXTURE);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
  gl.bindFramebuffer(gl.FRAMEBUFFER,fbo);
  gl.framebufferTexture2D(gl.FRAMEBUFFER,gl.DEPTH_ATTACHMENT,gl.TEXTURE_2D,depth,0);
  gl.drawBuffers([gl.NONE]);gl.readBuffer(gl.NONE);
  if(gl.checkFramebufferStatus(gl.FRAMEBUFFER)!==gl.FRAMEBUFFER_COMPLETE)throw Error('Shadow map unavailable');
  gl.bindFramebuffer(gl.FRAMEBUFFER,null);
  const hud=document.createElement('canvas'),ctx=hud.getContext('2d');
  Object.assign(hud.style,{position:'absolute',inset:'0',width:'100%',height:'100%',pointerEvents:'none',zIndex:1});
  canvas.after(hud);
  let anchor,eye,front,right,vertical,sx,sy,w,h,frame,last,lastKey,textureRevision=0;
  const textures=textureCache(gl,fetchFile,()=>{
    textureRevision++;
    if(!frame)frame=requestAnimationFrame(()=>{frame=0;if(last)draw(last);});
  });
  function illuminate(u){
    gl.uniform3fv(u.sun,sun);gl.uniform3fv(u.lightX,lightX);gl.uniform3fv(u.lightY,lightY);
    gl.uniform3fv(u.anchor,anchor);
  }
  function cameraUniforms(u){
    if(u.eye)gl.uniform3fv(u.eye,eye);
    gl.uniform3fv(u.front,front);gl.uniform3fv(u.rightDir,right);gl.uniform3fv(u.upDir,vertical);
    gl.uniform2f(u.span,sx,sy);
  }
  function shadowPass(){
    const next=eye.map((v,i)=>Math.round((v+front[i]*700)/960)*960);
    if(anchor&&next.every((v,i)=>v===anchor[i]))return;
    anchor=next;
    gl.bindFramebuffer(gl.FRAMEBUFFER,fbo);
    gl.viewport(0,0,resolution,resolution);
    gl.enable(gl.DEPTH_TEST);gl.depthMask(true);
    gl.disable(gl.CULL_FACE);gl.enable(gl.POLYGON_OFFSET_FILL);gl.polygonOffset(1,1);
    gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.useProgram(shaders.shadow.p);
    illuminate(shaders.shadow.u);
    gl.bindVertexArray(vao);
    for(const c of chunks){
      const m=materials[c.material];
      if(m.unlit||m.overlay||m.water||m.alpha!=='OPAQUE')continue;
      const v=sub(c.center,anchor);
      if(Math.abs(dot(v,lightX))>3000+c.radius||Math.abs(dot(v,lightY))>3000+c.radius)continue;
      gl.drawElements(gl.TRIANGLES,c.count,gl.UNSIGNED_INT,c.offset);
    }
    gl.disable(gl.POLYGON_OFFSET_FILL);
    gl.bindFramebuffer(gl.FRAMEBUFFER,null);
  }
  function mapPass(){
    gl.viewport(0,0,canvas.width,canvas.height);
    gl.disable(gl.DEPTH_TEST);gl.disable(gl.CULL_FACE);gl.disable(gl.BLEND);
    gl.depthMask(true);gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.bindVertexArray(null);
    gl.useProgram(shaders.sky.p);cameraUniforms(shaders.sky.u);gl.uniform3fv(shaders.sky.u.sun,sun);
    gl.drawArrays(gl.TRIANGLES,0,3);
    const visible=[],solid=[],glass=[];
    for(const c of chunks){
      const v=sub(c.center,eye),d=dot(v,front),far=d+c.radius;
      if(far<1.5||d-c.radius>24000||Math.abs(dot(v,right))>far*sx+c.radius||Math.abs(dot(v,vertical))>far*sy+c.radius)continue;
      c.distance=dot(v,v);
      visible.push(c);
      (materials[c.material].alpha==='BLEND'?glass:solid).push(c);
    }
    textures.visible(visible.sort((a,b)=>a.distance-b.distance),materials);
    solid.sort((a,b)=>a.material-b.material);
    glass.sort((a,b)=>b.distance-a.distance);
    const {p,u}=shaders.surface;
    gl.enable(gl.DEPTH_TEST);gl.depthFunc(gl.LESS);
    gl.useProgram(p);cameraUniforms(u);illuminate(u);
    gl.activeTexture(gl.TEXTURE2);gl.bindTexture(gl.TEXTURE_2D,depth);
    gl.uniform1i(u.depth,2);gl.uniform1i(u.tint,1);gl.uniform1i(u.albedo,0);
    gl.bindVertexArray(vao);
    let bound=-1;
    function batch(c){
      if(c.material!==bound){
        bound=c.material;
        const m=materials[bound];
        gl.activeTexture(gl.TEXTURE1);gl.bindTexture(gl.TEXTURE_2D,textures.get(m.tintMask));
        gl.activeTexture(gl.TEXTURE0);gl.bindTexture(gl.TEXTURE_2D,textures.get(m.texture));
        gl.uniform4fv(u.color,m.color);
        gl.uniform1f(u.cutoff,m.alpha==='MASK'?m.cutoff:m.alpha==='BLEND'?0:-1);
        gl.uniform1i(u.water,!!m.water);gl.uniform1i(u.ao,!!m.ambientOcclusion);
        gl.uniform1i(u.unlit,!!m.unlit);
        if(m.doubleSided)gl.disable(gl.CULL_FACE);else gl.enable(gl.CULL_FACE);
        if(m.overlay){gl.enable(gl.POLYGON_OFFSET_FILL);gl.polygonOffset(-1,-1);}
        else gl.disable(gl.POLYGON_OFFSET_FILL);
        gl.blendFunc(gl.SRC_ALPHA,m.additive?gl.ONE:gl.ONE_MINUS_SRC_ALPHA);
      }
      gl.drawElements(gl.TRIANGLES,c.count,gl.UNSIGNED_INT,c.offset);
    }
    solid.forEach(batch);
    gl.enable(gl.BLEND);gl.depthMask(false);
    glass.forEach(batch);
    gl.disable(gl.CULL_FACE);gl.disable(gl.POLYGON_OFFSET_FILL);
    gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
  }
  function project(p){
    if(!p||!eye)return null;
    const v=sub(p,eye),d=dot(v,front);
    if(d<1.5)return null;
    return [(1+dot(v,right)/(d*sx))*w/2,(1-dot(v,vertical)/(d*sy))*h/2,d];
  }
  // Expand in screen coordinates but preserve clip-space depth, including the occluded pass.
  function drawLine(path){
    if(!path||path.length<2)return;
    const data=[];
    let offset=0;
    for(let i=1;i<path.length;i++){
      let a=path[i-1],b=path[i];
      const da=dot(sub(a,eye),front),db=dot(sub(b,eye),front);
      if(da<1.51&&db<1.51)continue;
      if(da<1.51)a=mix(a,b,(1.51-da)/(db-da));
      if(db<1.51)b=mix(b,a,(1.51-db)/(da-db));
      const p=project(a),q=project(b);
      if(!p||!q)continue;
      const dx=q[0]-p[0],dy=q[1]-p[1],len=Math.hypot(dx,dy);
      if(len<.01)continue;
      function point(v,side,t){
        data.push((v[0]-1.8*side*dy/len)*2/w-1,1-(v[1]+1.8*side*dx/len)*2/h,1.000125-3.0002/v[2],t);
      }
      point(p,1,offset);point(p,-1,offset);point(q,1,offset+len);
      point(q,1,offset+len);point(p,-1,offset);point(q,-1,offset+len);
      offset+=len;
    }
    if(!data.length)return;
    const {p,u}=shaders.trace;
    gl.useProgram(p);gl.bindVertexArray(traceVao);gl.bindBuffer(gl.ARRAY_BUFFER,trail);
    gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(data),gl.DYNAMIC_DRAW);
    for(const hidden of [true,false]){
      gl.depthFunc(hidden?gl.GREATER:gl.LEQUAL);
      gl.uniform1i(u.hidden,hidden);gl.uniform4f(u.color,.31,1.,.83,hidden ? .38 : 1);
      gl.drawArrays(gl.TRIANGLES,0,data.length/4);
    }
    gl.depthFunc(gl.LESS);
  }
  function disc(x,y,r,color,border=false){
    ctx.beginPath();ctx.arc(x,y,r,0,2*Math.PI);ctx.fillStyle=color;ctx.fill();
    if(border){ctx.strokeStyle='#102326';ctx.lineWidth=1.7;ctx.stroke();}
  }
  function marker(pos,label,color){
    const p=project(pos);
    if(!p||p[2]<24)return;
    const [x,y]=p;
    disc(x,y,5,color,true);
    ctx.strokeStyle=color;ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(x,y-5);ctx.lineTo(x,y-17);ctx.stroke();
    disc(x,y-28,12,color,true);
    ctx.fillStyle='#092023';ctx.font='bold 14px system-ui';ctx.textAlign='center';ctx.textBaseline='middle';
    ctx.fillText(label,x,y-28);
  }
  function effect(point,kind,time){
    const p=project(point);
    if(!p||time<0)return;
    const [x,y,d]=p,scale=Math.min(h,h/(2*sy*d));
    const radius=Math.min(Math.max(8,scale*140),Math.max(h,w));
    const t=Math.min(1,time*2);
    function glow(x,y,r,color){
      const g=ctx.createRadialGradient(x,y,0,x,y,r);
      g.addColorStop(0,color);g.addColorStop(1,'transparent');disc(x,y,r,g);
    }
    ctx.save();
    if(kind==='smoke'){
      for(let i=0;i<24;i++){
        const a=i*2.4,k=radius*(1-(1-t)**3),r=k*Math.sqrt(i/24)*.67;
        const px=x+r*Math.cos(a),py=y-k*.4+.65*r*Math.sin(a)-Math.sin(i+time)*k*.06;
        glow(px,py,Math.max(.1,k*.73),i%3?'#c6cbd3bf':'#939caac0');
      }
    }else if(kind==='molotov'){
      ctx.globalCompositeOperation='lighter';
      for(let i=0;i<24;i++){
        const dx=radius*Math.cos(2.4*i)*Math.sqrt(i/24)*t;
        const dy=radius*(.28*Math.sin(2.4*i)-.2-.08*Math.sin(time*13+i))*t;
        glow(x+dx,y+dy,radius*.3,'#ff641298');
        glow(x+dx,y+dy+radius*.08,radius*.15,'#ffed87aa');
      }
    }else{
      ctx.globalAlpha=1-t;
      glow(x,y,radius*(.5+t),kind==='flash'?'#fff':'#ff9032');
      ctx.beginPath();ctx.arc(x,y,radius*t,0,2*Math.PI);
      ctx.strokeStyle='#fff';ctx.lineWidth=2;ctx.stroke();
    }
    ctx.restore();
  }
  function draw(state){
    const {a,b,path,progress,kind,bounces,times,timeAfterImpact=0}=state;
    // The controls run on animation frames even while idle. Keep the composited
    // WebGL frame until the view, trajectory, canvas size or a texture changes.
    const key=[state.hands?.clock,state.hands?.kind,state.hands?.phase,state.eye,state.forward,state.up,state.fov,a,b,progress,kind,timeAfterImpact,
      canvas.clientWidth,canvas.clientHeight,window.devicePixelRatio,textureRevision].join('|');
    if(state.pins===last?.pins&&key===lastKey&&(!path?.length&&!last?.path?.length||path===last?.path))return;
    lastKey=key;
    last=state;
    eye=state.eye;front=unit(state.forward);right=unit(cross(front,state.up));vertical=cross(right,front);
    w=canvas.clientWidth;h=canvas.clientHeight;
    if(!w||!h)return;
    const dpi=Math.min(window.devicePixelRatio||1,1.5);
    const width=Math.round(w*dpi),height=Math.round(h*dpi);
    if(hud.width!==width||hud.height!==height||canvas.width!==width||canvas.height!==height){
      canvas.width=hud.width=width;
      canvas.height=hud.height=height;
    }
    ctx.setTransform(dpi,0,0,dpi,0,0);
    ctx.clearRect(0,0,w,h);
    sy=Math.tan(state.fov/2);sx=sy*w/h;
    shadowPass();mapPass();
    drawLine(path);
    gl.depthMask(true);gl.disable(gl.BLEND);
    if (hands && state.hands) {
      hands.draw({...state.hands,eye,forward:front,up:vertical});
    }
    if(Array.isArray(bounces)){
      for(const bounce of bounces){
        const at=project(typeof bounce==='number'?path[bounce]:bounce);
        if(at)disc(at[0],at[1],4,'#fff',true);
      }
    }
    if(path?.length&&progress!=null){
      if(progress>=1)effect(path.at(-1),kind,timeAfterImpact);
      const p=project(sample(path,progress,times));
      if(p)disc(p[0],p[1],6,'#fff8b0',true);
    }
    if(state.pins) for(const [i,{position}] of state.pins.entries()){
      const at=project(position);
      if(!at || at[2]<24) continue;
      const [x,y]=at;
      ctx.save();
      if(state.reverse){
        if(position===a) disc(x,y,14,'white',true);
        disc(x,y,10,'#56e7c7',true);
        ctx.fillStyle='#092023';ctx.font='bold 12px system-ui';ctx.textAlign='center';ctx.textBaseline='middle';
        ctx.fillText(String(i+1),x,y);
      } else {
        if(path.length) ctx.globalAlpha=.5;
        disc(x,y,4,'#ffb760',true);
      }
      ctx.restore();
    }
    if(!state.reverse || !state.pins?.length) marker(a,'A','#56e7c7');marker(b,'B','#ffb760');
  }
  function dispose(){
    hands?.dispose();
    last=null;cancelAnimationFrame(frame);abort.abort();textures.dispose();hud.remove();
    for(const {p} of Object.values(shaders))gl.deleteProgram(p);
    for(const buffer of [vbo,ibo,trail])gl.deleteBuffer(buffer);
    gl.deleteFramebuffer(fbo);gl.deleteTexture(depth);
    gl.deleteVertexArray(vao);gl.deleteVertexArray(traceVao);
  }
  return {draw,dispose,project,hit,sample,prepareHands,timing};
}
