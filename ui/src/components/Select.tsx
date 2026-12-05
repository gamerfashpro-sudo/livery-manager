// Выпадающий список на стекле. Клавиатура: ↑ ↓ Home End Enter Esc, ввод букв — переход.
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { Check, ChevronDown } from 'lucide-react';

export interface Option<T extends string> { value: T; label: string }

export function Select<T extends string>({
  label, value, options, onChange, searchPlaceholder, noResults,
}: {
  label: string;
  value: T;
  options: Option<T>[];
  onChange: (v: T) => void;
  /** Если задано, в списке есть поле поиска (для длинных списков, например самолётов) */
  searchPlaceholder?: string;
  noResults?: string;
}) {
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const [query, setQuery] = useState('');
  const searchRef = useRef<HTMLInputElement>(null);
  const searchable = searchPlaceholder !== undefined;
  // Первый пункт («Любой») остаётся всегда: по нему сбрасывается фильтр
  const shown = useMemo(() => {
    const q = query.trim().toLowerCase();
    return q ? options.filter((o, i) => i === 0 || o.label.toLowerCase().includes(q)) : options;
  }, [options, query]);
  const rootRef = useRef<HTMLDivElement>(null);
  const listRef = useRef<HTMLUListElement>(null);
  const btnRef = useRef<HTMLButtonElement>(null);
  const id = useId();
  const current = options.find((o) => o.value === value) ?? options[0];

  useEffect(() => {
    if (!open) { setQuery(''); return; }
    setActive(Math.max(0, options.findIndex((o) => o.value === value)));
    const onDown = (e: MouseEvent) => {
      if (!rootRef.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', onDown);
    requestAnimationFrame(() => (searchable ? searchRef.current : listRef.current)?.focus());
    return () => document.removeEventListener('mousedown', onDown);
  }, [open, options, value, searchable]);

  useEffect(() => {
    if (open) listRef.current?.querySelector(`[data-i="${active}"]`)?.scrollIntoView({ block: 'nearest' });
  }, [active, open]);

  // При вводе подсвечиваем первый найденный пункт (после «Любой»)
  useEffect(() => { if (open && query.trim()) setActive(shown.length > 1 ? 1 : 0); }, [query]); // eslint-disable-line react-hooks/exhaustive-deps

  const choose = (i: number) => {
    if (!shown[i]) return;
    onChange(shown[i].value);
    setOpen(false);
    btnRef.current?.focus();
  };

  const onKey = (e: React.KeyboardEvent) => {
    const last = shown.length - 1;
    if (e.key === 'ArrowDown') { e.preventDefault(); setActive((a) => Math.min(last, a + 1)); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((a) => Math.max(0, a - 1)); }
    else if (!searchable && e.key === 'Home') { e.preventDefault(); setActive(0); }
    else if (!searchable && e.key === 'End') { e.preventDefault(); setActive(last); }
    else if (e.key === 'Enter' || (!searchable && e.key === ' ')) { e.preventDefault(); choose(active); }
    else if (e.key === 'Escape' || e.key === 'Tab') { setOpen(false); if (e.key === 'Escape') btnRef.current?.focus(); }
    else if (!searchable && e.key.length === 1) {
      const i = options.findIndex((o) => o.label.toLowerCase().startsWith(e.key.toLowerCase()));
      if (i >= 0) setActive(i);
    }
  };

  const isDefault = value === options[0].value;

  return (
    <div className="select" ref={rootRef}>
      <button
        ref={btnRef}
        className={`select__btn ${isDefault ? '' : 'select__btn--set'}`}
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={id}
        onClick={() => setOpen((o) => !o)}
      >
        <span className="select__label">{label}</span>
        <span className="select__value">{current.label}</span>
        <ChevronDown size={15} className="select__chev" aria-hidden />
      </button>
      {open && (
        <div className="select__pop" onKeyDown={searchable ? onKey : undefined}>
          {searchable && (
            <input
              ref={searchRef}
              className="select__search"
              type="search"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder={searchPlaceholder}
              aria-label={searchPlaceholder}
              aria-controls={id}
              autoComplete="off"
              spellCheck={false}
            />
          )}
        <ul
          ref={listRef}
          id={id}
          className="select__list"
          role="listbox"
          aria-label={label}
          tabIndex={-1}
          aria-activedescendant={`${id}-${active}`}
          onKeyDown={searchable ? undefined : onKey}
        >
          {searchable && shown.length <= 1 && query.trim() && <li className="select__empty" role="presentation">{noResults}</li>}
          {shown.map((o, i) => (
            <li
              key={o.value}
              id={`${id}-${i}`}
              data-i={i}
              role="option"
              aria-selected={o.value === value}
              className={`select__opt ${i === active ? 'is-active' : ''}`}
              onMouseEnter={() => setActive(i)}
              onClick={() => choose(i)}
            >
              <span>{o.label}</span>
              {o.value === value && <Check size={15} aria-hidden />}
            </li>
          ))}
        </ul>
        </div>
      )}
    </div>
  );
}
