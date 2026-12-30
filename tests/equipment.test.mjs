import test from "node:test";
import assert from "node:assert/strict";
import {equipment} from "../viewer/equipment.js";

const start = () => equipment("smoke",()=>({
  draw:.5,pull:.5,throw:.8,release:.1,drawRate:1,pullRate:1,throwLead:0
}));
const ticks = (item,n) => Array.from({length:n},()=>item.tick());

test("a quick tap still pulls the pin and releases once",()=>{
  const item=start();
  item.press(0);
  item.release();
  assert.equal(ticks(item,63).every(c=>c.release===null),true);
  item.tick();
  assert.equal(item.model().pose.clip,"throw_underhand");
  assert.equal(item.model().pose.weapon,true);
  const releases=ticks(item,7).filter(c=>c.release!==null);
  assert.deepEqual(releases,[{jump:false,release:0,kind:"smoke"}]);
  assert.equal(item.model().pose.weapon,false);
  assert.equal(ticks(item,100).every(c=>c.release===null),true);
  assert.equal(item.model().pose.clip,"idle");
});

test("jump throw waits for readiness and schedules one release",()=>{
  const item=start();
  item.release(true);
  const commands=ticks(item,130);
  assert.deepEqual(commands.flatMap((cmd,i)=>cmd.jump?[i]:[]),[63]);
  assert.deepEqual(commands.flatMap((cmd,i)=>cmd.release!==null?[i]:[]),[70]);
});

test("switch cancels preparation but preserves a committed throw",()=>{
  const item=start();
  item.press(1);
  ticks(item,40);
  item.select("he");
  assert.equal(ticks(item,50).every(c=>c.release===null),true);
  item.press(.5);
  ticks(item,35);
  assert.equal(item.model().pose.clip,"throwcharge_mid");
  item.release();
  item.tick();
  item.select("flash");
  const shot=ticks(item,100).filter(c=>c.release!==null);
  assert.deepEqual(shot,[{jump:false,release:.5,kind:"he"}]);
  assert.equal(item.model().kind,"flash");
});
