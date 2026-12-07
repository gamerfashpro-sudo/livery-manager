// Мок-режим: правдоподобные данные и задержки, чтобы интерфейс жил без C#.
// Флаги в адресной строке: ?mockError=1 — каталог всегда отвечает ошибкой.

import type {
  AddonCard, AddonDetails, AddonFile, CardCategory, CatalogPage, CatalogQuery, Comment, CommentsPage, DownloadEntry, DownloadState, InstalledPackage, AppSettings, OutMessage, RequestMap, Sim, TrendingQuery,
} from './types';
import { liveryArt, type LiveryColors } from './mockArt';

// События «C# → интерфейс» (прогресс загрузки). Эмиттер подставляет bridge.ts
let emit: (m: { type: string; payload?: unknown }) => void = () => {};
export function setMockEmitter(fn: typeof emit) { emit = fn; }

// Цвета и тип самолёта по id — чтобы галерея деталей рисовала ту же ливрею
const META = new Map<string, { colors: LiveryColors; ga: boolean; skyIndex: number }>();

// ?mockCdn — картинки идут по адресам вида https://cdn.flightsim.to/images/mock/..., как у настоящего CDN.
// Нужен для проверки сетевой загрузки, пропорций и ошибок (в тесте ответы подставляет Playwright).
const cdnMode = new URLSearchParams(location.search).has('mockCdn');
const cdnThumb = (id: string) => `https://cdn.flightsim.to/images/mock/${id}_thumb.jpg?width=640`;
const cdnFull = (id: string, k: number) => `https://cdn.flightsim.to/images/mock/${id}_${k}.jpg`;

// Детерминированный генератор, чтобы данные не менялись между перезагрузками
function rng(seed: number) {
  return () => {
    seed = (seed * 1664525 + 1013904223) % 4294967296;
    return seed / 4294967296;
  };
}
const rand = rng(20261130);
const pick = <T,>(arr: readonly T[]) => arr[Math.floor(rand() * arr.length)];

const AIRLINES: { name: string; c: LiveryColors }[] = [
  { name: 'Lufthansa', c: { body: '#f3f4f6', belly: '#f3f4f6', tail: '#0b1f44', stripe: '#0b1f44' } },
  { name: 'Aeroflot', c: { body: '#e9edf2', belly: '#c8ccd2', tail: '#1d4f9a', stripe: '#d1343b' } },
  { name: 'S7 Airlines', c: { body: '#9fd13a', belly: '#9fd13a', tail: '#9fd13a', stripe: '#6e9b22' } },
  { name: 'KLM', c: { body: '#1fa3df', belly: '#f2f6f9', tail: '#1fa3df', stripe: '#0f5f9c' } },
  { name: 'Qatar Airways', c: { body: '#eef0f3', belly: '#eef0f3', tail: '#5c0632', stripe: '#5c0632' } },
  { name: 'Emirates', c: { body: '#f2f2f0', belly: '#f2f2f0', tail: '#c8102e', stripe: '#b9975b' } },
  { name: 'Turkish Airlines', c: { body: '#f4f5f7', belly: '#f4f5f7', tail: '#c8102e', stripe: '#c8102e' } },
  { name: 'Ryanair', c: { body: '#f2f4f7', belly: '#073590', tail: '#073590', stripe: '#f1c933' } },
  { name: 'easyJet', c: { body: '#f4f5f7', belly: '#f4f5f7', tail: '#ff6600', stripe: '#ff6600' } },
  { name: 'Wizz Air', c: { body: '#f2f3f5', belly: '#c6007e', tail: '#c6007e', stripe: '#211551' } },
  { name: 'Delta', c: { body: '#f2f4f7', belly: '#0b2b5b', tail: '#c01933', stripe: '#0b2b5b' } },
  { name: 'Japan Airlines', c: { body: '#f6f6f6', belly: '#f6f6f6', tail: '#cc0000', stripe: '#cc0000' } },
  { name: 'Air France', c: { body: '#f4f5f7', belly: '#f4f5f7', tail: '#0b2c74', stripe: '#d1202f' } },
  { name: 'Finnair', c: { body: '#f4f6f8', belly: '#f4f6f8', tail: '#0b1560', stripe: '#0b1560' } },
  { name: 'Ural Airlines', c: { body: '#f2f3f5', belly: '#f2f3f5', tail: '#b5262f', stripe: '#1f3a7a' } },
  { name: 'Pobeda', c: { body: '#f2f3f5', belly: '#2d2a7a', tail: '#2d2a7a', stripe: '#e83a3a' } },
];

