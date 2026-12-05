// Выбор файлов и симулятора перед скачиванием. Нужен, когда у аддона несколько файлов (2020, 2024, конфигурации).
import { useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import type { AddonFile, Sim } from '../bridge/types';
import { useI18n } from '../i18n';
import { classifyFile, defaultSelection } from '../lib/files';
import type { PickerRequest } from '../state/downloads';
import { Button } from './ui';

export function FilePicker({
  request, onConfirm, onCancel,
}: {
  request: PickerRequest;
  onConfirm: (fileIds: number[], sim: Sim) => void;
  onCancel: () => void;
}) {
  const { t, fmtBytes } = useI18n();
  const { card, files, sims } = request;
  const [sim, setSim] = useState<Sim>(request.sim);
  const [picked, setPicked] = useState<Set<number>>(() => new Set(defaultSelection(files, request.sim)));
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    ref.current?.querySelector<HTMLElement>('[data-autofocus]')?.focus();
    return () => opener?.focus?.();
  }, []);

  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.stopPropagation(); onCancel(); }
      else if (e.key === 'Tab') {
        const f = ref.current?.querySelectorAll<HTMLElement>('button:not([disabled]), input:not([disabled])');
        if (!f || f.length === 0) return;
        const first = f[0]; const last = f[f.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      }
    };
    window.addEventListener('keydown', h, true);
    return () => window.removeEventListener('keydown', h, true);
  }, [onCancel]);

  const chooseSim = (s: Sim) => {
    setSim(s);
    setPicked(new Set(defaultSelection(files, s))); // под другой симулятор — другой набор по умолчанию
  };
  const toggle = (id: number) => setPicked((p) => {
    const n = new Set(p);
    if (n.has(id)) n.delete(id); else n.add(id);
    return n;
  });

  const total = useMemo(() => files.filter((f) => picked.has(f.id)).reduce((a, f) => a + f.sizeBytes, 0), [files, picked]);
  const kindLabel = (f: AddonFile) => {
    const k = classifyFile(f);
    return k === 'config' ? t('pick.kind.config') : k === '2020' ? t('pick.kind.2020') : k === '2024' ? t('pick.kind.2024') : '';
  };

  return createPortal(
    <div className="modal" onMouseDown={(e) => { if (e.target === e.currentTarget) onCancel(); }}>
      <div className="modal__box modal__box--wide glass" role="dialog" aria-modal="true" aria-labelledby="pick-title" aria-describedby="pick-hint" ref={ref}>
        <h2 id="pick-title" className="modal__title">{t('pick.title')}</h2>
        <p className="modal__text"><strong>{card.title}</strong></p>

        {sims.length > 1 && (
          <fieldset className="pick__sims">
            <legend>{t('pick.target')}</legend>
            {sims.map((s) => (
              <label key={s} className={`pick__sim ${sim === s ? 'is-on' : ''}`}>
                <input type="radio" name="pick-sim" checked={sim === s} onChange={() => chooseSim(s)} />
                <span>{s === 'MSFS2024' ? 'MSFS 2024' : 'MSFS 2020'}</span>
              </label>
            ))}
          </fieldset>
        )}

        <ul className="pick__files">
          {files.map((f, i) => {
            const label = kindLabel(f);
            return (
              <li key={f.id}>
                <label className={`pick__file ${picked.has(f.id) ? 'is-on' : ''}`}>
                  <input type="checkbox" checked={picked.has(f.id)} onChange={() => toggle(f.id)} {...(i === 0 ? { 'data-autofocus': true } : {})} />
                  <span className="pick__text">
                    <strong>{f.title}</strong>
                    <span className="pick__name">{f.fileName}</span>
                  </span>
                  {label && <span className="tag">{label}</span>}
                  <span className="pick__size muted num">{fmtBytes(f.sizeBytes)}</span>
                </label>
              </li>
            );
          })}
        </ul>
        <p id="pick-hint" className="pick__hint muted">{t('pick.hint')}</p>

        <div className="modal__actions">
          <Button variant="glass" onClick={onCancel}>{t('pick.cancel')}</Button>
          <Button variant="primary" disabled={picked.size === 0} onClick={() => onConfirm(files.filter((f) => picked.has(f.id)).map((f) => f.id), sim)}>
            {t('pick.confirm', { size: fmtBytes(total) })}
          </Button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
