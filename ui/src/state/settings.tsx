// Настройки приложения. Источник правды — C#; здесь кэш для интерфейса и защита установки без папки Community.
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { request } from '../bridge/bridge';
import type { AddonCard, AppSettings, Sim } from '../bridge/types';
import { resolveTarget } from '../lib/files';

interface SettingsCtx {
  settings: AppSettings | null;
  loadError: string;
  reload: () => void;
  setPath: (sim: Sim, path: string | null) => Promise<void>;     // отклоняется с текстом причины
  setPreferredSim: (sim: Sim) => Promise<void>;
  pickFolder: (sim: Sim) => Promise<string | null>;
  detect: () => Promise<Sim[]>;
  clearImageCache: () => Promise<void>;
  /** Для какого симулятора не задана папка, без которой аддон не поставить; null — можно ставить. */
  missingFor: (card: AddonCard) => Sim | null;
  /** Запрос на показ диалога «укажите папку» (его рисует App). */
  prompt: Sim | null;
  ask: (sim: Sim) => void;
  closePrompt: () => void;
}

const Ctx = createContext<SettingsCtx | null>(null);

export function SettingsProvider({ children }: { children: ReactNode }) {
  const [settings, setSettings] = useState<AppSettings | null>(null);
  const [loadError, setLoadError] = useState('');
  const [prompt, setPrompt] = useState<Sim | null>(null);

  const reload = useCallback(() => {
    setLoadError('');
    request('settings.get', undefined).then(setSettings).catch((e) => setLoadError(e instanceof Error ? e.message : String(e)));
  }, []);
  useEffect(() => { reload(); }, [reload]);

  const setPath = useCallback(async (sim: Sim, path: string | null) => {
    setSettings(await request('settings.setPath', { sim, path }));
  }, []);
  const setPreferredSim = useCallback(async (sim: Sim) => {
    setSettings(await request('settings.setPreferredSim', { sim }));
  }, []);
  const pickFolder = useCallback((sim: Sim) => request('settings.pickFolder', { sim }), []);
  const detect = useCallback(async () => {
    const r = await request('settings.detect', undefined);
    setSettings(r.settings);
    return r.found;
  }, []);
  const clearImageCache = useCallback(async () => {
    setSettings(await request('settings.clearImageCache', undefined));
  }, []);

  const missingFor = useCallback((card: AddonCard): Sim | null => {
    // Пока настройки не загрузились, решение за C#: он вернёт ошибку, если пути нет
    if (!settings) return null;
    if (resolveTarget(card, settings).sim) return null;
    return card.sims.includes('MSFS2024') ? 'MSFS2024' : 'MSFS2020';
  }, [settings]);

  const ask = useCallback((sim: Sim) => setPrompt(sim), []);
  const closePrompt = useCallback(() => setPrompt(null), []);

  const value = useMemo<SettingsCtx>(
    () => ({ settings, loadError, reload, setPath, setPreferredSim, pickFolder, detect, clearImageCache, missingFor, prompt, ask, closePrompt }),
    [settings, loadError, reload, setPath, setPreferredSim, pickFolder, detect, clearImageCache, missingFor, prompt, ask, closePrompt],
  );
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useSettings(): SettingsCtx {
  const v = useContext(Ctx);
  if (!v) throw new Error('useSettings вне SettingsProvider');
  return v;
}
