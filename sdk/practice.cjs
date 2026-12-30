'use strict';
const { Pointer } = require('./pointer.cjs');
const { setTimeout: wait } = require('node:timers/promises');

async function demo(name) {
  const p = await Pointer.connect(name);
  try {
    const { width, height, practice } = await p.status();
    if (!practice) throw new Error('示例仅允许在控制台新建的练习窗口上运行。');
    const move = (x,y) => p.move(Math.round(x*width), Math.round(y*height));
    await move(.20,.43);
    await p.down();
    for (let i = 1; i <= 68; i++) {
      const t = i / 68;
      await move(.2+.6*t,.43-.145*Math.sin(Math.PI*4*t));
      await wait(15);
    }
    await p.up();
    await move(.25,.72);
    await p.click();
    await move(.62,.47);
    await p.scroll(2);
    console.log('OK: practice drag, click and wheel queued');
  } finally { p.close(); }
}

const names = [...new Set(process.argv.slice(2))];
if (!names.length) {
  console.error('请传入一只或多只练习鼠标的连接名。');
  process.exitCode = 1;
} else {
  Promise.all(names.map(demo)).catch(error => {console.error(error.message);process.exitCode=1;});
}
