import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import test from 'node:test';
import { setTimeout as delay } from 'node:timers/promises';
import { chromium } from 'playwright-core';
import { createClient } from '../../packages/sdk/dist/index.js';

async function startAgent(dir) {
  const exe = process.platform === 'win32' ? 'OpenTwainPrint.Agent.exe' : 'OpenTwainPrint.Agent';
  const child = spawn(join(dir, exe), [], {
    cwd: dir, stdio: ['ignore', 'pipe', 'inherit'],
    env: {
      ...process.env, OTP_DATA_DIR: join(dir, 'data'),
      OTP_HEADLESS: '1',
      OTP_MOCK: '1',
      Kestrel__Endpoints__Test__Url: 'http://127.0.0.1:0',
      Logging__LogLevel__Default: 'Warning',
      'Logging__LogLevel__Microsoft.Hosting.Lifetime': 'Information',
    },
  });
  const exited = once(child, 'exit');
  const lines = createInterface({ input: child.stdout });
  const timeout = setTimeout(() => child.kill(), 15000);
  try {
    for await (const line of lines) {
      const url = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)?.[1];
      if (url) return { url, client: createClient({ baseUrl: url }), stop: async () => {
        child.kill();
        await exited;
      } };
    }
    throw new Error('Agent did not start');
  } finally {
    clearTimeout(timeout);
  }
}

async function waitStatus(client, job, status) {
  const deadline = Date.now() + 60000;
  while (job.status !== status && Date.now() < deadline) {
    await delay(100);
    job = await client.job(job.kind, job.jobId);
  }
  assert.equal(job.status, status);
  return job;
}