const AIRCRAFT = [
  'Airbus A320neo', 'Boeing 737-800', 'Boeing 787-9', 'Airbus A350-900',
  'Airbus A330-900', 'Boeing 777-300ER', 'Embraer E175', 'Cessna 172 Skyhawk',
] as const;

// Только для списка в фильтре: настоящий каталог содержит сотни самолётов (в моке по ним нет карточек)
const FACET_EXTRA = [
  'Airbus A319', 'Airbus A321neo', 'Airbus A380-800', 'Airbus A340-600', 'Airbus A300-600',
  'Boeing 737-700', 'Boeing 737-900', 'Boeing 747-8', 'Boeing 747-400', 'Boeing 757-200', 'Boeing 767-300ER', 'Boeing 777-200ER', 'Boeing 787-10',
  'PMDG 737-800', 'PMDG 777-300ER', 'PMDG 737-600',
  'Cessna 152', 'Cessna 208B Grand Caravan', 'Cessna Citation CJ4', 'Cessna Citation Longitude',
  'Diamond DA40', 'Diamond DA62', 'Cirrus SR22', 'Cirrus Vision Jet',
  'Embraer E170', 'Embraer E195-E2', 'Embraer Phenom 300',
  'de Havilland DHC-6 Twin Otter', 'de Havilland DHC-2 Beaver', 'de Havilland Dash 8 Q400',
  'ATR 42-600', 'ATR 72-600', 'Bombardier CRJ-700', 'Bombardier Challenger 650',
  'Pilatus PC-12', 'Pilatus PC-6', 'Beechcraft King Air 350i', 'Beechcraft Bonanza G36',
  'Robin DR400', 'Zlin Z-142', 'Icon A5', 'Tecnam P2008', 'Black Square Baron 58', 'Just Flight Hawk T1',
  'Working Title CJ4', 'Fokker F28', 'Saab 340', 'Antonov An-225',
];

const MODS = [
  'Enhanced Flight Model', 'Realistic Sound Pack', 'Cockpit Texture Overhaul',
  'Night Lighting Improvements', 'Wing Flex Fix', 'EFB Tablet Integration',
  'Cabin Interior Refresh', 'Engine Startup Sounds',
];

const AUTHORS = [
  'skyline_paints', 'NordWingStudio', 'aero.kovalev', 'tailfin_works', 'JetstreamLiveries',
  'paintshop_lx', 'Kestrel Design', 'flapsfull', 'MetarSky', 'vectorhangar',
];

const aircraftSlug = (name: string) => name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
const START = new Date('2024-12-01').getTime();
const END = new Date('2026-11-28').getTime();

const UTILITIES = ['Toolbar Pushback', 'Live Traffic Companion', 'Flight Planner Link', 'Checklist Assistant', 'Weather Preset Pack', 'Cockpit Camera Tools'];

function makeItem(i: number): AddonCard {
  const aircraft = pick(AIRCRAFT);
  const ga = aircraft.startsWith('Cessna');
  const r = rand();
  const category: CardCategory = i % 17 === 8 ? 'utility' : r < 0.7 ? 'livery' : r < 0.93 ? 'aircraftMod' : 'aircraft';
  const airline = pick(AIRLINES);
  const neutral: LiveryColors = { body: '#e7eaef', belly: '#c9ced6', tail: '#58657a', stripe: '#8b97aa' };
  const colors = category === 'livery' ? airline.c : neutral;
  const shortType = aircraft.replace(/^(Airbus|Boeing|Embraer|Cessna) /, '');

  const title =
    category === 'utility'
      ? UTILITIES[i % UTILITIES.length]
      : category === 'livery'
      ? `${airline.name} ${shortType}${rand() < 0.3 ? ' (8K)' : ''}`
      : category === 'aircraftMod'
        ? `${shortType} ${pick(MODS)}`
        : `${aircraft} — freeware`;

  const sr = rand();
  const sims: Sim[] = sr < 0.45 ? ['MSFS2024'] : sr < 0.75 ? ['MSFS2020', 'MSFS2024'] : ['MSFS2020'];
  const downloads = Math.floor(400 + rand() ** 3 * 180_000);
  const updatedAt = new Date(START + rand() * (END - START)).toISOString();

  META.set(`fs-${10000 + i}`, { colors, ga, skyIndex: i });

  return {
    id: `fs-${10000 + i}`,
    slug: aircraftSlug(title),
    title,
    author: pick(AUTHORS),
    thumbnailUrl: cdnMode ? cdnThumb(`fs-${10000 + i}`) : liveryArt(colors, i, ga),
    sims,
    category,
    aircraft: category === 'utility' ? '' : aircraft,
    downloads,
    rating: Math.round((3.4 + rand() * 1.6) * 10) / 10,
    ratingCount: Math.floor(3 + (downloads / 180_000) * 400 + rand() * 20),
    sizeBytes: Math.round((category === 'livery' ? 20 + rand() * 600 : 5 + rand() * 1400) * 1024 * 1024),
    version: `${1 + (i % 4)}.${i % 5}.${i % 3}`,
    isPremium: i % 13 === 5 || i % 8 === 3,
    isNew: i % 9 === 2,
    updatedAt,
  };
}

