// A single movement clock drives both the displayed pose and the release command.
// Durations are in seconds. The renderer supplies per-clip timing from local assets.
export function equipment(initial, timing) {
  let kind=initial, phase="draw", age=0, clock=0, strength=1;
  let pressed=false, letGo=false, jumpThrow=false, sent=false, next=null;
  function enter(value,offset=0) { phase=value; age=offset; sent=false; }
  function cancel() {
    pressed=letGo=jumpThrow=false;
    if (phase==="pull" || phase==="charge") enter("idle");
  }
  function select(value) {
    if (value===kind && !next) return;
    cancel();
    next=value;
    if (phase!=="throw" && phase!=="holster") enter("holster");
  }
  function press(power) {
    if (phase==="throw" || phase==="holster" || letGo) return;
    strength=power;
    pressed=true;
    if (phase==="idle") enter("pull");
  }
  function release(jump=false) {
    if (jump && !pressed) press(1);
    if (!pressed || phase==="throw" || phase==="holster") return;
    letGo=true;
    jumpThrow=jump;
  }
  function tick() {
    const dt=1/64;
    clock+=dt;
    age+=dt;
    const command={jump:false,release:null,kind};
    const t=timing(kind,strength);
    if (phase==="holster" && age>=.14) {
      kind=next; next=null;
      enter("draw",age-.14);
    } else if (phase==="draw" && age>=t.draw) {
      enter(pressed?"pull":"idle",age-t.draw);
    } else if (phase==="pull" && age>=t.pull) {
      enter("charge",age-t.pull);
    }
    if (phase==="charge" && letGo) {
      command.jump=jumpThrow;
      pressed=letGo=jumpThrow=false;
      enter("throw");
    }
    if (phase==="throw") {
      if (!sent && age>=t.release) {
        command.release=strength;
        sent=true;
      }
      if (age>=t.throw) enter(next?"holster":"draw",age-t.throw);
    }
    return command;
  }
  function model() {
    const t=timing(kind,strength);
    const pose={clip:"idle",age,loop:false,weapon:true,lower:0};
    switch (phase) {
      case "idle": pose.loop=true; break;
      case "holster": pose.lower=Math.min(1,age/.14); break;
      case "draw": pose.clip="draw"; pose.age*=t.drawRate; break;
      case "pull": pose.clip="pullpin"; pose.age*=t.pullRate; break;
      case "charge":
        pose.clip=strength===0?"throwcharge_low":strength===1?"throwcharge_high":"throwcharge_mid";
        pose.loop=true;
        break;
      case "throw":
        pose.clip=strength===0?"throw_underhand":"throw_overhand";
        pose.age=Math.max(0,age-t.throwLead);
        pose.weapon=!sent;
        break;
    }
    return {kind,clock,phase,strength,pose};
  }
  return {select,press,release,tick,cancel,model};
}
