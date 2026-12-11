// 用 CDP 检查页面里的 AudioContext 是否真的在 running 状态
const http = require('http');

function getJson(url) {
  return new Promise((resolve, reject) => {
    http.get(url, (res) => {
      let body = '';
      res.on('data', (c) => (body += c));
      res.on('end', () => { try { resolve(JSON.parse(body)); } catch (e) { reject(e); } });
    }).on('error', reject);
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  const port = process.argv[2] || '9300';
  let targets = [];
  for (let i = 0; i < 30; i++) {
    try { targets = await getJson(`http://127.0.0.1:${port}/json`); if (targets.length) break; } catch (e) { }
    await sleep(500);
  }
  const page = targets.find((t) => t.type === 'page' && t.url.indexOf('127.0.0.1') >= 0) || targets.find((t) => t.type === 'page');
  if (!page) { console.log('NO TARGET'); process.exit(1); }

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const send = (method, params) => new Promise((resolve) => {
    const mid = ++id;
    pending.set(mid, resolve);
    ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
  });

  ws.addEventListener('message', (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) { pending.get(msg.id)(msg.result); pending.delete(msg.id); }
  });

  await new Promise((r) => ws.addEventListener('open', r));
  await send('Runtime.enable');

  const evalJs = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true });
    return r && r.result ? r.result.value : undefined;
  };

  console.log('url          :', await evalJs('location.href'));
  console.log('hasFocus     :', await evalJs('document.hasFocus()'));
  console.log('ctx before   :', await evalJs('window.__kwCtx ? window.__kwCtx.state : "no-context"'));
  console.log('bare test    :', await evalJs('(function(){var c=new (window.AudioContext)();return c.state})()'));

  // 模拟页面自身收到键盘事件（与 SSE 派发的路径一致）
  await evalJs(`document.dispatchEvent(new KeyboardEvent('keydown',{code:'KeyA',key:'a',bubbles:true,cancelable:true}))`);
  await sleep(400);
  await evalJs(`document.dispatchEvent(new KeyboardEvent('keyup',{code:'KeyA',key:'a',bubbles:true,cancelable:true}))`);
  await sleep(400);

  console.log('ctx after    :', await evalJs('window.__kwCtx ? window.__kwCtx.state : "no-context"'));
  console.log('ctx time     :', await evalJs('window.__kwCtx ? Number(window.__kwCtx.currentTime.toFixed(3)) : null'));
  console.log('status text  :', await evalJs('(document.getElementById("status")||{}).textContent'));
  ws.close();
  process.exit(0);
})();
