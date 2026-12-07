// Установленное: пакеты из папки Community. Удаление — только после подтверждения.
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ArrowUpCircle, HardDrive, Loader2, RefreshCw, Trash2 } from 'lucide-react';
import { on, request } from '../bridge/bridge';
import type { AddonCard, InstalledPackage, Sim, SimFilter } from '../bridge/types';
import { useI18n } from '../i18n';
import { useDownloads } from '../state/downloads';
import { useToast } from '../state/toast';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { Button, EmptyState, ErrorState, IconButton, SearchField, Segmented, SimBadge } from '../components/ui';

// Один раз за запуск приложения проверяем обновления сами, дальше — по кнопке
let autoChecked = false;

export function Installed({ onOpen, onGoCatalog }: { onOpen: (a: AddonCard) => void; onGoCatalog: () => void }) {
  const { t, fmtBytes } = useI18n();
  const dl = useDownloads();
  const toast = useToast();

  const [list, setList] = useState<InstalledPackage[] | null>(null);
  const [error, setError] = useState('');
  const [query, setQuery] = useState('');
  const [sim, setSim] = useState<SimFilter>('all');
  const [confirm, setConfirm] = useState<InstalledPackage | null>(null);
  const [removing, setRemoving] = useState<Set<string>>(new Set());
  const [checking, setChecking] = useState(false);
  const reqId = useRef(0);

  const load = useCallback((silent: boolean) => {
    const my = ++reqId.current;
    if (!silent) { setList(null); setError(''); }
    request('installed.list', undefined)
      .then((l) => { if (my === reqId.current) { setList(l); setError(''); } })
      .catch((e) => { if (my === reqId.current) setError(e instanceof Error ? e.message : String(e)); });
  }, []);

  // Первый показ — со скелетоном; обновление после новой установки — без мигания
  useEffect(() => { load(dl.installedTick === 0 ? false : true); }, [load, dl.installedTick]);

  const remove = (pkg: InstalledPackage) => {
    setConfirm(null);
    setRemoving((s) => new Set(s).add(pkg.folder));
    request('installed.remove', { folder: pkg.folder, sim: pkg.sim })
      .then(() => {
        setList((l) => l?.filter((p) => p.folder !== pkg.folder) ?? l);
        toast({ kind: 'success', title: t('toast.removed'), text: pkg.title });
      })
      .catch((e) => {
        toast({ kind: 'error', title: t('toast.removeFailed'), text: `${pkg.title}: ${e instanceof Error ? e.message : String(e)}` });
      })
      .finally(() => setRemoving((s) => { const n = new Set(s); n.delete(pkg.folder); return n; }));
  };

  const shown = useMemo(() => {
    const q = query.trim().toLowerCase();
    return (list ?? []).filter((p) =>
      (sim === 'all' || p.sim === sim) && (!q || `${p.title} ${p.folder}`.toLowerCase().includes(q)));
  }, [list, query, sim]);

  // Размеры считаются в фоне (в большом Community это минуты): список показываем сразу, цифры дописываются по мере готовности
  useEffect(() => on((m) => {
    if (m.type !== 'installed.size') return;
    const e = m.payload as { sim: Sim; folder: string; sizeBytes: number };
    setList((l) => l && l.map((p) => (p.folder === e.folder && p.sim === e.sim ? { ...p, sizeBytes: e.sizeBytes } : p)));
  }), []);

  const checkUpdates = useCallback((auto: boolean) => {
    setChecking(true);
    request('updates.check', undefined)
      .then((r) => {
        if (r.updates.length > 0) {
          toast({ kind: 'success', title: t('upd.found', { count: r.updates.length }), text: r.updates.slice(0, 4).map((u) => `${u.title}: ${u.installed} → ${u.latest}`).concat(r.updates.length > 4 ? [`… +${r.updates.length - 4}`] : []).join('\n') });
        } else if (r.checked > 0 && r.failed >= r.checked) {
          if (!auto) toast({ kind: 'error', title: t('upd.failedTitle'), text: t('upd.failedText') });
        } else if (!auto) {
          toast({ kind: 'success', title: t('upd.none'), text: r.failed > 0 ? t('upd.someFailed', { count: r.failed }) : undefined });
        }
      })
      .catch((e) => { if (!auto) toast({ kind: 'error', title: t('upd.failedTitle'), text: e instanceof Error ? e.message : String(e) }); })
      .finally(() => setChecking(false));
  }, [toast, t]);

  useEffect(() => {
    if (!list || list.length === 0 || autoChecked) return;
    autoChecked = true;
    checkUpdates(true);
  }, [list, checkUpdates]);

  const sizesPending = (list ?? []).some((p) => p.sizeBytes < 0);
  const total = useMemo(() => (list ?? []).reduce((a, p) => a + Math.max(0, p.sizeBytes), 0), [list]);

  return (
    <div className="content">
      <header className="page-head">
        <div>
          <h1 className="page-title">{t('inst.title')}</h1>
          {list && list.length > 0 && (
            <p className="page-sub num">{t('inst.count', { count: list.length })} · {sizesPending ? t('inst.sizeCalc') : t('inst.total', { size: fmtBytes(total) })}</p>
          )}
        </div>
        {list && list.length > 0 && (
          <div className="page-tools">
            <Button
              variant="glass" disabled={checking} onClick={() => checkUpdates(false)}
              icon={checking ? <Loader2 size={16} className="spin" /> : <RefreshCw size={16} />}
            >
              {checking ? t('upd.checking') : t('upd.check')}
            </Button>
            <Segmented<SimFilter>
              label={t('filter.sim')} value={sim} onChange={setSim}
              options={[
                { value: 'all', label: t('filter.simAll') },
                { value: 'MSFS2024', label: '2024' },
                { value: 'MSFS2020', label: '2020' },
              ]}
            />
            <SearchField
              value={query} onChange={setQuery} placeholder={t('inst.search')}
              label={t('catalog.searchLabel')} clearLabel={t('catalog.clearSearch')}
            />
          </div>
        )}
      </header>

      {error && !list ? (
        <div className="screen--center page-empty">
          <ErrorState
            title={t('inst.errorTitle')} text={t('inst.errorText')} detail={error}
            action={<Button variant="primary" onClick={() => load(false)}>{t('error.retry')}</Button>}
          />
        </div>
      ) : !list ? (
        <ul className="rows" aria-busy role="status">
          <li className="visually-hidden">{t('inst.loading')}</li>
          {[0, 1, 2, 3, 4].map((i) => <li key={i} className="row row--skeleton skeleton" aria-hidden />)}
        </ul>
      ) : list.length === 0 ? (
        <div className="screen--center page-empty">
          <EmptyState
            icon={<HardDrive size={26} />} title={t('inst.emptyTitle')} text={t('inst.emptyText')}
            action={<Button variant="primary" onClick={onGoCatalog}>{t('soon.toCatalog')}</Button>}
          />
        </div>
      ) : shown.length === 0 ? (
        <div className="screen--center page-empty">
          <EmptyState
            title={t('empty.title')} text={t('empty.text')}
            action={<Button onClick={() => { setQuery(''); setSim('all'); }}>{t('filter.reset')}</Button>}
          />
        </div>
      ) : (
        <ul className="rows">
          {shown.map((p) => {
            const card = p.addonId ? dl.cardOf(p.addonId) : undefined;
            const hasUpdate = !!p.addonId && dl.get(p.addonId).kind === 'updateAvailable';
            const busy = removing.has(p.folder);
            const kind = p.kind ?? 'community';
            return (
              <li key={p.folder} className={`row row--pkg glass ${busy ? 'is-busy' : ''}`} aria-busy={busy}>
                <div className="row__info">
                  {card
                    ? <button className="row__title" onClick={() => onOpen(card)}>{p.title}</button>
                    : <span className="row__title row__title--static">{p.title}</span>}
                  <p className="row__sub">
                    <SimBadge sim={p.sim} />
                    {kind === 'community'
                      ? <span className="row__folder num" title={p.folder}>{p.folder}</span>
                      : <span className="row__folder" data-testid="kind-note">{t(`inst.kind.${kind}`)}</span>}
                  </p>
                </div>
                <dl className="row__meta num">
                  <div><dt>{t('details.version')}</dt><dd>{p.version ?? '—'}</dd></div>
                  <div><dt>{t('details.size')}</dt><dd>{p.sizeBytes < 0 ? '…' : fmtBytes(p.sizeBytes)}</dd></div>
                </dl>
                <div className="row__state">
                  {hasUpdate && card
                    ? <Button variant="primary" icon={<ArrowUpCircle size={16} />} onClick={() => dl.start(card)}>{t('dl.update')}</Button>
                    : !p.addonId && <span className="tag">{t('inst.external')}</span>}
                </div>
                <div className="row__actions">
                  {busy
                    ? <Loader2 size={20} className="spin" aria-label={t('inst.removing')} />
                    : (
                      <IconButton label={t('inst.remove', { title: p.title })} className="icon-btn--danger" onClick={() => setConfirm(p)}>
                        <Trash2 size={18} />
                      </IconButton>
                    )}
                </div>
              </li>
            );
          })}
        </ul>
      )}

      {confirm && (
        <ConfirmDialog
          title={t('inst.confirmTitle', { title: confirm.title })}
          text={confirm.kind === 'pmdg' ? t('inst.confirmPmdg') : confirm.kind === 'downloads' ? t('inst.confirmDownloads') : t('inst.confirmText', { folder: confirm.folder })}
          confirmLabel={t('inst.confirmYes')}
          cancelLabel={t('inst.confirmNo')}
          onConfirm={() => remove(confirm)}
          onCancel={() => setConfirm(null)}
        />
      )}
    </div>
  );
}
