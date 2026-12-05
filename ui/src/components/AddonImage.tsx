// Сетевая картинка: пока грузится — скелетон, потом плавное появление; если не загрузилась — заглушка.
import { useEffect, useRef, useState } from 'react';
import { ImageOff } from 'lucide-react';
import { useI18n } from '../i18n';

type Status = 'loading' | 'ok' | 'error';

export function AddonImage({
  src, alt, fit = 'cover', eager = false, className = '',
}: { src: string; alt: string; fit?: 'cover' | 'contain'; eager?: boolean; className?: string }) {
  const { t } = useI18n();
  const [status, setStatus] = useState<Status>('loading');
  const ref = useRef<HTMLImageElement>(null);

  // Новый адрес — новая загрузка. Картинка из кэша могла загрузиться до подписки на onLoad
  useEffect(() => {
    setStatus('loading');
    const img = ref.current;
    if (img?.complete && img.naturalWidth > 0) setStatus('ok');
  }, [src]);

  return (
    <span className={`img img--${status} ${className}`} style={{ ['--fit' as string]: fit }}>
      {status === 'error' ? (
        <span className="img__fail" role="img" aria-label={`${alt}. ${t('image.failed')}`} title={t('image.failed')}>
          <ImageOff size={22} aria-hidden />
        </span>
      ) : (
        <img
          ref={ref}
          src={src}
          alt={alt}
          loading={eager ? 'eager' : 'lazy'}
          decoding="async"
          draggable={false}
          // CDN может отклонять запросы по Referer приложения; адрес приложения сайту знать незачем
          referrerPolicy="no-referrer"
          onLoad={() => setStatus('ok')}
          onError={() => setStatus('error')}
        />
      )}
    </span>
  );
}