const DB: AddonCard[] = Array.from({ length: 168 }, (_, i) => makeItem(i));

const delay = (min: number, max: number) =>
  new Promise((r) => setTimeout(r, min + Math.random() * (max - min)));

const qs = new URLSearchParams(location.search);
const forceError = qs.has('mockError');
// ?mockFail — первая попытка каждой загрузки падает; ?mockRemoveFail — удаление из Community падает;
// ?mockDebug — база доступна в window.__mockDb
const forceFail = qs.has('mockFail');
// ?mockSite — сайт просит проверку (окно), ?mockExtras — к пакету прилагается программа; утилиты всегда уходят в Загрузки
const forceSite = qs.has('mockSite');
const forceExtras = qs.has('mockExtras');
const MOCK_DOWNLOADS = 'C:\\Users\\Pilot\\Downloads\\Livery Catalog';
if (qs.has('mockDebug')) (window as unknown as { __mockDb: AddonCard[] }).__mockDb = DB;

const age = (a: AddonCard) => (END - new Date(a.updatedAt).getTime()) / 86_400_000;
const likesOf = (a: AddonCard) => Math.floor(a.downloads * (0.02 + (Number(a.id.slice(3)) % 5) * 0.01));

function queryCatalog(q: CatalogQuery): CatalogPage {
  const s = q.search.trim().toLowerCase();
  let list = DB.filter(
    (a) =>
      (!s || a.title.toLowerCase().includes(s) || a.author.toLowerCase().includes(s)) &&
      (q.sim === 'all' || a.sims.includes(q.sim)) &&
      (q.category === 'all' || a.category === q.category) &&
      (q.aircraft === 'all' || aircraftSlug(a.aircraft) === q.aircraft) &&
      (!q.freeOnly || !a.isPremium),
  );
  const by: Record<CatalogQuery['sort'], (a: AddonCard, b: AddonCard) => number> = {
    popular: (a, b) => b.downloads - a.downloads,
    trending: (a, b) => b.downloads / (1 + age(b)) - a.downloads / (1 + age(a)),
    newest: (a, b) => Number(b.id.slice(3)) - Number(a.id.slice(3)),
    updated: (a, b) => b.updatedAt.localeCompare(a.updatedAt),
    rating: (a, b) => b.rating - a.rating || b.ratingCount - a.ratingCount,
    downloads: (a, b) => b.downloads - a.downloads,
    liked: (a, b) => likesOf(b) - likesOf(a),
  };
  list = [...list].sort(by[q.sort]);
  const from = q.page * q.pageSize;
  return { items: list.slice(from, from + q.pageSize), total: list.length, hasMore: from + q.pageSize < list.length };
}

// ───────── Подробности аддона ─────────
const slug = (s: string) => s.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
const idNum = (c: AddonCard) => Number(c.id.slice(3));
const folderOf = (c: AddonCard) => `${slug(c.author)}-${slug(c.title)}`;

function makeDetails(card: AddonCard): AddonDetails {
  const m = META.get(card.id)!;
  const n = idNum(card);
  const images = [0, 1, 2, 3].map((k) => {
    const url = cdnMode ? cdnFull(card.id, k) : liveryArt(m.colors, m.skyIndex + k, m.ga);
    return { url, thumbUrl: cdnMode ? `${url}?width=320` : url };
  });
  // В описании намеренно есть опасная разметка: санитайзер обязан её вычистить
  const descriptionHtml = `
<p><strong>${card.title}</strong> for <em>${card.aircraft}</em>. High-resolution 4K textures, accurate registration and matching engine cowlings.</p>
<h3>Features</h3>
<ul><li>4096×4096 fuselage and tail textures</li><li>Correct fonts for cabin door markings</li><li>Compatible with the latest sim update</li></ul>
<p>Installation: copy the folder to your Community directory. More info on the <a href="https://flightsim.to/">author page</a>.</p>
<script>window.__pwned = true</script>
<p onclick="window.__pwned = true">Click-handler text <a href="javascript:window.__pwned=true">unsafe link</a></p>
<img src="x" onerror="window.__pwned = true">`;
  const total = card.ratingCount;
  const five = Math.round(total * 0.8), four = Math.round(total * 0.12), three = Math.round(total * 0.04), two = Math.round(total * 0.02);
  return {
    ...card,
    images,
    descriptionHtml,
    likeCount: likesOf(card),
    commentCount: commentTotal(card),
    commentsDisabled: n % 17 === 4,
    downloadsDisabled: n % 29 === 6,
    ratings: { 5: five, 4: four, 3: three, 2: two, 1: Math.max(0, total - five - four - three - two) },
    versions: [
      { version: card.version, date: card.updatedAt, changelog: 'General:\r\nFixed registration font\r\n\r\nLivery specific:\r\nENV: door logo correction' },
      { version: '1.0.0', date: new Date(new Date(card.updatedAt).getTime() - 70 * 86_400_000).toISOString(), changelog: '' },
    ],
    tags: ['livery', card.aircraft.split(' ').pop()!.toLowerCase(), 'msfs'],
    airline: card.category === 'livery' ? card.title.split(' ')[0] : null,
    createdAt: new Date(new Date(card.updatedAt).getTime() - 70 * 86_400_000).toISOString(),
    sourceUrl: `https://flightsim.to/addon/${n}/${card.slug}`,
    aircraftSlug: aircraftSlug(card.aircraft),
  };
}

