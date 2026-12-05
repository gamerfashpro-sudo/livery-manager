// Галерея аддона: изображение показывается целиком (без обрезки) при любых пропорциях,
// миниатюры, полноэкранный просмотр с листанием стрелками.
import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { ChevronLeft, ChevronRight, Expand, ImageOff, Loader2, X } from 'lucide-react';
import type { GalleryImage } from '../bridge/types';
import { useI18n } from '../i18n';
import { cssUrl } from '../lib/img';
import { AddonImage } from './AddonImage';
import { IconButton } from './ui';

interface Props {
  title: string;
  images: GalleryImage[];
}

export function Gallery({ title, images }: Props) {
  const { t } = useI18n();
  const [index, setIndex] = useState(0);
  const [viewer, setViewer] = useState(false);
  const total = images.length;
  const safe = Math.min(index, Math.max(0, total - 1));
  const current = images[safe];

  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowRight') { e.preventDefault(); setIndex((i) => (i + 1) % total); }
    else if (e.key === 'ArrowLeft') { e.preventDefault(); setIndex((i) => (i - 1 + total) % total); }
  };

  return (
    <section className="gallery" aria-label={t('details.gallery')} onKeyDown={onKey}>
      <button className="gallery__main" onClick={() => setViewer(true)} aria-label={t('details.openImage')}>
        {/* Размытая копия закрывает свободные поля, если пропорции картинки не 16:9 */}
        <span className="gallery__fill" style={{ backgroundImage: cssUrl(current.thumbUrl) }} aria-hidden />
        <AddonImage
          key={current.url}
          src={current.url}
          fit="contain"
          eager
          alt={`${title}. ${t('details.imageOf', { n: safe + 1, total })}`}
        />
        <span className="gallery__expand" aria-hidden><Expand size={18} /></span>
      </button>

      {total > 1 && (
        <ul className="gallery__thumbs">
          {images.map((img, i) => (
            <li key={img.url}>
              <button
                className="gallery__thumb"
                aria-current={i === safe}
                aria-label={t('details.showImage', { n: i + 1 })}
                onClick={() => setIndex(i)}
              >
                <AddonImage src={img.thumbUrl} alt="" />
              </button>
            </li>
          ))}
        </ul>
      )}

      {viewer && (
        <Lightbox images={images} title={title} index={safe} onIndex={setIndex} onClose={() => setViewer(false)} />
      )}
    </section>
  );
}

function Lightbox({
  images, title, index, onIndex, onClose,
}: { images: GalleryImage[]; title: string; index: number; onIndex: (i: number) => void; onClose: () => void }) {
  const { t } = useI18n();
  const ref = useRef<HTMLDivElement>(null);
  const total = images.length;
  const [status, setStatus] = useState<'loading' | 'ok' | 'error'>('loading');
  const src = images[index].url;

  // Новое изображение — снова «загружается» (полный размер может быть тяжёлым)
  useEffect(() => { setStatus('loading'); }, [src]);

  // Фокус внутрь при открытии, возврат на кнопку-источник при закрытии
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    ref.current?.querySelector<HTMLElement>('button')?.focus();
    return () => opener?.focus?.();
  }, []);

  // Захватывающий слушатель: Esc закрывает только просмотр, а не панель под ним
  useEffect(() => {
    const go = (d: number) => onIndex((index + d + total) % total);
    const h = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.stopPropagation(); onClose(); }
      else if (e.key === 'ArrowRight') { e.preventDefault(); e.stopPropagation(); go(1); }
      else if (e.key === 'ArrowLeft') { e.preventDefault(); e.stopPropagation(); go(-1); }
      else if (e.key === 'Home') { e.preventDefault(); onIndex(0); }
      else if (e.key === 'End') { e.preventDefault(); onIndex(total - 1); }
      else if (e.key === 'Tab') {
        // Фокус не выходит за пределы просмотра
        const f = ref.current?.querySelectorAll<HTMLElement>('button:not([disabled])');
        if (!f || f.length === 0) return;
        const first = f[0]; const last = f[f.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      }
    };
    window.addEventListener('keydown', h, true);
    return () => window.removeEventListener('keydown', h, true);
  }, [index, total, onIndex, onClose]);

  // Портал: у панели есть backdrop-filter, из-за него position: fixed считался бы от панели
  return createPortal(
    <div
      className="lightbox" role="dialog" aria-modal="true" aria-label={t('lightbox.label')} ref={ref}
      onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}
    >
      <div className="lightbox__bar">
        <span className="lightbox__count num" aria-live="polite">{index + 1} / {total}</span>
        <IconButton label={t('lightbox.close')} onClick={onClose}><X size={22} /></IconButton>
      </div>

      {status === 'loading' && <Loader2 className="lightbox__state spin" size={34} aria-hidden />}
      {status === 'error' && (
        <p className="lightbox__state lightbox__fail" role="alert"><ImageOff size={26} aria-hidden /> {t('image.failed')}</p>
      )}
      <img
        key={src}
        className={`lightbox__img ${status === 'ok' ? 'is-ok' : ''}`}
        src={src}
        draggable={false}
        referrerPolicy="no-referrer"
        alt={`${title}. ${t('details.imageOf', { n: index + 1, total })}`}
        onLoad={() => setStatus('ok')}
        onError={() => setStatus('error')}
      />

      {total > 1 && (
        <>
          <button className="lightbox__nav lightbox__nav--prev" aria-label={t('lightbox.prev')} onClick={() => onIndex((index - 1 + total) % total)}>
            <ChevronLeft size={28} />
          </button>
          <button className="lightbox__nav lightbox__nav--next" aria-label={t('lightbox.next')} onClick={() => onIndex((index + 1) % total)}>
            <ChevronRight size={28} />
          </button>
        </>
      )}
    </div>,
    document.body,
  );
}
