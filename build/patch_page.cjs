const fs = require('fs');

const pristine = 'C:\\Users\\Public\\keyworld-tools\\final\\web\\index.html';
const target = 'C:\\Users\\储\\Doubao\\chats\\2026-12-11\\new-chat\\Keyworld-Windows\\app\\index.html';

let html = fs.readFileSync(pristine, 'utf8');

const shim = `
  <style id="keyworld-win-style">
    .header-inner .kw-actions { display: flex; align-items: center; gap: 10px; margin-left: auto; }
    .header-inner .kw-actions .button { padding: 7px 12px; font-size: 13px; }
    .header-inner #desktop-audio {
      display: flex; align-items: center; gap: 8px; margin: 0;
      font-size: 13px; color: var(--muted); white-space: nowrap;
    }
    .header-inner #desktop-audio[hidden] { display: none; }
    .header-inner #desktop-audio #desktop-audio-status { max-width: 15em; overflow: hidden; text-overflow: ellipsis; }
    @media (max-width: 980px) {
      .header-inner #desktop-audio #desktop-audio-status { display: none; }
    }

    .kw-mask {
      position: fixed; top: 0; left: 0; right: 0; bottom: 0; z-index: 9999;
      display: flex; align-items: center; justify-content: center;
      background: rgba(28, 20, 56, 0.42); -webkit-backdrop-filter: blur(3px); backdrop-filter: blur(3px);
      animation: kw-fade 0.16s ease-out;
    }
    .kw-dialog {
      width: 420px; max-width: calc(100vw - 48px); box-sizing: border-box;
      background: #ffffff; border-radius: 18px; padding: 22px 22px 18px;
      box-shadow: 0 24px 64px rgba(38, 22, 86, 0.26);
      font-family: inherit; animation: kw-pop 0.18s ease-out;
    }
    .kw-dialog h3 { margin: 0 0 8px; font-size: 16px; font-weight: 600; color: #2b2350; }
    .kw-dialog p { margin: 0 0 8px; font-size: 13.5px; line-height: 1.75; color: #5b5470; }
    .kw-dialog p:last-of-type { margin-bottom: 0; }
    .kw-dialog .kw-hint {
      margin-top: 12px; padding: 10px 12px; border-radius: 10px;
      background: #f5f2ff; color: #4b4366; font-size: 12.5px; line-height: 1.7;
    }
    .kw-dialog code {
      background: #ece7ff; border-radius: 4px; padding: 1px 4px;
      font-family: Consolas, Menlo, monospace; font-size: 12px; color: #4b3fa8;
    }
    .kw-dialog-actions { display: flex; justify-content: flex-end; gap: 10px; margin-top: 20px; }
    .kw-dialog-actions button {
      border: 0; border-radius: 10px; padding: 9px 16px; font-size: 13.5px;
      font-family: inherit; cursor: pointer; transition: background 0.15s ease;
    }
    .kw-btn-ghost { background: #f1eefb; color: #5b4bb5; }
    .kw-btn-ghost:hover { background: #e7e2fa; }
    .kw-btn-primary { background: #6c5ce7; color: #ffffff; }
    .kw-btn-primary:hover { background: #5b4bd6; }
    .kw-btn-primary[disabled] { opacity: 0.6; cursor: default; }
    .kw-dialog-actions button:focus, .kw-dialog-actions button:focus-visible { outline: none; box-shadow: 0 0 0 3px rgba(108, 92, 231, 0.18); }
    .kw-bar { height: 4px; border-radius: 3px; background: #ece7ff; overflow: hidden; margin-top: 16px; }
    .kw-bar span {
      display: block; height: 100%; width: 38%; border-radius: 3px;
      background: linear-gradient(90deg, #8b7bf0, #6c5ce7);
      animation: kw-run 1.1s ease-in-out infinite;
    }
    @keyframes kw-run { 0% { transform: translateX(-105%); } 100% { transform: translateX(285%); } }
    @keyframes kw-fade { from { opacity: 0; } to { opacity: 1; } }
    @keyframes kw-pop { from { opacity: 0; transform: translateY(10px) scale(0.985); } to { opacity: 1; transform: none; } }

    .kw-stats {
      margin: 16px 0 6px; padding: 22px 24px 18px; border-radius: 20px;
      background: #ffffff; border: 1px solid #ece7fb;
      box-shadow: 0 12px 32px rgba(76, 54, 158, 0.07);
      transition: opacity 0.2s ease;
    }
    .kw-stats[data-on="0"] { opacity: 0.62; }
    .kw-stats-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 16px; }
    .kw-stats-head h2 { margin: 0; font-size: 17px; font-weight: 600; color: #2b2350; }
    .kw-stats-sub { margin: 5px 0 0; font-size: 12.5px; color: #8b85a3; }
    .kw-stats-actions { display: flex; gap: 8px; flex: none; }
    .kw-stats-actions .button { padding: 6px 12px; font-size: 12.5px; }
    .kw-stats-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; margin: 18px 0 4px; }
    .kw-stat { background: #faf8ff; border-radius: 14px; padding: 12px 14px; }
    .kw-stat b {
      display: block; font-size: 26px; line-height: 1.15; font-weight: 650; color: #4b3fa8;
      font-variant-numeric: tabular-nums; letter-spacing: -0.5px;
    }
    .kw-stat span { display: block; margin-top: 4px; font-size: 12px; color: #8b85a3; }
    /* 近 30 天打字趋势：平滑曲线 + 渐变面积 */
    .kw-trend-head { display: flex; align-items: baseline; justify-content: space-between; margin-top: 20px; }
    .kw-trend-title { font-size: 12.5px; color: #6f6890; font-weight: 600; letter-spacing: 0.2px; }
    .kw-trend-sub { font-size: 11.5px; color: #aaa3c2; display: flex; align-items: center; gap: 6px; }
    .kw-trend-sub i { width: 9px; height: 9px; border-radius: 50%; background: linear-gradient(135deg, #7c63ee, #b39bff); display: inline-block; }
    .kw-trend { position: relative; margin-top: 10px; padding: 10px 8px 4px; border-radius: 18px;
      background: linear-gradient(180deg, #fcfbff 0%, #f6f3ff 100%); border: 1px solid #eee8fd; }
    .kw-trend svg { display: block; width: 100%; height: 168px; overflow: visible; }
    .kw-trend .kw-trend-grid { stroke: #ece6fb; stroke-width: 1; }
    .kw-trend .kw-trend-hit { fill: none; stroke: none; pointer-events: all; }
    .kw-trend-tip { position: absolute; pointer-events: none; transform: translate(-50%, -135%);
      background: #2b2350; color: #fff; font-size: 11.5px; line-height: 1; padding: 6px 9px;
      border-radius: 9px; white-space: nowrap; box-shadow: 0 8px 20px rgba(43, 35, 80, 0.28); transition: opacity 0.12s; }
    .kw-trend-tip b { font-weight: 650; }
    .kw-trend-axis { display: flex; justify-content: space-between; margin-top: 8px; padding: 0 6px; font-size: 10.5px; color: #b3adc9; }
    .kw-hourly-title { margin-top: 16px; font-size: 12px; color: #8b85a3; }
    .kw-hourly { display: flex; align-items: flex-end; gap: 3px; height: 62px; margin-top: 8px; }
    .kw-hourly i {
      flex: 1 1 0; min-height: 2px; border-radius: 3px 3px 0 0; background: #e8e3ff;
      transition: height 0.35s cubic-bezier(0.2, 0.8, 0.3, 1), background 0.2s ease;
    }
    .kw-hourly i.now { background: #6c5ce7; }
    .kw-axis { display: flex; justify-content: space-between; margin-top: 6px; font-size: 10.5px; color: #b3adc9; }
    .kw-stats-foot { display: flex; align-items: center; gap: 8px; margin-top: 14px; flex-wrap: wrap; }
    .kw-stats-foot .kw-foot-label { font-size: 12px; color: #8b85a3; margin-right: 2px; }
    .kw-chip {
      display: inline-flex; align-items: center; gap: 6px; padding: 4px 10px;
      border-radius: 999px; background: #f3f0ff; color: #4b3fa8; font-size: 12px;
    }
    .kw-chip em { font-style: normal; font-weight: 600; color: #6c5ce7; }
    .kw-stats-off-hint { margin-top: 10px; font-size: 12px; color: #a29bbd; }

    /* 把原版 3D 斜放的键盘彻底摆正成正视平铺 */
    .board-viewport { overflow: hidden; }
    .board-scene { perspective: none !important; }
    .board-scene::before { transform: translate(0, 10px) !important; border-radius: 22px; }
    .board, .key-row, .key, .keycap { transform-style: flat !important; }
    .board { transform: none !important; box-shadow: inset 0 1px 0 #fff9, inset 0 0 0 4px #d8c9ea, 0 6px 14px rgba(70, 48, 110, 0.12) !important; }
    .board::before, .board::after { display: none !important; }
    .keycap { transform: none !important; }
    .key { box-shadow: 0 1px 2px rgba(78, 52, 120, 0.18) !important; }

    /* 每个键的明细：键位热力图 */
    /* 轴体列表：一键展开全部，避免以为漏了轴体 */
    .switches.kw-all { display: flex; flex-wrap: wrap; overflow: visible; scroll-snap-type: none; }
    .switches.kw-all .switch-card { flex: 1 1 250px; max-width: 320px; }
    #kw-switch-all { flex: none; }    .kw-keys-title { margin-top: 18px; font-size: 12px; color: #8b85a3; }
    .kw-keys { margin-top: 8px; display: flex; flex-direction: column; gap: 5px; }
    .kw-krow { display: flex; gap: 5px; }
    .kw-kc {
      flex: var(--w, 1) 1 0; min-width: 0; height: 32px;
      display: flex; align-items: center; justify-content: center; gap: 4px;
      border-radius: 7px; border: 1px solid #ece7fb; background: #f8f6ff;
      font-size: 11px; color: #6b6386; font-variant-numeric: tabular-nums;
      overflow: hidden; white-space: nowrap;
      transition: background 0.3s ease, border-color 0.3s ease, color 0.3s ease;
    }
    .kw-kc b { font-weight: 700; font-size: 12px; color: #4b3fa8; }
    .kw-kc[data-n="0"] b { display: none; }

    /* 输出设备一行 */
    .kw-dev-row {
      display: flex; align-items: center; gap: 8px; flex-wrap: wrap;
      margin-top: 12px; padding-top: 12px; border-top: 1px dashed #eae4ff;
      font-size: 12px; color: #6b6386;
    }
    .kw-dev-row .kw-dev-label { font-weight: 600; color: #4b3fa8; }
    .kw-dev-row select {
      min-width: 13em; max-width: 17em; height: 28px; border-radius: 8px; border: 1px solid #e4dcff;
      background: #f8f6ff; color: #4b3fa8; font-size: 12px; padding: 0 8px;
    }
    .kw-dev-row .kw-dev-btn {
      height: 28px; padding: 0 12px; border-radius: 8px; border: 1px solid #d9cfff;
      background: #fff; color: #5a4bc4; font-size: 12px; cursor: pointer;
    }
    .kw-dev-row .kw-dev-btn:hover { background: #f4f0ff; }
    .kw-dev-row .kw-dev-now { color: #8a83a1; }
    .kw-dev-row .kw-dev-now b { color: #4b3fa8; font-weight: 600; }
  </style>
  <script id="keyworld-win-bridge">
  (function () {
    if (location.protocol.indexOf('http') !== 0) return;
    // 记录页面创建的第一个 AudioContext，便于排查无声问题
    if (window.AudioContext) {
      var NativeAC = window.AudioContext;
      window.AudioContext = function (options) {
        var ctx = new NativeAC(options);
        window.__kwCtx = ctx;
        return ctx;
      };
      window.AudioContext.prototype = NativeAC.prototype;
    }
    var panel = document.getElementById('desktop-audio');
    var statusEl = document.getElementById('desktop-audio-status');
    var toggleEl = document.getElementById('desktop-audio-toggle');
    var active = false;

    var header = document.querySelector('.site-header .header-inner');
    var soundToggle = document.getElementById('sound-toggle');
    var autoBtn = null;
    var updateBtn = null;
    if (header && panel && soundToggle) {
      var group = document.createElement('div');
      group.className = 'kw-actions';
      header.insertBefore(group, soundToggle);
      group.appendChild(soundToggle);
      group.appendChild(panel);
      panel.hidden = false;

      autoBtn = document.createElement('button');
      autoBtn.className = 'button';
      autoBtn.type = 'button';
      autoBtn.textContent = '开机自启';
      group.appendChild(autoBtn);

      updateBtn = document.createElement('button');
      updateBtn.className = 'button';
      updateBtn.type = 'button';
      updateBtn.textContent = '检查更新';
      group.appendChild(updateBtn);
    }

    // ---- 记住上次选的轴体 ----
    var savedProfile = null;
    var restoreTries = 0;
    function restoreSelection() {
      if (savedProfile === null) return;
      var cards = document.querySelectorAll('.switch-card');
      if (!cards.length) {
        if (restoreTries++ < 100) setTimeout(restoreSelection, 100);
        return;
      }
      var target = document.querySelector('.switch-card[data-switch="' + savedProfile + '"]');
      if (target && target.getAttribute('aria-pressed') !== 'true') target.click();
    }

    fetch('/settings', { cache: 'no-store' })
      .then(function (r) { return r.json(); })
      .then(function (d) {
        if (d && d.selected) { savedProfile = d.selected; restoreSelection(); }
      })
      .catch(function () { });

    var switchBox = document.getElementById('switches');
    if (switchBox) {
      switchBox.addEventListener('click', function (event) {
        var card = event.target.closest ? event.target.closest('.switch-card') : null;
        if (!card) return;
        var code = card.getAttribute('data-switch');
        if (code) fetch('/settings/selected?set=' + encodeURIComponent(code), { cache: 'no-store' }).catch(function () { });
      });
    }

    // ---- 把音量/静音同步给外壳（外壳负责托盘状态下发声）----
    var volumeInput = document.getElementById('volume');
    var soundBtn = document.getElementById('sound-toggle');
    function pushAudioSettings() {
      if (!soundBtn) return;
      var muted = soundBtn.getAttribute('aria-pressed') === 'true' ? 1 : 0;
      var level = volumeInput ? volumeInput.value : 70;
      var profile = savedProfile || 'red';
      fetch('/audio-settings?profile=' + encodeURIComponent(profile) + '&volume=' + encodeURIComponent(level) +
        '&muted=' + muted, { cache: 'no-store' }).catch(function () { });
    }
    if (volumeInput) volumeInput.addEventListener('input', pushAudioSettings);
    if (soundBtn) soundBtn.addEventListener('click', function () { setTimeout(pushAudioSettings, 50); });

    // ---- 输出设备：跟随系统默认 / 手动指定，附测试音 ----
    var devSelect = null;
    var devNow = null;
    (function buildDeviceRow() {
      var controls = document.querySelector('.monitor-controls');
      if (!controls) return;
      var row = document.createElement('div');
      row.className = 'kw-dev-row';
      var label = document.createElement('span');
      label.className = 'kw-dev-label';
      label.textContent = '输出设备';
      devSelect = document.createElement('select');
      devSelect.id = 'kw-dev-select';
      var testBtn = document.createElement('button');
      testBtn.type = 'button';
      testBtn.className = 'kw-dev-btn';
      testBtn.textContent = '测试';
      devNow = document.createElement('span');
      devNow.className = 'kw-dev-now';
      row.appendChild(label);
      row.appendChild(devSelect);
      row.appendChild(testBtn);
      row.appendChild(devNow);
      controls.parentNode.insertBefore(row, controls.nextSibling);

      function currentLabel(name) {
        devNow.innerHTML = '当前：<b>' + (name || '未打开') + '</b>';
      }

      function load() {
        devSelect.innerHTML = '<option value="-1">加载中…</option>';
        fetch('/audio-devices', { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(function (d) {
            if (!d || !d.devices) return;
            devSelect.innerHTML = '';
            d.devices.forEach(function (dev) {
              var opt = document.createElement('option');
              opt.value = String(dev.id);
              opt.textContent = dev.id === -1 ? ('跟随系统默认（' + (d.default || '') + '）') : dev.name;
              if (dev.id === d.current) opt.selected = true;
              devSelect.appendChild(opt);
            });
            currentLabel(d.default);
          })
          .catch(function () { });
      }
      load();

      devSelect.addEventListener('change', function () {
        var id = devSelect.value;
        fetch('/audio-device?set=' + encodeURIComponent(id), { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(function (d) { if (d) currentLabel(d.device); })
          .catch(function () { });
      });

      testBtn.addEventListener('click', function () {
        devNow.textContent = '正在测试…';
        fetch('/audio-test', { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(function (d) {
            if (d && d.ok) currentLabel(d.device);
            else devNow.textContent = '设备打不开：' + ((d && d.error) || '未知错误');
          })
          .catch(function () { devNow.textContent = '测试失败'; });
      });

      // 设备被系统换掉（插耳机、蓝牙音箱上线）时把名字同步过来
      setInterval(function () {
        if (document.hidden) return;
        fetch('/diag', { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(function (d) { if (d && d.device) currentLabel(d.device); })
          .catch(function () { });
      }, 5000);
    })();

    // ---- 应用内弹窗（替代 alert / confirm，避免浏览器自带的地址栏标题）----
    function kwDialog(opts) {
      opts = opts || {};
      return new Promise(function (resolve) {
        var mask = document.createElement('div');
        mask.className = 'kw-mask';
        var box = document.createElement('div');
        box.className = 'kw-dialog';
        box.setAttribute('role', 'dialog');
        box.setAttribute('aria-modal', 'true');

        var title = document.createElement('h3');
        title.textContent = opts.title || 'Keyworld';
        box.appendChild(title);

        var body = document.createElement('div');
        box.appendChild(body);
        (opts.lines || []).forEach(function (line) {
          var p = document.createElement('p');
          p.textContent = line;
          body.appendChild(p);
        });

        var hint = document.createElement('div');
        hint.className = 'kw-hint';
        hint.hidden = true;
        if (opts.hintHtml) { hint.innerHTML = opts.hintHtml; hint.hidden = false; }
        if (opts.hint) { hint.textContent = opts.hint; hint.hidden = false; }
        if (!hint.hidden) box.appendChild(hint);

        var bar = null;
        if (opts.progress) {
          bar = document.createElement('div');
          bar.className = 'kw-bar';
          bar.innerHTML = '<span></span>';
          box.appendChild(bar);
        }

        var actions = document.createElement('div');
        actions.className = 'kw-dialog-actions';
        box.appendChild(actions);

        var done = false;
        function close(value) {
          if (done) return;
          done = true;
          mask.remove();
          document.removeEventListener('keydown', onKey, true);
          resolve(value);
        }
        function onKey(event) {
          if (event.key === 'Escape') { event.preventDefault(); close(false); }
          else if (event.key === 'Enter') { event.preventDefault(); close(true); }
        }

        var primary = null;
        if (opts.cancelText) {
          var ghost = document.createElement('button');
          ghost.type = 'button';
          ghost.className = 'kw-btn-ghost';
          ghost.textContent = opts.cancelText;
          ghost.addEventListener('click', function () { close(false); });
          actions.appendChild(ghost);
        }
        primary = document.createElement('button');
        primary.type = 'button';
        primary.className = 'kw-btn-primary';
        primary.textContent = opts.okText || '确定';
        primary.addEventListener('click', function () { close(true); });
        actions.appendChild(primary);
        if (opts.okDisabled) primary.disabled = true;

        mask.addEventListener('mousedown', function (event) {
          if (event.target === mask && opts.dismissible !== false) close(false);
        });
        mask.appendChild(box);
        document.body.appendChild(mask);
        document.addEventListener('keydown', onKey, true);
        if (primary && !primary.disabled) primary.focus();

        // 让调用方可以在弹窗里继续改内容（下载进度、错误信息）
        mask.__kw = { body: body, primary: primary, close: close };
      });
    }

    function kwAlert(opts) {
      opts = opts || {};
      opts.okText = opts.okText || '知道了';
      return kwDialog(opts);
    }

    // ---- 检查更新 ----
    if (updateBtn) {
      updateBtn.addEventListener('click', function () {
        var original = updateBtn.textContent;
        updateBtn.disabled = true;
        updateBtn.textContent = '检查中…';
        fetch('/check-update', { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(function (d) {
            if (d.status === 'latest') {
              kwAlert({
                title: '已是最新版本',
                lines: ['当前版本 ' + d.current + '，没有可用的更新。']
              });
            } else if (d.status === 'update') {
              kwDialog({
                title: '发现新版本 ' + d.version,
                lines: ['当前版本 ' + d.current + '，可以更新到 ' + d.version + '。',
                        '更新完成后程序会自动重启。'],
                hint: d.notes || '',
                okText: '立即更新',
                cancelText: '稍后'
              }).then(function (ok) {
                if (!ok) return;
                updateBtn.textContent = '下载中…';
                var pending = kwDialog({
                  title: '正在下载更新包',
                  lines: ['下载完成后程序会自动关闭、替换文件，然后重新启动。'],
                  progress: true,
                  okText: '请稍候…',
                  okDisabled: true,
                  dismissible: false
                });
                fetch('/download-update?url=' + encodeURIComponent(d.url), { cache: 'no-store' })
                  .then(function (r) { return r.json(); })
                  .then(function (x) {
                    if (!x.ok) {
                      pending.then(function () { });
                      var mask = document.querySelector('.kw-mask');
                      if (mask && mask.__kw) {
                        mask.__kw.body.innerHTML = '';
                        var p = document.createElement('p');
                        p.textContent = '更新失败：' + (x.error || '未知错误');
                        mask.__kw.body.appendChild(p);
                        mask.__kw.primary.textContent = '关闭';
                        mask.__kw.primary.disabled = false;
                        var b = mask.querySelector('.kw-bar');
                        if (b) b.remove();
                        mask.__kw.primary.onclick = mask.__kw.close;
                      }
                    } else {
                      var m2 = document.querySelector('.kw-mask');
                      if (m2 && m2.__kw) {
                        m2.__kw.body.innerHTML = '';
                        var p2 = document.createElement('p');
                        p2.textContent = '更新包已就绪，程序马上重启完成安装。';
                        m2.__kw.body.appendChild(p2);
                      }
                    }
                  })
                  .catch(function () {
                    var m3 = document.querySelector('.kw-mask');
                    if (m3 && m3.__kw) {
                      m3.__kw.body.innerHTML = '';
                      var p3 = document.createElement('p');
                      p3.textContent = '更新请求没有返回，可能已被其他程序占用，请稍后重试。';
                      m3.__kw.body.appendChild(p3);
                      m3.__kw.primary.textContent = '关闭';
                      m3.__kw.primary.disabled = false;
                      var b3 = m3.querySelector('.kw-bar');
                      if (b3) b3.remove();
                    }
                  });
              });
            } else if (d.status === 'unconfigured') {
              kwAlert({
                title: '还没有配置更新源',
                lines: ['程序会去读一份更新清单来判断有没有新版本，现在还没找到这份清单。'],
                hintHtml: '把 <code>update.json</code> 放到 Keyworld.exe 同一个文件夹，内容形如：<br>' +
                  '<code>{"version":"0.3.2","url":"下载地址","notes":"更新说明"}</code><br><br>' +
                  '或者新建注册表字符串值 <code>HKCU\\\\Software\\\\Keyworld\\\\UpdateManifestUrl</code>，指向清单的完整网址。'
              });
            } else {
              kwAlert({
                title: '检查更新失败',
                lines: ['连不上更新源，或者清单内容的格式不对。'],
                hint: '确认 update.json 里的 url 可以直接下载到 zip，且本机能正常上网。'
              });
            }
          })
          .catch(function () {
            kwAlert({ title: '检查更新失败', lines: ['本地服务没有响应，请重启程序后再试。'] });
          })
          .then(function () {
            updateBtn.disabled = false;
            updateBtn.textContent = original;
          });
      });
    }

    function renderAuto(enabled) {
      if (!autoBtn) return;
      autoBtn.textContent = enabled ? '关闭开机自启' : '开机自启';
      autoBtn.setAttribute('aria-pressed', enabled ? 'true' : 'false');
    }

    function loadAuto() {
      fetch('/autostart', { cache: 'no-store' })
        .then(function (r) { return r.json(); })
        .then(function (d) { renderAuto(!!d.enabled); })
        .catch(function () { });
    }

    if (autoBtn) {
      autoBtn.addEventListener('click', function () {
        var on = autoBtn.getAttribute('aria-pressed') === 'true';
        fetch('/autostart?set=' + (on ? 0 : 1), { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(function (d) { renderAuto(!!d.enabled); })
          .catch(function () { });
      });
    }

    loadAuto();

    var NAMED = {
      Space: ' ', Enter: 'Enter', Backspace: 'Backspace', Tab: 'Tab', Escape: 'Escape',
      CapsLock: 'CapsLock', ShiftLeft: 'Shift', ShiftRight: 'Shift', ControlLeft: 'Control',
      ControlRight: 'Control', AltLeft: 'Alt', AltRight: 'Alt', MetaLeft: 'Meta', MetaRight: 'Meta',
      ArrowLeft: 'ArrowLeft', ArrowUp: 'ArrowUp', ArrowRight: 'ArrowRight', ArrowDown: 'ArrowDown',
      Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown', Insert: 'Insert', Delete: 'Delete',
      Semicolon: ';', Equal: '=', Comma: ',', Minus: '-', Period: '.', Slash: '/', Backquote: '${'`'}',
      BracketLeft: '[', Backslash: '\\\\\\\\', BracketRight: ']', Quote: "'",
      NumpadMultiply: '*', NumpadAdd: '+', NumpadSubtract: '-', NumpadDecimal: '.', NumpadDivide: '/', NumLock: 'NumLock'
    };

    function keyOf(code) {
      if (NAMED[code]) return NAMED[code];
      if (/^Key[A-Z]$/.test(code)) return code.charAt(3).toLowerCase();
      if (/^Digit[0-9]$/.test(code)) return code.charAt(5);
      if (/^Numpad[0-9]$/.test(code)) return code.charAt(6);
      if (/^F[0-9]{1,2}$/.test(code)) return code;
      return 'Unidentified';
    }

    function render() {
      if (!panel) return;
      panel.hidden = false;
      if (statusEl) {
        statusEl.textContent = active ? '背景音已开' : '背景音已关';
        statusEl.title = active
          ? '后台音效已开启，在微信、Word 等任意应用里打字也有声音'
          : '后台音效未开启';
      }
      if (toggleEl) {
        toggleEl.textContent = active ? '关闭后台音效' : '开启后台音效';
        toggleEl.setAttribute('aria-pressed', active ? 'true' : 'false');
      }
    }

    function dispatchKey(code, down) {
      // 窗口在前台时由页面自己的键盘监听处理，避免重音
      if (document.hasFocus()) return;
      try {
        document.dispatchEvent(new KeyboardEvent(down ? 'keydown' : 'keyup', {
          code: code, key: keyOf(code), bubbles: true, cancelable: true
        }));
      } catch (error) { }
    }

    function connect() {
      if (typeof EventSource === 'undefined') return;
      var source = new EventSource('/events');
      source.onmessage = function (event) {
        var message;
        try { message = JSON.parse(event.data); } catch (error) { return; }
        if (message.type === 'key') dispatchKey(message.code, message.down);
        else if (message.type === 'state') { active = !!message.active; render(); }
      };
    }

    if (toggleEl) {
      toggleEl.addEventListener('click', function () {
        // 借一次「试听」点击解锁 Web Audio，否则后台音效可能因自动播放策略无声
        var preview = document.getElementById('preview');
        if (preview) { try { preview.click(); } catch (error) { } }
        fetch('/toggle', { cache: 'no-store' }).catch(function () { });
      });
    }

    // ---- 按键次数统计 ----
    (function () {
      var host = document.querySelector('.switch-section');
      if (!host || !host.parentNode) return;

      var section = document.createElement('section');
      section.className = 'kw-stats';
      section.id = 'kw-stats';
      section.setAttribute('data-on', '1');
      section.innerHTML =
        '<div class="kw-stats-head">' +
          '<div>' +
            '<h2>键盘使用统计</h2>' +
            '<p class="kw-stats-sub">今天敲了多少下，哪些键按得最多</p>' +
          '</div>' +
          '<div class="kw-stats-actions">' +
            '<button class="button" type="button" id="kw-stats-toggle">统计已开启</button>' +
            '<button class="button" type="button" id="kw-stats-reset">清零</button>' +
          '</div>' +
        '</div>' +
        '<div class="kw-stats-grid">' +
          '<div class="kw-stat"><b id="kw-today">0</b><span>今日按键</span></div>' +
          '<div class="kw-stat"><b id="kw-week">0</b><span>本周（周一起）</span></div>' +
          '<div class="kw-stat"><b id="kw-month">0</b><span>本月</span></div>' +
          '<div class="kw-stat"><b id="kw-rate">0</b><span>每分钟</span></div>' +
          '<div class="kw-stat"><b id="kw-session">0</b><span>本次运行</span></div>' +
          '<div class="kw-stat"><b id="kw-total">0</b><span>累计</span></div>' +
        '</div>' +
        '<div class="kw-trend-head">' +
          '<span class="kw-trend-title">近 30 天打字趋势</span>' +
          '<span class="kw-trend-sub"><i></i>每天按键次数</span>' +
        '</div>' +
        '<div class="kw-trend">' +
          '<svg id="kw-trend-svg" viewBox="0 0 720 168" preserveAspectRatio="none" aria-label="近 30 天每日按键趋势"></svg>' +
          '<div class="kw-trend-tip" id="kw-trend-tip" hidden></div>' +
        '</div>' +
        '<div class="kw-trend-axis" id="kw-trend-axis"></div>' +
        '<div class="kw-hourly-title">今日每小时分布</div>' +
        '<div class="kw-hourly" id="kw-hourly" aria-label="今日每小时按键分布"></div>' +
        '<div class="kw-axis"><span>0 点</span><span>6 点</span><span>12 点</span><span>18 点</span><span>23 点</span></div>' +
        '<div class="kw-stats-foot"><span class="kw-foot-label">最常用</span><span id="kw-top"></span></div>' +
        '<div class="kw-keys-title">每个键的明细（今日）</div>' +
        '<div class="kw-keys" id="kw-keys"></div>' +
        '<div class="kw-stats-foot" id="kw-extra" hidden><span class="kw-foot-label">其他键</span><span id="kw-extra-list"></span></div>' +
        '<div class="kw-stats-off-hint" id="kw-off-hint" hidden>统计已关闭，按键不再计数。</div>';
      host.parentNode.insertBefore(section, host);

      var elToday = document.getElementById('kw-today');
      var elWeek = document.getElementById('kw-week');
      var elMonth = document.getElementById('kw-month');
      var elRate = document.getElementById('kw-rate');
      var elSession = document.getElementById('kw-session');
      var elTotal = document.getElementById('kw-total');
      var elHourly = document.getElementById('kw-hourly');
      var elTop = document.getElementById('kw-top');
      var elOff = document.getElementById('kw-off-hint');
      var btnToggle = document.getElementById('kw-stats-toggle');
      var btnReset = document.getElementById('kw-stats-reset');

      // ---- 近 30 天趋势曲线（SVG，平滑贝塞尔 + 渐变面积）----
      var trendSvg = document.getElementById('kw-trend-svg');
      var trendTip = document.getElementById('kw-trend-tip');
      var trendAxis = document.getElementById('kw-trend-axis');
      var trendData = [];

      function trendSmoothPath(p) {
        if (!p.length) return '';
        if (p.length === 1) return 'M ' + p[0][0] + ' ' + p[0][1];
        var d = 'M ' + p[0][0] + ' ' + p[0][1];
        for (var i = 0; i < p.length - 1; i++) {
          var p0 = p[i - 1] || p[i], p1 = p[i], p2 = p[i + 1], p3 = p[i + 2] || p2;
          var c1x = p1[0] + (p2[0] - p0[0]) / 6, c1y = p1[1] + (p2[1] - p0[1]) / 6;
          var c2x = p2[0] - (p3[0] - p1[0]) / 6, c2y = p2[1] - (p3[1] - p1[1]) / 6;
          d += ' C ' + c1x + ' ' + c1y + ', ' + c2x + ' ' + c2y + ', ' + p2[0] + ' ' + p2[1];
        }
        return d;
      }

      function drawTrend(data) {
        if (!trendSvg || !data || !data.length) return;
        trendData = data;
        var W = 720, H = 168, padL = 14, padR = 14, padT = 18, padB = 22;
        var n = data.length;
        var max = 1, maxIdx = 0;
        for (var i = 0; i < n; i++) { if (data[i][1] > max) { max = data[i][1]; maxIdx = i; } }

        var innerW = W - padL - padR, innerH = H - padT - padB;
        function px(i) { return padL + (n === 1 ? innerW / 2 : innerW * i / (n - 1)); }
        function py(v) { return padT + innerH * (1 - v / max); }

        var pts = [];
        for (var j = 0; j < n; j++) pts.push([px(j), py(data[j][1])]);

        var line = trendSmoothPath(pts);
        var area = line + ' L ' + px(n - 1) + ' ' + (H - padB) + ' L ' + px(0) + ' ' + (H - padB) + ' Z';

        var s = '';
        s += '<defs>';
        s += '<linearGradient id="kw-trend-fill" x1="0" y1="0" x2="0" y2="1">';
        s += '<stop offset="0%" stop-color="#7c63ee" stop-opacity="0.30"/>';
        s += '<stop offset="65%" stop-color="#9b86ff" stop-opacity="0.10"/>';
        s += '<stop offset="100%" stop-color="#b7a6ff" stop-opacity="0"/>';
        s += '</linearGradient>';
        s += '<linearGradient id="kw-trend-line" x1="0" y1="0" x2="1" y2="0">';
        s += '<stop offset="0%" stop-color="#8f7bff"/><stop offset="100%" stop-color="#6c5ce7"/>';
        s += '</linearGradient>';
        s += '</defs>';

        // 三条横向参考线
        for (var g = 0; g < 3; g++) {
          var gy = padT + innerH * g / 2;
          s += '<line class="kw-trend-grid" x1="' + padL + '" y1="' + gy + '" x2="' + (W - padR) + '" y2="' + gy + '"/>';
        }

        s += '<path d="' + area + '" fill="url(#kw-trend-fill)"/>';
        s += '<path d="' + line + '" fill="none" stroke="url(#kw-trend-line)" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"/>';

        // 峰值点 + 最新点
        var maxIdx = 0;
        for (var k = 0; k < n; k++) { if (data[k][1] > data[maxIdx][1]) maxIdx = k; }
        if (maxIdx !== n - 1) {
          s += '<circle cx="' + pts[maxIdx][0] + '" cy="' + pts[maxIdx][1] + '" r="3.4" fill="#fff" stroke="#9b86ff" stroke-width="2"/>';
        }
        s += '<circle cx="' + pts[n - 1][0] + '" cy="' + pts[n - 1][1] + '" r="5.6" fill="#fff"/>';
        s += '<circle cx="' + pts[n - 1][0] + '" cy="' + pts[n - 1][1] + '" r="3.1" fill="#6c5ce7"/>';

        // 交互热区
        for (var t = 0; t < n; t++) {
          var half = innerW / Math.max(1, n - 1) / 2;
          s += '<rect class="kw-trend-hit" x="' + (pts[t][0] - half) + '" y="' + padT + '" width="' + (half * 2) +
            '" height="' + innerH + '" data-i="' + t + '"/>';
        }
        trendSvg.innerHTML = s;

        trendAxis.innerHTML = '<span>' + data[0][0] + '</span><span>' + data[Math.floor(n / 2)][0] +
          '</span><span>' + data[n - 1][0] + '（今天）</span>';

        var rects = trendSvg.querySelectorAll('rect[data-i]');
        for (var r = 0; r < rects.length; r++) {
          rects[r].addEventListener('mouseenter', function (ev) {
            var idx = parseInt(ev.currentTarget.getAttribute('data-i'), 10);
            var item = trendData[idx];
            if (!item) return;
            var box = trendSvg.getBoundingClientRect();
            var ratio = pts[idx][0] / W;
            trendTip.innerHTML = item[0] + ' · <b>' + fmt(item[1]) + '</b> 次';
            trendTip.style.left = (box.width * ratio) + 'px';
            trendTip.style.top = (box.height * (pts[idx][1] / H)) + 'px';
            trendTip.hidden = false;
          });
          rects[r].addEventListener('mouseleave', function () { trendTip.hidden = true; });
        }
      }

      var bars = [];
      for (var h = 0; h < 24; h++) {
        var bar = document.createElement('i');
        bar.setAttribute('title', h + ' 点');
        elHourly.appendChild(bar);
        bars.push(bar);
      }

      function fmt(n) {
        return String(n === undefined || n === null ? 0 : n).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
      }

      // ---- 每个键的明细：按真实键位排一张键盘，每个键单独显示自己的次数 ----
      var elKeys = document.getElementById('kw-keys');
      var elExtra = document.getElementById('kw-extra');
      var elExtraList = document.getElementById('kw-extra-list');
      var cellByCode = {};

      var ROWS = [
        [['Backquote', '\u0060', 1], ['Digit1', '1', 1], ['Digit2', '2', 1], ['Digit3', '3', 1],
         ['Digit4', '4', 1], ['Digit5', '5', 1], ['Digit6', '6', 1], ['Digit7', '7', 1],
         ['Digit8', '8', 1], ['Digit9', '9', 1], ['Digit0', '0', 1], ['Minus', '-', 1],
         ['Equal', '=', 1], ['Backspace', '退格', 2]],
        [['Tab', 'Tab', 1.6], ['KeyQ', 'Q'], ['KeyW', 'W'], ['KeyE', 'E'], ['KeyR', 'R'],
         ['KeyT', 'T'], ['KeyY', 'Y'], ['KeyU', 'U'], ['KeyI', 'I'], ['KeyO', 'O'],
         ['KeyP', 'P'], ['BracketLeft', '[', 1], ['BracketRight', ']', 1], ['Backslash', '\\\\', 1.4]],
        [['CapsLock', 'Caps', 1.9], ['KeyA', 'A'], ['KeyS', 'S'], ['KeyD', 'D'], ['KeyF', 'F'],
         ['KeyG', 'G'], ['KeyH', 'H'], ['KeyJ', 'J'], ['KeyK', 'K'], ['KeyL', 'L'],
         ['Semicolon', ';', 1], ['Quote', "'", 1], ['Enter', '回车', 2.1]],
        [['ShiftLeft', 'Shift', 2.4], ['KeyZ', 'Z'], ['KeyX', 'X'], ['KeyC', 'C'], ['KeyV', 'V'],
         ['KeyB', 'B'], ['KeyN', 'N'], ['KeyM', 'M'], ['Comma', ',', 1], ['Period', '.', 1],
         ['Slash', '/', 1], ['ShiftRight', 'Shift', 2.4]],
        [['ControlLeft', 'Ctrl', 1.3], ['MetaLeft', 'Win', 1.1], ['AltLeft', 'Alt', 1.1],
         ['Space', '空格', 6], ['AltRight', 'Alt', 1.1], ['MetaRight', 'Win', 1.1],
         ['ControlRight', 'Ctrl', 1.3]]
      ];

      for (var r = 0; r < ROWS.length; r++) {
        var rowEl = document.createElement('div');
        rowEl.className = 'kw-krow';
        for (var c = 0; c < ROWS[r].length; c++) {
          var spec = ROWS[r][c];
          var cell = document.createElement('div');
          cell.className = 'kw-kc';
          cell.style.setProperty('--w', spec[2] || 1);
          cell.setAttribute('data-n', '0');
          cell.setAttribute('title', spec[0]);
          cell.innerHTML = '<span>' + spec[1] + '</span><b>0</b>';
          cellByCode[spec[0]] = cell;
          rowEl.appendChild(cell);
        }
        elKeys.appendChild(rowEl);
      }

      function paintKeys(keys) {
        var counts = {};
        var max = 1;
        for (var i = 0; i < keys.length; i++) {
          counts[keys[i][0]] = keys[i][1];
          if (keys[i][1] > max) max = keys[i][1];
        }
        var extras = [];
        for (var code in counts) {
          if (!Object.prototype.hasOwnProperty.call(counts, code)) continue;
          var n = counts[code];
          var cell = cellByCode[code];
          if (!cell) {
            if (n > 0) extras.push('<span class="kw-chip">' + keyLabel(code) + ' <em>' + fmt(n) + '</em></span>');
            continue;
          }
          cell.setAttribute('data-n', n > 0 ? '1' : '0');
          cell.querySelector('b').textContent = n;
          if (n > 0) {
            var ratio = n / max;
            cell.setAttribute('data-hot', ratio > 0.6 ? '1' : '0');
            cell.style.background = 'rgba(108, 92, 231, ' + (0.10 + 0.68 * ratio).toFixed(3) + ')';
            cell.style.borderColor = 'rgba(108, 92, 231, ' + (0.16 + 0.45 * ratio).toFixed(3) + ')';
            cell.style.color = ratio > 0.45 ? '#3b2f8a' : '';
          } else {
            cell.setAttribute('data-hot', '0');
            cell.style.background = '';
            cell.style.borderColor = '';
            cell.style.color = '';
          }
        }
        for (var code2 in cellByCode) {
          if (Object.prototype.hasOwnProperty.call(counts, code2)) continue;
          var c2 = cellByCode[code2];
          c2.setAttribute('data-n', '0');
          c2.setAttribute('data-hot', '0');
          c2.querySelector('b').textContent = '0';
          c2.style.background = '';
          c2.style.borderColor = '';
          c2.style.color = '';
        }
        if (extras.length) {
          elExtraList.innerHTML = extras.join('');
          elExtra.hidden = false;
        } else {
          elExtra.hidden = true;
          elExtraList.innerHTML = '';
        }
      }

      var KEY_LABEL = {
        Space: '空格', Enter: '回车', Backspace: '退格', Tab: 'Tab', Escape: 'Esc',
        CapsLock: 'Caps', ShiftLeft: 'L-Shift', ShiftRight: 'R-Shift',
        ControlLeft: 'L-Ctrl', ControlRight: 'R-Ctrl', AltLeft: 'L-Alt', AltRight: 'R-Alt',
        ArrowUp: '↑', ArrowDown: '↓', ArrowLeft: '←', ArrowRight: '→',
        Semicolon: ';', Equal: '=', Comma: ',', Minus: '-', Period: '.', Slash: '/',
        Backquote: '\\u0060', BracketLeft: '[', Backslash: '\\\\', BracketRight: ']', Quote: "'"
      };

      function keyLabel(code) {
        if (KEY_LABEL[code]) return KEY_LABEL[code];
        if (/^Key[A-Z]$/.test(code)) return code.charAt(3);
        if (/^Digit[0-9]$/.test(code)) return code.charAt(5);
        if (/^Numpad[0-9]$/.test(code)) return 'Num' + code.charAt(6);
        return code;
      }

      function render(d) {
        if (!d) return;
        var on = !!d.enabled;
        section.setAttribute('data-on', on ? '1' : '0');
        btnToggle.textContent = on ? '统计已开启' : '统计已关闭';
        btnToggle.setAttribute('aria-pressed', on ? 'true' : 'false');
        elOff.hidden = on;

        elToday.textContent = fmt(d.today);
        elWeek.textContent = fmt(d.week);
        elMonth.textContent = fmt(d.month);
        elRate.textContent = fmt(d.rate);
        elSession.textContent = fmt(d.session);
        elTotal.textContent = fmt(d.total);
        drawTrend(d.daily || []);

        var hourly = d.hourly || [];
        var max = 1;
        for (var i = 0; i < hourly.length; i++) if (hourly[i] > max) max = hourly[i];
        var nowHour = new Date().getHours();
        for (var j = 0; j < bars.length; j++) {
          var value = hourly[j] || 0;
          var pct = value === 0 ? 0 : Math.max(6, Math.round((value / max) * 100));
          bars[j].style.height = pct + '%';
          if (j === nowHour) bars[j].className = 'now';
          else bars[j].className = '';
        }

        var top = d.top || [];
        if (!top.length) {
          elTop.innerHTML = '<span class="kw-chip">还没有按键记录</span>';
        } else {
          var chips = [];
          for (var k = 0; k < top.length && k < 6; k++) {
            chips.push('<span class="kw-chip">' + keyLabel(top[k][0]) + ' <em>' + fmt(top[k][1]) + '</em></span>');
          }
          elTop.innerHTML = chips.join('');
        }

        paintKeys(d.keys || d.top || []);
      }

      function load() {
        fetch('/stats', { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(render)
          .catch(function () { });
      }

      btnToggle.addEventListener('click', function () {
        var on = section.getAttribute('data-on') === '1';
        fetch('/stats/settings?set=' + (on ? '0' : '1'), { cache: 'no-store' })
          .then(function (r) { return r.json(); })
          .then(render)
          .catch(function () { });
      });

      btnReset.addEventListener('click', function () {
        kwDialog({
          title: '清零统计',
          lines: ['今日、本次运行和累计的按键次数都会归零，这个操作不能撤销。'],
          okText: '清零',
          cancelText: '取消'
        }).then(function (ok) {
          if (!ok) return;
          fetch('/stats/settings?reset=1', { cache: 'no-store' })
            .then(function (r) { return r.json(); })
            .then(render)
            .catch(function () { });
        });
      });

      load();
      setInterval(function () {
        if (!document.hidden) load();
      }, 1500);
    })();

    // ---- 轴体列表：展开/收起全部 ----
    (function () {
      var controls = document.querySelector('.switch-controls');
      var switches = document.getElementById('switches');
      if (!controls || !switches) return;

      var btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'button';
      btn.id = 'kw-switch-all';
      btn.textContent = '全部';
      btn.title = '一次显示全部轴体';
      btn.setAttribute('aria-pressed', 'false');
      controls.appendChild(btn);

      var opened = false;
      function apply() {
        if (opened) switches.classList.add('kw-all');
        else switches.classList.remove('kw-all');
        btn.setAttribute('aria-pressed', opened ? 'true' : 'false');
        btn.textContent = opened ? '收起' : '全部';
        var prev = document.getElementById('switch-prev');
        var next = document.getElementById('switch-next');
        if (prev) prev.style.display = opened ? 'none' : '';
        if (next) next.style.display = opened ? 'none' : '';
      }
      btn.addEventListener('click', function () {
        opened = !opened;
        apply();
      });
      // 搜索时保持当前展开状态
      var q = document.getElementById('switch-query');
      if (q) q.addEventListener('input', function () { if (opened) apply(); });
    })();

    render();
    connect();
  })();
  </script>
