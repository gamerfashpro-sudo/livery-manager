// Главная кнопка «Скачать и установить» со всеми состояниями DownloadState.
import { AlertCircle, ArrowUpCircle, Check, Download, FolderOpen, Globe, Loader2, PackageOpen, X } from 'lucide-react';
import { send } from '../bridge/bridge';
import type { AddonCard, DownloadState } from '../bridge/types';
import { useI18n } from '../i18n';
import { useDownloads } from '../state/downloads';
import { Button, IconButton } from './ui';

export function DownloadControl({ card }: { card: AddonCard }) {
  const id = card.id;
  const { t, fmtSpeed } = useI18n();
  const dl = useDownloads();
  const state: DownloadState = dl.get(id);
  const preparing = dl.preparing(id);

  const startBtn = (label: string, icon: React.ReactNode, again = false) => (
    preparing
      ? <Button variant="primary" className="dl__main" icon={<Loader2 size={18} className="spin" />} disabled>{t('dl.preparing')}</Button>
      : <Button variant="primary" className="dl__main" icon={icon} onClick={() => dl.start(card, again ? { again: true } : undefined)}>{label}</Button>
  );

  let body: React.ReactNode;
  let announce = '';

  switch (state.kind) {
    case 'idle':
      body = startBtn(t('dl.install'), <Download size={18} />);
      break;

    case 'updateAvailable':
      announce = t('dl.updateHint');
      // Подсказка внутри кнопки: высота нижней панели не меняется между состояниями
      body = (
        <Button variant="primary" className="dl__main" icon={<ArrowUpCircle size={19} />} disabled={preparing} onClick={() => dl.start(card)}>
          <span className="dl__stack">
            <span>{t('dl.update')}</span>
            <small>{t('dl.updateHint')}</small>
          </span>
        </Button>
      );
      break;

    case 'queued':
      announce = t('dl.queued');
      body = (
        <div className="dl__row">
          <div className="dl__status"><Loader2 size={18} className="spin" aria-hidden /> {t('dl.queued')}</div>
          <IconButton label={t('dl.cancel')} onClick={() => dl.cancel(id)}><X size={18} /></IconButton>
        </div>
      );
      break;

    case 'downloading': {
      const pct = Math.round(state.percent);
      announce = t('dl.downloading', { percent: pct });
      body = (
        <div className="dl__row">
          <div className="dl__progress">
            <div className="dl__line">
              <span className="num">{t('dl.downloading', { percent: pct })}</span>
              <span className="dl__speed num">{fmtSpeed(state.speed)}</span>
            </div>
            <div
              className="bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct}
              aria-label={t('dl.downloading', { percent: pct })}
            >
              <div className="bar__fill" style={{ width: `${state.percent}%` }} />
            </div>
          </div>
          <IconButton label={t('dl.cancel')} onClick={() => dl.cancel(id)}><X size={18} /></IconButton>
        </div>
      );
      break;
    }

    case 'extracting':
      announce = t('dl.extracting');
      body = (
        <div className="dl__progress">
          <div className="dl__line"><span>{t('dl.extracting')}</span></div>
          <div className="bar bar--indeterminate" role="progressbar" aria-label={t('dl.extracting')}>
            <div className="bar__fill" />
          </div>
        </div>
      );
      break;

    case 'waitingSite':
      announce = t('dl.waitingSite');
      body = (
        <div className="dl__row">
          <div className="dl__wait dl__wait-box">
            <Globe size={18} aria-hidden className="dl__wait-icon" />
            <div>
              <strong>{t('dl.waitingSite')}</strong>
              {state.message ? <p>{state.message}</p> : null}
            </div>
          </div>
          <IconButton label={t('dl.cancel')} onClick={() => dl.cancel(id)}><X size={18} /></IconButton>
        </div>
      );
      break;

    case 'installed':
      announce = t('dl.installed');
      body = state.path ? (
        <div className="dl__saved">
          <div className="dl__saved-text">
            <Check size={18} aria-hidden />
            <div>
              <strong>{t('dl.installed')}</strong>
              {state.message ? <p>{state.message}</p> : null}
            </div>
          </div>
          <Button variant="glass" icon={<FolderOpen size={16} />} onClick={() => send({ type: 'folder.open', payload: { path: state.path! } })}>{t('dl.openFolder')}</Button>
        </div>
      ) : (
        <div className="dl__done"><Check size={19} aria-hidden /> {t('dl.installed')}</div>
      );
      break;

    case 'saved':
      announce = `${t('dl.saved')}. ${state.message}`;
      body = (
        <div className="dl__saved">
          <div className="dl__saved-text">
            <PackageOpen size={18} aria-hidden />
            <div>
              <strong>{t('dl.saved')}</strong>
              <p>{state.message}</p>
            </div>
          </div>
          <Button variant="glass" icon={<FolderOpen size={16} />} onClick={() => send({ type: 'folder.open', payload: { path: state.path } })}>{t('dl.openFolder')}</Button>
        </div>
      );
      break;

    case 'error':
      announce = `${t('dl.failed')}. ${state.message}`;
      body = (
        <div className="dl__error">
          <div className="dl__error-text">
            <AlertCircle size={18} aria-hidden />
            <div>
              <strong>{t('dl.failed')}</strong>
              <p className="num">{state.message}</p>
            </div>
          </div>
          {startBtn(t('dl.retry'), <Download size={18} />, true)}
        </div>
      );
      break;
  }

  return (
    <div className={`dl dl--${state.kind}`}>
      {body}
      {/* Скринридер озвучивает смену состояния, не каждый процент */}
      <span className="visually-hidden" role="status" aria-live="polite">
        {state.kind === 'downloading' ? '' : announce}
      </span>
    </div>
  );
}
