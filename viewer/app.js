import {practice} from "./practice.js";
import {languages,tr,text} from "./language.js";
import {createScene} from "./scene.js";

const selectedMap = new URLSearchParams(location.search).get("map");
const mapQuery = selectedMap ? "?map=" + encodeURIComponent(selectedMap) : "";

const byId = id => document.getElementById(id);
const map = byId("map");
const form = byId("planner"), results = byId("results"), message = byId("status");
let search = "pair", candidates = [], selected = null;
let active = 0, scene, drag, request, solution, start;
const points = ["A · Stand", "B · Target"].map((name, i) => {
  const group = document.createElement("div");
  group.className = "row";
  group.append(i?"B":"A");
  const button = document.createElement("button");
  button.type = "button";
  text(button,name);
  button.onclick = () => select(i);
  byId("points").append(button);
  const fields = ["X", "Y", "Z"].map(axis => {
    const label = document.createElement("label");
    label.textContent = axis;
    const field = document.createElement("input");
    field.setAttribute("aria-label", name + " " + axis);
    field.type = "number";
    field.step = "any";
    field.required = true;
    field.placeholder = "—";
    label.append(field);
    group.append(label);
    return field;
  });
  byId("fields").append(group);
  return {button, fields};
});
const panel=document.querySelector("aside");
function fold(closed) {
  panel.hidden=closed;
  byId("expand").hidden=!closed;
}
byId("collapse").onclick=()=>fold(true);
byId("expand").onclick=()=>fold(false);
document.addEventListener("pointerlockchange",()=>{
  document.body.classList.toggle("immersive",document.pointerLockElement===map);
});
const modes=Array.from(byId("modes").children);
for(const tab of modes) tab.onclick=()=>{
  if(search===tab.value) return;
  if(selected && search==="reverse") put(0,selected.stand);
  if(selected && search==="reach") put(1,selected.endpoint);
  search=tab.value;
  for(const item of modes) item.setAttribute("aria-pressed",String(item===tab));
  points.forEach(({button,fields},i)=>{
    const skip=search===(i?"reach":"reverse");
    button.hidden=fields[0].closest(".row").hidden=skip;
    for(const field of fields) field.disabled=skip;
  });
  text(byId("solve"),{pair:"Find lineups",reach:"Find landings",reverse:"Find stands"}[search]);
  reset();
  select(search==="reverse"||search==="pair"&&coords(0).every(Number.isFinite)?1:0);
};
function select(index) {
  active = index;
  if (scene && mode==="aim") setMode("free");
  if (scene && !solution) hint();
  points.forEach(({button}, i) => button.setAttribute("aria-pressed", String(i === index)));
}
select(0);
const coords = i => points[i].fields.map(field => field.valueAsNumber);
const rad = Math.PI/180;
const add = (a,b,t=1) => a.map((x,i)=>x+b[i]*t);
const unit = v => v.map(x=>x/(Math.hypot(...v)||1));
const clamp = (x,min,max) => Math.max(min,Math.min(max,x));
const keys = new Set(), up=[0,0,1];
let eye, yaw, pitch, fov, mode = "free", playing = false, elapsed = 0;
const direction = (y,p) => [Math.cos(y)*Math.cos(p),Math.sin(y)*Math.cos(p),Math.sin(p)];
const kind = byId("kind"), slider = byId("time");
const player=practice({
  canvas:map,kind,timing:(k,p)=>scene.timing(k,p),
  send:input=>json("/api/practice"+mapQuery,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(input)}),
  view:()=>({yaw:yaw/rad,pitch:-pitch/rad}),
  look:(dx,dy)=>{ yaw-=dx*.002; pitch=clamp(pitch-dy*.002,-1.55,1.55); },
  pose:p=>{eye=p.eye;},
  shot:s=>{
    if (!s.detonated || !s.seconds) {
      pause();
      solution=null;
      byId("follow").disabled=true;
      byId("transport").hidden=true;
      text(message,"Throw blocked. Move away from the wall.","出手受阻，请离开墙面后重试。");
      return;
    }
    for (const row of results.children) row.setAttribute("aria-pressed","false");
    solution=s;
    elapsed=0;
    byId("follow").disabled=false;
    byId("transport").hidden=false;
    const speed=Math.round(Math.hypot(...s.velocity.slice(0,2)));
    const t=s.seconds.toFixed(2);
    const moving=speed>5, jumping=s.velocity[2]>5;
    const {en,cn}=kind.querySelector('option[value="'+s.kind+'"]').dataset;
    const [power,force]=strengthLabel(s.strength);
    const motion=jumping?(moving?"Run jump":"Jump"):(moving?"Moving":s.crouch?"Crouched":"Standing");
    const action=jumping?(moving?"跑跳":"跳跃"):(moving?"移动":s.crouch?"蹲姿":"站立");
    text(message,"Last: "+en+" · "+motion+" · "+power+" · "+t+" s",
      "上一投："+cn+" · "+action+" · "+force+" · "+t+" 秒");
    play();
  },
  fail:e=>{setMode("free");text(message,e.message);}
});
function setMode(value) {
  if (value!=="aim") player.stop();
  keys.clear();
  drag=null;
  byId("tips").hidden=value==="aim"||!!solution;
  mode = value;
  followedTime=null;
  for (const name of ["free","aim","follow"]) byId(name).setAttribute("aria-pressed",String(name===mode));
  byId("reticle").hidden = mode!=="aim";
  if (mode==="aim") {
    const origin=selected?.stand??(search!=="reverse"&&coords(0).every(Number.isFinite)?coords(0):start.spawn);
    eye=add(origin,up,64);
    if (!solution) {
      const b=search==="reach"?[NaN]:coords(1);
      if (b.every(Number.isFinite)) yaw=Math.atan2(b[1]-origin[1],b[0]-origin[0]);
      else if (!coords(0).every(Number.isFinite)) yaw=start.spawnYaw*rad;
      pitch=0;
    }
    if (solution) { yaw=solution.yaw*rad; pitch=-solution.pitch*rad; }
    fov=74*rad;
    player.begin(origin,!!solution?.crouch);
  }
}
function home() {
  if (!start) return;
  setMode("free");
  if (start.map==="de_dust2") {
    // Opening view over A site. The first CT spawn is below a roof.
    eye=[1100,1800,610]; yaw=90*rad; pitch=-25*rad; fov=1.2;
    return;
  }
  eye=add(start.spawn,up,72);
  yaw=start.spawnYaw*rad;
  pitch=-12*rad;
  fov=72*rad;
}
function pause() {
  playing=false;
  text(byId("play"),"Play");
}
function play() {
  if (!solution) return;
  if (elapsed>=solution.seconds) elapsed=0;
  playing=true;
  text(byId("play"),"Pause");
}
byId("home").onclick=home;
byId("free").onclick=()=>setMode("free");
byId("aim").onclick=()=>setMode("aim");
byId("follow").onclick=()=>{ setMode("follow"); elapsed=0; play(); };
byId("play").onclick=()=>playing?pause():play();
slider.oninput=()=>{ pause(); elapsed=solution.seconds*slider.valueAsNumber/1000; };
let followedTime, followedSolution;
function follow(t) {
  if (followedTime===t && solution===followedSolution) return;
  followedTime=t;
  followedSolution=solution;
  const {path,times,seconds}=solution;
  const pos = delta => scene.sample(path,clamp((t+delta)/seconds,0,1),times);
  const target=pos(0);
  // Use the last incoming direction while the grenade rests before activation.
  let travel=add(pos(.06),pos(-.12),-1);
  for (let i=path.length-1;i>0 && Math.hypot(...travel)<.1;i--) {
    if (times[i]<=t) travel=add(target,path[i-1],-1);
  }
  travel=unit(travel);
  const back=unit(add(travel,up,-.4)).map(x=>-x);
  const distance=scene.hit(target,back);
  eye=add(target,back,clamp((distance || 100)-5,3,92));
  yaw=Math.atan2(-back[1],-back[0]);
  pitch=-Math.asin(clamp(back[2],-.999,.999));
}
let last = performance.now();
function frame(now) {
  const dt=Math.min(.12,(now-last)/1000);
  last=now;
  if (playing) {
    elapsed+=dt*Number(byId("speed").value);
    if (elapsed>=solution.seconds+1.25) pause();
  }
  if (mode==="follow") follow(Math.min(elapsed,solution.seconds));
  const forward=direction(yaw,pitch);
  const axis=(a,b)=>Number(keys.has(a))-Number(keys.has(b));
  const move=add(add([0,0,axis("e","q")],forward,axis("w","s")),direction(yaw-Math.PI/2,0),axis("d","a"));
  if (mode!=="aim" && Math.hypot(...move)) {
    if (mode!=="free") setMode("free");
    eye=add(eye,unit(move),dt*(keys.has("shift")?1200:350));
  }
  const progress=solution?Math.min(1,elapsed/solution.seconds):null;
  if (solution) {
    slider.value=progress*1000;
    byId("clock").textContent=(progress*solution.seconds).toFixed(2)+" s";
  }
  const point=i=>points[i].button.hidden?null:coords(i).every(Number.isFinite)?coords(i):null;
  scene.draw({eye,forward,up,fov,a:selected?.stand??point(0),b:search==="reach"?selected?.endpoint:point(1),
    pins:mode==="free"?candidates:null,reverse:search==="reverse",kind:solution?.kind??kind.value,progress,hands:player.hands(),
    path:solution?.path??[],times:solution?.times,bounces:solution?.bouncesXYZ??[],
    timeAfterImpact:solution?Math.max(0,elapsed-solution.seconds):0});
  requestAnimationFrame(frame);
}
window.onkeydown=e=>{
  if (!scene || e.ctrlKey || e.metaKey || e.altKey || e.target.matches("input,select")) return;
  const key=e.key.toLowerCase();
  if (mode==="aim") {
    if (key==="r" && !e.repeat) setMode("aim");
    return;
  }
  if (key==="r") home();
  if (key===" " && solution && !e.repeat && !e.target.matches("button")) { e.preventDefault(); byId("play").click(); }
  keys.add(key);
};
window.onkeyup=e=>keys.delete(e.key.toLowerCase());
window.onblur=()=>{ keys.clear(); drag=null; };
map.onwheel=e=>{ e.preventDefault(); if(mode==="aim")return; fov=clamp(fov+e.deltaY*.0009,.35,1.8); };
map.onpointerdown=e=>{
  if (mode==="aim" || !scene || !e.isPrimary || e.button!==0) return;
  map.setPointerCapture(e.pointerId);
  drag={x:e.offsetX,y:e.offsetY,yaw,pitch};
};
map.onpointermove=e=>{
  if (!drag || !e.isPrimary) return;
  const dx=e.offsetX-drag.x, dy=e.offsetY-drag.y;
  if (!drag.moved && Math.hypot(dx,dy)<4) return;
  drag.moved=true;
  if (mode==="follow") setMode("free");
  yaw=drag.yaw-dx*fov/map.clientHeight;
  pitch=clamp(drag.pitch-dy*fov/map.clientHeight,-1.56,1.56);
};
map.onpointercancel=()=>drag=null;
function put(index,values) {
  values.forEach((v,i)=>points[index].fields[i].value=Number(v.toFixed(4)));
}
map.onpointerup=async e=>{
  if (!drag || !e.isPrimary) return;
  const moved=drag.moved;
  drag=null;
  if (moved || request || mode==="follow") return;
  if (!e.shiftKey && candidates.length) {
    let best=13,hit=null;
    for (const entry of candidates) {
      const pos=scene.project(entry.position);
      if (!pos || pos[2]<24) continue;
      const distance=Math.hypot(pos[0]-e.offsetX,pos[1]-e.offsetY);
      if(distance<best){best=distance;hit=entry;}
    }
    if(hit){hit.activate();return;}
  }
  const i=active;
  map.classList.add("picking");
  const scale=2*Math.tan(fov/2)/map.clientHeight;
  const dx=(e.offsetX-map.clientWidth/2)*scale, dy=(map.clientHeight/2-e.offsetY)*scale;
  const ray=unit(add(add(direction(yaw,pitch),direction(yaw-Math.PI/2,0),dx),direction(yaw,pitch+Math.PI/2),dy));
  request=new AbortController();
  const {signal}=request;
  try {
    const data=await json("/api/pick"+mapQuery,{method:"POST",signal,headers:{"Content-Type":"application/json"},
      body:JSON.stringify({eye,direction:ray,point:i?"b":"a"})});
    if (signal.aborted) return;
    put(i,data.position);
    select(search==="reach"?0:1);
    reset();
  } catch(err) {
    if (!signal.aborted) text(message,err.message);
  } finally { if (!signal.aborted) {request=null;map.classList.remove("picking");} }
};
function reset() {
  map.classList.remove("picking");
  request?.abort();
  request=null;
  pause();
  elapsed=0;
  solution=null;
  if (mode!=="free") setMode("free");
  candidates=[];
  selected=null;
  results.replaceChildren();
  byId("follow").disabled=true;
  byId("aim").disabled=!scene;
  byId("tips").hidden=false;
  byId("transport").hidden=true;
  byId("solve").disabled=!scene || !form.checkValidity();
  points.forEach(({button},i)=>button.dataset.set=String(coords(i).every(Number.isFinite)));
  hint();
}
function hint() {
  const missing=points.findIndex(({button},i)=>!button.hidden&&!coords(i).every(Number.isFinite));
  text(message,missing<0?"":missing===1?"Click a surface to set B.":"Click the ground to set A.");
}

