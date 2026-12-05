#!/usr/bin/env node
// Polarity Brawl — platform/publication forced-failure matrix (G-10/G-11/G-12).
// Loads the SHIPPED sources, never a reimplementation:
//   - publication.js -> createPolarityBrawlPublication (whole-file eval)
//   - index.html     -> createPlatformAdapter        (brace-matched extraction)
// Stubs: virtual clock for window.setTimeout, in-memory localStorage,
// navigator.locks, deterministic crypto, captured SendMessage/GameplayAPI calls.
// If extraction fails the run FAILS LOUDLY — a stale copy is never tested.

import { readFile } from 'node:fs/promises';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const publicationPath = resolve(root, 'UnityProject/Assets/WebGLTemplates/PolarityBrawlResponsive/publication.js');
const indexPath = resolve(root, 'UnityProject/Assets/WebGLTemplates/PolarityBrawlResponsive/index.html');

const checks = [];
function check(id, pass, detail = '') {
  checks.push({ id, pass: !!pass, detail });
  if (!pass) process.stderr.write(`FAIL ${id} ${detail}\n`);
}
function fail(id, detail) { check(id, false, detail); }

/* ---------- virtual clock ---------- */
function createClock() {
  let now = 0;
  let seq = 0;
  const timers = new Map();
  return {
    now: () => now,
    setTimeout(fn, ms) {
      const id = ++seq;
      timers.set(id, { fireAt: now + Math.max(0, ms), fn });
      return id;
    },
    clearTimeout(id) { timers.delete(id); },
    advance(ms) {
      const until = now + ms;
      for (;;) {
        let next = null;
        for (const [id, t] of timers)
          if (t.fireAt <= until && (next === null || t.fireAt < next.t.fireAt ||
              (t.fireAt === next.t.fireAt && id < next.id)))
            next = { id, t };
        if (!next) break;
        timers.delete(next.id);
        now = Math.max(now, next.t.fireAt);
        next.t.fn();
      }
      now = until;
    },
    pending: () => timers.size,
  };
}

/* ---------- DOM / browser stubs ---------- */
function createBrowserEnv(clock, { hostname = 'localhost', search = '' } = {}) {
  const store = new Map();
  const documentListeners = {};
  const windowListeners = {};
  const scripts = [];
  const sentMessages = [];
  let uuidSeq = 0;

  const localStorage = {
    getItem: k => (store.has(k) ? store.get(k) : null),
    setItem: (k, v) => { store.set(k, String(v)); },
    removeItem: k => { store.delete(k); },
    clear: () => store.clear(),
    key: i => [...store.keys()][i] ?? null,
    get length() { return store.size; },
  };

  const documentStub = {
    visibilityState: 'visible',
    focused: true,
    hasFocus() { return this.focused; },
    documentElement: { lang: 'en' },
    listeners: documentListeners,
    addEventListener(type, fn) { (documentListeners[type] ??= []).push(fn); },
    createElement(tag) {
      const el = { tagName: tag, src: '', async: false, onload: null, onerror: null,
        remove() { scripts.splice(scripts.indexOf(el), 1); } };
      if (tag === 'script') scripts.push(el);
      return el;
    },
    head: { appendChild(el) { /* keep registered; tests fire onload/onerror */ } },
  };

  const windowStub = {
    setTimeout: clock.setTimeout,
    clearTimeout: clock.clearTimeout,
    localStorage,
    navigator: null, // set below
    crypto: { randomUUID: () => `uuid-${(++uuidSeq).toString(16).padStart(12, '0')}` },
    addEventListener(type, fn) { (windowListeners[type] ??= []).push(fn); },
    location: { hostname, search },
    PB_YSDK: null,
    YaGames: null,
    unityInstance: null,
    devicePixelRatio: 1,
  };
  const navigatorStub = {
    languages: ['en-US'],
    language: 'en-US',
    locks: {
      granted: true,
      request(key, options, cb) {
        // ifAvailable semantics: cb(null) when the lock is busy.
        const lock = this.granted ? { name: key } : null;
        return Promise.resolve(cb(lock));
      },
    },
  };
  windowStub.navigator = navigatorStub;

  return {
    window: windowStub,
    document: documentStub,
    navigator: navigatorStub,
    localStorage,
    sentMessages,
    scripts,
    fireStorage(key, newValue) {
      for (const fn of windowListeners.storage ?? []) fn({ key, newValue });
    },
    fireVisibility(state) {
      documentStub.visibilityState = state;
      for (const fn of documentListeners.visibilitychange ?? []) fn();
    },
    fireFocus(focused) {
      documentStub.focused = focused;
      for (const fn of windowListeners[focused ? 'focus' : 'blur'] ?? []) fn();
    },
    windowListeners,
  };
}

