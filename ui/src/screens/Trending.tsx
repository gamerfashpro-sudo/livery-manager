// «Тренды»: то, что чаще всего скачивают за выбранный период. Данные и порядок — как в разделе трендов на flightsim.to,
// приложение ничего не пересчитывает и не пересортировывает.
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { request } from '../bridge/bridge';
import type { AddonCard as Addon, Category } from '../bridge/types';
import { useI18n } from '../i18n';
import { AddonCard } from '../components/AddonCard';
import { Select } from '../components/Select';
import { Button, CardSkeleton, EmptyState, ErrorState, Segmented } from '../components/ui';

const PAGE_SIZE = 24;
type Days = '1' | '7' | '30';
type Cat = Category | 'all';
type Status = 'loading' | 'ready' | 'error';

export function Trending({ onOpen }: { onOpen: (a: Addon) => void }) {
  const { t } = useI18n();
  const [days, setDays] = useState<Days>('7');
  const [category, setCategory] = useState<Cat>('all');
  const [items, setItems] = useState<Addon[]>([]);
  const [page, setPage] = useState(0);
  const [hasMore, setHasMore] = useState(false);
  const [status, setStatus] = useState<Status>('loading');
  const [error, setError] = useState('');
  const [loadingMore, setLoadingMore] = useState(false);
  const scrollRef = useRef<HTMLDivElement>(null);
  const sentinelRef = useRef<HTMLDivElement>(null);
  const reqId = useRef(0);

  const load = useCallback(async (d: Days, c: Cat, p: number) => {
    const my = ++reqId.current;
    if (p === 0) { setStatus('loading'); setItems([]); } else setLoadingMore(true);
    try {
      const res = await request('catalog.trending', { days: Number(d), category: c, page: p, pageSize: PAGE_SIZE });
      if (my !== reqId.current) return; // пришёл устаревший ответ
      // Сайт может повторить карточку на стыке страниц: дубли по id не показываем
      setItems((prev) => {
        const base = p === 0 ? [] : prev;
        const seen = new Set(base.map((a) => a.id));
        return [...base, ...res.items.filter((a) => !seen.has(a.id))];
      });
      setHasMore(res.hasMore && res.items.length > 0);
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

  useEffect(() => { load(days, category, 0); }, [days, category, load]);

  useEffect(() => {
    const el = sentinelRef.current;
    if (!el || status !== 'ready' || !hasMore) return;
    const io = new IntersectionObserver(
      ([entry]) => { if (entry.isIntersecting && !loadingMore) load(days, category, page + 1); },
      { root: scrollRef.current, rootMargin: '0px 0px 700px 0px' },
    );
    io.observe(el);
    return () => io.disconnect();
  }, [status, hasMore, loadingMore, page, days, category, load]);

  const categoryOptions = useMemo(() => [
    { value: 'all' as Cat, label: t('filter.any') },
    ...(['livery', 'aircraftMod', 'aircraft', 'utility'] as Category[]).map((c) => ({ value: c as Cat, label: t(`category.${c}`) })),
  ], [t]);

  return (
    <div className="content" ref={scrollRef}>
      <header className="page-head">
        <div>
          <h1 className="page-title">{t('trending.title')}</h1>
          <p className="page-sub">{t('trending.sub')}</p>
        </div>
        <div className="page-tools">
          <Segmented<Days>
            label={t('trending.period')} value={days} onChange={setDays}
            options={[
              { value: '1', label: t('trending.d1') },
              { value: '7', label: t('trending.d7') },
              { value: '30', label: t('trending.d30') },
            ]}
          />
          <Select label={t('filter.category')} value={category} options={categoryOptions} onChange={setCategory} />
        </div>
      </header>

      <div className="catalog-body">
        {status === 'error' && (
          <ErrorState
            title={t('trending.errorTitle')} text={t('error.text')} detail={error}
            action={<Button variant="primary" onClick={() => load(days, category, 0)}>{t('error.retry')}</Button>}
          />
        )}
        {status === 'ready' && items.length === 0 && <EmptyState title={t('empty.title')} text={t('trending.empty')} />}

        {(status === 'loading' || items.length > 0) && (
          <div className="grid" aria-busy={status === 'loading' || loadingMore}>
            {status === 'loading'
              ? Array.from({ length: 12 }, (_, i) => <CardSkeleton key={i} />)
              : items.map((a, i) => (
                <div key={a.id} className="ranked">
                  <span className="ranked__n num" aria-label={t('trending.rank', { n: i + 1 })}>{i + 1}</span>
                  <AddonCard addon={a} onOpen={onOpen} />
                </div>
              ))}
            {loadingMore && Array.from({ length: 4 }, (_, i) => <CardSkeleton key={`m${i}`} />)}
          </div>
        )}
        <div ref={sentinelRef} className="sentinel" />
        {status === 'ready' && items.length > 0 && !hasMore && <p className="catalog-end">{t('catalog.end')}</p>}
        {loadingMore && <p className="visually-hidden" role="status">{t('catalog.loadingMore')}</p>}
      </div>
    </div>
  );
}
