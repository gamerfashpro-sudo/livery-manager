// Панель подробностей: выезжает поверх каталога, каталог под ней не размонтируется (прокрутка сохраняется).
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Download, ExternalLink, Heart, Star, X } from 'lucide-react';
import { Comments } from '../components/Comments';
import { request, send } from '../bridge/bridge';
import type { AddonCard, AddonDetails } from '../bridge/types';
import { useI18n } from '../i18n';
import { sanitizeHtml } from '../lib/sanitize';
import { useFavorites } from '../state/favorites';
import { useBackdrop } from '../components/Backdrop';
import { DownloadControl } from '../components/DownloadControl';
import { Gallery } from '../components/Gallery';
import { AddonImage } from '../components/AddonImage';
import { Button, ErrorState, IconButton, SimBadge } from '../components/ui';

const CLOSE_MS = 200;

// Разбивка оценок: полоса на каждую звезду, ширина — доля от всех оценок
function RatingBars({ ratings, label }: { ratings: AddonDetails['ratings']; label: string }) {
  const { fmtCompact } = useI18n();
  const total = Object.values(ratings).reduce((a, b) => a + b, 0);
  return (
    <ul className="bars" aria-label={label}>
      {([5, 4, 3, 2, 1] as const).map((n) => (
        <li key={n}>
          <span className="bars__n num">{n}<Star size={11} aria-hidden fill="currentColor" /></span>
          <span className="bars__track" aria-hidden><span style={{ width: total ? `${(ratings[n] / total) * 100}%` : 0 }} /></span>
          <span className="bars__v num muted">{fmtCompact(ratings[n])}</span>
        </li>
      ))}
    </ul>
  );
}

