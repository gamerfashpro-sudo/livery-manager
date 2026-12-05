import { memo } from 'react';
import { Download, Heart, Star } from 'lucide-react';
import type { AddonCard as Addon } from '../bridge/types';
import { useI18n } from '../i18n';
import { useFavorites } from '../state/favorites';
import { useBackdrop } from './Backdrop';
import { AddonImage } from './AddonImage';
import { SimBadge } from './ui';

export const AddonCard = memo(function AddonCard({
  addon, onOpen,
}: { addon: Addon; onOpen: (a: Addon) => void }) {
  const { t, fmtCompact } = useI18n();
  const fav = useFavorites();
  const setBackdrop = useBackdrop();
  const isFav = fav.has(addon.id);

  return (
    <article
      className="card"
      onMouseEnter={() => setBackdrop(addon.thumbnailUrl)}
      onFocusCapture={() => setBackdrop(addon.thumbnailUrl)}
    >
      {/* Вся карточка — одна кнопка; «в избранное» — отдельная, поверх */}
      <button className="card__hit" onClick={() => onOpen(addon)} aria-label={addon.title} />
      <div className="card__media">
        <AddonImage src={addon.thumbnailUrl} alt="" />
        {(addon.isPremium || addon.isNew) && (
          <div className="card__flags">
            {addon.isPremium && <span className="flag flag--premium" title={t('card.premiumHint')}>{t('card.premium')}</span>}
            {addon.isNew && <span className="flag flag--new">{t('card.new')}</span>}
          </div>
        )}
      </div>
      <button
        className={`card__fav ${isFav ? 'is-on' : ''}`}
        aria-pressed={isFav}
        aria-label={isFav ? t('card.favRemove') : t('card.favAdd')}
        title={isFav ? t('card.favRemove') : t('card.favAdd')}
        onClick={() => fav.toggle(addon)}
      >
        <Heart size={17} fill={isFav ? 'currentColor' : 'none'} />
      </button>
      <div className="card__body">
        <h3 className="card__title">{addon.title}</h3>
        <p className="card__author">{addon.author}</p>
        <div className="card__meta">
          <div className="card__sims">
            {addon.sims.map((s) => <SimBadge key={s} sim={s} />)}
          </div>
          <dl className="card__stats num">
            <div title={t('card.downloads')}>
              <dt><Download size={13} aria-label={t('card.downloads')} /></dt>
              <dd>{fmtCompact(addon.downloads)}</dd>
            </div>
            <div title={addon.ratingCount > 0 ? `${t('card.rating')}: ${t('card.ratingCount', { count: addon.ratingCount })}` : t('card.rating')}>
              <dt><Star size={13} aria-label={t('card.rating')} /></dt>
              <dd>{addon.ratingCount > 0 ? addon.rating.toFixed(1) : '—'}</dd>
            </div>
          </dl>
        </div>
      </div>
    </article>
  );
});