/* ---------- source extraction (fail loudly on drift) ---------- */
function extractFunction(source, name) {
  const marker = `function ${name}(`;
  const start = source.indexOf(marker);
  if (start < 0) throw new Error(`extract:${name}: declaration not found`);
  const brace = source.indexOf('{', start);
  let depth = 0;
  for (let i = brace; i < source.length; i++) {
    const ch = source[i];
    if (ch === '{') depth++;
    else if (ch === '}') { depth--; if (depth === 0) return source.slice(start, i + 1); }
  }
  throw new Error(`extract:${name}: unbalanced braces — template shape changed`);
}

/* ---------- factories ---------- */
function makePlatform(indexHtml, env, hostLocale = 'en') {
  const fnSource = extractFunction(indexHtml, 'createPlatformAdapter');
  const statusOut = { textContent: '' };
  const banners = [];
  const factory = new Function(
    'window', 'document', 'navigator', 'location', 'URLSearchParams',
    'platformStatusOutput', 'unityShowBanner', 'applyHostCopy',
    'resolvedHostLocale', 'detectedBrowserLocale', 'activeHostCopy',
    `return (${fnSource});`);
  const adapter = factory(
    env.window, env.document, env.navigator, env.window.location, URLSearchParams,
    statusOut,
    (message, type) => banners.push({ message, type }),
    locale => { env.hostLocaleApplied = locale; },
    locale => String(locale || env.hostLocale || hostLocale || 'en'),
    () => env.detectedLocale || 'en',
    { platformUnavailable: 'platform-unavailable' })();
  return { adapter, statusOut, banners, status: env.window.PB_PLATFORM_STATUS };
}

function makePublication(publicationJs, env, platform) {
  const factory = new Function(
    'window', 'navigator', 'document', 'location', 'TextEncoder', 'URLSearchParams',
    `${publicationJs}\nreturn createPolarityBrawlPublication;`);
  const create = factory(env.window, env.navigator, env.document,
    env.window.location, TextEncoder, URLSearchParams);
  return create(platform);
}

function attachUnity(adapter, env) {
  const instance = { SendMessage: (r, m, p) =>
    env.sentMessages.push({ receiver: r, method: m, payload: p }) };
  env.window.unityInstance = instance;
  adapter.attachUnityInstance(instance);
  return instance;
}
async function flushMicrotasks(rounds = 8) {
  for (let i = 0; i < rounds; i++) await Promise.resolve();
}

function findMessage(env, method) {
  return env.sentMessages.filter(m => m.method === method);
}

/* ---------- matrix ---------- */
const publicationJs = await readFile(publicationPath, 'utf8');
const indexHtml = await readFile(indexPath, 'utf8');

// Sanity: both sources must contain their entry points before any check runs.
check('sources.publication-factory', publicationJs.includes('createPolarityBrawlPublication'));
check('sources.adapter-factory', indexHtml.includes('function createPlatformAdapter('));
if (checks.some(c => !c.pass)) {
  process.stdout.write(JSON.stringify({ pass: false, checks }, null, 2) + '\n');
  process.exit(1);
}

