const zh = {
  "Planner":"投法","Hide planner":"收起面板","Lineup planner":"投法规划",
  "Find landings":"可达落点","Find stands":"反查站位",
  "No stands found. Try another target.":"未找到可用站位，请尝试其他目标。",
  "No landings found. Move A.":"未找到可达落点，请调整站位。",
  "CS2 Grenade Simulator":"CS2 道具模拟器", "Map":"地图", "3D map":"三维地图",
  "Source ↗":"源码 ↗", "Loading…":"加载中…", "Opening map":"正在打开地图",
  "Reading local CS2 files…":"正在读取本地 CS2 文件…", "Free fly":"自由视角",
  "First person":"第一人称", "Follow":"跟随道具", "Reset view":"重置视角",
  "Drag to look · WASD move · Q/E down/up · Shift fast · Wheel zoom":"拖动转向 · WASD 移动 · Q/E 升降 · Shift 加速 · 滚轮缩放",
  "Play":"播放", "Pause":"暂停", "Flight time":"飞行时间", "Replay speed":"播放速度",
  "Grenade":"道具", "Smoke":"烟雾弹", "HE grenade":"高爆手雷", "Flashbang":"闪光弹", "Molotov":"燃烧瓶",
  "A · Stand":"A · 站位", "B · Target":"B · 目标", "Coordinates":"坐标",
  "Find lineups":"搜索投法", "Searching…":"正在搜索…", "Verify throws in game":"请在游戏中复核",
  "Licenses":"许可协议", "Click the ground to set A.":"点击地面设置站位 A。",
  "Click a surface to set B.":"点击场景设置目标 B。",
  "Invalid stance. Move A or check its height.":"站位无效，请移动 A 或检查高度。",
  "No lineup within budget. Check heights or move A.":"未找到合适的投法，请尝试调整站位或目标。",
  "Move the camera out of the wall and try again.":"镜头在墙内，请移出后重试。",
  "No surface here. Aim at the map.":"未选中表面，请点击地图中的地面或物体。",
  "Choose a walkable surface with room to stand or crouch.":"请点击可站立或蹲下的地面。",
  "Loading local map materials…":"正在加载地图材质…", "Loading 3D geometry…":"正在加载三维模型…",
  "Could not open this map":"地图打开失败",
  "Solver busy. Retry shortly.":"求解器正忙，请稍后重试。",
  "WebGL 2 is required. Enable hardware acceleration in your browser.":"需要 WebGL 2，请开启浏览器硬件加速。",
  "Map unavailable. Return to the home page to select another map.":"地图不可用，请回首页选择其他地图。",
  "Incomplete map geometry":"地图模型不完整", "Shadow map unavailable":"无法生成阴影贴图",
  "Failed to fetch":"连接失败，请确认启动窗口仍在运行。"
};
let chinese=navigator.language.toLowerCase().startsWith("zh");
try {
  const saved=localStorage.getItem("language");
  if (saved) chinese=saved==="zh-CN";
} catch {}
export const tr=(english,translated=zh[english])=>chinese && translated ? translated : english;
export function text(node,en,cn) {
  node.dataset.en=en;
  node.dataset.cn=cn??zh[en]??en;
  node.textContent=tr(en,cn);
}
export function languages(update) {
  const button=document.getElementById("language");
  for(const node of document.querySelectorAll("h1,#expand,.heading strong,header a,option,.tools button,#tips,#play,#loadTitle,#loading,label[for],summary,#solve,footer span,footer a")) {
    text(node,node.textContent);
  }
  const labels=Array.from(document.querySelectorAll("[aria-label]"),n=>[n,n.getAttribute("aria-label")]);
  function render() {
    document.documentElement.lang=chinese?"zh-CN":"en";
    button.textContent=chinese?"English":"简体中文";
    for(const n of document.querySelectorAll("[data-en]")) n.textContent=tr(n.dataset.en,n.dataset.cn);
    for(const [node,label] of labels) node.setAttribute("aria-label",tr(label));
    update();
  }
  button.onclick=()=>{
    chinese=!chinese;
    render();
    try {localStorage.setItem("language",document.documentElement.lang);} catch {}
  };
  render();
}