export function DetailsPanel({ card, onClose, onOpenOther }: { card: AddonCard; onClose: () => void; onOpenOther?: (c: AddonCard) => void }) {
  const { t, fmtCompact, fmtDate, fmtBytes } = useI18n();
  const premiumHint = card.isPremium ? t('card.premiumHint') : '';
  const fav = useFavorites();
  const setBackdrop = useBackdrop();

  const [details, setDetails] = useState<AddonDetails | null>(null);
  const [error, setError] = useState('');
  const [closing, setClosing] = useState(false);
  // Похожие грузятся после подробностей (нужен slug самолёта) и не мешают чтению: ошибка просто скрывает блок
  const [related, setRelated] = useState<AddonCard[]>([]);
  const panelRef = useRef<HTMLElement>(null);
  const reqId = useRef(0);

  const load = useCallback(() => {
    const my = ++reqId.current;
    setError('');
    setDetails(null);
    request('addon.details', { id: card.id, slug: card.slug })
      .then((d) => { if (my === reqId.current) setDetails(d); })
      .catch((e) => { if (my === reqId.current) setError(e instanceof Error ? e.message : String(e)); });
  }, [card.id]);

  useEffect(() => { load(); }, [load]);
  useEffect(() => {
    setRelated([]);
    if (!details?.aircraftSlug) return;
    let alive = true;
    request('addon.related', { id: card.id, aircraft: details.aircraftSlug, category: details.category })
      .then((r) => { if (alive) setRelated(r); })
      .catch(() => { /* блок необязательный */ });
    return () => { alive = false; };
  }, [details?.aircraftSlug, details?.category, card.id]);
  // Человек дочитывает описание — тем временем страница сайта уже открывается в фоне. Задержка: мимолётные открытия не прогреваем.
  useEffect(() => {
    if (card.isPremium) return;
    const timer = window.setTimeout(() => send({ type: 'download.warm', payload: { id: card.id } }), 1200);
    return () => window.clearTimeout(timer);
  }, [card.id, card.isPremium]);
  useEffect(() => { setBackdrop(card.thumbnailUrl); }, [card.thumbnailUrl, setBackdrop]);

  const close = useCallback(() => {
    setClosing(true);
    window.setTimeout(onClose, CLOSE_MS);
  }, [onClose]);

  // Фокус в панель при открытии и обратно на карточку при закрытии
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    panelRef.current?.querySelector<HTMLElement>('[data-autofocus]')?.focus();
    return () => opener?.focus?.();
  }, []);

  // Esc закрывает панель. Просмотр изображений перехватывает Esc раньше (capture) и закрывается сам
  useEffect(() => {
    const h = (e: KeyboardEvent) => { if (e.key === 'Escape') close(); };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, [close]);

  const html = useMemo(() => (details ? sanitizeHtml(details.descriptionHtml) : ''), [details]);

  // Ссылки из описания открываем во внешнем браузере, а не внутри окна приложения
  const onDescriptionClick = (e: React.MouseEvent) => {
    const a = (e.target as HTMLElement).closest('a');
    if (!a) return;
    e.preventDefault();
    const href = a.getAttribute('href');
    if (href) send({ type: 'link.open', payload: { url: href } });
  };

  const isFav = fav.has(card.id);
  const images = details?.images ?? [{ url: card.thumbnailUrl, thumbUrl: card.thumbnailUrl }];

  return (
    <div className={`overlay ${closing ? 'is-closing' : ''}`}>
      <div className="overlay__scrim" onMouseDown={close} aria-hidden />
      <aside
        className="panel glass" ref={panelRef} role="dialog" aria-modal="true" aria-labelledby="panel-title"
      >
        <header className="panel__head">
          <IconButton label={t('details.close')} onClick={close} data-autofocus><X size={20} /></IconButton>
        </header>

        <div className="panel__scroll">
          <Gallery key={images.length} title={card.title} images={images} />

          <div className="panel__intro">
            <div className="panel__sims">
              {card.sims.map((s) => <SimBadge key={s} sim={s} />)}
              {card.isPremium && <span className="tag tag--premium" title={premiumHint}>{t('card.premium')}</span>}
              {card.isNew && <span className="tag tag--new">{t('card.new')}</span>}
            </div>
            <h1 id="panel-title" className="panel__title">{card.title}</h1>
            <p className="panel__by">{card.author}{card.aircraft && <> <span aria-hidden>·</span> <span>{t('card.for', { aircraft: card.aircraft })}</span></>}</p>
          </div>

          <dl className="facts num">
            <div><dt><Download size={14} aria-hidden /> {t('card.downloads')}</dt><dd>{fmtCompact(card.downloads)}</dd></div>
            <div><dt><Heart size={14} aria-hidden /> {t('card.likes')}</dt><dd>{details ? fmtCompact(details.likeCount) : '—'}</dd></div>
            <div>
              <dt><Star size={14} aria-hidden /> {t('card.rating')}</dt>
              <dd>
                {card.ratingCount > 0 ? card.rating.toFixed(1) : '—'}
                {card.ratingCount > 0 && <small className="facts__sub muted">{t('card.ratingCount', { count: card.ratingCount })}</small>}
              </dd>
            </div>
            <div><dt>{t('details.size')}</dt><dd>{fmtBytes(card.sizeBytes)}</dd></div>
            <div><dt>{t('details.version')}</dt><dd>{card.version || '—'}</dd></div>
            <div><dt>{t('details.updated')}</dt><dd>{fmtDate(card.updatedAt)}</dd></div>
          </dl>

          {error ? (
            <ErrorState
              title={t('details.errorTitle')} text={t('details.errorText')} detail={error}
              action={<Button variant="primary" onClick={load}>{t('error.retry')}</Button>}
            />
          ) : !details ? (
            <div className="panel__loading" aria-busy role="status">
              <span className="visually-hidden">{t('details.loading')}</span>
              {[92, 100, 76, 88, 54].map((w, i) => (
                <div key={i} className="skeleton skeleton--line" style={{ width: `${w}%` }} />
              ))}
            </div>
          ) : (
            <>
              <section className="panel__section" aria-labelledby="desc-h">
                <h2 id="desc-h" className="panel__h">{t('details.description')}</h2>
                {/* html прошёл sanitizeHtml: белый список тегов, без атрибутов, кроме безопасного href */}
                <div className="prose" onClick={onDescriptionClick} dangerouslySetInnerHTML={{ __html: html }} />
              </section>

              {details.tags.length > 0 && (
                <section className="panel__section" aria-labelledby="tags-h">
                  <h2 id="tags-h" className="panel__h">{t('details.tags')}</h2>
                  <ul className="taglist">{details.tags.map((x) => <li key={x} className="tag">{x}</li>)}</ul>
                </section>
              )}

              {card.ratingCount > 0 && (
                <section className="panel__section" aria-labelledby="rate-h">
                  <h2 id="rate-h" className="panel__h">{t('details.ratings')}</h2>
                  <RatingBars ratings={details.ratings} label={t('details.ratings')} />
                </section>
              )}

              {details.versions.length > 0 && (
                <section className="panel__section" aria-labelledby="ver-h">
                  <h2 id="ver-h" className="panel__h">{t('details.versions')}</h2>
                  <ol className="versions">
                    {details.versions.map((v, i) => (
                      <li key={`${v.version}-${i}`}>
                        <details open={i === 0}>
                          <summary>
                            <strong className="num">{v.version}</strong>
                            <time className="muted num" dateTime={v.date}>{fmtDate(v.date)}</time>
                          </summary>
                          {/* Журнал изменений — обычный текст; переводы строк сохраняет CSS */}
                          <p className="versions__log">{v.changelog.trim() || t('details.noChangelog')}</p>
                        </details>
                      </li>
                    ))}
                  </ol>
                </section>
              )}

              {related.length > 0 && onOpenOther && (
                <section className="panel__section" aria-labelledby="rel-h" data-testid="related">
                  <h2 id="rel-h" className="panel__h">{t('details.related')}</h2>
                  <ul className="related">
                    {related.map((r) => (
                      <li key={r.id}>
                        <button className="related__item" onClick={() => onOpenOther(r)} title={r.title}>
                          <AddonImage src={r.thumbnailUrl} alt="" className="related__img" />
                          <span className="related__title">{r.title}</span>
                          <span className="related__meta muted">{r.author}</span>
                        </button>
                      </li>
                    ))}
                  </ul>
                </section>
              )}

              <Comments addonId={card.id} slug={card.slug} disabled={details.commentsDisabled} total={details.commentCount} />
            </>
          )}
        </div>

        {/* Действия закреплены внизу: кнопка и прогресс видны при любой прокрутке и высоте окна */}
        <footer className="panel__foot">
          {details?.downloadsDisabled
            ? <p className="panel__off muted" role="status">{t('details.downloadsOff')}</p>
            : <DownloadControl card={card} />}
          <div className="panel__secondary">
            <Button
              variant="glass"
              className={`btn--square ${isFav ? 'is-fav' : ''}`}
              aria-pressed={isFav}
              aria-label={isFav ? t('card.favRemove') : t('card.favAdd')}
              title={isFav ? t('card.favRemove') : t('card.favAdd')}
              icon={<Heart size={19} fill={isFav ? 'currentColor' : 'none'} />}
              onClick={() => fav.toggle(card)}
            />
            <Button
              variant="glass"
              icon={<ExternalLink size={17} />}
              disabled={!details}
              onClick={() => details && send({ type: 'link.open', payload: { url: details.sourceUrl } })}
            >
              {t('details.openSite')}
            </Button>
          </div>
        </footer>
      </aside>
    </div>
  );
}