// ───────── Комментарии ─────────
const COMMENT_PAGE = 20;
const AUTHORS_C = ['Paralyzer420', 'captain_dave', 'Elena K.', 'FlightSimFan92', 'Tom R.', 'ivan_sky', 'Maksim_B'];
const TEXTS = [
  'Textures are sharp and the livery matches the real aircraft. Installed without any issues.',
  'Отличная работа, ливрея выглядит чётко даже вблизи. Спасибо автору!',
  'Nice, but the registration on the tail is slightly off compared to the real one.',
  'Works great on 2024. Frame rate is the same as with the default livery.\nSecond line of the same comment.',
  'Хорошие цвета, на закате смотрится потрясающе.',
  '<b>Not bold</b> & <script>window.__pwned = true</script> — это должно остаться обычным текстом.',
];
const commentTotal = (c: AddonCard) => 7 + (idNum(c) % 40);

function makeComments(card: AddonCard, page: number): CommentsPage {
  const total = commentTotal(card);
  const totalPages = Math.max(1, Math.ceil(total / COMMENT_PAGE));
  const from = page * COMMENT_PAGE;
  const items: Comment[] = [];
  for (let i = from; i < Math.min(total, from + COMMENT_PAGE); i++) {
    // Каждый четвёртый — ответ на предыдущий; у первого комментария страницы родитель «на другой странице»
    const isReply = i % 4 === 3 || (i === from && page > 0 && i % 2 === 0);
    items.push({
      id: String(900_000 - i),
      parentId: isReply ? (i === from ? '1' : String(900_000 - (i - 1))) : null,
      author: AUTHORS_C[(idNum(card) + i) % AUTHORS_C.length],
      avatarUrl: '',
      text: TEXTS[(idNum(card) + i) % TEXTS.length],
      date: new Date(END - (i + 1) * 3 * 86_400_000).toISOString(),
      rating: i % 5 === 1 ? null : 3 + ((idNum(card) + i) % 3),
      kind: i % 7 === 2 ? 'bug' : i % 7 === 0 ? 'feedback' : null,
      likes: i % 6,
    });
  }
  return {
    items, page, totalPages, total,
    summary: page === 0 && total > 0
      ? { text: 'Users generally praise the sharp textures and accuracy. A few report minor registration differences; the author fixes them in updates.', lang: 'en', date: new Date(END).toISOString() }
      : null,
  };
}

// ───────── Файлы для скачивания ─────────
// Часть аддонов отдаёт отдельные файлы под 2020 и 2024 и файл конфигураций, как PMDG-ливреи
function makeFiles(card: AddonCard): AddonFile[] {
  const n = idNum(card);
  const base = card.slug.replace(/-/g, '_');
  const main: AddonFile = { id: 0, title: 'Main Download', fileName: `${base}.zip`, sizeBytes: card.sizeBytes, version: card.version };
  if (n % 5 !== 1) return [main];
  return [
    { ...main, fileName: `2020_${base}.zip` },
    { id: 15000 + n, title: '2024 Version', fileName: `2024_${base}.zip`, sizeBytes: Math.round(card.sizeBytes * 1.9), version: '1.0' },
    { id: 16000 + n, title: 'Configuration Files', fileName: `${base}_configurations.zip`, sizeBytes: 7_555, version: '1.0' },
  ];
}

