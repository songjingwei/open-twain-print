import { execFileSync } from 'node:child_process';
import { cpSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { basename, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { tmpdir } from 'node:os';

const source = fileURLToPath(new URL('../src/desktop/', import.meta.url));
const [os, arch, dest, mode] = process.argv.slice(2);
const release = mode === '--release';
const dmg = mode === '--dmg' && os === 'darwin';
if (!['windows','darwin','linux'].includes(os) || !['amd64','arm64'].includes(arch) || !dest || (mode && !release && !dmg)) {
  throw Error('Usage: node tools/build-desktop.mjs <windows|darwin|linux> <amd64|arm64> <destination> [--release|--dmg]');
}
if (os === 'darwin' && arch !== 'arm64') throw Error('macOS requires Apple Silicon (arm64)');
const config = JSON.parse(readFileSync(join(source, 'mygo.json'), 'utf8'));
const prefix = 'desktop-v';
const env = process.env;
const key = env.MYGO_UPDATER_PUBLIC_KEY?.trim();
if (release && (!key || !env.MYGO_UPDATER_PRIVATE_KEY?.trim() || env.GITHUB_REF_NAME !== prefix + config.version)) {
  throw Error(`Desktop release needs both MyGo keys and tag ${prefix}${config.version}`);
}
if (key) config.updates = { github: 'songjingwei/open-twain-print', tagPrefix: prefix, publicKey: key };
if (release && env.OTP_SKIP_DELTAS === '1') config.updates.deltas = 0;
const work = mkdtempSync(join(tmpdir(), 'otp-mygo-'));
try {
  // Keep generated config, packaging files and signing material outside the source tree.
  for (const file of readdirSync(source)) {
    if (file === 'resources' || /^go\.(mod|sum)$/.test(file) || file.endsWith('.go')) {
      cpSync(join(source, file), join(work, file), { recursive: true });
    }
  }
  if (release && os === 'windows' && env.OTP_WINDOWS_PFX) {
    config.windows.certificate = 'desktop.pfx';
    writeFileSync(join(work, config.windows.certificate), Buffer.from(env.OTP_WINDOWS_PFX, 'base64'), {mode: 0o600});
  }
  if (dmg || (release && os === 'darwin')) config.name = 'OpenTwainPrint';
  if (dmg) {
    const archive = resolve(dest, 'OpenTwainPrint-osx-arm64-headless.zip');
    cpSync(archive, join(work, 'resources/agent.zip'));
    const version = (env.OTP_APP_VERSION || '0.0.0').replace(/^v/, '');
    writeFileSync(join(work, 'resources/agent-version'), version);
  }
  if ((dmg || release) && os === 'darwin' && env.APPLE_SIGN_IDENTITY) {
    config.macos = { signingIdentity: env.APPLE_SIGN_IDENTITY };
    if (env.OTP_NOTARY_KEYCHAIN) {
      config.macos.notarize = { keychainProfile: 'desktop', keychain: env.OTP_NOTARY_KEYCHAIN };
    }
  }
  writeFileSync(join(work,'mygo.json'), JSON.stringify(config));
  const flags = ['tool', 'mygo', 'build', '-platform', `${os}/${arch}`, '-skip-installer'];
  if (!dmg) flags.push('-skip-dmg');
  const buildEnv = {...env, GOWORK: 'off'};
  delete buildEnv.OTP_WINDOWS_PFX;
  if (!release) delete buildEnv.MYGO_UPDATER_PRIVATE_KEY;
  execFileSync('go', flags, { cwd: work, stdio: 'inherit', env: buildEnv });
  const target = `${os}-${arch}`;
  const stage = join(work, config.out, target);
  const output = resolve(dest);
  mkdirSync(output, { recursive: true });
  const copy = name => {
    if (!name || name === '.' || name === '..' || name !== basename(name)) throw Error(`Invalid MyGo file ${name}`);
    cpSync(join(stage,name), join(output,name), {recursive:true});
  };
  if (release) {
    const manifest = `update-${target}.json`;
    const archive = `${config.slug}-${config.version}-${target}.tar.gz`;
    const update = JSON.parse(readFileSync(join(stage, manifest), 'utf8'));
    const url = `https://github.com/${config.updates.github}/releases/download/${prefix}${config.version}/${archive}`;
    if (update.version !== config.version || !update.signature || update.url !== url ||
        update.size !== statSync(join(stage, archive)).size) {
      throw Error(`Unexpected MyGo update manifest for ${target}`);
    }
    copy(manifest);
    copy(archive);
    for (const file of readdirSync(stage)) if (file.endsWith('.delta')) copy(file);
  } else if (dmg) {
    cpSync(join(stage,`${config.slug}-${config.version}-arm64.dmg`),join(output,'OpenTwainPrint-osx-arm64.dmg'));
  } else if (os === 'darwin') {
    copy(config.name + '.app');
  } else {
    const names = readFileSync(join(stage,'.mygo-files'),'utf8').trim().split(/\r?\n/);
    if (!names.includes(os === 'windows' ? config.name + '.exe' : config.slug)) throw Error('Missing desktop executable');
    for (const file of names) copy(file);
    copy('.mygo-files');
  }
} finally {
  rmSync(work,{recursive:true,force:true});
}
