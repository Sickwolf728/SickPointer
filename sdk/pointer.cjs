'use strict';

// Node.js 18+, no dependencies. One connection = one pointer in a window
// selected in the local UI. Mouse-only. A connection never retries a click.
const net = require('node:net');

class Pointer {
  #socket;
  #busy = false;
  #pending;
  #buffer = '';

  static async connect(name) {
    if (typeof name !== 'string' || !/^SickPointer-[a-f0-9]{32}$/.test(name)) {
      throw new Error('请传入控制台生成的本次连接名');
    }
    const socket = net.createConnection('\\\\.\\pipe\\' + name);
    await new Promise((resolve, reject) => {
      const timer = setTimeout(() => { socket.destroy(); reject(new Error('连接超时')); }, 3000);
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
      if (this.#buffer.length > 4096) return socket.destroy(new Error('接口响应过长'));
      const i = this.#buffer.indexOf('\n');
      if (i < 0) return;
      const pending = this.#pending;
      if (!pending || i + 1 !== this.#buffer.length) return socket.destroy(new Error('接口状态不同步'));
      const line = this.#buffer.slice(0, i);
      this.#buffer = '';
      this.#pending = undefined;
      try {
        const result = JSON.parse(line);
        if (!result.ok) throw new Error(result.error || '指令失败');
        if (result.v !== 1) throw new Error('不兼容的接口版本');
        pending.resolve(result);
      } catch (err) { pending.reject(err); }
    });
    socket.on('error', err => this.#pending?.reject(err));
    socket.on('close', () => this.#pending?.reject(new Error('连接已关闭')));
  }

  async #call(op, args = {}) {
    if (this.#busy) throw new Error('请依次 await 每个操作');
    if (this.#socket.destroyed) throw new Error('连接已失效');
    const line = JSON.stringify({ op, ...args }) + '\n';
    if (Buffer.byteLength(line) > 1024) throw new Error('指令过长');
    this.#busy = true;
    let timer;
    try {
      return await new Promise((resolve, reject) => {
        this.#pending = { resolve, reject };
        timer = setTimeout(() => {
          this.close();
          reject(new Error('等待回执超时，请勿自动重发'));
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

module.exports = { Pointer };
