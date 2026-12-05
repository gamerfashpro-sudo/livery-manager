import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { ru } from './ru';
import { en } from './en';
import { send } from '../bridge/bridge';

export type Lang = 'ru' | 'en';
export type TKey = keyof typeof ru;

const dicts = { ru, en } as const;
const STORAGE_KEY = 'ui.lang';

function initialLang(): Lang {
  try {
    const saved = localStorage.getItem(STORAGE_KEY);
    if (saved === 'ru' || saved === 'en') return saved;
  } catch { /* storage недоступен */ }
  return navigator.language.toLowerCase().startsWith('ru') ? 'ru' : 'en';
}

interface I18n {
  lang: Lang;
  setLang: (l: Lang) => void;
  t: (key: TKey, vars?: Record<string, string | number>) => string;
  fmtCompact: (n: number) => string;
  fmtDate: (iso: string) => string;
  fmtBytes: (n: number) => string;
  fmtSpeed: (n: number) => string;
}

const Ctx = createContext<I18n | null>(null);

export function I18nProvider({ children }: { children: ReactNode }) {
  const [lang, setLangState] = useState<Lang>(initialLang);

  const setLang = useCallback((l: Lang) => {
    setLangState(l);
    try { localStorage.setItem(STORAGE_KEY, l); } catch { /* ignore */ }
    send({ type: 'settings.setLanguage', payload: { lang: l } });
  }, []);

  useEffect(() => { document.documentElement.lang = lang; }, [lang]);

  const value = useMemo<I18n>(() => {
    const locale = lang === 'ru' ? 'ru-RU' : 'en-US';
    const plural = new Intl.PluralRules(locale);
    const compact = new Intl.NumberFormat(locale, { notation: 'compact', maximumFractionDigits: 1 });
    const date = new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'short', year: 'numeric' });

    const t: I18n['t'] = (key, vars) => {
      const entry = dicts[lang][key] as string | Record<string, string>;
      let str: string;
      if (typeof entry === 'string') str = entry;
      else {
        const n = Number(vars?.count ?? 0);
        str = entry[plural.select(n)] ?? entry.other;
      }
      if (vars) for (const [k, v] of Object.entries(vars)) {
        str = str.replace(`{${k}}`, k === 'count' ? Number(v).toLocaleString(locale) : String(v));
      }
      return str;
    };

    const units = lang === 'ru' ? ['Б', 'КБ', 'МБ', 'ГБ'] : ['B', 'KB', 'MB', 'GB'];
    const fmtBytes = (n: number) => {
      let v = n; let i = 0;
      while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
      const f = new Intl.NumberFormat(locale, { maximumFractionDigits: v >= 100 || i === 0 ? 0 : 1 });
      return `${f.format(v)}\u00a0${units[i]}`;
    };

    return {
      lang, setLang, t,
      fmtCompact: (n) => compact.format(n),
      fmtDate: (iso) => date.format(new Date(iso)),
      fmtBytes,
      fmtSpeed: (n) => `${fmtBytes(n)}/${lang === 'ru' ? 'с' : 's'}`,
    };
  }, [lang, setLang]);

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useI18n(): I18n {
  const v = useContext(Ctx);
  if (!v) throw new Error('useI18n вне I18nProvider');
  return v;
}
