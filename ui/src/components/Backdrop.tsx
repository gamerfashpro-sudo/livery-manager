// Фон окна: размытая фотография выбранного аддона, плавная смена через два слоя.
import { cssUrl } from '../lib/img';
import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from 'react';

const Ctx = createContext<(url: string | null) => void>(() => {});
export const useBackdrop = () => useContext(Ctx);

export function BackdropProvider({ children }: { children: ReactNode }) {
  const [layers, setLayers] = useState<{ a: string | null; b: string | null; top: 'a' | 'b' }>({
    a: null, b: null, top: 'a',
  });
  const timer = useRef<number>();
  const currentRef = useRef<string | null>(null);

  // Небольшая задержка: фон не мигает, пока курсор пробегает по сетке
  const set = useCallback((url: string | null) => {
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => {
      if (!url || url === currentRef.current) return;
      currentRef.current = url;
      setLayers((l) => (l.top === 'a' ? { ...l, b: url, top: 'b' } : { ...l, a: url, top: 'a' }));
    }, 220);
  }, []);

  useEffect(() => () => window.clearTimeout(timer.current), []);

  return (
    <Ctx.Provider value={set}>
      <div className="backdrop" aria-hidden>
        {(['a', 'b'] as const).map((k) => (
          <div
            key={k}
            className={`backdrop__layer ${layers.top === k ? 'is-top' : ''}`}
            style={layers[k] ? { backgroundImage: cssUrl(layers[k]!) } : undefined}
          />
        ))}
        <div className="backdrop__veil" />
      </div>
      {children}
    </Ctx.Provider>
  );
}
