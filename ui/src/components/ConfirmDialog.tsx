// Модальное подтверждение опасного действия. Фокус сначала на «Отмена», Esc отменяет, Tab не выходит наружу.
import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';
import { Button } from './ui';

interface Props {
  title: string;
  text: string;
  confirmLabel: string;
  cancelLabel: string;
  tone?: 'danger' | 'primary';
  onConfirm: () => void;
  onCancel: () => void;
}

export function ConfirmDialog({ title, text, confirmLabel, cancelLabel, tone = 'danger', onConfirm, onCancel }: Props) {
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    ref.current?.querySelector<HTMLElement>('[data-autofocus]')?.focus();
    return () => opener?.focus?.();
  }, []);

  useEffect(() => {
    // Capture: Esc закрывает только диалог, а не панель или экран под ним
    const h = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.stopPropagation(); onCancel(); }
      else if (e.key === 'Tab') {
        const f = ref.current?.querySelectorAll<HTMLElement>('button:not([disabled])');
        if (!f || f.length === 0) return;
        const first = f[0]; const last = f[f.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      }
    };
    window.addEventListener('keydown', h, true);
    return () => window.removeEventListener('keydown', h, true);
  }, [onCancel]);

  return createPortal(
    <div className="modal" onMouseDown={(e) => { if (e.target === e.currentTarget) onCancel(); }}>
      <div className="modal__box glass" role="alertdialog" aria-modal="true" aria-labelledby="confirm-title" aria-describedby="confirm-text" ref={ref}>
        <h2 id="confirm-title" className="modal__title">{title}</h2>
        <p id="confirm-text" className="modal__text">{text}</p>
        <div className="modal__actions">
          <Button variant="glass" onClick={onCancel} data-autofocus>{cancelLabel}</Button>
          <Button variant={tone} onClick={onConfirm}>{confirmLabel}</Button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
