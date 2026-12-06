// Список самолётов для фильтра: поиск, группы по производителю, популярные. Без обращений к сети.

export interface AircraftItem { value: string; label: string; count?: number }
export interface AircraftGroup { key: string; title: string; items: AircraftItem[]; other: boolean }

// Производители из нескольких слов: иначе «de Havilland DHC-6» попало бы в группу «de».
const MULTI_WORD = [
  'de havilland', 'black square', 'just flight', 'working title', 'flight factor', 'pilatus aircraft',
  'north american', 'mcdonnell douglas', 'british aerospace', 'piper aircraft', 'cirrus aircraft', 'diamond aircraft',
];

export const norm = (s: string) => s.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, '');

/** «737800», «737-800», «boeing 737» находят «Boeing 737-800»: каждое слово запроса должно встретиться в названии без пробелов и дефисов. */
export function matches(label: string, query: string): boolean {
  const tokens = query.toLowerCase().split(/[\s\-_/]+/).map(norm).filter(Boolean);
  if (tokens.length === 0) return true;
  const hay = norm(label);
  return tokens.every((t) => hay.includes(t));
}

export function makerOf(label: string): string {
  const l = label.trim();
  const low = l.toLowerCase();
  const multi = MULTI_WORD.find((m) => low === m || low.startsWith(m + ' '));
  if (multi) return l.slice(0, multi.length);
  return l.split(/[\s\-_/]+/)[0] ?? l;
}

/** Группы по производителю (по первому слову названия); производители с одним самолётом уходят в «other», она всегда последняя. */
export function group(items: AircraftItem[], minGroup = 2): AircraftGroup[] {
  const by = new Map<string, AircraftItem[]>();
  for (const it of items) {
    const maker = makerOf(it.label);
    const k = maker.toLowerCase();
    by.set(k, [...(by.get(k) ?? []), it]);
  }
  const named: AircraftGroup[] = []; const rest: AircraftItem[] = [];
  for (const [k, list] of by) {
    if (list.length >= minGroup) named.push({ key: k, title: makerOf(list[0].label), items: sortItems(list), other: false });
    else rest.push(...list);
  }
  named.sort((a, b) => a.title.localeCompare(b.title, undefined, { sensitivity: 'base' }));
  if (rest.length) named.push({ key: '', title: '', items: sortItems(rest), other: true });
  return named;
}

const sortItems = (l: AircraftItem[]) => [...l].sort((a, b) => a.label.localeCompare(b.label, undefined, { numeric: true, sensitivity: 'base' }));

/** Самые востребованные: только если сайт сообщил количества. */
export function popular(items: AircraftItem[], n = 6): AircraftItem[] {
  return items.filter((i) => (i.count ?? 0) > 0).sort((a, b) => (b.count ?? 0) - (a.count ?? 0)).slice(0, n);
}

const KEY = 'aircraft.recent';
export function loadRecent(): string[] {
  try { const v = JSON.parse(localStorage.getItem(KEY) ?? '[]'); return Array.isArray(v) ? v.filter((x) => typeof x === 'string').slice(0, 6) : []; } catch { return []; }
}
export function pushRecent(value: string): string[] {
  const next = [value, ...loadRecent().filter((v) => v !== value)].slice(0, 6);
  try { localStorage.setItem(KEY, JSON.stringify(next)); } catch { /* приватный режим */ }
  return next;
}
