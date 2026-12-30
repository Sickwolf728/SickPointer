'use strict';
const { Pointer, localize } = require('./pointer.cjs');
const { setTimeout: wait } = require('node:timers/promises');

const messages = {
  practiceOnly: localize('示例仅允许在控制台新建的练习窗口上运行。', 'This example only runs in practice windows created by the console.',
    'この例はコンソールで作成した練習ウィンドウでのみ実行できます。', '이 예제는 콘솔에서 만든 연습 창에서만 실행할 수 있습니다.',
    'Este ejemplo solo funciona en los lienzos de práctica creados desde la consola.'),
  queued: localize('OK: 练习窗口的拖动、点击和滚轮操作已加入队列', 'OK: practice drag, click and wheel queued',
    'OK: 練習用のドラッグ、クリック、スクロールをキューに追加しました', 'OK: 연습 창의 드래그, 클릭, 스크롤이 대기열에 추가되었습니다.',
    'OK: se han puesto en cola el arrastre, el clic y el desplazamiento de práctica.'),
  usage: localize('请传入一只或多只练习鼠标的连接名。', 'Pass one or more pipe names for practice windows.',
    '練習用マウスの接続名を 1 つ以上指定してください。', '연습용 마우스의 연결 이름을 하나 이상 입력하세요.',
    'Indica uno o varios nombres de conexión de los ratones de práctica.'),
  connection: localize('无法连接或连接已断开，请检查练习鼠标和连接名。', 'Connection unavailable. Check the practice mouse and pipe name.',
    '接続できません。練習用マウスと接続名を確認してください。', '연결할 수 없습니다. 연습용 마우스와 연결 이름을 확인하세요.',
    'No hay conexión. Comprueba el ratón de práctica y el nombre de conexión.'),
  invalid: localize('接口响应格式不正确。', 'Invalid API response.', 'API の応答形式が正しくありません。',
    'API 응답 형식이 올바르지 않습니다.', 'La respuesta de la API no es válida.'),
  expired: localize('会话已失效，请重新连接。', 'Session expired. Reconnect to the practice mouse.',
    'セッションの有効期限が切れました。再接続してください。', '세션이 만료되었습니다. 다시 연결하세요.',
    'La sesión ha caducado. Vuelve a conectarte.')
};

async function demo(name) {
  const p = await Pointer.connect(name);
  try {
    const { width, height, practice } = await p.status();
    if (!practice) throw new Error(messages.practiceOnly);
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
    console.log(messages.queued);
  } finally { p.close(); }
}

const names = [...new Set(process.argv.slice(2))];
if (!names.length) {
  console.error(messages.usage);
  process.exitCode = 1;
} else {
  Promise.all(names.map(demo)).catch(error => {
    // Native socket errors can include the private pipe name.
    if (error.code) console.error(messages.connection);
    else if (error instanceof SyntaxError) console.error(messages.invalid);
    else if (error.message === 'session_expired') console.error(messages.expired);
    else console.error(error.message);
    process.exitCode = 1;
  });
}
