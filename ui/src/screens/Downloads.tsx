// Загрузки: очередь с прогрессом, отмена, повтор; ниже — завершённое и ошибки этой сессии.
import { AlertCircle, ArrowDownToLine, Check, Download, FolderOpen, Globe, Loader2, PackageOpen, RotateCw, X } from 'lucide-react';
import { send } from '../bridge/bridge';
import type { AddonCard, DownloadEntry } from '../bridge/types';
import { useI18n } from '../i18n';
import { useDownloads } from '../state/downloads';
import { AddonImage } from '../components/AddonImage';
import { Button, EmptyState, IconButton, SimBadge } from '../components/ui';

const isActive = (e: DownloadEntry) => e.state.kind === 'queued' || e.state.kind === 'downloading' || e.state.kind === 'extracting' || e.state.kind === 'waitingSite';

export function Downloads({ onOpen, onGoCatalog }: { onOpen: (a: AddonCard) => void; onGoCatalog: () => void }) {
  const { t } = useI18n();
  const dl = useDownloads();
  const active = dl.entries.filter(isActive);
  const done = dl.entries.filter((e) => !isActive(e));

  return (
    <div className="content">
      <header className="page-head">
        <div>
          <h1 className="page-title">{t('dlq.title')}</h1>
          {dl.entries.length > 0 && <p className="page-sub num">{t('dlq.active', { count: active.length })}</p>}
        </div>
        {done.length > 0 && <Button variant="glass" onClick={dl.clearFinished}>{t('dlq.clear')}</Button>}
      </header>

      {dl.entries.length === 0 ? (
        <div className="screen--center page-empty">
          <EmptyState
            icon={<ArrowDownToLine size={26} />} title={t('dlq.emptyTitle')} text={t('dlq.emptyText')}
            action={<Button variant="primary" onClick={onGoCatalog}>{t('soon.toCatalog')}</Button>}
          />
        </div>
      ) : (
        <>
          {active.length > 0 && <Section title={t('dlq.now')} items={active} onOpen={onOpen} />}
          {done.length > 0 && <Section title={t('dlq.finished')} items={done} onOpen={onOpen} />}
        </>
      )}
    </div>
  );
}

function Section({ title, items, onOpen }: { title: string; items: DownloadEntry[]; onOpen: (a: AddonCard) => void }) {
  return (
    <section className="list-section">
      <h2 className="list-h">{title}</h2>
      <ul className="rows">
        {items.map((e) => <Row key={e.card.id} entry={e} onOpen={onOpen} />)}
      </ul>
    </section>
  );
}

function Row({ entry, onOpen }: { entry: DownloadEntry; onOpen: (a: AddonCard) => void }) {
  const { t, fmtSpeed } = useI18n();
  const dl = useDownloads();
  const { card, state } = entry;

  let status: React.ReactNode = null;
  let actions: React.ReactNode = null;

  switch (state.kind) {
    case 'queued':
      status = <span className="row__status"><Loader2 size={16} className="spin" aria-hidden /> {t('dl.queued')}</span>;
      actions = <IconButton label={t('dl.cancel')} onClick={() => dl.cancel(card.id)}><X size={18} /></IconButton>;
      break;
    case 'downloading': {
      const pct = Math.round(state.percent);
      status = (
        <div className="row__progress">
          <div className="dl__line">
            <span className="num">{t('dl.downloading', { percent: pct })}</span>
            <span className="dl__speed num">{fmtSpeed(state.speed)}</span>
          </div>
          <div className="bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct} aria-label={`${card.title}: ${t('dl.downloading', { percent: pct })}`}>
            <div className="bar__fill" style={{ width: `${state.percent}%` }} />
          </div>
        </div>
      );
      actions = <IconButton label={t('dl.cancel')} onClick={() => dl.cancel(card.id)}><X size={18} /></IconButton>;
      break;
    }
    case 'extracting':
      status = (
        <div className="row__progress">
          <div className="dl__line"><span>{t('dl.extracting')}</span></div>
          <div className="bar bar--indeterminate" role="progressbar" aria-label={`${card.title}: ${t('dl.extracting')}`}><div className="bar__fill" /></div>
        </div>
      );
      break;
    case 'waitingSite':
      status = (
        <span className="row__status">
          <Globe size={17} aria-hidden />
          <span><strong>{t('dl.waitingSite')}</strong>{state.message ? <small>{state.message}</small> : null}</span>
        </span>
      );
      actions = <IconButton label={t('dl.cancel')} onClick={() => dl.cancel(card.id)}><X size={18} /></IconButton>;
      break;
    case 'installed':
      status = state.path
        ? <span className="row__status row__status--ok"><Check size={17} aria-hidden /><span><strong>{t('dl.installed')}</strong>{state.message ? <small>{state.message}</small> : null}</span></span>
        : <span className="row__status row__status--ok"><Check size={17} aria-hidden /> {t('dl.installed')}</span>;
      actions = (
        <>
          {state.path ? <IconButton label={t('dl.openFolder')} onClick={() => send({ type: 'folder.open', payload: { path: state.path! } })}><FolderOpen size={18} /></IconButton> : null}
          <IconButton label={t('dlq.remove')} onClick={() => dl.dismiss(card.id)}><X size={18} /></IconButton>
        </>
      );
      break;
    case 'saved':
      status = (
        <span className="row__status row__status--ok">
          <PackageOpen size={17} aria-hidden />
          <span><strong>{t('dl.saved')}</strong><small>{state.message}</small></span>
        </span>
      );
      actions = (
        <>
          <Button variant="glass" icon={<FolderOpen size={16} />} onClick={() => send({ type: 'folder.open', payload: { path: state.path } })}>{t('dl.openFolder')}</Button>
          <IconButton label={t('dlq.remove')} onClick={() => dl.dismiss(card.id)}><X size={18} /></IconButton>
        </>
      );
      break;
    case 'error':
      status = (
        <span className="row__status row__status--err">
          <AlertCircle size={17} aria-hidden />
          <span><strong>{t('dl.failed')}</strong><small className="num">{state.message}</small></span>
        </span>
      );
      actions = (
        <>
          <Button variant="primary" icon={<RotateCw size={16} />} onClick={() => dl.start(card)}>{t('dl.retry')}</Button>
          <IconButton label={t('dlq.remove')} onClick={() => dl.dismiss(card.id)}><X size={18} /></IconButton>
        </>
      );
      break;
    default:
      status = <span className="row__status"><Download size={16} aria-hidden /></span>;
  }

  return (
    <li className="row glass">
      <button className="row__thumb" onClick={() => onOpen(card)} aria-label={card.title} tabIndex={-1}>
        <AddonImage src={card.thumbnailUrl} alt="" />
      </button>
      <div className="row__info">
        <button className="row__title" onClick={() => onOpen(card)}>{card.title}</button>
        <p className="row__sub">
          {card.sims.map((s) => <SimBadge key={s} sim={s} />)}
          <span>{card.author}</span>
        </p>
      </div>
      <div className="row__state">{status}</div>
      <div className="row__actions">{actions}</div>
    </li>
  );
}
