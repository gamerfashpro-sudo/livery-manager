// Избранное: сетка тех же карточек, что и в каталоге, с поиском по сохранённому.
import { useMemo, useState } from 'react';
import { Heart, SearchX } from 'lucide-react';
import type { AddonCard as Addon } from '../bridge/types';
import { useI18n } from '../i18n';
import { useFavorites } from '../state/favorites';
import { AddonCard } from '../components/AddonCard';
import { Button, EmptyState, SearchField } from '../components/ui';

export function Favorites({ onOpen, onGoCatalog }: { onOpen: (a: Addon) => void; onGoCatalog: () => void }) {
  const { t } = useI18n();
  const { cards } = useFavorites();
  const [query, setQuery] = useState('');

  const shown = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return cards;
    return cards.filter((c) => `${c.title} ${c.author} ${c.aircraft}`.toLowerCase().includes(q));
  }, [cards, query]);

  return (
    <div className="content">
      <header className="page-head">
        <div>
          <h1 className="page-title">{t('fav.title')}</h1>
          {cards.length > 0 && <p className="page-sub num">{t('fav.count', { count: cards.length })}</p>}
        </div>
        {cards.length > 0 && (
          <SearchField
            value={query} onChange={setQuery} placeholder={t('fav.search')}
            label={t('catalog.searchLabel')} clearLabel={t('catalog.clearSearch')}
          />
        )}
      </header>

      {cards.length === 0 ? (
        <div className="screen--center page-empty">
          <EmptyState
            icon={<Heart size={26} />} title={t('fav.emptyTitle')} text={t('fav.emptyText')}
            action={<Button variant="primary" onClick={onGoCatalog}>{t('soon.toCatalog')}</Button>}
          />
        </div>
      ) : shown.length === 0 ? (
        <div className="screen--center page-empty">
          <EmptyState
            icon={<SearchX size={26} />} title={t('empty.title')} text={t('empty.text')}
            action={<Button onClick={() => setQuery('')}>{t('catalog.clearSearch')}</Button>}
          />
        </div>
      ) : (
        <div className="grid">
          {shown.map((a) => <AddonCard key={a.id} addon={a} onOpen={onOpen} />)}
        </div>
      )}
    </div>
  );
}
