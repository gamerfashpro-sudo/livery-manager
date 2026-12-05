// Избранное хранит карточки целиком: экран «Избранное» рисуется без запросов к сайту.
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { request, send } from '../bridge/bridge';
import type { AddonCard } from '../bridge/types';

interface Favorites {
  cards: AddonCard[];            // новые сверху
  has: (id: string) => boolean;
  toggle: (card: AddonCard) => void;
}

const Ctx = createContext<Favorites | null>(null);

export function FavoritesProvider({ children }: { children: ReactNode }) {
  const [cards, setCards] = useState<AddonCard[]>([]);
  const ids = useMemo(() => new Set(cards.map((c) => c.id)), [cards]);

  useEffect(() => {
    request('favorites.list', undefined).then(setCards).catch(() => {});
  }, []);

  const toggle = useCallback((card: AddonCard) => {
    // send — вне функции-апдейтера: в StrictMode она вызывается дважды
    const favorite = !ids.has(card.id);
    send({ type: 'favorites.toggle', payload: { id: card.id, favorite, card } });
    setCards((prev) => (favorite ? [card, ...prev.filter((c) => c.id !== card.id)] : prev.filter((c) => c.id !== card.id)));
  }, [ids]);

  const has = useCallback((id: string) => ids.has(id), [ids]);
  const value = useMemo(() => ({ cards, has, toggle }), [cards, has, toggle]);

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useFavorites(): Favorites {
  const v = useContext(Ctx);
  if (!v) throw new Error('useFavorites вне FavoritesProvider');
  return v;
}
