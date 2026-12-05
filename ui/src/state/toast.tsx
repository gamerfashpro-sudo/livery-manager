// Тосты: «установлено», «ошибка». Показываются сверху по центру, чтобы не закрывать кнопки панели внизу.
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { AlertCircle, CheckCircle2, X } from 'lucide-react';
import { useI18n } from '../i18n';

export interface ToastInput {
  kind: 'success' | 'error';
  title: string;
  text?: string;
  action?: { label: string; onClick: () => void };
}
interface ToastItem extends ToastInput { key: number }

const MAX = 4;
const LIFETIME = { success: 5000, error: 9000 } as const;

const Ctx = createContext<((t: ToastInput) => void) | null>(null);

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<ToastItem[]>([]);
  const counter = useRef(0);

  const push = useCallback((t: ToastInput) => {
    const key = ++counter.current;
    setItems((prev) => [...prev, { ...t, key }].slice(-MAX));
  }, []);
  const dismiss = useCallback((key: number) => setItems((prev) => prev.filter((i) => i.key !== key)), []);
  const value = useMemo(() => push, [push]);

  return (
    <Ctx.Provider value={value}>
      {children}
      <div className="toasts">
        {items.map((i) => <Toast key={i.key} item={i} onDismiss={() => dismiss(i.key)} />)}
      </div>
    </Ctx.Provider>
  );
}

function Toast({ item, onDismiss }: { item: ToastItem; onDismiss: () => void }) {
  const { t } = useI18n();
  const [paused, setPaused] = useState(false);

  // Пока на тост наведена мышь или в нём фокус, таймер стоит: успеть нажать «Повторить»
  useEffect(() => {
    if (paused) return;
    const id = window.setTimeout(onDismiss, LIFETIME[item.kind]);
    return () => window.clearTimeout(id);
  }, [paused, item.kind, onDismiss]);

  const Icon = item.kind === 'success' ? CheckCircle2 : AlertCircle;
  return (
    <div
      className={`toast toast--${item.kind} glass`}
      role={item.kind === 'error' ? 'alert' : 'status'}
      onMouseEnter={() => setPaused(true)}
      onMouseLeave={() => setPaused(false)}
      onFocus={() => setPaused(true)}
      onBlur={() => setPaused(false)}
    >
      <Icon size={20} className="toast__icon" aria-hidden />
      <div className="toast__body">
        <strong>{item.title}</strong>
        {item.text && <p>{item.text}</p>}
        {item.action && (
          <button className="toast__action" onClick={() => { item.action?.onClick(); onDismiss(); }}>
            {item.action.label}
          </button>
        )}
      </div>
      <button className="toast__close" aria-label={t('toast.close')} title={t('toast.close')} onClick={onDismiss}>
        <X size={16} />
      </button>
    </div>
  );
}

export function useToast(): (t: ToastInput) => void {
  const v = useContext(Ctx);
  if (!v) throw new Error('useToast вне ToastProvider');
  return v;
}