/* ==== platform adapter: initialization bounds ==== */
{
  const clock = createClock();
  const env = createBrowserEnv(clock, { hostname: 'localhost' });
  const { adapter, status } = makePlatform(indexHtml, env);
  adapter.initialize('Receiver');
  check('adapter.init.local-browser', status.initialized && status.provider === 'browser' &&
    !status.sdkExpected, JSON.stringify(status));
  attachUnity(adapter, env);
  // Second initialize must resend a consistent init (idempotent), not re-prime the SDK.
  const before = env.sentMessages.length;
  adapter.initialize('Receiver');
  const inits = findMessage(env, 'OnPlatformInitialized');
  check('adapter.init.resend-consistent', inits.length >= 2 && env.sentMessages.length > before &&
    inits.every(m => JSON.parse(m.payload).provider === 'browser'),
    `init messages=${inits.length}`);
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock, { hostname: 'yandex.ru' });
  const { adapter, status } = makePlatform(indexHtml, env);
  adapter.initialize('Receiver');
  attachUnity(adapter, env);
  clock.advance(10001); // sdk script never loads
  await flushMicrotasks();
  check('adapter.init.sdk-script-timeout', status.initialized && status.provider === 'browser' &&
    status.fallbackReason === 'sdk-timeout', status.fallbackReason);
  const init = findMessage(env, 'OnPlatformInitialized').at(-1);
  check('adapter.init.timeout-notifies-unity',
    init && JSON.parse(init.payload).provider === 'browser');
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock, { hostname: 'yandex.ru' });
  const { adapter, status } = makePlatform(indexHtml, env);
  adapter.initialize('Receiver');
  attachUnity(adapter, env);
  const sdkScript = env.scripts.at(-1);
  check('adapter.init.sdk-script-requested', sdkScript && sdkScript.src === '/sdk.js');
  env.window.YaGames = { init: () => new Promise(() => {}) }; // never resolves
  sdkScript.onload();
  await flushMicrotasks(); // let the init-timeout timer arm itself
  clock.advance(10001);
  await flushMicrotasks();
  check('adapter.init.sdk-init-timeout', status.initialized && status.provider === 'browser' &&
    status.fallbackReason === 'sdk-init-timeout', status.fallbackReason);
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock, { hostname: 'yandex.ru' });
  const { adapter, status } = makePlatform(indexHtml, env);
  adapter.initialize('Receiver');
  attachUnity(adapter, env);
  const calls = { ready: 0, start: 0, stop: 0 };
  const listeners = {};
  env.window.YaGames = {
    init: () => Promise.resolve({
      environment: { i18n: { lang: 'ru' } },
      features: {
        LoadingAPI: { ready: () => { calls.ready++; return Promise.resolve(); } },
        GameplayAPI: {
          start: () => { calls.start++; },
          stop: () => { calls.stop++; },
        },
      },
      on: (event, fn) => { listeners[event] = fn; },
      off: () => {},
    }),
  };
  env.scripts.at(-1).onload();
  await flushMicrotasks();
  check('adapter.init.sdk-success', status.initialized && status.provider === 'yandex' &&
    status.locale === 'ru', `${status.provider}/${status.locale}`);
  check('adapter.init.sdk-handle-published', env.window.PB_YSDK !== null);

  // markReady -> LoadingAPI.ready exactly once, then gameplay start once.
  adapter.markReady();
  await flushMicrotasks();
  adapter.setGameplayRequested(true);
  adapter.setGameplayActive(true);
  adapter.setGameplayActive(true); // duplicate must not double-publish
  check('adapter.ready.once', calls.ready === 1, `ready=${calls.ready}`);
  check('adapter.gameplay.start-once', calls.start === 1 && calls.stop === 0,
    `start=${calls.start} stop=${calls.stop}`);

  // suspend aggregation: hidden -> stop; ad pause arrives while hidden; visible alone must NOT
  // restart gameplay while the ad reason is still set; clearing ad resumes.
  env.fireVisibility('hidden');
  adapter.setAdPaused(true);
  env.fireVisibility('visible');
  check('adapter.suspend.ad-during-unfocused', calls.start === 1 && status.adPaused === true,
    `start=${calls.start}`);
  adapter.setAdPaused(false);
  check('adapter.suspend.resume-needs-all-clear', calls.start === 2,
    `start=${calls.start}`);

  // SDK owns its own pause/resume transition: pause -> Unity notified, no extra stop() call.
  const stopsBefore = calls.stop;
  listeners.game_api_pause();
  check('adapter.sdkpause.notifies-unity',
    findMessage(env, 'OnPlatformPauseRequested').length === 1 &&
    calls.stop === stopsBefore, `stop=${calls.stop}`);
  listeners.game_api_resume();
  check('adapter.sdkpause.resume-restores', calls.start === 2 &&
    findMessage(env, 'OnPlatformResumeRequested').length === 1, `start=${calls.start}`);
}