function choose(candidate) {
  selected=candidate;
  solution=candidate;
  elapsed=0;
  byId("follow").disabled=false;
  byId("tips").hidden=true;
  byId("transport").hidden=false;
  if (mode==="aim") setMode("aim");
  play();
}
form.oninput=e=>{
  if(mode!=="aim" || e.target!==kind) return reset();
  player.equip();
  candidates=[];
  selected=null;
  results.replaceChildren();
  if (!solution?.kind) {
    pause();
    solution=null;
    byId("follow").disabled=byId("transport").hidden=true;
    text(message,"");
  }
};
async function json(url,options) {
  const response = await fetch(url, options);
  const data = await response.json();
  if (!response.ok || data.error) throw new Error(data.error || response.statusText);
  return data;
}
function strengthLabel(value) {
  return value===0?["Soft","轻投"]:value===1?["Full","全力投"]:["Medium","中投"];
}
function addResult(solution,index) {
  const {pitch,yaw,error,crouch,strength,seconds,bounces} = solution;
  const button = document.createElement("button");
  const title=document.createElement("span"), detail=document.createElement("small");
  const [power,force]=strengthLabel(strength);
  text(title,
    (index+1)+". "+(crouch?"Crouch":"Stand")+" · "+power+" · "+seconds.toFixed(2)+" s · "+bounces+(bounces===1?" bounce":" bounces"),
    (index+1)+". "+(crouch?"蹲姿":"站立")+" · "+force+" · "+seconds.toFixed(2)+" 秒 · 反弹 "+bounces+" 次");
  const p=pitch.toFixed(2)+"°", y=yaw.toFixed(2)+"°", d=error.toFixed(1);
  text(detail,"Pitch "+p+" · Yaw "+y+" · Δ "+d,"俯仰 "+p+" · 朝向 "+y+" · 误差 "+d);
  if(search==="reach") text(detail,"Pitch "+p+" · Yaw "+y,"俯仰 "+p+" · 朝向 "+y);
  button.append(title,detail);
  button.onclick = () => {
    for (const row of results.children) row.setAttribute("aria-pressed", String(row === button));
    choose(solution);
  };
  results.append(button);
}
form.onsubmit = async e => {
  e.preventDefault();
  if (!scene || request) return;
  reset();
  request = new AbortController();
  const {signal} = request;
  byId("solve").disabled = true;
  text(message,"Searching…");
  try {
    const {solutions,status} = await json("/api/solve" + mapQuery, {
      method:"POST", headers:{"Content-Type":"application/json"}, signal,
      body:JSON.stringify({mode:search,a:search==="reverse"?null:coords(0),b:search==="reach"?null:coords(1),kind:byId("kind").value})
    });
    if (signal.aborted) return;
    candidates=search==="pair"?[]:solutions.map((solution,index)=>({
      position:search==="reverse"?solution.stand:solution.endpoint,
      activate:()=>{
        if(search==="reach"){
          results.replaceChildren();
          addResult(solution,index);
          results.firstElementChild.click();
        } else results.children[index].click();
      }
    }));
    if(search!=="reach") solutions.forEach(addResult);
    const n=solutions.length;
    if(search==="reach" && n) text(message,n+" samples · Click an amber dot",n+" 个采样落点 · 点击橙点回放");
    else if(search==="reverse" && n) text(message,n+" stands · Click a green dot",n+" 个候选站位 · 点击绿点回放");
    else if (n) text(message,"Lineups · "+solutions.length,"找到 "+solutions.length+" 种投法");
    else text(message,search==="reverse"?"No stands found. Try another target.":search==="reach"?"No landings found. Move A.":status === "no_valid_origin" ? "Invalid stance. Move A or check its height." : "No lineup within budget. Check heights or move A.");
    if(search==="pair") results.firstElementChild?.click();
  } catch (error) {
    if (!signal.aborted) text(message,error.message);
  } finally {
    if (!signal.aborted) {
      request = null;
      byId("solve").disabled = false;
    }
  }
};
function title() {
  document.title=(start?start.map+" · ":"")+tr("CS2 Grenade Simulator");
}
languages(()=>{
  title();
  player.describe();
  points.forEach(({button,fields})=>fields.forEach((field,i)=>field.setAttribute("aria-label",button.textContent+" "+"XYZ"[i])));
});
json("/api/map" + mapQuery).then(async data => {
  const level = byId("level");
  level.replaceChildren(...data.maps.map(m => new Option(m.slice(3), m)));
  level.value = data.map;
  level.disabled = false;
  level.onchange = () => { location.search = "?map=" + encodeURIComponent(level.value); };
  start=data;
  title();
  home();
  const base="/visual/"+data.map+"/";
  const status=(en,cn)=>text(byId("loading"),en,cn);
  const begin=Date.now();
  text(byId("loadTitle"),"Preparing "+data.map.slice(3),"正在准备 "+data.map.slice(3));
  while (true) {
    const response=await fetch(base+"ready");
    if (response.status===204) break;
    if (response.status!==202) throw new Error((await response.json()).error||response.statusText);
    const seconds=Math.round((Date.now()-begin)/1000);
    status("Extracting models and textures from your local game. The first visit can take several minutes. "+seconds+" s","正在从本机游戏提取模型和贴图，首次加载可能需要几分钟。已用 "+seconds+" 秒");
    await new Promise(resolve=>setTimeout(resolve,1200));
  }
  scene=await createScene(map,base,status);
  scene.prepareHands().catch(err=>{
    console.error(err);
    text(byId("handError"),"Hand models unavailable. Practice remains enabled.","手臂模型加载失败，仍可继续试投。");
  });
  if (data.map!=="de_dust2") {
    // Look into open space rather than a nearby spawn wall.
    const headings=Array.from({length:12},(_,i)=>yaw+i*Math.PI/6);
    const scores=headings.map(y=>[-.3,0,.3].reduce((total,d)=>
      total+Math.min(scene.hit(eye,direction(y+d,-.08))??1200,1200),0));
    yaw=headings[scores.indexOf(Math.max(...scores))];
    start.spawnYaw=yaw/rad;
  }
  select(search==="reverse"?1:0);
  byId("loader").hidden=true;
  reset();
  requestAnimationFrame(frame);
}).catch(error=>{
  text(byId("loadTitle"),"Could not open this map");
  text(byId("loading"),error.message);
  byId("loader").querySelector("progress").hidden=true;
  console.error(error);
});
