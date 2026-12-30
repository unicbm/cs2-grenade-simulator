import {equipment} from "./equipment.js";
import {text,tr} from "./language.js";

export function practice({canvas,send,view,look,pose,shot,fail,kind,timing}) {
  const hud=document.getElementById("practice"), help=document.getElementById("controls");
  const keys=new Set();
  let run,jump,heldDuck;
  const locked=()=>document.pointerLockElement===canvas;
  const axis=(a,b)=>Number(keys.has(a))-Number(keys.has(b));
  function clear() {
    keys.clear();
    jump=false;
    run?.item.cancel();
  }
  function describe() {
    if (!run) return;
    const p=run.state;
    const speed=p?Math.round(Math.hypot(...p.velocity.slice(0,2))):0;
    const {phase}=run.item.model();
    const action=phase==="charge"?tr("Ready","已拔栓"):phase==="pull"?tr("Pulling pin","准备中"):!p?.grounded?tr("Airborne","腾空"):
      p.crouch>.5?tr("Crouching","蹲下"):keys.has("ShiftLeft")?tr("Walking","静步"):tr("Grounded","着地");
    hud.textContent=locked()?kind.selectedOptions[0].textContent+" · "+action+" · "+speed+" u/s":tr("Click the scene to resume","点击场景继续练习");
  }
  function capture() {
    canvas.focus();
    if (!locked()) {
      try { canvas.requestPointerLock()?.catch(describe); } catch { describe(); }
    }
  }
  function stop() {
    run=null;
    clear();
    if (locked()) document.exitPointerLock();
    hud.hidden=help.hidden=true;
  }
  function begin(start,crouch) {
    clear();
    heldDuck=crouch;
    run={item:equipment(kind.value,timing),start,crouch,queue:[],state:null,next:performance.now()};
    hud.hidden=help.hidden=false;
    text(help,"WASD move · Shift walk · C crouch\nSpace jump · X jump throw\nHold left / both / right, release to throw\n4 or wheel to switch · 6 HE · 7 flash\n8 smoke · 0 Molotov\nR reset · Esc release cursor",
      "WASD 移动 · Shift 静步 · C 蹲下\n空格跳跃 · X 跳投\n左键全力 · 双键中投 · 右键轻投，松开出手\n4 或滚轮切换 · 6 手雷 · 7 闪光弹\n8 烟雾弹 · 0 燃烧瓶\nR 重置 · Esc 释放鼠标");
    describe();
    capture();
    pump(run);
  }
  // Sample independently from frame rate. Preserve a short jump or release until its tick.
  async function pump(r) {
    if (r.busy || (r.state && !r.queue.length)) return;
    r.busy=true;
    const commands=r.queue.splice(0,12);
    const input=r.state?{id:r.state.id,sequence:r.state.sequence,commands}:
      {start:r.start,crouch:r.crouch,sequence:0,commands};
    try {
      const result=await send(input);
      if (r!==run) return;
      r.state=result;
      pose(result);
      if (result.shot) shot(result.shot);
      describe();
    } catch (e) {
      if (r!==run) return;
      if (e.message==="Solver busy. Retry shortly.") {
        r.queue.unshift(...commands);
        await new Promise(resolve=>setTimeout(resolve,30));
      } else { stop(); fail(e); return; }
    }
    r.busy=false;
    if (r===run) pump(r);
  }
  setInterval(()=>{
    if (!run || !locked() || !run.state) return;
    const r=run, now=performance.now();
    r.next=Math.max(now-125,r.next);
    while (r.next<=now && r.queue.length<12) {
      r.next+=1000/64;
      const cmd=r.item.tick();
      r.queue.push({...view(),forward:axis("KeyW","KeyS"),side:axis("KeyD","KeyA"),
        jump:cmd.jump||jump||keys.has("Space"),duck:heldDuck||keys.has("ControlLeft")||keys.has("KeyC"),
        walk:keys.has("ShiftLeft"),release:cmd.release,kind:cmd.kind});
      jump=false;
    }
    pump(r);
  },8);
  document.addEventListener("pointerlockchange",()=>{
    clear();
    if (run) { run.next=performance.now(); describe(); }
  });
  window.addEventListener("blur",clear);
  window.addEventListener("keydown",e=>{
    if (!run || !locked()) return;
    if (["Digit4","Digit6","Digit7","Digit8","Digit0"].includes(e.code)) {
      e.preventDefault();
      if (!e.repeat) switchTo({Digit6:"he",Digit7:"flash",Digit8:"smoke",Digit0:"molotov"}[e.code]??cycle(1));
      return;
    }
    if (["KeyW","KeyS","KeyA","KeyD","KeyC","KeyX","ControlLeft","ShiftLeft","Space"].includes(e.code)) {
      e.preventDefault();
      keys.add(e.code);
      if (e.code==="Space" && !e.repeat) jump=true;
      if (e.code==="KeyX" && !e.repeat && run.state?.grounded) {
        run.item.release(true);
      }
      if (e.code==="ControlLeft" || e.code==="KeyC") heldDuck=false;
    }
  });
  window.addEventListener("keyup",e=>keys.delete(e.code));
  document.addEventListener("mousemove",e=>{
    if (run && locked()) look(e.movementX,e.movementY);
  });
  canvas.addEventListener("contextmenu",e=>{if(run)e.preventDefault();});
  canvas.addEventListener("mousedown",e=>{
    if (!run) return;
    if (!locked()) { capture(); return; }
    if (e.button!==0 && e.button!==2) return;
    run.item.press(e.buttons===3 ? .5 : e.button===0 ? 1 : 0);
    describe();
  });
  document.addEventListener("mouseup",e=>{
    if (!run || !locked() || (e.buttons&3)) return;
    run.item.release();
    describe();
  });
  function cycle(delta) {
    const items=Array.from(kind.options,o=>o.value);
    return items[(kind.selectedIndex+items.length+delta)%items.length];
  }
  function switchTo(value) {
    if (value===kind.value) return;
    kind.value=value;
    kind.dispatchEvent(new Event("input",{bubbles:true}));
  }
  function equip() { run?.item.select(kind.value); }
  function hands() {
    if (!run?.state) return null;
    const {velocity,grounded}=run.state;
    return {...run.item.model(),...view(),velocity,grounded,speed:Math.hypot(velocity[0],velocity[1])};
  }
  canvas.addEventListener("wheel",e=>{
    if (!run || !locked() || !e.deltaY) return;
    e.preventDefault();
    switchTo(cycle(Math.sign(e.deltaY)));
  },{passive:false});
  return {begin,stop,describe,equip,hands};
}
