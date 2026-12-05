// Выбор файлов аддона и целевого симулятора. Чистые функции, чтобы их можно было проверить отдельно.
import type { AddonCard, AddonFile, AppSettings, Sim } from '../bridge/types';

export type FileKind = '2020' | '2024' | 'config' | 'any';

// Сайт не говорит, для какого симулятора файл, — это видно только по названию («2024 Version», «2020_…zip»)
export function classifyFile(f: AddonFile): FileKind {
  const text = `${f.title} ${f.fileName}`.toLowerCase();
  if (/config/.test(text)) return 'config';
  const y24 = /(^|[^0-9])2024([^0-9]|$)|msfs ?24/.test(text);
  const y20 = /(^|[^0-9])2020([^0-9]|$)|msfs ?20(?![0-9])/.test(text);
  if (y24 && !y20) return '2024';
  if (y20 && !y24) return '2020';
  return 'any';
}

const yearOf = (sim: Sim): FileKind => (sim === 'MSFS2024' ? '2024' : '2020');

// Что отметить по умолчанию: файлы под выбранный симулятор; если таких нет — общие.
// Конфигурации не отмечаем: это необязательное дополнение. Если ничего не подошло — всё, кроме конфигураций.
export function defaultSelection(files: AddonFile[], sim: Sim): number[] {
  const kinds = new Map(files.map((f) => [f.id, classifyFile(f)]));
  const pick = (k: FileKind) => files.filter((f) => kinds.get(f.id) === k).map((f) => f.id);
  const exact = pick(yearOf(sim));
  if (exact.length) return exact;
  const generic = pick('any');
  if (generic.length) return generic;
  const rest = files.filter((f) => kinds.get(f.id) !== 'config').map((f) => f.id);
  return rest.length ? rest : files.slice(0, 1).map((f) => f.id);
}

export interface Target {
  sims: Sim[];        // куда можно ставить: подходит аддону и папка задана
  sim: Sim | null;    // выбор по умолчанию; null — ставить некуда
  ambiguous: boolean; // можно в оба — стоит дать выбрать
}

export function resolveTarget(card: AddonCard, s: AppSettings): Target {
  const has = (x: Sim) => !!(x === 'MSFS2024' ? s.community2024 : s.community2020);
  const sims = card.sims.filter(has);
  if (sims.length === 0) return { sims, sim: null, ambiguous: false };
  return { sims, sim: sims.includes(s.preferredSim) ? s.preferredSim : sims[0], ambiguous: sims.length > 1 };
}