// ───────── Симуляция загрузки ─────────
// Начальные состояния для проверки интерфейса
const dlStates = new Map<string, DownloadState>([
  ['fs-10003', { kind: 'installed' }],
  ['fs-10005', { kind: 'updateAvailable' }],
]);
// ───────── Папка Community (установленное) ─────────
// Что интерфейс попросил скачать: тест читает это через window.__mockStarts
const lastStart = new Map<string, { fileIds: number[]; sim: Sim }>();
if (qs.has('mockDebug')) (window as unknown as { __mockStarts: typeof lastStart }).__mockStarts = lastStart;
const installed = new Map<string, InstalledPackage>();
function markInstalled(c: AddonCard) {
  installed.set(folderOf(c), {
    folder: folderOf(c), title: c.title, sim: lastStart.get(c.id)?.sim ?? (c.sims.includes('MSFS2024') ? 'MSFS2024' : 'MSFS2020'),
    version: c.version, sizeBytes: c.sizeBytes, addonId: c.id,
  });
}
for (const id of ['fs-10003', 'fs-10005', 'fs-10010', 'fs-10012', 'fs-10018']) {
  const c = DB.find((a) => a.id === id);
  if (c) markInstalled(c);
}
// Пакеты, поставленные не через приложение: версии и id нет
installed.set('custom-livery-pack', { folder: 'custom-livery-pack', title: 'custom-livery-pack', sim: 'MSFS2024', version: null, sizeBytes: 54 * 1024 * 1024, addonId: null });
installed.set('pmdg:900001', { folder: 'pmdg:900001', title: 'PMDG 737-800 — Nordic Blue', sim: 'MSFS2024', version: '1.2', sizeBytes: 38 * 1024 * 1024, addonId: '900001', kind: 'pmdg' });
installed.set('saved:Airbus Tools', { folder: 'saved:Airbus Tools', title: 'Airbus Tools (installer)', sim: 'MSFS2024', version: '2.0', sizeBytes: 126 * 1024 * 1024, addonId: '900002', kind: 'downloads' });
installed.set('community-scenery-tweaks', { folder: 'community-scenery-tweaks', title: 'community-scenery-tweaks', sim: 'MSFS2020', version: null, sizeBytes: 12 * 1024 * 1024, addonId: null });

const dlTimers = new Map<string, number>();
const dlAttempts = new Map<string, number>();
const dlRun = new Map<string, number>(); // токен запуска: устаревшие таймеры ничего не делают

function setDl(id: string, state: DownloadState) {
  if (state.kind === 'idle') dlStates.delete(id); else dlStates.set(id, state);
  const card = DB.find((a) => a.id === id);
  if (state.kind === 'installed' && card) markInstalled(card);
  emit({ type: 'download.state', payload: { id, state, card } });
}

function startDownload(id: string) {
  window.clearInterval(dlTimers.get(id));
  const attempt = (dlAttempts.get(id) ?? 0) + 1;
  dlAttempts.set(id, attempt);
  // Каждая седьмая загрузка падает с первой попытки — чтобы проверить «Повторить»
  const willFail = (forceFail || Number(id.slice(3)) % 7 === 0) && attempt === 1;
  const run = (dlRun.get(id) ?? 0) + 1;
  dlRun.set(id, run);
  setDl(id, { kind: 'queued' });
  let percent = 0;
  const waitSite = forceSite && attempt === 1;
  if (waitSite) {
    window.setTimeout(() => {
      if (dlRun.get(id) !== run || dlStates.get(id)?.kind !== 'queued') return;
      setDl(id, { kind: 'waitingSite', message: 'Сайт просит проверку: откроется окно flightsim.to. Пройдите проверку и нажмите Download, остальное приложение сделает само.' });
    }, 400);
  }
  window.setTimeout(() => {
    if (dlRun.get(id) !== run || !['queued', 'waitingSite'].includes(dlStates.get(id)?.kind ?? '')) return; // отменили или перезапустили
    const timer = window.setInterval(() => {
      percent = Math.min(100, percent + 3 + Math.random() * 6);
      if (willFail && percent > 55) {
        window.clearInterval(timer);
        setDl(id, { kind: 'error', message: 'Cannot write to the Community folder: access denied' });
        return;
      }
      if (percent >= 100) {
        window.clearInterval(timer);
        setDl(id, { kind: 'extracting' });
        window.setTimeout(() => {
          const card = DB.find((a) => a.id === id);
          if (card?.category === 'utility') {
            setDl(id, { kind: 'saved', path: MOCK_DOWNLOADS + '\\' + card.title, message: 'В архиве программа или установщик (.exe, .msi), а не пакет для Community. Сохранено в Загрузки: запустите установщик сами.' });
          } else if (forceExtras) {
            setDl(id, { kind: 'installed', path: MOCK_DOWNLOADS + '\\Tool', message: 'Пакет установлен в Community. Остальное из архива (программа или файлы для OC3) сохранено в Загрузки.' });
          } else setDl(id, { kind: 'installed' });
        }, 1400);
        return;
      }
      setDl(id, { kind: 'downloading', percent, speed: (2.4 + Math.random() * 2.6) * 1024 * 1024 });
    }, 260);
    dlTimers.set(id, timer);
  }, waitSite ? 3000 : 700);
}

