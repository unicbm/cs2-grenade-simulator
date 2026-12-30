"use strict";

const selectedMap = new URLSearchParams(location.search).get("map");
const mapQuery = selectedMap ? "?map=" + encodeURIComponent(selectedMap) : "";

const byId = id => document.getElementById(id);
const map = byId("map"), profile = byId("profile");
const form = byId("planner"), results = byId("results"), message = byId("status");
const mint = "#82f3c8", gold = "#ffbc70";
let geometry, bounds, scale, center, drag, request;
let active = 0, path = [];
const points = ["A · Throw position (feet)", "B · Target"].map((name, i) => {
  const group = document.createElement("div");
  group.className = "point";
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = name;
  button.onclick = () => select(i);
  group.append(button);
  const fields = ["X", "Y", "Z"].map(axis => {
    const label = document.createElement("label");
    label.textContent = axis;
    const field = document.createElement("input");
    field.setAttribute("aria-label", name + " " + axis);
    field.type = "number";
    field.step = "any";
    field.required = true;
    field.placeholder = "—";
    if (axis === "Z") field.value = "0";
    label.append(field);
    group.append(label);
    return field;
  });
  byId("points").append(group);
  return {button, fields};
});
function select(index) {
  active = index;
  points.forEach(({button}, i) => button.setAttribute("aria-pressed", String(i === index)));
}
select(0);
const coords = i => points[i].fields.map(field => field.valueAsNumber);
const screen = ([x,y]) => [map.clientWidth/2 + (x-center[0])*scale, map.clientHeight/2 - (y-center[1])*scale];
const world = (x,y) => [center[0] + (x-map.clientWidth/2)/scale, center[1] - (y-map.clientHeight/2)/scale];
function fit() {
  if (!bounds) return;
  const [l,b,r,t] = bounds;
  center = [(l+r)/2, (b+t)/2];
  scale = .92 * Math.min(map.clientWidth/(r-l), map.clientHeight/(t-b));
  render();
}
function context(canvas) {
  const ratio = Math.min(devicePixelRatio, 2);
  const w = Math.round(canvas.clientWidth*ratio), h = Math.round(canvas.clientHeight*ratio);
  if (canvas.width !== w || canvas.height !== h) {
    canvas.width = w;
    canvas.height = h;
  }
  const ctx = canvas.getContext("2d");
  ctx.setTransform(ratio,0,0,ratio,0,0);
  ctx.clearRect(0,0,w,h);
  ctx.font = "12px monospace";
  ctx.fillStyle = "#a3b3be";
  return ctx;
}
function drawPath(ctx, line) {
  ctx.beginPath();
  for (const [x,y] of line) ctx.lineTo(x,y);
  ctx.lineWidth = 2.5;
  ctx.strokeStyle = gold;
  ctx.stroke();
}
function drawProfile() {
  const ctx = context(profile);
  const w = profile.clientWidth, h = profile.clientHeight;
  if (!path.length) {
    ctx.fillText("Select a lineup to inspect its flight.", 0,h/2);
    return;
  }
  let distance = 0, low = Infinity, high = -Infinity;
  const line = path.map(([x,y,z],i) => {
    if (i) distance += Math.hypot(x-path[i-1][0], y-path[i-1][1]);
    low = Math.min(low,z);
    high = Math.max(high,z);
    return [distance,z];
  });
  ctx.fillText(high.toFixed(0),0,16);
  ctx.fillText(low.toFixed(0),0,h-20);
  ctx.textAlign = "right";
  ctx.fillText(distance.toFixed(0),w,h-2);
  drawPath(ctx, line.map(([d,z]) => [50 + d/Math.max(distance,1)*(w-56),
    12 + (high-z)/Math.max(high-low,1)*(h-36)]));
}
function render() {
  drawProfile();
  if (!geometry) return;
  const ctx = context(map);
  ctx.save();
  ctx.translate(...screen([0,0]));
  ctx.scale(scale,-scale);
  ctx.lineWidth = 1/scale;
  ctx.strokeStyle = "#526776";
  ctx.stroke(geometry);
  ctx.restore();
  drawPath(ctx,path.map(screen));
  ctx.textAlign = "center";
  ctx.font = "bold 14px system-ui";
  points.forEach((_,i) => {
    const [x,y] = screen(coords(i));
    if (!Number.isFinite(x+y)) return;
    ctx.fillStyle = i ? gold : mint;
    ctx.beginPath();
    ctx.arc(x,y,12,0,Math.PI*2);
    ctx.fill();
    ctx.fillStyle = "#0c1116";
    ctx.fillText(i ? "B" : "A",x,y+5);
  });
}
new ResizeObserver(() => bounds ? fit() : render()).observe(map);
function zoom(factor,x=map.clientWidth/2,y=map.clientHeight/2) {
  if (!geometry) return;
  const [u,v] = world(x,y);
  scale = Math.min(50,Math.max(.001,scale*factor));
  const [s,t] = world(x,y);
  center = [center[0]+u-s, center[1]+v-t];
  render();
}
byId("fit").onclick = fit;
byId("plus").onclick = () => zoom(1.5);
byId("minus").onclick = () => zoom(1/1.5);
map.onwheel = e => {
  e.preventDefault();
  zoom(e.deltaY < 0 ? 1.2 : 1/1.2,e.offsetX,e.offsetY);
};
map.onpointerdown = e => {
  if (!geometry || !e.isPrimary || e.button !== 0) return;
  map.setPointerCapture(e.pointerId);
  drag = {x:e.offsetX, y:e.offsetY, center};
};
map.onpointermove = e => {
  if (!geometry || !e.isPrimary) return;
  if (drag) {
    const dx = e.offsetX-drag.x, dy = e.offsetY-drag.y;
    if (drag.moved || Math.hypot(dx,dy)>4) {
      drag.moved = true;
      center = [drag.center[0]-dx/scale,drag.center[1]+dy/scale];
      render();
    }
  }
  byId("cursor").textContent = world(e.offsetX,e.offsetY).map(Math.round).join(", ");
};
map.onpointercancel = () => drag = null;
map.onpointerup = e => {
  if (!drag || !e.isPrimary) return;
  if (!drag.moved) {
    world(e.offsetX,e.offsetY).forEach((n,i) => points[active].fields[i].value = n.toFixed(2));
    if (!active) select(1);
    reset();
  }
  drag = null;
};
function reset() {
  request?.abort();
  request = null;
  path = [];
  results.replaceChildren();
  if (geometry) {
    byId("solve").disabled = false;
    message.textContent = "Set both points and check heights before solving.";
  }
  render();
}
form.oninput = reset;
async function json(url,options) {
  const response = await fetch(url, options);
  const data = await response.json();
  if (!response.ok || data.error) throw new Error(data.error || response.statusText);
  return data;
}
function addResult(solution,index) {
  const {pitch,yaw,error,label} = solution;
  const button = document.createElement("button");
  button.textContent = (index+1) + " · " + (label || "Lineup");
  const detail = document.createElement("small");
  detail.textContent = "Pitch " + pitch.toFixed(2) + "° · Yaw " + yaw.toFixed(2) + "° · Δ " + error.toFixed(1);
  button.append(detail);
  button.onclick = () => {
    for (const row of results.children) row.setAttribute("aria-pressed", String(row === button));
    path = solution.path;
    render();
  };
  results.append(button);
}
form.onsubmit = async e => {
  e.preventDefault();
  if (!geometry || request) return;
  reset();
  request = new AbortController();
  const {signal} = request;
  byId("solve").disabled = true;
  message.textContent = "Searching…";
  try {
    const {solutions,status} = await json("/api/solve" + mapQuery, {
      method:"POST", headers:{"Content-Type":"application/json"}, signal,
      body:JSON.stringify({a:coords(0),b:coords(1),kind:byId("kind").value})
    });
    if (signal.aborted) return;
    solutions.forEach(addResult);
    message.textContent = solutions.length ? "Candidates · " + solutions.length : status === "no_valid_origin" ? "Invalid stance. Move A or check its height." : "No lineup within budget. Check heights or move A.";
    results.firstElementChild?.click();
  } catch (error) {
    if (!signal.aborted) message.textContent = error.message;
  } finally {
    if (!signal.aborted) {
      request = null;
      byId("solve").disabled = false;
    }
  }
};
json("/api/map" + mapQuery).then(data => {
  const level = byId("level");
  level.replaceChildren(...data.maps.map(m => new Option(m.slice(3), m)));
  level.value = data.map;
  level.disabled = false;
  level.onchange = () => { location.search = "?map=" + encodeURIComponent(level.value); };
  const shape = new Path2D();
  for (const [x,y,u,v] of data.lines) {
    shape.moveTo(x,y);
    shape.lineTo(u,v);
  }
  bounds = data.bounds;
  geometry = shape;
  document.title = data.map + ' · CS2 Grenade Simulator';
  data.spawn.forEach((v,i) => points[0].fields[i].value = v);
  points[1].fields[2].value = data.spawn[2];
  select(1);
  byId("cursor").textContent = "X, Y";
  fit();
  reset();
}).catch(error => {
  byId("cursor").textContent = "Map unavailable";
  message.textContent = error.message;
});
