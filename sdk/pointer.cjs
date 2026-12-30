'use strict';

// Node.js 18+, no dependencies. One connection = one pointer in a window
// selected in the local UI. Mouse-only. A connection never retries a click.
const net = require('node:net');
const fs = require('node:fs');
const path = require('node:path');

// Match the console's optional language preference once per process.
const languages = ['zh', 'en', 'ja', 'ko', 'es'];
function language() {
  const root = process.env.LOCALAPPDATA;
  if (root && path.isAbsolute(root) && !/^[\\/]{2}/.test(root)) {
    try {
      const file = path.join(root, 'SickPointer', 'language.txt');
      if (fs.statSync(file).size <= 32) {
        const saved = fs.readFileSync(file, 'utf8').trim();
        if (languages.includes(saved)) return saved;
      }
    } catch { /* Missing or unreadable preference. */ }
  }
  try {
    const system = Intl.DateTimeFormat().resolvedOptions().locale.split('-')[0];
    if (languages.includes(system)) return system;
  } catch { /* Node without Intl. */ }
  return 'en';
}
const index = languages.indexOf(language());
const localize = (zh, en, ja, ko, es) => [zh, en, ja, ko, es][index];

const errors = {
  name: localize('请传入控制台生成的本次连接名', 'Pass the current pipe name copied from the console.',
    'コンソールでコピーした今回の接続名を指定してください。', '콘솔에서 복사한 현재 연결 이름을 입력하세요.',
    'Usa el nombre de conexión que acabas de copiar de la consola.'),
  connectTimeout: localize('连接超时', 'Connection timed out.', '接続がタイムアウトしました。',
    '연결 시간이 초과되었습니다.', 'Se agotó el tiempo de conexión.'),
  responseSize: localize('接口响应过长', 'Response too long.', '応答が長すぎます。',
    '응답이 너무 깁니다.', 'La respuesta es demasiado larga.'),
  sync: localize('接口状态不同步', 'Unexpected or out-of-sync response.', '要求と応答が一致しません。',
    '요청과 응답이 일치하지 않습니다.', 'La respuesta no coincide con la solicitud.'),
  command: localize('指令失败', 'Command failed.', 'コマンドに失敗しました。',
    '명령을 실행하지 못했습니다.', 'Falló el comando.'),
  version: localize('不兼容的接口版本', 'Incompatible API version.', '互換性のない API バージョンです。',
    'API 버전이 호환되지 않습니다.', 'La versión de la API no es compatible.'),
  closed: localize('连接已关闭', 'Connection closed.', '接続が閉じられました。',
    '연결이 종료되었습니다.', 'Se cerró la conexión.'),
  busy: localize('请依次 await 每个操作', 'Use await for each operation in sequence.',
    '各操作を順番に await してください。', '각 작업을 순서대로 await 하세요.',
    'Usa await para esperar a que termine cada operación antes de iniciar otra.'),
  expired: localize('连接已失效', 'Connection is no longer valid.', '接続が無効になりました。',
    '연결이 더 이상 유효하지 않습니다.', 'La conexión ya no es válida.'),
  requestSize: localize('指令过长', 'Command too long.', 'コマンドが長すぎます。',
    '명령이 너무 깁니다.', 'El comando es demasiado largo.'),
  timeout: localize('等待回执超时，请勿自动重发', 'Response timed out. Do not retry automatically.',
    '応答がタイムアウトしました。自動で再送しないでください。', '응답 시간이 초과되었습니다. 자동으로 재시도하지 마세요.',
    'Se agotó el tiempo de espera de la respuesta. No vuelvas a enviar el comando automáticamente.')
};

class Pointer {
  #socket;
  #busy = false;
  #pending;
  #buffer = '';

  static async connect(name) {
    if (typeof name !== 'string' || !/^SickPointer-[a-f0-9]{32}$/.test(name)) {
      throw new Error(errors.name);
    }
    const socket = net.createConnection('\\\\.\\pipe\\' + name);
    await new Promise((resolve, reject) => {
      const timer = setTimeout(() => { socket.destroy(); reject(new Error(errors.connectTimeout)); }, 3000);
      socket.once('error', err => { clearTimeout(timer); reject(err); });
      socket.once('connect', () => { clearTimeout(timer); resolve(); });
    });
    return new Pointer(socket);
  }

  constructor(socket) {
    this.#socket = socket;
    socket.setEncoding('utf8');
    socket.on('data', chunk => {
      this.#buffer += chunk;
      if (this.#buffer.length > 4096) return socket.destroy(new Error(errors.responseSize));
      const i = this.#buffer.indexOf('\n');
      if (i < 0) return;
      const pending = this.#pending;
      if (!pending || i + 1 !== this.#buffer.length) return socket.destroy(new Error(errors.sync));
      const line = this.#buffer.slice(0, i);
      this.#buffer = '';
      this.#pending = undefined;
      try {
        const result = JSON.parse(line);
        if (!result.ok) throw new Error(result.error || errors.command);
        if (result.v !== 1) throw new Error(errors.version);
        pending.resolve(result);
      } catch (err) { pending.reject(err); }
    });
    socket.on('error', err => this.#pending?.reject(err));
    socket.on('close', () => this.#pending?.reject(new Error(errors.closed)));
  }

  async #call(op, args = {}) {
    if (this.#busy) throw new Error(errors.busy);
    if (this.#socket.destroyed) throw new Error(errors.expired);
    const line = JSON.stringify({ op, ...args }) + '\n';
    if (Buffer.byteLength(line) > 1024) throw new Error(errors.requestSize);
    this.#busy = true;
    let timer;
    try {
      return await new Promise((resolve, reject) => {
        this.#pending = { resolve, reject };
        timer = setTimeout(() => {
          this.close();
          reject(new Error(errors.timeout));
        }, 2500);
        this.#socket.write(line);
      });
    } finally {
      clearTimeout(timer);
      this.#busy = false;
      this.#pending = undefined;
    }
  }

  status() { return this.#call('status'); }
  move(x, y) { return this.#call('move', { x, y }); }
  moveBy(dx, dy) { return this.#call('moveBy', { dx, dy }); }
  down(button = 'left') { return this.#call('down', { button }); }
  up(button = 'left') { return this.#call('up', { button }); }
  click(button = 'left') { return this.#call('click', { button }); }
  scroll(ticks) { return this.#call('scroll', { ticks }); }
  release() { return this.#call('release'); }
  close() { this.#socket.destroy(); }
}

module.exports = { Pointer, localize };