// ───────── Настройки ─────────
// ?mockNoPath — пути не заданы; ?mockOnly2024 — задан только 2024; ?mockPickCancel — диалог выбора отменён
const SET_KEY = 'mock.settings';
const DEF_2024 = 'C:\\Users\\Pilot\\AppData\\Local\\Packages\\Microsoft.Limitless_8wekyb3d8bbwe\\LocalCache\\Packages\\Community';
const DEF_2020 = 'C:\\Users\\Pilot\\AppData\\Local\\Packages\\Microsoft.FlightSimulator_8wekyb3d8bbwe\\LocalCache\\Packages\\Community';
let imageCache = 148 * 1024 * 1024;
const shortcuts = { desktop: false, startMenu: false };
let ptpOn = (() => { try { return localStorage.getItem('mock.ptp') === '1'; } catch { return false; } })();
let accountIn = (() => { try { return localStorage.getItem('mock.account') === '1'; } catch { return false; } })();
function loadSettings(): AppSettings {
  let p: Partial<AppSettings> | null = null;
  try { p = JSON.parse(localStorage.getItem(SET_KEY) ?? 'null'); } catch { /* ignore */ }
  const base = qs.has('mockNoPath') ? [null, null] : qs.has('mockOnly2024') ? [DEF_2024, null] : [DEF_2024, DEF_2020];
  return {
    community2024: p && 'community2024' in p ? p.community2024 ?? null : base[0],
    community2020: p && 'community2020' in p ? p.community2020 ?? null : base[1],
    preferredSim: p?.preferredSim ?? 'MSFS2024',
    imageCacheBytes: imageCache,
    downloadsDir: MOCK_DOWNLOADS,
  };
}
function saveSettings(s: AppSettings) {
  try { localStorage.setItem(SET_KEY, JSON.stringify({ community2024: s.community2024, community2020: s.community2020, preferredSim: s.preferredSim })); } catch { /* приватный режим */ }
}

const FAV_KEY = 'mock.favorites.v3'; // хранит карточки целиком, новые сверху
function loadFavs(): AddonCard[] {
  try { return JSON.parse(localStorage.getItem(FAV_KEY) ?? '[]'); } catch { return []; }
}

