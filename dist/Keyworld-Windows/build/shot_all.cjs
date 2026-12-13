// 点「全部」展开轴体 → 整页截图。用法：node shot_all.cjs <cdpPort> <outPng> [W] [H]
const fs = require('fs');
const http = require('http');

const port = process.argv[2] || 9399;
const out = process.argv[3] || 'C:\\Users\\Public\\keyworld-tools\\all.png';
const W = Number(process.argv[4] || 1280);
const H = Number(process.argv[5] || 2600);

function getJson(path) {
  return new Promise((resolve, reject) => {
    http.get({ host: '127.0.0.1', port, path }, (res) => {
      let buf = '';
      res.on('data', (d) => (buf += d));
      res.on('end', () => {
        try { resolve(JSON.parse(buf)); } catch (e) { reject(e); }
      });
    }).on('error', reject);
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  let targets = [];
  for (let i = 0; i < 30; i++) {
    try { targets = await getJson('/json/list'); if (targets.length) break; } catch (e) { }
    await sleep(300);
  }
  const page = targets.find((t) => t.type === 'page' && /8761/.test(t.url)) || targets.find((t) => t.type === 'page');
  if (!page) throw new Error('no page target');

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const waiters = new Map();
  ws.addEventListener('message', (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.id && waiters.has(msg.id)) {
      waiters.get(msg.id)(msg);
      waiters.delete(msg.id);
    }
  });
  const send = (method, params) => new Promise((resolve) => {
    const mid = ++id;
    waiters.set(mid, resolve);
    ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
  });
  await new Promise((r) => ws.addEventListener('open', r));

  await send('Page.enable');
  await send('Runtime.enable');
  await send('Emulation.setDeviceMetricsOverride', { width: W, height: H, deviceScaleFactor: 1, mobile: false });
  await sleep(2500);

  const click = await send('Runtime.evaluate', {
    expression: `(function(){
      var b = document.getElementById('kw-switch-all');
      if (!b) return 'no-button';
      b.click();
      return 'clicked|' + document.querySelectorAll('.switch-card').length;
    })()`,
    returnByValue: true
  });
  console.log('click:', JSON.stringify(click.result && click.result.result));

  await sleep(800);
  const shot = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
  if (shot.result && shot.result.data) {
    fs.writeFileSync(out, Buffer.from(shot.result.data, 'base64'));
    console.log('saved', out, fs.statSync(out).size);
  } else {
    console.log('no screenshot', JSON.stringify(shot));
  }
  ws.close();
  process.exit(0);
})().catch((e) => { console.error('ERR', e.message); process.exit(1); });
