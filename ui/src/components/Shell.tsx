// Заголовок окна (без рамки) и сайдбар.
import type { ReactNode } from 'react';
import { Download, Flame, HardDrive, Heart, LayoutGrid, Minus, Settings, Square, X } from 'lucide-react';
import { send } from '../bridge/bridge';
import { useI18n, type Lang, type TKey } from '../i18n';
import { useDownloads } from '../state/downloads';

export type Screen = 'catalog' | 'trending' | 'favorites' | 'installed' | 'downloads' | 'settings';

export function TitleBar() {
  const { t, lang, setLang } = useI18n();
  return (
    <header className="titlebar">
      <div className="titlebar__brand">
        <TailMark />
        <span>{t('app.title')}</span>
      </div>
      <div className="titlebar__tools">
        <div className="lang" role="radiogroup" aria-label={t('lang.label')}>
          {(['ru', 'en'] as Lang[]).map((l) => (
            <button key={l} role="radio" aria-checked={lang === l} onClick={() => setLang(l)}>
              {l.toUpperCase()}
            </button>
          ))}
        </div>
        <div className="winctl">
          <button aria-label={t('window.minimize')} title={t('window.minimize')} onClick={() => send({ type: 'window.minimize' })}>
            <Minus size={16} />
          </button>
          <button aria-label={t('window.maximize')} title={t('window.maximize')} onClick={() => send({ type: 'window.maximizeToggle' })}>
            <Square size={13} />
          </button>
          <button className="winctl__close" aria-label={t('window.close')} title={t('window.close')} onClick={() => send({ type: 'window.close' })}>
            <X size={17} />
          </button>
        </div>
      </div>
    </header>
  );
}

/** Знак приложения — силуэт киля. */
function TailMark() {
  return (
    <svg width="18" height="18" viewBox="0 0 24 24" aria-hidden>
      <path d="M5 21 L13 3 H18 L17 21 Z" fill="var(--sodium)" />
      <path d="M2 21 H22" stroke="var(--ink-2)" strokeWidth="2" strokeLinecap="round" />
    </svg>
  );
}

const NAV: { id: Screen; key: TKey; icon: ReactNode }[] = [
  { id: 'catalog', key: 'nav.catalog', icon: <LayoutGrid size={21} /> },
  { id: 'trending', key: 'nav.trending', icon: <Flame size={21} /> },
  { id: 'favorites', key: 'nav.favorites', icon: <Heart size={21} /> },
  { id: 'installed', key: 'nav.installed', icon: <HardDrive size={21} /> },
  { id: 'downloads', key: 'nav.downloads', icon: <Download size={21} /> },
];

export function Sidebar({ screen, onNavigate }: { screen: Screen; onNavigate: (s: Screen) => void }) {
  const { t } = useI18n();
  const { activeCount } = useDownloads();
  const item = (id: Screen, key: TKey, icon: ReactNode) => (
    <li key={id}>
      <button
        className="nav__item"
        aria-current={screen === id ? 'page' : undefined}
        onClick={() => onNavigate(id)}
      >
        <span className="nav__icon">
          {icon}
          {id === 'downloads' && activeCount > 0 && (
            <span className="nav__badge num" role="img" aria-label={t('nav.badge', { count: activeCount })}>{activeCount}</span>
          )}
        </span>
        <span>{t(key)}</span>
      </button>
    </li>
  );
  return (
    <nav className="sidebar" aria-label={t('nav.label')}>
      <ul className="nav">{NAV.map((n) => item(n.id, n.key, n.icon))}</ul>
      <ul className="nav nav--bottom">{item('settings', 'nav.settings', <Settings size={21} />)}</ul>
    </nav>
  );
}
