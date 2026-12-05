// Состояния загрузки/установки. Источник правды — C#: сюда приходят события download.state.
// Список «Загрузки» — это то, что происходило в этой сессии (активное, завершённое, ошибки);
// начальный снимок «установлено / есть обновление» в него не попадает.
import {
  createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode,
} from 'react';
import { on, request, send } from '../bridge/bridge';
import type { AddonCard, AddonFile, DownloadEntry, DownloadState, Sim } from '../bridge/types';
import { useI18n } from '../i18n';
import { resolveTarget } from '../lib/files';
import { useSettings } from './settings';
import { useToast } from './toast';

const IDLE: DownloadState = { kind: 'idle' };
const isActive = (s: DownloadState) => s.kind === 'queued' || s.kind === 'downloading' || s.kind === 'extracting' || s.kind === 'waitingSite';

// Запрос на выбор файлов: показывается, когда у аддона несколько файлов
export interface PickerRequest {
  card: AddonCard;
  files: AddonFile[];
  sims: Sim[];        // куда можно ставить (папка задана и аддон подходит)
  sim: Sim;           // выбор по умолчанию
}

interface Downloads {
  get: (id: string) => DownloadState;
  cardOf: (id: string) => AddonCard | undefined;
  entries: DownloadEntry[];        // для экрана «Загрузки»: активные сверху, затем по времени
  activeCount: number;
  installedTick: number;           // растёт, когда что-то установилось: экран «Установленное» перечитывает список
  start: (card: AddonCard, opts?: { again?: boolean }) => void; // again: повторить прежний выбор файлов без вопросов
  preparing: (id: string) => boolean;   // запрашиваем список файлов
  picker: PickerRequest | null;
  confirmPicker: (fileIds: number[], sim: Sim) => void;
  closePicker: () => void;
  cancel: (id: string) => void;
  dismiss: (id: string) => void;   // убрать строку из списка
  clearFinished: () => void;
}

const Ctx = createContext<Downloads | null>(null);