// Late Unity attach: finalize may run before the receiver/instance exists; the init
// message must still arrive once attach happens (queued flush).
{
  const clock = createClock();
  const env = createBrowserEnv(clock, { hostname: 'localhost' });
  const { adapter } = makePlatform(indexHtml, env);
  adapter.initialize('Receiver');
  // unityInstance still null -> messages queue; attach flushes.
  attachUnity(adapter, env);
  adapter.attachUnityInstance(env.window.unityInstance);
  const inits = findMessage(env, 'OnPlatformInitialized');
  check('adapter.init.late-attach-flush', inits.length >= 1 &&
    JSON.parse(inits[0].payload).provider === 'browser', `inits=${inits.length}`);
}

/* ==== publication: init/reward/reload/merge matrix ==== */
async function newPublication(env, clock,
    { withSdk = false, lockGranted = true, advanceInitMs = 0 } = {}) {
  env.navigator.locks.granted = lockGranted;
  const { adapter, status } = makePlatform(indexHtml, env);
  if (withSdk) {
    env.window.PB_YSDK = env.PB_YSDK_STUB;
  }
  const pub = makePublication(publicationJs, env, adapter);
  const initPromise = pub.initialize();
  // Deadlines are armed on microtasks: flush first so the timers exist before advancing.
  await flushMicrotasks();
  if (advanceInitMs > 0) {
    clock.advance(advanceInitMs);
    await flushMicrotasks();
  }
  await initPromise;
  return { pub, adapter, status };
}

function ysdkStub(overrides = {}) {
  return {
    getPlayer: () => Promise.resolve({
      getUniqueID: () => 'player-1',
      getData: () => Promise.resolve({}),
      setData: () => Promise.resolve(),
    }),
    adv: { showRewardedVideo: opts => { overrides.onShow?.(opts); } },
    ...overrides.fields,
  };
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  const { pub } = await newPublication(env, clock);
  const snap = pub.snapshot();
  check('pub.init.no-sdk.local-storage', snap.status.initialized &&
    snap.status.storage === 'local' && snap.status.cloud === 'unavailable' &&
    snap.status.ad === 'unavailable', JSON.stringify(snap.status));
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = { getPlayer: () => new Promise(() => {}) }; // hangs
  const { pub } = await newPublication(env, clock, { withSdk: true, advanceInitMs: 10001 });
  const snap = pub.snapshot();
  check('pub.init.player-timeout', snap.status.initialized && snap.status.storage === 'local' &&
    snap.status.cloud === 'unavailable', JSON.stringify(snap.status));
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = {
    getPlayer: () => Promise.resolve({
      getUniqueID: () => 'player-1',
      getData: () => new Promise(() => {}), // cloud read hangs
      setData: () => Promise.resolve(),
    }),
    adv: {},
  };
  const { pub } = await newPublication(env, clock, { withSdk: true, advanceInitMs: 10001 });
  const snap = pub.snapshot();
  check('pub.init.cloud-read-timeout', snap.status.initialized &&
    snap.status.storage === 'local' && snap.status.cloud === 'unavailable',
    JSON.stringify(snap.status));
}

// Reward request guards.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = ysdkStub();
  const { pub, adapter } = await newPublication(env, clock, { withSdk: true });
  let r = await pub.requestReward('stronger-start', 'boost', false);
  check('pub.reward.reject-unconfirmed', r.state === 'unavailable' && r.error === 'request-rejected');
  r = await pub.requestReward('bogus-placement', 'x', true);
  check('pub.reward.reject-bad-placement', r.state === 'unavailable');
}