test('Mock Agent reliability', async t => {
  const dir = await mkdtemp(join(tmpdir(), 'otp-e2e-'));
  let agent, browser;
  try {
    execFileSync('dotnet', ['build', 'src/OpenTwainPrint.Agent', '-f', 'net10.0', '-o', dir], { stdio: 'inherit' });
    execFileSync(process.execPath, ['node_modules/vite/bin/vite.js', 'build', '--logLevel', 'warn', '--outDir', join(dir, 'wwwroot')],
      { cwd: 'apps/console', stdio: 'inherit' });
    agent = await startAgent(dir);
    const { client, url } = agent;
    browser = await chromium.launch({ channel: process.env.OTP_BROWSER || 'msedge' });
    const pdf = await fetch(`${url}/api/v1/mock/marks.pdf?pages=1`).then(r => r.blob());
    const print = { deviceId: 'mock-printer', mockScenario: 'outOfPaper' };

    await t.test('presets only edit the form and calibration is scoped to the selected tray', async () => {
      const page = await browser.newPage();
      page.setDefaultTimeout(8000);
      page.on('dialog', dialog => dialog.accept());
      const jobs = [];
      page.on('request', r => { if (r.method() === 'POST' && r.url().endsWith('/jobs')) jobs.push(r.url()); });
      await page.goto(url + '#console');
      await page.getByLabel('选择扫描设备').selectOption('mock-scanner');
      const scanBar = page.locator('.ctl-scan .preset-bar');
      const scanSelect = scanBar.locator('.preset-select');
      await scanSelect.selectOption({ label: 'A3 双面试卷' });
      await scanBar.getByRole('button', {name:'应用', exact:true}).click();
      assert.equal(await page.locator('.ctl-scan').getByLabel('纸张大小').inputValue(), 'A3');
      const manage = scanBar.getByRole('button', {name:'管理扫描预设'});
      await manage.click();
      const scanDlg = page.getByRole('dialog', {name:'管理扫描预设'});
      await scanDlg.waitFor();
      assert.equal(await scanDlg.evaluate(el => el.contains(document.activeElement)), true);
      const lastAction = scanDlg.getByRole('button', {name:'恢复默认'});
      const closeDialog = scanDlg.getByRole('button', {name:'关闭'});
      await lastAction.focus();
      await page.keyboard.press('Tab');
      assert.equal(await closeDialog.evaluate(el => el === document.activeElement), true);
      await page.keyboard.press('Shift+Tab');
      assert.equal(await lastAction.evaluate(el => el === document.activeElement), true);
      await page.keyboard.press('Escape');
      await scanDlg.waitFor({state:'hidden'});
      assert.equal(await manage.evaluate(el => el === document.activeElement), true);
      await manage.click();
      await scanDlg.getByLabel('预设名称').fill('期末考试');
      await scanDlg.getByRole('button', {name:'另存当前'}).click();
      await scanSelect.locator('option', {hasText:'期末考试'}).waitFor({state:'attached'});
      await page.reload();
      await page.getByLabel('选择扫描设备').selectOption('mock-scanner');
      await scanSelect.locator('option', {hasText:'期末考试'}).waitFor({state:'attached'});
      await scanSelect.selectOption({ label: '期末考试' });
      await scanBar.getByRole('button', {name:'应用', exact:true}).click();
      assert.equal(await page.locator('.ctl-scan').getByLabel('纸张大小').inputValue(), 'A3');
      await scanBar.getByRole('button', {name:'管理扫描预设'}).click();
      const download = page.waitForEvent('download');
      await scanDlg.getByRole('button', {name:'导出', exact:true}).click();
      const exported = await (await download).path();
      await scanDlg.getByLabel('预设名称').fill('期末备用');
      await scanDlg.getByRole('button', {name:'复制为新名称'}).click();
      await scanSelect.locator('option', {hasText:'期末备用'}).waitFor({state:'attached'});
      const choose = page.waitForEvent('filechooser');
      await scanDlg.getByRole('button', {name:'导入', exact:true}).click();
      await (await choose).setFiles(exported);
      await scanSelect.locator('option', {hasText:'期末备用'}).waitFor({state:'detached'});
      await scanDlg.getByRole('button', {name:'恢复默认'}).click();
      await scanSelect.locator('option', {hasText:'期末考试'}).waitFor({state:'detached'});
      await scanDlg.getByRole('button', {name:'关闭'}).click();
      await page.locator('#ctl-tab-print').click();
      await page.getByLabel('选择打印设备').selectOption('mock-printer');
      const printBar = page.locator('.ctl-print .preset-bar');
      const printPreset = printBar.locator('.preset-select option', {hasText:'原卷红笔套印'});
      await printBar.locator('.preset-select').selectOption(await printPreset.getAttribute('value'));
      const copies = page.locator('#ctl-print-copies');
      await copies.fill('');
      assert.equal(await copies.inputValue(), '');
      await copies.pressSequentially('12');
      await copies.blur();
      assert.equal(await copies.inputValue(), '12');
      await printBar.getByRole('button', {name:'应用', exact:true}).click();
      const calibration = page.locator('.ctl-calibrate summary');
      const x = page.locator('#ctl-off-x');
      const y = page.locator('#ctl-off-y');
      assert.equal(await x.isVisible(), false);
      await calibration.click();
      assert.equal(await x.inputValue(), '0');
      assert.equal(await y.inputValue(), '0');
      await x.fill('');
      assert.equal(await x.inputValue(), '');
      await x.pressSequentially('-1.2');
      assert.equal(await x.inputValue(), '-1.2');
      await x.blur();
      await calibration.click();
      assert.match(await calibration.innerText(), /已生效 X -1\.2/);
      await calibration.click();
      const act = async (label, action) => {
        const response = page.waitForResponse(r => r.url().endsWith('/calibrations/' + action));
        await page.getByRole('button', {name:label, exact:true}).click();
        const result = await response;
        assert.equal(result.status(), 200);
        return result.json();
      };
      assert.equal((await act('保存', 'save')).x, -1.2);
      await page.locator('#ctl-print-tray').selectOption('tray-1');
      assert.equal(Number(await x.inputValue()), 0);
      assert.equal((await act('读取并应用', 'read')).found, false);
      await page.locator('#ctl-print-tray').selectOption('byPassTray');
      assert.equal((await act('读取并应用', 'read')).x, -1.2);
      await page.waitForFunction(() => Number(document.querySelector('#ctl-off-x').value) === -1.2);
      await act('删除已保存偏移', 'delete');
      assert.equal((await act('读取并应用', 'read')).found, false);
      assert.deepEqual(jobs, []);
      const blocked = await page.request.post(url + '/api/v1/print/calibrations/save', {
        headers: {Origin:'https://example.org', 'X-OTP-Local':'1'}, data: {} });
      assert.equal(blocked.status(), 403);
      await page.close();
    });

    await t.test('submit only advertised scanner options without mock parameters', async () => {
      const page = await browser.newPage();
      const scanner = {
        deviceId: 'test-wia', name: 'Test flatbed', mock: false, protocol: 'wia',
        canScan: true, canPrint: false, status: 'online',
      };
      // Keep this test independent of installed scanners and never submit to hardware.
      await page.route('**/devices/discover', async route => {
        const response = await route.fetch();
        await route.fulfill({ response, json: [...await response.json(), scanner] });
      });
      await page.route('**/devices/test-wia/capabilities', route => route.fulfill({ json: {
        dpi: [200, 300], colorModes: ['grayscale', 'color'], paperSources: ['flatbed', 'feeder'], pageSizes: ['A4'],
        scanSources: [
          { paperSource: 'flatbed', dpi: [200], colorModes: ['color'] },
          { paperSource: 'feeder', dpi: [300], colorModes: ['grayscale'] },
          { paperSource: 'duplex', dpi: [300], colorModes: ['grayscale'], paperSizes: {
            sizes: [{ name: 'A3', widthMm: 297, heightMm: 420 }], customRanges: [{ maxWidthMm: 297, maxHeightMm: 420 }] } },
        ],
        scanControls: { pageLimit: { min: 1, max: 1000 }, brightness: { min: -1000, max: 1000 },
          contrast: { min: -1000, max: 1000 }, autoDeskew: true, autoCrop: true, skipBlankPages: true },
        formats: ['jpeg'], paperTrays: [], maxPages: 1,
      } }));
      await page.route('**/scan/jobs', route => route.request().method() === 'POST'
        ? route.fulfill({ status: 409, json: { error: { code: 'device.busy', message: 'Busy' } } })
        : route.continue());
      await page.goto(url + '#console');
      await page.getByLabel('选择扫描设备').selectOption(scanner.deviceId);
      const submit = page.getByRole('button', { name: '开始真实扫描', disabled: false });
      await submit.waitFor();
      assert.equal(await page.locator('#ctl-scan-pages').isVisible(), false);
      const pending = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/scan/jobs'));
      await submit.click();
      const { deviceId, options } = (await pending).postDataJSON();
      assert.equal(deviceId, scanner.deviceId);
      assert.deepEqual(Object.keys(options).filter(key => key.startsWith('mock')), []);
      assert.equal(options.dpi, 200);
      assert.equal(options.paperSource, 'flatbed');
      assert.equal(options.colorMode, 'color');
      assert.equal(options.pageSize.name, 'A4');
      assert.equal(options.format, 'jpeg');
      await page.getByRole('radio', {name:'双面进纸'}).click();
      await page.locator('.ctl-scan').getByLabel('纸张大小').selectOption('custom:0');
      await page.locator('.ctl-scan .paper-pair input').first().fill('220');
      await page.getByLabel('最多保存（面）').fill('32');
      await page.locator('.ctl-scan .ctl-advanced summary').click();
      await page.getByLabel('自动纠偏').check();
      const next = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/scan/jobs'));
      await submit.click();
      const second = (await next).postDataJSON().options;
      assert.equal(second.paperSource, 'duplex');
      assert.equal(second.pageLimit, 32);
      assert.equal(second.autoDeskew, true);
      assert.deepEqual(second.pageSize, { widthMm: 220, heightMm: 297 });
      await page.close();
    });

    await t.test('require confirmation for a physical queue and send only real options', async () => {
      const page = await browser.newPage();
      const queue = { deviceId: 'test-real', name: 'Test printer', mock: false, canPrint: true, canScan: false, status: 'online' };
      await page.route('**/devices/discover', async route => {
        const response = await route.fetch();
        await route.fulfill({ response, json: [queue, ...await response.json()] });
      });
      await page.route('**/devices/test-real/capabilities', route => route.fulfill({ json: {
        paperTrays: ['自动选择','ipp:tray-1','ipp:tray-2','ipp:tray-3','ipp:tray-4','手动送纸'], printOptions: { mediaSizes: [{ widthMm: 210, heightMm: 297 }, { widthMm: 297, heightMm: 420 }],
          duplex: [false,true], duplexEdges: ['longEdge','shortEdge'], color: [false] },
      } }));
      const posts = [];
      await page.route('**/print/jobs', route => {
        if (route.request().method() !== 'POST') return route.continue();
        posts.push(route.request().postDataBuffer().toString());
        return route.fulfill({ status: 409, json: { error: { code: 'device.busy', message: 'Busy' } } });
      });
      await page.goto(url + '#console');
      await page.locator('#ctl-tab-print').click();
      const picker = page.getByLabel('选择打印设备');
      await picker.waitFor();
      assert.notEqual(await picker.inputValue(), queue.deviceId);
      await picker.selectOption(queue.deviceId);
      await page.locator('input[type=file]').setInputFiles({
        name: 'sample.pdf', mimeType: pdf.type, buffer: Buffer.from(await pdf.arrayBuffer()),
      });
      const submit = page.getByRole('button', { name: '提交真实打印', disabled: false });
      await page.locator('.ctl-print').getByRole('radio', {name:'双面', exact:true}).click();
      await page.locator('.ctl-print .ctl-fold').filter({ hasText: '高级设置' }).locator('summary').click();
      await page.getByLabel('双面翻转').selectOption('shortEdge');
      assert.deepEqual(await page.locator('#ctl-print-tray option').allTextContents(), ['自动','纸盒 1','纸盒 2','纸盒 3','纸盒 4','手动送纸']);
      await page.locator('#ctl-print-tray').selectOption('ipp:tray-3');
      await page.locator('#ctl-print-paper').selectOption('297×420');
      let message;
      page.once('dialog', dialog => { message = dialog.message(); return dialog.dismiss(); });
      await submit.click();
      assert.match(message, /Test printer.*sample.pdf/);
      assert.equal(posts.length, 0);
      page.once('dialog', dialog => dialog.accept());
      const response = page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/print/jobs'));
      await submit.click();
      await response;
      assert.equal(posts.length, 1);
      assert.match(message, /纸盒 3 · IPP 直印/);
      assert.match(posts[0], /"paperTray":"ipp:tray-3"/);
      assert.match(posts[0], /"color":false/);
      assert.match(posts[0], /"duplexEdge":"shortEdge"/);
      assert.match(posts[0], /"widthMm":297/);
      assert.doesNotMatch(posts[0], /mockScenario/);
      await page.close();
    });

    await t.test('refresh a read-only queue without losing the selected scanner', async () => {
      const page = await browser.newPage();
      const queue = {
        deviceId: 'test-queue', name: 'Test USB queue', mock: false, status: 'offline',
        canScan: false, canPrint: false, discoveryOnly: true, connectionType: 'usb', driverName: 'Test driver',
      };
      await page.route('**/devices/discover', async route => {
        const response = await route.fetch();
        await route.fulfill({ response, json: [...await response.json(), queue] });
      });
      await page.goto(url + '#console');
      const scanner = page.getByLabel('选择扫描设备');
      await scanner.selectOption('mock-scanner');
      await page.locator('#ctl-tab-print').click();
      const printer = page.getByLabel('选择打印设备');
      await printer.selectOption('mock-printer');
      await page.locator('input[type=file]').setInputFiles({
        name: 'sample.pdf', mimeType: pdf.type, buffer: Buffer.from(await pdf.arrayBuffer()),
      });
      await page.getByRole('button', { name: '提交模拟打印', disabled: false }).waitFor();
      await printer.selectOption(queue.deviceId);
      await page.getByText('Test driver', { exact: true }).waitFor();
      assert.ok(await page.getByRole('button', { name: '提交打印' }).isDisabled());
      queue.driverName = 'Updated driver';
      await page.getByRole('button', { name: '刷新设备', exact: true }).click();
      await page.getByText('Updated driver', { exact: true }).waitFor();
      assert.equal(await printer.inputValue(), queue.deviceId);
      await page.locator('#ctl-tab-scan').click();
      assert.equal(await scanner.inputValue(), 'mock-scanner');
      await page.close();
    });

    await t.test('scan 50 pages across a WS outage at page 20, then restore preview after reload', async () => {
      const page = await browser.newPage();
      await page.addInitScript(() => {
        window.allowReconnect = false;
        window.wsConnections = 0;
        window.WebSocket = class extends WebSocket {
          constructor(...args) {
            super(...args);
            const n = ++window.wsConnections;
            if (n > 1 && !window.allowReconnect) {
              setTimeout(() => this.close(), 0);
              return;
            }
            this.addEventListener('message', e => {
              const event = JSON.parse(e.data);
              if (event.type === 'scan.pageCompleted' && event.sequence === 20) {
                window.disconnectedAt = event.sequence;
                this.close();
              }
            });
          }
        };
      });
      let failedLastPage = false;
      await page.route('**/pages/*-page-0050', route => {
        if (failedLastPage) return route.continue();
        failedLastPage = true;
        return route.abort();
      });
      const downloaded = [];
      page.on('response', res => {
        if (res.ok() && res.url().includes('/pages/')) downloaded.push(res.url().split('/').at(-1));
      });
      await page.goto(url + '#console');
      await page.getByText('连接正常', { exact: true }).waitFor();
      await page.getByLabel('选择扫描设备').selectOption('mock-scanner');
      await page.locator('#ctl-scan-pages').fill('50');
      await page.getByRole('button', { name: '开始扫描' }).click();
      await page.waitForFunction(() => window.disconnectedAt === 20);
      const [scan] = await client.jobs('scan');
      await waitStatus(client, scan, 'completed');
      assert.ok(await page.evaluate(() => window.wsConnections > 1));
      // Keep WS offline until polling alone recovers even a failed final download.
      await page.getByText('1 / 50', { exact: true }).waitFor();
      const pages = await client.pages(scan.jobId);
      assert.equal(new Set(pages.map(p => p.pageId)).size, 50);
      assert.deepEqual(pages.map(p => p.sequence), Array.from({ length: 50 }, (_, i) => i + 1));
      const last = pages.at(-1).pageId;
      if (!downloaded.includes(last)) await page.waitForResponse(r => r.ok() && r.url().endsWith(last));
      assert.equal(failedLastPage, true);
      assert.deepEqual(downloaded, pages.map(p => p.pageId));
      await page.evaluate(() => { window.allowReconnect = true; });
      await page.getByText('连接正常', { exact: true }).waitFor({ timeout: 45000 });
      await page.reload();
      await page.getByText('1 / 50', { exact: true }).waitFor();
      await page.getByAltText('扫描第 1 页').evaluate(img => img.decode());
      await page.close();
    });

    await t.test('lose a print response, reload, retry the same PDF and reject a conflicting payload', async () => {
      const page = await browser.newPage();
      const keys = [];
      await page.route('**/print/jobs', async route => {
        if (route.request().method() !== 'POST') return route.continue();
        keys.push(route.request().headers()['idempotency-key']);
        if (keys.length !== 1) return route.continue();
        const response = await route.fetch();
        assert.ok(response.ok());
        await route.abort();
      });
      const file = { name: 'sample.pdf', mimeType: pdf.type, buffer: Buffer.from(await pdf.arrayBuffer()) };
      const submit = async () => {
        await page.locator('#ctl-tab-print').click();
        await page.locator('input[type=file]').setInputFiles(file);
        await page.getByRole('button', { name: '提交模拟打印' }).click();
      };
      await page.goto(url + '#console');
      await submit();
      await page.getByText(/打印提交结果未确认/).waitFor();
      const [original] = await client.jobs('print');
      await page.reload();
      const retry = page.waitForResponse(r => r.url().endsWith('/print/jobs') && r.request().method() === 'POST');
      await submit();
      assert.equal((await (await retry).json()).jobId, original.jobId);
      assert.equal(keys.length, 2);
      assert.ok(keys[0] && keys[0] === keys[1]);
      await assert.rejects(client.print(pdf, print, keys[0]), { status: 409, code: 'idempotency.conflict' });
      assert.equal((await client.jobs('print')).length, 1);
      const next = page.waitForResponse(r => r.url().endsWith('/print/jobs') && r.request().method() === 'POST');
      await page.getByRole('button', { name: '提交模拟打印' }).click();
      assert.notEqual((await (await next).json()).jobId, original.jobId);
      assert.notEqual(keys[2], keys[0]);
      await page.close();
    });

    await t.test('pair A4 pages, adjust the marking layer and reject mismatched counts', async () => {
      const page = await browser.newPage();
      const external = [];
      page.on('request', r => {
        if (/^https?:/.test(r.url()) && new URL(r.url()).origin !== url) external.push(r.url());
      });
      await page.goto(url + '#console');
      await page.locator('#ctl-scan-pages').fill('2');
      await page.getByRole('button', { name: '开始扫描' }).click();
      await page.getByText('1 / 2', { exact: true }).waitFor();
      await page.locator('.jh-status-text').first().filter({ hasText: '已完成' }).waitFor();
      await page.locator('#ctl-tab-print').click();
      await page.getByRole('button', { name: /使用模拟批阅痕迹 PDF（2 页）/ }).click();
      await page.getByRole('button', { name: '普通 PDF 预览' }).waitFor();
      const marks = page.locator('.pp-overlay-marks canvas');
      const original = page.locator('.pp-overlay-original');
      const scorePixels = () => marks.evaluate(canvas => {
        const pixels = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
        let red = 0;
        for (let i = 0; i < pixels.length; i += 4) {
          if (pixels[i] > pixels[i + 1] + 60 && pixels[i + 3] > 128) red++;
        }
        return red;
      });
      assert.ok(await scorePixels() > 100);
      const first = await marks.evaluate(c => c.toDataURL());
      const firstScan = await original.getAttribute('src');
      await page.getByLabel('下一页').click();
      await page.getByAltText('扫描第 2 页').waitFor();
      assert.notEqual(await original.getAttribute('src'), firstScan);
      assert.notEqual(await marks.evaluate(c => c.toDataURL()), first);
      await page.locator('.ctl-calibrate summary').click();
      await page.locator('#ctl-off-x').fill('7');
      await page.locator('#ctl-off-y').fill('-5');
      await page.locator('#ctl-off-y').blur();
      const paper = await original.boundingBox();
      const layer = await marks.boundingBox();
      assert.ok(Math.abs(layer.x - paper.x - 7 * paper.width / 210) < 1);
      assert.ok(Math.abs(layer.y - paper.y + 5 * paper.height / 297) < 1);
      await page.getByLabel(/批阅层透明度/).fill('60');
      assert.equal(await page.locator('.pp-overlay-marks').evaluate(el => getComputedStyle(el).opacity), '0.4');
      await page.getByLabel('显示批阅层').uncheck();
      assert.equal(await marks.count(), 0);
      await page.getByLabel('显示批阅层').check();
      await marks.waitFor();
      await page.getByRole('button', { name: '清除', exact: true }).click();
      await page.locator('#ctl-print-file').setInputFiles({
        name: 'one.pdf', mimeType: pdf.type, buffer: Buffer.from(await pdf.arrayBuffer()),
      });
      await page.getByText(/页数不一致/).waitFor();
      assert.equal(await marks.count(), 0);
      await page.getByRole('button', { name: '普通 PDF 预览' }).click();
      await page.locator('object[type="application/pdf"]').waitFor({ state: 'attached' });
      await page.getByRole('button', { name: '清除', exact: true }).click();
      await page.locator('.jh-list .jh-link').filter({ hasText: '查看预览' }).first().click();
      await page.getByRole('heading', { name: '扫描预览' }).waitFor();
      await page.getByAltText('扫描第 1 页').evaluate(img => img.decode());
      assert.deepEqual(external, []);
      await page.close();
    });

    await t.test('SDK submits non-default options advertised by the Mock Agent', async () => {
      const devices = await client.devices();
      const scanner = devices.find(d => d.mock && d.canScan && !d.discoveryOnly && d.deviceId === 'mock-scanner');
      const printer = devices.find(d => d.mock && d.canPrint && !d.discoveryOnly && d.deviceId === 'mock-printer');
      assert.ok(scanner && printer);
      const scanCaps = await client.capabilities(scanner.deviceId);
      assert.deepEqual(scanCaps.jpegQualityRange, { min: 1, max: 100 });
      assert.ok(scanCaps.dpi.includes(150) && scanCaps.colorModes.includes('color'));
      assert.ok(scanCaps.paperSources.includes('feeder') && scanCaps.pageSizes.includes('A4'));
      assert.ok(scanCaps.formats.includes('jpeg'));
      assert.equal(scanCaps.printOptions, undefined);
      assert.equal(scanCaps.printPaperSizes, undefined);
      const feeder = scanCaps.scanSources.find(s => s.paperSource === 'feeder');
      assert.deepEqual(feeder.paperSizes, scanCaps.scanPaperSizes);
      assert.deepEqual(feeder.paperSizes.sizes.map(s => s.name), scanCaps.pageSizes);
      const range = { minWidthMm: 50, minHeightMm: 50, maxWidthMm: 297, maxHeightMm: 420 };
      assert.deepEqual(feeder.paperSizes.customRanges, [range]);
      const custom = { widthMm: 125.5, heightMm: 175.25 };
      const scanOptions = {
        deviceId: scanner.deviceId, dpi: 150, colorMode: 'color', paperSource: 'feeder',
        pageSize: 'A4', format: 'jpeg', jpegQuality: 92, mockPages: 1,
      };
      const scanned = await waitStatus(client, await client.scan(scanOptions), 'completed');
      assert.equal(scanned.pageCount, 1);
      const sized = await waitStatus(client, await client.scan({ ...scanOptions, pageSize: custom }), 'completed');
      const [sheet] = await client.pages(sized.jobId);
      const jpeg = await client.page(sized.jobId, sheet.pageId);
      const preview = await browser.newPage();
      try {
        const pixels = await preview.evaluate(async data => {
          const image = new Image();
          image.src = `data:image/jpeg;base64,${data}`;
          await image.decode();
          return [image.naturalWidth, image.naturalHeight];
        }, Buffer.from(await jpeg.arrayBuffer()).toString('base64'));
        assert.deepEqual(pixels, [custom.widthMm, custom.heightMm].map(mm => Math.round(mm / 25.4 * scanOptions.dpi)));
      } finally {
        await preview.close();
      }
      await assert.rejects(client.scan({ ...scanOptions, pageSize: { ...custom, heightMm: range.maxHeightMm + 1 } }), { status: 400 });
      await assert.rejects(client.scan({ ...scanOptions, jpegQuality: scanCaps.jpegQualityRange.max + 1 }), { status: 400 });

      const printCaps = await client.capabilities(printer.deviceId);
      assert.equal(printCaps.jpegQualityRange, undefined);
      assert.deepEqual(new Set(printCaps.paperTrays), new Set(['byPassTray', 'tray-1']));
      const limits = printCaps.printOptions;
      const a5 = { widthMm: 148, heightMm: 210 };
      assert.equal(printCaps.scanPaperSizes, undefined);
      assert.deepEqual(printCaps.printPaperSizes.customRanges, [range]);
      assert.deepEqual(limits.mediaSizes, printCaps.printPaperSizes.sizes.map(({ widthMm, heightMm }) => ({ widthMm, heightMm })));
      for (const expected of [{ widthMm: 210, heightMm: 297 }, a5, { widthMm: 297, heightMm: 420 }]) {
        assert.ok(limits.mediaSizes.some(s => s.widthMm === expected.widthMm && s.heightMm === expected.heightMm));
      }
      assert.deepEqual(new Set(limits.scalingModes), new Set(['none', 'fit']));
      assert.deepEqual(limits.copies, { min: 1, max: 99 });
      assert.deepEqual(limits.offsetMm, { min: -10, max: 10 });
      for (const choices of [limits.duplex, limits.color]) assert.deepEqual(new Set(choices), new Set([true, false]));
      const printOptions = {
        deviceId: printer.deviceId, paperTray: 'tray-1', mediaSize: a5, scaling: 'fit',
        offsetMm: { x: -1.5, y: 2.25 }, copies: 2, duplex: true, color: false,
      };
      await waitStatus(client, await client.print(pdf, printOptions), 'completed');
      await waitStatus(client, await client.print(pdf, { ...printOptions, mediaSize: custom }), 'completed');
      await assert.rejects(client.print(pdf, { ...printOptions, mediaSize: { ...custom, widthMm: range.minWidthMm - 1 } }), { status: 400 });
      await assert.rejects(client.print(pdf, { ...printOptions, copies: limits.copies.max + 1 }), { status: 400 });
    });

    await t.test('cancel queued, running and paused jobs while independent devices progress', async () => {
      const paused = await waitStatus(client, await client.print(pdf, print), 'paused');
      const queued = await client.print(pdf, { deviceId: print.deviceId });
      assert.equal(queued.status, 'accepted');
      const running = await waitStatus(client, await client.scan({ deviceId: 'mock-scanner', mockPages: 50 }), 'running');
      for (const job of [queued, running, paused]) {
        assert.equal((await client.cancel(job.kind, job.jobId)).status, 'cancelled');
      }
      await waitStatus(client, await client.print(pdf, { deviceId: print.deviceId }), 'completed');
      await waitStatus(client, await client.scan({ deviceId: 'mock-scanner', mockPages: 1 }), 'completed');
    });

    await t.test('tracking is read-only, job-specific and never assumes uncertain output succeeded', async () => {
      const options = {deviceId: 'mock-printer'};
      const a = await waitStatus(client, await client.print(pdf, options, 'track-first'), 'completed');
      const b = await waitStatus(client, await client.print(pdf, options, 'track-second'), 'completed');
      const jobs = await client.jobs('print');
      const results = await Promise.all([a,b,a,b].map(job => client.printTracking(job.jobId)));
      for (const [index, result] of results.entries()) {
        assert.equal(result.jobId, index % 2 ? b.jobId : a.jobId);
        assert.equal(result.source, 'mock');
        assert.equal(result.state, 'completed');
        assert.ok(result.externalJobId);
        assert.ok(Number.isFinite(Date.parse(result.observedAt)));
        assert.ok(Array.isArray(result.reasons));
      }
      assert.notEqual(results[0].externalJobId, results[1].externalJobId);
      assert.equal(results[0].externalJobId, results[2].externalJobId);
      assert.equal((await client.print(pdf, options, 'track-first')).jobId, a.jobId);
      assert.equal((await client.jobs('print')).length, jobs.length);
      assert.equal((await client.job('print', a.jobId)).status, 'completed');
      await client.deleteJob('print', b.jobId);
      await assert.rejects(client.printTracking(b.jobId), {status:404});
      const scan = await waitStatus(client, await client.scan({deviceId:'mock-scanner', mockPages:1}), 'completed');
      await assert.rejects(client.printTracking(scan.jobId), {status:404});
      const unknown = await waitStatus(client, await client.print(pdf, {...options, mockScenario:'unknown'}), 'unknown');
      assert.ok(['unknown', 'unavailable'].includes((await client.printTracking(unknown.jobId)).state));
      assert.equal((await client.job('print', unknown.jobId)).status, 'unknown');
    });

    await t.test('kill Agent during paused print and verify no replay after restart', async () => {
      const finished = await waitStatus(client, await client.print(pdf, {deviceId:'mock-printer'}), 'completed');
      const before = await client.printTracking(finished.jobId);
      const paused = await waitStatus(client, await client.print(pdf, print, 'restart'), 'paused');
      assert.notEqual((await client.printTracking(paused.jobId)).state, 'completed');
      const count = (await client.jobs('print')).length;
      await agent.stop();
      agent = await startAgent(dir);
      const after = await agent.client.printTracking(finished.jobId);
      assert.equal(after.externalJobId, before.externalJobId);
      assert.equal(after.state, 'completed');
      const replay = await agent.client.print(pdf, print, 'restart');
      assert.equal(replay.jobId, paused.jobId);
      assert.equal(replay.status, 'unknown');
      await assert.rejects(agent.client.resumePrint(paused.jobId), { status: 409 });
      assert.equal((await agent.client.jobs('print')).length, count);
    });

    await t.test('office composes mixed files and keeps the proof ready when printing', async () => {
      const page = await browser.newPage();
      try {
        page.setDefaultTimeout(12000);
        await page.goto(agent.url);
        await page.getByRole('button', { name: '打印', exact: true }).click();
        await page.getByLabel('选择打印设备').selectOption('mock-printer');
        const presets = page.getByRole('region', { name: '打印预设' });
        await presets.locator('summary').click();
        assert.equal(await presets.getByRole('button', { name: /原卷红笔套印/ }).count(), 0);
        await presets.getByRole('button', { name: '保存当前设置' }).click();
        const savePreset = page.getByRole('dialog', { name: '保存当前设置' });
        await savePreset.getByLabel('预设名称').fill('讲义设置');
        await savePreset.getByRole('button', { name: '保存预设' }).click();
        await presets.getByRole('button', { name: /讲义设置/ }).click();
        await presets.getByRole('status').getByText(/已填入/).waitFor();
        await page.locator('#ctl-print-file').setInputFiles(['docs/calibration-a4.pdf', 'apps/console/src/assets/logo.png']);
        await page.locator('.pp-page-label').getByText('1 / 2').waitFor();
        await page.getByText('版式与页码').click();
        await page.getByLabel('每张页数').selectOption('2');
        await page.locator('.pp-page-label').getByText('1 / 1').waitFor();
        await page.locator('.pp-proof canvas:visible').waitFor();
        const submitted = page.waitForResponse(response => response.url().endsWith('/print/jobs') &&
          response.request().method() === 'POST' && response.status() === 202);
        await page.getByRole('button', { name: '模拟打印' }).click();
        await submitted;
      } finally {
        await page.close();
      }
    });
  } finally {
    await browser?.close();
    await agent?.stop();
    await rm(dir, { recursive: true, force: true, maxRetries: 5 });
  }
});