export async function mockRequest<K extends keyof RequestMap>(
  type: K,
  payload: RequestMap[K][0],
): Promise<RequestMap[K][1]> {
  switch (type) {
    case 'catalog.query':
      await delay(450, 900);
      if (forceError) throw new Error('flightsim.to не ответил (HTTP 503)');
      return queryCatalog(payload as CatalogQuery) as RequestMap[K][1];
    case 'catalog.trending': {
      await delay(450, 900);
      if (forceError) throw new Error('flightsim.to не ответил (HTTP 503)');
      const q = payload as TrendingQuery;
      // Чем короче период, тем сильнее вес свежести; порядок детерминирован, чтобы страницы не дублировались
      const k = q.days <= 1 ? 4 : q.days <= 7 ? 1.5 : 0.4;
      const list = DB.filter((a) => q.category === 'all' || a.category === q.category)
        .sort((a, b) => b.downloads / (1 + age(b)) ** k - a.downloads / (1 + age(a)) ** k || a.id.localeCompare(b.id));
      const from = q.page * q.pageSize;
      return { items: list.slice(from, from + q.pageSize), total: list.length, hasMore: from + q.pageSize < list.length } as RequestMap[K][1];
    }
    case 'catalog.facets':
      await delay(100, 200);
      return { aircraft: [...AIRCRAFT.map((a, i) => ({ value: aircraftSlug(a), label: a, count: 4200 - i * 430 })), ...FACET_EXTRA.map((a, i) => ({ value: aircraftSlug(a), label: a, count: qs.has('mockNoCounts') ? undefined : 900 - i * 17 }))].map((f) => (qs.has('mockNoCounts') ? { value: f.value, label: f.label } : f)) } as RequestMap[K][1];
    case 'favorites.list':
      return loadFavs() as RequestMap[K][1];
    case 'addon.details': {
      await delay(350, 700);
      const card = DB.find((a) => a.id === (payload as { id: string }).id);
      if (!card) throw new Error('Аддон не найден');
      return makeDetails(card) as RequestMap[K][1];
    }
    case 'addon.comments': {
      await delay(300, 650);
      const p = payload as { id: string; page: number };
      const card = DB.find((a) => a.id === p.id);
      if (!card) throw new Error('Аддон не найден');
      if (qs.has('mockCommentsError') && p.page > 0) throw new Error('flightsim.to не ответил (HTTP 503)');
      return makeComments(card, p.page) as RequestMap[K][1];
    }
    case 'addon.related': {
      await delay(250, 500);
      const a = payload as { id: string; aircraft: string; category: string };
      if (qs.has('mockRelatedError')) throw new Error('flightsim.to не ответил (HTTP 503)');
      if (!a.aircraft || qs.has('mockNoRelated')) return [] as RequestMap[K][1];
      return DB.filter((c) => c.id !== a.id && aircraftSlug(c.aircraft) === a.aircraft).slice(0, 8) as RequestMap[K][1];
    }
    case 'addon.files': {
      await delay(150, 350);
      const card = DB.find((a) => a.id === (payload as { id: string }).id);
      if (!card) throw new Error('Аддон не найден');
      if (qs.has('mockFilesError')) throw new Error('flightsim.to не ответил (HTTP 503)');
      return makeFiles(card) as RequestMap[K][1];
    }
    case 'downloads.states':
      return [...dlStates].flatMap(([id, state]): DownloadEntry[] => {
        const card = DB.find((a) => a.id === id);
        return card ? [{ card, state }] : [];
      }) as RequestMap[K][1];
    case 'settings.get':
      await delay(120, 250);
      return loadSettings() as RequestMap[K][1];
    case 'settings.setPath': {
      await delay(300, 600);
      const { sim, path } = payload as { sim: Sim; path: string | null };
      const cur = loadSettings();
      const p = path?.trim() ?? null;
      if (p !== null) {
        if (p === '') throw new Error('Укажите путь к папке Community');
        if (/bad|nope/i.test(p)) throw new Error('Папка не найдена или недоступна для записи');
        if (!/community[\\/]?$/i.test(p)) throw new Error('Папка должна называться Community');
      }
      const next = { ...cur, [sim === 'MSFS2024' ? 'community2024' : 'community2020']: p || null };
      saveSettings(next);
      return next as RequestMap[K][1];
    }
    case 'settings.setPreferredSim': {
      await delay(100, 250);
      const next = { ...loadSettings(), preferredSim: (payload as { sim: Sim }).sim };
      saveSettings(next);
      return next as RequestMap[K][1];
    }
    case 'settings.pickFolder': {
      await delay(500, 900);
      if (qs.has('mockPickCancel')) return null as RequestMap[K][1];
      const sim = (payload as { sim: Sim }).sim;
      return (sim === 'MSFS2024' ? 'D:\\MSFS 2024\\Community' : 'D:\\MSFS 2020\\Community') as RequestMap[K][1];
    }
    case 'settings.detect': {
      await delay(700, 1100);
      const cur = loadSettings();
      const found: Sim[] = [];
      const next = { ...cur };
      if (!qs.has('mockNothingFound')) {
        if (!cur.community2024) { next.community2024 = DEF_2024; found.push('MSFS2024'); }
        if (!cur.community2020 && !qs.has('mockOnly2024')) { next.community2020 = DEF_2020; found.push('MSFS2020'); }
      }
      saveSettings(next);
      return { settings: next, found } as RequestMap[K][1];
    }
    case 'archives.status':
      await delay(80, 200);
      return (qs.has('mockNoArchiveTool') ? { available: false, tool: '' } : { available: true, tool: '7z' }) as RequestMap[K][1];
    case 'shortcut.status':
      await delay(60, 150);
      return { desktop: shortcuts.desktop, startMenu: shortcuts.startMenu } as RequestMap[K][1];
    case 'shortcut.create': {
      await delay(300, 600);
      if (qs.has('mockShortcutError')) throw new Error('Не удалось создать ярлык: доступ запрещён');
      const place = (payload as { place: 'desktop' | 'startMenu' }).place;
      shortcuts[place] = true;
      return { desktop: shortcuts.desktop, startMenu: shortcuts.startMenu } as RequestMap[K][1];
    }
    case 'ptp.status':
      await delay(100, 250);
      return { installed: ptpOn, version: ptpOn ? 'v1.0.2' : null, source: 'github.com/StarNumber12046/PMDG-Livery-Extractor' } as RequestMap[K][1];
    case 'ptp.install':
      await delay(900, 1400);
      if (qs.has('mockPtpError')) throw new Error('Не удалось скачать компонент для .ptp: HTTP 404');
      ptpOn = true;
      try { localStorage.setItem('mock.ptp', '1'); } catch { /* приватный режим */ }
      return { installed: true, version: 'v1.0.2', source: 'github.com/StarNumber12046/PMDG-Livery-Extractor' } as RequestMap[K][1];
    case 'ptp.remove':
      await delay(150, 300);
      ptpOn = false;
      try { localStorage.removeItem('mock.ptp'); } catch { /* приватный режим */ }
      return { installed: false, version: null, source: 'github.com/StarNumber12046/PMDG-Livery-Extractor' } as RequestMap[K][1];
    case 'account.status':
      await delay(150, 350);
      if (qs.has('mockAccountError')) throw new Error('flightsim.to не ответил (HTTP 503)');
      return { loggedIn: accountIn, name: accountIn ? 'mock_pilot' : null } as RequestMap[K][1];
    case 'account.login':
      await delay(900, 1400);
      accountIn = true;
      try { localStorage.setItem('mock.account', '1'); } catch { /* приватный режим */ }
      return { loggedIn: true, name: 'mock_pilot' } as RequestMap[K][1];
    case 'settings.clearImageCache':
      await delay(300, 600);
      imageCache = 0;
      return loadSettings() as RequestMap[K][1];
    case 'updates.check': {
      await delay(900, 1400);
      if (qs.has('mockUpdatesError')) return { checked: 5, failed: 5, updates: [] } as RequestMap[K][1];
      if (qs.has('mockNoUpdates')) return { checked: 5, failed: 0, updates: [] } as RequestMap[K][1];
      const pending = [...dlStates].filter(([, st]) => st.kind === 'updateAvailable').map(([id]) => DB.find((a) => a.id === id)).filter((c): c is AddonCard => !!c);
      return { checked: 5, failed: qs.has('mockUpdatesPartial') ? 1 : 0, updates: pending.map((c) => ({ addonId: c.id, title: c.title, installed: '1.0', latest: c.version })) } as RequestMap[K][1];
    }
    case 'installed.list':
      await delay(300, 600);
      if (qs.has('mockSlowSizes')) {
        // Как в настоящем приложении: список сразу, размеры позже событиями
        const pkgs = [...installed.values()];
        pkgs.forEach((p, i) => window.setTimeout(() => emit({ type: 'installed.size', payload: { sim: p.sim, folder: p.folder, sizeBytes: p.sizeBytes } }), 900 + i * 500));
        return pkgs.map((p) => ({ ...p, sizeBytes: -1 })) as RequestMap[K][1];
      }
      return [...installed.values()] as RequestMap[K][1];
    case 'installed.remove': {
      await delay(500, 900);
      const pkg = installed.get((payload as { folder: string }).folder);
      if (!pkg) throw new Error('Папка не найдена');
      if (qs.has('mockRemoveFail')) throw new Error('Access to the path is denied (файл занят другой программой)');
      installed.delete(pkg.folder);
      if (pkg.addonId) setDl(pkg.addonId, { kind: 'idle' }); // у аддона пропадает «Установлено»
      return undefined as RequestMap[K][1];
    }
    default:
      throw new Error(`mock: нет обработчика ${String(type)}`);
  }
}

