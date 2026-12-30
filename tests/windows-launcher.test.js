'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { setTimeout: delay } = require('node:timers/promises');

const root = path.resolve(__dirname, '..');
const exe = '学习中心.exe';

test('Windows 启动器：端口冲突、首次启动、保留数据和重复打开', {
  skip: process.platform !== 'win32',
}, async (t) => {
  const scratch = path.join(__dirname, '.tmp');
  fs.mkdirSync(scratch, { recursive: true });
  const dir = fs.mkdtempSync(path.join(scratch, '中文 便携版-'));
  const file = (...parts) => path.join(dir, ...parts);
  const run = async () => {
    const child = spawn(file(exe), ['--no-browser'], {
      cwd: root, windowsHide: true, stdio: 'ignore', timeout: 25000,
    });
    const [code] = await once(child, 'exit');
    if (code !== 0) throw Object.assign(new Error('启动器退出码 ' + code), { code });
  };
  const foreign = http.createServer((req, res) => res.end('other app'));
  await new Promise(resolve => foreign.listen(0, '127.0.0.1', resolve));
  const port = foreign.address().port;
  const url = 'http://127.0.0.1:' + port;
  t.after(async () => {
    if (foreign.listening) foreign.close();
    fs.writeFileSync(file('stop'), '');
    for (let i = 0; i < 80 && fs.existsSync(file('running')); i++) await delay(50);
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
  });
  fs.copyFileSync(path.join(root, exe), file(exe));
  fs.mkdirSync(file('data'));
  fs.mkdirSync(file('public'));
  fs.writeFileSync(file('public', 'index.html'), '<title>test</title>');
  fs.copyFileSync(path.join(root, 'templates/db.template.json'), file('data/db.template.json'));
  fs.writeFileSync(file('local.bat'), [
    'set "NODE_BIN=' + process.execPath + '"', 'set "PORT=' + port + '"',
    'echo unexpected > executed', '',
  ].join('\r\n'));
  // 在独立目录调用真实服务，禁用后台更新并让测试服务自行退出。
  fs.writeFileSync(file('server.js'), [
    "const fs = require('node:fs');",
    "fs.appendFileSync('starts', process.pid + '\\n');",
    "fs.writeFileSync('running', '1');",
    "process.on('exit', () => fs.rmSync('running', {force:true}));",
    "setInterval(() => { if (fs.existsSync('stop')) process.exit(0); }, 40);",
    "setTimeout(() => process.exit(1), 40000);",
    "require(" + JSON.stringify(path.join(root, 'lib/updates.js')) + ").createUpdateChecker = () => ({ on(){}, setCustomUrl(){}, start(){} });",
    "const hub = require(" + JSON.stringify(path.join(root, 'server.js')) + ").createHubServer({",
    "  host:process.env.HOST, port:Number(process.env.PORT), dataDir:__dirname + '/data', quiet:true",
    "}); hub.listen();",
  ].join('\n'));
  await assert.rejects(run(), { code: 1 });
  assert.equal(await (await fetch(url)).text(), 'other app');
  assert.equal(fs.existsSync(file('starts')), false);
  await new Promise(resolve => { foreign.close(resolve); foreign.closeAllConnections(); });
  await run();
  assert.equal((await (await fetch(url + '/api/session')).json()).requirePassword, false);
  const db = file('data/db.json');
  const content = fs.readFileSync(db, 'utf8');
  assert.deepEqual(JSON.parse(content).courses, []);
  assert.equal(fs.existsSync(file('executed')), false);
  await run();
  assert.equal(fs.readFileSync(file('starts'), 'utf8').trim().split('\n').length, 1);
  fs.writeFileSync(file('stop'), '');
  for (let i = 0; i < 80 && fs.existsSync(file('running')); i++) await delay(50);
  assert.equal(fs.existsSync(file('running')), false);
  fs.unlinkSync(file('stop'));
  const saved = JSON.parse(content);
  saved.settings.title = '保留已有记录';
  fs.writeFileSync(db, JSON.stringify(saved));
  await run();
  assert.deepEqual(JSON.parse(fs.readFileSync(db, 'utf8')), saved);
});