`;

html = html.replace(/\s*<\/body>/, shim + '</body>');

// 窗口（Edge --app）和任务栏的图标取页面 favicon。这里给一串尺寸的 PNG，
// 让 Chromium 按需要的实际像素挑对应那张，避免把 16px 拉伸到 40px 变糊
const iconLinks = [16, 20, 24, 32, 40, 48, 64, 96, 128, 192, 256]
  .map(s => `  <link rel="icon" type="image/png" sizes="${s}x${s}" href="./icons/favicon-${s}.png">`)
  .join('\n') + '\n  <link rel="icon" type="image/x-icon" href="./app.ico">';
html = html.replace(/(<meta charset="UTF-8">)/i, '$1\n' + iconLinks);

// 把 PBT 键帽版本和内嵌清单里的同名轴体区分开，避免看起来像重复/漏项
const startTag = html.indexOf('window.keyworldCatalog');
if (startTag >= 0) {
  try {
    const open = html.indexOf('[', startTag);
    let depth = 0, end = -1, inStr = false, quote = '', esc = false;
    for (let i = open; i < html.length; i++) {
      const ch = html[i];
      if (inStr) {
        if (esc) { esc = false; continue; }
        if (ch === '\\') { esc = true; continue; }
        if (ch === quote) inStr = false;
        continue;
      }
      if (ch === '"' || ch === "'") { inStr = true; quote = ch; continue; }
      if (ch === '[') depth++;
      else if (ch === ']') { depth--; if (depth === 0) { end = i; break; } }
    }
    if (end > open) {
      const raw = html.slice(open, end + 1);
      const list = JSON.parse(raw);
      let changed = 0;
      const renamed = list.map((p) => {
        if (/-pbt$/.test(p.id) && !/PBT/.test(p.name)) {
          changed++;
          return Object.assign({}, p, { name: p.name + ' PBT' });
        }
        return p;
      });
      if (changed) {
        html = html.slice(0, open) + JSON.stringify(renamed) + html.slice(end + 1);
        console.log('pbt renamed', changed);
      }
    }
  } catch (e) {
    console.log('pbt rename skipped:', e.message);
  }
}

fs.writeFileSync(target, html);
console.log('patched size', html.length);

