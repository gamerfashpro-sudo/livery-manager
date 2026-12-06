import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { RotateCcw } from 'lucide-react';
import { request } from '../bridge/bridge';
import { cssUrl } from '../lib/img';
import type { AddonCard as Addon, CatalogQuery, Category, SimFilter, SortKey } from '../bridge/types';
import { useI18n } from '../i18n';
import { useBackdrop } from '../components/Backdrop';
import { AddonCard } from '../components/AddonCard';
import { Select } from '../components/Select';
import { AircraftPicker } from '../components/AircraftPicker';
import { Button, CardSkeleton, EmptyState, ErrorState, SearchField, Segmented, SimBadge } from '../components/ui';

const PAGE_SIZE = 24;

type Filters = Omit<CatalogQuery, 'page' | 'pageSize'>;
const DEFAULTS: Filters = { search: '', sim: 'all', category: 'all', aircraft: 'all', sort: 'popular', freeOnly: false };

type Status = 'loading' | 'ready' | 'error';

export function Catalog({ onOpen }: { onOpen: (a: Addon) => void }) {
  const { t, fmtCompact } = useI18n();
  const setBackdrop = useBackdrop();

  const [filters, setFilters] = useState<Filters>(DEFAULTS);
  const [searchInput, setSearchInput] = useState('');
  const [items, setItems] = useState<Addon[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const [hasMore, setHasMore] = useState(false);
  const [status, setStatus] = useState<Status>('loading');
  const [error, setError] = useState('');
  const [loadingMore, setLoadingMore] = useState(false);
  const [aircraftList, setAircraftList] = useState<{ value: string; label: string; count?: number }[]>([]);
  const [spotlight, setSpotlight] = useState<Addon | null>(null);

  const scrollRef = useRef<HTMLDivElement>(null);
  const sentinelRef = useRef<HTMLDivElement>(null);
  const reqId = useRef(0);

  // Поиск с задержкой, чтобы не дёргать сайт на каждую букву
  useEffect(() => {
    const id = window.setTimeout(() => setFilters((f) => ({ ...f, search: searchInput })), 300);
    return () => window.clearTimeout(id);
  }, [searchInput]);

  useEffect(() => {
    request('catalog.facets', undefined).then((f) => setAircraftList(f.aircraft)).catch(() => {});
    // «Популярное на этой неделе» — первый в трендах за неделю, как на сайте
    request('catalog.trending', { days: 7, category: 'all', page: 0, pageSize: 1 })
      .then((r) => {
        const top = r.items[0] ?? null;
        setSpotlight(top);
        if (top) setBackdrop(top.thumbnailUrl);
      })
      .catch(() => {});
  }, [setBackdrop]);

  const load = useCallback(async (f: Filters, p: number) => {
    const my = ++reqId.current;
    if (p === 0) { setStatus('loading'); setItems([]); } else setLoadingMore(true);
    try {
      const res = await request('catalog.query', { ...f, page: p, pageSize: PAGE_SIZE });
      if (my !== reqId.current) return; // пришёл устаревший ответ
      setItems((prev) => (p === 0 ? res.items : [...prev, ...res.items]));
      setTotal(res.total);
      setHasMore(res.hasMore);
      setPage(p);
      setStatus('ready');
    } catch (e) {
      if (my !== reqId.current) return;
      setError(e instanceof Error ? e.message : String(e));
      if (p === 0) setStatus('error');
    } finally {
      if (my === reqId.current) setLoadingMore(false);
    }
  }, []);

  useEffect(() => { load(filters, 0); }, [filters, load]);

  // Бесконечная прокрутка
  useEffect(() => {
    const el = sentinelRef.current;
    if (!el || status !== 'ready' || !hasMore) return;
    const io = new IntersectionObserver(
      ([entry]) => { if (entry.isIntersecting && !loadingMore) load(filters, page + 1); },
      { root: scrollRef.current, rootMargin: '0px 0px 700px 0px' },
    );
    io.observe(el);
    return () => io.disconnect();
  }, [status, hasMore, loadingMore, page, filters, load]);

  const set = <K extends keyof Filters>(k: K, v: Filters[K]) => setFilters((f) => ({ ...f, [k]: v }));
  const isFiltered =
    filters.search !== '' || filters.sim !== 'all' || filters.category !== 'all' || filters.aircraft !== 'all' || !!filters.freeOnly;
  const reset = () => { setSearchInput(''); setFilters((f) => ({ ...DEFAULTS, sort: f.sort })); };

  const categoryOptions = useMemo(() => [
    { value: 'all' as const, label: t('filter.any') },
    ...(['livery', 'aircraftMod', 'aircraft', 'utility'] as Category[]).map((c) => ({ value: c, label: t(`category.${c}`) })),
  ], [t]);
  const sortOptions = useMemo(
    () => (['popular', 'newest', 'updated', 'downloads', 'rating', 'liked'] as SortKey[]).map((s) => ({ value: s, label: t(`sort.${s}`) })),
    [t],
  );

  return (
    <div className="content" ref={scrollRef}>
      {spotlight && (
        <section className="spotlight" aria-labelledby="spotlight-title">
          <div className="spotlight__fill" style={{ backgroundImage: cssUrl(spotlight.thumbnailUrl) }} aria-hidden />
          <div className="spotlight__art" style={{ backgroundImage: cssUrl(spotlight.thumbnailUrl) }} aria-hidden />
          <div className="spotlight__text">
            <p className="spotlight__kicker">{t('spotlight.label')}</p>
            <h1 id="spotlight-title" className="spotlight__title">{spotlight.title}</h1>
            <p className="spotlight__meta">
              <span>{spotlight.author}</span>
              <span className="spotlight__sims">{spotlight.sims.map((s) => <SimBadge key={s} sim={s} />)}</span>
              <span className="num">{fmtCompact(spotlight.downloads)} {t('card.downloads').toLowerCase()}</span>
            </p>
            <Button variant="primary" onClick={() => onOpen(spotlight)}>{t('spotlight.open')}</Button>
          </div>
        </section>
      )}

      <div className="filterbar">
        <div className="filterbar__row">
          <SearchField
            value={searchInput}
            onChange={setSearchInput}
            placeholder={t('catalog.search')}
            label={t('catalog.searchLabel')}
            clearLabel={t('catalog.clearSearch')}
          />
          <Segmented<SimFilter>
            label={t('filter.sim')}
            value={filters.sim}
            onChange={(v) => set('sim', v)}
            options={[
              { value: 'all', label: t('filter.simAll') },
              { value: 'MSFS2020', label: 'MSFS 2020' },
              { value: 'MSFS2024', label: 'MSFS 2024' },
            ]}
          />
          <Select label={t('filter.category')} value={filters.category} options={categoryOptions} onChange={(v) => set('category', v)} />
          <AircraftPicker value={filters.aircraft} items={aircraftList} onChange={(v) => set('aircraft', v)} />
          <button
            className={`toggle ${filters.freeOnly ? 'toggle--on' : ''}`} role="switch" aria-checked={!!filters.freeOnly}
            title={t('filter.freeHint')} onClick={() => set('freeOnly', !filters.freeOnly)}
          >
            <span className="toggle__dot" aria-hidden />{t('filter.free')}
          </button>
          <Select label={t('filter.sort')} value={filters.sort} options={sortOptions} onChange={(v) => set('sort', v)} />
        </div>
        <div className="filterbar__status" aria-live="polite">
          <span className="num">{status === 'ready' ? t('catalog.found', { count: total }) : ' '}</span>
          {isFiltered && (
            <button className="link-btn" onClick={reset}>
              <RotateCcw size={13} aria-hidden /> {t('filter.reset')}
            </button>
          )}
        </div>
      </div>

      <div className="catalog-body">
        {status === 'error' && (
          <ErrorState
            title={t('error.title')}
            text={t('error.text')}
            detail={error}
            action={<Button variant="primary" onClick={() => load(filters, 0)}>{t('error.retry')}</Button>}
          />
        )}

        {status === 'ready' && items.length === 0 && (
          <EmptyState
            title={t('empty.title')}
            text={t('empty.text')}
            action={isFiltered ? <Button onClick={reset}>{t('filter.reset')}</Button> : undefined}
          />
        )}

        {(status === 'loading' || items.length > 0) && (
          <div className="grid" aria-busy={status === 'loading' || loadingMore}>
            {status === 'loading'
              ? Array.from({ length: 12 }, (_, i) => <CardSkeleton key={i} />)
              : items.map((a) => <AddonCard key={a.id} addon={a} onOpen={onOpen} />)}
            {loadingMore && Array.from({ length: 4 }, (_, i) => <CardSkeleton key={`m${i}`} />)}
          </div>
        )}

        <div ref={sentinelRef} className="sentinel" />
        {status === 'ready' && items.length > 0 && !hasMore && (
          <p className="catalog-end">{t('catalog.end')}</p>
        )}
        {loadingMore && <p className="visually-hidden" role="status">{t('catalog.loadingMore')}</p>}
      </div>
    </div>
  );
}