{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = ysdkStub();
  const { pub } = await newPublication(env, clock, { withSdk: true });
  // Seed a pending stronger-start grant through the real profile write channel first.
  const seeded = pub.snapshot().profile;
  seeded.grants.push({ id: 'g1', placement: 'stronger-start', itemId: 'boost', consumedBy: '' });
  check('pub.reward.reject-pending-boost',
    pub.updateProfile(JSON.stringify(seeded)) === true &&
    (await pub.requestReward('stronger-start', 'boost', true)).state === 'unavailable');
}

// Provider missing -> provider-unavailable (not a hang).
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = { getPlayer: () => Promise.resolve({ getUniqueID: () => 'p', getData: () => Promise.resolve({}), setData: () => Promise.resolve() }) };
  const { pub } = await newPublication(env, clock, { withSdk: true });
  const r = await pub.requestReward('appearance', 'skin-x', true);
  check('pub.reward.provider-missing', r.state === 'unavailable' && r.error === 'provider-unavailable',
    `${r.state}/${r.error}`);
}

// Gameplay-active rejection via the real platform snapshot.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = ysdkStub();
  const { pub, adapter } = await newPublication(env, clock, { withSdk: true });
  adapter.setGameplayRequested(true); // desiredGameplayActive=true blocks rewards
  const r = await pub.requestReward('appearance', 'skin-x', true);
  check('pub.reward.reject-gameplay-active', r.state === 'unavailable' && r.error === 'request-rejected',
    `${r.state}/${r.error}`);
}

// Timeout quarantine: ad never resolves -> 120 s -> failed/ad-timeout; a late onOpen
// still re-applies the ad pause (spec: provider opening after timeout must suspend).
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  let cb;
  env.PB_YSDK_STUB = ysdkStub({ onShow: opts => { cb = opts.callbacks; } });
  const { pub, adapter, status } = await newPublication(env, clock, { withSdk: true });
  const pausedLog = [];
  const origSetAdPaused = adapter.setAdPaused;
  const pending = pub.requestReward('appearance', 'skin-x', true);
  clock.advance(120001);
  const r = await pending;
  check('pub.reward.timeout-quarantine', r.state === 'failed' && r.error === 'ad-timeout',
    `${r.state}/${r.error}`);
  cb.onOpen(); // provider opens after timeout — must still suspend until close
  check('pub.reward.late-open-repauses', status.adPaused === true, `adPaused=${status.adPaused}`);
  cb.onClose();
  check('pub.reward.late-close-releases', status.adPaused === false, `adPaused=${status.adPaused}`);
}

// Success path: rewarded -> grant persisted -> close -> success exactly once.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  let cb;
  env.PB_YSDK_STUB = ysdkStub({ onShow: opts => { cb = opts.callbacks; } });
  const { pub } = await newPublication(env, clock, { withSdk: true });
  const pending = pub.requestReward('stronger-start', 'boost', true);
  cb.onOpen(); cb.onRewarded(); cb.onRewarded(); // duplicate reward callback inside one show
  cb.onClose();
  const r = await pending;
  const grants = pub.snapshot().profile.grants.filter(g => g.placement === 'stronger-start');
  check('pub.reward.success-grant-once', r.state === 'success' && grants.length === 1 &&
    grants[0].consumedBy === '' && r.transactionId === grants[0].id,
    `grants=${grants.length}`);
}

// Cancel without reward leaves no grant.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  let cb;
  env.PB_YSDK_STUB = ysdkStub({ onShow: opts => { cb = opts.callbacks; } });
  const { pub } = await newPublication(env, clock, { withSdk: true });
  const pending = pub.requestReward('appearance', 'skin-x', true);
  cb.onOpen(); cb.onClose();
  const r = await pending;
  check('pub.reward.cancel-no-grant', r.state === 'cancelled' &&
    pub.snapshot().profile.grants.length === 0, r.state);
}

