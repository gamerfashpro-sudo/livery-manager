// Комментарии аддона: грузятся отдельно от описания, по 20 штук, с кнопкой «Показать ещё».
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Bug, Heart, MessageSquare, Star } from 'lucide-react';
import { request } from '../bridge/bridge';
import type { Comment, CommentsPage } from '../bridge/types';
import { useI18n } from '../i18n';
import { buildThreads } from '../lib/comments';
import { Button } from './ui';

function Stars({ value, label }: { value: number; label: string }) {
  return (
    <span className="stars" role="img" aria-label={label}>
      {[1, 2, 3, 4, 5].map((n) => (
        <Star key={n} size={13} fill={n <= value ? 'currentColor' : 'none'} className={n <= value ? 'on' : ''} />
      ))}
    </span>
  );
}

function Item({ c, reply }: { c: Comment; reply?: boolean }) {
  const { t, fmtDate } = useI18n();
  return (
    <div className={`comment ${reply ? 'comment--reply' : ''}`}>
      <div className="comment__avatar" aria-hidden>{c.author.charAt(0).toUpperCase()}</div>
      <div className="comment__body">
        <div className="comment__head">
          <strong>{c.author}</strong>
          {c.rating !== null && <Stars value={c.rating} label={t('details.rated', { rating: c.rating })} />}
          {c.kind === 'bug' && <span className="tag tag--bug"><Bug size={11} aria-hidden /> {t('comments.kind.bug')}</span>}
          {c.kind === 'feedback' && <span className="tag">{t('comments.kind.feedback')}</span>}
          <time className="muted num" dateTime={c.date}>{fmtDate(c.date)}</time>
        </div>
        {/* Текст комментария — обычный текст: React экранирует его сам, переводы строк сохраняет CSS */}
        <p className="comment__text">{c.text}</p>
        {c.likes > 0 && (
          <span className="comment__likes muted num" title={t('comments.likes', { count: c.likes })}>
            <Heart size={12} aria-hidden /> {c.likes}
          </span>
        )}
      </div>
    </div>
  );
}

export function Comments({ addonId, slug, disabled, total }: { addonId: string; slug: string; disabled: boolean; total: number }) {
  const { t } = useI18n();
  const [items, setItems] = useState<Comment[]>([]);
  const [meta, setMeta] = useState<Pick<CommentsPage, 'page' | 'totalPages' | 'total' | 'summary'> | null>(null);
  const [loading, setLoading] = useState(!disabled);
  const [error, setError] = useState('');
  const reqId = useRef(0);

  const load = useCallback((page: number) => {
    const my = ++reqId.current;
    setLoading(true);
    setError('');
    request('addon.comments', { id: addonId, slug, page })
      .then((r) => {
        if (my !== reqId.current) return;
        setItems((prev) => {
          const known = new Set(prev.map((c) => c.id));
          return [...prev, ...r.items.filter((c) => !known.has(c.id))]; // новые комментарии могли сдвинуть страницы
        });
        setMeta((m) => ({ page: r.page, totalPages: r.totalPages, total: r.total, summary: r.summary ?? m?.summary ?? null }));
      })
      .catch((e) => { if (my === reqId.current) setError(e instanceof Error ? e.message : String(e)); })
      .finally(() => { if (my === reqId.current) setLoading(false); });
  }, [addonId, slug]);

  useEffect(() => {
    setItems([]); setMeta(null);
    if (disabled) { setLoading(false); return; }
    load(0);
    return () => { reqId.current++; };
  }, [addonId, disabled, load]);

  const threads = useMemo(() => buildThreads(items), [items]);
  const shownTotal = meta?.total ?? total;
  const hasMore = !!meta && meta.page + 1 < meta.totalPages;

  return (
    <section className="panel__section" aria-labelledby="comments-h">
      <h2 id="comments-h" className="panel__h">
        <MessageSquare size={18} aria-hidden /> {t('comments.title')}
        {!disabled && <span className="panel__count muted num">{shownTotal}</span>}
      </h2>

      {disabled ? (
        <p className="muted">{t('comments.disabled')}</p>
      ) : (
        <>
          {meta?.summary && (
            <aside className="summary" aria-label={t('comments.summary')}>
              <strong>{t('comments.summary')}</strong>
              <p lang={meta.summary.lang}>{meta.summary.text}</p>
              <small className="muted">{t('comments.summaryNote')}</small>
            </aside>
          )}

          {threads.length > 0 && (
            <ul className="comments">
              {threads.map((th) => (
                <li key={th.root.id} className="thread">
                  <Item c={th.root} />
                  {th.replies.length > 0 && (
                    <div className="thread__replies" role="group" aria-label={t('comments.replies', { count: th.replies.length })}>
                      {th.replies.map((r) => <Item key={r.id} c={r} reply />)}
                    </div>
                  )}
                </li>
              ))}
            </ul>
          )}

          {!loading && !error && items.length === 0 && <p className="muted">{t('comments.empty')}</p>}

          {loading && (
            <div className="comments__loading" role="status" aria-busy>
              <span className="visually-hidden">{t('comments.loading')}</span>
              {[88, 64, 78].map((w, i) => <div key={i} className="skeleton skeleton--line" style={{ width: `${w}%` }} />)}
            </div>
          )}

          {error && (
            <div className="comments__error" role="alert">
              <p>{t('comments.error')}</p>
              <p className="muted comments__detail">{error}</p>
              <Button onClick={() => load(meta ? meta.page + 1 : 0)}>{t('comments.retry')}</Button>
            </div>
          )}

          {hasMore && !loading && !error && (
            <Button className="comments__more" onClick={() => load(meta!.page + 1)}>{t('comments.more')}</Button>
          )}
        </>
      )}
    </section>
  );
}