export function mockSend(msg: OutMessage): void {
  if (msg.type === 'favorites.toggle') {
    const rest = loadFavs().filter((c) => c.id !== msg.payload.id);
    const next = msg.payload.favorite ? [msg.payload.card, ...rest] : rest;
    try { localStorage.setItem(FAV_KEY, JSON.stringify(next)); } catch { /* приватный режим */ }
    return;
  }
  if (msg.type === 'download.start') {
    lastStart.set(msg.payload.id, { fileIds: msg.payload.fileIds, sim: msg.payload.sim });
    startDownload(msg.payload.id);
    return;
  }
  if (msg.type === 'download.warm') { (window as unknown as { __mockWarm?: string[] }).__mockWarm = [...((window as unknown as { __mockWarm?: string[] }).__mockWarm ?? []), msg.payload.id]; return; }
  if (msg.type === 'download.cancel') {
    window.clearInterval(dlTimers.get(msg.payload.id));
    dlRun.set(msg.payload.id, (dlRun.get(msg.payload.id) ?? 0) + 1);
    setDl(msg.payload.id, { kind: 'idle' });
    return;
  }
  if (msg.type === 'folder.open') { console.info('[mock] открыть папку:', msg.payload.path); (window as unknown as { __mockOpened?: string[] }).__mockOpened = [...((window as unknown as { __mockOpened?: string[] }).__mockOpened ?? []), msg.payload.path]; return; }
  if (msg.type === 'link.open') { console.info('[mock] открыть во внешнем браузере:', msg.payload.url); return; }
  console.info('[mock bridge]', msg);
}
