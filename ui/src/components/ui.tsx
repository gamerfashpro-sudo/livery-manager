// Базовые компоненты дизайн-системы.
import type { ButtonHTMLAttributes, ReactNode } from 'react';
import { AlertTriangle, Search, SearchX, X } from 'lucide-react';
import type { Sim } from '../bridge/types';

type Variant = 'primary' | 'glass' | 'ghost' | 'danger';

export function Button({
  variant = 'glass', icon, children, className = '', ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: Variant; icon?: ReactNode }) {
  return (
    <button className={`btn btn--${variant} ${className}`} {...rest}>
      {icon}
      {children && <span>{children}</span>}
    </button>
  );
}

export function IconButton({
  label, children, className = '', ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { label: string }) {
  return (
    <button className={`icon-btn ${className}`} aria-label={label} title={label} {...rest}>
      {children}
    </button>
  );
}

/** Бейдж версии: 2024 — заливка, 2020 — контур. Различие не только цветом. */
export function SimBadge({ sim }: { sim: Sim }) {
  const year = sim === 'MSFS2024' ? '2024' : '2020';
  return (
    <span className={`sim-badge sim-badge--${year}`} title={`Microsoft Flight Simulator ${year}`}>
      <span className="sim-badge__fs">FS</span>{year}
    </span>
  );
}

export function Segmented<T extends string>({
  label, value, options, onChange,
}: {
  label: string;
  value: T;
  options: { value: T; label: string }[];
  onChange: (v: T) => void;
}) {
  return (
    <div className="segmented" role="radiogroup" aria-label={label}>
      {options.map((o) => (
        <button
          key={o.value}
          role="radio"
          aria-checked={o.value === value}
          className="segmented__item"
          onClick={() => onChange(o.value)}
        >
          {o.label}
        </button>
      ))}
    </div>
  );
}

export function SearchField({
  value, onChange, placeholder, label, clearLabel,
}: {
  value: string;
  onChange: (v: string) => void;
  placeholder: string;
  label: string;
  clearLabel: string;
}) {
  return (
    <label className="search">
      <span className="visually-hidden">{label}</span>
      <Search size={17} aria-hidden className="search__icon" />
      <input
        type="search"
        value={value}
        placeholder={placeholder}
        onChange={(e) => onChange(e.target.value)}
        onKeyDown={(e) => { if (e.key === 'Escape') onChange(''); }}
        spellCheck={false}
      />
      {value && (
        <button className="search__clear" aria-label={clearLabel} title={clearLabel} onClick={() => onChange('')}>
          <X size={15} />
        </button>
      )}
    </label>
  );
}

export function CardSkeleton() {
  return (
    <div className="card card--skeleton" aria-hidden>
      <div className="card__media skeleton" />
      <div className="card__body">
        <div className="skeleton skeleton--line" style={{ width: '78%' }} />
        <div className="skeleton skeleton--line" style={{ width: '46%' }} />
        <div className="skeleton skeleton--line skeleton--thin" style={{ width: '60%' }} />
      </div>
    </div>
  );
}

export function EmptyState({
  title, text, action, icon,
}: { title: string; text: string; action?: ReactNode; icon?: ReactNode }) {
  return (
    <div className="state glass" role="status">
      <div className="state__icon">{icon ?? <SearchX size={26} />}</div>
      <h2 className="state__title">{title}</h2>
      <p className="state__text">{text}</p>
      {action}
    </div>
  );
}

export function ErrorState({
  title, text, detail, action,
}: { title: string; text: string; detail?: string; action?: ReactNode }) {
  return (
    <div className="state state--error glass" role="alert">
      <div className="state__icon"><AlertTriangle size={26} /></div>
      <h2 className="state__title">{title}</h2>
      <p className="state__text">{text}</p>
      {detail && <p className="state__detail">{detail}</p>}
      {action}
    </div>
  );
}