export function DownloadsProvider({ children }: { children: ReactNode }) {
  const { t } = useI18n();
  const toast = useToast();
  const { settings, missingFor, ask } = useSettings();
  const [preparing, setPreparing] = useState<Set<string>>(new Set());
  const [picker, setPicker] = useState<PickerRequest | null>(null);
  const lastChoice = useRef<Record<string, { fileIds: number[]; sim: Sim }>>({});
  const startSeq = useRef<Record<string, number>>({});
  const [states, setStates] = useState<Record<string, DownloadState>>({});
  const [cards, setCards] = useState<Record<string, AddonCard>>({});
  const [order, setOrder] = useState<string[]>([]);          // новые в конце
  const [installedTick, setTick] = useState(0);

  // Предыдущее состояние нужно для событий-переходов (тост один раз), а не для каждого апдейта
  const prev = useRef<Record<string, DownloadState>>({});
  const cardsRef = useRef<Record<string, AddonCard>>({});
  cardsRef.current = cards;
  const tRef = useRef(t);
  tRef.current = t;

  const startRef = useRef<(card: AddonCard, opts?: { again?: boolean }) => void>(() => {});

  useEffect(() => {
    const apply = (id: string, state: DownloadState, card?: AddonCard) => {
      const before = prev.current[id] ?? IDLE;
      if (state.kind === 'idle') delete prev.current[id]; else prev.current[id] = state;
      const known = card ?? cardsRef.current[id];

      if (card) setCards((c) => (c[id] ? c : { ...c, [id]: card }));
      setStates((s) => {
        const next = { ...s };
        if (state.kind === 'idle') delete next[id]; else next[id] = state;
        return next;
      });
      setOrder((o) => {
        if (state.kind === 'idle') return o.filter((x) => x !== id);
        if (state.kind === 'updateAvailable') return o;           // это не загрузка
        if (state.kind === 'installed' && !isActive(before)) return o; // сообщение о том, что уже стоит, а не итог загрузки
        return o.includes(id) ? o : [...o, id];
      });

      if (state.kind === 'installed' && before.kind !== 'installed') {
        setTick((n) => n + 1);
        // «Установлено» без предшествующей загрузки (например, снимок) тостом не отмечаем
        if (isActive(before)) {
          toast({
            kind: 'success', title: tRef.current('toast.installed'), text: known?.title,
            action: state.path ? { label: tRef.current('dl.openFolder'), onClick: () => send({ type: 'folder.open', payload: { path: state.path! } }) } : undefined,
          });
        }
      } else if (state.kind === 'saved' && before.kind !== 'saved') {
        // Не ошибка и не установка: файл скачан, но в Community он не нужен
        toast({
          kind: 'success', title: tRef.current('toast.saved'), text: known?.title,
          action: { label: tRef.current('dl.openFolder'), onClick: () => send({ type: 'folder.open', payload: { path: state.path } }) },
        });
      } else if (state.kind === 'error' && before.kind !== 'error') {
        toast({
          kind: 'error',
          title: tRef.current('dl.failed'),
          text: known ? `${known.title}: ${state.message}` : state.message,
          action: known ? { label: tRef.current('dl.retry'), onClick: () => startRef.current(known, { again: true }) } : undefined,
        });
      }
    };

    // Сначала подписка, потом начальный снимок: событие между ними не потеряется
    const off = on((m) => {
      if (m.type !== 'download.state') return;
      const e = m.payload as { id: string; state: DownloadState; card?: AddonCard };
      apply(e.id, e.state, e.card);
    });
    request('downloads.states', undefined)
      .then((initial) => {
        for (const { card, state } of initial) {
          if (prev.current[card.id]) continue;              // событие успело прийти раньше снимка
          prev.current[card.id] = state;
          setCards((c) => ({ ...c, [card.id]: c[card.id] ?? card }));
          setStates((s) => (s[card.id] ? s : { ...s, [card.id]: state }));
          // В список попадают только идущие и упавшие; «установлено» и «обновление» — не история сессии
          if (isActive(state) || state.kind === 'error') setOrder((o) => (o.includes(card.id) ? o : [...o, card.id]));
        }
      })
      .catch(() => {});
    return off;
  }, [toast]);

  const launch = useCallback((card: AddonCard, fileIds: number[], sim: Sim) => {
    lastChoice.current[card.id] = { fileIds, sim };
    setCards((c) => ({ ...c, [card.id]: card }));
    send({ type: 'download.start', payload: { id: card.id, card, fileIds, sim } });
  }, []);

  const setBusy = useCallback((id: string, on: boolean) => {
    setPreparing((p) => {
      const n = new Set(p);
      if (on) n.add(id); else n.delete(id);
      return n;
    });
  }, []);

  const start = useCallback((card: AddonCard, opts?: { again?: boolean }) => {
    // Нет папки Community — не запускаем загрузку, а предлагаем открыть настройки
    const missing = missingFor(card);
    if (missing) { ask(missing); return; }
    // Пока настройки не загрузились, решение за C#: он вернёт ошибку, если пути нет
    if (!settings) { launch(card, [0], card.sims.includes('MSFS2024') ? 'MSFS2024' : 'MSFS2020'); return; }
    const target = resolveTarget(card, settings);
    const sim = target.sim!; // missingFor выше уже отсёк случай «ставить некуда»

    const again = opts?.again ? lastChoice.current[card.id] : undefined;
    if (again && target.sims.includes(again.sim)) { launch(card, again.fileIds, again.sim); return; }

    // Список файлов нужен до начала загрузки: у части аддонов отдельные файлы под 2020 и 2024
    const seq = (startSeq.current[card.id] ?? 0) + 1;
    startSeq.current[card.id] = seq;
    setBusy(card.id, true);
    request('addon.files', { id: card.id })
      .then((files) => {
        if (startSeq.current[card.id] !== seq) return;
        // Один файл — качаем сразу; если подходят оба симулятора, решает «основной симулятор» из настроек
        if (files.length <= 1) { launch(card, [files[0]?.id ?? 0], sim); return; }
        setPicker({ card, files, sims: target.sims, sim });
      })
      .catch((e) => {
        if (startSeq.current[card.id] !== seq) return;
        toast({
          kind: 'error',
          title: tRef.current('dl.filesFailed'),
          text: `${card.title}: ${e instanceof Error ? e.message : String(e)}`,
          action: { label: tRef.current('dl.retry'), onClick: () => startRef.current(card) },
        });
      })
      .finally(() => { if (startSeq.current[card.id] === seq) setBusy(card.id, false); });
  }, [missingFor, ask, settings, launch, setBusy, toast]);
  startRef.current = start;

  const confirmPicker = useCallback((fileIds: number[], sim: Sim) => {
    if (!picker) return;
    launch(picker.card, fileIds, sim);
    setPicker(null);
  }, [picker, launch]);
  const closePicker = useCallback(() => setPicker(null), []);
  const isPreparing = useCallback((id: string) => preparing.has(id), [preparing]);

  const cancel = useCallback((id: string) => {
    startSeq.current[id] = (startSeq.current[id] ?? 0) + 1; // отмена во время запроса списка файлов
    setBusy(id, false);
    send({ type: 'download.cancel', payload: { id } });
  }, [setBusy]);
  const dismiss = useCallback((id: string) => setOrder((o) => o.filter((x) => x !== id)), []);
  const clearFinished = useCallback(
    () => setOrder((o) => o.filter((id) => isActive(prev.current[id] ?? IDLE))),
    [],
  );

  const get = useCallback((id: string) => states[id] ?? IDLE, [states]);
  const cardOf = useCallback((id: string) => cards[id], [cards]);

  const entries = useMemo<DownloadEntry[]>(() => {
    const list = order.flatMap((id): DownloadEntry[] => {
      const card = cards[id]; const state = states[id];
      return card && state ? [{ card, state }] : [];
    });
    // Активные сверху, остальные — от новых к старым
    const active = list.filter((e) => isActive(e.state));
    const rest = list.filter((e) => !isActive(e.state)).reverse();
    return [...active, ...rest];
  }, [order, cards, states]);

  const activeCount = useMemo(() => Object.values(states).filter(isActive).length, [states]);

  const value = useMemo<Downloads>(
    () => ({ get, cardOf, entries, activeCount, installedTick, start, preparing: isPreparing, picker, confirmPicker, closePicker, cancel, dismiss, clearFinished }),
    [get, cardOf, entries, activeCount, installedTick, start, isPreparing, picker, confirmPicker, closePicker, cancel, dismiss, clearFinished],
  );
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useDownloads(): Downloads {
  const v = useContext(Ctx);
  if (!v) throw new Error('useDownloads вне DownloadsProvider');
  return v;
}
