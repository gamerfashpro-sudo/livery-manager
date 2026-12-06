// Выбор самолёта: панель с поиском, группами по производителям, популярными и недавними.
// Поле поиска держит фокус; ↑ ↓ ходят по списку, Enter выбирает, Esc закрывает.
import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Check, ChevronDown, Clock, Flame, Search, X } from 'lucide-react';
import { useI18n } from '../i18n';
import { group, loadRecent, matches, popular, pushRecent, type AircraftItem } from '../lib/aircraft';

export function AircraftPicker({ value, items, onChange }: {
  value: string;                     // 'all' или значение из items
  items: AircraftItem[];
  onChange: (v: string) => void;
}) {
  const { t, fmtCompact } = useI18n();
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [active, setActive] = useState(-1);
  const [recent, setRecent] = useState<string[]>(loadRecent);
  const [shift, setShift] = useState(0);
  const [maxH, setMaxH] = useState(560);
  const rootRef = useRef<HTMLDivElement>(null);
  const popRef = useRef<HTMLDivElement>(null);
  const btnRef = useRef<HTMLButtonElement>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const id = useId();

  const byValue = useMemo(() => new Map(items.map((i) => [i.value, i])), [items]);
  const current = value === 'all' ? undefined : byValue.get(value);
  const searching = query.trim() !== '';
  const filtered = useMemo(() => (searching ? items.filter((i) => matches(i.label, query)) : items), [items, query, searching]);
  const groups = useMemo(() => group(filtered, searching ? 1 : 2), [filtered, searching]);
  const flat = useMemo(() => groups.flatMap((g) => g.items), [groups]);
  const top = useMemo(() => popular(items), [items]);
  const recentItems = useMemo(() => recent.map((v) => byValue.get(v)).filter((x): x is AircraftItem => !!x && x.value !== value), [recent, byValue, value]);

  useEffect(() => {
    if (!open) { setQuery(''); setActive(-1); return; }
    const onDown = (e: MouseEvent) => { if (!rootRef.current?.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [open]);

  // Панель шире кнопки: если вылезает за правый край окна, сдвигаем влево
  useLayoutEffect(() => {
    if (!open) { setShift(0); return; }
    const r = popRef.current?.getBoundingClientRect();
    if (r) setShift(Math.min(0, window.innerWidth - 16 - r.right));
    // Высота по свободному месту под кнопкой: панель не должна уходить за нижний край окна
    const b = btnRef.current?.getBoundingClientRect();
    if (b) setMaxH(Math.max(280, Math.min(560, window.innerHeight - b.bottom - 22)));
  }, [open, items.length]);

  useEffect(() => { setActive(searching && flat.length > 0 ? 0 : -1); }, [query]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (open && active >= 0) bodyRef.current?.querySelector(`[data-i="${active}"]`)?.scrollIntoView({ block: 'nearest' });
  }, [active, open]);

  const choose = (v: string) => {
    onChange(v);
    if (v !== 'all') setRecent(pushRecent(v));
    setOpen(false);
    btnRef.current?.focus();
  };

  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); setActive((a) => Math.min(flat.length - 1, a + 1)); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((a) => Math.max(0, a - 1)); }
    else if (e.key === 'Enter') { e.preventDefault(); if (flat[active]) choose(flat[active].value); }
    else if (e.key === 'Escape') { e.preventDefault(); setOpen(false); btnRef.current?.focus(); }
  };

  const chip = (it: AircraftItem, icon: React.ReactNode) => (
    <button key={it.value} className={`apick__chip ${it.value === value ? 'is-on' : ''}`} onClick={() => choose(it.value)}>
      {icon}<span>{it.label}</span>{!!it.count && <small className="num">{fmtCompact(it.count)}</small>}
    </button>
  );

  let n = -1;
  return (
    <div className="apick" ref={rootRef}>
      <div className={`apick__wrap ${current ? 'apick__wrap--set' : ''}`}>
        <button
          ref={btnRef} className="select__btn apick__btn" aria-haspopup="dialog" aria-expanded={open} aria-controls={id}
          onClick={() => setOpen((o) => !o)}
        >
          <span className="select__label">{t('filter.aircraft')}</span>
          <span className="select__value apick__value">{current ? current.label : t('filter.anyAircraft')}</span>
          <ChevronDown size={15} className="select__chev" aria-hidden />
        </button>
        {current && (
          <button className="apick__clear" aria-label={t('filter.aircraftClear')} title={t('filter.aircraftClear')} onClick={() => onChange('all')}>
            <X size={14} aria-hidden />
          </button>
        )}
      </div>

      {open && (
        <div ref={popRef} id={id} className="apick__pop" role="dialog" aria-label={t('filter.aircraft')} style={{ left: shift, maxHeight: maxH }} onKeyDown={onKey}>
          <div className="apick__searchrow">
            <Search size={16} aria-hidden />
            <input
              ref={searchRef} autoFocus className="apick__search" type="search" value={query} onChange={(e) => setQuery(e.target.value)}
              placeholder={t('filter.aircraftSearch')} aria-label={t('filter.aircraftSearch')} autoComplete="off" spellCheck={false}
              role="combobox" aria-expanded aria-controls={`${id}-list`} aria-activedescendant={active >= 0 ? `${id}-o${active}` : undefined}
            />
            <span className="apick__count num" aria-live="polite">{t('filter.aircraftCount', { count: filtered.length })}</span>
          </div>

          <div className="apick__body" ref={bodyRef}>
            {!searching && (recentItems.length > 0 || top.length > 0) && (
              <div className="apick__quick">
                {recentItems.length > 0 && (
                  <div className="apick__quickrow"><span className="apick__qlabel">{t('filter.recent')}</span>{recentItems.map((i) => chip(i, <Clock size={12} aria-hidden />))}</div>
                )}
                {top.length > 0 && (
                  <div className="apick__quickrow"><span className="apick__qlabel">{t('filter.popular')}</span>{top.map((i) => chip(i, <Flame size={12} aria-hidden />))}</div>
                )}
              </div>
            )}

            <div id={`${id}-list`} role="listbox" aria-label={t('filter.aircraft')}>
              {flat.length === 0 && <p className="apick__empty">{t('filter.noMatch')}</p>}
              <div className="apick__groups">
                {groups.map((g) => (
                  <section key={g.key || 'other'} className="apick__group" role="group" aria-label={g.other ? t('filter.otherAircraft') : g.title}>
                    <h3 className="apick__gh">{g.other ? t('filter.otherAircraft') : g.title}<span className="num">{g.items.length}</span></h3>
                    {g.items.map((it) => {
                      n += 1; const i = n;
                      return (
                        <div
                          key={it.value} id={`${id}-o${i}`} data-i={i} role="option" aria-selected={it.value === value}
                          className={`apick__opt ${i === active ? 'is-active' : ''}`}
                          onMouseEnter={() => setActive(i)} onClick={() => choose(it.value)}
                        >
                          <span className="apick__name">{it.label}</span>
                          {!!it.count && <small className="num">{fmtCompact(it.count)}</small>}
                          {it.value === value && <Check size={14} aria-hidden />}
                        </div>
                      );
                    })}
                  </section>
                ))}
              </div>
            </div>
          </div>

          <div className="apick__foot">
            <button className="link-btn" disabled={value === 'all'} onClick={() => choose('all')}>{t('filter.aircraftAny')}</button>
            <span className="apick__hint">{t('filter.aircraftKeys')}</span>
          </div>
        </div>
      )}
    </div>
  );
}