// Reload idempotency (G-12): grant survives re-init on same storage; consume exactly once.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  let cb;
  env.PB_YSDK_STUB = ysdkStub({ onShow: opts => { cb = opts.callbacks; } });
  const { pub } = await newPublication(env, clock, { withSdk: true });
  const pending = pub.requestReward('stronger-start', 'boost', true);
  cb.onOpen(); cb.onRewarded(); cb.onClose();
  await pending;

  // "Reload": new adapter+publication over the same localStorage.
  const env2 = createBrowserEnv(clock);
  env2.localStorage.setItem('pb.publication.v1.yandex.player-1',
    env.localStorage.getItem('pb.publication.v1.yandex.player-1'));
  env2.PB_YSDK_STUB = env.PB_YSDK_STUB;
  const { pub: pub2 } = await newPublication(env2, clock, { withSdk: true });
  const grants2 = pub2.snapshot().profile.grants.filter(g => g.placement === 'stronger-start');
  check('pub.reload.grant-survives', grants2.length === 1 && grants2[0].consumedBy === '');

  check('pub.reload.consume-once', pub2.consumeStrongerStart('run-a') === true &&
    pub2.snapshot().profile.grants[0].consumedBy === 'run-a');

  // Second reload after consume: another consume must not double-apply.
  const env3 = createBrowserEnv(clock);
  env3.localStorage.setItem('pb.publication.v1.yandex.player-1',
    env2.localStorage.getItem('pb.publication.v1.yandex.player-1'));
  env3.PB_YSDK_STUB = env.PB_YSDK_STUB;
  const { pub: pub3 } = await newPublication(env3, clock, { withSdk: true });
  check('pub.reload.consume-not-duplicated',
    pub3.consumeStrongerStart('run-b') === false &&
    pub3.snapshot().profile.grants[0].consumedBy === 'run-a');
}

// Cross-tab merge via storage event: newer name wins, older ignored.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = ysdkStub();
  const { pub } = await newPublication(env, clock, { withSdk: true });
  const key = 'pb.publication.v1.yandex.player-1';
  const newer = pub.snapshot().profile;
  newer.name = 'Tab B'; newer.nameUpdatedAt = Date.now() + 1000;
  env.fireStorage(key, JSON.stringify(newer));
  check('pub.merge.storage-event-newer', pub.snapshot().profile.name === 'Tab B',
    pub.snapshot().profile.name);
  const older = pub.snapshot().profile;
  older.name = 'Tab A-old'; older.nameUpdatedAt = 1;
  env.fireStorage(key, JSON.stringify(older));
  check('pub.merge.storage-event-older-ignored', pub.snapshot().profile.name === 'Tab B');
}

// Corrupt local payload: preserved in place, storage marked unavailable, game still boots.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.localStorage.setItem('pb.publication.v1.browser', '{not json');
  const { pub } = await newPublication(env, clock);
  const snap = pub.snapshot();
  check('pub.corrupt.preserved-not-erased',
    env.localStorage.getItem('pb.publication.v1.browser') === '{not json' &&
    snap.status.initialized, snap.status.storage);
}

// Best score is monotonic; equal/lower writes are rejected.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  const { pub } = await newPublication(env, clock);
  check('pub.best.monotonic', pub.updateBestScore(100) === true &&
    pub.updateBestScore(50) === false && pub.updateBestScore(200) === true &&
    pub.snapshot().profile.bestScoreHalfUnits === 200);
}

// Writer-lock denied -> read-only: rewards and consumes are refused, no second writer.
{
  const clock = createClock();
  const env = createBrowserEnv(clock);
  env.PB_YSDK_STUB = ysdkStub();
  const { pub } = await newPublication(env, clock, { withSdk: true, lockGranted: false });
  const snap = pub.snapshot();
  const r = await pub.requestReward('appearance', 'skin-x', true);
  check('pub.lock-denied.read-only', snap.status.storage === 'read-only' &&
    r.state === 'unavailable' && pub.consumeStrongerStart('run') === false,
    `${snap.status.storage}/${r.state}`);
}

/* ---------- report ---------- */
const failed = checks.filter(c => !c.pass);
const report = { schema: 'pb-platform-fault-matrix.v1', checks: checks.length,
  passed: checks.length - failed.length, failed: failed.length,
  pass: failed.length === 0, results: checks };
process.stdout.write(JSON.stringify(report, null, 2) + '\n');
if (failed.length) process.exitCode = 1;
