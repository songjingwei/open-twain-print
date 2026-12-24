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
    execFileSync('dotnet', ['build', 'src/OpenTwainPrint.Agent', '-o', dir], { stdio: 'inherit' });
    execFileSync(process.execPath, ['node_modules/vite/bin/vite.js', 'build', '--logLevel', 'warn', '--outDir', join(dir, 'wwwroot')],
      { cwd: 'apps/console', stdio: 'inherit' });
    agent = await startAgent(dir);
    const { client, url } = agent;
    browser = await chromium.launch({ channel: process.env.OTP_BROWSER || 'msedge' });
    const pdf = await client.mockMarksPdf(1);
    const print = { deviceId: 'mock-printer', mockScenario: 'outOfPaper' };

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
        ],
        formats: ['jpeg'], paperTrays: [], maxPages: 1,
      } }));
      await page.route('**/scan/jobs', route => route.request().method() === 'POST'
        ? route.fulfill({ status: 409, json: { error: { code: 'device.busy', message: 'Busy' } } })
        : route.continue());
      await page.goto(url);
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
      await page.goto(url);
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
        window.WebSocket = class extends WebSocket {
          constructor(...args) {
            super(...args);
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
      let allowReconnect = false;
      let tickets = 0;
      await page.route('**/auth/ws-ticket', route => {
        if (++tickets > 1 && !allowReconnect) return route.abort();
        return route.continue();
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
      await page.goto(url);
      await page.getByText('连接正常', { exact: true }).waitFor();
      await page.getByLabel('选择扫描设备').selectOption('mock-scanner');
      await page.locator('#ctl-scan-pages').fill('50');
      await page.getByRole('button', { name: '开始扫描' }).click();
      await page.waitForFunction(() => window.disconnectedAt === 20);
      const [scan] = await client.jobs('scan');
      await waitStatus(client, scan, 'completed');
      assert.ok(tickets > 1);
      // Keep WS offline until polling alone recovers even a failed final download.
      await page.getByText('1 / 50', { exact: true }).waitFor();
      const pages = await client.pages(scan.jobId);
      assert.equal(new Set(pages.map(p => p.pageId)).size, 50);
      assert.deepEqual(pages.map(p => p.sequence), Array.from({ length: 50 }, (_, i) => i + 1));
      const last = pages.at(-1).pageId;
      if (!downloaded.includes(last)) await page.waitForResponse(r => r.ok() && r.url().endsWith(last));
      assert.equal(failedLastPage, true);
      assert.deepEqual(downloaded, pages.map(p => p.pageId));
      allowReconnect = true;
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
      await page.goto(url);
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
      await page.goto(url);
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
      await page.locator('#ctl-off-x').fill('7');
      await page.locator('#ctl-off-y').fill('-5');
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

    await t.test('kill Agent during paused print and verify no replay after restart', async () => {
      const paused = await waitStatus(client, await client.print(pdf, print, 'restart'), 'paused');
      const count = (await client.jobs('print')).length;
      await agent.stop();
      agent = await startAgent(dir);
      const replay = await agent.client.print(pdf, print, 'restart');
      assert.equal(replay.jobId, paused.jobId);
      assert.equal(replay.status, 'unknown');
      await assert.rejects(agent.client.resumePrint(paused.jobId), { status: 409 });
      assert.equal((await agent.client.jobs('print')).length, count);
    });
  } finally {
    await browser?.close();
    await agent?.stop();
    await rm(dir, { recursive: true, force: true, maxRetries: 5 });
  }
});
